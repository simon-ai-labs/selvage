#!/usr/bin/env python3
"""Fasst die Cobertura-Berichte aller Testprojekte zusammen und prueft die Schwellen.

  summary.py <verzeichnis-mit-berichten> [--min-line 90] [--min-branch 90] [--files] [--missing <datei>]

Gezaehlt wird handgeschriebener Code unter src/. Eine Zeile gilt als abgedeckt, wenn ein Testprojekt
sie erreicht; je Verzweigungszeile zaehlt der beste Einzelwert der Testprojekte (eine vorsichtige
Untergrenze). Rueckgabecode 0, wenn beide Schwellen erreicht sind, sonst 1.
"""
import argparse
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET

CONDITION = re.compile(r"\((\d+)/(\d+)\)")


def source_key(path):
    path = path.replace("\\", "/")
    index = path.rfind("/src/")
    if index < 0 and not path.startswith("src/"):
        return None
    key = path[index + 1:] if index >= 0 else path
    return None if "/obj/" in key or "/bin/" in key else key


def load(directory):
    lines, branches = {}, {}
    reports = glob.glob(os.path.join(directory, "**", "*.cobertura.xml"), recursive=True)
    for report in reports:
        for cls in ET.parse(report).getroot().iter("class"):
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


def percent(covered, total):
    return 100.0 if total == 0 else 100.0 * covered / total


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("directory")
    parser.add_argument("--min-line", type=float, default=90.0)
    parser.add_argument("--min-branch", type=float, default=90.0)
    parser.add_argument("--files", action="store_true", help="Tabelle je Datei ausgeben")
    parser.add_argument("--missing", help="nicht abgedeckte Zeilen dieser Datei ausgeben (Teil des Pfads)")
    args = parser.parse_args()

    count, lines, branches = load(args.directory)
    if count == 0 or not lines:
        print(f"Fehler: keine Abdeckungsberichte mit Code unter src/ in '{args.directory}'.", file=sys.stderr)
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
                  f"{file_total - file_covered:4d} Zeilen, {branch_total - branch_covered:4d} Zweige offen  {key}")
    if args.missing:
        for key in sorted(lines):
            if args.missing.replace("\\", "/") in key:
                open_lines = sorted(number for number, hits in lines[key].items() if hits == 0)
                partial = sorted(number for number, (covered, total) in branches[key].items() if covered < total)
                print(f"{key}\n  Zeilen: {open_lines}\n  Zweige: {partial}")

    line_rate, branch_rate = percent(covered_lines, total_lines), percent(covered_branches, total_branches)
    print(f"Zeilen:  {line_rate:.1f}% ({covered_lines}/{total_lines}), verlangt {args.min_line:.0f}%")
    print(f"Zweige:  {branch_rate:.1f}% ({covered_branches}/{total_branches}), verlangt {args.min_branch:.0f}%")
    if line_rate < args.min_line or branch_rate < args.min_branch:
        print("Abdeckung: NICHT erreicht.")
        return 1
    print("Abdeckung: erreicht.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
