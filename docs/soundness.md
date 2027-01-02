# Trust base and residual risks

## What a `Proven` rests on

1. Lean 4 (`v4.37.1`) and its kernel.
2. The CIL model in `proofs/Selvage/Cil/`: that decoder (`Decode.lean`) and semantics
   (`Semantics.lean`) say what ECMA-335 says for the instructions of the profile
   ([ADR-04](adr/ADR-04-own-cil-model.md)), and the path check (`Paths.lean`) accepts only methods the
   runtime runs ([ADR-08](adr/ADR-08-valid-paths.md)). It is Selvage's own code.
3. For rules about objects, calls, `new` and lambdas: the program model in `proofs/Selvage/Program/` (`Model.lean`,
   `Decode.lean`, `Paths.lean`, `Rule.lean`; [ADR-05](adr/ADR-05-objects-enums-lambdas.md)). It is Selvage's own code as well.
4. The rest of the reviewed Lean library `proofs/Selvage/` (expression semantics, `Obligation`).
5. The extractor (`Selvage.Backend.Lean/CilExtractor.cs`): that the bytes in the proof file are the
   body of the named method in the DLL with the hash in the evidence. For a program also that its tables (`ProgramTables.cs` for methods, members of .NET,
   fields, classes and static fields, the only place that adds a row to them; `VirtualCalls.cs` for the overrides; `ProgramExtractor.cs` reads the methods and says what goes into a row)
   say what the metadata of the DLL says: which method, field or class a token names, the types and the base classes,
   which override a virtual call reaches, and which static fields only ever hold one cached lambda, one constant or one object ([ADR-30](adr/ADR-30-objects-in-static-fields.md)).
6. The Selvage code that generates the proof files, computes hashes, reads Lean's output and compares.
7. The rules at the methods and the translation of each C# clause into the contract. `ClauseMeaningTests` compares the translation with compiled C# for a product of all integer types, enums, `bool` and their `Nullable`,
   the operators and kinds of constants, at boundary values. It is a sample and not a proof, and does not cover names, `#if` or which field a property reads.
8. The reading of compiler inputs (sources, options and references) and their comparison with the portable PDB.

