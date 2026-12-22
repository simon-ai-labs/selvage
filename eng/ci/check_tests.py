#!/usr/bin/env python3
"""Checks that every test project really ran: 'dotnet test' also ends with 0 when it finds no test.

  check_tests.py <directory-with-trx> [--elsewhere <TestProject>]... [--tests <directory>]

Every tests/**/*.Tests.csproj needs a result with at least one test, and every test must have passed;
a skipped test is not a passed one. A project that another job runs is named with --elsewhere, so that
a new test project cannot be forgotten in silence. The directory must hold the results of one run only.
Exit code 0 only if nothing is missing.
"""
import argparse
import collections
import pathlib
import sys
import xml.etree.ElementTree as ET

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]


def outcomes(directory):
    """Per test assembly (lower case, as TRX writes it) the number of results per outcome."""
    found = collections.defaultdict(collections.Counter)
    for path in sorted(pathlib.Path(directory).rglob("*.trx")):
        root = ET.parse(path).getroot()  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - reports written by the same run
        assembly = {}
        for test in root.iterfind(".//{*}UnitTest"):
            assembly[test.get("id")] = test.get("storage", "").replace("\\", "/").rsplit("/", 1)[-1].lower().removesuffix(".dll")
        for result in root.iterfind(".//{*}UnitTestResult"):
            # The counters in the summary do not count skipped tests, the single results do.
            found[assembly.get(result.get("testId"), "?")][result.get("outcome", "none")] += 1
    return found


def problems(projects, found, elsewhere):
    listed = [f"--elsewhere names no test project: {name}" for name in sorted(elsewhere - projects)]
    if not projects:
        listed.append("no test project was found")
    for name in sorted(projects - elsewhere):
        counts = found.get(name.lower(), {})
        if not counts:
            listed.append(f"{name}: no test ran")
        listed += [f"{name}: {number} with outcome {outcome}" for outcome, number in sorted(counts.items()) if outcome != "Passed"]
    return listed


def main(arguments=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("directory")
    parser.add_argument("--elsewhere", action="append", default=[])
    parser.add_argument("--tests", default=str(REPOSITORY / "tests"))
    args = parser.parse_args(arguments)

    projects = {path.stem for path in pathlib.Path(args.tests).rglob("*.Tests.csproj")}
    found = outcomes(args.directory)
    listed = problems(projects, found, set(args.elsewhere))
    for name in sorted(projects):
        print(f"{name}: {found.get(name.lower(), {}).get('Passed', 0)} passed{' (run by another job)' if name in args.elsewhere else ''}")
    for problem in listed:
        print(f"Error: {problem}", file=sys.stderr)
    return 1 if listed else 0


if __name__ == "__main__":
    sys.exit(main())
