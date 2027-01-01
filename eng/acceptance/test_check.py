#!/usr/bin/env python3
"""Tests of the acceptance evaluator with invented builds: python eng/acceptance/test_check.py

They need neither Lean nor .NET. Every case below has the same number of messages as the accepted one
unless the case is about an additional message.
"""
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import check  # noqa: E402

FIRST, SECOND = "System.Int64 N.T::First(System.Int64,N.Light)", "System.Boolean N.T::Second(System.Boolean)"
EXPECTED = {FIRST: ("refuted", "T.cs:8", "a = -1, b = Red (0)"), SECOND: ("refuted", "T.cs:20", "x = false")}
PROVEN = {FIRST: ("proven", "-", "-"), SECOND: ("proven", "-", "-")}


def error(title, line, shown, file="T.cs"):
    return f"C:\\w\\{file}({line},9): error SEL2001: Method {title} is refuted. Input ({shown}): the DLL returns 1, expected 2. [C:\\w\\P.csproj::TargetFramework=net11.0]"


def result(status="Refuted", released=False, code=2, args=(["-1", "0"], ["false"])):
    entries = [{"rule": f"R{i}", "title": check.title_of(s), "status": status, "code": "SEL2001", "subject": {"signature": s}, "counterexample": {"args": a}}
               for i, (s, a) in enumerate(zip((FIRST, SECOND), args))]
    return {"exitCode": code, "released": released, "results": entries, "problems": []}


LOG = "\n".join([error("First", 8, "a = -1, b = Red (0)"), error("Second", 20, "x = false"),
                 "C:\\w\\Selvage.Build.targets(33,5): error SEL2000: Selvage: at least one rule is refuted. [C:\\w\\P.csproj]"])


class RefutedBuild(unittest.TestCase):
    def deviations(self, expected=None, outcome=None, log=LOG, exit_code=1):
        return check.compare(EXPECTED if expected is None else expected, result() if outcome is None else outcome, log, exit_code, "P")

    def test_expected_build_is_accepted_even_if_msbuild_repeats_the_errors(self):
        self.assertEqual([], self.deviations())
        self.assertEqual([], self.deviations(log=LOG + "\n  " + LOG))

    def test_message_names_the_form_that_was_verified(self):  # issue 364
        optimised = LOG.replace("): the DLL ", "): the optimised form ")
        self.assertEqual([], check.compare(EXPECTED, result(), optimised, 1, "P", "the optimised form"))
        self.assertTrue(check.compare(EXPECTED, result(), LOG, 1, "P", "the optimised form"))
        self.assertTrue(self.deviations(log=optimised))

    def test_call_diagnostic_must_match_result_and_site(self):
        doc = result()
        doc["results"][0]["code"] = "SEL2003"
        call = LOG.replace("SEL2001", "SEL2003", 1).replace("returns 1, expected 2.", "violates the precondition of Fee.", 1)
        self.assertEqual([], check.compare(EXPECTED, doc, call, 1, "P"))
        self.assertTrue(check.compare(EXPECTED, doc, LOG, 1, "P"))
        self.assertTrue(check.compare(EXPECTED, doc, call.replace("(8,9)", "(9,9)"), 1, "P"))

    def test_wrong_expected_line_is_rejected(self):
        problems = self.deviations(expected={**EXPECTED, FIRST: ("refuted", "T.cs:9", "a = -1, b = Red (0)")})
        self.assertTrue(any("does not report T.cs:9" in p for p in problems), problems)

    def test_missing_expected_method_is_rejected(self):
        third = "System.Int64 N.T::Third(System.Int64)"
        problems = self.deviations(expected={FIRST: EXPECTED[FIRST], third: ("refuted", "T.cs:20", "x = false")})
        self.assertIn(f"{third}: no result", problems)
        self.assertTrue(any(p.startswith(SECOND) for p in problems), problems)

    def test_location_in_another_file_is_rejected(self):
        self.assertTrue(self.deviations(log=LOG.replace("T.cs(20", "U.cs(20")))

    def test_swapped_methods_are_rejected(self):
        self.assertTrue(self.deviations(log=LOG.replace("First", "X").replace("Second", "First").replace("X", "Second")))

    def test_inputs_of_a_rule_about_objects_name_their_place(self):
        shown = "this = new, this._total = 5, this._mode = Red (0)"
        expected = {**EXPECTED, FIRST: ("refuted", "T.cs:8", shown)}
        args = (["this = new", "this._total = 5", "this._mode = Red (0)"], ["false"])
        log = LOG.replace("a = -1, b = Red (0)", shown)
        self.assertEqual([], self.deviations(expected=expected, outcome=result(args=args), log=log))
        other = (["this = new", "this._total = 6", "this._mode = Red (0)"], ["false"])
        self.assertTrue(any("counterexample" in p for p in self.deviations(expected=expected, outcome=result(args=other), log=log)))

    def test_a_constructor_is_named_by_its_class(self):  # issue 354
        signature = "System.Void N.Wallet::.ctor(System.Int64)"
        expected = {signature: ("refuted", "T.cs:8", "cents = -1")}
        outcome = result(args=(["cents = -1"],))
        outcome["results"][0]["subject"]["signature"] = signature
        self.assertEqual([], self.deviations(expected=expected, outcome=outcome, log=error("Wallet (constructor)", 8, "cents = -1")))
        self.assertTrue(self.deviations(expected=expected, outcome=outcome, log=error("Purse (constructor)", 8, "cents = -1")))

    def test_a_comma_in_a_collection_or_a_text_separates_no_inputs(self):  # issue 117
        shown = 'map = {["a, b"] = -2, ["}"] = 1}, set = {1, 2}, text = "x, \\", y = 2"'
        expected = {**EXPECTED, FIRST: ("refuted", "T.cs:8", shown)}
        args = (['map = {["a, b"] = -2, ["}"] = 1}', "set = {1, 2}", 'text = "x, \\", y = 2"'], ["false"])
        log = LOG.replace("a = -1, b = Red (0)", shown)
        self.assertEqual([], self.deviations(expected=expected, outcome=result(args=args), log=log))
        other = ([args[0][0], "set = {1, 3}", args[0][2]], ["false"])
        self.assertTrue(any("counterexample" in p for p in self.deviations(expected=expected, outcome=result(args=other), log=log)))

    def test_other_inputs_are_rejected(self):
        self.assertTrue(self.deviations(log=LOG.replace("a = -1", "a = -2")))
        self.assertTrue(any("counterexample" in p for p in self.deviations(outcome=result(args=(["-2", "0"], ["false"])))))
        self.assertTrue(any("counterexample" in p for p in self.deviations(outcome=result(args=(["-1"], ["false"])))))

    def test_further_errors_are_rejected(self):
        for line in ("C:\\w\\T.cs(3,1): error CS0103: Unknown name [C:\\w\\P.csproj]", "Selvage : error SEL4002: x", "MSBUILD : error MSB1009: x",
                     "C:\\w\\T.cs(8,9): error SEL3001: Method First is not proven. x [C:\\w\\P.csproj]"):
            self.assertTrue(any("further error" in p for p in self.deviations(log=LOG + "\n" + line)), line)

    def test_second_message_for_a_method_is_rejected(self):
        self.assertTrue(any("not expected" in p for p in self.deviations(log=LOG + "\n" + error("First", 12, "a = -1, b = Red (0)"))))

    def test_duplicate_result_and_problem_of_the_run_are_rejected(self):
        twice = result()
        twice["results"].append(twice["results"][0])
        self.assertIn(f"{FIRST}: more than one result", self.deviations(outcome=twice))
        self.assertTrue(self.deviations(outcome={**result(), "problems": ["SEL4013: x"]}))

    def test_other_verdict_is_rejected(self):
        self.assertTrue(any("expected refuted" in p for p in self.deviations(outcome=result(status="Unknown"))))

    def test_successful_or_released_build_is_rejected(self):
        self.assertTrue(self.deviations(exit_code=0))
        self.assertTrue(self.deviations(outcome=result(released=True)))
        self.assertTrue(self.deviations(outcome=result(code=4)))


