#!/usr/bin/env bash
# Acceptance of the invoice pilot: the unmodified project must be proven completely,
# each broken variant must fail with a concrete counterexample (SIZ2001) at the C# line.
# Run from the repository root; needs the .NET SDK 11, Lean and LeanCIL.
set -u
project=samples/Invoice/Invoice
fail=0
build() { dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true "$@" 2>&1; }

out=$(build)
if grep -q "Sizzle: all rules of Invoice" <<<"$out"; then echo "ok   Invoice: all rules proven"
else echo "FAIL Invoice: not completely proven"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi

for variant in I01 I02 I03; do
  out=$(build -p:InvoiceVariant=$variant)
  line=$(grep -m1 "error SIZ2001" <<<"$out")
  if [ -n "$line" ] && grep -q "Input (" <<<"$line"; then echo "ok   $variant refuted: ${line#*SIZ2001: }" | cut -c1-240
  else echo "FAIL $variant: no counterexample"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi
done
exit $fail
