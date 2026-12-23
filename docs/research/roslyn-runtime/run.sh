#!/usr/bin/env bash
# Checks the experiments of ../roslyn-runtime.de.md in a copy of the proof library. The library itself is not changed.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir "$work/proofs"
cp -r "$root/proofs/." "$work/proofs"
(cd "$work" && patch -p1 --quiet < "$here/arrays.patch")
cp "$here"/*.lean "$work/proofs/"
cd "$work/proofs"
lake build Selvage
# The files do not depend on each other. Each one is waited for by itself, so that a failure ends the script.
pids=()
for file in Ideas ListProof ListOfLines; do
  lake env lean -DwarningAsError=true "$file.lean" & pids+=($!)
done
for pid in "${pids[@]}"; do wait "$pid"; done
