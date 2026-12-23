#!/usr/bin/env bash
# Checks the experiments of ../roslyn-runtime.de.md against a copy of the proof library.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp -r "$root/proofs/." "$work"
cp "$here/Ideas.lean" "$work/"
cd "$work"
lake build Selvage
lake env lean -DwarningAsError=true Ideas.lean
