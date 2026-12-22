#!/usr/bin/env bash
# Builds the files of a GitHub release into artifacts/release:
#   Selvage.Build.<version>.nupkg, Selvage.Sdk.<version>.nupkg, Selvage.Templates.<version>.nupkg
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
grep -q "Include=\"Selvage.Build\" Version=\"$version\"" pack/Selvage.Templates/content/selvage-lib/SelvageLib.csproj \
  || { echo "pack.sh: the project template does not name Selvage.Build $version" >&2; exit 1; }

out=artifacts/release
rm -rf "$out"
mkdir -p "$out"
for id in Selvage.Build Selvage.Sdk Selvage.Templates; do
  dotnet pack "pack/$id" -c Release -o "$out"
  [ -f "$out/$id.$version.nupkg" ] || { echo "pack.sh: $id.$version.nupkg was not produced" >&2; exit 1; }
done
# What is in the archive counts, not what the project file says it packs. Both packages carry the same content.
required() {
  printf '%s\n' tools/selvage.dll tools/selvage.runtimeconfig.json tools/selvage.deps.json tools/Selvage.Capture.targets tools/toolchain.lock.json \
    tools/Selvage.Frontend.dll tools/Selvage.Evidence.dll tools/Selvage.Backend.Lean.dll tools/Selvage.Reporting.dll \
    tools/Microsoft.CodeAnalysis.dll tools/Microsoft.CodeAnalysis.CSharp.dll \
    analyzers/dotnet/cs/Selvage.Analyzers.dll contracts/Selvage.Contracts.dll \
    lean/Selvage.lean lean/lean-toolchain lean/lake-manifest.json
  (cd pack/Selvage.Build/build && ls -- * | sed 's:^:targets/:')
  # The conformance cases are a self-test of this repository and stay out of the package.
  (cd proofs && find Selvage -name '*.lean' ! -path 'Selvage/Cil/Conformance*' | sed 's:^:lean/:')
}
missing=0
for id in Selvage.Build Selvage.Sdk; do
  case $id in
    Selvage.Build) entry="build/Selvage.Build.props build/Selvage.Build.targets" ;;
    Selvage.Sdk) entry="Sdk/Sdk.props Sdk/Sdk.targets" ;;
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
