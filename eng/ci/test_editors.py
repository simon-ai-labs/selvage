#!/usr/bin/env python3
# issue 458
"""Tests of the job visualstudio in editors.yml, which installs the extension while the project is built: python3 eng/ci/test_editors.py. Needs pwsh. The installer and the build are
scripts that only leave a trace; the real ones run in that job."""
import os
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]


class InstallationTests(unittest.TestCase):
    def run_step(self, installer=0, project=0):
        """Runs the step of the job with both scripts replaced."""
        workflow = (ROOT / ".github/workflows/editors.yml").read_text(encoding="utf-8")
        body = re.search(r"- name: A project with the package, built once, while the extension is installed\n(?:        \S.*\n)*        run: \|\n((?: {10}.*\n)+)", workflow)[1]
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            scripts = root / "editors/visualstudio/test"
            scripts.mkdir(parents=True)
            (root / "editors-windows").mkdir()
            (root / "editors-windows/Selvage.vsix").write_text("")
            (scripts / "run.ps1").write_text(f"param([switch]$InstallOnly, [string]$Vsix)\nif (-not $InstallOnly -or -not (Test-Path $Vsix)) {{ exit 9 }}\nSet-Content '{root}/installing' ''\nWrite-Output 'the installer speaks'\nexit {installer}\n")
            (scripts / "project.ps1").write_text(f"param([string]$Packages, [string]$Tool, [string]$Project)\nSet-Content '{root}/building' ''\nWrite-Output 'the build speaks'\nexit {project}\n")
            # Windows PowerShell has this name; the two scripts do not differ for it here.
            (root / "bin").mkdir()
            (root / "bin/powershell").write_text(f'#!/bin/sh\nexec "{shutil.which("pwsh")}" "$@"\n')
            (root / "bin/powershell").chmod(0o755)
            (root / "step.ps1").write_text(re.sub(r"^ {10}", "", body, flags=re.MULTILINE).replace("\\", "/").replace(" Bypass", " Unrestricted"))
            run = subprocess.run(["pwsh", "-NoProfile", "-File", str(root / "step.ps1")], cwd=root, env={**os.environ, "PATH": f"{root / 'bin'}:{os.environ['PATH']}"}, capture_output=True, text=True)
            self.assertTrue((root / "building").exists() and (root / "installing").exists(), run.stdout + run.stderr)
            return run.returncode, run.stdout + run.stderr

    def test_both_succeed(self):
        code, output = self.run_step()
        self.assertEqual(0, code, output)
        self.assertLess(output.index("the build speaks"), output.index("the installer speaks"))

    def test_a_failure_of_either_ends_the_job_with_the_output_of_both(self):
        for failure, message in ({"installer": 5}, "The extension was not installed, exit code 5."), ({"project": 1}, "The project was not built."):
            with self.subTest(**failure):
                code, output = self.run_step(**failure)
                self.assertNotEqual(0, code)
                for text in ("the build speaks", "the installer speaks", message):
                    self.assertIn(text, output)

    def test_the_installer_is_started_before_the_build_and_waited_for_behind_it(self):
        workflow = (ROOT / ".github/workflows/editors.yml").read_text(encoding="utf-8")
        places = [workflow.index(text) for text in ("-InstallOnly", "project.ps1 -Packages", "$install.WaitForExit()", "run.ps1 -Installed")]
        self.assertEqual(sorted(places), places)


if __name__ == "__main__":
    unittest.main()
