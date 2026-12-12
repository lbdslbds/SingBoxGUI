"""Create two clean portable installs and Velopack updates for GitHub Releases."""
import argparse
import hashlib
import re
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
KERNEL = ("sing-box.exe", "libcronet.dll")
VERSION = ET.parse(ROOT / "sing-box/main.csproj").findtext(".//Version")
PACKAGE = re.compile(r"SingBoxGUI-([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?)-(full|delta)\.([0-9a-fA-F]{64})(?:\.([0-9a-fA-F]{64}))?\.nupkg\.zip")


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def payload_digest(path):
    # Reconstructed delta ZIPs can use different compression and timestamps.
    # Bind every file name and uncompressed byte to the release asset name.
    digest = hashlib.sha256()
    with ZipFile(path) as archive:
        files = (item for item in archive.infolist() if not item.is_dir())
        for item in sorted(files, key=lambda entry: entry.filename.encode("utf-16-be")):
            digest.update(item.filename.encode("utf-8") + bytes(1))
            with archive.open(item) as stream:
                digest.update(hashlib.file_digest(stream, "sha256").digest())
    return digest.hexdigest()


def stage(publish, assets, dest):
    """Use only compiled app resources. Never walk the repository's configuration tree."""
    for source in publish.rglob("*"):
        rel = source.relative_to(publish)
        name = source.name.lower()
        if not source.is_file() or name in KERNEL or name.startswith("config."):
            continue
        if any(p.lower() in {"custom_configs", ".subscriptions", "packages"} or
               re.fullmatch(r"[a-z]{2,3}(-[A-Za-z]{2,4})?", p) and p not in {"zh-Hans", "zh-CN", "en-US"}
               for p in rel.parts[:-1]):
            continue
        if name not in {"main.exe", "icon.ico", "restartagent.exe"} and source.suffix.lower() not in {
            ".dll", ".pri", ".xbf", ".png", ".jpg", ".svg", ".ttf", ".otf", ".mui"
        }:
            continue
        target = dest / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
    for name in ("main.exe", "Microsoft.UI.Xaml.dll", "icon.ico"):
        if not (dest / name).stat().st_size:
            raise ValueError(f"Empty required file: {name}")
    shutil.copyfile(assets / "send_ctrl_c.exe", dest / "send_ctrl_c.exe")


def seed_previous(previous, releases):
    match = PACKAGE.fullmatch(previous.name)
    if (not match or int(match[1].split(".")[0]) < 4 or match[2] != "full" or not match[4]
            or sha256(previous) != match[3].lower() or payload_digest(previous) != match[4].lower()):
        raise ValueError("Expected an intact previous GitHub Releases full package")
    shutil.copyfile(previous, releases / f"SingBoxGUI-{match[1]}-full.nupkg")


def export(releases, assets, output, version):
    output.mkdir(parents=True, exist_ok=True)
    portable = releases / "SingBoxGUI-win-Portable.zip"
    with ZipFile(portable) as z:
        names = {n.lower() for n in z.namelist()}
        required = {".portable", "main.exe", "Update.exe", "current/main.exe", "current/sq.version",
                    "current/send_ctrl_c.exe", "current/Microsoft.UI.Xaml.dll"}
        if not {n.lower() for n in required} <= names or any(n.lower().endswith((".json", ".j2", ".session", ".db")) for n in names):
            raise ValueError("Unexpected portable layout or bundled configuration")
    outputs = []
    for suffix in ("", "-with-assets"):
        target = output / f"SingBoxGUI-{version}-win-x64{suffix}.zip"
        temp = target.with_suffix(".part")
        shutil.copyfile(portable, temp)
        if suffix:
            with ZipFile(temp, "a", ZIP_DEFLATED) as z:
                for name in KERNEL:
                    z.write(assets / name, name)
        temp.replace(target)
        outputs.append(target)
    for kind in ("full", "delta"):
        source = releases / f"SingBoxGUI-{version}-{kind}.nupkg"
        if kind == "delta" and not source.exists():
            continue
        # Keep nupkg bytes unchanged. GitHub hosts the digest-named ZIPs directly.
        payload = "." + payload_digest(source) if kind == "full" else ""
        target = output / f"{source.stem}.{sha256(source)}{payload}.nupkg.zip"
        shutil.copyfile(source, target)
        outputs.append(target)
    return outputs


def package_gui(publish, assets, output, version=VERSION, previous=None, vpk=None):
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?", version):
        raise ValueError("Invalid release version")
    output = output.resolve()
    if output.is_relative_to(publish.resolve()):
        raise ValueError("Use a separate output directory")
    with tempfile.TemporaryDirectory(prefix="singbox-vpk-") as temp:
        stage_dir, releases = Path(temp) / "app", Path(temp) / "releases"
        stage_dir.mkdir()
        releases.mkdir()
        stage(publish, assets, stage_dir)
        if previous:
            seed_previous(previous, releases)
        # The managed entry-point scanner cannot inspect a Native AOT executable.
        command = [str(Path(vpk).resolve())] if vpk else ["dotnet", "tool", "run", "vpk", "--"]
        subprocess.run(command + [
            "pack", "--packId", "SingBoxGUI", "--packVersion", version, "--packTitle", "main", "--packAuthors", "SingBoxGUI",
            "--runtime", "win-x64", "--mainExe", "main.exe", "--icon", str(stage_dir / "icon.ico"),
            "--packDir", str(stage_dir), "--outputDir", str(releases), "--noInst", "--skipVeloAppCheck"
        ], cwd=ROOT, check=True)
        return export(releases, assets, output, version)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--publish-dir", type=Path, default=ROOT / "output/main")
    parser.add_argument("--assets-dir", type=Path, default=ROOT / "sing-box")
    parser.add_argument("--output-dir", type=Path, default=ROOT / "artifacts/v4")
    parser.add_argument("--previous", type=Path, help="Previous GitHub Releases full package to generate a delta")
    parser.add_argument("--version", default=VERSION)
    parser.add_argument("--vpk", help="Optional path to the pinned vpk executable")
    args = parser.parse_args()
    for path in package_gui(args.publish_dir, args.assets_dir, args.output_dir, args.version, args.previous, args.vpk):
        print(f"{path.name} ({path.stat().st_size:,} bytes)")


if __name__ == "__main__":
    main()
