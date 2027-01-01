#!/usr/bin/env python3
"""Tests of times.py: what the table of a run and of several runs says, and that no time ever fails anything."""
import contextlib
import io
import json
import pathlib
import re
import tempfile
import unittest

import times

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]

TRX = """<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>{results}</Results>
  <TestDefinitions>{definitions}</TestDefinitions>
</TestRun>"""


def job(name, created, started, completed, conclusion="success"):
    """A job as the API of GitHub describes it; the times are seconds after noon."""
    def at(seconds):
        return None if seconds is None else f"2026-12-31T12:{seconds // 60:02}:{seconds % 60:02}Z"
    return {"name": name, "status": "completed" if completed is not None else "in_progress", "conclusion": conclusion if completed is not None else None,
            "created_at": at(created), "started_at": at(started), "completed_at": at(completed)}


# issue 443
class TimesTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        (self.root / "results").mkdir()
        self.budgets({"run": 600, "jobs": {"tests": 60, "e2e": 300}})

    def budgets(self, content):
        (self.root / "budgets.json").write_text(json.dumps(content), encoding="utf-8")

    def jobs(self, *jobs, name="jobs.json"):
        path = self.root / name
        path.write_text(json.dumps({"total_count": len(jobs), "jobs": list(jobs)}), encoding="utf-8")
        return str(path)

    def trx(self, name, *tests):
        """Tests as (class, method, duration, name of the row)."""
        results = "".join(f'<UnitTestResult testId="{i}" testName="{t[3]}" duration="{t[2]}" outcome="Passed" />' for i, t in enumerate(tests))
        definitions = "".join(f'<UnitTest id="{i}" name="{t[3]}"><TestMethod className="Some.Space.{t[0]}" name="{t[1]}" /></UnitTest>' for i, t in enumerate(tests))
        (self.root / "results" / name).write_text(TRX.format(results=results, definitions=definitions), encoding="utf-8")

    def call(self, *arguments):
        output, errors = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
            try:
                code = times.main(["--budgets", str(self.root / "budgets.json"), *arguments])
            except SystemExit as stop:
                # A text ends the process with 1 and stands in the error output.
                code = stop.code if isinstance(stop.code, int) else print(stop.code, file=errors) or 1
        return code, output.getvalue(), errors.getvalue()

    def run_table(self, *jobs):
        return self.call("run", self.jobs(*jobs), str(self.root / "results"))

    def test_job_over_its_budget_is_marked_and_fails_nothing(self):
        code, output, errors = self.run_table(job("tests", 0, 2, 63), job("e2e (1)", 0, 5, 305))
        self.assertEqual(0, code)
        self.assertIn("| tests | 0:02 | 1:01 | 1:00 | **over** |", output)
        self.assertIn("| e2e (1) | 0:05 | 5:00 | 5:00 |  |", output)
        self.assertEqual("::notice title=Over budget::tests took 1:01, the budget is 1:00.\n", errors)

    def test_run_is_held_against_its_budget_from_the_first_job_to_the_last(self):
        _, output, errors = self.run_table(job("tests", 10, 12, 60), job("e2e (1)", 311, 312, 611))
        self.assertIn("| **whole run** |  | 10:01 | 10:00 | **over** |", output)
        self.assertIn("the whole run took 10:01, the budget is 10:00.", errors)
        self.assertNotIn("**over**", self.run_table(job("tests", 11, 12, 60), job("e2e (1)", 311, 312, 611))[1])

    def test_job_without_a_budget_is_named(self):
        code, output, errors = self.run_table(job("tests", 0, 0, 5), job("new", 0, 0, 5))
        self.assertEqual(0, code)
        self.assertIn("| new | 0:00 | 0:05 | none |  |", output)
        self.assertEqual("::notice title=No budget::new has no budget in budgets.json.\n", errors)

    def test_parts_and_callers_share_the_budget_of_the_job(self):
        _, output, errors = self.run_table(job("verify / e2e (3)", 0, 0, 301), job("tests", 0, 0, 1))
        self.assertIn("| verify / e2e (3) | 0:00 | 5:01 | 5:00 | **over** |", output)
        self.assertIn("verify / e2e (3) took 5:01", errors)

    def test_job_without_an_end_does_not_break_the_table(self):
        code, output, errors = self.run_table(job("tests", 0, 0, 5), job("e2e (1)", 0, 3, None), job("e2e (2)", 0, None, 7, "cancelled"))
        self.assertEqual((0, ""), (code, errors))
        self.assertIn("| e2e (1) | 0:03 | not finished | 5:00 |  |", output)
        self.assertIn("| e2e (2) |  | cancelled | 5:00 |  |", output)

    def test_missing_file_and_missing_directory_end_with_an_error(self):
        for arguments in (("run", str(self.root / "none.json"), str(self.root / "results")), ("run", self.jobs(job("tests", 0, 0, 5)), str(self.root / "none")),
                          ("history", str(self.root / "none.json"))):
            with self.subTest(arguments=arguments):
                code, output, errors = self.call(*arguments)
                self.assertEqual((1, ""), (code, output))
                self.assertRegex(errors, r"^Error: .*none")

    def test_file_that_holds_no_jobs_ends_with_an_error(self):
        for content in ("no json", "{}", '{"jobs": []}'):
            with self.subTest(content=content):
                path = self.root / "broken.json"
                path.write_text(content, encoding="utf-8")
                self.assertEqual(1, self.call("run", str(path), str(self.root / "results"))[0])

    def test_rows_of_a_method_are_added_up_and_the_slowest_comes_first(self):
        self.trx("a.trx", ("First", "Quick", "00:00:01.5000000", "Quick"), ("Second", "Rows", "00:00:02.0000000", "Rows (1)"), ("Second", "Rows", "00:01:02.0000000", "Rows (2)"))
        self.trx("b.trx", ("First", "Other", "00:00:03", "Other"))
        _, output, _ = self.run_table(job("tests", 0, 0, 5))
        methods, classes = output.split("### Test classes")
        self.assertLess(methods.index("| `Second.Rows` | 2 | 64.0 |"), methods.index("| `First.Other` | 1 | 3.0 |"))
        self.assertLess(classes.index("| `Second` | 2 | 64.0 |"), classes.index("| `First` | 2 | 4.5 |"))

    def test_only_the_twenty_slowest_methods_are_listed(self):
        self.trx("a.trx", *((f"Class{i}", f"Method{i}", f"00:00:{i:02}", "x") for i in range(1, 25)))
        methods = self.run_table(job("tests", 0, 0, 5))[1].split("### Test classes")[0]
        self.assertEqual([f"Class{i}.Method{i}" for i in range(24, 4, -1)], re.findall(r"`(Class\d+\.Method\d+)`", methods))

    def test_run_without_results_says_so(self):
        self.assertIn("No test results.", self.run_table(job("tests", 0, 0, 5))[1])

    def test_median_and_percentile_of_a_known_series(self):
        files = [self.jobs(job("tests", 0, 0, seconds), job("e2e (1)", 0, 0, 5), job("e2e (2)", 0, 0, 100 + seconds), name=f"{seconds}.json") for seconds in range(1, 21)]
        code, output, _ = self.call("history", *reversed(files))
        self.assertEqual(0, code)
        # 1 to 20: the middle lies between 10 and 11, and 19 of 20 values are not above 19. Of a job with several parts the slowest one counts.
        self.assertIn("| tests | 20 | 0:10.5 | 0:19 | 0:01 | 0:20 | 1:00 |", output)
        self.assertIn("| e2e | 20 | 1:50.5 | 1:59 | 1:41 | 2:00 | 5:00 |", output)
        self.assertIn("| **whole run** | 20 | 1:50.5 | 1:59 | 1:41 | 2:00 | 10:00 |", output)

    def test_every_job_of_the_workflow_has_a_budget_and_no_other(self):
        workflow = (REPOSITORY / ".github/workflows/verify.yml").read_text(encoding="utf-8")
        named = re.findall(r"^  ([\w-]+):$", workflow.split("\njobs:\n")[1], re.MULTILINE)
        budgets = json.loads((REPOSITORY / "eng/ci/budgets.json").read_text(encoding="utf-8"))
        self.assertEqual(sorted(named), sorted(budgets["jobs"]))


if __name__ == "__main__":
    unittest.main()
