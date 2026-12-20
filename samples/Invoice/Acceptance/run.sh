#!/usr/bin/env bash
# Abnahme des Rechnungspiloten: das unveraenderte Projekt muss vollstaendig bewiesen werden,
# jede Fehlervariante muss mit einem konkreten Gegenfall (SIZ2001) an der C#-Zeile scheitern.
# Aufruf aus dem Repository-Wurzelverzeichnis; braucht das .NET SDK 11, Lean und LeanCIL.
set -u
project=samples/Invoice/Invoice
fail=0
build() { dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true "$@" 2>&1; }

out=$(build)
if grep -q "Sizzle: alle Regeln von Invoice" <<<"$out"; then echo "ok   Invoice: alle Regeln bewiesen"
else echo "FAIL Invoice: nicht vollstaendig bewiesen"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi

for variant in I01 I02 I03; do
  out=$(build -p:InvoiceVariant=$variant)
  line=$(grep -m1 "error SIZ2001" <<<"$out")
  if [ -n "$line" ] && grep -q "Eingabe (" <<<"$line"; then echo "ok   $variant widerlegt: ${line#*SIZ2001: }" | cut -c1-240
  else echo "FAIL $variant: kein Gegenfall"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi
done
exit $fail
