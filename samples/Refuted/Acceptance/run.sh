#!/usr/bin/env bash
# Acceptance of the small samples: each unmodified project must be proven completely, and in
# samples/Refuted, which compiles the same files with one defect per method, every single method
# must be refuted with a concrete counterexample (SIZ2001) at its C# line.
# Every run keeps its build log and the complete evidence in artifacts/acceptance/<project>.
# Run from the repository root; needs the .NET SDK 11, Lean and the SDK package:
#   dotnet pack pack/Sizzle.Sdk -c Release -o artifacts/packages
# Arguments: the parts to run, for example "Enums Refuted"; without arguments all.
set -u
samples="Starter Native Examples Objects Enums Payments"
root=$(pwd -W 2>/dev/null || pwd)
fail=0
# The projects pin their SDK in global.json, which is found from the working directory.
build() {
  local dir=$root/artifacts/acceptance/$1
  rm -rf "$dir"; mkdir -p "$dir"
  (cd "samples/$1" && dotnet build "$1.csproj" -c Release -v m -nologo "-p:SizzleOutput=$dir") > "$dir/build.log" 2>&1
}
sources() { for s in $samples; do find "samples/$s" -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -not -path '*/proofs/*'; done; }

for part in ${*:-$samples Refuted}; do
  build "$part"; code=$?
  log=artifacts/acceptance/$part/build.log
  result=artifacts/acceptance/$part/net11-release/result.json
  if [ "$part" != Refuted ]; then
    if [ $code -eq 0 ] && grep -q '"released": true' "$result" && grep -q "Sizzle: all rules of $part" "$log"; then echo "ok   $part: all rules proven"
    else echo "FAIL $part: not completely proven (code $code)"; grep -E "error" "$log" | sort -u; fail=1; fi
    continue
  fi

  # MSBuild repeats errors in its summary; one line per method remains. SIZ2000 is the summary itself.
  errors=$(grep -E "error [A-Z]+[0-9]+" "$log" | grep -v "error SIZ2000" | sed 's/^ *//' | sort -u)
  refuted=$(grep -E "error SIZ2001: Method .* is refuted\. Input \(" <<<"$errors")
  other=$(grep -vE "error SIZ2001: Method .* is refuted\. Input \(" <<<"$errors")
  methods=$(sources | xargs grep -hE '^ *\[Verify\]' | wc -l)
  count=$(grep -c . <<<"$refuted")
  [ -n "$refuted" ] && sed -E 's/^.*[\\/]samples[\\/]([^(]*\([0-9,]+\)): error SIZ2001: /ok   \1 /' <<<"$refuted" | cut -c1-240
  if [ $code -ne 0 ] && [ "$methods" -gt 0 ] && [ "$count" -eq "$methods" ] && [ -z "$other" ]; then echo "ok   Refuted: $count of $methods methods refuted"
  else echo "FAIL Refuted: $count of $methods methods refuted"; echo "$other"; fail=1; fi
done
exit $fail
