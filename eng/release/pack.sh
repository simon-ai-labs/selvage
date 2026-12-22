#!/usr/bin/env bash
# Builds the files of a GitHub release into artifacts/release:
#   Sizzle.Build.<version>.nupkg, Sizzle.Sdk.<version>.nupkg, Sizzle.Templates.<version>.nupkg
#   and SHA256SUMS over all of them.
# The finished packages must contain everything a consumer needs; a missing file stops the script.
# The version comes from Directory.Build.props; the project template and, when given, the tag
# (first argument, for example v0.1.0-pilot.1) must name the same version.
#   bash eng/release/pack.sh [tag]
set -euo pipefail
cd "$(dirname "$0")/../.."

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
[ -n "$version" ] || { echo "pack.sh: no <Version> in Directory.Build.props" >&2; exit 1; }
if [ $# -ge 1 ] && [ "$1" != "v$version" ]; then
  echo "pack.sh: tag $1 does not match version $version in Directory.Build.props" >&2; exit 1
fi
grep -q "Include=\"Sizzle.Build\" Version=\"$version\"" pack/Sizzle.Templates/content/sizzle-lib/SizzleLib.csproj \
  || { echo "pack.sh: the project template does not name Sizzle.Build $version" >&2; exit 1; }

out=artifacts/release
rm -rf "$out"
mkdir -p "$out"
for id in Sizzle.Build Sizzle.Sdk Sizzle.Templates; do
  dotnet pack "pack/$id" -c Release -o "$out"
  [ -f "$out/$id.$version.nupkg" ] || { echo "pack.sh: $id.$version.nupkg was not produced" >&2; exit 1; }
done
# What is in the archive counts, not what the project file says it packs. Both packages carry the same content.
required() {
  printf '%s\n' tools/sizzle.dll tools/sizzle.runtimeconfig.json tools/sizzle.deps.json tools/Sizzle.Capture.targets tools/toolchain.lock.json \
    tools/Sizzle.Frontend.dll tools/Sizzle.Evidence.dll tools/Sizzle.Backend.Lean.dll tools/Sizzle.Reporting.dll \
    tools/Microsoft.CodeAnalysis.dll tools/Microsoft.CodeAnalysis.CSharp.dll \
    analyzers/dotnet/cs/Sizzle.Analyzers.dll contracts/Sizzle.Contracts.dll \
    lean/Sizzle.lean lean/lean-toolchain lean/lake-manifest.json
  (cd pack/Sizzle.Build/build && ls -- * | sed 's:^:targets/:')
  # The conformance cases are a self-test of this repository and stay out of the package.
  (cd proofs && find Sizzle -name '*.lean' ! -path 'Sizzle/Cil/Conformance*' | sed 's:^:lean/:')
}
missing=0
for id in Sizzle.Build Sizzle.Sdk; do
  case $id in
    Sizzle.Build) entry="build/Sizzle.Build.props build/Sizzle.Build.targets" ;;
    Sizzle.Sdk) entry="Sdk/Sdk.props Sdk/Sdk.targets" ;;
  esac
  unzip -Z1 "$out/$id.$version.nupkg" | sort > "artifacts/$id.contents.txt"
  { printf '%s\n' $entry; required; } > "artifacts/$id.required.txt"
  while read -r file; do
    grep -qxF -- "$file" "artifacts/$id.contents.txt" || { echo "pack.sh: the package $id does not contain $file" >&2; missing=1; }
  done < "artifacts/$id.required.txt"
  echo "$id: $(wc -l < "artifacts/$id.required.txt") files required (contents: artifacts/$id.contents.txt)"
done
[ $missing -eq 0 ] || exit 1
(cd "$out" && sha256sum -- *.nupkg > SHA256SUMS)
echo "Release files for v$version:"
cat "$out/SHA256SUMS"
