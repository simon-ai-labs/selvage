#!/usr/bin/env bash
# Abnahme des Rechnungsbeispiels: Die Regeln stehen als Attribute an den Methoden. Die unveraenderte
# Implementierung wird freigegeben, jede Fehlervariante bricht den Build mit einem Gegenfall an der
# Methode ab, und jeder manipulierte oder veraltete Nachweis endet mit einem technischen Fehler.
# Aufruf aus dem Repositorywurzelverzeichnis auf dem Pruefer (Linux x64, .NET SDK 11, leancil im PATH).
set -u
root="$(cd "$(dirname "$0")/../../.." && pwd)"
cd "$root"
cli="dotnet artifacts/bin/Sizzle.Cli/release/sizzle.dll"
project=samples/Invoice/Invoice/Invoice.csproj
dll=artifacts/bin/Invoice/release_net11.0/Invoice.dll
out=artifacts/acceptance/invoice
fail=0

expect() { # name erwarteter-code tatsaechlicher-code
  if [ "$2" = "$3" ]; then echo "  bestanden  $1 (Code $3)"; else echo "  FEHLER     $1: erwartet $2, erhalten $3"; fail=1; fi
}
run() { # ausgabeverzeichnis dll [weitere argumente]
  local o="$1" d="$2"; shift 2
  $cli verify --project "$project" --lock eng/toolchain.lock.json --proofs proofs --out "$o" --assembly "Invoice=$d" "$@" > "$o.log" 2>&1
}
check() { # ausgabeverzeichnis dll [weitere argumente]
  local o="$1" d="$2"; shift 2
  $cli check --project "$project" --lock eng/toolchain.lock.json --proofs proofs --out "$o" --assembly "Invoice=$d" "$@" > "$o.check.log" 2>&1
}

rm -rf "$out"; mkdir -p "$out"
dotnet build src/Sizzle.Cli -c Release -v q -nologo > "$out/build.log" 2>&1 || { echo "Build der CLI gescheitert"; exit 4; }

echo "1. Unveraenderte Implementierung"
dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true > "$out/build-verify.log" 2>&1; expect "dotnet build mit Pruefung" 0 $?
grep -q "alle Regeln von Invoice sind" "$out/build-verify.log"; expect "Build meldet den Nachweis" 0 $?
run "$out/baseline" "$dll"; expect "alle Regeln Proven" 0 $?
grep -c '"status": "Proven"' "$out/baseline/net11-release/result.json" | { read n; expect "drei Proven-Eintraege" 3 "$n"; }

echo "2. Fehlervarianten brechen den Build an der Methode ab"
for m in I01 I02 I03; do
  dotnet build "$project" -c Release -v m -nologo -p:SizzleVerifyOnBuild=true -p:InvoiceVariant=$m > "$out/build-$m.log" 2>&1; code=$?
  line=$(grep -m1 -E "Amounts\.cs\([0-9]+,[0-9]+\): error SZ200[12]: Regel $m ist widerlegt" "$out/build-$m.log")
  if [ $code -ne 0 ] && [ -n "$line" ]; then echo "  bestanden  $m: $(echo "$line" | sed -E 's/.*(Amounts\.cs\([0-9,]+\): error [^[]*).*/\1/')"; else echo "  FEHLER     $m: Build-Code $code, keine Meldung an der Methode"; fail=1; fi
  run "$out/mutant-$m" "artifacts/bin/Invoice.Mutant.$m/release_net11.0/Invoice.dll"; expect "Variante $m wird widerlegt" 2 $?
done

