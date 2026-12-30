# ADR-15 - Rules side by side, and fewer questions for the hints

**Status:** accepted and implemented (2026-12-24). It changes the proof library, but not what a rule means, and so needs a full acceptance
run (AGENTS.md, section 3).

## Context

A Release build checked one rule after the other. Measured on four cores with the SDK 11.0.101 and Lean 4.37.1, the time of a build grew in
proportion to the number of rules, about 1.6 s for each. A single method was the exception: with `n` independent `if` it has `2^n` paths, and with
seven of them the build took 104 s. Only 10 s of these were the proof. The others went to the hint `SEL5001`: for every branch Lean was asked
whether it is never reached, and for a branch that is reached it searched every path for a proof that does not exist.

Where the rest of the time goes, and how the tools next to Selvage deal with it, was read in the sources:

| Read | Found | Here |
|---|---|---|
| [dotnet/roslyn](https://github.com/dotnet/roslyn) `3d56c95b`, `RoslynParallel.cs` | work on independent parts runs on `Environment.ProcessorCount` threads | rules side by side, but limited by memory as well |
| dotnet/roslyn, `docs/compilers/Compiler Server.md` | a process that stays alive saves the start of the compiler | not taken over: a proof is checked by a new Lean process |
| [dotnet/runtime](https://github.com/dotnet/runtime) `8259517f`, `clrconfigvalues.h` and `eeconfig.cpp` | `TieredPGO` is on by default and instruments code at its first tier; a value in the environment comes before that of `runtimeconfig.json` | switched off for the tool, and back on for the method under test |
| Lean 4.37.1, `import` | `import Lean` loads all of Lean, about 0.6 s in every process; the modules the library needs, about 0.3 s | the library imports those modules |
| Lean 4.37.1, `--incr-header-save` and `--incr-load` | save the state after the imports and start from it; marked EXPERIMENTAL in `Shell.lean`. The import alone falls from 0.284 s to 0.110 s, but a real proof file takes 2.62 s instead of 1.68 s, and its memory grows from 797 MB to 1501 MB | not taken over: slower where it counts, and the snapshot would be one more unchecked file that a proof rests on. To be looked at again when Lean drops the mark |
| Lake, `precompileModules` | compiles the tactics of a library to native code. `simp` and `omega` belong to Lean and are native already; interpreting our own takes 0.04 s to 0.32 s per proof file, which is the most it can save | not taken over: a native library for each platform, built on the user's machine or shipped, and loaded with `--load-dynlib` |
| Lean 4.37.1, module system | a `module` can import only a `module`, so all files of the library, 45 at that time, would have to become one. It can save at most the import, 0.284 s per process | not taken over: everything the kernel unfolds would have to be exposed by hand |
| Several rules in one Lean process | saves the start of a process per rule, about 0.3 s | not taken over: an error, the time limit or the memory limit of one rule would take the report of the others with it, and a report would no longer belong to one proof. Questions that decide no rule may share a process |
| Starting Lean while Roslyn still binds | `lean --version` 0.050 s, `lake env` 0.061 s, `lake build` with nothing to do 0.159 s: together about 0.3 s per build | not taken over: the time before the first proof was Roslyn, 3.5 s to 8.4 s measured on two projects of Selvage. Issues 178 and 179 have made that part shorter since (point 6); the 0.3 s stay the most this can save |
| Parsing the sources in parallel | parsing all sources of `Selvage.Cli` took 0.14 s of the 8.4 s | not taken over |
| File times instead of digests | the digest of the proof library takes 0.02 s | not taken over: a file time says nothing about the content, and evidence is bound to content |
| Fewer threads for each Lean process, `-j` | a proof keeps about one core busy; `CanRaise` takes 15.2 s of processor time with `-j1` and 17.0 s with `-j2`. `lean` reads the number from `-j` only, not from `LEAN_NUM_THREADS` | not taken over: rules side by side do not start more busy threads than there are rules |

The numbers in the last eight rows and in the next paragraph were measured on 2026-12-24 for issue 224, on a machine with 4 cores and 15 GB, with Lean 4.37.1 and the .NET SDK 11.0.100; medians where a series was run. They were not
measured again after later changes.

Most of these rows attack the same thing, the start of a Lean process. How much that is depends on the rule. A heavy rule takes about a minute or more, and the start does
not show: the three heaviest of the 104 rules Selvage then had about itself took 74 s, 78 s and 93 s, three at a time. A small rule takes one to two seconds, and there the start is a large part: the median hint process of the
self-verification takes 0.37 s, the import alone 0.28 s. For a project with many small rules the way that works is fewer processes; none of the ways to a faster start
above paid off. A heavy rule gains only from a smaller proof.

## Decision

1. **Rules run side by side**, one per core. What needs memory, the Lean processes, is limited (changed 2026-12-30, see the addition below). Every rule keeps its own directory, its own processes and its own time budget. The order of the catalog
   decides the output, not the order in which rules finish.
2. **A branch that is reached is not asked about.** `sel_never` runs the model with up to 256 of the inputs of the counterexample search and leaves
   out every branch one of them gets to. For the others the statement and its proof are as before: a mistake in this step can hide a hint, never
   cause one.
   The method may return anything, but it has to take only numbers and truth values: `sel_never` reads no objects. For a method with `this`, an
   object, a string, an array or a `Nullable` among its arguments no input is run, and every branch is asked about.
   The same holds if the method, or one it calls, reads a `static readonly` field with an object or `Array.Empty`, whatever it returns: `sel_never`
   starts with null in every static field, so it would take the branch behind `if (Default is null)`, which no input takes, and the hint would
   be lost. The field in which the compiler keeps a delegate can be null and does not matter. A lambda without captured variables also reads the
   one object of its class, so a method with one runs no input either.
3. **A question ends at the first open path.** One such path is the answer; the others were tried as well before. It also ends at the limit of Lean,
   200,000 heartbeats, and not at the 1,000,000 of the proof of a rule. A question given up is no answer: there is no hint.
4. **The library imports only what it uses of Lean**, not `import Lean`.
5. **The tool runs without `TieredPGO`.** The process that calls the method under test gets `DOTNET_TieredPGO=1`, the default of the runtime, unless
   the user has set the variable. So the method runs with the same settings as before.
6. **The packages carry Roslyn precompiled** (added 2026-12-26, issue 179). The NuGet package `Microsoft.CodeAnalysis.CSharp` holds IL only, so every start of the tool compiled the
   compiler anew. `Selvage`, `Selvage.Build` and `Selvage.Sdk` have its two DLLs, `Microsoft.CodeAnalysis.dll` and `Microsoft.CodeAnalysis.CSharp.dll`, a second and third time below
   `runtimes/<platform>/lib/net10.0/`, with native code (ReadyToRun) for `win-x64` and `linux-x64`. The native code is made
   from the same package by `crossgen2` 11.0.0, which belongs to the SDK 11.0.100, and a file with native code still contains the IL.
   `selvage.dll` and the other DLLs of this repository stay as they were proven.

How point 6 works:

- **The host chooses.** `selvage.deps.json` names the files as `runtimeTargets`. The .NET host takes the one of its platform, and for a platform without one the IL next to `selvage.dll`
  ([`deps_format.cpp`](https://github.com/dotnet/runtime/blob/v11.0.0/src/native/corehost/hostpolicy/deps_format.cpp), `perform_rid_fallback` and `load_framework_dependent`). Linux with musl takes the file for
  `linux-x64` as well: to the runtime both are Linux (`IMAGE_FILE_MACHINE_NATIVE_OS_OVERRIDE` in [`pedecoder.h`](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/inc/pedecoder.h)); the tool was started this way in Alpine 3.25, where Lean does not run.
- **A named file has to be there.** The host does not go back to the IL if a file named for its platform is missing; the start then fails, as it does without any other DLL of the tool. So only publishing, from
  which the packages are made, adds the files and their names, both from one list; `eng/release/pack.sh` and the end-to-end test of the packages look at every file. The build output has neither.
- **Only packing needs it.** `pack/Precompiled` is not part of the solution, and `src/Selvage.Cli` restores and publishes it only when it is published itself. It downloads `crossgen2` for the machine that
  packs (Windows or Linux, x64) and the .NET runtime of both platforms, all in the fixed version 11.0.0 and not in that of the installed SDK. NuGet writes no such download into `packages.lock.json`; the project names
  the content hash of each and stops before `crossgen2` is started if one differs.

Not taken: native code for `osx-arm64`, for which the lock names a Lean since issue 339. It would add two files to each of the three packages for every user, about 12 MB if they are as large as those of the
other two platforms, and saves a Mac only the time the runtime needs to compile Roslyn, which was not measured there. On a Mac the host takes the IL. Also not taken: the Roslyn of the installed SDK, which is precompiled but another build than the one the tool is built and tested with; a process that stays alive between builds; a package for each platform, because
one `PackageReference` has to serve a project on Windows and on Linux.

## Consequences

- No rule means anything else: the model, the statements, `sel_program`, the axioms and the lock are unchanged. The digest of the proof library changes, so
  evidence of an earlier version is not kept (`--reuse`) but proven again.
- `DurationMs` in the evidence is the time of a rule next to others. The sum over all rules is more than the time of the build. For a proof kept from an
  earlier run it is the time of the run that proved the rule ([ADR-19](ADR-19-reuse-per-method.md)), so it says nothing about the build that kept it.
- A method with many independent branches still takes exponential time, because its proof goes through every path. This stays open. Since
  [ADR-38](ADR-38-joined-calls.md) the branches of a called method that answers yes or no and only reads are the exception.
- The native code of Roslyn is not compared with its IL, neither when it is packed nor when it runs (assumption A37).
- The packages are larger: each of the three has about 29.0 MB, of which 24.4 MB are the four precompiled files, so 4.6 MB without them.
- Reading the rules takes less time. For `src/Selvage.Evidence`, on Linux x64 with the SDK 11.0.101 and four cores busy with other work, the time from the start of `selvage verify` to its first call of Lake
  fell from 8.2 s to 6.3 s (median of five runs each) and the processor time of the tool up to there from 3.2 s to 1.9 s (three runs each). Packing takes longer, because `crossgen2` compiles both files for both platforms.
- The precompiled files for Windows were made on Linux. That the tool runs with them on Windows is shown only by the job `try` of `release.yml`, which installs the packages there; it does not look which of the files the host took.

## Addition of 30 December 2026: places for Lean, and the order of the rules

**Context.** Up to `1.1.1` one number limited whole rules: one for every 4 GB of memory. So a rule that only ran its search on the DLL took the place of a proof, a machine with 4 cores and 16 GB used three cores, and every
project that MSBuild built beside another counted for itself ([issue 194](https://github.com/simon-ai-labs/selvage/issues/194), [issue 195](https://github.com/simon-ai-labs/selvage/issues/195)).

**Decision.**

1. **Only Lean waits.** Rules run on all cores. `LeanGate` gives a place to each process that checks a proof, answers a question or is the second kernel. The place is taken before the process starts, so the wait does not count
   against its time limit. The version of Lean and `lake build` need no place.
2. **The number.** `1 + (memory - 4 GB) / 2 GB`, at least one, at most one per core (`Toolchain.LeanWorkers`, proven). One process may reach its limit of 4 GB; each further one is counted with 2 GB. `LEAN_NUM_THREADS` takes the place of the
   number and does not limit the search on the DLL any more.
3. **The places belong to the machine** (`JobSlots`). Each is an empty file in `~/.selvage/slots`, held open by the run that has it. The operating system closes it when the process ends, also after a crash. A run without a Lean process of its own
   never waits, as in the job server of GNU make, where every process has one place without asking: otherwise a build that hangs would stop all others. A project that references another one is still verified only after it ([ADR-51](ADR-51-a-project-waits-for-the-proofs-of-its-reference.md)). With P projects at once there are at most P - 1 processes more than places. If the
   directory cannot be used, the run says so once and looks only at itself.
4. **The longest rule first.** A rule without a time from an earlier run comes first, then the others by their time, the longest first, equal ones in the order of the catalog (`RunDecisions.Order`). The time is `durationMs` in the evidence, without the
   wait. Results are still decided and reported in the order of the catalog.

**Rejected.** The memory that is free at the moment: it changes during the build. A named semaphore: .NET has it only on Windows, and nobody releases it if its owner is killed. `RequestCores` of MSBuild: it does not see a build in a second terminal.
