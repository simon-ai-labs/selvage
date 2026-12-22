# Quickstart

## 1. Set up the verifier

**Windows (native, no administrator rights):**

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

`install.ps1` is a file of the GitHub release (in the repository: `eng\setup\install.ps1`). It
downloads `Sizzle.Sdk` and `Sizzle.Templates` from the release into `%USERPROFILE%\.sizzle\packages`,
compares them with the release's `SHA256SUMS` and stops on a mismatch, registers the template with
`dotnet new`, and places Lean (elan) and the .NET SDK 11 under `%USERPROFILE%\.sizzle` and
`%USERPROFILE%\.elan`. It changes no search path; the Sizzle CLI finds the tools itself.
`dotnet build` must use the SDK 11: `. $env:USERPROFILE\.sizzle\env.ps1` puts it first for the
current session.

No release is published yet, so the download has not been run. Until then, `bash eng/release/pack.sh`
builds the release files into `artifacts/release`, and `install.ps1 -PackageSource artifacts\release`
installs from there. The checksums come from the same release as the packages: they detect a damaged
download, not a replaced release.

**Container (Linux x64):**

```bash
docker build -f eng/docker/Dockerfile.build -t sizzle-build .
docker run --rm -v "$PWD:/work" sizzle-build samples/Invoice/Invoice/Invoice.csproj
```

Building the image compiles and proves the starter project; if that fails, no image is produced.

`sizzle doctor --lock eng/toolchain.lock.json` checks whether SDK and Lean match the pinned
state.

## 2. New project

```powershell
dotnet new sizzle -n MyProject
```

The template (registered by the setup) creates `MyProject.csproj` (`<Project Sdk="Sizzle.Sdk" />`),
`global.json`, one proven example method and a `nuget.config` that takes `Sizzle.*` packages only
from `%USERPROFILE%\.sizzle\packages`. The package is on no feed; with `SIZZLE_HOME` set, adapt the
path in `nuget.config`.

**Existing project:** in the project file replace `Sdk="Microsoft.NET.Sdk"` with `Sdk="Sizzle.Sdk"`,
enter `Sizzle.Sdk` under `msbuild-sdks` in `global.json` and copy the template's `nuget.config`. This is not yet tried for web
projects (`Microsoft.NET.Sdk.Web`).

## 3. Write the rule into the method

```csharp
using Sizzle;

[Verify]
public static long ApplyDiscount(long amount, long discount)
{
    Spec.Requires(0L <= discount && discount <= amount);
    Spec.Ensures((long result) => result == checked(amount - discount));

    return checked(amount - discount);
}
```

No registration, no additional project, no Lean file. The analyzer reports typos and
unsupported constructs in the contract ([diagnostics.md](diagnostics.md)).

## 4. Build

```bash
dotnet build -c Release
```

Sizzle generates the proof, Lean checks it against the built DLL. Results are under
`obj/sizzle/net11-release/` (`result.json` in schema 3, `report.md`, the evidence per rule).
Debug builds do not verify. A Release build with the verification switched off fails (`SIZ4020`).

## 5. Release

```bash
sizzle approve --project <Project.csproj> --lock <toolchain.lock.json> --proofs proofs --out obj/sizzle --required sizzle.required.json
sizzle accept  --project <Project.csproj> --lock <toolchain.lock.json> --proofs proofs --out obj/sizzle-accept --required sizzle.required.json
sizzle check   --project <Project.csproj> ... --assembly <Name>=<built.dll> --delivered <Name>=<shipped.dll>
```

- `approve` records the required rules in `sizzle.required.json`. With the file in the project,
  every build reports `SIZ4003` as soon as one of these rules disappears and `SIZ4004` as soon as one
  of their contracts changes. Approving again prints what changed.
- `accept` performs two separate fresh runs over all rules and writes `acceptance.json`.
- `check` repeats only the decision and compares the shipped bytes (`SIZ4002`). It builds nothing. If the
  build got properties on the command line, add `--compilation obj/sizzle/<Project>.compilation.txt`:
  the file with the compiler inputs that this build left behind.

## First run

The first build of a project creates its Lean package under `proofs/` and builds the Lean library in
it (measured on one machine: about 15 seconds). A package from before
[ADR-04](adr/ADR-04-own-cil-model.md) is renewed by the next build; its folder `proofs/.lake/packages`
and the LeanCIL files under `~/.sizzle` (`LeanCIL`, `cache`) are no longer used and can be deleted.
