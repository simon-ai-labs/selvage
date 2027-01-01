#!/usr/bin/env bash
# Builds the files of a GitHub release into artifacts/release:
#   Selvage.Build.<version>.nupkg, Selvage.Sdk.<version>.nupkg, Selvage.Templates.<version>.nupkg,
#   Selvage.<version>.nupkg (the .NET tool, with the project template)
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
# What this machine compiles is what every other one has to compile (ADR-55). The packages carry the list.
if command -v lake >/dev/null; then
  # Only packing needs the list. Until it is there, the tool is built with everything that takes long, also the native code of Roslyn.
  bash eng/release/compiled.sh artifacts/compiled.sha256 & compiled=$!
  published=0
  dotnet publish src/Selvage.Cli -c Release || published=$?
  wait "$compiled" || { echo "pack.sh: there is no list of the compiled library" >&2; exit 1; }
  [ $published -eq 0 ] || exit $published
else
  # compiled.sh builds the tool first, to install Lean with it. Another build of the same project must not run beside that.
  bash eng/release/compiled.sh artifacts/compiled.sha256
fi
for id in Selvage.Build Selvage.Sdk Selvage.Templates Selvage; do
  project="pack/$id"
  [ "$id" != Selvage ] || project=src/Selvage.Cli
  dotnet pack "$project" -c Release -o "$out"
  [ -f "$out/$id.$version.nupkg" ] || { echo "pack.sh: $id.$version.nupkg was not produced" >&2; exit 1; }
done
# What is in the archive counts, not what the project file says it packs. All packages but the template carry the CLI and the library.
required() { # <directory of the CLI> <directory of the library>
  for file in selvage.dll selvage.runtimeconfig.json selvage.deps.json Selvage.Capture.targets Selvage.Help.props toolchain.lock.json \
    ModelContextProtocol.Core.dll Microsoft.Extensions.AI.Abstractions.dll Selvage.Frontend.dll Selvage.Evidence.dll Selvage.Backend.Lean.dll Selvage.Reporting.dll \
    {,runtimes/{win,linux}-x64/lib/net10.0/}Microsoft.CodeAnalysis{,.CSharp}.dll; do echo "$1/$file"; done
  printf '%s\n' THIRD-PARTY-NOTICES.txt "$2/Selvage.lean" "$2/lean-toolchain" "$2/lake-manifest.json" "$2/compiled.sha256"
  # The conformance cases are a self-test of this repository and stay out of the package.
  (cd proofs && find Selvage -name '*.lean' ! -path 'Selvage/*/Conformance*' | sed "s:^:$2/:")
}
required_for_builds() {
  required tools lean
  printf '%s\n' analyzers/dotnet/cs/Selvage.Analyzers.dll analyzers/dotnet/cs/Selvage.CodeFixes.dll contracts/Selvage.Contracts.dll contracts/Selvage.Contracts.xml skills/selvage/SKILL.md
  (cd pack/Selvage.Build/build && ls -- * | sed 's:^:targets/:')
  echo targets/Selvage.Version.props
}
missing=0
for id in Selvage.Build Selvage.Sdk Selvage; do
  case $id in
    Selvage) entry="tools/net11.0/any/DotnetToolSettings.xml .mcp/server.json" ;;
    Selvage.Build) entry="build/Selvage.Build.props build/Selvage.Build.targets" ;;
    Selvage.Sdk) entry="Sdk/Sdk.props Sdk/Sdk.targets" ;;
  esac
  unzip -Z1 "$out/$id.$version.nupkg" | sort > "artifacts/$id.contents.txt"
  { printf '%s\n' $entry; if [ "$id" = Selvage ]; then required tools/net11.0/any tools/net11.0/lean; git ls-files pack/Selvage.Templates/content | sed 's:^pack/Selvage.Templates/::'; else required_for_builds; fi; } > "artifacts/$id.required.txt"
  while read -r file; do
    grep -qxF -- "$file" "artifacts/$id.contents.txt" || { echo "pack.sh: the package $id does not contain $file" >&2; missing=1; }
  done < "artifacts/$id.required.txt"
  echo "$id: $(wc -l < "artifacts/$id.required.txt") files required (contents: artifacts/$id.contents.txt)"
done
[ $missing -eq 0 ] || exit 1
(cd "$out" && sha256sum -- *.nupkg > SHA256SUMS)
echo "Release files for v$version:"
cat "$out/SHA256SUMS"
