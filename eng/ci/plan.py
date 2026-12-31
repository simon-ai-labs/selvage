#!/usr/bin/env python3
"""Distributes the tests of a project over machines and over processes on each of them.

  plan.py <tests.txt> --weights <file.tsv> [--parts 10 --part 3] [--processes 4] [--classes]

Prints one line per process of the part: the filter for dotnet test. tests.txt is what the built DLL says it holds:
  dotnet vstest <tests.dll> --ListFullyQualifiedTests --ListTestsTargetPath:tests.txt
The weights are seconds per method, or per class with --classes, which keeps the methods of a class in one process; eng/ci/weights.py writes them.

The longest test comes first and goes to the process with the least so far. Every machine makes the same plan from the same two files, so they need not talk to
each other. A test without a weight gets the median and is never left out: check_tests.py --complete looks for the result of every test in the list.
"""
import argparse
import pathlib
import statistics
import sys


def read_weights(path):
    lines = pathlib.Path(path).read_text(encoding="utf-8").splitlines()
    return {name: float(seconds) for name, seconds in (line.split("\t") for line in lines)}


def distribute(weights, processes):
    """The names per process, the longest first; what is equally long is taken by its name."""
    load, names = [0.0] * processes, [[] for _ in range(processes)]
    for name in sorted(weights, key=lambda name: (-weights[name], name)):
        least = load.index(min(load))
        load[least] += weights[name]
        names[least].append(name)
    return names


def expression(names, classes):
    # A class ends with the point before the method. '=' would need every method and more characters than a command line takes.
    return "|".join(f"FullyQualifiedName~{name}." if classes else f"FullyQualifiedName={name}" for name in names)


def main(arguments=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("tests")
    parser.add_argument("--weights", required=True)
    parser.add_argument("--parts", type=int, default=1)
    parser.add_argument("--part", type=int, default=1)
    parser.add_argument("--processes", type=int, default=1)
    parser.add_argument("--classes", action="store_true")
    args = parser.parse_args(arguments)

    # A set, because vstest names some methods with rows more than once.
    tests = set(pathlib.Path(args.tests).read_text(encoding="utf-8-sig").split())
    if not tests or not 1 <= args.part <= args.parts:
        sys.exit(f"Error: {args.tests} names no test, or there is no part {args.part} of {args.parts}.")
    names = {name.rsplit(".", 1)[0] for name in tests} if args.classes else tests
    recorded = read_weights(args.weights)
    for name in sorted(recorded.keys() - names):
        print(f"Weight without a test: {name}", file=sys.stderr)
    usual = statistics.median([recorded[name] for name in names & recorded.keys()] or [1.0])
    for name in sorted(names - recorded.keys()):
        print(f"No weight yet, planned with {usual:.1f} s: {name}", file=sys.stderr)
    weights = {name: recorded.get(name, usual) for name in names}
    share = sum(weights.values()) / (args.parts * args.processes)
    for name in sorted(name for name in names if weights[name] > share):
        print(f"Longer than the share of a process ({share:.0f} s): {name} with {weights[name]:.0f} s", file=sys.stderr)

    planned = distribute(weights, args.parts * args.processes)
    if args.classes:
        for test in sorted(tests):
            found = sum(f"{name}." in test for name in names)
            if found != 1:
                sys.exit(f"Error: {test} would run in {found} processes, because the name of its class ends like the one of another class.")
    # Every n-th process: the longest tests come to different machines. A process without a test is left out, because an empty filter means every test.
    mine = [names for names in planned[args.part - 1::args.parts] if names]
    if not mine:
        sys.exit(f"Error: there is nothing to do for part {args.part}.")
    for names in mine:
        print(expression(names, args.classes))
    return 0


if __name__ == "__main__":
    sys.exit(main())
