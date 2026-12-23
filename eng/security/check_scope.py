#!/usr/bin/env python3
"""Checks that a security scan looked at everything it is responsible for.

  check_scope.py semgrep|trivy <report.json>

Both scanners exit with 0 when they find nothing to scan. That must not pass as "no findings".
  semgrep  every tracked C#, Python, shell, workflow and Dockerfile is in the list of scanned files,
           no scan error is reported, and every nosemgrep comment names its rule
  trivy    every project of the solution has a lock file, and every lock file with packages is
           in the report
Run from the repository root. Exit code 0 only if nothing is missing.
"""
import json
import os
import re
import subprocess
import sys

SOURCES = ["*.cs", "*.py", "*.sh", ".github/workflows/*.yml", "eng/docker/Dockerfile.*"]
BARE_EXCEPTION = re.compile(r"(?://|#)\s*nosem(?:grep)?\b(?!:\s*[\w-]+\.[\w.-]+\s+\S)", re.IGNORECASE)


def read(path):
    with open(path, encoding="utf-8-sig") as file:
        return file.read()


def semgrep(report):
    tracked = subprocess.run(["git", "ls-files", "-z", "--", *SOURCES], check=True, capture_output=True, encoding="utf-8")
    expected = [path for path in tracked.stdout.split("\0") if path]
    scanned = {path.replace("\\", "/").removeprefix("./") for path in report["paths"]["scanned"]}
    # Semgrep does not list files without content.
    problems = [f"not scanned: {path}" for path in expected if path not in scanned and os.path.getsize(path) > 0]
    problems += [f"scan error: {error.get('type')} {error.get('path', '')}" for error in report["errors"]]
    for path in expected:
        for number, line in enumerate(read(path).splitlines(), 1):
            if BARE_EXCEPTION.search(line):
                problems.append(f"nosemgrep without rule id and reason: {path}:{number}")
    return len(expected), problems


def trivy(report):
    targets = {result["Target"].replace("\\", "/") for result in report.get("Results", [])}
    projects = re.findall(r'<Project Path="([^"]+)"', read("Selvage.slnx"))
    problems = []
    for project in projects:
        lock = os.path.dirname(project) + "/packages.lock.json"
        if not os.path.isfile(lock):
            problems.append(f"no lock file: {project}")
            continue
        frameworks = json.loads(read(lock))["dependencies"].values()
        packages = any(entry["type"] != "Project" for framework in frameworks for entry in framework.values())
        if packages and lock not in targets:
            problems.append(f"not scanned: {lock}")
    return len(projects), problems


def main():
    if len(sys.argv) != 3 or sys.argv[1] not in ("semgrep", "trivy"):
        print(__doc__, file=sys.stderr)
        return 2
    count, problems = {"semgrep": semgrep, "trivy": trivy}[sys.argv[1]](json.loads(read(sys.argv[2])))
    if count == 0:
        problems.append("nothing to scan was found")
    for problem in problems:
        print(f"Error: {problem}", file=sys.stderr)
    print(f"{sys.argv[1]}: {count} expected, {len(problems)} problems")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
