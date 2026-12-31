#!/usr/bin/env python3
"""Checks that every test project really ran: 'dotnet test' also ends with 0 when it finds no test.

  check_tests.py <directory-with-trx> [--elsewhere <TestProject>]... [--complete <TestProject>]... [--tests <directory>]

Every tests/**/*.Tests.csproj needs a result with at least one test, and every test must have passed;
a skipped test is not a passed one. A project that another job runs is named with --elsewhere, so that
a new test project cannot be forgotten in silence. The directory must hold the results of one run only.

The tests of a project named with --complete were distributed over several processes (plan.py). Each process leaves the list it was planned with, <TestProject>.tests.txt. All lists have
to be the same, and every test in them needs results from exactly one process.
Exit code 0 only if nothing is missing.
"""
import argparse
import collections
import pathlib
import sys

import trx

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]


def outcomes(results):
    """Per test assembly (lower case, as TRX writes it) the number of results per outcome."""
    found = collections.defaultdict(collections.Counter)
    for result in results:
        # The counters in the summary do not count skipped tests, the single results do.
        found[result.assembly][result.outcome] += 1
    return found


def incomplete(name, directory, results):
    """What is missing if several processes, on one machine or on several, were to run every test of a project once."""
    lists = {frozenset(path.read_text(encoding="utf-8-sig").split()): path for path in sorted(pathlib.Path(directory).rglob(f"{name}.tests.txt"))}
    if len(lists) != 1:
        return [f"{name}: no list of its tests was found" if not lists else f"{name}: the processes were planned with {len(lists)} different lists: {', '.join(map(str, lists.values()))}"]
    [listed] = lists
    ran = collections.defaultdict(set)
    for result in results:
        if result.assembly == name.lower():
            ran[f"{result.type}.{result.method}"].add(result.file)
    return ([f"{name}: {test} has no result" for test in sorted(listed - ran.keys())]
            + [f"{name}: {test} is in no list" for test in sorted(ran.keys() - listed)]
            + [f"{name}: {test} ran in {len(files)} processes" for test, files in sorted(ran.items()) if len(files) > 1])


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
    parser.add_argument("--complete", action="append", default=[])
    parser.add_argument("--tests", default=str(REPOSITORY / "tests"))
    args = parser.parse_args(arguments)

    projects = {path.stem for path in pathlib.Path(args.tests).rglob("*.Tests.csproj")}
    results = list(trx.results(args.directory))
    found = outcomes(results)
    listed = problems(projects, found, set(args.elsewhere))
    for name in args.complete:
        listed += incomplete(name, args.directory, results)
    for name in sorted(projects):
        print(f"{name}: {found.get(name.lower(), {}).get('Passed', 0)} passed{' (run by another job)' if name in args.elsewhere else ''}")
    for problem in listed:
        print(f"Error: {problem}", file=sys.stderr)
    return 1 if listed else 0


if __name__ == "__main__":
    sys.exit(main())
