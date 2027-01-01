#!/usr/bin/env python3
"""Tests of weights.py: python3 eng/ci/test_weights.py"""
import contextlib
import io
import pathlib
import tempfile
import unittest

import weights

TRX = """<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>{results}</Results>
  <TestDefinitions>{definitions}</TestDefinitions>
</TestRun>"""


# issue 451
class WeightsTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)

    def ran(self, run, tests, assembly="a.tests"):
        """Results of one run as (class, method, seconds)."""
        (self.root / run).mkdir(exist_ok=True)
        results = "".join(f'<UnitTestResult testId="{i}" duration="00:{int(s) // 60:02}:{s % 60:010.7f}" outcome="Passed" />' for i, (_, _, s) in enumerate(tests))
        definitions = "".join(f'<UnitTest id="{i}" storage="/bin/{assembly}.dll"><TestMethod className="{c}" name="{m}" /></UnitTest>' for i, (c, m, _) in enumerate(tests))
        (self.root / run / f"{assembly}.{len(tests)}.trx").write_text(TRX.format(results=results, definitions=definitions), encoding="utf-8")

    def call(self, *options):
        output, errors = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
            code = weights.main(["A.Tests", *options, *(str(path) for path in sorted(self.root.iterdir()))])
        return code, output.getvalue(), errors.getvalue()

    def test_median_over_the_runs_and_a_stable_order(self):
        self.ran("1", [("N.B", "Second", 5), ("N.A", "First", 1)])
        self.ran("2", [("N.A", "First", 90), ("N.B", "Second", 7)])
        self.ran("3", [("N.A", "First", 3), ("N.B", "Second", 6.04)])
        self.assertEqual((0, "N.A.First\t3.0\nN.B.Second\t6.0\n", ""), self.call())

    def test_rows_of_a_method_are_added_up(self):
        self.ran("1", [("N.A", "Rows", 1.5), ("N.A", "Rows", 61)])
        self.assertEqual("N.A.Rows\t62.5\n", self.call()[1])

    def test_whole_classes(self):
        self.ran("1", [("N.A", "One", 1), ("N.A", "Two", 2), ("N.B", "One", 4)])
        self.assertEqual("N.A\t3.0\nN.B\t4.0\n", self.call("--classes")[1])

    def test_other_projects_are_left_out(self):
        self.ran("1", [("N.A", "One", 1)])
        self.ran("1", [("M.B", "One", 1), ("M.B", "Two", 1)], assembly="b.tests")
        self.assertEqual("N.A.One\t1.0\n", self.call()[1])

    def test_nothing_found_is_an_error_and_no_empty_file(self):
        self.ran("1", [("M.B", "One", 1)], assembly="b.tests")
        self.assertEqual((1, "", f"Error: {self.root / '1'} holds no result of A.Tests\n"), self.call())


if __name__ == "__main__":
    unittest.main()
