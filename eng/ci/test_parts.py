#!/usr/bin/env python3
"""Tests of the split of the end-to-end tests in eng/coverage/run.sh: python3 eng/ci/test_parts.py

A class that is named for a part but does not exist would go unnoticed: the part runs one class less, and a class that
was renamed moves to the last part.
"""
import pathlib
import re
import subprocess
import tempfile
import unittest

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]
SCRIPT = REPOSITORY / "eng/coverage/run.sh"
PARTS = [names.split() for names in re.findall(r'^e2e_\d+="(.*)"$', SCRIPT.read_text(encoding="utf-8"), re.MULTILINE)]


class PartTests(unittest.TestCase):
    def check(self, classes, script=SCRIPT):
        """Runs the check in a directory with these test classes."""
        with tempfile.TemporaryDirectory() as directory:
            tests = pathlib.Path(directory, "tests/Selvage.E2E.Tests")
            tests.mkdir(parents=True)
            for name in classes:
                (tests / f"{name}.cs").write_text(f"[TestClass]\npublic sealed class {name}\n{{\n}}\n", encoding="utf-8")
            return subprocess.run(["bash", str(script), "--check-parts"], cwd=directory, capture_output=True, text=True, check=False)

    # issue 218
    def test_every_class_named_for_a_part_exists(self):
        run = subprocess.run(["bash", str(SCRIPT), "--check-parts"], cwd=REPOSITORY, capture_output=True, text=True, check=False)
        self.assertEqual((0, ""), (run.returncode, run.stderr))

    # issue 218
    def test_a_class_that_is_gone_stops_the_run(self):
        named = [name for part in PARTS for name in part]
        self.assertEqual((0, ""), (lambda run: (run.returncode, run.stderr))(self.check(named)))
        for gone in named:
            with self.subTest(gone=gone):
                # A longer name that contains the old one is another class.
                run = self.check([name for name in named if name != gone] + [f"{gone}Renamed", f"Not{gone}"])
                self.assertEqual(1, run.returncode)
                self.assertIn(f"names {gone}, which is no class", run.stderr)

    # issue 218
    def test_a_class_named_for_two_parts_stops_the_run(self):
        twice = PARTS[0][0]
        with tempfile.TemporaryDirectory() as directory:
            script = pathlib.Path(directory, "run.sh")
            script.write_text(SCRIPT.read_text(encoding="utf-8").replace('\ne2e_2="', f'\ne2e_2="{twice} '), encoding="utf-8")
            run = self.check([name for part in PARTS for name in part], script)
        self.assertEqual(1, run.returncode)
        self.assertIn(f"names {twice} for more than one part", run.stderr)

    # issue 218: the workflow starts every part that the script knows, and no other
    def test_the_workflow_runs_every_part(self):
        workflow = (REPOSITORY / ".github/workflows/verify.yml").read_text(encoding="utf-8")
        [matrix] = re.findall(r"^\s*part: \[(.*)\]$", workflow, re.MULTILINE)
        self.assertEqual([f"e2e-{number}" for number in range(1, len(PARTS) + 2)], matrix.split(", "))


if __name__ == "__main__":
    unittest.main()
