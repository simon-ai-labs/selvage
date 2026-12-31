#!/usr/bin/env python3
"""Tests of bench.py that need no build: a changed counter is shown, other times are not, and the generated sources still fit the changes."""
import json
import pathlib
import tempfile
import unittest

import bench


def document(commit, seconds, **counters):
    return {"schema": bench.SCHEMA, "commit": commit, "results": [{"subject": "examples-40", "scenario": "incr-body", "seconds": seconds, "counters": {"processes lean": 1, **counters}}]}


class CompareTests(unittest.TestCase):
    def test_a_changed_counter_is_shown(self):
        lines, differs = bench.compare(document("old", 6.0), document("new", 6.0, **{"processes lean": 2, "processes question": 3}))
        self.assertTrue(differs)
        self.assertIn("  * processes lean: 1 -> 2", lines)
        self.assertIn("  * processes question: 0 -> 3", lines)
        self.assertEqual("counters differ", lines[-1])

    def test_another_time_is_no_difference(self):
        lines, differs = bench.compare(document("old", 6.0), document("new", 60.0))
        self.assertFalse(differs)
        self.assertEqual(["old -> new", "examples-40 incr-body: 6.0 s -> 60.0 s", "all counters are the same"], lines)

    def test_a_case_of_one_side_only_is_named(self):
        other = document("new", 1.0)
        other["results"][0]["scenario"] = "full"
        self.assertEqual(["examples-40 full: only in new", "examples-40 incr-body: only in old"], bench.compare(document("old", 1.0), other)[0][1:3])

    def test_another_schema_is_refused(self):
        with self.assertRaises(SystemExit):
            bench.compare({"schema": "other"}, document("new", 1.0))


class CountersTests(unittest.TestCase):
    # issue 461
    def test_rules_that_share_a_process_are_counted_and_not_the_processes(self):
        def rule(proof, *phases):
            return {"proof": proof, "phases": [{"name": name, "processes": number} for name, number in phases]}

        with tempfile.TemporaryDirectory() as name:
            directory = pathlib.Path(name)
            file = directory / bench.PROFILE / "timings.json"
            file.parent.mkdir(parents=True)
            file.write_text(json.dumps({"phases": [{"name": "search", "processes": 1}], "rules": [
                rule("fresh", ("lean", 1), ("probe", 1), ("hints", 1)), rule("fresh", ("lean", 1), ("probe", 0), ("hints", 0)), rule("fresh", ("lean", 1))]}), encoding="utf-8")
            self.assertEqual({"bytes of proof files": 0, "processes lean": 3, "proofs fresh": 3, "rules searched": 2, "rules searched for hints": 2, "verifier": 1}, bench.counters(directory))

    # issue 460
    def test_processes_of_a_call_for_all_rules_are_counted_once(self):
        with tempfile.TemporaryDirectory() as name:
            directory = pathlib.Path(name)
            file = directory / bench.PROFILE / "timings.json"
            file.parent.mkdir(parents=True)
            file.write_text(json.dumps({"phases": [{"name": "second-kernel", "processes": 7}], "rules": [
                {"proof": "fresh", "phases": [{"name": "second-kernel", "processes": number}]} for number in (6, 1)]}), encoding="utf-8")
            self.assertEqual({"bytes of proof files": 0, "processes second-kernel": 7, "proofs fresh": 2, "verifier": 1}, bench.counters(directory))


class SubjectTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = pathlib.Path(directory.name)

    def test_every_change_finds_its_text(self):
        for subject in bench.SUBJECTS:
            for scenario in bench.CHANGES[subject.partition("-")[0]]:
                for name, text in bench.sources(subject).items():
                    (self.directory / name).write_text(text, encoding="utf-8")
                before = {f.name: f.read_text(encoding="utf-8") for f in self.directory.glob("*.cs")}
                changed = bench.change(self.directory, subject, scenario)
                self.assertEqual([changed], [f.name for f in self.directory.glob("*.cs") if f.read_text(encoding="utf-8") != before[f.name]])
                for file in self.directory.glob("*.cs"):
                    file.unlink()

    def test_examples_have_that_many_rules(self):
        self.assertEqual(41, sum(text.count("[Verify]") for text in bench.sources("examples-40").values()))
        for unknown in ("examples-5", "examples-x", "other-1"):
            with self.assertRaises(SystemExit):
                bench.sources(unknown)

    def test_counters_come_from_the_timings(self):
        self.assertEqual({"verifier": 0}, bench.counters(self.directory))
        profile = self.directory / bench.PROFILE
        (profile / "A").mkdir(parents=True)
        (profile / "A" / "hull.lean").write_bytes(b"1234")
        phase = {"name": "lean", "startMs": 0, "ms": 5, "processes": 1}
        (profile / "timings.json").write_text(json.dumps({
            "rules": [{"rule": "A", "proof": "fresh", "why": "program", "phases": [phase, {**phase, "name": "wait", "processes": 0}, {**phase, "name": "probe", "processes": 1}, {**phase, "name": "probe-optimised"}]}, {"rule": "B", "proof": "kept", "phases": []}],
            "phases": [{**phase, "name": "rules", "processes": 7}, {**phase, "name": "search", "processes": 2}, {**phase, "name": "library", "processes": 2}]}), encoding="utf-8")
        self.assertEqual({"bytes of proof files": 4, "processes lean": 1, "processes library": 2, "proofs fresh": 1, "proofs kept": 1, "rules searched": 1, "verifier": 1, "why program": 1}, bench.counters(self.directory))


if __name__ == "__main__":
    unittest.main()
