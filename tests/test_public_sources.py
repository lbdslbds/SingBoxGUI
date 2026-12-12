"""Check production literals and the files that would be visible in a public checkout."""
import ipaddress
from pathlib import Path
import re
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[1]


class PublicSourcesTests(unittest.TestCase):
    def test_no_public_node_addresses_or_embedded_credentials(self):
        address = re.compile(r"(?<![\d.])(?:[0-9]{1,3}\.){3}[0-9]{1,3}(?![\d.])")
        secret = re.compile(r'(?i)\b(?:password|token|private_key|secret|api_key)\b["\]\s]*[:=]\s*"[^"]+"')
        for path in (ROOT / "sing-box").rglob("*"):
            if path.suffix not in {".cs", ".xaml"} or {"bin", "obj"} & set(path.parts):
                continue
            for line_no, line in enumerate(path.read_text("utf-8-sig").splitlines(), 1):
                location = f"{path.relative_to(ROOT)}:{line_no}"
                for literal in address.findall(line):
                    if ipaddress.ip_address(literal).is_global:
                        self.fail(f"Unexpected public IP at {location}")
                self.assertFalse(secret.search(line), f"Possible embedded credential at {location}")

    def test_tracked_files_exclude_local_state_and_binaries(self):
        if not (ROOT / ".git").exists():
            self.skipTest("Source archive without a Git index")
        tracked = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode().split("\0")
        metadata = {"global.json", ".config/dotnet-tools.json", "scripts/kernel.lock.json"}
        for filename in filter(None, tracked):
            path = Path(filename.lower())
            if filename in metadata:
                continue
            self.assertFalse({"custom_configs", ".subscriptions", "bin", "obj", "artifacts"} & set(path.parts), filename)
            self.assertNotIn(path.suffix, {".exe", ".dll", ".pfx", ".key", ".pem", ".session", ".db",
                                             ".zip", ".json", ".jsonc", ".j2", ".log", ".nupkg"}, filename)
            self.assertNotIn(path.name, {"password.txt", ".env"}, filename)
