# ADR-02 - Evidence on the DLL via LeanCIL, profile net11-release only

**Status:** replaced by [ADR-04](ADR-04-own-cil-model.md). Still in force from it: `net11-release` is
the only profile with CIL evidence.

**Decision.** The evidence refers to the compiled method. For this Selvage uses
NethermindEth/LeanCIL at revision `c0e6d185186cccf398ba25e630d18fcc25e82624` with Lean
`v4.35.0`. The toolchain state is in `eng/toolchain.lock.json`; every piece of evidence names it,
and the comparison rejects evidence from another state (SEL4009).

**Finding.** At this revision LeanCIL accepts only Release assemblies with
`.NETCoreApp,Version=v11.0`. A DLL built for `net10.0` is not extracted. Therefore there is
exactly one profile with CIL evidence: `net11-release`. The sample libraries were additionally
built and tested for `net10.0` until 2026-12-24; now everything in this repository but the analyzer and the attributes, which stay `netstandard2.0`, is `net11.0`.

**Consequences.**
- The verifier needs the .NET SDK 11 and runs on Linux x64. The build and the tests of this
  repository need it as well.
- Product code that ships `net10.0` is not covered by this state. This is the
  most important limitation of the pilot.
- LeanCIL is a development state without a published package; it is built locally from the
  revision. The pin therefore binds the revision, not the package version.
- The wrapper files must be in the real proof directory (`proofs/SelvageGenerated/`,
  not versioned), because `leancil verify` requires a resolved Lake project.
