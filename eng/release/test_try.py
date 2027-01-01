#!/usr/bin/env python3
# issue 456
"""Tests of the two halves of try.ps1: python3 eng/release/test_try.py. Needs pwsh. A program that notes every call and answers like the real ones stands in for dotnet; the packages are tried with the
real prover by the jobs windows and macos."""
import collections
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
BODY = "return total > paid ? checked(total - paid) : 0L;"
# Answers from the source as it is at the call: with the defect a build is refuted, without it proven.
DOTNET = r"""
import json, pathlib, sys
args, here = sys.argv[1:], pathlib.Path.cwd()
with open(LOG, "a") as log:
    log.write(json.dumps(args) + "\n")

def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text)

def judged(project, proven):
    if "return checked(total - paid);" in (here / project / "Amounts.cs").read_text():
        print("Amounts.cs(9,9): error SEL2001: refuted. Input (total = 0, paid = 1)")
        sys.exit(1)
    print(proven)

if args[:2] == ["new", "selvage"]:
    write(here / args[3] / "Amounts.cs", f"namespace {args[3]}; {BODY}")
    write(here / args[3] / "global.json", "{}")
    write(here / args[3] / ".gitignore", "bin")
elif args[:2] == ["new", "classlib"] or args[:2] == ["new", "mstest"]:
    write(here / (args[args.index("-o") + 1] if "-o" in args else args[3]) / "Class1.cs", "")
elif args[:2] == ["tool", "exec"]:
    write(here / "dotnet-tools.json", "{}")
elif args[0] == "build":
    judged(args[1], f"Selvage: all rules of {args[1]} are proven for " + ("net11.0 Release" if "-c" in args else "the optimised form of this build") + "\nproofs were accepted by Lean before this build")
    for name in (".claude", ".agents"):
        if (here / args[1] / name).exists():
            write(here / args[1] / name / "skills/selvage/SKILL.md", "Skill revision: 1")
elif args[0] == "test":
    judged("FromPackage", "passed")
elif args[:3] == ["selvage", "live", "verify"]:
    if (here / "FromPackage/selvage.config").exists():
        sys.exit(4)
    judged("FromPackage", "proven")
elif args[:2] == ["selvage", "verify"]:
    sys.exit(2)
"""


class Halves(unittest.TestCase):
    def run_part(self, *options):
        """The exit code, every call of dotnet, and the output."""
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            (root / "files").mkdir()
            for name in ("Selvage.Templates.9.9.9", "Selvage.9.9.9", "Selvage.Build.9.9.9"):
                (root / "files" / f"{name}.nupkg").write_text("")
            dotnet = root / "bin/dotnet"
            dotnet.parent.mkdir()
            dotnet.write_text(f"#!{shutil.which('python3')}\nLOG, BODY = {str(root / 'log')!r}, {BODY!r}\n{DOTNET}")
            dotnet.chmod(0o755)
            command = "$env:PATH = '{0}' + [IO.Path]::PathSeparator + $env:PATH; & '{1}' -Files '{2}' -Work '{3}' {4}".format(dotnet.parent, ROOT / "eng/release/try.ps1", root / "files", root / "work", " ".join(options))
            run = subprocess.run(["pwsh", "-NoProfile", "-NonInteractive", "-Command", command], capture_output=True, text=True)
            calls = [line.replace(directory, "") for line in (root / "log").read_text().splitlines()] if (root / "log").exists() else []
            return run.returncode, calls, run.stdout + run.stderr

    def test_two_halves_do_what_the_whole_script_does(self):
        code, whole, output = self.run_part()
        self.assertEqual(0, code, output)
        halves = {}
        for part in ("Builds", "Tool"):
            code, halves[part], output = self.run_part("-Part", part)
            self.assertEqual(0, code, output)
        both = collections.Counter(halves["Builds"]) + collections.Counter(halves["Tool"])
        self.assertEqual(collections.Counter(), collections.Counter(whole) - both, "Nothing is left out.")
        self.assertEqual(set(whole), set(both), "Nothing is done that the whole script does not do.")
        # Each half leaves out what makes the other one long.
        self.assertFalse([call for call in halves["Builds"] if re.search(r'"(tool|test|selvage", "(live|accept|approve|verify|doctor))"', call)])
        self.assertFalse([call for call in halves["Tool"] if '"build", "FromTemplate"' in call or '"-c", "Release"' in call])

    def test_each_says_what_it_has_shown(self):
        messages = [self.run_part(*options)[2].splitlines()[-1] for options in ((), ("-Part", "Builds"), ("-Part", "Tool"))]
        self.assertEqual(3, len(set(messages)))
        self.assertIn("proven in Debug and Release", messages[1])
        self.assertNotIn("tool", messages[1])
        self.assertIn("the tool", messages[2])
        self.assertNotIn("Release", messages[2])

    def test_the_package_that_was_built_is_tried(self):
        # --prerelease asks nuget.org too, and takes a newer release that is published there. The files do not hold that one.
        _, calls, _ = self.run_part()
        added = [call for call in calls if call.startswith('["add", "FromPackage"')]
        self.assertEqual(['["add", "FromPackage", "package", "Selvage.Build", "--version", "9.9.9"]'], added)

    def test_unknown_part_is_refused(self):
        code, calls, _ = self.run_part("-Part", "Other")
        self.assertNotEqual(0, code)
        self.assertEqual([], calls)

    def test_workflow_runs_both_halves_on_windows_and_the_whole_on_a_mac(self):
        workflow = (ROOT / ".github/workflows/verify.yml").read_text(encoding="utf-8")
        windows = re.search(r"(?ms)^  windows:\n(.*?)^  \w", workflow)[1]
        self.assertIn("        part: [Builds, Tool]\n", windows)
        self.assertIn("eng\\release\\try.ps1 -Files packages-to-try -Part $env:PART", windows)
        mac = re.search(r"(?ms)^  macos:\n(.*?)^  \w", workflow)[1]
        self.assertIn("eng/release/try.ps1 -Files packages-to-try", mac)
        self.assertNotIn("-Part", mac)


if __name__ == "__main__":
    unittest.main()
