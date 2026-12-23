#!/usr/bin/env bash
# Checks the Lean files of this folder against the proof library in proofs/. Needs the Lean toolchain of
# eng/toolchain.lock.json on the PATH. Oracle.lean fails by design: it prints two counterexamples.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
cd "$here/../../../proofs"
lake build
for file in BclIdioms Blocks Contracts JitMagic TickBetween; do
  echo "== $file"
  lake env lean "$here/$file.lean"
done
echo "== Oracle (expected: two counterexamples)"
if lake env lean "$here/Oracle.lean"; then
  echo "Oracle.lean was expected to report counterexamples" >&2
  exit 1
fi
