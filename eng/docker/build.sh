#!/usr/bin/env bash
# Einstiegspunkt des Sizzle-Kompilierungscontainers: uebersetzt ein Projekt in fuenf Stufen.
#
#   sizzle-build <projekt.csproj> [--proofs <verzeichnis>] [--out <verzeichnis>] [--unproved]
#
# Rueckgabecode wie die CLI: 0 erfuellt, 2 widerlegt, 3 offen, 4 technischer Fehler.
set -u
project=""; proofs=""; out=""; unproved=""
while [ $# -gt 0 ]; do
  case "$1" in
    --proofs) proofs="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    --unproved) unproved="--unproved"; shift ;;
    -h|--help) sed -n 2,7p "$0"; exit 0 ;;
    *) project="$1"; shift ;;
  esac
done
[ -n "$project" ] && [ -f "$project" ] || { echo "Fehler: Projektdatei fehlt. Aufruf: sizzle-build <projekt.csproj>" >&2; exit 4; }
dir=$(cd "$(dirname "$project")" && pwd); name=$(basename "$project" .csproj)
if [ -z "$proofs" ]; then
  if [ -f "$dir/proofs/lakefile.toml" ] || [ ! -f "proofs/lakefile.toml" ]; then proofs="$dir/proofs"; else proofs="proofs"; fi
fi
out=${out:-artifacts/sizzle/$name}
lock=${SIZZLE_LOCK:-/opt/sizzle/toolchain.lock.json}
cli="dotnet /opt/sizzle/cli/sizzle.dll"
step() { printf '\n== Stufe %s von 5: %s\n' "$1" "$2"; }

step 1 "Werkzeuge pruefen"
$cli doctor --lock "$lock" || exit 4

step 2 "C# uebersetzen (Release, net11.0)"
target=$(dotnet build "$project" -c Release -p:TargetFramework=net11.0 -p:SizzleVerifyOnBuild=false -nologo -v q -getProperty:TargetPath) \
  || { echo "$target"; echo "Fehler: der C#-Compiler meldet Fehler." >&2; exit 4; }
assembly=$(basename "$target" .dll)
echo "  $target"

step 3 "Regeln aus dem Quelltext binden"
$cli catalog --project "$project" --out "$out/catalog.json" || exit 4
python3 - "$out/catalog.json" <<'PY'
import json, sys
for r in json.load(open(sys.argv[1], encoding="utf-8"))["rules"]:
    print(f"  {r['id']:<6} {r.get('title', '')}")
PY

step 4 "Beweise mit Lean gegen die DLL pruefen"
if [ ! -f "$proofs/lakefile.toml" ]; then
  $cli init --proofs "$proofs" --name "$assembly" --lock "$lock" --library /opt/sizzle/lean || exit 4
elif [ ! -d "$proofs/.lake" ]; then
  # Vorgebauten Lean-Vorrat uebernehmen, statt LeanCIL fuer dieses Projekt neu zu uebersetzen.
  for cached in "${SIZZLE_HOME:-$HOME/.sizzle}"/cache/*/.lake; do
    [ -d "$cached" ] && cp -a "$cached" "$proofs/.lake" && break
  done
fi
$cli verify --project "$project" --assembly "$assembly=$target" --lock "$lock" --proofs "$proofs" --out "$out" $unproved
code=$?

step 5 "Freigabe entscheiden"
$cli check --project "$project" --assembly "$assembly=$target" --lock "$lock" --proofs "$proofs" --out "$out" > /dev/null
decided=$?
echo "  Bericht: $out/net11-release/report.md"
if [ "$decided" -eq 0 ]; then echo "  Freigegeben: alle Regeln von $assembly sind fuer $target bewiesen."
else echo "  Nicht freigegeben (Code $decided)."; fi
[ "$code" -ne 0 ] && exit "$code"
[ -n "$unproved" ] && exit 0
exit "$decided"
