# ADR-16 - Selvage proves its own decisions with its last published version

**Status:** accepted and implemented (2026-12-24). It adds a dependency to five projects. The proof library, the lock and the axioms are unchanged.

## Decision

`Selvage.Frontend`, `Selvage.Evidence`, `Selvage.Backend.Lean`, `Selvage.Reporting` and `Selvage.Cli` reference the package `Selvage.Build` `1.1.0` from nuget.org
([SelfVerification.props](../../eng/build/SelfVerification.props)). A Release build of them proves their `[Verify]` methods against the DLL that
was just compiled, and an open or refuted rule stops it, as in any other project. That includes every build that makes the command-line tool or
the packages.

**The verifier is a release, never this checkout.** A defect introduced in the code here can therefore not approve itself. A defect that `1.1.0`
already has can. `packages.lock.json` pins the digest of the package, because `eng/release/pack.sh` gives a package from this checkout the same
version number until it is raised; the restore refuses that one. The proofs use the proof library of the release, in
`artifacts/self-verification`, and not `proofs/`.

**The approved rules are recorded** in `selvage.required.json` of each project. A rule that disappears is `SEL4003`, one that is weakened `SEL4004`.

`Selvage.Analyzers` compiles the sources of the frontend, so it takes `Selvage.Contracts.dll` from the same package, only to compile. The
attributes and `Spec` calls are conditional and are in none of the DLLs.

Rules about enums of Roslyn need its DLL next to `Selvage.Frontend.dll`, because the verifier reads their integer type from there. The project therefore copies
the DLLs of its packages into its output directory (`CopyLocalLockFileAssemblies`).

## What is proven

129 rules: 37 in the frontend, 10 in the evidence, 63 in the backend, 2 in the reports and 17 in the command-line tool.

| Class | Decisions |
|---|---|
| `IrJoined` | the three ways to make a text of a rule, and whether it is a literal |
| `IrTyping`, `IrNumbers` | which types the operators and conversions of a contract take, the width and sign of a number type |
| `BindingDecisions` | the integer type and the contract type behind a type of .NET, the contract operator for one of C#, which methods can carry a rule, which conversions concern an enum, which arithmetic a contract can say |
| `ReleaseDecisions` | exit codes and their precedence, when a delivery may be released, whether a proven level suffices, which other SDK counts |
| `MethodFormat`, `ToolRun` | the header and operands of a method body, which flags leave a call to its IL; what the end of a tool run means |
| `ProgramArrays`, `IrArray`, `ProgramDecoder` | the token of an entry of an array, the type its bits have, for which opcodes a message says more about arrays ([ADR-29](ADR-29-new-arrays.md)) |
| `MetadataFlags` | which access a type, field or method gives and from where it can be used, whether an initializer can run before a method, and what single flags of types, methods and fields say |
| `ProgramFilters` | whether an instruction belongs to an exception filter, whether it leaves the heap alone, which local variable or parameter it reads or stores |
| `RunDecisions` | the exit code of `accept`, the limits of `--timeout`, native code in a DLL, the status of a rule without an answer of the prover, whether a type of the contract is the one of the DLL, whether a method is of the kind the contract names and has a body, which proof a release run counts |
| `Toolchain` | how many rules are checked at the same time, from the setting, the cores and the memory |

Most of these decisions stood inside longer methods and were moved out to be provable.

## What is not proven

**Not every method can carry a rule.** Counted on 2026-12-25 with the extraction of `1.1.0`: of 1032 handwritten methods and getters in the five projects, counted as `SelfVerificationTests` finds them,
it accepts 154 and refuses 878. A constructor cannot carry a rule. Marking the others would leave the build open for good, because an open proof cannot
be let through (AGENTS.md, section 3). The reasons are limits of Selvage: strings that are put together, most type tests and
static fields, generic methods, interfaces, and calls into other assemblies such as Roslyn.

**What the extraction accepts and still has no rule** stands in `SelfVerificationTests` with the reason. Instance members of a struct and constructors cannot carry one; the static getters of `ProgramKind` get theirs after the next release ([issue 111](https://github.com/simon-ai-labs/selvage/issues/111)), because the published `1.1.0` still refuses them, and its three static methods get theirs together with them. Ten methods join two to four strings, which this checkout describes and `1.1.0` does not
([ADR-31](ADR-31-joined-texts.md)). As soon as a later version is referenced, a test fails until all of these have a rule or another reason. Some take lists of any
objects or structs of .NET. Some only return a field or a constant, so a rule would repeat the body. Some make an array, which the extraction of this checkout accepts since [ADR-29](ADR-29-new-arrays.md) and the published `1.1.0` does not. Two were tried with `1.1.0` and are not proven: `IrField.Equals`, whose proof becomes too large
for the prover in that version (the library of this checkout proves the same shape, [ADR-28](ADR-28-length-and-characters.md), so its rule waits for the next release), and `IrTarget.Returns`, whose proof about the exception stays open.

`SelfVerificationTests` fails when any other method or getter that the extraction accepts has neither a rule nor an entry with a reason there, so a new one
cannot be forgotten.

**The rules cover the decision, not its use.** That `ReleaseEvaluator` reads the evidence correctly and passes the right values to `ReleaseDecisions`,
or that the binder asks Roslyn the right question before `BindingDecisions`, is shown by tests only. A `Spec.Requires` is an assumption about the
callers and is not checked at run time. The rules were written together with the code by the same author; a wrong idea shared by both stays proven
(assumption A9).

## Consequences

- A Release build needs Lean, which the package fetches on the first build, and nuget.org. A Debug build proves nothing and needs neither. The
  unit tests in CI therefore run in Debug; the job `acceptance` builds Release and so proves the rules.
- The first Release build on a machine also builds the proof library, once for all five projects ([ADR-17](ADR-17-shared-library.md)). Later builds keep
  proofs of methods that did not change ([ADR-19](ADR-19-reuse-per-method.md)).
- After a release the version of this checkout is raised to the next one with the suffix `-dev`, so that no package made here carries a published number,
  and the reference is raised to the release: `Directory.Packages.props`, then `dotnet restore --force-evaluate`, a Release build, and
  `selvage approve` where the build asks for it.
