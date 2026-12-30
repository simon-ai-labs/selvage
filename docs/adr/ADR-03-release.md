# ADR-03 - Release as a pure comparison of required and actual

**Status:** accepted (pilot)

**Decision.** Whether a release is granted is decided by a pure function
(`ReleaseEvaluator.Evaluate`) from the required set, the profile, the expectations and the stored
evidence. It calls no tool. `selvage check` repeats exactly this decision on existing
evidence, for example before delivery with `--delivered`.

**Rules of the comparison.**
- The required set comes from the source code (every method with `[Verify]`), never from the existing results. A missing result is
  an error (SEL4018); so is an empty required set (SEL4019). A rule from
  `selvage.required.json` that is missing in the source code blocks with SEL4003.
- **Where the approved rules are looked for** (since 2026-12-26, [issue 332](https://github.com/simon-ai-labs/selvage/issues/332)). `verify`, `accept` and `check` compare the file in `--required`, the build the one in `SelvageRequired`. If none is named,
  each of them takes every `selvage.required.json` that lies next to a project of the run: `--project`, the project of `--contracts`, in the build also those in `SelvageProject`. All of these sets have to hold. A named file takes the place of
  all others, and it is an error if it is not there (SEL4019). Without any file the run says that none is recorded. `approve` writes the file and always needs its name. The tool does not read `SelvageRequired`, so a run by hand has to name such a file itself.
  Before, also in the versions 1.0.0, 1.0.1 and 1.1.0, only the build looked next to the project, and only next to its own: a run by hand without `--required` released a DLL that the build had refused with SEL4003, and its receipt let it be published.
- Several projects have one required set together, and one of them may have no rule on purpose. The run names every such project
  ("no method in ... carries [Verify]"), so that a project whose rules were not found is noticed. This is a note and
  decides nothing; only a required set that is empty as a whole is an error.
- Every piece of evidence must match the catalog version, contract version, contract hash,
  required type, proof lemma, DLL hash, profile, toolchain state and proof tree.
- `proof.module` and `proof.theorem` of a rule derived from the source are names for the reader, `<Assembly>.<Method>.obligation`. C# and MSBuild allow names outside
  the plain ASCII form that a catalog admits, for example `my-app` or `Größe`; such a rule names the theorem that is generated for it, `SelvageGenerated.<rule ID>.required`.
  Characters are not replaced, because two methods could then get one name. Which theorem has to be proven follows from the rule ID alone, for every rule (next item).
- The decision generates the proof file of every rule anew from the bound contract and the delivered
  bytes. The theorem in the original report and the digest of the proof file in the evidence must be
  exactly these (SEL4012); what the evidence says about itself is no expected value.
- A failure record never carries a positive or undefined status (SEL4007), and evidence with a failure
  and a successful check at once is rejected (SEL4017).
- `selvage check` builds nothing and writes no DLL. A DLL handed over with `--assembly` or
  `--delivered` is never the target of a build either. Every declared DLL must exist and belong
  to a required rule; the allowed names come from the rules alone. If both lists name an assembly, both files
  must be the same bytes. Otherwise there is no release (SEL4002). This holds with a catalog and a contract
  project as well: what is not built yet is an error (SEL4019), not a reason to build.
- With `--catalog` the file is the required set, and `--contracts` names the project with the source code. The
  proof is generated from that source as with `--project`; the contract must have the digest and the method
  that the catalog states (SEL4004, SEL4005). Compiler inputs, the methods of the DLL and
  `selvage.required.json` are compared as with `--project`. A method with `[Verify]` or a rule written
  with `Verify.For` that the catalog does not require in the profile of the run is an error (SEL4019), and so is another
  description of the profile. A rule that is in the file but belongs only to other profiles, or has `supersededBy`, is not
  required: the run would prove nothing about it and release the DLL all the same (issue 331). Beside
  `--project` neither option is accepted (SEL4022), because the projects are then the required set. Without `--contracts` no contract rule is checked.
- The profile names a directory in which earlier results are deleted. An invalid or unknown profile is
  rejected before any file is changed (SEL4019). A run deletes only the files that Selvage writes.
- Every piece of evidence records the .NET SDK that supplied the compiler inputs. It must be the one in the
  toolchain lock, or one that its `rollForward` admits (SEL4009). Evidence without this entry is rejected.
  `verify` and `accept` ask the same question before Lean starts, about the SDK this entry would name, and end there. This only refuses earlier; the
  decision asks for each rule as before.
- A run that proved every rule itself writes `verified.txt`: its identifier, the profile, and name and digest
  of each DLL. The build gives every verification a new identifier and demands exactly this entry for its own
  DLL (SEL4023). An exit code alone, or the success of an earlier build, does not count.
- **The receipt also says which approved rules the run compared**, one line for each file: the identifier of the run, the word `approved` and the SHA-256 of the bytes that were read. A build demands the line of each file it
  has to compare (SEL4023), and so do publishing and packing (SEL4024). So a run by hand that did not know the file in `SelvageRequired`, or named another one, delivers nothing, and neither does a run from before the file was written or changed: build again after `approve`.
  A project without approved rules asks for no such line and takes a receipt with or without them.
- Publishing and packing demand an entry with the digest of the DLL they take, in every configuration, whichever run of that configuration
  wrote it (SEL4024); this holds with `--no-build` too. Every build deletes the receipt with which its configuration could deliver before it compiles,
  also a build whose verification was switched off.
- **This holds for every DLL that the receipt names** (SEL4024, since 2026-12-26, [issue 330](https://github.com/simon-ai-labs/selvage/issues/330)), not only for the one of the project itself. A project can have further ones verified (`SelvageProject`) and
  deliver their DLLs. The verifier builds those itself, in the configuration of the build and without its other properties, so with `-p:Platform=x64` it proved one DLL and the SDK published another that nobody had checked; the versions
  up to 1.1.0 did the same, also with a further project that was built again after the verification. Now a file in the list of the SDK for the publish directory, or in the lists of NuGet for a package, that is called like a DLL in the receipt must have bytes
  the receipt names. In a publish the name in the publish directory counts as well as the one the file has where it lies. When another project is published, the project with the rules compares what the other one can take from it, because only its receipt names the DLLs: its own references,
  the copies of them beside its DLL, which a project without transitive references takes, and the files that its items publish. Both the reference and the copy are compared, because the project with the rules cannot see which of them is taken. Of ReadyToRun, trimming and native compilation the input is compared, as for the DLL of the project itself.
  In a package `ref`, and `lib` for another framework than `net11.0`, are not compared; a DLL in `lib/netstandard2.0` can reach a `net11.0` project if the package has nothing for `net11.0`. To hand all properties of the build to the verifier instead would not be enough: it would not notice a later build.
- **The name of a configuration decides nothing.** A build of `net11.0` that optimises (`Optimize`) is verified in every configuration, `Production` as well as
  `Release`, with all that belongs to it: the capture of the compiler inputs, the setup of Lean, SEL4020, SEL4021 and the receipt. The contract is bound with the
  symbols of that very build, so a clause below `#if PRODUCTION` is the one the compiler saw. The profile keeps its name `net11-release`, and "Release" in the evidence
  means optimised code, as the DLL itself states it in its `DebuggableAttribute`. A Release build with `Optimize` switched off is verified too and stops (SEL4016).
- **A build without `Optimize` is verified in its optimised form** ([ADR-41](ADR-41-every-build.md), since 2026-12-26; before, it was not verified), and that includes Debug builds as the SDK sets them up. The project is then compiled twice and its source generators
  run twice, and the contract is read from the files of the second run. The receipt names the second DLL. The one in the output directory is neither published nor packed, and `dotnet publish` of a project that references it is refused too. Another project that puts the DLL into its own package
  is not stopped: `dotnet pack` asks the referenced project nothing that tells this package from one that only depends on it. Because `GeneratePackageOnBuild` packs in every
  build, such a project ends its Debug build with SEL4024 unless it limits packing to `Optimize`, in the project file and not in `Directory.Build.props`, which is read before `Optimize` is set. Whoever needs an unoptimised build on a test system copies the output
  directory of the build. The delivery demands the proven bytes, and those are not the ones of the second compilation either: nothing copies them to the output directory.
- **To ask what would be published is no delivery.** The SDKs for iOS, Mac Catalyst and macOS and the one for MSIX packages do it in every build (`ComputeFilesToPublish`), and a Debug build must not fail
  for that. The project with the rules is therefore checked before a file is copied to the publish directory or bundled, however the target was called, unless the copy is a step
  of its own `Build` as in the SDK for iOS; a publish after such a build still fails. A target that the project hooks behind `Build` (`AfterTargets="Build"`) is no such step: a publish from there is checked like one of its own. A referenced project is only asked for its files
  (`GetCopyToPublishDirectoryItems`) and cannot see what is done with them. In a configuration that optimises it checks every time. Without `Optimize` it checks if a property of the command line names a delivery, because
  these reach every project: `_IsPublishing` and `_IsPacking`, which the SDK sets for `dotnet publish` and `dotnet pack`, `NoBuild`, and `DeployOnBuild`. The SDK for MSIX packages sets `_IsPublishing` too, for a reference with `MsixSubfolder`, so that one is refused in Debug. `msbuild -t:Publish` on the referencing project, or a `Publish` that a target behind its build calls, sets none and is the gap
  that remains ([limits](../soundness.md)). To refuse every question would stop builds that deliver nothing; to look at the list of files instead would need a part of Selvage in the referencing project.
- The build writes its evidence to `obj/selvage`, and for a platform or runtime identifier to a directory of its own below it, as in
  `obj/selvage/linux-x64` or `obj/selvage/x64/linux-x64`. The SDK builds the identifiers of a tool side by side, and in one directory such builds
  deleted the files of each other. The directory follows `IntermediateOutputPath`: only a part that is in that path is in this one too,
  whether or not the framework stands behind it (`AppendTargetFrameworkToOutputPath`). Builds that share their DLL
  (`AppendRuntimeIdentifierToOutputPath=false`) therefore share the evidence, and an identifier that the SDK infers only for publishing leads
  to the receipt of the build. There is no other place where a missing receipt is looked for; what an earlier version left in `obj/selvage` for a build with an identifier is
  not read for it. `SelvageOutput` replaces the whole directory and is taken as it is; only a build without `Optimize` writes to a directory below it with the name of its configuration ([ADR-41](ADR-41-every-build.md)).
- A configuration other than Release has its evidence in `obj/selvage-<configuration>`, for example `obj/selvage-Production/linux-x64`, so no build takes away what another configuration
  proved. The directory stands beside `obj/selvage` and not in it, where a platform may have the same name. With one `SelvageOutput` for all configurations those that optimise have
  one receipt, and two configurations can compile the same bytes although only one of them is accepted: the PDB records the symbols, but not the rules of a `SelvageProject` or which set `SelvageRequired` names. The tool therefore puts the configuration in which it read
  the rules into the identifier of the run, behind an `@` as a hash of its name (SHA-256 of the UTF-8 name with `a` to `z` in upper case; other letters stay as they are, because MSBuild and the tool do not agree on them), and a delivery takes only a receipt of its own configuration. A receipt without this mark is one of Release.
  This holds for a run by hand as for the build, and for `accept`. `--run` accepts no `@`, so the caller cannot name another configuration than the one that was read.
- `verify`, `accept`, `check` and `approve` read a project whose compiler inputs were not captured in the configuration Release, or in the one that `--configuration` names. The build names
  its own, for the projects in `SelvageProject`. Captured compiler inputs state their configuration, and if it is not the one the run reads, that is an error (SEL4019): the receipt would name a configuration whose rules were not checked. `selvage.required.json` holds one contract for each rule: where an `#if` gives a configuration another one,
  its build stops with SEL4004 unless `SelvageRequired` names a set of its own.
- `selvage check` proves nothing, so it never writes a receipt. It replaces `result.json`, `report.md` and `report.sarif`. If it confirms
  the release, it leaves the receipt as it is, provided that the receipt says exactly what follows from the evidence just confirmed: one run,
  the profile, and name and digest of each DLL. The lines about approved rules stay as the run wrote them, because no evidence holds them; the delivery compares them. Any other end takes the receipt away: a refusal, a decision that cannot be made, a cancellation or an exception,
  and a receipt that says something else. After a refusal it goes before the new result is written. Only a check that is killed before it has decided leaves it;
  it then still says what the last run proved. A receipt that is gone comes back only with a new run.
- `result.json` has a `run` in its head: the run that made the decision and wrote the file. The `run` of a rule is that of its evidence, and a rule without
  evidence has none. The two can differ after `verify --rule`, which verifies some rules and decides about all, and after `check`, whose run is the value of `--run` or
  else the time in UTC. No decision reads the run in the head; the receipt asks for that of each rule.
- The library in the directory of the proofs says what a rule means, and the digest of the proof tree in the evidence is compared only with
  that same directory. `verify`, both runs of `accept`, `check` and `approve` therefore demand the library that came with the tool, file by file
  (SEL4029). They do not renew it: a decision about a release does not change the project it judges. The build with `Selvage.Build` or `Selvage.Sdk` does, before it calls the
  verification; the build container does not, because the directory it is given may be one that several projects share. `approve` proves nothing and accepts a directory without any file of the library. A further file is no error, because `init` deletes none that a newer version no longer
  has, and no file of the library imports it. The bytes are compared, because Lean refuses a byte order mark that .NET drops; only `CR LF` counts as another line ending, as for Lean. The sources are read before the comparison
  and again after Lake has compiled the library; a difference is a failed run (SEL4010). A tool started from a checkout brings no library, and
  its result says that nothing was compared.
- Lake chooses which library sources to compile and which kernel options apply. The tool therefore checks the complete
  `lakefile.toml` against the generated templates and the reviewed repository configuration even in a checkout.
  The original assembly-specific package name and the current shared package name are both supported. Only CRLF and LF
  are interchangeable. An additional `lakefile.lean` is refused. A missing configuration is allowed for approval alone.
  A custom file is reported with SEL4029 and kept for its owner to move aside before running `selvage init`.
- `selvage accept` takes no rule filter, removes the results of an earlier release run first and accepts
  only evidence that carries the identifiers of its own two runs.
- The original report of the Lean run is stored with its hash and decoded again during the comparison.
  Normalized fields that the original report does not carry do not count (SEL4017).
- The build hands its compiler inputs to the verification. The contract is bound against exactly these; the
  verification does not build the project a second time. (A build without `Optimize` compiles twice itself, [ADR-41](ADR-41-every-build.md).) What is handed over is the command line of the compiler as the Csc task
  returns it (`ProvideCommandLineArgs`, `@(CscCommandLineArgs)`), taken right after `CoreCompile`, or as it was kept from the compilation that made the DLL (below). The parser of the
  compiler itself, [`CSharpCommandLineParser`](https://github.com/dotnet/dotnet/blob/d203efbcc95e6e682202de9bfe890a1bfd20a3f9/src/roslyn/src/Compilers/CSharp/Portable/CommandLine/CSharpCommandLineParser.cs),
  reads it, with all response files. So symbols, language version, checked arithmetic, references with their aliases,
  added modules, the code page of the sources and the signing key, on which access to internal members of
  another assembly depends, mean what they meant for the DLL. One function reads the lines of a build and those the tool asks MSBuild for.
  The types of a reference with `Aliases` are visible only behind `extern alias`, unless one alias is `global`; a reference whose
  `Aliases` holds only commas is not on the command line at all. A `catch` can then name a class of a library that only calls itself
  `mscorlib`; such a method is not translated (SEL1101).
  Selvage does not interpret properties of the project itself: each of them can reach the compiler in more ways than one.
  Three things are set on purpose: the nullable context is always on, no warning is an error,
  and references are not searched in the directories of the variable `LIB` (one found only there is missing, SEL4019).
- The output of source generators belongs to the compiler inputs: the compiler writes it to
  `obj/.../selvage-generated`, in this build or, if nothing changed since, in the one that made the DLL; no generator is run a second time. As a cross-check, every method of the DLL
  that the recorded sources do not contain is an error (SEL4019).
- A source file is read with the characters the compiler had, in the order of
  [`EncodedStringText`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/src/Compilers/Core/Portable/EncodedStringText.cs#L27-L42):
  a byte order mark, the code page of the project, UTF-8, and for a file that is not UTF-8 the code page of the system. The last one is
  known only if the compiler ran on this system: the tool built the project itself, or the DLL has the same bytes as the one the
  compiler of the captured build wrote. For any other DLL such a file is an error (SEL4019). `check` reads it in the code page of its own system, because
  it accepts only evidence for the same contract. The PDB records a code page that was named, and another one than that of the project is SEL4027.
  It records the name, and .NET has two names with two pages each. 20932 and 51932 (`euc-jp`) give some bytes different characters; for 50220 and 50222 (`iso-2022-jp`) no difference
  was found. A file that has other characters in the second page is therefore also SEL4027, unless the DLL is known to come from the command line that was read, as above.
- The text of a source generator is not read by the compiler but written, in an encoding the generator chose and that nothing
  records. Such a file needs a byte order mark (SEL4019, for every command). To refuse only characters beyond ASCII is not enough: an encoding
  replaces what it cannot write, ASCII a paragraph sign by a question mark and Latin-1 `Ā` by `A`, and the file then looks harmless.
  For the same reason U+FFFD in such a file is an error: it also replaces half of a surrogate pair. `AddSource` with a string and
  `Encoding.UTF8` write the mark; `new UTF8Encoding(false)` does not, and only the author of the generator can change that.
- What cannot be read as the compiler read it is an error, never a guess (SEL4019): an argument the parser of
  this version rejects; not exactly one command line, because a target of the project put that of another call into the same
  item (the task names one output, keeps an order, and passes exactly the response files of `CompilerResponseFile`); an output
  other than that of the project; generated files sent elsewhere by `/generatedfilesout`; and a file or directory whose
  name contains a percent sign with two hexadecimal digits, because MSBuild decodes it in what a task returns.
- **A build in which nothing changed does not run the compiler** ([issue 186](https://github.com/simon-ai-labs/selvage/issues/186)). The verification still runs and
  decides on the DLL in the output directory. The rules are then read with the command line of the compilation that made this DLL, which is kept in `obj/.../selvage-generated.arguments`,
  and with the files its generators wrote. So DLL, PDB, generated files and options always belong to one compilation, and **the PDB cannot show that an option has changed since**.
  Only the decision whether to compile stands against that, so it is not left to MSBuild, which compares the times of files and does not notice an option of the command line such as `-p:CheckForOverflowUnderflow=true`.
  `Selvage.Compile.targets` writes down in `selvage-generated.marker` every property the SDK hands to the compiler, version and place of the SDK, the machine, and name and SHA-256 of
  every source, reference, module, analyzer, additional and configuration file, resource and key, and of everything the compilation wrote. The compiler is skipped only if all of it is as it was.
  Only the reference assemblies of .NET itself are compared by path and time, because reading more than a hundred of them costs much of what is saved; their path has the version, and the PDB names the module version id of each.
  - The marker is deleted before the compilation and written after it. A build that fails or is stopped in between is followed by one that compiles.
  - Several builds of one project can share the directory, for example if two projects build it with different properties. A build that skips the compiler moves and writes nothing there.
    One that compiles leaves the hash of its inputs in `selvage-generated.marker.compiling` and writes the marker only if it still finds it there at the end; otherwise it takes the marker away, and the other build
    writes none either. So a marker does not name the DLL of other inputs. Not covered is a build that is killed in the moment between writing its DLL and this check while another one ends.
  - A file that got another time between the decision and the end of the compilation leaves no marker, because the compiler may have read another content than the one that was hashed.
  - The compiler always runs with a `CompilerResponseFile`, `KeyContainerName`, `CscToolPath` or `CscToolExe`, because what it then reads is not known; for a DLL in the output directory that
    is not the compiled one; for a file that is not where its name says; and where a target adds a file behind the last import of the SDK. If such a target adds one for the first time while the compiler
    is skipped, there is no command line and the build stops (SEL4019); the next one compiles.
  - `AfterMicrosoftNETSdkTargets` imports the decision as the last file of the SDK, because the SDK adds files and symbols in targets before `CoreCompile`. Where it is not imported, for a project that sets
    this property to something else, the compiler runs in every build. So it does for a project the tool builds itself, unless that project has the package.
  - Not noticed, as in every .NET build: a source generator that reads something the project does not name, such as a file by its path, a variable or the clock; a property that a target behind that last import sets
    to a value from the command line; and a file with the DLL of an analyzer's own library that is no analyzer itself. DLL and rules then agree with each other and are older than the project.
  - Warnings of the compiler appear only in builds that compile, as without Selvage.
- A project the tool only reads (`check`, `verify --assembly`) is
  asked with `SkipCompilerExecution`: the task returns its command line and writes nothing.
- The command line is not tied to the bytes of the DLL. A target of the project that writes the DLL again after `CoreCompile`, with
  another call of the compiler or with a tool that rewrites IL, is seen only by the comparison with the PDB (SEL4027), and
  what it cannot see is a limit ([soundness](../soundness.md)).
- **Without a portable PDB there is no proof** (SEL4027), neither of a DLL that is handed over nor of one that `verify --project` built. The bytes of the DLL are fixed by their hash, but the rule is read from the source files after the
  build, and only the PDB holds the checksums of the files the compiler read. Without it a file that was saved while the build ran, a target that changes
  a source, or an older DLL gave a proven build, and the proven rule was another one than the compiled one. A DLL whose origin is not shown is therefore not
  released. `verify` and `accept` demand the PDB next to the DLL or inside it, with the options of the compiler. An optimised build says it before Lean is looked for if
  `DebugType` is `none` or empty; `DebugSymbols=false` on the command line makes the SDK set `none`. On Windows it says so for `full` and `pdbonly` too, because the compiler then writes a PDB in the old format of Windows, which is not read; this was read in its source and not run on Windows
  ([`CSharpCommandLineParser`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/src/Compilers/CSharp/Portable/CommandLine/CSharpCommandLineParser.cs#L824-L827)).
  `DebugSymbols=false` in the project file is no reason: the SDK sets it in every Release build, and the compiler still writes the PDB. What the build cannot see there, for example `/debug-` in a response file or
  `CopyOutputSymbolsToOutputDirectory=false`, the verification finds, after the proofs.
  - *What it costs.* A project with such a setting cannot be built with `Optimize` until it changes one property, and a DLL handed over to `verify` or `accept` has to come with its PDB. The DLL
    then has a debug directory with the name of the PDB, for `portable` with its full path unless the build maps paths.
  - *The way out.* `DebugType` `portable`, the default of the SDK, or `embedded`. Whoever wants to deliver no PDB sets `CopyOutputSymbolsToPublishDirectory` to `false`: `dotnet publish` then leaves it out. A build without `Optimize` is not affected: its optimised form always gets a portable PDB.
  - *Which DLL is compared.* The one that is verified. DLLs are looked up by the name the compiler gives the assembly, which is that of the file it writes: `TargetName`, not the property `AssemblyName`. Looked up by the property, an
    older DLL of a project where the two differ was proven without any comparison. A catalog that names a rule for another assembly than that of its contract, and several projects that build an assembly with
    one name, are an error (SEL4019): the rule of one project would be proven about a DLL that is compared with the files of another one, or with none. This holds for `check` as well. A Release build names the DLL by `AssemblyName`, so it refuses a project where the two differ (SEL4002).
  - *Not for `check` and `approve`.* `check` proves nothing. It accepts only evidence for this DLL and for the contract it reads, so it goes on working for a delivered DLL without its PDB; that the evidence
    comes from a run that compared the PDB is not visible in it. `approve` records contracts from the sources and says nothing about a DLL.
  - *Rejected.* Checksums taken in a target before and after `CoreCompile`: another target can still change a file in between. A PDB written anyway and deleted afterwards: the DLL would have a debug directory the project did not ask for, and nobody is told. A warning: a DLL whose origin is not shown would still be released.
- **The files that were read and the files that were compiled have to be the same** (SEL4027). The compiler writes its source files as the first documents of the PDB, in the order of its command line
  ([`MetadataWriter`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/src/Compilers/Core/Portable/PEWriter/MetadataWriter.cs#L1800-L1809)), and their number as
  [`source-file-count`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/docs/features/pdb-compilation-options.md?plain=1#L265). To ask only whether every document was read is not enough: a file that was added
  or turned into a comment, or a file of constants a tool dropped from the PDB, gave a proven rule with a meaning the compiler never saw. Documents behind the source files are templates, as Razor names them, and embedded files; they are not compared.
  The DLL that `verify --project` or a check finds at the place of the build is compared like one that is handed over, because the files are read after the build.
  What is compared is the text the rules were read from: if the file has another content by then, the run stops.
  - *The DLL that was compared is the one that is released* (SEL4002, since 2026-12-25, [issue 316](https://github.com/simon-ai-labs/selvage/issues/316)). The comparison reads the DLL once and keeps the SHA-256 of these bytes. The decision refuses a delivered DLL with another hash,
    and one that was not there to be compared. Before, the file was read again for the proof, and nothing said that it was the same: in a run with several projects the build of a later one can compile an earlier one again with other options, and the new DLL was proven for a rule
    it was not compiled with. One place is enough, because the evidence has to name the hash of the delivered DLL as well, and the extraction reads the bytes with the hash in the evidence.
    The same bytes written again are no change. Other options: to build all projects before the first is read does not help against another process, and a copy of the DLL would no longer lie next to its libraries.
  - *Files of assembly attributes.* The SDK writes version and commit into one, so an exact comparison would refuse every DLL of another commit. The texts in the attributes of `System.Reflection` get the values the DLL has, and then the checksum has to fit. Attributes for a key are excluded, because the key decides
    which internal members of other assemblies a clause can name. To leave such a file out by its name, or because it holds only attributes now, does not say what it held when the DLL was compiled.
    The DLL has the values and not how they were written, so each is tried as a plain C# string and in the form of the SDK, which writes more than 81 characters in several lines, 256 to 1500 as a verbatim string, and an apostrophe with a backslash
    ([`CSharpCodeGenerator`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/libraries/System.CodeDom/src/Microsoft/CSharp/CSharpCodeGenerator.cs#L91-L200)). A version with fewer than four parts is tried as well. The only cost of a form that is not tried is that a DLL is refused.
    The same attribute can stand in several files ([issue 317](https://github.com/simon-ai-labs/selvage/issues/317)). The DLL has the attributes of all files in the order of the command line and equal ones once
    ([`SourceAssemblySymbol`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/src/Compilers/CSharp/Portable/Symbols/Source/SourceAssemblySymbol.cs#L1189-L1208)), so the files are read in this order and a value is
    found by its place. The place decides only what is tried: a DLL is accepted by the checksum. In which order source generators added their files is not recorded; they come last, by path.
    Attributes that are equal now can have been two when the DLL was compiled, each with a text of its own. If the DLL has as many as the files, each has its own place, otherwise equal ones share one.
    What lies between is refused. *Rejected:* to try every way in which some of them can have been one, because their number grows too fast with the attributes.
  - *What it costs.* A project with a tool that rewrites the DLL, such as Fody, is refused, also if it is correct: the tool writes the PDB again and drops every file without code, and the SDK adds one to every project.
    `check` without a DLL argument looks at the DLL of the last build and refuses it after an edit of a source, also of a comment, until the project is built again.
  - *The way out.* Keep the methods with `[Verify]` in a project of their own without the tool.
  - *Rejected.* To compare only the number of files: a file the tool dropped can have changed. To compare with the PDB of the compiler from before the tool ran: only the order of the targets would tie it to the rewritten DLL.
- **The compiler that made the DLL has to be that of the .NET SDK the project is read with** (SEL4027). The PDB names its version, with the commit it was built from. MSBuild names the compiler of the SDK: it lies next to
  [the file with the version of the SDK](https://github.com/dotnet/dotnet/blob/d203efbcc95e6e682202de9bfe890a1bfd20a3f9/src/sdk/src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.Sdk.BeforeCommon.props#L14-L16).
  Up to 1.1.0 the tool looked for it below `DOTNET_ROOT`. It sets this variable itself if it runs through `dotnet`, but not if it runs through its own executable. Without the variable it left the comparison out and did not say so
  ([issue 318](https://github.com/simon-ai-labs/selvage/issues/318)).
  `verify` and `accept` refuse a DLL if this compiler is not there. That happens only with the inputs of an earlier build (`--compilation`). `check` then leaves out this comparison (assumption A12).
  - *What it costs.* A project that takes its compiler from the package `Microsoft.Net.Compilers.Toolset` is refused, also if it is correct. The toolchain lock admits a .NET SDK with its compiler, and with the package another one runs. The same number is not enough:
    the package 5.12.0 and the SDK 11.0.101 both say 5.12.0 and were built from different commits.
  - *The way out.* Remove the package.
  - *Rejected.* The version from `RoslynTargetsPath`: with the package the property still names the compiler of the SDK, so it does not say which one ran, and a project can set it to any other.
- **The references of the compiler have to be those the rules are read with** (SEL4027, [issue 329](https://github.com/simon-ai-labs/selvage/issues/329)). A project can take a library from a place that depends on a property.
  A run by hand without this property read a constant in the clause from another version of the library than the compiler had, proved a DLL the build had refuted, and its receipt let `dotnet publish --no-build` deliver it.
  The same happened without such a property: if a DLL is handed over and its project refers to another project of the run, the build of that one can write the library again with other options, and every later run finds it like that.
  The compiler writes every referenced assembly into the PDB
  ([Compilation Metadata References](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/docs/design/specs/PortablePdb-Metadata.md#compilation-metadata-references-c-and-vb-compilers),
  [`MetadataWriter`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/src/Compilers/Core/Portable/PEWriter/MetadataWriter.PortablePdb.cs#L950-L1014)): file name, aliases,
  a bit for `EmbedInteropTypes`, time stamp and size of the image, and the module version id. It has no path, so packages may lie anywhere. Time stamp and size are not compared; the id says more. A module that was added is missing there and
  stands in the table of files of the DLL, with a hash. The compiler records what is left after it joined references to one assembly, so the other side of the comparison is written by the compiler as well: Selvage emits a DLL without sources
  that has the references and options of the project, and reads its record in the same way.
  `verify` and `accept` refuse a PDB without this record. `check` leaves the comparison out then.
  - *What it costs.* A project reference that is compiled again can get another id, and then a correct DLL is refused. For a deterministic library with the default settings the id was the same in the same and in another directory. The same holds with
    `Deterministic=false`, because the SDK hands over the reference assembly, which the compiler always writes deterministically. The id is another one if the library is compiled from another commit, because the SDK writes the commit into its attributes; with
    an `AssemblyVersion` with a `*`; and with `ProduceReferenceAssembly=false`, the default for `netstandard2.0`, in another directory or, without `Deterministic`, at every compilation. Each of these was run. The build of the project itself is not affected, because it reads the files it has just compiled with.
  - *The way out.* Repeat the properties of the build, check the DLL at its commit, or build it again.
  - *Rejected.* To compare only the constants a clause names: a reference also decides which member a name means and how it is converted. To leave out project references: the constant can stand in such a library too.
    To read the projects whose DLL is handed over before any other is built, or to refuse only a library that this run wrote: the next run finds the library as this one left it.
- **No library may make a difference between the DLL and the project as it is read** (SEL4027, [issue 329](https://github.com/simon-ai-labs/selvage/issues/329)). A library can show its internal members to assemblies with one name and one key.
  A build without `SignAssembly` refuted its DLL, because the constant in the clause was the public one of a library. A run by hand with `SignAssembly=true` read an internal constant of another library, which was nearer, proved this DLL and wrote its receipt.
  The compiler does not write the key into the PDB, but the DLL has it. So each library is asked whether it shows its internal members to the DLL and to the project as it was read, with
  [`GivesAccessTo`](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/roslyn/src/Compilers/CSharp/Portable/Symbols/PublicModel/AssemblySymbol.cs#L63-L102), the rule of the compiler, which takes the name and the key.
  This needs no PDB, so `check` asks it of every DLL.
  - *What it costs.* A DLL is refused also if no clause names such a member. A project that only its release build signs is accepted, unless a library is open to this key alone.
  - *The way out.* Repeat the properties the build signed with.
  - *What is left.* If a tool signs the DLL after the compiler, its key is not the one the compiler had, and a run by hand with this key is accepted (assumption A12).
  - *Rejected.* To compare the key itself: a project that only the CI signs could then not be checked elsewhere, although nothing depends on its key.
- To read a signed project, its key file must be there, also where nothing is built (`check`). A missing one is an error
  (SEL4019) and not read as "no key", because then a clause could name another member than the compiler saw.
- Observations on the DLL can refute, never prove. At least one admissible input must be
  confirmed on the DLL (SEL1003).
- Precedence of the exit codes: 4 before 2 before 3 before 0.

**Reason.** A green result must not depend on what happens to be in the output
directory. An exit code can be zero without a check, for example when a wrong argument asks for help. The manipulation cases (different theorem, altered evidence, different DLL) are covered by
`tests/Selvage.Tests/EvaluatorTests.cs`.

**Addition (2026-12-30, [issue 164](https://github.com/simon-ai-labs/selvage/issues/164)).** `--require-approval`, in the build `SelvageRequireApproval=true`, refuses a proven rule whose contract is not in the approved set (`SEL4032`). It is the last step of the decision about a
rule, so a refuted or open one keeps its own code. The option can only refuse a release and never allow one. It is off by default: demanded always, every new rule would break the local build until somebody approves it, and people would approve by reflex. Whether an approval is meant
seriously is not checked (assumption A10).
