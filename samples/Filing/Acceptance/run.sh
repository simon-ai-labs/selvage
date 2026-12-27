#!/usr/bin/env bash
# Acceptance of the process pilot: the unmodified project must be proven completely,
# each of the six broken variants must fail with a concrete counterexample (SEL2001) at the C# line.
# expected.tsv next to this script names, for every build, every method with its verdict and, if it is
# refuted, the C# line and the inputs; eng/acceptance/check.py compares them with result.json and the log.
# Every run keeps its own directory artifacts/acceptance/Filing/<variant> with the build log and the
# complete evidence. Run from the repository root; needs the .NET SDK 11, Lean and Python.
set -u
project=samples/Filing/Filing
expected=samples/Filing/Acceptance/expected.tsv
out=artifacts/acceptance/Filing
root=$(pwd -W 2>/dev/null || pwd)
fail=0
. eng/acceptance/common.sh
rm -rf "$out"
# build <variant> [option]...: log and evidence are under $out/<variant>.
build() {
  local variant=$1 dir=$out/$1; shift
  mkdir -p "$dir"
  dotnet build "$project" -p:SelvageReuseProofs=false -c Release -v m -nologo -p:SelvageVerifyOnBuild=true "-p:SelvageOutput=$root/$dir" "$@" > "$dir/build.log" 2>&1
  evaluate "$expected" "$variant" "$dir" $? Filing
}

build Reference
for variant in M1 M2 M3 M4 M5 M6; do build $variant -p:FilingVariant=$variant; done
exit $fail
