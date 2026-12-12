import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

from scripts.package_gui import KERNEL, export, seed_previous, stage


class PackageGuiTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.publish, self.assets, self.release, self.stage = [
            self.root / d for d in ("publish", "assets", "release", "stage")]
        for folder in (self.publish, self.assets, self.release, self.stage):
            folder.mkdir()
        for name in ("main.exe", "Microsoft.ui.xaml.dll", "icon.ico", "main.pri"):
            (self.publish / name).write_bytes(b"app")
        for name in (*KERNEL, "send_ctrl_c.exe", "config.json"):
            (self.assets / name).write_bytes(b"asset")

    def test_staging_never_includes_profiles_or_credentials(self):
        for name in ("config.json", "config_mixed.json", "CONFIG.TEMPLATE.JSON.J2", "gui_config.json",
                     ".local.session", ".subscriptions/key.dat", "custom_configs/nested/user.json",
                     "custom_configs/hidden.dll", "nested/SING-BOX.EXE", "libcronet.dll"):
            file = self.publish / name
            file.parent.mkdir(exist_ok=True, parents=True)
            file.write_bytes(b"private")
        stage(self.publish, self.assets, self.stage)
        self.assertEqual({f.name for f in self.stage.rglob("*") if f.is_file()},
                         {"main.exe", "Microsoft.ui.xaml.dll", "icon.ico", "main.pri", "send_ctrl_c.exe"})

    def test_variants_and_release_round_trip(self):
        with ZipFile(self.release / "SingBoxGUI-win-Portable.zip", "w") as z:
            for name in (".portable", "main.exe", "Update.exe", "current/main.exe", "current/sq.version",
                         "current/send_ctrl_c.exe", "current/Microsoft.ui.xaml.dll"):
                z.writestr(name, b"file")
        full = self.release / "SingBoxGUI-4.0.0-full.nupkg"
        with ZipFile(full, "w") as z:
            z.writestr("lib/app/main.exe", b"package")
        (self.release / "SingBoxGUI-4.0.0-delta.nupkg").write_bytes(b"patch")
        lean, bundled, package, delta = export(self.release, self.assets, self.root / "out", "4.0.0")
        with ZipFile(lean) as a, ZipFile(bundled) as b:
            self.assertEqual(set(b.namelist()) - set(a.namelist()), set(KERNEL))
            self.assertFalse(any(n.endswith(".json") for n in b.namelist()))
        seed_previous(package, self.stage)
        self.assertEqual((self.stage / full.name).read_bytes(), full.read_bytes())
        self.assertIn("-delta.", delta.name)
        package.write_bytes(b"corrupt")
        with self.assertRaises(ValueError):
            seed_previous(package, self.stage)

    def test_missing_helper_fails(self):
        (self.assets / "send_ctrl_c.exe").unlink()
        with self.assertRaises(FileNotFoundError):
            stage(self.publish, self.assets, self.stage)
