import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

from scripts.package_gui import FDD_ID, KERNEL, export, seed_previous, stage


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

    def test_framework_dependent_staging_and_updates(self):
        (self.publish / "main.dll").write_bytes(b"managed")
        (self.publish / "main.runtimeconfig.json").write_text(
            '{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App","version":"11.0.0"}}}')
        for name in ("main.deps.json", "gui_config.json", "custom_configs/main.deps.json",
                     "nested/main.runtimeconfig.json", "secret.json"):
            file = self.publish / name
            file.parent.mkdir(exist_ok=True)
            file.write_text("{}")
        stage(self.publish, self.assets, self.stage, framework_dependent=True)
        self.assertEqual({f.relative_to(self.stage).as_posix() for f in self.stage.rglob("*.json")},
                         {"main.runtimeconfig.json", "main.deps.json"})
        self.assertTrue((self.stage / "main.dll").is_file())
        (self.release / "SingBoxGUI.Fdd-win-Setup.exe").write_bytes(b"installer")
        full = self.release / "SingBoxGUI.Fdd-4.0.1-full.nupkg"
        with ZipFile(full, "w") as z:
            z.writestr("lib/app/main.dll", b"managed")
        setup, update = export(self.release, self.assets, self.root / "out", "4.0.1", FDD_ID)
        self.assertEqual(setup.name, "SingBoxGUI-4.0.1-win-x64-framework-dependent-Setup.exe")
        self.assertEqual(setup.read_bytes(), b"installer")
        with self.assertRaises(ValueError):
            seed_previous(update, self.stage)
        seed_previous(update, self.stage, FDD_ID)
        self.assertEqual((self.stage / full.name).read_bytes(), full.read_bytes())

    def test_framework_dependent_rejects_wrong_runtime_or_self_contained_build(self):
        (self.publish / "main.dll").write_bytes(b"managed")
        (self.publish / "main.deps.json").write_text("{}")
        (self.publish / "main.runtimeconfig.json").write_text(
            '{"runtimeOptions":{"framework":{"name":"Microsoft.WindowsDesktop.App","version":"11.0.0"}}}')
        with self.assertRaisesRegex(ValueError, "prerequisite"):
            stage(self.publish, self.assets, self.stage, framework_dependent=True)
        (self.publish / "CoreCLR.dll").write_bytes(b"runtime")
        with self.assertRaisesRegex(ValueError, "payload"):
            stage(self.publish, self.assets, self.stage, framework_dependent=True)
