# Quickstart

## 1. Add the package

**Precondition:** the [.NET SDK 11.0.1xx](https://dotnet.microsoft.com/download/dotnet/11.0), from 11.0.100 on. It runs the build, so no package can bring it; with an older SDK the build stops. A later feature band (11.0.2xx and up) is not admitted by the toolchain lock: the build stops with `SEL4009` before it fetches Lean. Where such an SDK is installed as well, a `global.json` at the root of the repository selects the right one: `{ "sdk": { "version": "11.0.100", "rollForward": "latestPatch" } }`. For a `net11.0` project with the package the SDK's own `NETSDK1045` appears, because the restore already fails and loads no targets of a package; where the restore succeeds, and with `Selvage.Sdk`, it is `SEL4001`. The project must build `net11.0`.

**From 1.5.0 on, one command does all of this** and asks before it changes anything. Start it in the directory of the project or of the repository:

```powershell
dotnet tool exec selvage start
```

It references the package, installs the tool for the repository, fetches Lean, fetches the extension of your editor from the release and compares it with its checksum, writes an example if you like, and builds once if there is a rule. In VS Code it installs the extension; for Rider and Visual Studio it names the file and the way.
Trusting the project stays with you, in the editor. Without a terminal, `dotnet tool exec --yes selvage -- start --yes` takes the suggested answers and writes no example (the first `--yes` is for dotnet; in PowerShell write `'--'`); `--project` and `--editor vscode|rider|visualstudio|none` answer two of the questions. Without network access to GitHub, `--extension <file>` takes the extension of one editor from a file. What it does can also be done by hand:

```powershell
dotnet add package Selvage.Build
```

The package holds the attributes, the analyzer, the command-line tool, the build targets and the Lean library. The project keeps its own SDK, so this also works for `Microsoft.NET.Sdk.Web`.

**Several target frameworks:** with `Selvage.Build` and with `Selvage.Sdk` a project may name several in `TargetFrameworks`, for example `net10.0;net11.0`. The build makes and packs each of them, but only the `net11.0` DLL is verified; nothing is proven about the others, and the build does not point that out.

`Selvage.Sdk` builds `net11.0` unless the project names another framework, or the project or its `Directory.Build.props` names several. A single `TargetFramework` in `Directory.Build.props` is not taken. One in the project opts it out of an inherited list, as with `Microsoft.NET.Sdk`; to pack such a project, write the one framework into `TargetFrameworks` instead. If the project itself names both properties, the list wins, unlike with `Microsoft.NET.Sdk`.

**Lean** is not in the package, because it is too large for one. The first build on a machine that has to prove a rule downloads the version pinned in [`eng/toolchain.lock.json`](../eng/toolchain.lock.json), compares its SHA-256 with the lock and unpacks it to `%USERPROFILE%\.selvage\lean` (`SELVAGE_HOME` moves it). The download has about 1 GB (Windows 992 MB, Linux 1,018 MB, Mac 973 MB), unpacked it takes 3.8 GB on Windows, 3.7 GB on Linux and 3.5 GB on a Mac. Another file than the pinned one is rejected (`SEL4009`). Windows and Linux on x64 are supported, and after `1.1.1` Macs with an Apple processor; elsewhere, also on a Mac with an Intel processor, Lean has to be installed with elan. A pinned Lean that elan already installed is used.

**For AI assistants** the package brings a skill, [`SKILL.md`](../pack/skills/selvage/SKILL.md): when a rule is worth writing, what can be proven, how to write it, and what to do about a diagnostic. The first build writes it to `.claude/skills/selvage/` and `.agents/skills/selvage/` at the root of the Git repository, or next to the project where there is none; commit it. **An update of the package replaces the file** if its text is newer: the last line, `Skill revision:`, has a higher number. The build says so, and an edit is then only in Git, so put instructions of your own into a file of their own. `-p:SelvageSkill=false`, or the property in the project, writes and replaces nothing. It has no part in the verification: if it cannot be read or written, the build gives a warning of MSBuild and goes on. The packages contain it from `1.0.1` on; those up to `1.1.0` never replace a file that is there.

**Without network access:** fetch the archive named in the lock on another machine and build with `-p:SelvageLeanArchive=<file>`. The same digest is required.

The packages are on [nuget.org](https://www.nuget.org/packages/Selvage.Build); the author has not signed them. To use a state of this repository instead, `bash eng/release/pack.sh` (on Windows or Linux, x64) builds the packages into `artifacts/release`, and the project needs a `nuget.config` that names this directory as a source.

**Container (Linux x64):**

```bash
docker build -f eng/docker/Dockerfile.build -t selvage-build .
docker run --rm --user "$(id -u)" -v "$PWD:/work" selvage-build samples/Invoice/Invoice/Invoice.csproj
```

Building the image compiles and proves the starter project; if that fails, no image is produced. The container runs as you (`--user`), because it writes the result and the report into your project.

**The command `selvage`** is the .NET tool `Selvage`, from version `1.0.1` on. The build does not need it; it brings its own CLI. For the commands of section 5
install it in the repository:

```powershell
dotnet new tool-manifest
dotnet tool install selvage
dotnet selvage doctor
```

`doctor` checks whether SDK and Lean match the pinned state. With an SDK that is not admitted it does not look for Lean. The tool holds the same toolchain lock and Lean library as `Selvage.Build` of
the same version, and uses that lock unless `--lock` names another. Tool and `Selvage.Build` must have the same version: `dotnet tool install selvage --version <version>`.
With `--global` instead of the manifest the command is `selvage`.

The tool also answers questions about a project without proving anything: `selvage status`, `candidates`, `method`, `bind`, `result`, `explain` and `guide` ([answers.md](answers.md)).
`dotnet selvage mcp --configure` enters the same seven as a local MCP server for AI assistants in `.mcp.json`.

`dotnet add package selvage` does not work: NuGet refuses a tool as a package reference (`NU1212`). A project references `Selvage.Build`.

## 2. New project

```powershell
dotnet new install selvage
dotnet new selvage -n MyProject
```

`Selvage.Templates` holds the same template. Install only one of the two; with both, `dotnet new selvage` finds two templates.

The template creates a class library with the package `Selvage.Build`, a `global.json` that asks for the
SDK 11.0.1xx, and one proven example method.

## 3. Write the rule into the method

A discount in whole cents, with tiers and a cap. The rule does not repeat the tiers; it says what must hold whatever they are:

```csharp
using Selvage;

private const long MaxCents = 10_000L;

[Verify]
public static long DiscountCents(long totalCents, bool isMember)
{
    Spec.Requires(totalCents >= 0L && totalCents <= 1_000_000L);
    Spec.Ensures((long result) => result >= 0L && result <= totalCents);
    Spec.Ensures((long result) => result <= 10_000L);

    if (totalCents < 10_000L)
        return 0L;
    if (totalCents < 50_000L)
        return totalCents / 20L;
    if (isMember)
        return Capped(totalCents / 100L * 15L);
    return Capped(totalCents / 10L);
}

private static long Capped(long discount) => discount > MaxCents ? MaxCents : discount;
```

If `Capped` is forgotten in the branch for members, the build stops with an input that shows it ([samples/Discounts](../samples/Discounts), path shortened):

```text
Discounts.cs(25,13): error SEL2001: Method DiscountCents is refuted. Input (totalCents = 999999, isMember = true): the optimised form returns 149985. Violated: (long result) => result <= 10_000L in Discounts.cs(16,22).
```

No registration, no additional project, no Lean file. The analyzer reports typos and
unsupported constructs in the contract ([diagnostics.md](diagnostics.md)). `dotnet selvage explain SEL1013` prints what a
diagnostic means, an example and what to do, without a network.
For `SEL1005`, `SEL1006`, `SEL1009`, `SEL1012` and `SEL1013` the light bulb of the editor offers the correction where there is only one.
`dotnet format analyzers --diagnostics SEL1013 --severity error` adds a missing `[Verify]` everywhere. Which operators a clause may use
and which methods can carry `[Verify]` is in the [README](../README.md#contract-language).

Write a limit that comes from the business as a literal in the clause. If rule and code share a constant, a mistyped
value stays proven:

```csharp
const long Lifetime = 3600L;   // should be 1800L

Spec.Ensures((long r) => r == checked(now + Lifetime));   // proven, whatever the constant says
Spec.Ensures((long r) => r == checked(now + 1_800L));     // refuted
```

`selvage approve` (section 5) protects as well: it records the values, and a change of the constant is `SEL4004`.

A rule about an object reads its fields; `Spec.Old` is the value before the call:

```csharp
[Verify]
public void Deposit(long amount)
{
    Spec.Requires(amount > 0L && amount <= 1_000L && _balance >= 0L && _balance <= 1_000_000L);
    Spec.Ensures(() => _balance == checked(Spec.Old(_balance) + amount));

    _balance += amount;
}
```

More of this is in [samples/Programs](../samples/Programs).

What holds for every object of a class is said once, with `Spec.Always`. Each constructor and each method that writes the fields is then proven to keep it, and the others can rely on it
([ADR-66](adr/ADR-66-rules-of-a-class.md)):

```csharp
public sealed class Wallet
{
    private long _cents;

    private void Holds() => Spec.Always(_cents >= 0L);

    [Verify]
    public Wallet(long cents)
    {
        Spec.Throws<ArgumentOutOfRangeException>(cents < 0L);

        if (cents < 0L) throw new ArgumentOutOfRangeException(nameof(cents));
        _cents = cents;
    }

    [Verify]
    public long Available(long limit)
    {
        Spec.Requires(limit >= 0L);
        Spec.Ensures((long cents) => cents >= 0L && cents <= limit);

        return Math.Min(limit, _cents);
    }
}
```

A method that refuses an input says so with `Spec.Throws`, and a loop says what it keeps and why it ends:

```csharp
[Verify]
public static long Sum(int count, int price)
{
    Spec.Requires(price >= 0 && price <= 1_000);
    Spec.Throws<ArgumentOutOfRangeException>(count < 0);
    Spec.Ensures((long r) => r >= count - 1L || price == 0);

    if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
    long sum = 0;
    for (var i = 0; i < count; i++)
    {
        Spec.Invariant(() => i >= 0 && sum >= 0L && sum <= 1_000L * i && (price == 0 || sum >= i));
        Spec.Decreases(() => (long)count - i);
        sum += price;
    }

    return sum;
}
```

`Spec.Invariant` and `Spec.Decreases` only help the proof: a wrong one leaves the rule open and never makes it proven.
The message then names the condition that is not shown and its clause: the invariant before the first pass, or that a pass keeps it, or that the number of `Spec.Decreases` is not negative and falls. A loop can read entries of an array or a list with an index (`xs[i]`), keep references in local variables and change an object that the method made before it. What is covered is in
[ADR-12](adr/ADR-12-exceptions-and-loops.md).

The transition of a finite workflow needs `[Transition]` in addition to `[Verify]`; without `[Verify]` its `Spec` calls are
reported as `SEL1013`. The arguments are named:

```csharp
// States: 0 open, 1 closed, 2 locked. Actions: 0 close, 1 lock.
[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
public static int Decide(int state, int action)
{
    Spec.Step(state == 0 && action == 0 ? 1 : state == 1 && action == 1 ? 2 : state);

    if (state == 0 && action == 0) return 1;
    if (state == 1 && action == 1) return 2;
    return state;
}
```

`Spec.State((int s) => ...)` can restrict the valid states. It works like a precondition: nothing is proven about a state it
leaves out. Selvage checks that the initial state is valid (`SEL1014`) and that `Spec.Step` leads from no valid state to one
that is left out (`SEL1015`). A step counts as such only if its value is itself a number below `StateCount`: where a method
returns the next state encoded together with something else, a larger value is not recognised as a state.

## 4. Build

```bash
dotnet build
```

A rule that is refuted, open or not covered stops this build like a syntax error, in every configuration, and with it `dotnet test`, `dotnet run` and `dotnet watch`, which build first. The message names file, line, rule and, for a
refuted one, the inputs:

```text
Amounts.cs(13,9): error SEL2001: Method Outstanding is refuted. Input (total = 0, paid = 1): the optimised form returns -1. Violated: (long result) => result >= 0L in Amounts.cs(11,22).
```

In a terminal the line with the result of the project says that everything is proven:

```text
  MyProject net11.0 succeeded → bin/Debug/net11.0/MyProject.dll (Selvage: all rules proven for the optimised form)
```

The terminal display of `dotnet build` shows errors and warnings and no other message, so everything else Selvage says is missing there: the number of proven and of kept proofs, rules that
are not approved, `SEL5001`, `SEL5002` and `SEL5003`. `dotnet build -tl:off` shows every line, and so does `-tlp:v=d`, which keeps the display. Output that goes to a file or another program has all
lines anyway, among them `Selvage: all rules of MyProject are proven for the optimised form of this build, <DLL>.`, and in Release `... are proven for <DLL>.` After `dotnet publish` the text stands behind the directory, if the same command
verified the rules (not with `--no-build`) and the DLL there has the proven bytes; a DLL changed by trimming or ReadyToRun, or packed into a single file, gets no such line. Where the text is missing after a build, `-tl:off` tells why.

The project needs at least one method with `[Verify]`: without one the build stops with `SEL4019`, because a rule that was removed by mistake would look the same. It does so before it fetches Lean. So reference the package only in projects that have rules, not in a test
project and not in a `Directory.Build.props` for all of them.

**What a Debug build proves.** Without optimisation the compiler writes other instructions than for the DLL that is shipped. So Selvage has the same sources compiled once more, with the
command line of this build, but with optimisation, without the symbol `DEBUG` and with `RELEASE` in its place. The rules are proven for this optimised form, and the build says so. The DLL in `bin/Debug` stays the one of the
compiler, byte for byte, and is the one you run and debug. Code below `#if DEBUG` is not part of the proof, code below `#if RELEASE` is. Code that compiles only with `DEBUG` stops the build (`SEL4030`). If nothing changed, neither compiler runs
([ADR-41](adr/ADR-41-every-build.md)). Version `1.1.0` verifies only builds that set `Optimize`.

Selvage generates the proof, Lean checks it against that DLL. The results of a Debug build are under `obj/selvage-Debug/net11-release/`, those of a Release build under
`obj/selvage/net11-release/` (`result.json` in format [`selvage.result/7`](../README.md#release), `report.md`, the evidence per rule).
A build with a runtime identifier or a platform has them one directory deeper, as `bin` does: after `dotnet build -c Release -r linux-x64` in
`obj/selvage/linux-x64/net11-release/`, after `-p:Platform=x64` in `obj/selvage/x64/net11-release/`. So each of them can be published without a new build.
A project that sets `SelvageOutput` has everything there, a build without `Optimize` in a directory below it with the name of its configuration, such as `Debug`; if it is built for several identifiers or optimised configurations, the value should contain `$(RuntimeIdentifier)` or `$(Configuration)`.

**Other configurations.** Every one is verified. The name does not matter, `Optimize` does: a configuration of your own, such as `Production`, is verified like Release if it sets `<Optimize>true</Optimize>`, and in its optimised form
like Debug if not, with the rules as the compiler saw them under its symbols (`PRODUCTION`); its results are under `obj/selvage-Production/net11-release/`. A build whose verification is switched off fails (`SEL4020`),
and so does one of a project that builds no `net11.0` (`SEL4021`), or an optimised one that writes no portable PDB (`SEL4027`): only the PDB shows
from which sources the DLL was compiled. The SDK writes one unless the project sets `DebugType` to `none`; `portable` and `embedded` both do, `full` and `pdbonly` not on Windows.
A project in which a tool rewrites the DLL after the compiler, such as Fody, is refused as well: the tool leaves files out of the PDB. Keep the methods with `[Verify]` in a project without it.
To publish without the PDB, set `<CopyOutputSymbolsToPublishDirectory>false</CopyOutputSymbolsToPublishDirectory>`.

**Delivery.** `dotnet publish` and `dotnet pack` take only the DLL that the last verification proved (`SEL4024`), in every configuration, with and without `--no-build`. `dotnet publish` refuses it as well when the published
project only references the one with the rules; a package that another project makes and puts the DLL into is not checked. `dotnet publish -c Debug` and `dotnet pack -c Debug` are therefore refused; for a test system copy the output directory of the build.
A project that also has others verified (`<SelvageProject Include="..." />`) delivers their DLLs only with the proven bytes. They are verified in the
configuration of the build and without the other properties of the command line, so set `Platform` or `DefineConstants` in the projects or in a `Directory.Build.props`.
A project with `GeneratePackageOnBuild` packs in every build. So that its Debug build does not fail, write in the project file, below any line there that sets `Optimize`:

```xml
<GeneratePackageOnBuild Condition="'$(Optimize)' == 'true'">true</GeneratePackageOnBuild>
```

In `Directory.Build.props` the same line has no effect: `Optimize` is still empty there, and then no build makes a package, Release neither.

**Then record the rules.** A green build does not notice that somebody removed a `[Verify]` or changed rule and code together.
As long as no set is recorded, the build says so. As soon as the first rules are proven, run `selvage approve` (section 5) and
commit `selvage.required.json`. The build finds the file by this name next to the project, and next to each project in `SelvageProject`; `SelvageRequired` names another file in place of all of them. The file beside the project is not delivered, also not with a web project, which takes other JSON files for content. When rules are added later, the build counts the approved ones and names those that are not approved yet.

The build only mentions a rule that is not in the file. If your team wants every contract to be accepted by a person, let the CI demand it, in `Directory.Build.props`:

```xml
<PropertyGroup>
  <SelvageRequireApproval Condition="'$(CI)' == 'true'">true</SelvageRequireApproval>
</PropertyGroup>
```

A proven rule that nobody approved is then the error `SEL4034` at its method, and nothing can be delivered. Developers can still try a rule before it is approved. `verify`, `accept` and `check` have the option `--require-approval` for the same. Whoever can write the file can approve anything, so protect it with a review rule of the repository.

### Signing or rewriting the DLL

Sign the intermediate DLL in `obj` as part of compilation. The SDK then copies those bytes to `bin`, Selvage verifies them,
and packing and publishing can deliver them unchanged. For example, with SignTool on the Windows build agent, add this
to the project or `Directory.Build.targets`. Choose the signing certificate according to your release policy.

```xml
<PropertyGroup Condition="'$(Configuration)' == 'Release'">
  <TargetsTriggeredByCompilation>$(TargetsTriggeredByCompilation);SignIntermediateDll</TargetsTriggeredByCompilation>
</PropertyGroup>
<Target Name="SignIntermediateDll" Condition="'$(SkipCompilerExecution)' != 'true'">
  <Exec Command="signtool sign /fd SHA256 /a &quot;@(IntermediateAssembly->'%(FullPath)')&quot;" />
</Target>
```

The SDK calls the target when compilation runs. An unchanged build can reuse the signed DLL. Keep the
`SkipCompilerExecution` condition so that reading the project during `selvage check` leaves the DLL alone,
even when a source file is newer. A rewriter must preserve the information that ties the PDB to the assembly and its sources.
The rule is checked against the rewritten code.

Signing after verification changes the bytes covered by the receipt. Packing or publishing those bytes fails with
`SEL4024`. Signing after publication or in a later CI step also changes the file, so `selvage check --delivered`
rejects it. The build test appends bytes to exercise this ordering. It does not test a certificate or SignTool.

### Where the time went

Every run writes `timings.json` next to `result.json`: how long its steps took, and for each rule the search on the DLL (`probe`, `probe-optimised`), the proof (`lean`), the questions about an open rule (`question`, `open-parts`),
the second kernel (`second-kernel`) and the information about the code (`hints`), with the number of processes each step started. Rules that shared a process have equal parts of its time, and the first of them counts it; the second kernel checks all proofs of a run in one call after the last of them. `wait` is the time a rule waited for a place for its Lean process. `dotnet build -p:SelvageTimings=true -tl:off`, or `verify --timings`, prints a summary at the end with the ten slowest rules.
If most of the time of a rule is `hints`, `<SelvageHints>false</SelvageHints>` saves it. This search follows all proofs (`search` among the steps of the run) and takes at most `SelvageHintSeconds`, by default 20. If most of the time is `lean`, a simpler method helps. Nothing reads the file, and it changes no result.

### How much runs at once

A run looks at as many rules at once as the machine has cores. Only so many of them have a Lean process as the memory allows: one, and one more for every 2 GB above the first 4 GB. All builds of a machine share these places
through the files in `~/.selvage/slots`, so a solution does not start more of them than a single project; only a build that has no Lean process at all starts one without waiting. The environment variable `LEAN_NUM_THREADS` sets
the number, for example `LEAN_NUM_THREADS=1` on a machine that does other work meanwhile.

### selvage.config

To run tests while a rule is open, create this file beside the project or in a parent directory.

```json
{"debug":"warning","release":"error","publish":"error"}
```

The nearest file replaces the whole policy. Each omitted key defaults to `error`, also when there is no file. A further key, `liveVerification`, is `true` or `false` and concerns [the editor](#6-verify-while-you-type) alone; without it edits are verified. Use `debug` without `Optimize` and `release` with it, regardless of the configuration name. The warning keeps the input, location and [code](diagnostics.md). Check the open count and the named file in the build output.

For `dotnet publish` and `dotnet pack`, `publish` applies separately, including with `--no-build`. Set it to `warning` only if you intend to ship the checked bytes with open rules. A preceding build must itself succeed. A changed or unchecked DLL still fails, including the unoptimised Debug DLL. Direct calls to `verify`, `check` and `accept` ignore this file.

### Reusing proofs

Debug and Release regenerate the proof for each rule. If its digest matches the entry in `selvage.proofs.json` beside the project, the build skips Lean for that rule. If a new member only moved the numbers by which the IL names others, the proof is kept too, and Lean checks briefly that it holds for the new bytes ([ADR-68](adr/ADR-68-programs-without-tokens.md)). If nothing at all changed since a verification that proved every rule, the build does not start the verifier ([ADR-54](adr/ADR-54-unchanged-builds.md)). Commit this generated file and never edit it. A contributor can invent a matching digest. For untrusted changes run `dotnet build -p:SelvageReuseProofs=false` to prove everything and refresh the file. A second kernel always requires fresh proofs. `selvage accept` neither reads nor writes the file.

After a checkout the counterexample search runs again. Switching build options may change the IL. A proof that names the digest of the .NET base library (for example for a string) can change between Windows and Linux even with the same SDK. The next build replaces the affected lines. See [ADR-43](adr/ADR-43-proof-digests.md).

Only proven methods get a line, even when an open rule is configured as a warning.

The build says why it ran a proof although proofs are kept, unless all of them are new:

```
Selvage: 3 proofs were run: 2 because the contract changed, 1 because the method or something it uses changed.
```

| Reason | What to do |
|---|---|
| the rule is new, the contract changed, the method or something it uses changed, the rule was not proven before | Nothing: this proof did not exist yet. |
| the tools changed, the proof library changed, the evidence is of another version of Selvage | Nothing. It happens once after an update of Selvage, Lean or the .NET SDK. If it happens in every build, two different versions build the same directory. |
| selvage.proofs.json does not list this proof | Commit the file. If it is committed, the last build that wrote it had another state of the method or other tools. |

`timings.json` in the output directory names the reason for each rule (`why`), and `selvage verify --reuse` behind its title.

### One method

`dotnet selvage prove Sign` proves the method `Sign` of the project in the current directory (`--project` names another one) and says nothing about the others. If several methods have the name, put the type before it (`Checks.Sign`), or take the signature or the ID that the
message lists. The exit code is 0 for a proven method, 2 for a refuted one, 3 for an open or unsupported one and 4 if it could not be checked. The project is built in Release for it. The command writes to `obj/selvage/prove`, and is **no release**: it writes no
result and no receipt, and a DLL is delivered only after a Release build.

## 5. Release

In the project directory, with the tool from section 1:

```powershell
dotnet selvage approve --project MyProject.csproj --out obj/selvage --required selvage.required.json
dotnet selvage accept --project MyProject.csproj --out obj/selvage-accept --required selvage.required.json
dotnet selvage check --project MyProject.csproj --out obj/selvage-accept/run-1 --required selvage.required.json --delivered MyProject=<shipped.dll>
```

Without `--required`, `accept`, `check` and `verify` take the `selvage.required.json` next to the project, as the build does, and with several `--project` each one that is there. If the project names its file in `SelvageRequired`, name it with
`--required` as well: the commands do not read the property, and without the comparison the DLL is not delivered (`SEL4024`). `approve` always needs the name. After it, or after any other change of the file, build once more before `dotnet publish --no-build`:
the last run compared the file as it was before.

All three read the project in the configuration Release; `--configuration Production` names another one. What `verify` and `accept` prove holds for the delivery of that configuration alone.

- `approve` records the required rules in `selvage.required.json`. With the file in the project,
  every build reports `SEL4003` as soon as one of these rules disappears and `SEL4004` as soon as one
  of their contracts changes. The message says whether the new contract is weaker (with an input that shows it), at least as strong
  or equivalent (proven by Lean), or that this is not decided; it blocks in every case. Approving again prints what changed, or that this is not known because the earlier file cannot be read.
- `accept` installs Lean and compiles its library first if they are missing, because it proves everything. It performs two separate fresh runs over all rules, never with a kept proof, has every proof checked by a second kernel as well ([ADR-11](adr/ADR-11-second-kernel.md)), compares the definitions behind the statement with those of this version ([ADR-56](adr/ADR-56-definitions-behind-the-statement.md)), and writes `acceptance.json`. Its exit code is `0` for a release and `4` for everything else, also for a refuted or open rule; the code of each run is in `acceptance.json`.
- `check` repeats only the decision over the evidence in `--out` and compares the shipped bytes (`SEL4002`). It builds nothing. It replaces the result files in `--out` (`result.json`, `report.md`, `report.sarif`).
  In `result.json` the `run` in the head is then that of the check: the value of `--run`, otherwise the time in UTC, and with a `--configuration` other than Release an `@` and the hash of its name behind it. The `run` of a rule stays that of its evidence.
  On the directory of the build, `obj/selvage` (with a runtime identifier for example `obj/selvage/linux-x64`), it also decides whether the DLL can still be delivered without a new build: if it confirms the release, `dotnet publish` and
  `dotnet pack` with `--no-build` work as before; if not, they are refused (`SEL4024`) until the next verified build proves the rules. If the
  build got properties on the command line, add `--compilation obj/selvage/<Project>.compilation.txt`:
  the file with the compiler inputs that this build left behind in the same directory. If it was not a Release build, take the directory of its configuration and name that with `--configuration` too (`SEL4019`). A signed project needs its key file (`AssemblyOriginatorKeyFile`) there as well, although nothing is signed:
  the key decides which internal members of other assemblies a clause can name. Without it `check` ends with `SEL4019`.

## 6. Verify while you type

An editor can verify the text you have not saved yet. It needs three things: the tool of section 1 in the same version as `Selvage.Build`, the extension for VS Code, Rider or Visual Studio of the same version, which is a file of the [release on GitHub](https://github.com/simon-ai-labs/selvage/releases) ([how to install it](../editors/README.md)), and one build of the project.
From then on every change of a C# file is verified 400 ms after the last key. Take the method of section 3 and remove the clamp:

```csharp
return checked(total - paid);
```

Without saving, the `return` is marked: `SEL2001`, input `total = 0, paid = 1`. With `return total > paid ? checked(total - paid) : 0L;` the mark goes away with the first key, and after the check the method is proven *for this text*.

| State | Meaning |
|---|---|
| pending, checking | The verdict about the last text was withdrawn; the new one is not known yet |
| judged | Every rule has its result: proven for this text, refuted with its input, open, or not supported |
| incomplete | Only a build can say more: the project was never built, the project file, `Directory.Build.*`, `Directory.Packages.props` or the restored packages changed, there is a new C# file, a source generator would have to run again, the project takes its rules from a `SelvageProject`, or the text does not compile |
| unavailable | `SEL4032`: the service or the prover is missing or failed. `SEL4031`: `selvage.config` is wrong |
| off | `selvage.config` says so |
| untrusted | The workspace is not trusted. A verification runs your code, as a build does, so until then no file of the project is read, also not `selvage.config` |
| paused | You paused it. *Resume* verifies the text at hand |

**This is never evidence.** Nothing the editor shows is written as a result, `selvage.required.json` is not compared, and the hints `SEL5001` and `SEL5002` come from the build alone. Only a build proves. What it gains: a proof that Lean accepted while
you typed is kept in `~/.selvage/proof-store`, and a build without `Optimize`, such as Debug, takes it after comparing the proof file it has generated itself. The build says so (`1 of 40 proofs were accepted by Lean before this build (local proof store)`).
Release builds, `publish`, `pack`, `accept`, `check`, a build with a second kernel and one with `-p:SelvageReuseProofs=false` never use this store ([ADR-50](adr/ADR-50-local-proof-store.md)).

To switch it off for a project or a repository, add the key to [selvage.config](#selvageconfig):

```json
{"liveVerification":false}
```

It takes effect at once and changes nothing about builds. Without the file or the key it is on, but nothing runs before an editor or you start it.

By hand:

```bash
dotnet selvage live verify --project MyProject.csproj --trust
```

`selvage live status` shows the service with its counters, `selvage live stop` ends it, and `selvage live purge` empties the store. The service is one process per user, started by the first change and gone after 15 minutes without one. On Windows it can also end with an editor that crashes; the next change starts it again.
It listens on a pipe or a socket of the user and on no network port.

**Nothing appears?** Build the project once and look at the state. *Unavailable* with "cannot be started" means that the editor does not find `dotnet selvage`: install the tool in the repository or name it in the settings of the client. An editor started from the desktop can have another `PATH` than your shell; then name `dotnet` with its full path.
If the service ended by itself, the reason is in `~/.selvage/live/*.crash.txt`; please report it.

How long it takes, and how much a build gains, is in [the measurements](live-performance.md).

## First run

The first build on a machine that has to prove a rule downloads and unpacks Lean, which takes minutes. The build says which rule that is. Where every proof is kept (`selvage.proofs.json`), for example in a fresh checkout of a project that a colleague built, neither Lean nor its library is fetched, created or read. A terminal shows no progress, only a clock behind the step that is running: `SelvageDownloadsLean`, and
`SelvagePreparesLeanLibrary` while the Lean library is compiled. Do not interrupt it: the next build would start the download again. `-tl:off` shows what happens (section 4), and
`dotnet selvage setup`, with the tool from section 1, fetches Lean beforehand. The
library is compiled once on a machine (measured on 4 cores with Lean 4.37.1: 60 seconds) and kept under `~/.selvage/library` (`SELVAGE_HOME` moves it). A project that references another one with rules is compiled only after the proofs of that one ([ADR-57](adr/ADR-57-a-project-waits-for-the-proofs-of-its-reference.md)). All projects check their proofs against the library where it lies, and before each run that proves a rule its files are compared with the list that came with the package
([ADR-55](adr/ADR-55-one-library-for-the-machine.md)). A file that differs is named and the library is compiled again. If the directory cannot be written, the library goes into `obj/selvage/library` of each project, and the build says so. An update of Selvage brings a new library by itself.

A project has no Lean package of its own. The directory `proofs/` that version 1.1.1 and before made next to the sources is no longer used, and you can delete it if you wrote nothing into it yourself. After a package from before [ADR-04](adr/ADR-04-own-cil-model.md), the folder `.lake/packages` in the proof directory
and the LeanCIL files under `~/.sizzle` (`LeanCIL`, `cache`; the directory from before the project was called Selvage) are no longer used and can be deleted.

Only a project that sets `SelvageProofs`, or a command with `--proofs`, uses a Lean package of its own. Keep the generated `lakefile.toml` there unchanged. If `SEL4029` names a lakefile, move any custom
`lakefile.toml` or `lakefile.lean` out of that directory, run `selvage init --proofs <directory> --name MyAssembly` with your assembly name and verify again. `SEL4029` about another file means that this package has the library of another version; the same command renews it.
