"""Fetch the pinned upstream kernel, or refresh its lock file after verifying a stable release."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import tempfile
from urllib.request import Request, urlopen
from zipfile import ZipFile


REPO_ROOT = Path(__file__).resolve().parents[1]
RELEASE_API = "https://api.github.com/repos/SagerNet/sing-box/releases/latest"
DOWNLOAD_ROOT = "https://github.com/SagerNet/sing-box/releases/download/"
BINARY_NAMES = ("sing-box.exe", "libcronet.dll")


def select_asset(release: dict) -> dict:
    """Require an official stable release and the exact standard amd64 ZIP."""
    tag = release.get("tag_name", "")
    if release.get("draft") or release.get("prerelease") or not re.fullmatch(r"v?\d+\.\d+\.\d+", tag):
        raise ValueError(f"Not a stable sing-box release: {tag!r}")
    name = f"sing-box-{tag.removeprefix('v')}-windows-amd64.zip"
    assets = [asset for asset in release.get("assets", []) if asset.get("name") == name]
    if len(assets) != 1:
        raise ValueError(f"Expected exactly one release asset named {name}")
    asset = assets[0]
    if asset.get("browser_download_url") != f"{DOWNLOAD_ROOT}{tag}/{name}":
        raise ValueError("Unexpected sing-box download URL")
    if not re.fullmatch(r"sha256:[0-9a-fA-F]{64}", asset.get("digest") or ""):
        raise ValueError("The upstream asset is missing its SHA256 digest")
    return asset


def update_binaries(archive_path: Path, asset: dict, destination: Path) -> None:
    """Validate the archive and both files before replacing either bundled file."""
    with archive_path.open("rb") as source:
        actual_digest = hashlib.file_digest(source, "sha256").hexdigest()
    if actual_digest != asset["digest"].split(":", 1)[1].lower():
        raise ValueError("The downloaded ZIP failed SHA256 verification")

    # Read only the two expected members; never extract arbitrary archive paths.
    package_dir = asset["name"].removesuffix(".zip")
    binaries = {}
    with ZipFile(archive_path) as archive:
        for name in BINARY_NAMES:
            member_name = f"{package_dir}/{name}"
            members = [entry for entry in archive.infolist() if entry.filename == member_name]
            if len(members) != 1 or members[0].is_dir() or members[0].file_size == 0:
                raise ValueError(f"Expected exactly one non-empty {member_name}")
            binaries[name] = archive.read(members[0])

    for name, content in binaries.items():
        target = destination / name
        if not target.is_file() or target.read_bytes() != content:
            target.write_bytes(content)
            print(f"Updated {target}")
        else:
            print(f"Already up to date: {target}")


def main(*, refresh=False) -> None:
    lock = REPO_ROOT / "scripts/kernel.lock.json"
    if refresh:
        headers = {"Accept": "application/vnd.github+json", "User-Agent": "SingBoxGUI-kernel-updater"}
        if token := os.environ.get("GH_TOKEN"):
            headers["Authorization"] = f"Bearer {token}"
        with urlopen(Request(RELEASE_API, headers=headers), timeout=60) as response:
            release = json.load(response)
        asset = select_asset(release)
        pin = {"tag": release["tag_name"], "digest": asset["digest"]}
    else:
        pin = json.loads(lock.read_text(encoding="utf-8"))
        tag = pin["tag"]
        name = f"sing-box-{tag.removeprefix('v')}-windows-amd64.zip"
        # Rebuild the URL from the validated tag, never download from a URL in the lock file.
        asset = select_asset({"tag_name": tag, "assets": [{
            "name": name, "digest": pin["digest"], "browser_download_url": f"{DOWNLOAD_ROOT}{tag}/{name}"
        }]})

    print(f"Checking {pin['tag']}: {asset['name']}")
    with tempfile.TemporaryDirectory(prefix="singbox-kernel-") as temporary:
        archive_path = Path(temporary) / asset["name"]
        with urlopen(asset["browser_download_url"], timeout=120) as response:
            with archive_path.open("wb") as archive:
                shutil.copyfileobj(response, archive)
        update_binaries(archive_path, asset, REPO_ROOT / "sing-box")

    if refresh:
        lock.write_text(json.dumps(pin, indent=2) + "\n", encoding="utf-8", newline="\n")
        if output := os.environ.get("GITHUB_OUTPUT"):
            with open(output, "a", encoding="utf-8") as stream:
                stream.write(f"tag={pin['tag']}\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--refresh", action="store_true", help="Verify the latest release and update the lock")
    main(refresh=parser.parse_args().refresh)
