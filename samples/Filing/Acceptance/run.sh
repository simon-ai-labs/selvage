#!/usr/bin/env bash
# Abnahme des Prozesspiloten: das unveraenderte Projekt muss vollstaendig bewiesen werden,
# jede der sechs Fehlervarianten muss mit einem konkreten Gegenfall (SIZ2001) scheitern.
# Aufruf aus dem Repository-Wurzelverzeichnis; braucht das .NET SDK 11, Lean und LeanCIL.
set -u
project=samples/Filing/Filing
fail=0
build() { dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true "$@" 2>&1; }

out=$(build)
if grep -q "Sizzle: alle Regeln von Filing" <<<"$out"; then echo "ok   Filing: alle Regeln bewiesen"
else echo "FAIL Filing: nicht vollstaendig bewiesen"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi

for variant in M1 M2 M3 M4 M5 M6; do
  out=$(build -p:FilingVariant=$variant)
  line=$(grep -m1 "error SIZ2001" <<<"$out")
  if [ -n "$line" ] && grep -q "Eingabe (" <<<"$line"; then echo "ok   $variant widerlegt: ${line#*SIZ2001: }" | cut -c1-320
  else echo "FAIL $variant: kein Gegenfall"; grep -E "SIZ[0-9]+" <<<"$out" | sort -u; fail=1; fi
done
exit $fail
