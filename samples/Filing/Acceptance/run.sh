#!/usr/bin/env bash
# Abnahme des Prozessbeispiels: Die sieben Regeln stehen als [Rule] an Filing.Core.Decide.
# Die unveraenderte Implementierung wird freigegeben.
# Jede der sechs Fehlervarianten wird abgelehnt, und zwar an den Regeln, die der Plan ihr zuordnet.
# Aufruf aus dem Repositorywurzelverzeichnis auf dem Pruefer (Linux x64, .NET SDK 11, leancil im PATH).
set -u
root="$(cd "$(dirname "$0")/../../.." && pwd)"
cd "$root"
cli="dotnet artifacts/bin/Sizzle.Cli/release/sizzle.dll"
project=samples/Filing/Filing/Filing.csproj
out=artifacts/acceptance/filing
fail=0
rm -rf "$out"; mkdir -p "$out"

python3 reference/check_workflow.py --check > "$out/reference.log" 2>&1
if [ $? -eq 0 ]; then echo "  bestanden  Referenzmodell: $(head -1 "$out/reference.log")"; else echo "  FEHLER     Referenzmodell"; fail=1; fi

dotnet build src/Sizzle.Cli -c Release -v q -nologo > "$out/build.log" 2>&1 || { echo "Build der CLI gescheitert"; exit 4; }
dotnet build samples/Filing/Filing -c Release -v q -nologo >> "$out/build.log" 2>&1 || { echo "Build von Filing gescheitert"; exit 4; }

run() { # ausgabeverzeichnis filing-dll
  $cli verify --project "$project" --lock eng/toolchain.lock.json --proofs proofs --out "$1" --assembly "Filing=$2" > "$1.log" 2>&1
}

echo "1. Unveraenderte Implementierung"
run "$out/baseline" artifacts/bin/Filing/release_net11.0/Filing.dll; code=$?
if [ $code -eq 0 ]; then echo "  bestanden  Freigabe (Code 0)"; else echo "  FEHLER     Freigabe erwartet, Code $code"; fail=1; fi

echo "2. Fehlervarianten"
for m in M1 M2 M3 M4 M5 M6; do
  dotnet build samples/Filing/Filing -c Release -v q -nologo -p:FilingVariant=$m >> "$out/build.log" 2>&1
  run "$out/mutant-$m" "artifacts/bin/Filing.Mutant.$m/release_net11.0/Filing.dll"; code=$?
  python3 - "$out/mutant-$m/net11-release/result.json" "$m" "$code" <<'PY'
import json, sys
doc = json.load(open(sys.argv[1])); variant = sys.argv[2]; code = int(sys.argv[3])
planned = json.load(open("reference/expected.json"))["variants"][variant]["planned"]
status = {r["rule"]: r["status"] for r in doc["results"]}
proven = sorted(r for r, s in status.items() if r.startswith("F") and s == "Proven")
refuted = sorted(r for r, s in status.items() if s == "Refuted")
ok = code != 0 and not doc["released"] and not proven and all(status[r] == "Refuted" for r in planned)
print(("  bestanden  " if ok else "  FEHLER     ") + f"{variant}: Code {code}, widerlegt {refuted}, geplant {planned}, F-Regeln Proven: {proven}")
sys.exit(0 if ok else 1)
PY
  [ $? -eq 0 ] || fail=1
done

if [ $fail -eq 0 ]; then echo "Abnahme Filing: bestanden."; else echo "Abnahme Filing: NICHT bestanden."; fi
exit $fail
