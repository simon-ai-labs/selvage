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
| Several rules in one Lean process | saves the start of a process per rule, about 0.3 s | not taken over: an error, the time limit or the memory limit of one rule would take the report of the others with it, and a report would no longer belong to one proof. Questions that decide no rule may share a process, and those of the hints do (see "The hints share their processes") |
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
   For a method that takes only numbers and truth values these inputs are written as text, and a run starts with null in every static field. A method
   with `this`, an object, a string, an array or a `Nullable` among its arguments gets up to 64 whole starts instead (`Start`, as in the proof that
   the precondition can be met). So does a method that reads, itself or through a call, a `static readonly` field with an object or
   `Array.Empty`: with null there it would take the branch behind `if (Default is null)`, which no input takes, and the hint would be lost.
   The field in which the compiler keeps a delegate can be null and does not matter.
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
- **Only packing and the end-to-end tests need it.** `pack/Precompiled` is not part of the solution, and `src/Selvage.Cli` restores and publishes it only when it is published itself. Since [issue 564](https://github.com/simon-ai-labs/selvage/issues/564) the output of the end-to-end tests gets the same files with `-p:SelvagePrecompiledRoslyn=true`. It downloads `crossgen2` for the machine that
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
- A method with many independent branches takes exponential time where its proof goes through every path. Exceptions are the branches of a called method that answers yes or no and only reads
  ([ADR-38](ADR-38-joined-calls.md)), and those whose sides only move and compute numbers and meet again ([ADR-59](ADR-59-branches-that-meet.md)).
- The native code of Roslyn is not compared with its IL, neither when it is packed nor when it runs (assumption A37).
- The packages are larger: each of the three has about 29.0 MB, of which 24.4 MB are the four precompiled files, so 4.6 MB without them.
- Reading the rules takes less time. For `src/Selvage.Evidence`, on Linux x64 with the SDK 11.0.101 and four cores busy with other work, the time from the start of `selvage verify` to its first call of Lake
  fell from 8.2 s to 6.3 s (median of five runs each) and the processor time of the tool up to there from 3.2 s to 1.9 s (three runs each). Packing takes longer, because `crossgen2` compiles both files for both platforms.
- The precompiled files for Windows were made on Linux. That the tool runs with them on Windows is shown only by the job `windows` of `verify.yml`, which installs the packages there; it does not look which of the files the host took.

## Addition of 30 December 2026: places for Lean, and the order of the rules

**Context.** Up to `1.1.1` one number limited whole rules: one for every 4 GB of memory. So a rule that only ran its search on the DLL took the place of a proof, a machine with 4 cores and 16 GB used three cores, and every
project that MSBuild built beside another counted for itself ([issue 194](https://github.com/simon-ai-labs/selvage/issues/194), [issue 195](https://github.com/simon-ai-labs/selvage/issues/195)).

**Decision.**

1. **Only Lean waits.** Rules run on all cores. `LeanGate` gives a place to each process that checks a proof, answers a question or is the second kernel. The place is taken before the process starts, so the wait does not count
   against its time limit. The version of Lean and `lake build` need no place.
2. **The number.** `1 + (memory - 4 GB) / 2 GB`, at least one, at most one per core (`Toolchain.LeanWorkers`, proven). One process may reach its limit of 4 GB; each further one is counted with 2 GB. `LEAN_NUM_THREADS` takes the place of the
   number and does not limit the search on the DLL any more.
3. **The places belong to the machine** (`JobSlots`). Each is an empty file in `~/.selvage/slots`, held open by the run that has it. The operating system closes it when the process ends, also after a crash. Lean ends with the run as well: on Windows and Linux the system sees to that, and everywhere a run that gets Ctrl+C or `kill` ends its tools first ([issue 485](https://github.com/simon-ai-labs/selvage/issues/485)). On macOS a Lean process goes on after a crash or `kill -9`, and its place is free although it still works. A run without a Lean process of its own
   never waits, as in the job server of GNU make, where every process has one place without asking: otherwise a build that hangs would stop all others. A project that references another one is still verified only after it ([ADR-57](ADR-57-a-project-waits-for-the-proofs-of-its-reference.md)). With P projects at once there are at most P - 1 processes more than places. If the
   directory cannot be used, the run says so once and looks only at itself. The live service ([ADR-49](ADR-49-verification-of-edits.md)) is one such run, whatever the number of its projects ([issue 478](https://github.com/simon-ai-labs/selvage/issues/478)): beside a long build it adds at most one
   process to the places.
4. **The longest rule first.** A rule without a time from an earlier run comes first, then the others by their time, the longest first, equal ones in the order of the catalog (`RunDecisions.Order`). The time is `durationMs` in the evidence, without the
   wait. Results are still decided and reported in the order of the catalog.

**Measured** (2026-12-31, 4 cores, 15 GB, Lean 4.37.1, .NET SDK 11.0.100). The peak memory of every Lean process was read from `VmHWM` in `/proc/<id>/status` every 40 ms while `selvage verify --project src/<project>` ran over the five projects of Selvage:

| | Processes seen | Median | Highest |
|---|---:|---:|---|
| proof files | 149 | about 755 MB | 1327 MB, a rule in `Selvage.Frontend` (`KEEPSBB541B99`) |
| questions for hints | 102 | 713 MB | 875 MB, `CanRaise` |

So 2 GB for each further process leave room. The second kernel is not in these numbers. A solution with four projects of 21 rules that do not reference each other, all proofs run, three builds each: 28.9 s to 29.7 s with the package 1.1.0 and 25.2 s to 27.3 s now,
at most 8 Lean processes seen at once in both, on average 4.2 to 4.7 before and 4.3 to 4.4 now. So on this machine the limit changes little; the difference in time is that of all changes since 1.1.0.
The order by the earlier times made little difference: the first run over `Selvage.Backend.Lean`, without earlier times, took 94.9 s and the second 86.0 s, over `Selvage.Frontend` 21.4 s and 22.0 s, over `Selvage.Cli` 31.5 s and 29.3 s, one run each.

**Rejected.** The memory that is free at the moment: it changes during the build. A named semaphore: .NET has it only on Windows, and nobody releases it if its owner is killed. `RequestCores` of MSBuild: it does not see a build in a second terminal.

## Addendum: the library and the tactics (2026-12-30)

Each part below changes the search for a proof, a proof of the library or how the kernel computes. None changes the model, the statement of a rule or the axioms. All of them change the digest of the
proof library. The times were taken on 4 cores and 15 GB with Lean 4.37.1 while other work ran on the machine, before and after in turns, so only the comparison counts.

### The library itself

- **`translate_sound` names its cases** (issue 177). The case "the left operand has an error" tried four proofs for every pair of type and operator, and Lean unfolds the terms on both sides before a wrong
  one fails. `Observe.lean` alone took 56.1 s, 59.7 s and 58.2 s before and 7.8 s, 10.8 s and 8.6 s after. It lies on the critical path of the library build.
- **The self-tests are not part of the library** (issue 176). `Cil/Examples.lean`, `Program/Examples.lean` and `Program/FloatExamples.lean` are called `ConformanceExamples.lean` and
  `ConformanceFloatExamples.lean` now, so the rule that keeps `Conformance*.lean` out of the packages covers them. `Program/ConformanceExamples.lean` took 61 s, at a point where nothing else was left to compile.
  The self-tests run with `lake build Selvage.Cil.Conformance Selvage.Program.Conformance`, which the job `acceptance` does. A wrong `example` added to `Program/ConformanceExamples.lean` made this command end with exit code 1.
  `lake build Selvage` alone no longer notices such a mistake.

- **Three modules do not wait for the end of the chain** (issue 447). Lake compiles a module when all its imports are ready, and the modules build on each other almost in a line. `Threads` imported `Correct` and `Cases`, `Cases` stood behind `Tactic`, and `Renaming`
  (ADR-68) behind `Calls`, although most of their proofs need neither. Four new modules hold what they use: `Common` (more fuel changes no result), `Free` (programs that do not touch the heap), `Spans` (what a precondition says about a parameter) and `Statements`
  (what a rule with exceptions or with preconditions at calls says). `lake build Selvage` without the conformance cases, four cores, before and after in turn, two runs each: 75.8 and 75.7 s before, 58.4 and 57.5 s after. No statement and no proof text changed. Lean
  lists the same 4131 written names with the same types and axioms before and after; only lemmas and functions that Lean makes for itself have other places and numbers. `eng/ci/test_library.py` keeps a later import from undoing it.

### Proofs of the user

- **The kernel looks up each instruction once** (issue 360). The executor asked `fetch` for the next instruction in every step of every path, and `fetch` goes through the body from its beginning. It asks `seek` now, which is
  proven equal (`seek_eq`); the model keeps `fetch`. `seek` compares with `Nat.beq`, which the kernel computes in one step, and it matches on the code and on the position first. The kernel remembers the value of a term
  that comes again as it is written, and after the match both are literals, so it goes through the body once for each position. A method with seven independent `if` (128 paths), proven from its Release build:

  | Processor time of the proof file | Runs |
  |---|---|
  | `fetch` | 7.0, 6.2, 6.2, 6.5 s |
  | `Nat.beq` alone, still through the list for every step (other runs than the row above) | 4.8, 5.2, 4.9, 5.5 s |
  | as built | 2.8, 2.7, 3.2, 3.5 s |
  | a decision tree (`Lean.RArray`), tried with a tree written for this method by hand | 2.6, 2.5, 2.9, 3.2 s |

  The tree is not taken: it gains nothing that can be told from the noise, and it would have to be proven equal and built for each body. A short rule (`Abs`) takes as long as before (0.42 to 0.50 s and 0.43 to 0.47 s).
  `ComputesIn`, where `omega` takes most of the time, went from 43 to 48 s to 39 to 46 s.
- **One question closes a path that cannot be taken** (issue 170). `sel_decided` decides the comparisons of a goal one by one if there are at least six. On a path whose conditions contradict each other it decided all of them,
  with a proof for each. It asks first whether the path can be taken at all now, but only behind the test for six comparisons: on a possible path that question fails, and `omega` fails late. `ComputesIn` (144 paths, 132 of them impossible)
  went from 45.8, 39.4 and 41.0 s of processor time to 24.0, 25.4 and 21.5 s. That a refuted comparison leaves the question, the second half of the issue, was already so since `decided?` states it as `p = False`; a self-test holds it now.
- **`omega` gets the bounds of a choice instead of the choice** (issue 362, [ADR-05](ADR-05-objects-enums-lambdas.md)). A method that returns a constant, with the clause `r >= (o.A > 0 ? 1 : 0) + (o.B > 0 ? 2 : 0) + ...` over the fields of an
  object, from its Release build, two runs each:

  | Choices | Processor time before | After |
  |---:|---|---|
  | 5 | 0.48, 0.47 s | 0.47, 0.48 s |
  | 6 | 0.60, 0.60 s | 0.43, 0.45 s |
  | 8 | 1.26, 1.37 s | 0.52, 0.48 s |
  | 10 | 6.1, 6.1 s | 0.56, 0.57 s |
  | 12 | 38.9, 38.0 s | 0.82, 0.66 s |
  | 16 | Lean ran out of memory (`SEL4010`) | proven |

  The limit of six comes from this table. A bound that is too small by one stays refuted with its input (`ManyPathsTests`).
- **Paths that the conditions before them rule out are not followed** (issue 171, [ADR-05](ADR-05-objects-enums-lambdas.md)). The executor decided a condition only if the same term was already on the path, or an equation with
  another constant. `verdict` decides a comparison with a constant by the bounds of the number now: from the statements about it on the path, a disequality at an end moves the end by one, and from the bounds of its parts. An equation is also entered
  for the number behind it (`(uint)(x - 5) == 2` as `x == 7`), the types of the parameters and of the fields that were read are on the path, and what the path decides is left out of the postcondition (`Term.under`). `conditions_sound` keeps its
  statement and its axioms. Processor time of four alternating runs, before and after, and the goals after `sel_split`:

  | Rule | Before | After | Goals before | After |
  |---|---|---|---:|---:|
  | `BindingDecisions.ComputesIn` | 22.8, 22.3, 23.5, 25.6 s | 1.5, 1.6, 1.5, 1.5 s | 144 | 12 |
  | `CanRaise` in `Selvage.Backend.Lean` | 24.3, 23.6, 23.2, 24.2 s | 4.2, 4.0, 4.1, 4.6 s | 94 | 1 |
  | `BindingDecisions.OperatorOf` | 15.5, 15.3, 16.3, 16.5 s | 4.2, 4.3, 4.4, 4.2 s | 559 | 0 |
  | `Width` of the issue (`8 << (number / 250)`) | | | 31 | 2 |

  Over the 138 rules of the self-verification, one run each, the sum went from 227 s to 157 s. No rule failed. The four rules that had become slowest in that run were measured again in four alternating runs and do not differ from before by more than
  their own spread. The kernel has more to compute for a condition, so the functions
  go by `match`, `Nat.beq` and `Nat.ble` and not by `if`. As long as the terms on the path were compared with `=` and looked up word for word as well, the conditions of `CanRaise` alone took the kernel 3.7 to 4.3 s; as built they take 1.7 s,
  against 1.3 to 2.2 s before. `Range.along` starts at the oldest statement: what the older ones say is then the same term as at the condition before, and the kernel remembers it.
  Not decided are relations between two numbers of the path (`a <= b`); they stay with `omega`.

### The hints

- **The program is loaded once for all questions about a rule** (issue 169). Every question of `sel_never` decoded the method again, wrote the result as an expression again and had the kernel check `load Extracted.body = some ...` again.
  It states the program and this equation once now (`loadedProgram`, `loadedEq`), if a question is left at all. `Variable` of `Selvage.Frontend` has twelve questions: the kernel checked the equation twelve times and checks it once, and the
  time the profiler names for type checking went from 9.6 s to 4.6 s. Processor time of the hint file in three alternating runs: 10.7, 9.8 and 10.3 s before, 6.3, 6.0 and 6.7 s after; for `CanRaise` (eight questions) 19.8, 20.2 and 20.0 s,
  after it 15.9, 18.8 and 17.0 s. Writing the program out in each question instead of naming the constant made no difference (four runs each).
- **The model also runs inputs with objects** (issue 166). Before, no input was run for them and every branch was asked about. In `Selvage.Backend.Lean` and `Selvage.Frontend` 69 proven rules have branches, 271 in all. The table counts
  the questions that the prover was asked and could not answer, and adds up the time of the 69 hint processes, three side by side; one run each on a shared machine, with #169
  only in the rows with starts:

  | Starts | Questions without an answer | Hint processes | `CanRaise` | `Variable` |
  |---|---:|---:|---:|---:|
  | none | 59 | 79.7 s | 21.9 s | 10.2 s |
  | up to 16 | 16 | 49.2 s | 2.1 s | 4.2 s |
  | up to 64 | 9 | 52.9 s | 3.6 s | 1.9 s |
  | up to 256 | 7 | 49.8 s | 2.7 s | 1.4 s |

  As built it is up to 64, and first one of every shape: most inputs of the search differ only in a number, and in a method with an `int?` 15 of 375 inputs had null there and none of the 64 taken evenly. That again left nine questions, with
  59.2 s for the processes (2.4 s and 2.1 s for the two rules) while another build was running. What is left is mostly the start of 69 processes. The hints are the same. A weaker search for the remaining questions, which the issue offers as a second step, is not built: with nine of them there is little to gain and a hint to lose.

### The paths of one rule stay in one thread

Issue 173 asks for the paths of one rule to be proven side by side, but only if a rule still bounds the build of its project after #170 and #171. None does. The self-verification with the library before and after the steps above (three rules side
by side, one run each, on a machine that other work was using; the time of a rule includes its hints). After is the state with #166, while another build ran beside it:

| Project | All rules before | After | Slowest rule before | After | Whole run after |
|---|---:|---:|---|---|---:|
| `Selvage.Frontend` (37 rules) | 344 s | 114 s | `ComputesIn`, 115 s | `OperatorOf`, 9.0 s | 68 s |
| `Selvage.Backend.Lean` (71 rules) | 611 s | 194 s | `CanRaise`, 136 s | `UnknownOfImplementation`, 14.8 s | 110 s |

In `Selvage.Evidence`, `Selvage.Reporting` and `Selvage.Cli`, measured after #171, the slowest rule takes 2.2 of 12 s, 2.9 of 14 s and 4.8 of 66 s. So no rule needs a quarter of the wall time of its project, the limit the issue names, and neither parallel goals in
the tactic nor several theorems in the file are built. If a rule bounds a build again, the issue describes both ways and what is to be solved for each: the auxiliary theorems of `omega`, `lean -j`, and the memory limit of one process.

## Addition of 31 December 2026: the hints share their processes

**Context.** Since the hints are asked for after all proofs, each rule with an open branch started a Lean of its own for them. A large part of such a process is its start and the import, which are the same for all
([issue 461](https://github.com/simon-ai-labs/selvage/issues/461)).

**Decision.**

1. **As many files as places.** The rules with a question are dealt out to as many groups as there are places for Lean (`BranchSearch`). One process answers the questions of a group. Each question keeps its text and the names of its own rule;
   only the imports stand once at the start.
2. **Whoever got no answer is asked alone.** If the process ends before it comes to a question, by the time limit, the memory limit or a crash, each question without an answer is asked once more in a process of its own. The first of them comes last,
   because it may be the reason. A branch for which Lean found no proof is an answer: the file then has no theorem of that name, and Lean says so.
3. **The time is shared fairly.** A process gets at most half of what is left of `SelvageHintSeconds`, so that a slow question leaves time for the others. A rule without an answer is counted as left out, as before, and the next build makes up for it.
4. **Proofs still share nothing.** The report of a proof belongs to one file and one process. No hint decides about a rule, so here a report may belong to several.

`timings.json` divides the time of a shared process among its rules and counts the process at the first of them, so that the sum over the rules is right.

**Measured** (2026-12-31, 4 cores, 15 GB, Lean 4.37.1, .NET SDK 11.0.100; `selvage verify`, the state before and after in turns, three runs each, the same hints in both). The step `search` over the ten rules of `samples/Examples`: 0.5 s to 0.6 s in 8 processes
before, 0.4 s in 4 processes now. Over the same rules four times, in four namespaces, so 40 rules: 2.2 s in 32 processes before, 0.7 s to 0.8 s in 4 processes now. The other steps are the same.
