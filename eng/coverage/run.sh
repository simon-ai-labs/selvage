#!/usr/bin/env bash
# Measures the coverage of all test projects and checks the thresholds (90 % lines, 90 % branches).
#
#   eng/coverage/run.sh [--unit-only]
#
# Without an option the end-to-end tests run as well; they need the real verifier (.NET SDK 11, Lean)
# and fail if it is missing. With --unit-only coverage is only measured and nothing is
# enforced, because the thresholds apply to component and end-to-end tests together.
# Run from the repository root. Exit code 0 only if all tests pass and the
# thresholds are met.
set -u
unit_only=0
[ "${1:-}" = "--unit-only" ] && unit_only=1
out=artifacts/coverage
min_line=${COVERAGE_MIN_LINE:-90}
min_branch=${COVERAGE_MIN_BRANCH:-90}
# On Windows python3 can be a placeholder of the Microsoft Store that only prints a hint: try it.
python=""
for candidate in python3 python; do "$candidate" -c "" > /dev/null 2>&1 && python=$candidate && break; done
[ -n "$python" ] || { echo "Error: Python is missing." >&2; exit 4; }

projects="tests/Selvage.Tests tests/Selvage.Frontend.Tests tests/Filing/Selvage.Filing.Tests"
[ $unit_only -eq 0 ] && projects="$projects tests/Selvage.E2E.Tests"

rm -rf "$out"
fail=0
for project in $projects; do
  echo "== $project"
  # The console logger names every failed test with its message even at -v q; a TRX file per
  # project keeps the full results next to the coverage files.
  dotnet test "$project" -c Release -nologo -v q \
    --logger "console;verbosity=normal" --logger "trx;LogFilePrefix=$(basename "$project")" \
    --collect "Code Coverage;Format=cobertura" --results-directory "$out" || fail=1
done
[ $fail -eq 0 ] || { echo "Coverage: not evaluated because tests failed." >&2; exit 1; }
# Payments.Tests tests sample code and is not measured; the job tests runs it.
elsewhere="--elsewhere Payments.Tests"
[ $unit_only -eq 1 ] && elsewhere="$elsewhere --elsewhere Selvage.E2E.Tests"
"$python" eng/ci/check_tests.py "$out" $elsewhere || { echo "Coverage: not evaluated because tests are missing." >&2; exit 1; }

if [ $unit_only -eq 1 ]; then
  "$python" eng/coverage/summary.py "$out" --files --min-line 0 --min-branch 0
  echo "Note: measured without end-to-end tests; the thresholds were not checked."
else
  "$python" eng/coverage/summary.py "$out" --files --min-line "$min_line" --min-branch "$min_branch"
fi
