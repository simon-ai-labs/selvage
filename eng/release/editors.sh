#!/usr/bin/env bash
# Builds the extensions for the editors into artifacts/editors, with the version of Directory.Build.props in their names:
#   Selvage.VSCode.<version>.vsix, Selvage.Rider.<version>.zip and Selvage.VisualStudio.<version>.vsix.
#   bash eng/release/editors.sh vscode|rider|visualstudio ...
# VS Code needs Node.js 22, Rider Gradle 9 and JDK 21, Visual Studio the .NET SDK on Windows. A file that is missing in an extension stops the script.
set -euo pipefail
cd "$(dirname "$0")/../.."

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
[ -n "$version" ] || { echo "editors.sh: no <Version> in Directory.Build.props" >&2; exit 1; }
[ $# -ge 1 ] || { echo "editors.sh: name vscode, rider or visualstudio" >&2; exit 1; }
out="$PWD/artifacts/editors"
mkdir -p "$out"

contains() { # <archive> <file> ...
  local archive="$1" file; shift
  # The Git Bash of Windows has no unzip.
  if command -v unzip > /dev/null; then unzip -Z1 "$archive"; else 7z l -ba -slt "$archive" | tr -d '\r' | sed -n 's:^Path = ::p' | tr '\\' /; fi > "$archive.contents.txt"
  for file in "$@"; do
    grep -qxF -- "$file" "$archive.contents.txt" || { echo "editors.sh: $(basename "$archive") does not contain $file" >&2; exit 1; }
  done
  rm "$archive.contents.txt"
}

for editor in "$@"; do
  case "$editor" in
    vscode)
      file="$out/Selvage.VSCode.$version.vsix"
      (cd editors/vscode && npm ci && npm run package -- --out "$file")
      contains "$file" extension/extension.js extension/package.json extension/node_modules/vscode-languageclient/node.js
      ;;
    rider)
      file="$out/Selvage.Rider.$version.zip"
      (cd editors/rider && gradle --no-daemon buildPlugin)
      cp "editors/rider/build/distributions/selvage-rider-${version%%-*}.zip" "$file"
      contains "$file" "selvage-rider/lib/selvage-rider-${version%%-*}.jar"
      ;;
    visualstudio)
      file="$out/Selvage.VisualStudio.$version.vsix"
      rm -rf editors/visualstudio/bin editors/visualstudio/obj
      dotnet build editors/visualstudio -c Release
      cp "$(find editors/visualstudio/bin/Release -name '*.vsix' | head -n 1)" "$file"
      contains "$file" Selvage.VisualStudio.dll extension.vsixmanifest
      ;;
    *) echo "editors.sh: unknown editor $editor" >&2; exit 1 ;;
  esac
  echo "Built $file ($(wc -c < "$file") bytes)"
done
