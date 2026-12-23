#!/usr/bin/env python3
"""Merges the Cobertura reports of all test projects and checks the thresholds.

  summary.py <directory-with-reports> [--min-line 90] [--min-branch 90] [--files] [--missing <file>]

Handwritten code under ROOTS is counted: src/ and the tested wrapper of the Filing sample. A line counts as covered if any test project reaches it;
for each branching line the best single value of the test projects counts (a conservative
lower bound). A file under ROOTS that no report names fails the check. Exit code 0 if both thresholds
are met, otherwise 1.
"""
import argparse
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET

REPOSITORY = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
# src/ is the toolchain. The wrapper is sample code, but the unit tests of tests/Filing cover it, and moving it
# out of src/ must not take it out of the measurement.
ROOTS = ("src/", "samples/Filing/Selvage.Filing/")
# Files without executable lines, each with the reason.
WITHOUT_CODE = {
    "src/Selvage.Cli/Constants.cs": "only constants; the compiler writes their values into the places that use them",
    "src/Selvage.Cli/HelpText.cs": "only a constant, the text of selvage --help",
}
# A file GlobalUsings.cs has no executable line either. It is left out only as long as every line is such a directive.
GLOBAL_USING = re.compile(r"global using (static )?[\w.]+;")
CONDITION = re.compile(r"\((\d+)/(\d+)\)")


def source_key(path):
    path = path.replace("\\", "/")
    # The root nearest to the file counts; the path before it depends on the machine.
    index = max(("/" + path).rfind("/" + root) for root in ROOTS)
    if index < 0:
        return None
    key = path[index:]
    if "/obj/" in key or "/bin/" in key:
        return None
    # Only files of this repository count: debug information of packages also carries src/ paths.
    return key if os.path.isfile(os.path.join(REPOSITORY, key)) else None


def load(directory):
    lines, branches = {}, {}
    reports = glob.glob(os.path.join(directory, "**", "*.cobertura.xml"), recursive=True)
    for report in reports:
        for cls in ET.parse(report).getroot().iter("class"):  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - reports written by the same run
            key = source_key(cls.get("filename", ""))
            if key is None:
                continue
            file_lines = lines.setdefault(key, {})
            file_branches = branches.setdefault(key, {})
            for line in cls.iter("line"):
                number = int(line.get("number"))
                file_lines[number] = max(file_lines.get(number, 0), int(line.get("hits", "0")))
                match = CONDITION.search(line.get("condition-coverage", ""))
                if match:
                    covered, total = int(match.group(1)), int(match.group(2))
                    seen = file_branches.get(number, (0, total))
                    file_branches[number] = (max(seen[0], covered), max(seen[1], total))
    return len(reports), lines, branches


def only_global_usings(path):
    if os.path.basename(path) != "GlobalUsings.cs":
        return False
    with open(path, encoding="utf-8-sig") as file:
        return all(GLOBAL_USING.fullmatch(line.strip()) for line in file if line.strip())


def missing_sources(lines):
    """Handwritten files under ROOTS that no report names: without this check a file could leave the measurement unnoticed."""
    found = []
    for root in ROOTS:
        if not os.path.isdir(os.path.join(REPOSITORY, root)):
            found.append(root + " (directory does not exist)")
        for directory, names, files in os.walk(os.path.join(REPOSITORY, root)):
            names[:] = [n for n in names if n not in ("bin", "obj")]
            for name in files:
                key = os.path.relpath(os.path.join(directory, name), REPOSITORY).replace("\\", "/")
                if name.endswith(".cs") and key not in lines and key not in WITHOUT_CODE and not only_global_usings(os.path.join(directory, name)):
                    found.append(key)
    return sorted(found)


def percent(covered, total):
    return 100.0 if total == 0 else 100.0 * covered / total


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("directory")
    parser.add_argument("--min-line", type=float, default=90.0)
    parser.add_argument("--min-branch", type=float, default=90.0)
    parser.add_argument("--files", action="store_true", help="print a table per file")
    parser.add_argument("--missing", help="print the uncovered lines of this file (part of the path)")
    args = parser.parse_args()

    count, lines, branches = load(args.directory)
    if count == 0 or not lines:
        print(f"Error: no coverage reports with code under {', '.join(ROOTS)} in '{args.directory}'.", file=sys.stderr)
        return 1

    total_lines = covered_lines = total_branches = covered_branches = 0
    rows = []
    for key in sorted(lines):
        file_total, file_covered = len(lines[key]), sum(1 for hits in lines[key].values() if hits > 0)
        branch_total = sum(total for _, total in branches[key].values())
        branch_covered = sum(covered for covered, _ in branches[key].values())
        total_lines += file_total
        covered_lines += file_covered
        total_branches += branch_total
        covered_branches += branch_covered
        rows.append((key, file_covered, file_total, branch_covered, branch_total))

    if args.files:
        for key, file_covered, file_total, branch_covered, branch_total in rows:
            print(f"{percent(file_covered, file_total):6.1f}%  {percent(branch_covered, branch_total):6.1f}%  "
                  f"{file_total - file_covered:4d} lines, {branch_total - branch_covered:4d} branches open  {key}")
    if args.missing:
        for key in sorted(lines):
            if args.missing.replace("\\", "/") in key:
                open_lines = sorted(number for number, hits in lines[key].items() if hits == 0)
                partial = sorted(number for number, (covered, total) in branches[key].items() if covered < total)
                print(f"{key}\n  Lines: {open_lines}\n  Branches: {partial}")

    line_rate, branch_rate = percent(covered_lines, total_lines), percent(covered_branches, total_branches)
    print(f"Lines:     {line_rate:.1f}% ({covered_lines}/{total_lines}), required {args.min_line:.0f}%")
    print(f"Branches:  {branch_rate:.1f}% ({covered_branches}/{total_branches}), required {args.min_branch:.0f}%")
    missing = missing_sources(lines)
    for key in missing:
        print(f"Not measured: {key}")
    if missing and (args.min_line > 0 or args.min_branch > 0):
        print("Coverage: NOT met, files are missing from the reports.")
        return 1
    if line_rate < args.min_line or branch_rate < args.min_branch:
        print("Coverage: NOT met.")
        return 1
    print("Coverage: met.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
