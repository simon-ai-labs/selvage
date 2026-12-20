#!/usr/bin/env bash
# Entry point of the Sizzle build container: compiles a project in five stages.
#
#   sizzle-build <project.csproj> [--proofs <directory>] [--out <directory>]
#
# Exit code as for the CLI: 0 satisfied, 2 refuted, 3 open, 4 technical error.
set -u
project=""; proofs=""; out=""
while [ $# -gt 0 ]; do
  case "$1" in
    --proofs) proofs="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    -h|--help) sed -n 2,7p "$0"; exit 0 ;;
    *) project="$1"; shift ;;
  esac
done
[ -n "$project" ] && [ -f "$project" ] || { echo "Error: project file is missing. Usage: sizzle-build <project.csproj>" >&2; exit 4; }
dir=$(cd "$(dirname "$project")" && pwd); name=$(basename "$project" .csproj)
if [ -z "$proofs" ]; then
  if [ -f "$dir/proofs/lakefile.toml" ] || [ ! -f "proofs/lakefile.toml" ]; then proofs="$dir/proofs"; else proofs="proofs"; fi
fi
out=${out:-artifacts/sizzle/$name}
lock=${SIZZLE_LOCK:-/opt/sizzle/toolchain.lock.json}
cli="dotnet /opt/sizzle/cli/sizzle.dll"
step() { printf '\n== Stage %s of 5: %s\n' "$1" "$2"; }

step 1 "Check tools"
$cli doctor --lock "$lock" || exit 4

step 2 "Compile C# (Release, net11.0)"
target=$(dotnet build "$project" -c Release -p:TargetFramework=net11.0 -p:SizzleVerifyOnBuild=false -nologo -v q -getProperty:TargetPath) \
  || { echo "$target"; echo "Error: the C# compiler reports errors." >&2; exit 4; }
assembly=$(basename "$target" .dll)
echo "  $target"

step 3 "Bind rules from the source code"
$cli catalog --project "$project" --out "$out/catalog.json" || exit 4
python3 - "$out/catalog.json" <<'PY'
import json, sys
for r in json.load(open(sys.argv[1], encoding="utf-8"))["rules"]:
    print(f"  {r['id']:<6} {r.get('title', '')}")
PY

step 4 "Check proofs with Lean against the DLL"
if [ ! -f "$proofs/lakefile.toml" ]; then
  $cli init --proofs "$proofs" --name "$assembly" --lock "$lock" --library /opt/sizzle/lean || exit 4
elif [ ! -d "$proofs/.lake" ]; then
  # Reuse the prebuilt Lean cache instead of recompiling LeanCIL for this project.
  for cached in "${SIZZLE_HOME:-$HOME/.sizzle}"/cache/*/.lake; do
    [ -d "$cached" ] && cp -a "$cached" "$proofs/.lake" && break
  done
fi
$cli verify --project "$project" --assembly "$assembly=$target" --lock "$lock" --proofs "$proofs" --out "$out"
code=$?

step 5 "Decide the release"
$cli check --project "$project" --assembly "$assembly=$target" --lock "$lock" --proofs "$proofs" --out "$out" > /dev/null
decided=$?
echo "  Report: $out/net11-release/report.md"
if [ "$decided" -eq 0 ]; then echo "  Released: all rules of $assembly are proven for $target."
else echo "  Not released (code $decided)."; fi
[ "$code" -ne 0 ] && exit "$code"
exit "$decided"
