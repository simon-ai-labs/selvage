#!/usr/bin/env python3
"""Tests of install-lean.sh with an invented archive: python3 eng/docker/test_install_lean.py

They need Linux with a shell and unzip, but neither the network, a container nor Lean: a curl of their own hands
out the archive. Every case that must end the build of an image stands next to the one that must not.
"""
import hashlib
import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest
import zipfile

SCRIPT = pathlib.Path(__file__).resolve().parent / "install-lean.sh"
NAME = "leanprover/lean4:v9.8.7"
INSTALLED = "toolchains/leanprover--lean4---v9.8.7"
URL = "https://example.org/lean-9.8.7-linux.zip"
LAKE = "#!/bin/sh\necho 'Lake version 5.0.0-src+0000000 (Lean version {version})'\n"


class InstallTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        self.target = self.root / "elan"
        (self.root / "temporary").mkdir()
        # First on the search path, so that a test can replace a tool.
        self.tools = self.root / "tools"
        self.tools.mkdir()
        self.program(self.tools / "curl", f'#!/bin/sh\necho "$*" > "{self.root}/asked"\nfor last; do :; done\ncat "{self.root}/served.zip" > "$last"\n')
        self.serve()
        self.pin()

    @staticmethod
    def program(path, text):
        path.write_text(text)
        path.chmod(0o755)

    def serve(self, version="9.8.7", roots=("lean-9.8.7-linux",)):
        """Writes the archive the server hands out."""
        with zipfile.ZipFile(self.root / "served.zip", "w") as archive:
            for root in roots:
                lake = zipfile.ZipInfo(f"{root}/bin/lake")
                lake.create_system = 3
                lake.external_attr = 0o100755 << 16
                archive.writestr(lake, LAKE.format(version=version))

    def pin(self, name=NAME, wanted=NAME, sha256=None, platform="linux-x64"):
        """Writes the lock, by default with the digest of the archive that is handed out, and the lean-toolchain of the library."""
        sha256 = hashlib.sha256((self.root / "served.zip").read_bytes()).hexdigest() if sha256 is None else sha256
        lock = {"leanToolchain": name, "leanArchives": {platform: {"url": URL, "sha256": sha256}}}
        (self.root / "lock.json").write_text(json.dumps(lock))
        (self.root / "lean-toolchain").write_text(wanted + "\n")

    def install(self):
        return subprocess.run(
            [shutil.which("sh"), str(SCRIPT), str(self.root / "lock.json"), str(self.root / "lean-toolchain"), str(self.target)],
            env={**os.environ, "PATH": f"{self.tools}{os.pathsep}{os.environ['PATH']}", "TMPDIR": str(self.root / "temporary")}, capture_output=True, text=True, check=False)

    def refused(self, *messages):
        run = self.install()
        self.assertNotEqual(0, run.returncode, run.stdout)
        for message in messages:
            self.assertIn(message, run.stdout + run.stderr)
        self.assertFalse(self.target.exists(), "Nothing is installed.")
        self.assertEqual([], os.listdir(self.root / "temporary"))

    def test_the_pinned_archive_is_installed(self):
        run = self.install()
        self.assertEqual(0, run.returncode, run.stderr)
        self.assertIn("lean.zip: OK", run.stdout)
        self.assertIn(URL, (self.root / "asked").read_text())
        for lake in (self.target / INSTALLED / "bin/lake", self.target / "bin/lake"):
            self.assertIn("(Lean version 9.8.7)", subprocess.run([str(lake)], capture_output=True, text=True, check=True).stdout)
        self.assertEqual([], os.listdir(self.root / "temporary"))

    def test_an_archive_with_another_digest_is_refused(self):
        digest = hashlib.sha256((self.root / "served.zip").read_bytes()).hexdigest()
        self.pin(sha256=("1" if digest[0] == "0" else "0") + digest[1:])
        self.refused("lean.zip: FAILED")

    def test_a_lock_without_a_usable_digest_is_refused(self):
        for digest in ("", "0" * 63, "none"):
            with self.subTest(digest=digest):
                self.pin(sha256=digest)
                self.refused("sha256sum")

    def test_another_version_in_lean_toolchain_names_both(self):
        self.pin(wanted="leanprover/lean4:v9.8.6")
        self.refused("names leanprover/lean4:v9.8.6", f"names {NAME}")
        self.assertFalse((self.root / "asked").exists(), "Nothing was downloaded.")

    def test_a_name_that_is_no_release_is_refused(self):
        for name in ("leanprover/lean4:stable", "leanprover/lean4:v9.8.7/../../x", "other/lean4:v9.8.7"):
            with self.subTest(name=name):
                self.pin(name=name, wanted=name)
                self.refused("names no release of Lean")

    def test_a_lock_without_an_archive_for_linux_is_refused(self):
        self.pin(platform="win-x64")
        self.refused("linux-x64")

    def test_an_archive_with_another_version_of_lean_is_refused(self):
        # The point stands for a point: 9.8.70 and 9x8.7 are other versions as well.
        for version in ("9.8.6", "9.8.70", "9x8.7"):
            with self.subTest(version=version):
                self.serve(version)
                self.pin()
                self.refused("another version of Lean than 9.8.7")

    def test_an_archive_with_another_layout_is_refused(self):
        for roots in ((), ("lean-9.8.7-linux/deeper",), ("lean-9.8.7-linux", "second")):
            with self.subTest(roots=roots):
                self.serve(roots=roots)
                self.pin()
                self.refused()

    def test_a_failed_download_is_no_installation(self):
        self.program(self.tools / "curl", "#!/bin/sh\nexit 22\n")
        self.refused()

    def test_a_tool_that_cannot_run_is_no_installation(self):
        for tool in ("curl", "python3", "sha256sum", "unzip", "grep"):
            with self.subTest(tool=tool):
                self.setUp()
                # What the shell reports for a program that is not there.
                self.program(self.tools / tool, "#!/bin/sh\nexit 127\n")
                self.refused()


if __name__ == "__main__":
    unittest.main()
