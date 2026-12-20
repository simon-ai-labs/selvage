#!/usr/bin/env bash
# Misst die Abdeckung aller Testprojekte und prueft die Schwellen (90 % Zeilen, 90 % Zweige).
#
#   eng/coverage/run.sh [--unit-only]
#
# Ohne Option laufen auch die End-to-End-Tests; sie brauchen den echten Pruefer (.NET SDK 11, Lean,
# LeanCIL) und scheitern, wenn er fehlt. Mit --unit-only wird nur gemessen und nichts erzwungen,
# weil die Schwellen fuer Komponenten- und End-to-End-Tests zusammen gelten.
# Aufruf aus dem Wurzelverzeichnis. Rueckgabecode 0 nur, wenn alle Tests bestehen und die
# Schwellen erreicht sind.
set -u
unit_only=0
[ "${1:-}" = "--unit-only" ] && unit_only=1
out=artifacts/coverage
min_line=${COVERAGE_MIN_LINE:-90}
min_branch=${COVERAGE_MIN_BRANCH:-90}
python=$(command -v python3 || command -v python) || { echo "Fehler: Python fehlt." >&2; exit 4; }

projects="tests/Sizzle.Tests tests/Sizzle.Frontend.Tests tests/Filing/Sizzle.Filing.Tests"
[ $unit_only -eq 0 ] && projects="$projects tests/Sizzle.E2E.Tests"

rm -rf "$out"
fail=0
for project in $projects; do
  echo "== $project"
  dotnet test "$project" -c Release -nologo -v q \
    --collect "Code Coverage;Format=cobertura" --results-directory "$out" || fail=1
done
[ $fail -eq 0 ] || { echo "Abdeckung: nicht ausgewertet, weil Tests gescheitert sind." >&2; exit 1; }

if [ $unit_only -eq 1 ]; then
  "$python" eng/coverage/summary.py "$out" --files --min-line 0 --min-branch 0
  echo "Hinweis: ohne End-to-End-Tests gemessen; die Schwellen wurden nicht geprueft."
else
  "$python" eng/coverage/summary.py "$out" --files --min-line "$min_line" --min-branch "$min_branch"
fi
