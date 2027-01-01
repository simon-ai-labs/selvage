#!/usr/bin/env python3
# issue 454
"""Tests of run.sh: python3 eng/acceptance/test_run.py. Programs that only note how they were called stand in for dotnet, lake and the acceptance scripts."""
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
SMALL = "samples/Refuted/Acceptance/run.sh"
PARTS = ["models", "samples", "programs"]


class Run(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        for file in ("eng/acceptance/run.sh", SMALL):
            (self.root / file).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(ROOT / file, self.root / file)
        (self.root / SMALL).rename(self.root / "small.sh")
        self.script(SMALL, 'if [ "${1:-}" = --list ]; then exec bash small.sh --list; fi\necho "small $*" >> log')
        for sample in sorted((ROOT / "samples").iterdir()):
            (self.root / "samples" / sample.name).mkdir(exist_ok=True)
        for sample in ("Invoice", "Filing"):
            self.script(f"samples/{sample}/Acceptance/run.sh", f"echo {sample} >> log")
        (self.root / "proofs").mkdir()
        for program in ("dotnet", "lake"):
            self.script(f"bin/{program}", f'echo "{program} $*" >> "$LOG"')

    def script(self, name, text):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(f"#!/usr/bin/env bash\n{text}\n")
        path.chmod(0o755)

    def run_part(self, *arguments):
        """The exit code, what was called, and the messages."""
        log = self.root / "log"
        log.unlink(missing_ok=True)
        run = subprocess.run(["bash", "eng/acceptance/run.sh", *arguments], cwd=self.root, capture_output=True, text=True,
                             env={"PATH": f"{self.root}/bin:/usr/local/bin:/usr/bin:/bin", "LOG": str(log)})
        return run.returncode, log.read_text().splitlines() if log.exists() else [], run.stdout + run.stderr

    @staticmethod
    def proven(calls):
        return [name for call in calls if not call.startswith(("dotnet", "lake")) for name in call.removeprefix("small ").split()]

    def test_three_parts_run_every_sample_once(self):
        runs = [self.run_part(part) for part in PARTS]
        self.assertEqual([0, 0, 0], [code for code, _, _ in runs])
        every = [name for _, calls, _ in runs for name in self.proven(calls)]
        self.assertEqual(sorted([sample.name for sample in (ROOT / "samples").iterdir()] + ["RefutedDebug"]), sorted(every))
        self.assertTrue(all(self.proven(calls) for _, calls, _ in runs))

    def test_without_a_part_all_of_them_run(self):
        code, calls, _ = self.run_part()
        self.assertEqual((0, [name for part in PARTS for name in self.proven(self.run_part(part)[1])]), (code, self.proven(calls)))

    def test_model_and_its_conformance_cases_are_compiled_once(self):
        self.assertEqual([["lake build Selvage Selvage.Cil.Conformance Selvage.Program.Conformance"], [], []],
                         [[call for call in self.run_part(part)[1] if call.startswith("lake")] for part in PARTS])

    def test_small_samples_use_the_package_of_this_checkout(self):
        for part in PARTS[1:]:
            calls = self.run_part(part)[1]
            self.assertIn("pack pack/Selvage.Sdk", calls[0])
            self.assertTrue(calls[-1].startswith("small "))

    def test_sample_that_no_part_names_ends_every_part_before_it_builds(self):
        (self.root / "samples/New").mkdir()
        for part in PARTS:
            code, calls, output = self.run_part(part)
            self.assertEqual((1, []), (code, calls))
            self.assertIn("New", output)

    def test_part_of_the_small_samples_that_no_part_names_ends_the_run(self):
        script = self.root / "small.sh"
        script.write_text(script.read_text().replace('samples="Starter ', 'samples="Other Starter '))
        code, calls, output = self.run_part("models")
        self.assertEqual((1, []), (code, calls))
        self.assertIn("Other", output)

    def test_sample_that_two_parts_name_ends_the_run(self):
        script = self.root / "eng/acceptance/run.sh"
        text = script.read_text()
        self.assertEqual(1, text.count('programs="Programs '))
        script.write_text(text.replace('programs="Programs ', 'programs="Enums Programs '))
        code, calls, output = self.run_part("models")
        self.assertEqual((1, []), (code, calls))
        self.assertIn("Enums", output)

    def test_unknown_part_is_refused(self):
        for arguments in (["other"], ["models", "samples"]):
            code, calls, _ = self.run_part(*arguments)
            self.assertEqual((2, []), (code, calls))

    def test_failure_in_any_sample_ends_the_part_with_an_error(self):
        self.script("samples/Invoice/Acceptance/run.sh", "echo Invoice >> log; exit 1")
        code, calls, _ = self.run_part("models")
        self.assertEqual((1, ["Invoice", "Filing"]), (code, self.proven(calls)), "The samples after it still run.")
        self.assertEqual((0, 1), (self.run_part("samples")[0], self.run_part()[0]))
        self.script("samples/Filing/Acceptance/run.sh", "echo Filing >> log; exit 1")
        self.script("samples/Invoice/Acceptance/run.sh", "echo Invoice >> log")
        self.assertEqual(1, self.run_part("models")[0])

    def test_failure_of_a_build_ends_the_part(self):
        for program, part in (("dotnet", "models"), ("lake", "models"), ("dotnet", "samples"), ("dotnet", "programs")):
            with self.subTest(program=program, part=part):
                self.script(f"bin/{program}", "exit 3")
                code, calls, _ = self.run_part(part)
                self.assertNotEqual(0, code)
                self.assertEqual([], self.proven(calls))
                self.script(f"bin/{program}", f'echo "{program} $*" >> "$LOG"')

    def test_workflow_runs_every_part(self):
        workflow = (ROOT / ".github/workflows/verify.yml").read_text(encoding="utf-8")
        job = re.search(r"(?ms)^  acceptance:\n(.*?)^  \w", workflow)[1]
        self.assertIn(f"        part: [{', '.join(PARTS)}]\n", job)
        self.assertIn("fail-fast: false", job)
        self.assertIn('bash eng/acceptance/run.sh "$PART"', job)
        self.assertIn("name: acceptance-logs-${{ matrix.part }}", job)

    def test_every_script_proves_anew(self):
        for script in sorted(ROOT.glob("samples/*/Acceptance/run.sh")):
            builds = [line for line in script.read_text(encoding="utf-8").splitlines() if "dotnet build " in line]
            self.assertTrue(builds, script)
            self.assertEqual([], [line for line in builds if "-p:SelvageReuseProofs=false" not in line], script)


if __name__ == "__main__":
    unittest.main()
