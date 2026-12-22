#!/usr/bin/env bash
# Builds the files of a GitHub release into artifacts/release:
#   Sizzle.Sdk.<version>.nupkg, Sizzle.Templates.<version>.nupkg,
#   install.ps1, env.ps1, toolchain.lock.json and SHA256SUMS over all of them.
# The finished SDK package must contain everything a consumer needs; a missing file stops the script.
# The version comes from Directory.Build.props; the default in install.ps1 and, when given,
# the tag (first argument, for example v0.1.0-pilot.1) must name the same version.
#   bash eng/release/pack.sh [tag]
set -euo pipefail
cd "$(dirname "$0")/../.."

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
[ -n "$version" ] || { echo "pack.sh: no <Version> in Directory.Build.props" >&2; exit 1; }
if [ $# -ge 1 ] && [ "$1" != "v$version" ]; then
  echo "pack.sh: tag $1 does not match version $version in Directory.Build.props" >&2; exit 1
fi
grep -q "\[string\]\$Version = '$version'" eng/setup/install.ps1 \
  || { echo "pack.sh: eng/setup/install.ps1 does not default to version $version" >&2; exit 1; }
grep -q "\"Sizzle.Sdk\": \"$version\"" pack/Sizzle.Templates/content/sizzle-lib/global.json \
  || { echo "pack.sh: the template's global.json does not name Sizzle.Sdk $version" >&2; exit 1; }

out=artifacts/release
rm -rf "$out"
mkdir -p "$out"
dotnet pack pack/Sizzle.Sdk -c Release -o "$out"
dotnet pack pack/Sizzle.Templates -c Release -o "$out"
cp eng/setup/install.ps1 eng/setup/env.ps1 eng/toolchain.lock.json "$out/"

for f in "Sizzle.Sdk.$version.nupkg" "Sizzle.Templates.$version.nupkg"; do
  [ -f "$out/$f" ] || { echo "pack.sh: $f was not produced" >&2; exit 1; }
done
# What is in the archive counts, not what the project file says it packs.
unzip -Z1 "$out/Sizzle.Sdk.$version.nupkg" | sort > artifacts/Sizzle.Sdk.contents.txt
missing=0
{
  printf '%s\n' Sdk/Sdk.props Sdk/Sdk.targets \
    tools/sizzle.dll tools/sizzle.runtimeconfig.json tools/sizzle.deps.json tools/Sizzle.Capture.targets tools/toolchain.lock.json \
    tools/Sizzle.Frontend.dll tools/Sizzle.Evidence.dll tools/Sizzle.Backend.Lean.dll tools/Sizzle.Reporting.dll \
    tools/Microsoft.CodeAnalysis.dll tools/Microsoft.CodeAnalysis.CSharp.dll \
    analyzers/dotnet/cs/Sizzle.Analyzers.dll lib/netstandard2.0/Sizzle.Contracts.dll \
    lean/Sizzle.lean lean/lean-toolchain lean/lake-manifest.json
  (cd pack/Sizzle.Build/build && ls -- * | sed 's:^:targets/:')
  # The conformance cases are a self-test of this repository and stay out of the package.
  (cd proofs && find Sizzle -name '*.lean' ! -path 'Sizzle/Cil/Conformance*' | sed 's:^:lean/:')
} > artifacts/Sizzle.Sdk.required.txt
while read -r file; do
  grep -qxF -- "$file" artifacts/Sizzle.Sdk.contents.txt || { echo "pack.sh: the SDK package does not contain $file" >&2; missing=1; }
done < artifacts/Sizzle.Sdk.required.txt
[ $missing -eq 0 ] || exit 1
echo "SDK package: $(wc -l < artifacts/Sizzle.Sdk.required.txt) required files present (list: artifacts/Sizzle.Sdk.contents.txt)"
(cd "$out" && sha256sum -- *.nupkg install.ps1 env.ps1 toolchain.lock.json > SHA256SUMS)
echo "Release files for v$version:"
cat "$out/SHA256SUMS"
