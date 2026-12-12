import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import warnings
from zipfile import ZipFile

from scripts import update_sing_box as updater


class UpdateSingBoxTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.destination = self.root / "sing-box"
        self.destination.mkdir()
        (self.root / "scripts").mkdir()
        self.old = {"sing-box.exe": b"old executable", "libcronet.dll": b"old library"}
        self.new = {"sing-box.exe": b"new executable", "libcronet.dll": b"new library"}
        for name, content in self.old.items():
            (self.destination / name).write_bytes(content)
        self.tag = "v1.14.4"
        self.package = "sing-box-1.14.4-windows-amd64"
        self.asset = {
            "name": f"{self.package}.zip",
            "browser_download_url": f"{updater.DOWNLOAD_ROOT}{self.tag}/{self.package}.zip",
            "digest": "sha256:" + "a" * 64,
        }
        self.release = {
            "tag_name": self.tag,
            "draft": False,
            "prerelease": False,
            "assets": [self.asset],
        }

    def make_archive(self, entries=None):
        entries = entries if entries is not None else [
            (f"{self.package}/{name}", content) for name, content in self.new.items()
        ]
        archive_path = self.root / self.asset["name"]
        with warnings.catch_warnings(), ZipFile(archive_path, "w") as archive:
            warnings.filterwarnings("ignore", message="Duplicate name:", category=UserWarning)
            for name, content in entries:
                archive.writestr(name, content)
        self.asset["digest"] = "sha256:" + hashlib.sha256(archive_path.read_bytes()).hexdigest()
        return archive_path

    def assert_binaries(self, expected):
        for name, content in expected.items():
            self.assertEqual((self.destination / name).read_bytes(), content, name)

    def test_selects_standard_amd64_among_other_variants(self):
        self.release["assets"] = [
            {"name": "sing-box-1.14.4-windows-arm64.zip"},
            {"name": "sing-box-1.14.4-windows-amd64-legacy-windows-7.zip"},
            self.asset,
        ]
        self.assertEqual(updater.select_asset(self.release), self.asset)

    def test_rejects_drafts_prereleases_and_nonstable_tags(self):
        for changes in ({"draft": True}, {"prerelease": True},
                        {"tag_name": "v1.15.0-alpha.1"}, {"tag_name": "nightly"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                updater.select_asset({**self.release, **changes})

    def test_rejects_missing_or_duplicate_expected_asset(self):
        for assets in ([], [{"name": "sing-box-1.14.4-windows-arm64.zip"}],
                       [self.asset, dict(self.asset)]):
            with self.subTest(assets=assets), self.assertRaises(ValueError):
                updater.select_asset({**self.release, "assets": assets})

    def test_rejects_missing_invalid_digest_or_unexpected_download_url(self):
        for changes in ({"digest": None}, {"digest": ""}, {"digest": "sha256:short"},
                        {"browser_download_url": "https://example.com/download.zip"}):
            release = {**self.release, "assets": [{**self.asset, **changes}]}
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                updater.select_asset(release)

    def test_checksum_failure_preserves_both_old_files(self):
        archive_path = self.make_archive()
        self.asset["digest"] = "sha256:" + "0" * 64
        with self.assertRaisesRegex(ValueError, "SHA256"):
            updater.update_binaries(archive_path, self.asset, self.destination)
        self.assert_binaries(self.old)

    def test_missing_empty_or_duplicate_library_preserves_both_old_files(self):
        executable = (f"{self.package}/sing-box.exe", self.new["sing-box.exe"])
        library_name = f"{self.package}/libcronet.dll"
        for library_entries in ([], [(library_name, b"")],
                                [(library_name, b"one"), (library_name, b"two")]):
            with self.subTest(library_entries=library_entries):
                archive_path = self.make_archive([executable, *library_entries])
                with self.assertRaises(ValueError):
                    updater.update_binaries(archive_path, self.asset, self.destination)
                self.assert_binaries(self.old)

    def test_updates_only_expected_files_from_same_package_directory(self):
        config = self.destination / "config.json"
        config.write_bytes(b"keep local config")
        entries = [(f"{self.package}/{name}", content) for name, content in self.new.items()]
        entries += [(f"{self.package}/config.json", b"replace config"),
                    ("../../escape.txt", b"escape"),
                    ("another-package/libcronet.dll", b"wrong library")]
        archive_path = self.make_archive(entries)
        updater.update_binaries(archive_path, self.asset, self.destination)
        self.assert_binaries(self.new)
        self.assertEqual(config.read_bytes(), b"keep local config")
        self.assertEqual({path.name for path in self.destination.iterdir()},
                         {"sing-box.exe", "libcronet.dll", "config.json"})
        self.assertFalse((self.root / "escape.txt").exists())

    def test_library_in_different_package_directory_is_rejected(self):
        archive_path = self.make_archive([
            (f"{self.package}/sing-box.exe", self.new["sing-box.exe"]),
            ("another-package/libcronet.dll", self.new["libcronet.dll"]),
        ])
        with self.assertRaises(ValueError):
            updater.update_binaries(archive_path, self.asset, self.destination)
        self.assert_binaries(self.old)

    def test_identical_files_are_not_rewritten(self):
        archive_path = self.make_archive([
            (f"{self.package}/{name}", content) for name, content in self.old.items()
        ])
        with patch.object(Path, "write_bytes", side_effect=AssertionError("Unexpected write")):
            updater.update_binaries(archive_path, self.asset, self.destination)
        self.assert_binaries(self.old)

    def test_main_updates_binaries_and_emits_tag_without_forwarding_api_token(self):
        archive_path = self.make_archive()
        output_path = self.root / "github-output"
        responses = [BytesIO(json.dumps(self.release).encode()), BytesIO(archive_path.read_bytes())]
        with patch.object(updater, "urlopen", side_effect=responses) as open_url, \
                patch.object(updater, "REPO_ROOT", self.root), \
                patch.dict(os.environ, {"GH_TOKEN": "test-token", "GITHUB_OUTPUT": str(output_path)}):
            updater.main(refresh=True)
        self.assertEqual(json.loads((self.root / "scripts/kernel.lock.json").read_text()),
                         {"tag": self.tag, "digest": self.asset["digest"]})
        self.assert_binaries(self.new)
        self.assertEqual(output_path.read_text(), f"tag={self.tag}\n")
        api_request = open_url.call_args_list[0].args[0]
        self.assertEqual(api_request.full_url, updater.RELEASE_API)
        self.assertEqual(api_request.get_header("Authorization"), "Bearer test-token")
        self.assertEqual(open_url.call_args_list[1].args[0], self.asset["browser_download_url"])


    def test_build_downloads_locked_asset_without_api_token(self):
        archive = self.make_archive()
        pin = self.root / "scripts/kernel.lock.json"
        pin.write_text(json.dumps({"tag": self.tag, "digest": self.asset["digest"]}))
        with patch.object(updater, "urlopen", return_value=BytesIO(archive.read_bytes())) as fetch, \
                patch.object(updater, "REPO_ROOT", self.root):
            updater.main()
            fetch.assert_called_once_with(self.asset["browser_download_url"], timeout=120)
            pin.write_text(json.dumps({"tag": "../../untrusted", "digest": self.asset["digest"]}))
            with self.assertRaises(ValueError):
                updater.main()
            self.assertEqual(fetch.call_count, 1)
        self.assert_binaries(self.new)


if __name__ == "__main__":
    unittest.main()
