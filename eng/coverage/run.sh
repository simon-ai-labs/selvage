#!/usr/bin/env bash
# Runs the tests of the product with coverage and checks the thresholds (90 % lines, 90 % branches).
#
#   eng/coverage/run.sh                          everything on one machine: all tests, then the thresholds
#   eng/coverage/run.sh --unit-only              only the unit tests; coverage is printed, nothing is enforced
#   eng/coverage/run.sh --part unit [--offline]  only the unit tests; with --offline without a network (Linux, needs sudo)
#   eng/coverage/run.sh --part e2e-<n>           only part <n> of the end-to-end tests, 1 to $e2e_parts
#   eng/coverage/run.sh --evaluate               no tests: checks the results of all parts in artifacts/coverage
#
# The tests of a project run in several processes side by side, because within one process they run one after the other: they call the command-line tool, which changes the console and
# the environment variables of its process. eng/ci/plan.py distributes them by recorded weights. Each process has its own directory in artifacts/coverage with its log, results and coverage.
# The end-to-end tests need the real verifier (.NET SDK 11, Lean) and fail if it is missing. CI runs the parts on machines of their own and then evaluates their results together, because
# the thresholds apply to unit and end-to-end tests together, and only then can be seen that every test ran once.
# Run from the repository root. Exit code 0 only if all tests pass and, where they are checked, the thresholds are met.
set -u
e2e_parts=16
e2e_processes=4
unit_processes=3
usage() { echo "Usage: eng/coverage/run.sh [--unit-only | --part unit [--offline] | --part e2e-<1 to $e2e_parts> | --evaluate]" >&2; exit 2; }
mode=all
part=""
offline=()
case "${1:-}" in
  "") [ $# -eq 0 ] || usage ;;
  --unit-only) [ $# -eq 1 ] || usage; mode=unit-only ;;
  --part)
    [ $# -ge 2 ] || usage
    mode=part; part=$2
    case "$part" in
      unit) [ $# -eq 2 ] || { [ $# -eq 3 ] && [ "$3" = --offline ]; } || usage ;;
      e2e-*) [ $# -eq 2 ] && [[ ${part#e2e-} =~ ^[1-9][0-9]?$ ]] && [ "${part#e2e-}" -le $e2e_parts ] || usage ;;
      *) usage ;;
    esac ;;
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
[ "${3:-}" != --offline ] || offline=("$python" eng/ci/offline.py)

stop() { echo "Error: $1" >&2; exit 1; }
dll() { echo "artifacts/bin/$(basename "$1")/release/$(basename "$1").dll"; }

# The test processes by number, each with the name of its directory.
numbers=()
names=()
start() { # <name> <project> [<filter>]
  mkdir -p "$out/$1"
  # The console logger names every failed test with its message even at -v q; the TRX file keeps the full results.
  ${offline[@]+"${offline[@]}"} dotnet test "$2" -c Release --no-build -nologo -v q ${3:+--filter "$3"} --settings eng/coverage/coverage.runsettings --collect "Code Coverage" \
    --logger "console;verbosity=normal" --logger "trx;LogFileName=$(basename "$2").trx" --results-directory "$out/$1" > "$out/$1/console.log" 2>&1 &
  numbers+=($!)
  names+=("$1")
}
# A background process of a script ignores Ctrl+C.
trap 'kill ${numbers[@]+"${numbers[@]}"} 2> /dev/null' EXIT

# Lists the tests that the built DLL holds and starts them in several processes.
distribute() { # <name of the processes> <project> <weights> <options for plan.py>...
  local process=$1 project=$2 weights=$3 list filters i
  shift 3
  list="$PWD/$out/$(basename "$project").tests.txt"
  dotnet vstest "$(dll "$project")" --ListFullyQualifiedTests "--ListTestsTargetPath:$list" > "$out/list.log" 2>&1 || { cat "$out/list.log" >&2; stop "the tests of $project cannot be listed."; }
  "$python" eng/ci/plan.py "$list" --weights "$weights" "$@" > "$out/$process.filters.txt" || stop "the tests of $project cannot be distributed."
  mapfile -t filters < "$out/$process.filters.txt"
  for i in "${!filters[@]}"; do start "$process-$((i + 1))" "$project" "${filters[$i]}"; done
}

