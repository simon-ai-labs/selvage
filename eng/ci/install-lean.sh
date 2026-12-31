#!/bin/sh
# Installs the Lean of the toolchain lock into an image or on a runner, and only if the archive has the SHA-256 that stands in the lock.
# Every step that fails or cannot run ends with an error, and with it the build of the image or the job.
#
#   install-lean.sh <toolchain.lock.json> <lean-toolchain> <ELAN_HOME>
#
# The places are those of elan, because the command-line tool looks there: <ELAN_HOME>/toolchains/<name>. The link
# <ELAN_HOME>/bin leads to its programs. elan itself is not installed.
set -eu
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 - "$1" "$2" > "$work/pin" <<'PY'
import json, re, sys

with open(sys.argv[1], encoding="utf-8") as file:
    lock = json.load(file)
with open(sys.argv[2], encoding="utf-8") as file:
    wanted = file.read().strip()
pinned = lock["leanToolchain"]
if wanted != pinned:
    sys.exit(f"Error: {sys.argv[2]} names {wanted}, the toolchain lock names {pinned}.")
# The name becomes a path, and the version is compared with what the installed Lean reports.
release = re.fullmatch(r"leanprover/lean4:v([0-9]+(?:\.[0-9]+)*(?:-[0-9A-Za-z]+)?)", pinned)
if release is None:
    sys.exit(f"Error: the toolchain lock names no release of Lean: {pinned}.")
archive = lock["leanArchives"]["linux-x64"]
print(pinned.replace("/", "--").replace(":", "---"), release[1], archive["url"], archive["sha256"], sep="\n")
PY
{ read -r name; read -r version; read -r url; read -r sha256; } < "$work/pin"

echo "Lean $version from $url"
curl -sSfL --proto '=https' "$url" -o "$work/lean.zip"
echo "$sha256  $work/lean.zip" | sha256sum --check --strict -
unzip -q "$work/lean.zip" -d "$work/lean"

# The archive holds one directory, named after version and platform; mv refuses more than one.
mv "$work"/lean/* "$work/toolchain"
# The Lean in it has to start here and to be the pinned version.
"$work/toolchain/bin/lake" --version > "$work/reported"
cat "$work/reported"
grep -qF "(Lean version $version)" "$work/reported" || { echo "Error: the archive holds another version of Lean than $version." >&2; exit 1; }

mkdir -p "$3/toolchains"
mv "$work/toolchain" "$3/toolchains/$name"
ln -s "toolchains/$name/bin" "$3/bin"
