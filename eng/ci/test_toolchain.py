#!/usr/bin/env python3
"""Tests of .github/actions/verifier: it installs what eng/toolchain.lock.json pins and names nothing itself. python3 eng/ci/test_toolchain.py"""
import json
import pathlib
import re
import subprocess
import tempfile
import unittest

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]
ACTION = REPOSITORY / ".github/actions/verifier/action.yml"


def scripts(text):
    """The shell scripts of an action, in their order."""
    return [re.sub(r"^ {8}", "", body, flags=re.MULTILINE) for body in re.findall(r"^      run: \|\n((?: {8}.*\n|\n)+)", text, re.MULTILINE)]


# issue 445
class ToolchainTests(unittest.TestCase):
    def setUp(self):
        self.text = ACTION.read_text(encoding="utf-8")

    def test_the_sdk_is_the_one_of_the_lock(self):
        with tempfile.TemporaryDirectory() as directory:
            output = pathlib.Path(directory, "output")
            subprocess.run(["bash", "-e", "-c", scripts(self.text)[0]], cwd=REPOSITORY, env={"PATH": "/usr/bin:/bin:/usr/local/bin", "GITHUB_OUTPUT": str(output)}, check=True)
            lock = json.loads((REPOSITORY / "eng/toolchain.lock.json").read_text(encoding="utf-8"))
            self.assertEqual(f"sdk={lock['verifierSdk']['version']}\n", output.read_text(encoding="utf-8"))
        self.assertIn("dotnet-version: ${{ steps.lock.outputs.sdk }}", self.text)

    def test_the_action_names_no_version_no_address_and_no_digest_of_its_own(self):
        # The digest of an action is the one of GitHub Actions, not of the toolchain.
        text = re.sub(r"uses: .*", "", self.text)
        for pattern in (r"\d+\.\d+\.\d+", r"https?://", r"\b[0-9a-f]{40,}\b"):
            with self.subTest(pattern=pattern):
                self.assertIsNone(re.search(pattern, text))

    def test_lean_comes_from_the_script_that_compares_its_digest(self):
        self.assertIn('sh eng/ci/install-lean.sh eng/toolchain.lock.json proofs/lean-toolchain "$ELAN_HOME"', self.text)

    def test_the_action_uses_the_same_setup_as_the_workflows(self):
        pinned = {use for path in (REPOSITORY / ".github").rglob("*.yml") for use in re.findall(r"uses: (actions/setup-dotnet@\S+)", path.read_text(encoding="utf-8"))}
        self.assertEqual(1, len(pinned), pinned)

    def test_one_job_uses_the_image(self):
        """The image is what the documentation offers for foreign DLLs, so a run builds and uses it."""
        verify = (REPOSITORY / ".github/workflows/verify.yml").read_text(encoding="utf-8")
        self.assertEqual(1, len(re.findall(r"docker build -f eng/docker/Dockerfile\.verifier", verify)))


if __name__ == "__main__":
    unittest.main()
