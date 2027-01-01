# ADR-16 - Selvage proves its own decisions with its last published version

**Status:** accepted and implemented (2026-12-24, once per run of the workflow since 2026-12-31, with `1.1.2` and by the commit itself as well since 2027-01-01). It adds a dependency to five projects. The proof library, the lock and the axioms are unchanged.

The [comparison recorded in #144](https://github.com/simon-ai-labs/selvage/issues/144) found identical translations for the 112 contracts then on main with and without the five clause translation fixes.

## Decision

`Selvage.Frontend`, `Selvage.Evidence`, `Selvage.Backend.Lean`, `Selvage.Reporting` and `Selvage.Cli` reference the package `Selvage.Build` `1.1.2` from nuget.org
([SelfVerification.props](../../eng/build/SelfVerification.props)). A Release build of them proves their `[Verify]` methods against the DLL that
was just compiled, and an open or refuted rule stops it, as in any other project. That includes every build that makes the command-line tool or
the packages, except in the jobs of a workflow that say otherwise (next section).

**The verifier is a release, never this checkout.** A defect introduced in the code here can therefore not approve itself. A defect that `1.1.2`
already has can. `packages.lock.json` pins the digest of the package, because `eng/release/pack.sh` gives a package from this checkout the same
version number until it is raised; the restore refuses that one. The proofs use the proof library of the release, in
`artifacts/self-verification`, and not `proofs/`.

**The approved rules are recorded** in `selvage.required.json` of each project. A rule that disappears is `SEL4003`, one that is weakened `SEL4004`.

`Selvage.Analyzers` compiles the sources of the frontend, so it takes `Selvage.Contracts.dll` from the same package, only to compile. The
attributes and `Spec` calls are conditional and are in none of the DLLs.

Rules about enums of Roslyn need its DLL next to `Selvage.Frontend.dll`, because the verifier reads their integer type from there. The project therefore copies
the DLLs of its packages into its output directory (`CopyLocalLockFileAssemblies`).

## Once per run of the workflow (issue 444)

Until 1.2.0 every job of `verify` that builds Release proved the same bytes again, seven times per run, before its first test. Now the job `self-verification` does it once, with an empty directory of proofs, for the whole
solution. The others set the environment variable `SelvageSelfVerification` to `false`. It takes the targets of the package out of the build and leaves the attributes in, and nothing else changes: the package stays referenced, so the
digest in `packages.lock.json` holds.

- **The default is on.** A build that says nothing proves, on the machine of a developer and in a script. Only the five jobs that `eng/ci/test_workflows.py` names turn it off, no script and no project file does, and a value other than `true`
  and `false` is an error. The comparison is one of texts, because a condition of MSBuild takes `no` and `off` for `false`.
- **The packages hold what was proven.** The job `self-verification` writes the digest of each of the five DLLs as the evidence names it, after it has seen the evidence of every approved rule. The job `packages` writes the digests of these
  DLLs in the archives. `proofs` fails unless they are the same (`eng/ci/proven.py`). Before, nothing compared them; the same command had built both.
- **Why the bytes are the same.** The compiler is deterministic, and the source, the references and the options are the same. One thing was not: the targets of the package have the compiler write the generated sources to a directory, and the
  generator of regular expressions names its types with a digest of that path. `SelfVerification.props` gives the same path without the targets. The path of the checkout is part of the DLL as well, so both jobs work in the same directory.
- **Not taken:** to hand the proofs of one job to the others. A proof that comes from another machine is no evidence without a decision of its own, and the others would wait for it.

`1.1.2` proves every build, also Debug ([ADR-41](ADR-41-every-build.md)). `SelfVerification.props` therefore sets this property to `false` for a Debug build that says nothing, because the unit tests run in Debug and without the prover
(AGENTS.md, section 7). `SelvageSelfVerification=true` proves there as well.

**No digest stands in for a proof.** `1.1.2` writes `selvage.proofs.json` beside each project ([ADR-43](ADR-43-proof-digests.md)). Users commit that file. Here git ignores it for the five projects, because with it the job would compare the rules and prove none, and
a contributor can invent a matching digest. On the machine of a developer it still saves the proofs that did not change.

## The commit proves itself as well (2027-01-01)

The published version says nothing about the verifier of today: whether it still reads these DLLs, still finds every proof and still sees an error. So the job `self-application` lets the commit prove the same rules
(`eng/ci/self_application.py`):

1. It copies the checkout. In the copy, `Directory.Packages.props` names the version of the checkout, and `packages.lock.json` the digest of the package that the job `packages` has built. Every other package stays pinned.
2. A Release build proves every rule anew. Each rule in `selvage.required.json` needs evidence that names the version of the checkout.
3. An error is put into `Reports.StatusLabel`, after which a refuted rule would be reported as proven. This rule has to be refuted with an input, and no other.

**It decides nothing.** This job can only stop a commit. The published version stays the gate, because a defect that proves too much would also approve itself here. `proofs` therefore needs both jobs, and the digests that are compared with the packages come from `self-verification` alone.

**What it does not show.** The rules in the source are the ones that the published version proves as well, because the source has to pass the gate. So this job does not use what only the checkout can prove; the samples and the end-to-end tests do.
One error in one method shows that the prover runs and that a refuted rule stops the build. It does not show that every error would be found.

To run it: `dotnet pack pack/Selvage.Build -c Release -o artifacts/packages`, then `python3 eng/ci/self_application.py artifacts/packages`.

## What is proven

207 rules: 65 in the frontend, 12 in the evidence, 102 in the backend, 3 in the reports and 25 in the command-line tool.

On 2027-01-01 that was 9.6 % of the 2,160 methods and getters with code in the five projects. `SelfVerificationTests.TheDocumentationNamesHowManyMethodsCarryARule` counts `[Verify]` in the source, prints the share of today for each project, and fails if the line above or a README names another
number of rules. The job `self-verification` shows the same share on the page of the run, counted in the DLLs and from the evidence of their proofs (`eng/ci/methods.cs`, `eng/ci/proven.py share`).

**The goal is 70 % without Roslyn, and it is not reached.** `SelfVerificationTests.SeventyPercentOfTheMethodsWithoutRoslynCarryARule` leaves out the methods that take or return an object of Roslyn or of the metadata reader
([issue 547](https://github.com/simon-ai-labs/selvage/issues/547), on hold) and counts every other one, also those that Selvage cannot prove. On 2027-01-01 that was 207 of 1,656 methods, 12.5 %; 70 % are 1,160.
More rules alone do not get there: `selvage candidates` of `1.3.0-dev` can read 283 methods. What the others use was counted in the Release DLLs on the same day. Half of them use, in their own code, something that no list, text or LINQ call
added to the model would cover: files and processes, another project ([ADR-65](ADR-65-code-of-other-projects.md)), JSON, Roslyn or `async` ([issue 546](https://github.com/simon-ai-labs/selvage/issues/546), on hold). With the methods they call it is 59 %. So the goal also
needs decisions that are moved out of such methods.

| Class | Decisions |
|---|---|
| `IrJoined` | the three ways to make a text of a rule, and whether it is a literal |
| `IrTyping`, `IrNumbers` | which types the operators and conversions of a contract take, the width and sign of a number type |
| `BindingDecisions` | the integer type and the contract type behind a type of .NET, the contract operator for one of C#, which methods can carry a rule, which conversions concern an enum, which arithmetic a contract can say |
| `ReleaseDecisions` | exit codes and their precedence, when a delivery may be released, whether a proven level suffices, which other SDK counts |
| `MethodFormat`, `ToolRun` | the header and operands of a method body, which flags leave a call to its IL; what the end of a tool run means |
| `ProgramArrays`, `IrArray`, `ProgramDecoder` | the token of an entry of an array, the type its bits have, for which opcodes a message says more about arrays ([ADR-29](ADR-29-new-arrays.md)) |
| `MetadataFlags` | which access a type, field or method gives and from where it can be used, whether an initializer can run before a method, which flags of types, fields and methods the model does not know, and what single ones say |
| `ProgramFilters` | whether an instruction belongs to an exception filter, whether it leaves the heap alone, which local variable or parameter it reads or stores |
| `RunDecisions` | the exit code of `accept`, the limits of `--timeout`, native code in a DLL, the status of a rule without an answer of the prover, whether a type of the contract is the one of the DLL, whether a method is of the kind the contract names and has a body, which proof a release run counts |
| `Toolchain` | how many rules are checked at the same time, from the setting, the cores and the memory |
| `IrExpr`, `IrObservation`, `IrSlot`, `ObjectTranslator`, `SourcePath` | of a node of a contract that these methods make: its kind, type and operator, and which object it refers to; not its operands, because a clause for `1.1.2` cannot name the entries of a list |
| `IrTarget`, `IrField`, `AttributeContracts` | the type a method returns and the exception where there is none, when two fields are the same, which calls are clauses of a contract |
| `LeanEmitter`, `LeanRunner`, `Hints`, `LoopQuestions` | the names of the theorems, the text that is kept of a proof, what Lean is asked about a finished theorem |
| `TypeTexts`, `SignatureTexts`, `NameProvider`, `KindProvider`, `ProgramKind` | how a type stands in a signature, and the fields of each kind of value |
| `ProofWorkspace`, `ToolchainLockFile` | the text of the Lake package of an earlier version, by which it is recognised, and the message about a lock that cannot be read |

Most of these decisions stood inside longer methods and were moved out to be provable.

## Lists of known flags (issue 149)

The tables in a proof file come from the metadata, and Lean takes them as given (A13). What the extractor does not ask for is missing there without a trace. It once asked for single flags it knew to be bad, so
a flag that got a meaning later went through, as the extended layout of .NET 11 did ([ADR-23](ADR-23-structs.md)). Now it goes by lists of what it knows, as `RunsOnlyItsIl` already did for the implementation flags:

| Row | Known | Mask | So refused, among others |
|---|---|---|---|
| class or struct | visibility, `SequentialLayout`, `Abstract`, `Sealed`, `SpecialName`, `Serializable`, `UnicodeClass`, `AutoClass`, `BeforeFieldInit` | `0x13258F` | `Import`, `WindowsRuntime`, `HasSecurity`, `RTSpecialName`, every bit without a name |
| field of an object | access, `InitOnly`, `NotSerialized`, `SpecialName`, `HasFieldMarshal` | `0x12A7` | `Literal`, `HasFieldRVA`, `HasDefault`, `PinvokeImpl` |
| method | access, `Static`, `Final`, `Virtual`, `HideBySig`, `NewSlot`, `CheckAccessOnOverride`, `Abstract`, `SpecialName`, `RTSpecialName` | `0x1FF7` | `UnmanagedExport`, `PinvokeImpl`, `HasSecurity`, `RequireSecObject` |

- **Known** means that the flag changes nothing about what the IL does, or that the extractor looks at it itself. `MetadataFlags` says which of the two for each, with the section of ECMA-335.
- **A number of several bits counts as a whole.** Each bit of the access is known, but the value 7 has no meaning at a field or a method, and neither have the two bits for the format of strings together
  (`CustomFormatClass`, `0x30000`) at a type. A mask alone lets both through. .NET 11.0.1 loads no struct with a sequential layout and the second one.
- **Where.** At every class with its base classes, every struct, enum and delegate type, every method and every field that gets into the tables, and for the types, fields and constructors behind a
  `static readonly` field ([ADR-30](ADR-30-objects-in-static-fields.md)), and at everything that is loaded with them (next point). A type that is only the place of a static method or field can also be an interface or have any layout. A static field has `Static` besides; one that
  is also a constant or has data in the file is refused. The number of an enum has `RTSpecialName`. Interfaces, explicit and extended layouts, static fields used as those of objects, and `PinvokeImpl` keep their own message.
- **Members that nobody uses** (`ProgramRows.cs`). The runtime reads all fields and methods of a type when it loads it, and with an unknown flag at one of them it loads none of it. So the extractor also goes through all members of every type that the program uses or
  names, as an entry of a new array, as a type argument or in a `catch` for example, and of the types loaded with these: base classes, interfaces, the types around them, those of values in their fields, constraints, and for an override with another result type (`PreserveBaseOverridesAttribute`) the results that the runtime compares. The same holds for a method that needs only the plain values of `CilExtractor`. Known there is more, because the code never comes to these members:
  a constant (`Static`, `Literal`, `HasDefault`) with its value, data in the file (`Static`, `HasFieldRVA`) with its place, a native import (`PinvokeImpl`) with the name of its library, and `HasSecurity` at a method. The implementation flags have a list as well: `NoInlining`,
  `ForwardRef`, `NoOptimization`, `PreserveSig`, `AggressiveInlining`, `AggressiveOptimization`, `Synchronized` at a method of a class, `Async` at one that returns a task, and at the methods of a delegate type `Runtime` alone. A type that is only loaded can have `Import` if it is
  an interface with a GUID, as C# writes it. A type that the runtime does not load for the method, such as the class of an object in a field nobody reads, does not count.
- **Next to the flags** the extractor now asks for the marks of the static constructor and the constructor of the class that C# writes for lambdas, because the runtime does not run a static constructor without them, and refuses
  such a class or a delegate type that is abstract. It refuses an abstract method where one would have to run; before, it stopped there with an exception.
- **Measured on 2026-12-25** in the DLLs of Selvage, of `Invoice` and of `Filing`: no row there has a flag outside of the lists, apart from those with a message or a rule of their own (interfaces, explicit layouts, constants, data in the file, the number of an enum).
  In the shared frameworks of .NET 10.0.16 and 11.0.1 there are besides these `HasSecurity` at 6 classes, `RequireSecObject` at 44 methods with a body, `Import` at interfaces, and native imports.
- **Asked elsewhere** is, since issue 324, whether known flags contradict each other or the rest of the metadata, such as the visibility of a nested type at one that is none, or `RTSpecialName` at an ordinary method. In a test with every single
  bit of a small DLL, the runtime then loaded no such type (`TypeLoadException` or `BadImageFormatException`) wherever its result was not the one of the tables. Such a type is refused with those that do not load ([ADR-14](ADR-14-lists-comparers-any-order.md), decision 10).

`MethodFormat.RunsOnlyItsIl` stays as it is approved and still asks for `PinvokeImpl` itself. Writing the words themselves into the proof file, so that Lean can check them, would change every obligation and is not done.

## What is not proven

**Not every method can carry a rule.** Counted on 2026-12-25, before the 53 rules of 2027-01-01, with the extraction of `1.1.0`: of 1032 handwritten methods and getters in the five projects, counted as `SelfVerificationTests` finds them,
it accepts 154 and refuses 878. A constructor cannot carry a rule. Marking the others would leave the build open for good, because an open proof cannot
be let through (AGENTS.md, section 3). The reasons are limits of Selvage: strings that are put together, most type tests and
static fields, generic methods, interfaces, and calls into other assemblies such as Roslyn.

**What the extraction accepts and still has no rule** stands in `SelfVerificationTests` with the reason. 35 of these methods wait for a later version, because this checkout describes them and the published `1.1.2` does not: 15 make a text of a number or an enum
([ADR-64](ADR-64-numbers-and-enums-as-text.md)), seven read a list in a field or behind an interface ([ADR-61](ADR-61-lists-in-fields-and-interfaces.md)), six use `StartsWith` or `EndsWith` ([ADR-60](ADR-60-starts-and-ends-of-strings.md)), four ask a condition for every entry
([ADR-63](ADR-63-any-and-all.md)) and three ask a set or a dictionary ([ADR-62](ADR-62-questions-for-a-key.md)). As soon as a later version is referenced, a test fails until all of these have a rule or another reason.

The others stay without one. Instance members of a struct and constructors cannot carry a rule. Some methods take lists of any objects, or objects or structs of .NET. Some only return a field or a constant, so a rule would repeat the body. `PipelineOptions.Format` throws an exception class of the
assembly, which `Spec.Throws` cannot name (`SEL1016`), and `SourceTrace.Outside` chooses between two exception classes, which a clause cannot tell apart (`SEL1001`).

With `1.1.0` as the gate, a defect of that version could have approved a rule here: it [can prove false rules](../status.md#false-proofs-of-published-versions). `1.1.2` proved the 154 rules from before anew, unchanged and without exception. With it, 53 methods got a rule that had waited for it. They join strings ([ADR-31](ADR-31-joined-texts.md)), make an array ([ADR-29](ADR-29-new-arrays.md)) or are static members of a struct ([issue 111](https://github.com/simon-ai-labs/selvage/issues/111)). Three were open or too large with `1.1.0` and are proven now:
`IrField.Equals`, `IrTarget.Returns` and `AttributeContracts.IsClauseName`.

`SelfVerificationTests` fails when any other method or getter that the extraction accepts has neither a rule nor an entry with a reason there, so a new one
cannot be forgotten.

**The rules cover the decision, not its use.** That `ReleaseEvaluator` reads the evidence correctly and passes the right values to `ReleaseDecisions`,
or that the binder asks Roslyn the right question before `BindingDecisions`, is shown by tests only. A `Spec.Requires` is an assumption about the
callers and is not checked at run time. The rules were written together with the code by the same author; a wrong idea shared by both stays proven
(assumption A9).

## Consequences

- A Release build needs Lean, which the package fetches on the first build, and nuget.org. A Debug build of this repository leaves the package out, proves nothing and needs no Lean. The
  unit tests in CI run in Debug; the jobs `self-verification` and `self-application` build Release and so prove the rules.
- The first Release build on a machine also builds the proof library, once for all five projects ([ADR-17](ADR-17-shared-library.md)). Later builds keep
  proofs of methods that did not change ([ADR-19](ADR-19-reuse-per-method.md)).
- After a release the version of this checkout is raised to the next one with the suffix `-dev`, so that no package made here carries a published number,
  and the reference is raised to the release: `Directory.Packages.props`, then `dotnet restore --force-evaluate`, a Release build, and
  `selvage approve` where the build asks for it.
- `selvage approve` restores the packages of a project for Debug and then reads it in Release ([issue 491](https://github.com/simon-ai-labs/selvage/issues/491)). Here both have to see the package, so it is called with the environment variable `SelvageSelfVerification=true`. Otherwise it ends with an error of the compiler
  about `Verify`.
- `selvage approve` also belongs to every pull request that adds a rule here, not only to a new version ([issue 163](https://github.com/simon-ai-labs/selvage/issues/163)). Whoever approves reads the new contracts before, and the pull request says who that was. The test
  `EveryRuleIsApproved` fails as long as the list of a project lacks a rule or has one too many.
