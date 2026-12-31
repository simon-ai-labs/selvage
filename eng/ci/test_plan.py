#!/usr/bin/env python3
"""Tests of plan.py and of the parts in the workflow: python3 eng/ci/test_plan.py"""
import contextlib
import io
import pathlib
import random
import re
import tempfile
import unittest

import plan

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]


def matches(expression, name):
    """What the filter of dotnet test does with a name, for the two forms that plan.py writes."""
    def one(term):
        operator, value = re.fullmatch(r"FullyQualifiedName(=|~)([\w.+]+)", term).groups()
        return name == value if operator == "=" else value in name
    return any(one(term) for term in expression.split("|"))


# issue 451
class PlanTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)

    def call(self, tests, weights, *options):
        # The list of vstest starts with a byte order mark.
        (self.root / "tests.txt").write_text("\ufeff" + "".join(f"{name}\r\n" for name in tests), encoding="utf-8")
        (self.root / "weights.tsv").write_text("".join(f"{name}\t{seconds}\n" for name, seconds in weights), encoding="utf-8")
        output, errors = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
            try:
                code = plan.main([str(self.root / "tests.txt"), "--weights", str(self.root / "weights.tsv"), *options])
            except SystemExit as stop:
                code = stop.code if isinstance(stop.code, int) else print(stop.code, file=errors) or 1
        return code, output.getvalue().splitlines(), errors.getvalue()

    def parts(self, tests, weights, parts, processes, *options):
        """Per part the filters of its processes."""
        planned = []
        for part in range(1, parts + 1):
            code, filters, errors = self.call(tests, weights, "--parts", str(parts), "--part", str(part), "--processes", str(processes), *options)
            self.assertEqual(0, code, errors)
            planned.append(filters)
        return planned

    def assert_each_once(self, tests, filters):
        for name in tests:
            self.assertEqual(1, sum(matches(expression, name) for expression in filters), name)

    TESTS = [f"N.Class{i % 7}.Test{i}" for i in range(60)]
    WEIGHTS = [(name, 1 + index % 13) for index, name in enumerate(TESTS)]

    def test_every_method_is_in_exactly_one_process(self):
        planned = self.parts(self.TESTS, self.WEIGHTS, 3, 4)
        self.assertEqual([4, 4, 4], [len(filters) for filters in planned])
        self.assert_each_once(self.TESTS, [expression for filters in planned for expression in filters])

    def test_the_order_of_the_input_does_not_matter(self):
        tests, weights = list(self.TESTS), list(self.WEIGHTS)
        random.Random(451).shuffle(tests)
        random.Random(452).shuffle(weights)
        self.assertEqual(self.parts(self.TESTS, self.WEIGHTS, 3, 4), self.parts(tests, weights, 3, 4))

    def test_the_longest_comes_first_and_to_the_process_with_the_least(self):
        planned = self.parts(["N.A.A", "N.A.B", "N.A.C", "N.A.D"], [("N.A.A", 5), ("N.A.B", 4), ("N.A.C", 3), ("N.A.D", 3)], 1, 2)
        self.assertEqual([["FullyQualifiedName=N.A.A|FullyQualifiedName=N.A.D", "FullyQualifiedName=N.A.B|FullyQualifiedName=N.A.C"]], planned)

    def test_the_longest_methods_are_on_different_machines(self):
        planned = self.parts(["N.A.A", "N.A.B", "N.A.C", "N.A.D"], [("N.A.A", 9), ("N.A.B", 8), ("N.A.C", 1), ("N.A.D", 1)], 2, 2)
        self.assertEqual(["FullyQualifiedName=N.A.A", "FullyQualifiedName=N.A.B"], [filters[0] for filters in planned])

    def test_new_method_is_planned_with_the_median_and_named(self):
        code, filters, errors = self.call(["N.A.A", "N.A.B", "N.A.C", "N.A.New"], [("N.A.A", 10), ("N.A.B", 2), ("N.A.C", 1)], "--processes", "2")
        self.assertEqual(0, code)
        self.assert_each_once(["N.A.A", "N.A.B", "N.A.C", "N.A.New"], filters)
        self.assertIn("No weight yet, planned with 2.0 s: N.A.New", errors)

    def test_weight_of_a_method_that_is_gone_does_no_harm(self):
        with_it, without = self.call(["N.A.A"], [("N.A.A", 1), ("N.A.Gone", 500)]), self.call(["N.A.A"], [("N.A.A", 1)])
        self.assertEqual(without[:2], with_it[:2])
        self.assertIn("Weight without a test: N.A.Gone", with_it[2])

    def test_method_longer_than_the_share_of_a_process_is_named(self):
        errors = self.call(["N.A.A", "N.A.B", "N.A.C"], [("N.A.A", 100), ("N.A.B", 10), ("N.A.C", 10)], "--processes", "2")[2]
        self.assertIn("Longer than the share of a process (60 s): N.A.A with 100 s", errors)
        self.assertNotIn("N.A.B", errors)

    def test_name_that_contains_another_one(self):
        tests = ["N.A.Test", "N.A.TestMore", "N.A.MyTest"]
        self.assert_each_once(tests, self.call(tests, [], "--processes", "3")[1])

    def test_whole_classes_stay_together(self):
        weights = [(f"N.Class{i}", 10 - i) for i in range(6)]
        code, filters, errors = self.call(self.TESTS, weights, "--processes", "3", "--classes")
        self.assertEqual((0, 3), (code, len(filters)), errors)
        self.assert_each_once(self.TESTS, filters)
        self.assertIn("FullyQualifiedName~N.Class0.", filters[0])
        self.assertIn("No weight yet, planned with 7.5 s: N.Class6", errors)

    def test_class_whose_name_ends_like_another_one(self):
        """The filter for a class looks for a part of the name, so N.B. would also find M.N.B."""
        code, filters, errors = self.call(["N.B.Test", "M.N.B.Test"], [], "--processes", "2", "--classes")
        self.assertEqual((1, []), (code, filters))
        self.assertIn("Error: M.N.B.Test would run in 2 processes", errors)

    def test_empty_process_would_run_every_test(self):
        self.assertEqual((0, 1), (lambda run: (run[0], len(run[1])))(self.call(["N.A.A"], [], "--processes", "4")))
        code, filters, errors = self.call(["N.A.A"], [], "--processes", "1", "--parts", "2", "--part", "2")
        self.assertEqual((1, []), (code, filters))
        self.assertIn("Error: there is nothing to do for part 2", errors)

    def test_list_without_a_test_and_a_part_that_does_not_exist(self):
        self.assertEqual(1, self.call([], [])[0])
        for part in ("0", "3"):
            self.assertEqual(1, self.call(["N.A.A", "N.A.B"], [], "--parts", "2", "--part", part)[0])

    def test_method_that_is_listed_twice_runs_once(self):
        """vstest names some methods with rows more than once."""
        self.assertEqual(self.call(["N.A.A", "N.A.B"], [], "--processes", "2"), self.call(["N.A.A", "N.A.B", "N.A.A"], [], "--processes", "2"))


