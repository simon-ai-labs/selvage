#!/usr/bin/env bash
# Acceptance of the process pilot: the unmodified project must be proven completely,
# each of the six broken variants must fail with a concrete counterexample (SIZ2001).
# Run from the repository root; needs the .NET SDK 11, Lean and LeanCIL.
set -u
project=samples/Filing/Filing
fail=0
build() { dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true "$@" 2>&1; }

out=$(build)
if grep -q "Sizzle: all rules of Filing" <<<"$out"; then echo "ok   Filing: all rules proven"
else echo "FAIL Filing: not completely proven"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi

for variant in M1 M2 M3 M4 M5 M6; do
  out=$(build -p:FilingVariant=$variant)
  line=$(grep -m1 "error SIZ2001" <<<"$out")
  if [ -n "$line" ] && grep -q "Input (" <<<"$line"; then echo "ok   $variant refuted: ${line#*SIZ2001: }" | cut -c1-320
  else echo "FAIL $variant: no counterexample"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi
done
exit $fail