A mistake in either the translation or the compiler inputs can change the question being proved. No later stage detects that change reliably. The counterexample search also uses the translated contract. See [false proofs of published versions](status.md#false-proofs-of-published-versions).

Not trusted: the C# decoder and path check, except for two questions about a program (see "The tables of a program" below). The proof file contains the method it read as a readable program, and
Lean checks that the bytes decode to exactly this program and that every path of it is valid code. The proof tactics are not trusted
either; whatever they produce is checked by the kernel. The symbolic execution of programs is not trusted: `conditions_sound`
in `proofs/Selvage/Program/Conditions.lean` proves that what it leaves to show implies the rule.

## Defence against false proofs

Every Lean file in the directory of the proofs is subject to a source rule (SEL4011), except those in `.lake/`, which Lake writes, and in `SelvageGenerated/`, which every run writes anew. A violation ends `verify`, `accept`, `check` and `approve` before
Lean compiles the library and before anything is proven or decided:

- Everywhere, also in the library `proofs/Selvage/`: no `axiom`, `sorry`, `native_decide`, `reduceBool`, `ofReduceBool`, `unsafe`, `unsafeCast`, `initialize`, `builtin_initialize`,
  `implemented_by`, `extern`, `run_cmd`, `run_elab`, `run_meta`, `#eval`, `#reduce`, `#exit`, no attribute list that begins with `macro`, `term_elab`, `command_elab`, `tactic`,
  `default_instance`, `app_unexpander`, `csimp` or `export`, and no `set_option debug.`: with `debug.skipKernelTC` Lean adds a theorem without asking its kernel. Other
  options are allowed: the library raises `maxRecDepth` and every generated theorem of a rule `maxHeartbeats`, which limit only the effort of the search.
- Outside the library also no declaration of syntax (`macro`, `macro_rules`, `syntax`, `declare_syntax_cat`, `notation`, `infix`, `infixl`, `infixr`, `prefix`, `postfix`, `binder_predicate`, `elab`, `elab_rules`)
  and no instance for literals or coercions such as `OfNat`. The library needs these for its tactics. A Lean file outside it and outside these two directories blocks every result anyway, whatever it holds.

In addition, the comparison checks the axioms reported by Lean (SEL4008).
In the pinned Lean 4.37.1 this list can be too short: `#print axioms` can miss axioms of imported declarations ([Lean issue 15226](https://github.com/leanprover/lean4/issues/15226), repaired for 4.38).
No case is known in the library of Selvage; for 760 of its 19,004 constants the list was compared with a walk over everything they use, and none was too short ([issue 559](https://github.com/simon-ai-labs/selvage/issues/559)). Beside this check stand the forbidden words in Lean files (SEL4011), the comparison of the library
with that of the tool (SEL4029) and, at a release, the second kernel, which collects the axioms itself from everything the proof rests on (SEL4028).

**Answers are no evidence.** `selvage status`, `candidates`, `method`, `bind`, `result`, `explain` and `guide`, and the server `selvage mcp` that passes them on, prove nothing and have no part in the
decision about a release. `candidates` is a forecast, and `result` repeats what the last build found, with a status only if that build is still about the current files. No decision reads what they write. The
server cannot approve or accept anything, so an assistant with it can do no more about a verdict than one without it: whoever can write to the repository can change rules, and the comparison with the approved
rules (`SEL4003`, `SEL4004`) is what finds that ([ADR-69](adr/ADR-69-server-for-assistants.md)).

## Known residual risks

- **Commands that build or compile a project are for a repository you trust.** MSBuild runs what the project, its `Directory.Build` files and the SDK that `global.json` names tell it to. `selvage status` only evaluates the project, with the installed SDK.
- **The source rule is a text filter.** It recognizes patterns, not semantics. A proof author with
  malicious intent could find Lean mechanisms that the filter does not know (for example local
  instances that reinterpret literals, a macro of the library that sets an option without the command `set_option`, anything inside the braces of an interpolated string, which counts as text, or a token that the library declares itself and that contains a quotation mark or the beginning of a comment: only Lean knows its table of tokens, and the filter knows those of Lean 4.37.1). Countermeasures: review of the proof files and the comparison of
  the theorem type printed by Lean with the required statement, character by character except for
  line breaks.
- **Name binding of the required type.** The proof file names definitions fully qualified. Whoever
  changes `proofs/Selvage/` changes the meaning of all rules. `verify`, `accept`, `check` and `approve` therefore compare these files
  and `Selvage.lean` with the library that came with the tool, before anything is proven or decided, and refuse a missing or a changed one
  (SEL4029, [ADR-03](adr/ADR-03-release.md)); a source that changes while Lake compiles the library is a failed run (SEL4010).
  This finds an outdated copy and an accidental change, not somebody who also replaces the library next to the tool. A tool started from a
  checkout brings no library; its result has a note that nothing was compared.
  The tool checks the Lake configuration separately, even in a checkout. Only the complete generated or reviewed
  `lakefile.toml` templates are accepted. A different source directory, kernel options or an alternative `lakefile.lean`
  stop the run with SEL4029. The proof tree digest includes the lakefile. The tool, working directory and compiled
  files in `.lake` still require a trusted environment.
- **No independent second verifier.** The plan requires a repeated check by a second
  person (LS-52). This is open.
- **The CIL model is reviewed by nobody outside this project.** A mistake in it makes proofs wrong
  without Lean noticing. Countermeasures: the model is small; its opcode table is compared with
  `System.Reflection.Emit.OpCodes` by a test; self-tests in `proofs/Selvage/Cil/ConformanceExamples.lean` (`lake build Selvage.Cil.Conformance`) cover
  overflow, stuck and rejected bodies; `Conformance.lean` runs 1576 cases from the IL tests of the .NET
  runtime and 156 own cases through decoder and semantics, and a unit test runs the same bytes on the
  .NET runtime, once compiled without optimisation and once with it. Every instruction of the profile has at least one case. `Program/Conformance.lean` does the same for the instructions only the model of programs knows: 975 cases from the IL tests and 203 own ones about unsigned numbers, division, shifts and conversions. `ConformanceRuns.lean` runs 160 valid whole programs
  (1280 runs, also on the .NET runtime) and 240 damaged ones (960 runs; 71 of them are still valid code), and compares them with an independent
  interpreter (`eng/conformance/programs.py`); 80 further bodies have to be refused. All these are samples, not a proof.
  `ConformanceLaws.lean` proves for all values what the instructions compute and refuse, in terms of integers, and that
  wrong rules about given bytes have no proof. It also proves that a method the path check accepts never gets
  stuck in the model; that the runtime accepts it too is tested, not proven. The laws were written by the authors of the model; the counterexample search runs the same method on the real runtime.
- **The program model has fewer checks than the CIL model.** It takes arithmetic, comparisons and constants from the CIL model.
  References, fields, arrays, lists, calls, `new`, virtual calls and delegates are new. `ProgramModelTests` compiles generated and handwritten
  C# methods in Release and Debug, runs them on the .NET runtime and in the model, and compares the results and the kind of every exception;
  `Program/ConformanceExamples.lean` holds self-tests and refused programs (`lake build Selvage.Program.Conformance`; the library alone does not run them). The IL tests of ILVerify (513 methods in 40 files of
  `dotnet/runtime`, imported by `eng/conformance/ilverify.py`, which adds the version and the key of .NET to their references) go through the extractor: of the 310 called invalid, 290 are refused, and
  `IlVerificationTests` gives a reason for each of the other 20. ILVerify asks for type safety, which is more than the runtime asks. Lean refuses what the C# path check calls an invalid path,
  and an accepted method without a loop that the runtime can load ends in the model as on the runtime, or gets stuck. `GeneratedIlEndsInTheModelAsOnTheRuntime` writes legal IL that
  Roslyn does not write (`IlPrograms`): class chains with `newslot`, `final` and rows of `MethodImpl`, static fields used like fields of an object, readonly fields that another method writes to, constructors in place that throw halfway,
  and nested regions. 100 programs from a fixed seed and the errors of 1.1.0 in this area as fixed programs are refused, or end in the model as on the runtime. There are no laws for this model as there are for
  the CIL model, and these runs are samples, not a proof.
- **The tables of a program are not checked by Lean.** Lean decodes the bytes, but what a metadata token names comes from the
  extractor. A mistake there makes proofs wrong; the runs of `ProgramModelTests` and the unit tests of the extractor are the countermeasure.
  The numbers that stand there for tokens no body names are part of these tables ([ADR-52](adr/ADR-52-token-labels.md)).
  The numbers in the part `Portable` of a proof file are not: Lean checks that this program is the one in the bytes of the DLL but for exchanged tokens, by a theorem of the library ([ADR-68](adr/ADR-68-programs-without-tokens.md)).
  A type of .NET is recognised by the name, the version and the key of the assembly the DLL refers to (A13).
  The metadata keeps the namespace, the name and the type around a nested one apart, and the runtime looks for exactly these, but the extractor compares one text, such as `N.T/C`. So it refuses an assembly in which that text could stand for two types,
  or in which a name of a type, method, field or referenced assembly holds U+FFFD, as every byte reads that is no UTF-8 (`ProgramNames.cs`), and the text by which a rule finds its method marks a type that no contract can name ([ADR-05](adr/ADR-05-objects-enums-lambdas.md)). For an attribute it is the other way round: there the runtime joins the two itself, and so does the extractor.
  Up to and including 1.1.0 neither held, and false rules were proven about DLLs changed after the compilation, which no compiler writes.
  The tables have no place for something in the metadata that the extractor does not ask for, so an omission leaves no trace in the proof file. For the flags of a type, a field and a method the extractor therefore
  has a list of those it knows (`MetadataFlags`, [ADR-16](adr/ADR-16-self-verification.md)): a row with any other bit, or with a value without a meaning, ends in `SEL1101`. That holds for the types the program uses or only names, for the types loaded with them
  (base classes, interfaces, the types around them, those of values in their fields, constraints, and the results that the runtime compares for an override with another result type), and for all fields and methods of these, because the runtime reads them all when it loads a type. Members that nobody uses have lists of their own. Other types of the DLL do not count. Whether known flags fit each other, the signatures and the rest of the tables is asked with the loading of a type
  ([ADR-14](adr/ADR-14-lists-comparers-any-order.md), decision 10); 1.1.0 did not ask that and proves false rules about a DLL changed in that way. For everything else in the metadata there is no such list:
  the rows of other tables (`MethodImpl`, `ClassLayout`, custom attributes, which the runtime takes by name) and signatures. Proven is that the code follows the lists; that they are right, and that the
  extractor looks at every flag it says it looks at, is trusted. Up to and including 1.1.0 the extractor only asked for single flags known to be bad.
  Three things only the extractor checks, because the tables do not say them: that a method has access to the members it uses, that `newobj` names
  a constructor of a class that is not abstract, and that the token of an instruction names what the instruction needs: an entry of the heap of strings, a type, a method or a field.
  Any four bytes can stand there, and the tables also hold tokens of the model itself ([ADR-29](adr/ADR-29-new-arrays.md), decision 9).
  A struct in a local variable that is read before anything is stored to it is no further one: only C# refuses the method, but in the model the variable has no value, so a run that uses it gets
  stuck and nothing is proven about it ([ADR-23](adr/ADR-23-structs.md), point 4).
  One thing the tables say and Lean does not use: which `Nullable<T>` or struct a value is. For Lean all `Nullable<T>` are alike on the stack, and all structs, while the runtime reads, copies and clears
  as many bytes as the type has. The extractor compares the type of `initobj` with that of the variable, and `ProgramPaths.cs` those of every other use. The type of a delegate is not in the tables that Lean gets either, and `SequenceEqual`
  calls a delegate as well: a call is refused if the program makes a delegate that takes another `Nullable<T>` or struct there, unless `ProgramPaths.cs` can follow the types of all delegates
  ([ADR-20](adr/ADR-20-nullable-values.md), [ADR-23](adr/ADR-23-structs.md)). Up to and including 1.1.0 nothing did, and false rules about code that no C# compiler writes were proven.
  The tables do not say either which class the DLL names where a value goes: for Lean every object is a reference, `Row[]` and `Cell[]` are arrays of objects, and `IEnumerable<Row>` is an object. The model asks the object for its class, but the optimizing compiler of the runtime believes the DLL: for an object of another class it calls the methods of the
  class it was told, answers `is` without a look at the object and reads fields the object does not have ([ADR-05](adr/ADR-05-objects-enums-lambdas.md)). `Enumerable.SequenceEqual<T>` depends on the types of the entries: for a comparer or a `List` of
  another class the runtime does not find the interface and throws `EntryPointNotFoundException`, and arrays of another class .NET 11.0.1 hands to the comparer, whose method then runs on objects it was not compiled for. So `ProgramPaths.cs` follows the exact types of all objects through local variables, parameters, results, fields, entries of arrays, `catch`, the object a method is called on or a delegate is made on, what a delegate gets and gives back, and what the initializers of static fields store, and
  `ProgramTypes.cs` says which converts to which without a cast. Where one is known to be used as another, or one whose type is not known comes to where it matters, the rule ends in `SEL1101` ([ADR-14](adr/ADR-14-lists-comparers-any-order.md), decision 8). Both files are trusted in that, and so is what the core library of the .NET the tool runs on says about the base types of its own types. The published 1.0.1 and 1.1.0 have no such check and prove a false rule about code that no C# compiler writes.
  For a member of .NET the tables say what it takes and returns, but not that .NET has it. The runtime looks for it by its whole signature and throws a `MissingMethodException` where there is none, so the extractor compares the signature of every described member with the one .NET has ([ADR-14](adr/ADR-14-lists-comparers-any-order.md), decision 9). The published 1.1.0 does not and proves a false rule about such code, which no C# compiler writes.
  The same holds for a member that is known by its types alone, in front of a `throw`, and for every type of another assembly that a method names. The extractor (`ReferencedAssemblies.cs`, trusted in that) looks for them in the files of the .NET the tool runs on and in the libraries next to the DLL, and refuses what is not there or is no longer what the DLL takes it for, a class that is a struct now for example, and a library that does not load (`SEL1101`, decision 10). The published 1.0.1 and 1.1.0 do not:
  they prove a false rule for a changed DLL, and also if a later version of a library, put next to the DLL, no longer has the method.
  A later version of a library can also keep a type from loading of which the DLL names nothing that is gone: a class of the assembly implements an interface that has one more method now, overrides a method that is `sealed` now, a type argument no longer meets a constraint, an interface of a library extends one of another library that is a class now, a further library holds a struct in a field or an array that is a `ref struct` now, or a struct is too large now or has a number on the bytes of an object. It can also get a module initializer that throws before the method runs. `ReferencedLoading.cs` with `ReferencedLayout.cs` (trusted in that) asks for the types that a method needs, those of the libraries included, what the loader of the runtime asks, and refuses what does not load (`SEL1101`, decision 10).
  The published 1.0.1 and 1.1.0 prove a false rule there. The same questions refuse what C# writes in one DLL without any library, such as `class Both<T, U> : Only<T[]> where T : U where U : Go` over `class Only<T> where T : IEnumerable<Go>`: .NET 11.0.1 ends the process there ([issue 320](https://github.com/simon-ai-labs/selvage/issues/320)). Two libraries that were each compiled against an earlier version of the other one can have interfaces that are each above the other one; no such type loads, and it is refused as well. What is left is assumption A28: a process that runs with other files than those or without tiered compilation, what only Windows can bring about, and the few things in a DLL that no compiler wrote which are named there.
  A member that is there can still be one that .NET cannot call, and it throws when it compiles the call: a method with `__arglist` outside of Windows, or a native method of a library that it looks for already then (`SuppressGCTransition`), also in a short method of a library that becomes a part of the one that calls it. These calls are refused, too (`SEL1101`, decision 10). The published 1.1.0 proves a false rule for each of these and for the two interfaces, 1.0.1 for the calls.
- **Structural comparison depends on field discovery.** For [`Spec.SameValues`](structural-comparison.md),
  the binder enumerates stored fields using Roslyn. The contract digest includes each structural type
  and its complete projected layout. Before generating or reusing a proof, the CLI independently
  checks names and field types against all instance fields in the DLL, including empty classes.
  A mismatch blocks the proof (SEL1101). The kernel still trusts metadata resolution and the
  translation of those fields into the condition. Equal field values permit different sharing and say nothing about user-defined equality.
- **A comparison of arrays or lists defines its own meaning.** What `Spec.SameValues` and `Spec.SameValuesInAnyOrder` say about two arrays or lists is
  defined in `Rule.lean`, and arrays, lists and their instructions in `Model.lean`; both are trusted ([ADR-10](adr/ADR-10-arrays-and-loops.md),
  [ADR-14](adr/ADR-14-lists-comparers-any-order.md)). The theorems in `Loop.lean` and `Count.lean` are proven, and where a loop starts and which method
  counts is only a guess that Lean checks. That equal numbers mean "the same in some order" is proven as well (`anyOrder_iff`).
- **The model decides what an array is.** What creating an array, storing into it and reading it do, which arrays the runtime takes for one another, and what a clause about
  the length or an entry means is said in `Model.lean`, `Paths.lean` and `Rule.lean`; all of it is trusted ([ADR-29](adr/ADR-29-new-arrays.md)). A store that .NET may refuse
  with `ArrayTypeMismatchException` has no next step in the model, so nothing is proven about it. `Array.Empty<T>()` counts as an array that is there before the call (A27).
- **Framework behavior is assumed.** `List<T>.Count`, its indexer, its enumerator as `foreach` uses it ([ADR-80](adr/ADR-80-foreach.md)), `EqualityComparer<T>.Create`, `Enumerable.SequenceEqual` and `Enumerable.Reverse<int>(int[])` are
  in the model as their sources say (A20). Behind `IReadOnlyList<T>` and `IReadOnlyCollection<T>` the model takes a list for granted; that is an assumption about the caller
  (A44, [ADR-61](adr/ADR-61-lists-in-fields-and-interfaces.md)), and so it does behind an `IEnumerable<T>` that is passed (A50). An `ImmutableArray<T>` is the reference to its array (A51). That an entry that is a struct or a tuple is never null is a precondition in the statement of each rule that asks a condition for the entries, and nowhere else
  ([ADR-77](adr/ADR-77-more-sequences-and-entries.md)). Of a set or a dictionary the model knows only that it answers the same about the same key (A45, [ADR-62](adr/ADR-62-questions-for-a-key.md)). `Any` and `All` with a condition are written down as a `SequenceEqual` of the sequence with itself (A46, [ADR-63](adr/ADR-63-any-and-all.md)). In a clause the condition sees the arguments and the result of the call ([ADR-73](adr/ADR-73-conditions-over-entries.md)). `Count(p)`, `First(p)` and `FirstOrDefault(p)` are written down as a loop over the entries, and Lean proves what the loop found (A49, [ADR-74](adr/ADR-74-searches.md)). `Where` and `Select` are written down as objects that remember their source, `ToArray` and `ToList` as a loop that reads them, and a query that leaves the method is refused (A49, [ADR-75](adr/ADR-75-queries.md)). In the clause, what a condition means for null, no entries and the state before and after the call stands in `Rule.lean` and was compared with the runtime. So was an entry at a position that a parameter, a field or the result says ([ADR-79](adr/ADR-79-entries-at-a-position.md)): the array and the position each say for themselves whether they are read before or after the call, and a position outside has no value, so the clause does not hold. Lean executes the supplied comparer. The [finite traversal](adr/ADR-13-finite-traversal.md)
  uses an integer array on each side and a checked instruction pattern. Its loop, termination and disposal are
  modeled in `Finite.lean`. The correspondence to framework code, including the empty-array shortcut, is trusted.
  Which object `Reverse` returns differs: .NET shares the empty array, the model does not. `Program.valid` refuses every method that could ask.
  Changing the verifier's CoreLib or LINQ binary changes the generated proof file. Deployment still has to preserve these semantics.
- **Exceptions as a result have a meaning of their own.** What `Spec.Throws` asks for is defined by `outcome`, `EndsAs`, `HoldsT` and `Contract.Throwing` in `Statements.lean`, and
  which exception an instruction raises in `Model.lean`; both are trusted ([ADR-12](adr/ADR-12-exceptions-and-loops.md)). The constructors of .NET are not run, whatever their arguments are (A19).
- **Clauses at loops are not trusted.** `Spec.Invariant`, `Spec.Decreases`, the offset of the loop and the slots of its variables only choose how the proof is led. The statement does not
  contain them, and the theorem that a loop with them ends and keeps the rule is proven in `Invariants.lean`. The same holds for the shape of the state at the head of a loop, which the tactic guesses: that every
  arrival has it, and that nothing from before the call was changed, is shown by Lean ([ADR-12](adr/ADR-12-exceptions-and-loops.md), points 10 to 12). What a condition over entries says at single positions is taken from its meaning by proven theorems (point 15).
- **Preconditions at calls.** [ADR-46](adr/ADR-46-call-preconditions.md) adds `Contract.CallsHold` to the theorem.
  The kernel checks the audit of the actual dispatched bodies for all admitted starts. Both reads of the pre-state
  and ordinary field reads use the heap at entry. The binding of source predicates to method tokens depends on
  extraction. A caller without `[Verify]` has no independent guarantee, even when a verified path passes through it.

- **Objects do not keep promises.** A rule about an object holds for every value of its fields, also for those a constructor
  would refuse, unless the class has a `Spec.Always`. Otherwise use `Spec.Requires` to restrict the admitted states. A field that no clause mentions may change.
- **`Spec.Always` is an induction that Lean does not see.** Lean proves for each constructor that it ends with the condition, and for each writer that it keeps it. That these are all, that nothing
  else writes the fields, and that an exception leaves no object behind that breaks it, is read from the DLL by `ClassWrites` in C#, and that all of the rules are proven is decided with the evidence.
  An error in either could let a method start from a condition that does not hold ([ADR-66](adr/ADR-66-rules-of-a-class.md), A48).
- **One kernel in a build, two in a release.** In a build the kernel of Lean checks each proof when it checks the proof file. `selvage accept`,
  and `verify` with `--second-kernel`, has `nanoda` check the finished proofs again in one call, with everything they rest on
  ([ADR-11](adr/ADR-11-second-kernel.md)). Both read the same statement: an error in the exporter, the extraction or the library's meaning is not found this way.
  `con-leche` then compares every definition behind the statement with the library that came with the tool (`SEL4033`, [ADR-56](adr/ADR-56-definitions-behind-the-statement.md)), so a release does not rest on a library that somebody replaced. An ordinary `verify` does not compare
  the compiled files of a Lean package named with `--proofs`, and a tool from a checkout has nothing to compare with.
- **The download of Lean.** `selvage setup` unpacks only an archive with the SHA-256 in
  `toolchain.lock.json`. The digests are those GitHub states for the release files of Lean. What is unpacked
  under `~/.selvage/lean`, or installed there by elan, is not hashed again; only its version is compared.
  Whoever can write there can replace the prover. The images of `eng/docker` take the same archive and compare the same digest while they are built
  (`eng/ci/install-lean.sh`); in a finished image only root can write to Lean. Their .NET SDK has an exact version and their base image a tag, both without a digest in this repository.
- **Compiled library.** Lean loads the library from `~/.selvage/library`. Before each run that starts Lean, every module there is compared with the list of digests that came with the packages, and a module that is changed, missing or
  additional is never used ([ADR-55](adr/ADR-55-one-library-for-the-machine.md), `SEL4010`). Whoever can write there can still change a file between the comparison and the moment when Lean opens it. A tool without that list (from a checkout), and a Lean package named with
  `--proofs` or `SelvageProofs`, are compared only with what this machine compiled: whoever can write there can change what the names mean without changing the hashed sources. For a release with one of these, verify from a clean checkout and without a `library` directory below the home of Selvage.
- **An unchanged build trusts its own record.** The verifier is not started if a list with the digests of all inputs equals that of the last run which proved every rule, and the receipt names this DLL ([ADR-54](adr/ADR-54-unchanged-builds.md)). Both lie below `obj/selvage`. Whoever can write there can forge them, as with the receipt that `publish --no-build` reads.
- **The committed digests require a trusted writer.** Debug and Release regenerate the proof for each rule. If its digest matches the entry in `selvage.proofs.json` beside the project, the build skips Lean for that rule. Commit this generated file and never edit it. A contributor can invent a matching digest. For untrusted changes run `dotnet build -p:SelvageReuseProofs=false` to prove everything and refresh the file. A second kernel always requires fresh proofs. `selvage accept` neither reads nor writes the file.
  A matching line binds the regenerated theorem to the versions of Selvage and Lean, the proof library and the lock.
  It cannot attest that Lean ran. If only the numbers of members moved in the DLL, a second line stands for the proof of the same program without these numbers, and Lean checks in this run that the proof holds for the bytes of the current DLL
  ([ADR-68](adr/ADR-68-programs-without-tokens.md)). What is kept is the first, what is checked anew is the second. An invented line has the same effect as before. A counterexample still refutes the rule, but the search can miss one.
  `selvage check` compares the line again and therefore also needs a trusted file ([ADR-43](adr/ADR-43-proof-digests.md)).
- **A Debug build can take proofs of the local store.** Lean accepted them earlier for this user, for example of an edit. The build compares the theorem and the proof file that it has generated from its own assembly, the versions and the original report,
  and an HMAC whose key only this user can read. A program of the same user can read the key and seal an invented report. Release builds, `accept`, `check`, delivery and every build with a second kernel ignore the store, and evidence that names it is refused
  there ([ADR-50](adr/ADR-50-local-proof-store.md)). To do without it in Debug as well, build with `-p:SelvageReuseProofs=false`.
- **What an editor shows is no evidence.** It comes from a faster call of Lean, holds for the text in the editor, and does not compare the approved rules. No receipt is written, so no build and no delivery can rest on it ([ADR-49](adr/ADR-49-verification-of-edits.md), [ADR-51](adr/ADR-51-lean-for-edits.md)).
- **The evidence is not signed.** The decision recomputes everything that can be derived from the
  contract and the DLL, but whoever may write to the evidence directory can invent a report of Lean
  about the right proof file. `selvage check` therefore needs evidence from a trusted place; where that
  is missing, `selvage accept` proves everything again.
- **A successful build can have open rules.** Review the nearest `selvage.config` and the result before relying on a build. [ADR-42](adr/ADR-42-build-warnings.md) allows warnings for completed rule outcomes and independently for delivery of those exact bytes. The marked receipt lists open rules. The result remains unreleased. Manual verification and acceptance ignore this policy.
- **The build can be bypassed.** `Selvage.Build` and `Selvage.Sdk` refuse every build whose verification was switched off
  (SEL4020), but whoever controls the build can call the compiler alone or replace the tool. What is
  shipped is decided by `selvage check --delivered`, which does not rely on the build.
- **The proof of a build without `Optimize` is not about the DLL in its output directory.** Every Debug build is one, unless the project sets `Optimize` there. The compiler of the build compiles the same sources a second time, with the recorded
  command line but with optimisation, without the symbol `DEBUG` and with `RELEASE` in place of the name Debug; the rules are read with this command line and proven for this second DLL ([ADR-41](adr/ADR-41-every-build.md)). What is started from `bin/Debug`, also by `dotnet test`, is the
  first one, which has other instructions. That both do the same is what the C# compiler promises for one source, and is not checked. It does not hold for what the source itself makes different: code below `#if DEBUG`, calls of methods with `[Conditional("DEBUG")]`,
  such as `Debug.Assert`, and code that reads its own `DebuggableAttribute`. None of this is part of the proof, and code below `#if RELEASE` is. `dotnet publish` and `dotnet pack` refuse the first DLL (SEL4024).
  The second DLL is taken from an earlier build only if the compiler of this build did not run either, the inputs of the compiler have the recorded digests, and the DLL, its PDB and the generated files have the bytes that were recorded behind the second compilation. Like the evidence, this record in `obj` is not signed.
  A file that is written between the two compilations stops the build (SEL4027), also one that only a source generator reads and one that was put back, as long as its time shows it. A tool that changes a file, puts it back and sets the old time in between is not noticed if the PDB does not name the file.
  Some SDKs compute in every build which files a publish would take, for example those for iOS and Mac Catalyst and for MSIX packages, and put the DLL into an application bundle or package of that build. Without `Optimize` such a build is stopped by a violated rule, but not for packing a DLL that was not itself proven.
  A project that references the one with the rules is therefore stopped in such a configuration only by `dotnet publish`, by `dotnet pack` of a tool, and with `NoBuild` or `DeployOnBuild`; `msbuild -t:Publish` on it, or a target behind its build that calls `Publish`, copies that DLL.
  A solution can map its configuration to another one of the project: what counts is the configuration in which the project itself is built.
- **A failed build leaves its DLL behind.** Even after a successful build, a target that changes the DLL in `bin`
  after `Build` can leave a file to which the success message no longer applies. [Sign or rewrite the intermediate DLL](quickstart.md#signing-or-rewriting-the-dll)
  during compilation so that the verification sees the final bytes. `dotnet publish` and `dotnet pack` compare the DLL they take, also with
  `--no-build`, with the receipt of the last verification (SEL4024). The same happens in the project with the rules when
  another one that references it is published. The receipt also names the DLLs of the projects in `SelvageProject`. Every file that is published or packed under the name of a DLL
  in the receipt must have bytes that the receipt names. When another project is published, this holds for what it takes from the project with the rules: the references, the copies of them beside the DLL, and the files that the items of that project publish. It is the name of the file that is compared, not the name of the assembly in it. Not covered: `dotnet run --no-build`; copying the file from `bin` or `obj`;
  another project that is built with `--no-build` and brings the DLL along; the copies in the output directory of a project that stands between the published one and the one with the rules, if they are older than the last build (`--no-build`); a file that
  the published project itself adds under such a name, if it has no receipt; what a step of the target `Build` copies to the publish directory, as the SDK for iOS does; a project in `SelvageProject` that is published or packed on its own and does not use Selvage itself, or that was added to the item after the verified build (`--no-build`); the package of another project that puts the DLL into itself, unless it is a tool (a refuted rule stops its `dotnet pack` in the build before it, but not with `--no-build`); a package made from a `.nuspec` file or from a copy of the DLL under another file name; a file that gets the name of the DLL only in the package (`PackagePath`); what a package holds
  in `ref`, or in `lib` for another framework than `net11.0`; a file that a target of the project writes into the publish directory itself, or adds to the list of a publish after the SDK has bundled a single file; and the other
  frameworks of a project that also builds `net11.0`, which are never verified. SEL1102 names each such framework during the build and when packing or publishing it with `--no-build`. ReadyToRun, trimming, single-file
  and native publishing change or wrap the DLL after the check: what was compared is their input. Each
  configuration, and each platform and runtime identifier for which the SDK makes a directory of its own below `obj` has its own receipt, so a build of one leaves the others deliverable.
  Builds that write their evidence to the same place do not: `SelvageOutput` with one value for all of them, an `IntermediateOutputPath` that the
  project sets in another form than the SDK, or two projects in one directory. Of those only the last one can be delivered without a build, and two at the same time can make each other fail. `selvage check --delivered` with the published file refuses a ReadyToRun DLL (SEL4025).
- **The receipt of the build is not signed.** `verified.txt` protects against a run that checked nothing
  and against old results, not against someone who writes the file. `selvage check` keeps it only if it says exactly what follows from the evidence it confirms; which approved rules were compared stands in the receipt alone. Publishing and packing do not run a check.
- **The recorded SDK is that of the compiler inputs.** In a build it is the SDK that compiled the DLL. For a
  DLL handed over with `--assembly` or `--delivered` it is the SDK its project was read with. The DLL itself
  does not say which SDK built it; its portable PDB does, and a difference in the compiler, its options, its references or the
  sources is refused (SEL4027). `verify` and `accept` also refuse a DLL without one. `check` does not: it relies on evidence for this
  DLL and this contract, and the evidence does not say whether the run that made it compared a PDB. Versions up to 1.1.0 proved without one. The DLL is looked up under the name the compiler gave the assembly,
  and a rule is proven only about the assembly of the project it was read from (SEL4019). The PDB is data next to the DLL and not signed: it uncovers a mistake, not an attack. The proof is
  about the bytes either way.
- **The contract is read with the command line of the compiler, and with the files as they are then.** Options come from
  the command line itself, with response files ([ADR-03](adr/ADR-03-release.md)). The files it names are read after the compilation:
  a source, reference or response file that changes in between is read in its new state. The same holds for a wildcard or `/recurse`
  in a response file, which can then match a further file. The PDB uncovers a source or reference that was changed, added or taken away
  (SEL4027), in a build, for a DLL that is handed over and for one that `selvage verify --project` builds itself.
- **A build in which nothing changed verifies the DLL of an earlier compilation.** The proof is about its bytes, and the rules are read with the command line that made it. The compiler is skipped only if every option and
  the content of every file it got are the same, for the reference assemblies of .NET path and time ([ADR-03](adr/ADR-03-release.md)). A source generator that reads something else, such as a file the project does not name, a variable or the clock, is not run again for it, as in every .NET build:
  DLL and rules then agree, and both are older than what the generator would write now. `dotnet build --no-incremental` compiles in every case.
- **A referenced project without Selvage may be older than its source.** MSBuild compiles it again only if a file is newer than its DLL. If a source there gets another content and keeps an old time, as a tool that restores times can leave it, its DLL stays the previous one, and the rules are read and proven with that one,
  a constant in a clause included, in every configuration. The build and `dotnet publish` then succeed, and what is delivered is that previous DLL together with the one that was proven against it. A referenced project that has Selvage itself is compared by content. `dotnet build --no-incremental` compiles the referenced projects again.
- **That a source generator failed is known only to the compiler.** The build makes CS8784 and CS8785 errors and refuses options that hide them ([ADR-41](adr/ADR-41-every-build.md)). Not covered: a `DiagnosticSuppressor`, a kind of analyzer, that suppresses the two; a generator that catches its own error and writes nothing;
  and a DLL handed over with `--assembly` or `--delivered` that was compiled in a build without Selvage: neither the DLL nor its PDB says that a generator failed there. A rule that is missing for such a reason is noticed if it was approved ([`selvage approve`](quickstart.md)).
- **A run by hand has to read the references the DLL was compiled with.** If the project takes a library from a place that depends on a property, and the run by hand does not repeat the property,
  a constant in a clause has another value than in the DLL. The build of another project can also write a library again with other options after the DLL was compiled. The PDB names every reference with its file name, aliases, `EmbedInteropTypes` and module version id, and a difference is refused (SEL4027,
  [ADR-03](adr/ADR-03-release.md)). A path does not count. The module version id is what the compiler of the library wrote: a tool that changes a library and keeps this id is not noticed.
  A correct DLL is refused if a project it refers to was compiled again and got another id. The SDK hands over a reference assembly, which gets the same id from the same sources on every machine,
  also with `Deterministic=false`. It gets another one if a commit, a version or an `AssemblyVersion` with a `*` changes its attributes, and with `ProduceReferenceAssembly=false`, the default for `netstandard2.0`,
  also in another directory or, without `Deterministic`, at every compilation. Build the DLL again then, or check it at its commit.
- **A run by hand may read the project with another signing key only if no library makes a difference between the two.** A library can show its internal members to one key alone (`InternalsVisibleTo`), and then a name in a
  clause means another member. The PDB does not record the key, but the DLL has it. A DLL is refused if a library is open to it and not to the project as it was read, or the other way round (SEL4027,
  [ADR-03](adr/ADR-03-release.md)). If a tool signs the DLL after the compiler, nothing shows that the compiler had no key: a run by hand with this key is accepted, although the clause can mean a member the compiler did not see (assumption A12).
- **A DLL that is written again during the run is not released.** The hash of the DLL that was compared with the sources, the one in the evidence and the one of the delivery have to be the same (SEL4002,
  [ADR-03](adr/ADR-03-release.md)). This holds for several projects in one run and for another process. Not noticed is a file that another process replaces and puts back between two reads. For the DLL this can only change what the search for
  counterexamples runs, examples of a catalog included, and the lines of a message; the proof is about the bytes with the hash either way. The hash of a library next to the DLL is that of the bytes its enums are read from; whether it has the members a method names is asked in a read of its own (assumption A28).
- **A source file is read with the characters the compiler had, or not at all.** A byte order mark decides, then the code page of the project, then
  UTF-8, then the code page of the system ([ADR-03](adr/ADR-03-release.md)). If only the system decides, the DLL must be the one this build compiled, otherwise the
  run stops (SEL4019). A DLL compiled with another `CodePage` is found through its PDB (SEL4027). The PDB
  holds only the name of the page. If two pages of .NET have it (`euc-jp`), a file that differs between them is refused. That compiler and tool ask a Windows
  for the same code page follows from the code of both and was not run on Windows. A file of a source generator must have a byte order mark and no U+FFFD (SEL4019).
  A generator with an encoding that has a mark and still replaces characters by others is not noticed. The encodings of .NET do that only with a replacement text of the generator's own.
- **A target of the project can replace the DLL after the compiler.** If a target after `CoreCompile` calls the compiler again with other
  options and the same output file, or has a tool rewrite the IL there, the contract is still read with the command line of the first
  call. A clause can then mean something else than in the DLL, for example below an `#if`. A build compares the DLL with its portable PDB (SEL4027),
  which finds other symbols, arithmetic, language version, code page, references or source files, and so does `selvage verify --project`. Not found is a difference that the PDB does not show or the
  comparison does not cover (assumption A12).
- **Every file that is read has to be one that was compiled, and the other way round.** The compiler lists its source files as the first documents of the PDB and says how
  many they are. Both lists are compared by checksum, each file once, whatever its name and place. The one exception is a file that holds only attributes of the
  assembly: the texts in those that describe the assembly are replaced by the values the DLL has, and then the checksum has to fit. So a DLL of another commit is accepted, and what differs
  are texts no clause can name. If the project refers to another project that has the commit in its attributes, that library is another one for the PDB, and the DLL is refused. A file of attributes that was built on a system with other line endings, that has another line (as after a property was set for the first time), another
  `AssemblyVersion` with a `*`, or a text that is written otherwise than by the SDK or as a plain C# string, is refused. So is a DLL of another commit if a source generator wrote the commit into
  such a file and several generated files hold the same attribute in another order than that of their paths.
  The DLL also holds attributes with the same texts only once. If two of them were one there and are not equal now, or if only some of those that are equal now were one, it is not known which is which, and the DLL is refused.
- **A project that takes its compiler from the package `Microsoft.Net.Compilers.Toolset` is refused** (SEL4027), also if it is correct, unless the package holds the very compiler of the SDK. The toolchain lock admits
  a .NET SDK with its compiler, and with the package another one runs. Remove the package ([ADR-03](adr/ADR-03-release.md)).
- **A project whose DLL is rewritten after the compiler by a tool such as Fody is refused** (SEL4027), also if it is correct. Such a tool writes the PDB again and leaves out the files without code. The SDK adds
  one with attributes to every project, and a file of constants is one as well, so what was compiled from it is not known ([ADR-03](adr/ADR-03-release.md)). The same happens if a `PathMap` gives two source files one path, because the compiler then lists only one of them.
- **The severities of an `.editorconfig` are not read.** An error that only such a file switches off, for example for the
  use of an experimental class, is reported although the project builds. `NoWarn` in the project is read.
- **Generated sources are compared by method.** That a method of the DLL is missing in the recorded sources is
  noticed (SEL4019). `[Verify]` is not compiled into the DLL, so only the capture from the compiler run
  tells which of them are marked.
- **The probe process runs the DLL.** Business examples and the counterexample search load the DLL under
  test in a child process. This holds for every rule with a contract, also when no proof can be generated for
  its method: the search calls the method with inputs its precondition admits, and with it everything the method
  calls and the static constructors and module initialiser before it, including their effects on files or the
  network. Verify foreign DLLs only in an isolated environment (`eng/docker/`).
- **The search has a managed heap budget.** Each probe process uses `DOTNET_GCHeapHardLimit=0x10000000`
  (256 MiB) in both runtime modes. Native allocations and total process memory are outside that limit.
  If an invocation throws `OutOfMemoryException`, the search skips that input and continues with the next one.
  This includes an exception thrown explicitly by the method. Such a run supplies no counterexample,
  confirmed example, witness for the precondition or evidence of a difference between the runtime modes.
  If the child process itself fails, the search reports a technical failure. If it ends while it runs one of the inputs,
  the inputs before that one run again in a process of their own. Only a complete answer to all of them, marked so that what
  the method writes itself is not taken for a result, can refute the rule; otherwise it stays a technical failure, and the message names the input if the earlier ones violate nothing.
  Outside of `accept` one child runs several rules one after the other. Whatever it finds is reported only after a process of its own confirmed it. State that an earlier rule left in the base library could hide a violation; that weakens the search and no proof ([ADR-53](adr/ADR-53-shared-search-processes.md)).
- **The search runs on the build machine, also for a DLL of another architecture.** If the DLL, or one next to it, is built for arm64 and the search runs on x64, or
  the other way round, the child process loads the same IL with its own architecture in the header, in memory only ([ADR-39](adr/ADR-39-other-architectures.md)). The result says so in a note if that is the verified DLL; for one next to it there is no note. Digest, proof
  and receipt are about the file. What the runtime of the target does differently is not observed (assumption A3). In such an image `Assembly.Location` is empty. A DLL with native
  code is never adapted, and a DLL for 32 bits cannot be searched (`SEL4010`).
- **A counterexample is an observation in the probe process.** A method that depends on more than its
  arguments (static state, time, environment) can behave differently elsewhere. A library that is missing next
  to the DLL or is built for an architecture that cannot run here, and a native library that is not found, are reported as a failed search (`SEL4010`), not as a
  counterexample, unless the method itself catches the exception.
- **Coverage.** The models contain integer arithmetic, bits, shifts and conversions of every width and sign, comparisons, branches, local variables, classes with their
  fields, calls within the assembly, `new` and lambdas made in the method, new arrays of a constant length ([ADR-29](adr/ADR-29-new-arrays.md)), the arrays and lists of [ADR-10](adr/ADR-10-arrays-and-loops.md) and [ADR-14](adr/ADR-14-lists-comparers-any-order.md), their entries at any position, lists in fields and behind an interface that only reads them ([ADR-61](adr/ADR-61-lists-in-fields-and-interfaces.md)), questions to a set, a list or a dictionary for a key ([ADR-62](adr/ADR-62-questions-for-a-key.md)), `Any` and `All` with a condition ([ADR-63](adr/ADR-63-any-and-all.md)), `Any()`, `Count()`, and `Count`, `First` and `FirstOrDefault` with a condition ([ADR-74](adr/ADR-74-searches.md)), `Where` and `Select` with `ToArray` or `ToList` ([ADR-75](adr/ADR-75-queries.md)), `Nullable<T>` of numbers, `bool` and enums, structs of the assembly that no code changes in place ([ADR-23](adr/ADR-23-structs.md)), the comparisons, the length and characters of strings, their start and end with a constant text ([ADR-60](adr/ADR-60-starts-and-ends-of-strings.md)), strings joined, two to four at once or those of an array made in the method ([ADR-31](adr/ADR-31-joined-texts.md)), interpolation of strings ([ADR-40](adr/ADR-40-built-texts.md)), an `int` or a `long` as text with the invariant culture and an enum as its name ([ADR-64](adr/ADR-64-numbers-and-enums-as-text.md), [ADR-71](adr/ADR-71-text-of-a-long.md)), constants, sums, products, comparisons and conversions of `BigInteger` ([ADR-36](adr/ADR-36-biginteger-values.md)), constants, sums, comparisons and conversions of `decimal` ([ADR-48](adr/ADR-48-decimal-values.md)), `catch`, `finally`, `using` ([ADR-26](adr/ADR-26-protected-regions.md)), exception filters over the type of the exception and local values ([ADR-37](adr/ADR-37-exception-filters.md)) and `lock` in a single thread ([ADR-27](adr/ADR-27-lock.md)). Exceptions are covered as the end of the marked method. Other exception filters, other structs of .NET, everything else about strings, `BigInteger` and `decimal`, other collections,
  other calls into .NET and floating point are outside and are reported as `SEL1101`, never proven. The complete list is in
  [ADR-05](adr/ADR-05-objects-enums-lambdas.md).
- **Overrides.** A rule at a virtual method says nothing about an override in a subclass.
- **Code before the method.** A static constructor (unless the type is `beforefieldinit`, as for plain
  static field initialisers) and a module initialiser run before the first call and can throw. The theorem
  speaks about the body only; such a method is reported as `SEL1101` and not proven. A method that reads a `static readonly` field runs the field
  initialisers of that type as well. It is accepted only if every one of them is on the list of [ADR-30](adr/ADR-30-objects-in-static-fields.md), so that none can throw. Of an object in such a field the
  proof knows that it is there and always the same one, not what is in it.
- **Code around the method.** The runtime takes a lock around a method with `MethodImplOptions.Synchronized`, and the call can
  block or throw. The IL does not show it. Only the options that tell the JIT how to compile are accepted (`NoInlining`,
  `NoOptimization`, `AggressiveInlining`, `AggressiveOptimization`); a method with any other flag is `SEL1101`. The same holds for the attributes of a method, which stand in a word of their own.
- **Native code in the DLL.** The runtime runs the native code of a ReadyToRun image and not its IL. `verify`, `accept` and
  `check` refuse such a DLL (SEL4025), and also a mixed-mode one. They read this from the CLI header: the image has to be marked as pure IL
  and must name no native header, the only place where the runtime looks for ReadyToRun code. This says nothing
  about code that is put in at run time, for example by a profiler, a startup hook or Hot Reload (assumption A18).
- **Memory and stack.** The theorem assumes that the runtime has enough of both for the call, also for the objects it creates and the texts it joins.
- **Joined texts.** The model says of a joined text how long it is, what its first character is and that the same parts in the same steps give the same text, and nothing else. The same text joined in
  other steps is neither proven equal nor proven different ([ADR-31](adr/ADR-31-joined-texts.md)).
- **Enums.** A rule about an enum is a rule about the integer behind it. The underlying type is read from
  the DLL and compared with the one the contract was bound to; a difference is `SEL4002`.
- **`bool` arguments.** CIL allows any non-zero value as `true`. The proof covers callers that
  pass 0 or 1, as C# does.
