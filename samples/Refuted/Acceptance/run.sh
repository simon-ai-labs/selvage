#!/usr/bin/env bash
# Acceptance of the small samples: each unmodified project must be proven completely, and in
# samples/Refuted, which compiles the same files with one defect per method, every single method
# must be refuted with a concrete counterexample (SEL2001 or SEL2003) at its C# line.
# expected.tsv next to this script names every method with its verdict and, if it is refuted, the C# line
# and the inputs; eng/acceptance/check.py compares them with result.json and the log.
# The part RefutedDebug builds samples/Refuted once more without optimisation: the same methods must be refuted with the same inputs at the same lines, and the messages speak of the optimised form (ADR-41).
# Every run keeps its build log and the complete evidence in artifacts/acceptance/<project>.
# Run from the repository root; needs the .NET SDK 11, Lean, Python and the SDK package:
#   dotnet pack pack/Selvage.Sdk -c Release -o artifacts/packages
# Arguments: the parts to run, for example "Enums Refuted"; without arguments all. --list only names them.
set -u
samples="Starter Native Examples Discounts Objects Enums Payments Programs Reconciliation"
if [ "${1:-}" = --list ]; then printf '%s\n' $samples Refuted RefutedDebug; exit 0; fi
expected=samples/Refuted/Acceptance/expected.tsv
root=$(pwd -W 2>/dev/null || pwd)
fail=0
. eng/acceptance/common.sh
# The version of the checkout stays the same between two changes, and NuGet does not look again at a package it already holds in
# that version. These runs therefore have a package folder of their own and take the package anew from artifacts/packages.
export NUGET_PACKAGES=$root/artifacts/acceptance-packages
rm -rf artifacts/acceptance-packages/selvage.sdk
sources() { for s in $samples; do find "samples/$s" -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -not -path '*/proofs/*'; done; }

# A method that is new in the sources but in no expectation must not go unnoticed.
marked=$(sources | xargs grep -hE '^ *\[Verify\]' | wc -l)
listed=$(grep -c "^Refuted$(printf '\t')" "$expected")
[ "$marked" -eq "$listed" ] || { echo "FAIL expected.tsv: $listed methods for Refuted, the sources mark $marked"; fail=1; }

for part in ${*:-$samples Refuted RefutedDebug}; do
  dir=artifacts/acceptance/$part
  rm -rf "$dir"; mkdir -p "$dir"
  if [ "$part" = RefutedDebug ]; then
    # Such a build has its results in a directory with the name of its configuration below SelvageOutput.
    mkdir "$dir/Debug"
    (cd samples/Refuted && dotnet build Refuted.csproj -p:SelvageReuseProofs=false -c Debug -v m -nologo "-p:SelvageOutput=$root/$dir") > "$dir/Debug/build.log" 2>&1
    evaluate "$expected" Refuted "$dir/Debug" "$?" Refuted --optimised
    continue
  fi
  # The projects pin their SDK in global.json, which is found from the working directory.
  (cd "samples/$part" && dotnet build "$part.csproj" -p:SelvageReuseProofs=false -c Release -v m -nologo "-p:SelvageOutput=$root/$dir") > "$dir/build.log" 2>&1
  status=$?
  evaluate "$expected" "$part" "$dir" "$status" "$part"
  if [ "$part" = Reconciliation ] && [ "$status" -eq 0 ]; then
    (cd samples/Reconciliation && dotnet run -c Release --no-build) || fail=1
  fi
done
exit $fail
