#!/usr/bin/env python3
"""Tests of .github/actions/verifier: it installs what eng/build-sdk.json and eng/toolchain.lock.json pin and names nothing itself. python3 eng/ci/test_toolchain.py"""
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

    # issue 519: the SDK that Selvage is built with, or the newest patch of its feature band, where the packages are tried as a user does
    def test_the_sdk_is_the_one_selvage_is_built_with(self):
        built_with = json.loads((REPOSITORY / "eng/build-sdk.json").read_text(encoding="utf-8"))["version"]
        for newest, expected in (("false", built_with), ("true", built_with[:-2] + "xx")):
            with self.subTest(newest=newest), tempfile.TemporaryDirectory() as directory:
                output = pathlib.Path(directory, "output")
                subprocess.run(["bash", "-e", "-c", scripts(self.text)[0]], cwd=REPOSITORY,
                               env={"PATH": "/usr/bin:/bin:/usr/local/bin", "GITHUB_OUTPUT": str(output), "NEWEST_PATCH": newest}, check=True)
                self.assertEqual(f"version={expected}\n", output.read_text(encoding="utf-8"))
        self.assertIn("NEWEST_PATCH: ${{ inputs.newest-patch }}", self.text)
        self.assertIn("dotnet-version: ${{ steps.sdk.outputs.version }}", self.text)

    # issue 519
    def test_a_file_without_a_version_stops_the_job(self):
        with tempfile.TemporaryDirectory() as directory:
            pathlib.Path(directory, "eng").mkdir()
            pathlib.Path(directory, "eng/build-sdk.json").write_text("{}", encoding="utf-8")
            run = subprocess.run(["bash", "-e", "-c", scripts(self.text)[0]], cwd=directory,
                                 env={"PATH": "/usr/bin:/bin:/usr/local/bin", "GITHUB_OUTPUT": str(pathlib.Path(directory, "output")), "NEWEST_PATCH": "false"}, capture_output=True)
            self.assertNotEqual(0, run.returncode)

    # issue 519: no other SDK of the runner stands beside it, and a job that builds what is published does not take the newest patch
    def test_every_job_takes_its_sdk_from_the_action(self):
        newest = set()
        for path in (REPOSITORY / ".github/workflows").glob("*.yml"):
            text = path.read_text(encoding="utf-8")
            # publish.yml has no checkout in this job.
            self.assertEqual(path.name == "publish.yml", "actions/setup-dotnet@" in text, path.name)
            newest |= {(path.name, job) for job, body in re.findall(r"^  ([\w-]+):\n((?:(?: {3,}.*)?\n)+)", text, re.MULTILINE) if "newest-patch: 'true'" in body}
        self.assertEqual({("verify.yml", "windows"), ("verify.yml", "macos"), ("editors.yml", "visualstudio"), ("editors.yml", "journey")}, newest)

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
