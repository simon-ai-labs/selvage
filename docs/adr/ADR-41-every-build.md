# ADR-41 - Every build verifies

**Status:** accepted and implemented (2026-12-26, [issue 197](https://github.com/simon-ai-labs/selvage/issues/197)). It changes what a build without `Optimize` does and what its proof is about. The proof library, the axioms and the lock are unchanged.

## Context

A build without `Optimize`, and so every Debug build, verified nothing. A method that broke its rule was built, tested and started, and the error came with the next Release build. No compiler works like that. It is worst for the people and assistants
Selvage is made for: they run a plain `dotnet build` or `dotnet test`, and take its silence for a result.

The DLL of such a build cannot simply be verified in place of the optimised one. The compiler writes other instructions for it. Of 98 rules in the samples 96 were proven about it, two correct ones were not, and none had the proof file of the Release build (measured for issue 197).

## Decision

1. **Every configuration verifies.** A rule that is refuted, open or not covered is an error in each of them, with the same codes and texts. `SEL4020` and `SEL4021` hold in each of them too, and Lean is fetched by the first build, whichever it is. No property leaves the verification out.
2. **A build that optimises is verified as before:** its own DLL.
3. **A build that does not optimise is verified in its optimised form.** After it has compiled, the compiler of the SDK compiles the same sources once more. The command line is the one that was recorded from the build itself, with these changes and no other (`OptimisedForm` in the command-line tool):

   | In the command line | For the optimised form |
   |---|---|
   | `/optimize` | `/optimize+` |
   | `/debug` | `/debug-` and `/debug:portable`, as in Release. With `/debug+` the compiler writes slightly other instructions |
   | `DEBUG` in `/define` | removed; in the configuration `Debug` `RELEASE` takes its place, unless the project sets `DisableImplicitConfigurationDefines`. The symbol of another configuration, such as `STAGING`, stays |
   | `/out`, `/pdb`, `/generatedfilesout` | a directory of this compilation alone, `obj/<configuration>/net11.0/selvage-optimised/<identifier>` |
   | `/refout`, `/doc`, `/errorlog`, `/warnaserror`, `/warn` | removed, and every warning of the compiler is switched off: the build has given them, and without `DEBUG` a field can be unused. Two are errors instead, as in every compilation of a verified build (point 6). A warning that a generator reports itself stays, so it is shown twice |
   | | `/skipanalyzers+`; the source generators run |

4. **The rules are read with the same changed command line.** The build hands over the recorded one and the word that the optimised form is meant; the tool makes the other one out of it for the second compilation and for reading the rules. So the two cannot differ. The comparison with the PDB (SEL4027), the evidence, the approved rules and the receipt are about the second DLL.
5. **What a response file of the project undoes is an error** (SEL4019): `DEBUG`, `/optimize-`, or no portable PDB. A response file stands last and wins. In every verified build the same holds for one that hides that a source generator fails: `/nowarn` for CS8784 or CS8785, `/warnaserror-` or `/warn:0`.
6. **Code that does not compile in this form stops the build** with the errors of the compiler and `SEL4030`. A Release build ends the same way, unless the project defines `DEBUG` there as well.
   **A source generator that fails is an error of every verified build** ([issue 364](https://github.com/simon-ai-labs/selvage/issues/364)), optimised or not. For the compiler it is a warning, CS8784 or CS8785, and the files of the generator are missing, with the rules in them. The build sets the two in `WarningsAsErrors` and takes them out of `NoWarn` and `WarningsNotAsErrors` right before the compiler
   runs; an `.editorconfig` cannot undo that. For a project with `WarningLevel` 0, which would hide them, it takes level 1 and switches the other warnings off by their numbers. The tool then reads the command line with the parser of the compiler and refuses one in which the two are not errors (point 5), so a target of the project that comes later does not pass either.
   Only the compiler knows that a generator failed: it leaves no trace in the DLL or the PDB, so the tool cannot find it afterwards. A compilation that is not verified is left as it is.
7. **The DLL in the output directory is not touched.** It and its PDB are, byte for byte, those of a build without Selvage. That is why the build does not ask the compiler to keep the generated files there: their place would stand in the PDB. It is not the proven one, so it is neither published nor packed (SEL4024), and every
   message says what was proven: `all rules of ... are proven for the optimised form of this build`. A refutation says that `the optimised form` returns the value, and the report names it at each assembly. `result.json` has no field for it: the hash there names the DLL.
8. **Each second compilation writes to a new directory**, and nobody else writes there. Several builds of one project can run at the same time in the same `obj`, for example if two projects refer to it with different properties, so none of them can verify the DLL of another one. The last eight stay for
   builds that still read them, the older ones are deleted. A build takes a directory again only if its own compiler did not run, because nothing it reads has changed (by content, [ADR-03](ADR-03-release.md)), and a record written behind the second compilation names the digest of the first one, the form, and the bytes of the DLL, its PDB and every generated file. A second
   compilation that failed or was stopped has no record.
   **A file that is written between the two compilations stops the build** (SEL4027): one compiler may have read it before and the other one after. After the second compilation the contents have to be those of the decision before the first one, and the times too, because a file can be changed and put back. For a referenced library the content
   is enough: another build can copy the same one again. A project in `SelvageProject` without the package, which the tool builds itself, is compared in the same way.
   **The runs of the verifier in one evidence directory follow each other.** Each gets the recorded command line from a directory of its own (`runs`), and the build reads its receipt there, because the next run may already have replaced the one beside the evidence. This holds for optimised builds too.
9. **Such a build keeps proofs** ([ADR-09](ADR-09-reuse-of-proofs.md), [ADR-19](ADR-19-reuse-per-method.md)) unless `SelvageReuseProofs` is `false`. It runs all day, and nothing is delivered from it. An optimised build proves every rule, as before.
10. **Its evidence has a directory of its own**, `obj/selvage-Debug`, also below a `SelvageOutput` that the project sets (`<SelvageOutput>/Debug`). A Debug build leaves the receipt of a Release build alone, and that one stays deliverable.
11. **A Release build whose `Optimize` is switched off stops** with SEL4016, as before. Release is what people deliver, and its DLL could not be.

## Measured

One project with 40 rules in four files, `dotnet build` in Debug with the finished package, SDK 11.0.101, Lean 4.37.1, four cores that other work used at the same time (load 4 to 6), 2026-12-26. Without that load they were not measured.

| Build | Without Selvage | With Selvage |
|---|---:|---:|
| the first one, Lean and its library already on the machine | 0.4 s | 35.0 s |
| nothing changed | 0.3 s to 0.4 s | 2.9 s to 3.2 s |
| one method changed, 39 of 40 proofs kept | 0.4 s | 7.5 s to 7.7 s |

Most of the rest is the verification, which tries the inputs of every rule again on a changed DLL. The very first build on a machine, with the download of Lean and the compilation of the library, took 2 min 51 s for a project with one rule.

## Consequences

- The proof of a Debug build says nothing about the bytes in `bin/Debug`. Code below `#if DEBUG` and calls of methods with `[Conditional("DEBUG")]` are not part of it; code below `#if RELEASE` is ([soundness](../soundness.md)).
- The rule, its digest and its proof file are the same in Debug and in Release if the project has the same options in both. The optimised form is not always what a Release build compiles: a project that sets a constant, a reference or an option for one configuration only has other rules or other code in the other one. One that defines
  `DEBUG` in every configuration, by its own `DefineConstants`, has it in its Release build and not in the optimised form. The Release build verifies its own DLL, so a rule can hold in Debug and be refuted in Release.
- A project that is built only for another framework than `net11.0` could use the package in Debug, with the warning SEL1102. It now stops with SEL4021 there too. In a project with several frameworks only `net11.0` is verified.
- A project that references the package and has no `[Verify]` stops with SEL4019 in Debug too, as it did in Release. That includes the time between `dotnet add package` and the first rule, and a test project that gets the package from a shared `Directory.Build.props`. It stops before Lean is fetched and before its library is compiled (issue 365).
- The design-time builds of an editor compile nothing (`SkipCompilerExecution`) and so verify nothing. If a tool asks for the target `Build` in this way, with `DesignTimeBuild` as well, as Buildalyzer and Stryker.NET do, no rule is verified, nothing is said about one, and the receipt of an earlier build is gone. With `SkipCompilerExecution` alone the build stops.
- A project that is compiled twice runs its source generators twice. One that gives another text each time is proven for the second one.
- A tool that rewrites the DLL of the build after the compiler, such as Fody, does not see the second DLL. An optimised build of such a project is refused (SEL4027).
- Builds of one project with different properties that run at the same time and write different files into `obj`, such as another `Version` in the generated assembly attributes, can stop each other with SEL4027. Give each its own `IntermediateOutputPath`. The compiler of .NET can stop there as well, because two of them write the same DLL.
- The DLLs that the project refers to lie beside the DLL of the build and not beside the second one. The build names that directory, and the tool looks there.
- Selvage uses its published version on itself. When that is one with this decision, the Debug builds of this repository have to leave the package out, because its unit tests run without the prover ([ADR-16](ADR-16-self-verification.md)).

## Rejected

- *Verify the unoptimised DLL.* It stops builds without an error in the code, and no proof could be compared with that of a Release build.
- *Report only warnings in Debug.* A warning in a build that succeeds is read as success.
- *Build the project a second time with `-c Release`.* It builds every referenced project again and reads other properties than those of the build at hand.
- *Compare times instead of contents.* A file with an older time, for example from another branch, would leave a DLL in place that is not the one of the sources.
- *Copy the second DLL to the output directory.* What is debugged would not be what the compiler made for debugging.
