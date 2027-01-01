# ADR-06 - One NuGet package, and Lean fetched by the first build

**Status:** accepted (pilot)

**Decision.** `Selvage.Build` is an ordinary package reference that holds everything a project needs to be
verified: attributes, analyzer, command-line tool, build targets, toolchain lock and Lean library. Two things
are outside it:

- **The .NET SDK 11 is a precondition.** It runs the build, so no package can bring it. A build with an older
  SDK stops with `SEL4001`, or, when a `net11.0` project uses `Selvage.Build`, with the SDK's own `NETSDK1045`: that comes
  from the restore, which loads no targets of a package. A later one that the toolchain lock does not admit, such as another feature band, stops a
  build with `SEL4009`: the build names its SDK to the tool (`--sdk`), which refuses it before Lean is fetched. The rule is only in
  the tool (`LockedSdk.Accepts`); the targets do not read the lock. `selvage doctor` does not start Lean with such an SDK either, because elan would fetch it.
- **Lean is fetched by the first build on a machine**, in whichever configuration (since [ADR-41](ADR-41-every-build.md); before, by the first optimised one). Its archive (about 1 GB) is too large for a
  package. The verification itself says whether the pinned Lean is there (see the addition of 30 December 2026). Only if it is not, the build calls
  `selvage setup`, which takes the address and the SHA-256 from `toolchain.lock.json` and unpacks nothing with another digest.

The setup script `eng/setup/install.ps1` is removed. `Selvage.Sdk` has the same content as an MSBuild SDK; both
packages are put together by `pack/Contents.targets` and share their build targets.

**Order in which Lean is looked up.** `SELVAGE_LAKE` or `--lake`, if the caller names one; the installation of
`selvage setup` for exactly the pinned version; the toolchain of exactly this version that elan installed. If
none is there, the archive is fetched. An empty `SELVAGE_LAKE` counts as not set. Another version is never taken, and whatever is used, the
verification compares the version Lean reports with the lock (`SEL4009`). `selvage init` follows the same order and compares before it compiles the library, because
all projects of the machine share the result ([ADR-55](ADR-55-one-library-for-the-machine.md)).

**Consequences.**
- The project keeps its own SDK, so web projects work with the package.
- The project chooses its target framework, with both packages. `Selvage.Sdk` sets `net11.0` before the project is read, unless
  `Directory.Build.props` names several in `TargetFrameworks`; it takes that default back where the project itself names several. A single
  `TargetFramework` in the project therefore overrides a list it inherits, but not a list next to it, because `net11.0` from the project
  looks like the default. A single one in `Directory.Build.props` is not taken: a project without a framework of its own is there to be
  verified, and only `net11.0` can be. A build of a project that
  builds no `net11.0` therefore fails (`SEL4021`) instead of leaving its rules unproven, also where a single framework takes the place of a list with `net11.0`. In a project with
  several target frameworks only the `net11.0` assembly is verified. Each other inner build names its framework in warning SEL1102.
  When `--no-build` skips that step, packing reports each unverified framework and publishing reports the selected framework if it is unverified.
- The first build needs the network, or the archive as a file (`SelvageLeanArchive`).
- The toolchain lock names archives for Windows and Linux on x64 and, since issue 339, for Macs with an Apple processor (`osx-arm64`). Elsewhere Lean has to come from elan.
  The archive for the Mac is another build of the same version of Lean, bound by its SHA-256; it was downloaded and hashed on 2026-12-30. A platform is named as supported only if the workflow `verify`
  installs Lean there and proves with it. The job `macos` does that on `macos-15` for Apple processors: an ordinary project and one from the template, each proven and refuted, `selvage accept` with the
  second kernel, and the sample Starter. It does not run the end-to-end tests or the other samples. For Macs with an Intel processor there is no such job, so the lock has no archive for them. The same goes for
  Linux on arm64.
- The package is called `Selvage.Build`. The earlier name `Sizzle` belongs to a JavaScript library of somebody else on nuget.org.

## Addition of 23 December 2026: the package `Selvage`

**Decision.** The CLI is also packed as the .NET tool `Selvage`, which holds the project template as well. `dotnet tool install selvage`
and `dotnet new install selvage` therefore work with one name. `dotnet add package selvage` cannot: NuGet refuses a package of type
`DotnetTool` as a package reference (`NU1212`), also when it names further types (tried with the .NET SDK 10.0.400). The package that a
project references stays `Selvage.Build`, and the build uses the CLI in it, never an installed tool.

**Consequences.**
- `--lock` may be left out. Then the lock next to the CLI applies, which is the one of the package. A lock that is named is never replaced,
  and where no lock lies next to the CLI, the option is still required. The build names its lock always.
