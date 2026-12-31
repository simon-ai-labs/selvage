#!/usr/bin/env python3
"""Writes the weights that plan.py distributes the tests with: the seconds of each test, the median over several runs.

  weights.py Selvage.E2E.Tests <results-of-one-run>... > eng/ci/e2e-weights.tsv
  weights.py Selvage.Tests --classes <results-of-one-run>... > eng/ci/unit-weights.tsv

Each directory holds the TRX files of one run, for example the artifacts coverage-* of a successful run of verify. A person calls this when the table of the times
(times.py) shows that the parts differ much. No run writes the files: the plan would change from one run to the next. Take runs with as many processes per machine as
planned, because not every test gets slower by the same factor beside others.
"""
import argparse
import collections
import statistics
import sys

import trx


def main(arguments=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("project")
    parser.add_argument("runs", nargs="+")
    parser.add_argument("--classes", action="store_true")
    args = parser.parse_args(arguments)

    series = collections.defaultdict(list)
    for run in args.runs:
        sums = collections.Counter()
        for result in trx.results(run):
            if result.assembly == args.project.lower():
                sums[result.type if args.classes else f"{result.type}.{result.method}"] += result.seconds
        if not sums:
            print(f"Error: {run} holds no result of {args.project}", file=sys.stderr)
            return 1
        for name, seconds in sums.items():
            series[name].append(seconds)
    for name in sorted(series):
        print(f"{name}\t{statistics.median(series[name]):.1f}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
