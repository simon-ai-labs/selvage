#!/usr/bin/env bash
# The acceptance of all samples with the real prover: every unchanged sample is proven, every broken variant refuted with its inputs at its line (AGENTS.md, section 8).
#   bash eng/acceptance/run.sh [models|samples|programs]      without a part all of them, one after the other
# The parts need nothing from each other: the workflow verify runs them on a machine each. Needs the .NET SDK 11, Lean and Python.
set -uo pipefail
cd "$(dirname "$0")/../.."

# models: the library with its conformance cases, and the two pilots, which use the command-line tool of this checkout.
models="Invoice Filing"
# The other two: the small samples, which use the SDK package as a user project does, by the parts that their script knows.
samples="Starter Native Examples Discounts Objects Enums Payments"
programs="Programs Reconciliation Refuted RefutedDebug"
small=samples/Refuted/Acceptance/run.sh

usage() { echo "Usage: run.sh [models|samples|programs]" >&2; exit 2; }
[ $# -le 1 ] || usage
part=${1:-all}
case $part in all|models|samples|programs) ;; *) usage ;; esac

# A sample that is new has to be in exactly one part, or no part runs.
named=$(printf '%s\n' $models $samples $programs | sort)
there=$({ for sample in samples/*/; do basename "$sample"; done; bash "$small" --list; } | sort -u)
if [ "$named" != "$there" ]; then
  echo "Error: eng/acceptance/run.sh has to name every sample in exactly one part. Named and not there, or named twice (<), there and not named (>):" >&2
  diff <(echo "$named") <(echo "$there") | grep '^[<>]' >&2
  exit 1
fi

fail=0
case $part in
  all)
    for each in models samples programs; do bash eng/acceptance/run.sh "$each" || fail=1; done ;;
  models)
    # The pilots call the tool in artifacts/bin, which a fresh checkout does not have.
    dotnet build src/Selvage.Cli -c Release -v q -nologo || exit 1
    # The library with the CIL model and its self-tests: ConformanceExamples.lean, and the cases from the IL tests of the .NET runtime in Conformance.lean.
    (cd proofs && lake build Selvage Selvage.Cil.Conformance Selvage.Program.Conformance) || exit 1
    for sample in $models; do bash "samples/$sample/Acceptance/run.sh" || fail=1; done ;;
  *)
    dotnet pack pack/Selvage.Sdk -c Release -o artifacts/packages -v q -nologo || exit 1
    # Without quotes: one argument for each sample.
    bash "$small" ${!part} || fail=1 ;;
esac
exit $fail