- The version of the tool is part of the evidence, so tool and `Selvage.Build` must have the same version.
- `Selvage.Templates` stays for those who use it. Its template and the one in `Selvage` come from the same files.

## Addition of 23 December 2026: a skill for AI assistants

**Decision.** `Selvage.Build` and `Selvage.Sdk` hold `skills/selvage/SKILL.md`, and the build copies it into the user's repository:
`.claude/skills/selvage/` and `.agents/skills/selvage/`, the places where assistants look for skills. An assistant that writes code in the
project does not know Selvage otherwise. The build does it, because NuGet runs nothing when a package reference is added.

**Consequences.**
- A build writes two files outside the project directory, up to the root of the Git repository, and says so. `SelvageSkill=false` turns it off.
  When a file that is there is replaced, the addition below on its update says.
- The skill has no part in the verification and is in no evidence. If it cannot be read or written, that is a warning of MSBuild and not an error.
- What the skill says about the contract language, limits and diagnostics is documentation and changes together with them.
  The end-to-end tests match each entry in both columns of “What can be proven” to examples in `SkillTable.cs`.
  They run the verifier so that a newly provable example in the negative column also requires a documentation change.

## Addition of 26 December 2026: an update replaces the skill

**Context.** The versions up to `1.1.0` never touched a file that was there. A project that began with `1.0.1` kept its skill, and its
assistant worked with limits that no longer held ([issue 222](https://github.com/simon-ai-labs/selvage/issues/222)).

**Decision.** The last line of the skill is `Skill revision: <number>`. A build replaces a copy with a lower number and names the file. A copy
without such a line counts as older than every revision: that is what the versions up to `1.1.0` wrote, and what a damaged file is.

**Consequences.**
- A copy with the same or a higher number stays byte for byte, also if it was edited or something was added below the line. So no build undoes
  an edit again and again, and two versions of the package in one repository do not replace each other's file in turn.
- An edit is lost with the next revision, and Git still has it. Instructions of a project belong in a file of their own.
- A file that cannot be read stays, because it may be newer.
- The text is written next to the old file and then takes its name, on Windows with the task `Move` of MSBuild and elsewhere with `mv`, because
  that task deletes the old file first there. Projects that build at the same time therefore never show each other half a file.
- The revision is raised by hand when the text changes after a release. A unit test holds the digest of the text and says what to do.

**Rejected.**
- *Replace whenever the text differs.* It would undo an edit in every build, and different versions in one repository would alternate.
- *The version of the package as the number.* Every update would replace a file whose text did not change.
- *Only a message.* The old limits would stay until somebody acts on it.

## Addition of 25 December 2026: what a terminal shows

**Context.** In a terminal `dotnet build` uses the terminal logger of MSBuild. It shows errors and warnings, but no other message, so neither the
result nor the download of Lean was visible ([issue 204](https://github.com/simon-ai-labs/selvage/issues/204)).

**Decision.** Two things reach the terminal without a warning, and the build uses both.

- **The text behind the arrow.** The last message of the form `project -> path` is shown in the line with the result of the project. After the line
  `all rules of ... are proven`, and under the same condition, the build writes `project -> DLL (Selvage: all rules proven)`. `Publish` writes such a message of its own
  later, so a target after it repeats the text, if this build verified the rules and the published DLL has the proven bytes. For a build without `Optimize` the text is `(Selvage: all rules proven for the optimised form)`, because the DLL behind the arrow is not the proven one ([ADR-41](ADR-41-every-build.md)).
- **The names of the targets.** The download and the compilation of the library are targets of their own, `SelvageDownloadsLean` and `SelvagePreparesLeanLibrary`, which run only when there is something to do.
  `SelvageSetup` and `SelvageInit` stay as the names to hook into: a target of the project with `BeforeTargets` on one of them runs before its step, so it can still set `SelvageLeanArchive`,
  and after them Lean and its library are there. They therefore call the new targets (`CallTarget`). With `DependsOnTargets` the step would come before such a target.

**Consequences.**
- `selvage setup --check` ends with `3` and not with `4` if Lean is missing, because `4` is a lock or an SDK that is refused. With the same code the build would go on to the download after an error.
- The form `project -> path` is not a documented interface. If a later SDK drops it, the text is missing and nothing else changes; `BuildTests.TerminalShowsThatAllRulesAreProven` notices it.
- A warning with the result was rejected: `TreatWarningsAsErrors` makes it an error, and a proven build would never be free of warnings.

## Addition of 30 December 2026: one start of the tool

**Context.** Every build started the tool twice, first with `setup --check` and then for the verification, and MSBuild compared the proof library in between with two hash tasks. The answer
to "is the library in `proofs/` the one of this package?" was in the targets and in the tool ([issue 180](https://github.com/simon-ai-labs/selvage/issues/180)).

**Decision.** The build starts the verification at once and passes `--if-prepared` and the version of its SDK. The tool then checks the lock and the SDK, whether Lean is there, and whether the
package of the project holds the library of this version, by content (`ProofWorkspace.HasLibrary`). If all of it is there, the same process verifies. Otherwise it changes nothing and ends with
`6` (no Lean) or `7` (no package, or another library), after it has said `SEL4019` for a project without a rule. The build then runs the steps `SelvageSetup` and `SelvageInit` and starts the tool once more.

**Consequences.**
- With Lean and the library in place a build starts the tool once. When one of them is missing, it still starts up to four times. The issue wanted one start there as well. That would take away the names
  `SelvageDownloadsLean` and `SelvagePreparesLeanLibrary`, the only thing a terminal shows during these minutes (addition of 25 December 2026), and the names to hook into.
- A target of the project hooked to `SelvageSetup` or `SelvageInit` still runs in every build, on its side of the step. It now runs after the first start of the tool. A target that has to come before the
  verification belongs before `SelvageVerify`.
- `6` and `7` are known to these targets alone. `selvage verify` never ends with them and never changes `proofs/`. `selvage setup --check` stays for scripts.

## Addition of 30 December 2026: Lean only for a proof

**Context.** The build made sure of Lean and its library before it looked at a rule. With committed digests ([issue 263](https://github.com/simon-ai-labs/selvage/issues/263)) a fresh checkout usually keeps every proof and used neither ([issue 265](https://github.com/simon-ai-labs/selvage/issues/265)).

**Decision.** The tool reads the project, generates all proof files and only then asks for Lean, if one of them is not listed. The answers `6` and `7` of the last addition come at this point, with the name of the rule. The identity of the tools for a kept rule is the one in the lock and the
version of Selvage; what is listed was already bound to both and to the library of the package. For a rule that is proven, Lean is asked for its version as before. The proof directory is compared and read only for a rule with a report of Lean, in `verify` and in `check`, and the evidence of a kept rule may name none.
A contract that differs from the approved one needs Lean for the sentence about how they relate, so it is prepared there too. `accept` proves everything and provides Lean and a missing package itself; it never renews one.

**Consequences.**
- When something is missing, the project is read twice, because the tool starts again after the steps with a name.
- Errors of the project are now reported before Lean is fetched, not only a project without a rule.
- A search for branches that an earlier run left out ([issue 168](https://github.com/simon-ai-labs/selvage/issues/168)) is made up for also when every proof is kept, but only where Lean and the library are ready. Nothing is installed or reported for it.
- A first call that only answers whether Lean is needed was rejected: every build would read the project twice.

## Addition of 1 January 2027: the SDK that Selvage is built with

**Context.** The workflows asked for `11.0.x`, and `global.json` took the newest SDK that is installed. With the release of 11.0.200 the jobs on Windows and macOS would have built with an SDK that the toolchain lock refuses (`SEL4009`),
and no pull request could have been merged ([issue 519](https://github.com/simon-ai-labs/selvage/issues/519)). The version in the lock is also the lowest one a user may have, so it cannot follow every patch of Microsoft.

**Decision.** Two numbers with two meanings. `eng/toolchain.lock.json` says which SDKs are admitted: 11.0.100 and its later patches, unchanged. `eng/build-sdk.json` says with which of them Selvage is built and tested: 11.0.101, the patch of 8 December 2026.

- The action `.github/actions/verifier` and the two images take the version of `eng/build-sdk.json`. The jobs that try the packages as a user does (`windows`, `macos`, `visualstudio`, `journey`) take the newest patch of the same feature band, `11.0.1xx`, and never another band.
- The action installs into a directory of its own, because the image of a runner has other SDKs that `dotnet` could choose.
- Every `global.json` names the lowest SDK of the lock with `latestPatch`, so a contributor needs no particular patch.
- `LangVersion` is a number. `latest` means another language with another SDK.
- `VersionTests` compares all these places. A new patch is one commit that changes `eng/build-sdk.json` and the places the test names. The compiler changes with it, so it needs the full acceptance run.

**Rejected.**
- *A higher version in the lock.* It would refuse everybody who has only 11.0.100.
- *A wider `rollForward` in the lock.* Which SDK is trusted is a decision and must not follow from a date of Microsoft.
- *`disable` in `global.json`.* Microsoft recommends it for projects with lock files. The locked restore passes with both patches, and it would force one exact patch on every contributor.
- *The newest patch in every job.* The packages would come from an SDK that nobody chose.
