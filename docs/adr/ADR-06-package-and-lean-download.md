# ADR-06 - One NuGet package, and Lean fetched by the first Release build

**Status:** accepted (pilot)

**Decision.** `Sizzle.Build` is an ordinary package reference that holds everything a project needs to be
verified: attributes, analyzer, command-line tool, build targets, toolchain lock and Lean library. Two things
are outside it:

- **The .NET SDK 11 is a precondition.** It runs the build, so no package can bring it. A build with an older
  SDK stops with `SIZ4001`.
- **Lean is fetched by the first Release build on a machine.** Its archive (about 860 MB) is too large for a
  package. `sizzle setup`, which the build calls before every verification, takes the address and the SHA-256
  from `toolchain.lock.json` and unpacks nothing with another digest.

The setup script `eng/setup/install.ps1` is removed. `Sizzle.Sdk` has the same content as an MSBuild SDK; both
packages are put together by `pack/Contents.targets` and share their build targets.

**Order in which Lean is looked up.** `SIZZLE_LAKE` or `--lake`, if the caller names one; the installation of
`sizzle setup` for exactly the pinned version; the toolchain of exactly this version that elan installed. If
none is there, the archive is fetched. Another version is never taken, and whatever is used, the
verification compares the version Lean reports with the lock (`SIZ4009`).

**Consequences.**
- The project keeps its own SDK, so web projects work with the package.
- With an ordinary package reference the project chooses its target framework. A Release build of a project that
  builds no `net11.0` therefore fails (`SIZ4021`) instead of leaving its rules unproven. In a project with
  several target frameworks only the `net11.0` assembly is verified.
- The first Release build needs the network, or the archive as a file (`SizzleLeanArchive`).
- The toolchain lock names archives for Windows and Linux on x64. Elsewhere Lean has to come from elan.
- The package name `Sizzle` belongs to somebody else on nuget.org.