# The DLLs of Selvage as the tests load them. If something rewrites them while several processes use them, the coverage is wrong without a message.
digests() { sha256sum artifacts/bin/Selvage.{Tests,Frontend.Tests,Filing.Tests,E2E.Tests}/release/{Selvage.Frontend,Selvage.Evidence,Selvage.Backend.Lean,Selvage.Reporting,selvage}.dll 2> /dev/null; }

finish() { # waits for every process by its number, because a plain wait hides a failure, and prints the logs one after the other
  local i failed=()
  for i in "${!numbers[@]}"; do
    wait "${numbers[$i]}" || failed+=("${names[$i]}")
    echo "== ${names[$i]}"
    cat "$out/${names[$i]}/console.log"
  done
  numbers=()
  names=()
  [ ${#failed[@]} -eq 0 ] || stop "tests failed in ${failed[*]}; the coverage is not evaluated."
  [ "$(digests)" = "$before" ] || stop "a DLL of Selvage changed while the tests ran, so the coverage cannot be trusted."
}

build() { # <project> [<option>]...
  dotnet build "$@" -c Release -nologo -v q || stop "$1 does not compile."
}

unit_tests() {
  build tests/Selvage.Tests
  build tests/Selvage.Frontend.Tests
  build tests/Filing/Selvage.Filing.Tests
  before=$(digests)
  distribute unit tests/Selvage.Tests eng/ci/unit-weights.tsv --classes --processes $unit_processes
  start unit-frontend tests/Selvage.Frontend.Tests
  start unit-filing tests/Filing/Selvage.Filing.Tests
  finish
}

e2e_tests() { # <options for plan.py>...
  build src/Selvage.Cli
  # Once for the machine and before the tests, as 'selvage init' does it for a user: the library of the machine and a proof directory with a copy of it.
  # Otherwise every test process compiles it for itself, all at the same moment.
  rm -rf artifacts/e2e-library
  dotnet "$(dll src/Selvage.Cli | sed 's:/Selvage.Cli.dll:/selvage.dll:')" init --proofs artifacts/e2e-library --name E2E --lock eng/toolchain.lock.json --library proofs > "$out/library.log" 2>&1 &
  local library=$!
  # With the compiler that the packages have: without native code every start of the tool compiles Roslyn anew.
  build tests/Selvage.E2E.Tests -p:SelvagePrecompiledRoslyn=true
  wait $library || { cat "$out/library.log" >&2; stop "the Lean library was not compiled."; }
  export SELVAGE_E2E_LIBRARY=$PWD/artifacts/e2e-library
  before=$(digests)
  distribute e2e tests/Selvage.E2E.Tests eng/ci/e2e-weights.tsv --processes $e2e_processes "$@"
  finish
}

[ $mode = evaluate ] || { rm -rf "$out"; mkdir -p "$out"; }
elsewhere=(--elsewhere Payments.Tests) # tests sample code and is not measured; the job tests runs it
complete=(--complete Selvage.Tests --complete Selvage.E2E.Tests)
case "$mode$part" in
  all) unit_tests; e2e_tests ;;
  unit-only|partunit)
    unit_tests
    elsewhere+=(--elsewhere Selvage.E2E.Tests)
    complete=(--complete Selvage.Tests) ;;
  parte2e-*)
    e2e_tests --parts $e2e_parts --part "${part#e2e-}"
    elsewhere+=(--elsewhere Selvage.Tests --elsewhere Selvage.Frontend.Tests --elsewhere Selvage.Filing.Tests)
    # The other tests in the list run on the other machines.
    complete=() ;;
esac
"$python" eng/ci/check_tests.py "$out" "${elsewhere[@]}" ${complete[@]+"${complete[@]}"} || stop "tests are missing; the coverage is not evaluated."

case $mode in
  part) echo "Coverage: recorded for the part $part; the thresholds are checked over all parts together." ;;
  unit-only)
    "$python" eng/coverage/summary.py "$out" --files --min-line 0 --min-branch 0
    echo "Note: measured without end-to-end tests; the thresholds were not checked." ;;
  *) "$python" eng/coverage/summary.py "$out" --files --min-line "$min_line" --min-branch "$min_branch" ;;
esac
