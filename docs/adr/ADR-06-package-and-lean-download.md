# ADR-06 - One NuGet package, and Lean fetched by the first Release build

**Status:** accepted (pilot)

**Decision.** `Selvage.Build` is an ordinary package reference that holds everything a project needs to be
verified: attributes, analyzer, command-line tool, build targets, toolchain lock and Lean library. Two things
are outside it:

- **The .NET SDK 11 is a precondition.** It runs the build, so no package can bring it. A build with an older
  SDK stops with `SEL4001`, or, when a `net11.0` project uses `Selvage.Build`, with the SDK's own `NETSDK1045`: that comes
  from the restore, which loads no targets of a package.
- **Lean is fetched by the first Release build on a machine.** Its archive (about 860 MB) is too large for a
  package. `selvage setup`, which the build calls before every verification, takes the address and the SHA-256
  from `toolchain.lock.json` and unpacks nothing with another digest.

The setup script `eng/setup/install.ps1` is removed. `Selvage.Sdk` has the same content as an MSBuild SDK; both
packages are put together by `pack/Contents.targets` and share their build targets.

**Order in which Lean is looked up.** `SELVAGE_LAKE` or `--lake`, if the caller names one; the installation of
`selvage setup` for exactly the pinned version; the toolchain of exactly this version that elan installed. If
none is there, the archive is fetched. Another version is never taken, and whatever is used, the
verification compares the version Lean reports with the lock (`SEL4009`).

**Consequences.**
- The project keeps its own SDK, so web projects work with the package.
- With an ordinary package reference the project chooses its target framework. A Release build of a project that
  builds no `net11.0` therefore fails (`SEL4021`) instead of leaving its rules unproven. In a project with
  several target frameworks only the `net11.0` assembly is verified.
- The first Release build needs the network, or the archive as a file (`SelvageLeanArchive`).
- The toolchain lock names archives for Windows and Linux on x64. Elsewhere Lean has to come from elan.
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
