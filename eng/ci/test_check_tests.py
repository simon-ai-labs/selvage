#!/usr/bin/env python3
"""Tests of check_tests.py: each case that must stop the pipeline, next to the one that must not."""
import contextlib
import io
import pathlib
import tempfile
import unittest

import check_tests

TRX = """<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>{results}</Results>
  <TestDefinitions>{definitions}</TestDefinitions>
</TestRun>"""


class CheckTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        (self.root / "results").mkdir()
        for name in ("A.Tests", "B.Tests"):
            (self.root / "tests" / name).mkdir(parents=True)
            (self.root / "tests" / name / f"{name}.csproj").write_text("<Project />")

    def ran(self, name, *outcomes):
        results = "".join(f'<UnitTestResult testId="{i}" outcome="{o}" />' for i, o in enumerate(outcomes))
        definitions = "".join(f'<UnitTest id="{i}" storage="c:\\bin\\{name.lower()}.dll" />' for i, _ in enumerate(outcomes))
        (self.root / "results" / f"{name}.trx").write_text(TRX.format(results=results, definitions=definitions))

    def check(self, *options):
        errors = io.StringIO()
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(errors):
            code = check_tests.main([str(self.root / "results"), "--tests", str(self.root / "tests"), *options])
        return code, errors.getvalue()

    def test_all_projects_passed(self):
        self.ran("A.Tests", "Passed", "Passed")
        self.ran("B.Tests", "Passed")
        self.assertEqual((0, ""), self.check())

    def test_project_without_a_discovered_test(self):
        self.ran("A.Tests", "Passed")
        self.ran("B.Tests")
        self.assertEqual((1, "Error: B.Tests: no test ran\n"), self.check())

    def test_project_that_no_job_runs(self):
        self.ran("A.Tests", "Passed")
        self.assertEqual((1, "Error: B.Tests: no test ran\n"), self.check())

    def test_project_that_another_job_runs(self):
        self.ran("A.Tests", "Passed")
        self.assertEqual((0, ""), self.check("--elsewhere", "B.Tests"))

    def test_exception_for_a_project_that_is_gone(self):
        self.ran("A.Tests", "Passed")
        self.ran("B.Tests", "Passed")
        self.assertEqual((1, "Error: --elsewhere names no test project: C.Tests\n"), self.check("--elsewhere", "C.Tests"))

    def test_skipped_and_failed_tests(self):
        self.ran("A.Tests", "Passed", "NotExecuted")
        self.ran("B.Tests", "Passed", "Failed")
        self.assertEqual((1, "Error: A.Tests: 1 with outcome NotExecuted\nError: B.Tests: 1 with outcome Failed\n"), self.check())

    def test_no_test_project_at_all(self):
        code, errors = self.check("--tests", str(self.root / "results"))
        self.assertEqual((1, "Error: no test project was found\n"), (code, errors))


if __name__ == "__main__":
    unittest.main()
