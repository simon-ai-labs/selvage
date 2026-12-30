#!/usr/bin/env bash
# compiled.sh <file>: compiles the proof library twice, each time as a user's machine does, in a directory of its own, and writes the list of what Lean loads:
# SHA-256 and path of every compiled module (ADR-49). The two compilations have to be the same byte for byte, or there is no list.
# Without Lean on the search path 'selvage setup' installs the pinned one, as for a user.
set -euo pipefail
cd "$(dirname "$0")/../.."
target="$1"
if ! command -v lake >/dev/null; then
  dotnet run --project src/Selvage.Cli -c Debug -- setup --lock eng/toolchain.lock.json >&2
  toolchain="$(sed 's/.*://' proofs/lean-toolchain)"
  export PATH="${SELVAGE_HOME:-$HOME/.selvage}/lean/$toolchain/bin:$PATH"
fi
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

compile() { # <directory>
  mkdir -p "$1"
  cp proofs/{Selvage.lean,lakefile.toml,lean-toolchain,lake-manifest.json} "$1/"
  # The conformance cases are a self-test of this repository and stay out of the package.
  (cd proofs && find Selvage -name '*.lean' ! -path 'Selvage/*/Conformance*' ! -path 'Selvage/Conformance*') | while read -r file; do
    mkdir -p "$1/$(dirname "$file")"
    cp "proofs/$file" "$1/$file"
  done
  (cd "$1" && lake build Selvage >&2)
  (cd "$1" && find .lake/build/lib/lean -type f \( -name '*.olean*' -o -name '*.ir' \) ! -name '*.hash' | LC_ALL=C sort | xargs sha256sum | sed 's/  / /') > "$1.sha256"
  [ -s "$1.sha256" ] || { echo "compiled.sh: nothing was compiled" >&2; exit 1; }
}
compile "$work/first"
compile "$work/another/second"
diff "$work/first.sha256" "$work/another/second.sha256" || { echo "compiled.sh: two compilations of the library are not the same" >&2; exit 1; }
mkdir -p "$(dirname "$target")"
cp "$work/first.sha256" "$target"
echo "$(wc -l < "$target") compiled modules listed in $target"
