#!/usr/bin/env python3
"""Measures the ways to have Lean check a proof file (issue 377, ADR-51).

  python eng/benchmark/lean.py --proofs <directory with hull.lean files, such as obj/selvage-Debug/net11-release> [--samples 11] [--out artifacts/benchmark]

lake        what every build does: Lake starts Lean
direct      Lean itself, with the search path that Lake would give it
state       the same with the state of the imports read from a file (--incr-load)
persistent  one process that keeps the imports and checks one file after the other (LeanWorker.lean)

Every way has to give the answer of the first one to the byte, for every file, also right after a file with a wrong proof. A difference ends the run without a report.
"""
import argparse
import glob
import json
import os
import statistics
import subprocess
import sys
import tempfile
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from report import Invalid, percentile  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
PROOFS = os.path.join(os.path.dirname(os.path.dirname(HERE)), "proofs")


def ask(command, environment=None):
    return subprocess.run(command, cwd=PROOFS, env=environment, capture_output=True, text=True, encoding="utf-8").stdout


def header(text):
    """PreparedLean.Header: everything before the first command."""
    kept = []
    for line in text.splitlines(keepends=True):
        if line.strip() and not line.startswith(("import ", "--")):
            break
        kept.append(line)
    return "".join(kept)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--proofs", required=True)
    parser.add_argument("--samples", type=int, default=11)
    parser.add_argument("--out")
    options = parser.parse_args()
    files = sorted(glob.glob(os.path.join(os.path.abspath(options.proofs), "**", "hull.lean"), recursive=True))[:options.samples]
    if len(files) < 2:
        raise Invalid("at least two proof files are needed")
    lean = ask(["lake", "env", "which", "lean"]).strip()
    toolchain = ask(["lake", "env", "lean", "--print-prefix"]).strip()
    lean = os.path.join(toolchain, "bin", "lean") if toolchain else lean
    environment = dict(os.environ, LEAN_PATH=ask(["lake", "env", "printenv", "LEAN_PATH"]).strip())
    with tempfile.TemporaryDirectory(prefix="sl") as work:
        with open(files[0], encoding="utf-8") as f:
            text = f.read()
        with open(os.path.join(work, "header.lean"), "w", encoding="utf-8", newline="") as f:
            f.write(header(text))
        state = os.path.join(work, "header.state")
        begin = time.monotonic()
        ask([lean, "--incr-header-save=" + state, os.path.join(work, "header.lean")], environment)
        prepared = (time.monotonic() - begin) * 1000
        wrong = os.path.join(work, "wrong.lean")
        with open(wrong, "w", encoding="utf-8", newline="") as f:
            # The names of the other files and a false theorem: a way that keeps anything of it would answer differently afterwards.
            f.write(text.replace("theorem ", "theorem leaked : False := by decide\ntheorem ", 1))
        begin = time.monotonic()
        # nosemgrep: python.lang.compatibility.python36.python36-compatibility-Popen2 - the benchmark needs a later Python anyway
        worker = subprocess.Popen([lean, "--run", os.path.join(HERE, "LeanWorker.lean")], cwd=PROOFS, env=environment, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8")

        def persistent(file):
            worker.stdin.write(file + "\n")
            worker.stdin.flush()
            lines = []
            while (line := worker.stdout.readline()) != "END\n":
                if not line:
                    raise Invalid("the persistent process ended")
                lines.append(line)
            return "".join(lines)

        ways = {
            "lake": lambda f: ask(["lake", "env", "lean", "--json", f]), "direct": lambda f: ask([lean, "--json", f], environment),
            "state": lambda f: ask([lean, "--json", "--incr-load=" + state, f], environment), "persistent": persistent,
        }
        persistent(files[0])
        started = (time.monotonic() - begin) * 1000
        taken = {way: [] for way in ways}
        for file in files:
            expected = None
            for way, check in ways.items():
                check(wrong)
                begin = time.monotonic()
                answer = check(file)
                taken[way].append((time.monotonic() - begin) * 1000)
                expected = expected or answer
                if not answer or answer != expected:
                    raise Invalid(f"'{way}' answers differently for {file}:\n{answer}\ninstead of\n{expected}")
        worker.stdin.close()
        worker.wait()
        size = os.path.getsize(state)
    found = {"schema": "selvage.benchmark-lean/1", "lean": ask(["lake", "env", "lean", "--version"]).strip(), "files": len(files), "stateMs": prepared, "stateBytes": size, "workerStartMs": started,
             "ways": {w: {"medianMs": statistics.median_low(v), "p95Ms": percentile(v, 0.95), "samples": v} for w, v in taken.items()}}
    if options.out:
        os.makedirs(options.out, exist_ok=True)
        with open(os.path.join(options.out, "lean.json"), "w", encoding="utf-8") as f:
            json.dump(found, f, indent=1)
    for way, value in found["ways"].items():
        print(f"{way:11} {value['medianMs']:6.0f} ms  p95 {value['p95Ms']:6.0f} ms")
    print(f"state: {prepared:.0f} ms and {size} bytes once; persistent process: {started:.0f} ms until its first answer; the answers are the same for {len(files)} files")


if __name__ == "__main__":
    try:
        main()
    except Invalid as problem:
        sys.exit(f"Error: {problem}")
