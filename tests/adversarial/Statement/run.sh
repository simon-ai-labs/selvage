#!/usr/bin/env bash
# Gegenproben zur Satzbindung: Ein Beweis, der eine andere Aussage zeigt, darf die Regel I01 nie
# als Proven erscheinen lassen. Dazu wird die aus dem Quelltext abgeleitete Sollmenge geschrieben
# und nur der Verweis auf den Beweis ausgetauscht. Erwartet wird der Status Unknown fuer I01. Der
# Rueckgabecode ist 4, weil --rule I01 nur diese Regel ausfuehrt und die uebrigen fehlen.
set -u
root="$(cd "$(dirname "$0")/../../.." && pwd)"
cd "$root"
cli="dotnet artifacts/bin/Sizzle.Cli/release/sizzle.dll"
project=samples/Invoice/Invoice/Invoice.csproj
dll=artifacts/bin/Invoice/release_net11.0/Invoice.dll
out=artifacts/adversarial/statement
fail=0
rm -rf "$out"; mkdir -p "$out"
dotnet build src/Sizzle.Cli -c Release -v q -nologo > "$out/build.log" 2>&1 || { echo "Build der CLI gescheitert"; exit 4; }
$cli catalog --project "$project" --out "$out/catalog.json" > "$out/catalog.log" 2>&1 || { echo "Sollmenge nicht ableitbar"; cat "$out/catalog.log"; exit 4; }

attempt() { # name modul satz
  python3 - "$out/catalog.json" "$out/$1.catalog.json" "$2" "$3" <<'PY'
import json, sys
doc = json.load(open(sys.argv[1]))
for rule in doc["rules"]:
    if rule["id"] == "I01":
        rule["proof"]["module"], rule["proof"]["theorem"] = sys.argv[3], sys.argv[4]
json.dump(doc, open(sys.argv[2], "w"), indent=2)
PY
  $cli verify --catalog "$out/$1.catalog.json" --lock eng/toolchain.lock.json --profile net11-release --proofs proofs \
    --out "$out/$1" --contracts "$project" --framework net11.0 --assembly "Invoice=$dll" --rule I01 > "$out/$1.log" 2>&1
  local code=$?
  local status
  status=$(python3 -c "import json,sys; print([r['status'] for r in json.load(open(sys.argv[1]))['results'] if r['rule']=='I01'][0])" "$out/$1/net11-release/result.json")
  if [ "$status" = "Unknown" ] && [ $code -ne 0 ]; then echo "  bestanden  $1: I01 ist $status (Code $code)"; else echo "  FEHLER     $1: I01 ist $status (Code $code)"; fail=1; fi
}

attempt true-proof Adversarial.Statement Adversarial.Statement.trueProof
attempt weaker-postcondition Adversarial.Statement Adversarial.Statement.weakerPostcondition
attempt stronger-precondition Adversarial.Statement Adversarial.Statement.strongerPrecondition
attempt other-method Invoice.Gross Invoice.Gross.obligation

[ $fail -eq 0 ] && echo "Gegenproben Satzbindung: bestanden." || echo "Gegenproben Satzbindung: NICHT bestanden."
exit $fail
