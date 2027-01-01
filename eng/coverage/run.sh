#!/usr/bin/env bash
# Measures the coverage of all test projects and checks the thresholds (90 % lines, 90 % branches).
#
#   eng/coverage/run.sh                  everything on one machine: all tests, then the thresholds
#   eng/coverage/run.sh --unit-only      only the unit tests; coverage is printed, nothing is enforced
#   eng/coverage/run.sh --part <part>    only the tests of one part: unit or e2e-1 to e2e-5
#   eng/coverage/run.sh --check-parts    no tests: checks that the classes named for the parts exist
#   eng/coverage/run.sh --evaluate       no tests: checks the results of all parts in artifacts/coverage
#
# The end-to-end tests need the real verifier (.NET SDK 11, Lean) and fail if it is missing. CI runs the
# parts on machines of their own and then evaluates their results together, because the thresholds apply
# to unit and end-to-end tests together. Whoever runs the parts has to make sure that all six succeeded.
# Run from the repository root. Exit code 0 only if all tests pass and, where they are checked, the
# thresholds are met.
set -u
usage() { echo "Usage: eng/coverage/run.sh [--unit-only | --part unit|e2e-1|e2e-2|e2e-3|e2e-4|e2e-5 | --check-parts | --evaluate]" >&2; exit 2; }
mode=all
part=""
case "${1:-}" in
  "") [ $# -eq 0 ] || usage ;;
  --unit-only) [ $# -eq 1 ] || usage; mode=unit-only ;;
  --part) [ $# -eq 2 ] || usage; mode=part; part=$2 ;;
  --check-parts) [ $# -eq 1 ] || usage; mode=check-parts ;;
  --evaluate) [ $# -eq 1 ] || usage; mode=evaluate ;;
  *) usage ;;
esac
out=artifacts/coverage
min_line=${COVERAGE_MIN_LINE:-90}
min_branch=${COVERAGE_MIN_BRANCH:-90}
# On Windows python3 can be a placeholder of the Microsoft Store that only prints a hint: try it.
python=""
for candidate in python3 python; do "$candidate" -c "" > /dev/null 2>&1 && python=$candidate && break; done
[ -n "$python" ] || { echo "Error: Python is missing." >&2; exit 4; }

unit="tests/Selvage.Tests tests/Selvage.Frontend.Tests tests/Filing/Selvage.Filing.Tests"
e2e="tests/Selvage.E2E.Tests"

# The classes of the first four end-to-end parts. The last part is every class not named here, so a new class always
# runs. The parts are cut so that they take about as long as each other; only BuildTests, one class, takes longer.
e2e_1="BuildTests"
e2e_2="CompilerSkipTests OriginTests OrdinaryRuleTests"
e2e_3="ReferencedMemberTests VerifyTests AliasTests CatalogModeTests ProgramModelTests CallPreconditionTests"
e2e_4="InitTests ReuseTests ReleaseTests CompilerOptionTests DerivationTests CheckTests TimingTests UnchangedTests"
# A class that is named but was renamed would move to the last part, and one named twice would run twice, both unnoticed.
wrong=0
for class in $e2e_1 $e2e_2 $e2e_3 $e2e_4; do
  grep -rqE --include='*.cs' "\bclass $class\b" "$e2e" || { echo "Error: run.sh names $class, which is no class in $e2e." >&2; wrong=1; }
done
for class in $(printf '%s\n' $e2e_1 $e2e_2 $e2e_3 $e2e_4 | sort | uniq -d); do
  echo "Error: run.sh names $class for more than one part." >&2; wrong=1
done
[ $wrong -eq 0 ] || exit 1
[ $mode != check-parts ] || exit 0
filter=""
# The filter of dotnet test for the given classes: joined with | for "one of them", with & for "none of them".
select_classes() {
  local operator=$1 separator=$2 class
  shift 2
  for class in "$@"; do
    [ -z "$filter" ] || filter="$filter$separator"
    filter="${filter}FullyQualifiedName${operator}.${class}."
  done
}

projects="$unit $e2e"
[ $mode = unit-only ] && projects=$unit
[ $mode = evaluate ] && projects=""
if [ $mode = part ]; then
  case "$part" in
    unit) projects=$unit ;;
    # shellcheck disable=SC2086 # one argument per class
    e2e-1) projects=$e2e; select_classes '~' '|' $e2e_1 ;;
    # shellcheck disable=SC2086
    e2e-2) projects=$e2e; select_classes '~' '|' $e2e_2 ;;
    # shellcheck disable=SC2086
    e2e-3) projects=$e2e; select_classes '~' '|' $e2e_3 ;;
    # shellcheck disable=SC2086
    e2e-4) projects=$e2e; select_classes '~' '|' $e2e_4 ;;
    # shellcheck disable=SC2086
    e2e-5) projects=$e2e; select_classes '!~' '&' $e2e_1 $e2e_2 $e2e_3 $e2e_4 ;;
    *) usage ;;
  esac
fi

[ $mode = evaluate ] || rm -rf "$out"
fail=0
for project in $projects; do
  echo "== $project"
  # The console logger names every failed test with its message even at -v q; a TRX file per
  # project keeps the full results next to the coverage files.
  dotnet test "$project" -c Release -nologo -v q ${filter:+--filter "$filter"} \
    --logger "console;verbosity=normal" --logger "trx;LogFilePrefix=$(basename "$project")" \
    --collect "Code Coverage;Format=cobertura" --results-directory "$out" || fail=1
done
[ $fail -eq 0 ] || { echo "Coverage: not evaluated because tests failed." >&2; exit 1; }
# Payments.Tests tests sample code and is not measured; the job tests runs it.
elsewhere="--elsewhere Payments.Tests"
[ $mode = unit-only ] || [ "$part" = unit ] && elsewhere="$elsewhere --elsewhere Selvage.E2E.Tests"
case "$part" in e2e-*) for project in $unit; do elsewhere="$elsewhere --elsewhere $(basename "$project")"; done ;; esac
# shellcheck disable=SC2086 # several options
"$python" eng/ci/check_tests.py "$out" $elsewhere || { echo "Coverage: not evaluated because tests are missing." >&2; exit 1; }

case $mode in
  part) echo "Coverage: recorded for the part $part; the thresholds are checked over all parts together." ;;
  unit-only)
    "$python" eng/coverage/summary.py "$out" --files --min-line 0 --min-branch 0
    echo "Note: measured without end-to-end tests; the thresholds were not checked." ;;
  *) "$python" eng/coverage/summary.py "$out" --files --min-line "$min_line" --min-branch "$min_branch" ;;
esac
