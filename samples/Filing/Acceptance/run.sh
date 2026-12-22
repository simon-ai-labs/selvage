#!/usr/bin/env bash
# Acceptance of the process pilot: the unmodified project must be proven completely,
# each of the six broken variants must fail with a concrete counterexample (SIZ2001).
# Every run keeps its own directory artifacts/acceptance/Filing/<variant> with the build log and the
# complete evidence. Run from the repository root; needs the .NET SDK 11 and Lean.
set -u
project=samples/Filing/Filing
out=artifacts/acceptance/Filing
root=$(pwd -W 2>/dev/null || pwd)
fail=0
rm -rf "$out"
# build <variant> [option]...: exit code of the build; log and evidence are under $out/<variant>.
build() {
  local dir=$out/$1; shift
  mkdir -p "$dir"
  dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true "-p:SizzleOutput=$root/$dir" "$@" > "$dir/build.log" 2>&1
}

build Reference; code=$?
if [ $code -eq 0 ] && grep -q '"released": true' "$out/Reference/net11-release/result.json" && grep -q "Sizzle: all rules of Filing" "$out/Reference/build.log"
then echo "ok   Filing: all rules proven"
else echo "FAIL Filing: not completely proven (code $code)"; grep -E "SIZ[0-9]+" "$out/Reference/build.log" | sort -u; fail=1; fi

for variant in M1 M2 M3 M4 M5 M6; do
  method=Decide
  build $variant -p:FilingVariant=$variant; code=$?
  line=$(grep -m1 "error SIZ2001: Method $method is refuted" "$out/$variant/build.log")
  if [ $code -ne 0 ] && grep -q "Input (" <<<"$line" && grep -q '"status": "Refuted"' "$out/$variant/net11-release/result.json"
  then echo "ok   $variant refuted: ${line#*SIZ2001: }" | cut -c1-320
  else echo "FAIL $variant: $method has no counterexample (code $code)"; grep -E "SIZ[0-9]+" "$out/$variant/build.log" | sort -u; fail=1; fi
done
exit $fail