# Arbeitskopien des Projekts liegen ausserhalb von artifacts/, weil das SDK dort keine Quellen einsammelt.
tmp="$root/.acceptance"; rm -rf "$tmp"; mkdir -p "$tmp"
copy() { # name
  mkdir -p "$tmp/$1" && cp samples/Invoice/Invoice/*.cs samples/Invoice/Invoice/Invoice.csproj "$tmp/$1/"
  sed -i "s|\$(MSBuildThisFileDirectory)..\\\\..\\\\..\\\\|$root/|g; s|\.\.\\\\\.\.\\\\\.\.\\\\eng|$root/eng|; s|<AssemblyName>Invoice</AssemblyName>|<AssemblyName>Invoice</AssemblyName><ArtifactsProjectName>Invoice.$1</ArtifactsProjectName>|" "$tmp/$1/Invoice.csproj"
}

echo "3. Vertrag geaendert, Beweis nicht angepasst: nicht bewiesen; mit --unproved nur Warnung"
copy Edited
sed -i 's/\[Requires("total >= 0L \&\& paid >= 0L")\]/[Requires("total >= 0L \&\& paid >= 0L \&\& total <= 1000000L")]/' "$tmp/Edited/Amounts.cs"
grep -q 'total <= 1000000L")' "$tmp/Edited/Amounts.cs"; expect "Arbeitskopie traegt den geaenderten Vertrag" 0 $?
$cli verify --project "$tmp/Edited/Invoice.csproj" --lock eng/toolchain.lock.json --proofs proofs --out "$out/edited" --format msbuild > "$out/edited.log" 2>&1; expect "geaenderter Vertrag: Code 3" 3 $?
grep -q "Amounts.cs([0-9]*,[0-9]*): error SZ3001: Regel I01 ist nicht bewiesen" "$out/edited.log"; expect "Fehler an der Methode" 0 $?
$cli verify --project "$tmp/Edited/Invoice.csproj" --lock eng/toolchain.lock.json --proofs proofs --out "$out/edited" --format msbuild --unproved > "$out/unproved.log" 2>&1; expect "--unproved: Code 0" 0 $?
grep -q "Amounts.cs([0-9]*,[0-9]*): warning SZ3001: Regel I01 ist nicht bewiesen" "$out/unproved.log"; expect "Warnung an der Methode" 0 $?
grep -q '"released": false' "$out/edited/net11-release/result.json"; expect "trotz --unproved nicht freigegeben" 0 $?

echo "4. Manipulierte und veraltete Nachweise"
check "$out/baseline" "$dll" --delivered "Invoice=artifacts/bin/Invoice.Mutant.I01/release_net11.0/Invoice.dll"; expect "andere Auslieferungs-DLL" 4 $?
cp -r "$out/baseline" "$out/t-missing"; rm -rf "$out/t-missing/net11-release/I02"
check "$out/t-missing" "$dll"; expect "fehlendes Ergebnis" 4 $?
cp -r "$out/baseline" "$out/t-raw"; sed -i 's/"result": "verified"/"result": "verified" /' "$out/t-raw/net11-release/I01/verify.raw.json"
check "$out/t-raw" "$dll"; expect "veraenderter Originalbericht" 4 $?
cp -r "$out/mutant-I01" "$out/t-forged"; rm -rf "$out/t-forged/net11-release/I01"; cp -r "$out/baseline/net11-release/I01" "$out/t-forged/net11-release/I01"
check "$out/t-forged" "artifacts/bin/Invoice.Mutant.I01/release_net11.0/Invoice.dll"; expect "Nachweis einer anderen DLL untergeschoben" 4 $?
cp -r "$out/baseline" "$out/t-format"; echo '{"schema": 99}' > "$out/t-format/net11-release/I03/verify.raw.json"
sha=$(sha256sum "$out/t-format/net11-release/I03/verify.raw.json" | cut -d' ' -f1)
sed -i "s/\"rawReportSha256\": \"[0-9a-f]*\"/\"rawReportSha256\": \"$sha\"/" "$out/t-format/net11-release/I03/evidence.json"
check "$out/t-format" "$dll"; expect "ungueltiges Berichtsformat" 4 $?
copy Empty
sed -i '/^    \[\(Rule\|Requires\|Ensures\|Example\)(/d' "$tmp/Empty/Amounts.cs"
$cli check --project "$tmp/Empty/Invoice.csproj" --lock eng/toolchain.lock.json --proofs proofs --out "$out/baseline" > "$out/empty.log" 2>&1; expect "Projekt ohne Regeln" 4 $?
grep -q "keine Methode ein \[Rule\]" "$out/empty.log"; expect "Grund: leere Sollmenge" 0 $?
sed 's/c0e6d185186cccf398ba25e630d18fcc25e82624/0000000000000000000000000000000000000000/' eng/toolchain.lock.json > "$out/other-lock.json"
$cli check --project "$project" --lock "$out/other-lock.json" --proofs proofs --out "$out/baseline" --assembly "Invoice=$dll" > "$out/lock.log" 2>&1; expect "anderer Werkzeugstand" 4 $?
# Der Vertrag im Quelltext wurde nach dem Nachweis geaendert: der alte Nachweis gilt nicht mehr.
$cli check --project "$tmp/Edited/Invoice.csproj" --lock eng/toolchain.lock.json --proofs proofs --out "$out/baseline" --assembly "Invoice=$dll" > "$out/stale.log" 2>&1; expect "alter Nachweis nach Vertragsaenderung" 4 $?
grep -q "I01   Error" "$out/stale.log"; expect "Grund: I01 passt nicht mehr" 0 $?
rm -rf "$tmp"

if [ $fail -eq 0 ]; then echo "Abnahme Invoice: bestanden."; else echo "Abnahme Invoice: NICHT bestanden."; fi
exit $fail