class WorkflowTests(unittest.TestCase):
    WORKFLOW = (REPOSITORY / ".github/workflows/verify.yml").read_text(encoding="utf-8")
    SCRIPT = (REPOSITORY / "eng/coverage/run.sh").read_text(encoding="utf-8")

    # issue 451: the workflow starts every part that the script plans, and no other
    def test_the_workflow_runs_every_part(self):
        parts = int(re.search(r"^e2e_parts=(\d+)$", self.SCRIPT, re.MULTILINE)[1])
        matrix = re.search(r"^        part: \[([\d, ]+)\]$", self.WORKFLOW, re.MULTILINE)[1]
        self.assertEqual(list(range(1, parts + 1)), [int(number) for number in matrix.split(", ")])
        self.assertIn('run: bash eng/coverage/run.sh --part "e2e-$PART"', self.WORKFLOW)

    # issue 453
    def test_the_unit_tests_run_in_one_job_only(self):
        self.assertEqual(1, len(re.findall(r"run\.sh --part unit|dotnet test tests/Selvage\.(?:Frontend\.)?Tests", self.WORKFLOW)))

    # issue 451, issue 453: a name without a test would mean that the file is not refreshed after a test was renamed; that costs time and no test
    def test_the_recorded_weights_are_sorted_and_named_once(self):
        for name in ("e2e", "unit"):
            with self.subTest(file=name):
                names = [line.split("\t")[0] for line in (REPOSITORY / f"eng/ci/{name}-weights.tsv").read_text(encoding="utf-8").splitlines()]
                self.assertEqual(sorted(set(names)), names)


if __name__ == "__main__":
    unittest.main()
