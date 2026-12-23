# Shared by the acceptance scripts of the samples (samples/*/Acceptance/run.sh); sourced, not run.
# On Windows python3 can be a placeholder of the Microsoft Store that only prints a hint: try it.
python=""
for candidate in python3 python; do "$candidate" -c "" > /dev/null 2>&1 && python=$candidate && break; done
[ -n "$python" ] || { echo "Error: Python is missing." >&2; exit 4; }

# evaluate <expected.tsv> <variant> <output directory> <exit code> <project>: compares the build with every
# single expected method (eng/acceptance/check.py) and remembers a deviation in $fail.
evaluate() {
  if [ -n "${ACCEPTANCE_RECORD:-}" ]; then "$python" eng/acceptance/check.py "$@" --record; return; fi
  "$python" eng/acceptance/check.py "$@" || fail=1
}
