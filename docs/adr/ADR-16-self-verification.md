# ADR-16 - Selvage proves its own decisions with its last published version

**Status:** accepted and implemented (2026-12-24). It adds a dependency to four projects. The proof library, the lock and the axioms are unchanged.

## Decision

`Selvage.Frontend`, `Selvage.Evidence`, `Selvage.Backend.Lean` and `Selvage.Cli` reference the package `Selvage.Build` `1.1.0` from nuget.org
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

## What is proven

69 rules: 18 in the frontend, 10 in the evidence, 34 in the backend and 7 in the command-line tool.

| Class | Decisions |
|---|---|
| `IrTyping`, `IrNumbers` | which types the operators and conversions of a contract take, the width and sign of a number type |
| `ReleaseDecisions` | exit codes and their precedence, when a delivery may be released, whether a proven level suffices, which other SDK counts |
| `MethodFormat`, `ToolRun` | the header and operands of a method body, which flags leave a call to its IL; what the end of a tool run means |
| `RunDecisions` | the exit code of `accept`, the limits of `--timeout`, native code in a DLL, the status of a rule without an answer of the prover |

Most of these decisions stood inside longer methods and were moved out to be provable.

## What is not proven

**Not every method can carry a rule.** Counted with `1.0.1` as the verifier: of 869 handwritten method bodies in the five projects, constructors and
accessors included, the extraction accepted 114 and refused 755. Marking the others would leave the build open for good, because an open proof cannot
be let through (AGENTS.md, section 3). The reasons are limits of Selvage: strings that are put together, most type tests and
static fields, generic methods, interfaces, and calls into other assemblies such as Roslyn. `Selvage.Reporting` only builds text and has no rule at all.

Two methods are accepted by the extraction but have parameters no rule can describe, lists of any objects. Constructors cannot carry a rule.

**Some rules are missing.** `1.0.1` did not describe structs, `Nullable<T>` and strings, so no rules were written for methods that use them. The extraction
of commit `172f0cf` accepted 19 such methods: eight are named in `SelfVerificationTests`, and 11 use structs of the assembly, which the test leaves out as a
whole. Accessors can carry a rule since `1.1.0`, and the test does not look at them. Whether these methods can be proven has not been tried.

`SelfVerificationTests` fails when any other named method that the extraction accepts has neither a rule nor an entry with a reason there, so a new one
cannot be forgotten.

**The rules cover the decision, not its use.** That `ReleaseEvaluator` reads the evidence correctly and passes the right values to
`ReleaseDecisions` is shown by tests only. A `Spec.Requires` is an assumption about the callers and is not checked at run time. The rules were written
together with the code by the same author; a wrong idea shared by both stays proven (assumption A9).

## Consequences

- A Release build needs Lean, which the package fetches on the first build, and nuget.org. A Debug build proves nothing and needs neither. The
  unit tests in CI therefore run in Debug; the job `acceptance` builds Release and so proves the rules.
- The first Release build on a machine also builds the proof library, once for all four projects ([ADR-17](ADR-17-shared-library.md)). Later builds keep
  proofs of methods that did not change ([ADR-19](ADR-19-reuse-per-method.md)).
- After a release the version of this checkout is raised to the next one with the suffix `-dev`, so that no package made here carries a published number,
  and the reference is raised to the release: `Directory.Packages.props`, then `dotnet restore --force-evaluate`, a Release build, and
  `selvage approve` where the build asks for it.
