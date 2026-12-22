#!/usr/bin/env bash
# Builds the files of a GitHub release into artifacts/release:
#   Sizzle.Build.<version>.nupkg, Sizzle.Sdk.<version>.nupkg, Sizzle.Templates.<version>.nupkg
#   and SHA256SUMS over all of them.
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
(cd "$out" && sha256sum -- *.nupkg > SHA256SUMS)
echo "Release files for v$version:"
cat "$out/SHA256SUMS"