class ProvenBuild(unittest.TestCase):
    LOG = "  Selvage: all rules of P are proven for C:\\w\\P.dll."

    def deviations(self, outcome=None, log=LOG, exit_code=0, expected=None):
        return check.compare(PROVEN if expected is None else expected, outcome or result("Proven", True, 0), log, exit_code, "P")

    def test_expected_build_is_accepted(self):
        self.assertEqual([], self.deviations())

    def test_anything_else_is_rejected(self):
        self.assertTrue(self.deviations(exit_code=1))
        self.assertTrue(self.deviations(log=""))
        self.assertTrue(self.deviations(outcome=result("Proven", False, 0)))
        self.assertTrue(self.deviations(outcome=result("Refuted", True, 0)))
        self.assertTrue(self.deviations(expected={FIRST: PROVEN[FIRST]}))
        self.assertTrue(self.deviations(expected={**PROVEN, "System.Int64 N.T::Third()": ("proven", "-", "-")}))


class ExpectedFile(unittest.TestCase):
    def read(self, *lines, variant="V"):
        with tempfile.TemporaryDirectory() as directory:
            path = os.path.join(directory, "expected.tsv")
            with open(path, "w", encoding="utf-8") as file:
                file.write("\n".join(lines) + "\n")
            return check.read_expected(path, variant)

    def test_lines_of_the_variant_are_read(self):
        methods, problems = self.read("# comment", "V\tS\trefuted\tT.cs:1\tx = 1", "W\tS\tproven\t-\t-")
        self.assertEqual(({"S": ("refuted", "T.cs:1", "x = 1")}, []), (methods, problems))

    def test_unusable_file_is_a_problem(self):
        self.assertTrue(self.read("W\tS\tproven\t-\t-")[1])
        self.assertTrue(self.read("V\tS\tproven\t-\t-", "V\tS\tproven\t-\t-")[1])
        self.assertTrue(self.read("V\tS\tmaybe\t-\t-")[1])
        self.assertTrue(self.read("V S proven")[1])


if __name__ == "__main__":
    unittest.main()
