#!/usr/bin/env python3
"""Measures the time and the size of the proof library and of two samples, and prints one row for the table in docs/library-size.md.

Run by hand from the repository root, after each issue that changes the library or the generated proofs. It is no gate: no time ever fails anything.

    python3 eng/perf/library.py "#566"            on a machine that does nothing else
    python3 eng/perf/library.py "#566" --sizes    sizes and counts only; they do not depend on what else the machine does

The library is compiled from nothing in a copy below artifacts/perf, so that the one of the checkout stays. The samples run as in the acceptance, with the library
compiled before. Needs the .NET SDK, Lean and Python on Linux or a Mac.
"""
import argparse
import os
import pathlib
import re
import shutil
import subprocess
import sys
import time

ROOT = pathlib.Path(__file__).resolve().parents[2]
SAMPLES = ["Programs", "Examples"]
COLUMNS = ["After", "Commit", "Library", "Processor time", "Lines of Lean", "Compiled", "Jobs", "Programs", "Its proofs", "Examples", "Its proofs"]
HEADER = ["| " + " | ".join(COLUMNS) + " |", "|---|---|" + "---:|" * (len(COLUMNS) - 2)]
NONE = "–"


def files(directory, pattern="*"):
    return [f for f in directory.rglob(pattern) if f.is_file()]


def size(directory):
    return sum(f.stat().st_size for f in files(directory))


def lines(package):
    """Lines of the Lean sources of the package, without what Lake keeps there."""
    return sum(len(f.read_text(encoding="utf-8").splitlines()) for f in files(package, "*.lean") if ".lake" not in f.relative_to(package).parts)


def jobs(output):
    found = re.search(r"^Build completed successfully \((\d+) jobs\)", output, re.MULTILINE)
    if not found:
        raise SystemExit("library.py: lake build Selvage did not say how many jobs it had")
    return int(found.group(1))


def proofs(directory):
    """How many proof files a sample has, and their bytes."""
    found = files(directory, "hull.lean")
    if not found:
        raise SystemExit(f"library.py: no proofs in {directory}")
    return len(found), sum(f.stat().st_size for f in found)


def row(name, commit, sizes, times):
    """One row of the table. Without times it says so; nothing is estimated."""
    def every(position, digits):
        return ", ".join(f"{run[position]:.{digits}f}" for run in times["library"]) + " s" if times else NONE
    cells = [name, f"`{commit}`", every(0, 1), every(1, 0), f"{sizes['lines']:,}", f"{sizes['compiled'] / 1e6:.1f} MB", str(sizes["jobs"])]
    for sample in SAMPLES:
        count, length = sizes["samples"][sample]
        cells += [f"{times['samples'][sample]:.1f} s" if times else NONE, f"{count} rules, {length:,} bytes"]
    return "| " + " | ".join(cells) + " |"


def run(*command, directory=ROOT):
    """Runs a command to its end. Returns its output, the seconds and the processor time in user mode of everything it started."""
    before, start = os.times().children_user, time.monotonic()
    done = subprocess.run(command, cwd=directory, capture_output=True, text=True)
    seconds = time.monotonic() - start
    if done.returncode != 0:
        sys.stderr.write(done.stdout + done.stderr)
        raise SystemExit(f"library.py: {' '.join(command)} failed")
    return done.stdout, seconds, os.times().children_user - before


def measure(runs):
    package = ROOT / "artifacts/perf/library"
    times = {"library": [], "samples": {}}
    for _ in range(runs):
        shutil.rmtree(package, ignore_errors=True)
        shutil.copytree(ROOT / "proofs", package, ignore=shutil.ignore_patterns(".lake", "SelvageGenerated"))
        output, seconds, processor = run("lake", "build", "Selvage", directory=package)
        times["library"].append((seconds, processor))
    sizes = {"lines": lines(package), "compiled": size(package / ".lake/build"), "jobs": jobs(output), "samples": {}}
    run("dotnet", "pack", "pack/Selvage.Sdk", "-c", "Release", "-o", "artifacts/packages", "-v", "q", "-nologo")
    # The first sample compiles the library of the machine if it is not there, so it is not measured.
    run("bash", "samples/Refuted/Acceptance/run.sh", "Starter")
    for sample in SAMPLES:
        times["samples"][sample] = run("bash", "samples/Refuted/Acceptance/run.sh", sample)[1]
        sizes["samples"][sample] = proofs(ROOT / "artifacts/acceptance" / sample)
    return sizes, times


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("name", help="the issue, as it stands in the first column")
    parser.add_argument("--sizes", action="store_true", help="leave the times out")
    parser.add_argument("--runs", type=int, default=3, help="how often the library is compiled")
    arguments = parser.parse_args()
    if arguments.runs < 1:
        parser.error("--runs needs a number from 1 on")
    sizes, times = measure(1 if arguments.sizes else arguments.runs)
    commit = subprocess.run(["git", "rev-parse", "--short", "HEAD"], cwd=ROOT, capture_output=True, text=True, check=True).stdout.strip()
    print("\n".join([*HEADER, row(arguments.name, commit, sizes, None if arguments.sizes else times)]))


if __name__ == "__main__":
    main()
