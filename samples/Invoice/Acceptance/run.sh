#!/usr/bin/env bash
# Acceptance of the invoice pilot: the unmodified project must be proven completely,
# each broken variant must fail with a concrete counterexample (SIZ2001) at the C# line.
# Every run keeps its own directory artifacts/acceptance/Invoice/<variant> with the build log and the
# complete evidence. Run from the repository root; needs the .NET SDK 11 and Lean.
set -u
project=samples/Invoice/Invoice
out=artifacts/acceptance/Invoice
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
if [ $code -eq 0 ] && grep -q '"released": true' "$out/Reference/net11-release/result.json" && grep -q "Sizzle: all rules of Invoice" "$out/Reference/build.log"
then echo "ok   Invoice: all rules proven"
else echo "FAIL Invoice: not completely proven (code $code)"; grep -E "SIZ[0-9]+" "$out/Reference/build.log" | sort -u; fail=1; fi

for variant in I01 I02 I03; do
  case $variant in I01) method=Outstanding ;; I02) method=ApplyDiscount ;; I03) method=Gross ;; esac
  build $variant -p:InvoiceVariant=$variant; code=$?
  line=$(grep -m1 "error SIZ2001: Method $method is refuted" "$out/$variant/build.log")
  if [ $code -ne 0 ] && grep -q "Input (" <<<"$line" && grep -q '"status": "Refuted"' "$out/$variant/net11-release/result.json"
  then echo "ok   $variant refuted: ${line#*SIZ2001: }" | cut -c1-320
  else echo "FAIL $variant: $method has no counterexample (code $code)"; grep -E "SIZ[0-9]+" "$out/$variant/build.log" | sort -u; fail=1; fi
done
exit $fail
