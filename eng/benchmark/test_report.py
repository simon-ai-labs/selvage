#!/usr/bin/env python3
"""Tests of the benchmark without a build, a prover or a clock: python eng/benchmark/test_report.py  (issue 374)"""
import copy
import json
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import projects  # noqa: E402
import report  # noqa: E402
from report import Invalid  # noqa: E402

ENVIRONMENT = {k: "x" for k in report.REQUIRED_ENVIRONMENT}
STATUS = {"process": 7, "clients": 1, "waiting": 0, "running": 0, "projects": 1, "memoryBytes": 5, "freshProofs": 2, "keptProofs": 3}


def rule(name, status="Proven", messages=()):
    return {"method": name, "status": status, "messages": list(messages)}


class Percentiles(unittest.TestCase):
    def test_is_a_sample_and_never_a_value_between_two(self):
        self.assertEqual(report.percentile([4, 1, 3, 2], 0.5), 2)
        self.assertEqual(report.percentile([1, 2, 3], 0.5), 2)
        self.assertEqual(report.percentile(range(1, 21), 0.95), 19)
        self.assertEqual(report.percentile([9], 0.95), 9)

    def test_no_samples_are_an_error(self):
        with self.assertRaises(Invalid):
            report.percentile([], 0.5)


class Spans(unittest.TestCase):
    def test_the_phases_add_up_to_the_whole(self):
        self.assertEqual(report.spans([("compile", 0), ("tools", 30), ("jobs", 35)], 100), {"compile": 30, "tools": 5, "jobs": 65})

    def test_a_clock_that_goes_back_is_an_error(self):
        for phases, end in (([("a", 5), ("b", 3)], 9), ([("a", 5)], 4)):
            with self.assertRaises(Invalid):
                report.spans(phases, end)

    def test_parallel_work_is_counted_once(self):
        self.assertEqual(report.busy([(0, 10), (5, 12), (20, 25), (21, 22)]), 17)
        self.assertEqual(report.busy([]), 0)
        with self.assertRaises(Invalid):
            report.busy([(3, 2)])


class Counters(unittest.TestCase):
    def test_only_the_growth_counts(self):
        self.assertEqual(report.difference(STATUS, STATUS | {"freshProofs": 3, "keptProofs": 42}), {"freshProofs": 1, "keptProofs": 39})

    def test_another_process_or_a_smaller_counter_is_an_error(self):
        for after in ({"process": 8}, {"freshProofs": 1}):
            with self.assertRaises(Invalid):
                report.difference(STATUS, STATUS | after)


class Verdicts(unittest.TestCase):
    refuted = rule("M.B", "Refuted", ["Input (a = 1)"])

    def test_the_expected_ones_are_accepted(self):
        report.check_verdict([rule("M.A"), self.refuted], 2, ["B"])
        report.check_verdict([rule("M.A"), rule("M.B")], 2, [])

    def test_everything_else_is_refused(self):
        for rules, expected, broken in (
            ([rule("M.A")], 2, []),  # a rule is missing
            ([rule("M.A"), rule("M.A")], 2, []),  # one stands twice and one is missing
            ([rule("M.A"), rule("M.B", "Unknown")], 2, []),
            ([rule("M.A"), rule("M.B")], 2, ["B"]),  # the broken one was proven
            ([rule("M.A"), self.refuted], 2, []),
            ([rule("M.A"), rule("M.B", "Refuted", ["no idea"])], 2, ["B"]),
            ([rule("M.A"), rule("M.C")], 2, ["B"]),
        ):
            with self.assertRaises(Invalid):
                report.check_verdict(rules, expected, broken)

    def test_reuse_is_exact(self):
        report.check_reuse(1, 39, 1, 39)
        for fresh, kept in ((0, 40), (40, 0), (1, 38)):
            with self.assertRaises(Invalid):
                report.check_reuse(fresh, kept, 1, 39)


class Reports(unittest.TestCase):
    def document(self):
        return report.report(ENVIRONMENT, [report.scenario("one edit", "live", 40, [{"ms": 3}, {"ms": 1}, {"ms": 2}])])

    def test_a_report_can_be_read_again(self):
        document = self.document()
        self.assertEqual(report.read(json.dumps(document)), document)
        self.assertIn("| one edit | live | 40 | 3 | 2 ms | 3 ms |", report.table(document))

    def test_an_invalid_report_is_refused(self):
        def changed(change):
            document = copy.deepcopy(self.document())
            change(document)
            return json.dumps(document)

        for text in ("", "[]", "{}", changed(lambda d: d.update(schema="selvage.benchmark/0")), changed(lambda d: d["environment"].pop("lean")),
                     changed(lambda d: d.update(scenarios=[])), changed(lambda d: d["scenarios"][0].update(medianMs=1)), changed(lambda d: d["scenarios"][0]["samples"][0].pop("ms")),
                     changed(lambda d: d["scenarios"].append(d["scenarios"][0])), changed(lambda d: d["scenarios"][0].update(mode="other"))):
            with self.assertRaises(Invalid, msg=text[:80]):
                report.read(text)

    def test_a_missing_sample_is_an_error_and_no_zero(self):
        for samples in ([], [{"ms": None}], [{"ms": -1}], [{}]):
            with self.assertRaises(Invalid):
                report.scenario("one edit", "live", 40, samples)

    def test_a_stale_tool_is_refused(self):
        report.check_versions({"lean": "v4", "sdk": "11"}, {"lean": "v4"})
        with self.assertRaises(Invalid):
            report.check_versions({"lean": "v3"}, {"lean": "v4"})


class Projects(unittest.TestCase):
    def test_the_same_arguments_give_the_same_text(self):
        self.assertEqual(projects.project(40, projects.KINDS), projects.project(40, projects.KINDS))
        self.assertEqual(projects.project(500)["M.cs"].count("[Verify]"), 500)

    def test_an_edit_changes_one_method_only(self):
        before, after = projects.project(40)["M.cs"].splitlines(), projects.project(40, changed=7)["M.cs"].splitlines()
        self.assertEqual([i for i, (a, b) in enumerate(zip(before, after)) if a != b], [3 + 7 * 7 + 5])
        self.assertNotIn("true ?", projects.project(40)["M.cs"])
        self.assertEqual(projects.project(40, broken=3)["M.cs"].count("true ?"), 1)


if __name__ == "__main__":
    unittest.main()
