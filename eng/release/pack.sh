#!/usr/bin/env bash
# Builds the files of a GitHub release into artifacts/release:
#   Sizzle.Sdk.<version>.nupkg, Sizzle.Templates.<version>.nupkg,
#   install.ps1, env.ps1, toolchain.lock.json and SHA256SUMS over all of them.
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
(cd "$out" && sha256sum -- *.nupkg install.ps1 env.ps1 toolchain.lock.json > SHA256SUMS)
echo "Release files for v$version:"
cat "$out/SHA256SUMS"
