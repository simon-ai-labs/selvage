# Test and QA strategy

Permanent rules for testing Selvage. The state of one release candidate is in a dated review
([production-readiness-review.md](production-readiness-review.md)), not here. The rules of
[AGENTS.md](../../AGENTS.md) take precedence.

## What is at stake

Selvage is a command-line tool, an MSBuild SDK and a project template that run on developer machines and
in CI. There is no server, no database, no user account and no tenant. "Production" is a user's Release
build that relies on the word *proven*. In order of damage:

1. **False release.** A wrong method is reported as proven, or a build passes without a proof.
2. **Damage to the user's machine.** The tool deletes or overwrites files that are not its own.
3. **Unusable delivery.** The published package does not install, or cannot be replaced by a good one.
4. **False alarm.** A correct method is blocked. Costs time, but releases nothing wrong.

Damage counts before likelihood, and what nobody would notice counts before what fails loudly. A false
release is silent; a false alarm is loud.

## Risk matrix

*Stage*: **PR** = job `tests` (no prover), **Proof** = jobs `self-verification`, `acceptance`, `e2e`, `packages`, `self-application`, `windows`, `macos` and `proofs` (real Lean, on every pull request),
**RC** = release candidate. *Gap* refers to `adfbf6e`; the review says what has changed since.

| ID | Process and risk | Expected behaviour, source | Level and data | Test or gap | Stage | Accepted when |
|---|---|---|---|---|---|---|
| R01 | Broken method passes | Refuted with inputs at the `return` line; AGENTS 8 | Acceptance, real Lean, one defect per method | `samples/*/Acceptance/run.sh` | Proof | every broken variant refuted, every sample proven |
| R02 | Build reports success without a proof | A missing or open proof blocks; AGENTS 3 | E2E with the build targets | Gap: only the exit code was checked | Proof | an odd option value never yields "proven" |
| R03 | Rule from a source generator is not seen | Every marked method in the DLL is a required rule; ADR-03 | E2E, generator plus handwritten method | Gap | Proof | wrong generated method is refuted |
| R04 | Evidence altered, swapped or of another theorem | SEL4002, 4007, 4008, 4012, 4017; ADR-03 | E2E on copies of real evidence | `CheckTests`, `EvaluatorTests` | Proof | each case rejected with its code |
| R05 | Declared DLL is missing or belongs to no rule | SEL4002; ADR-03 | E2E | Gap on the build side | Proof | both lists checked |
| R06 | Approval protects nothing | Empty or damaged approval is SEL4019 | Unit and E2E | Gap: empty list accepted | PR, Proof | empty, `null` and missing rejected |
| R07 | Evidence from another toolchain | SEL4009; ADR-03 | E2E with a changed lock | Gap: SDK not compared | Proof | another Lean or SDK rejected |
| R08 | Clean-up deletes foreign files | Only own output is deleted; input is checked first; AGENTS 4 to 6 | E2E with marker files in a temporary directory | Gap | Proof | marker files untouched, exit 4 |
| R09 | CIL model says something else than the runtime | Same result as the .NET runtime; ADR-04 | 1732 cases and 1280 program runs in Lean and on the runtime; 960 runs of damaged programs and 80 refused bodies; validity of all paths of 400 programs; laws for all values | `Conformance*.lean`, `ConformanceTests`, `ConformanceProgramTests` | PR, Proof | no deviation |
| R18 | Program model or its tables say something else than the runtime | Same result as the .NET runtime; ADR-05 | Generated and handwritten C# methods, Release and Debug IL, on the runtime and in Lean; 1178 cases of unsigned numbers, division, shifts and conversions | `ProgramModelTests`, `Program/ConformanceExamples.lean`, `Program/Conformance.lean`, `ProgramConformanceTests`, `ProgramExtractorTests`, `IlVerificationTests` (invalid IL from ILVerify); gap: no laws as in R09 | PR, Proof | no deviation |
| R19 | `Spec.SameValues` misses a stored field | Every instance field is compared or the clause is refused with SEL1001; [assumption A16](../assumptions.md) | Unit; real Lean on the sample Reconciliation and its broken variants | `StructuralComparisonTests`, `samples/Refuted/Acceptance/run.sh`; `StorageTests` compares the full layout with DLL metadata (SEL1101) | PR, Proof | every kind of storage found or refused |
| R20 | A comparison of arrays is proven although the loop misses an entry | The meaning is defined in `Rule.lean`, one theorem about loops is proven, arrays with entries of more than one type are refused ([ADR-10](../adr/ADR-10-arrays-and-loops.md)) | Unit; self-tests in Lean; model against the .NET runtime; real Lean on the sample Reconciliation and its broken variants | `StructuralComparisonTests`, `ProgramExtractorTests`, `ObjectProberTests`, `ProgramModelTests`, `Program/ConformanceExamples.lean`, `samples/Refuted/Acceptance/run.sh`; gap: no laws for the array instructions | PR, Proof | right loops proven, broken ones never |
| R21 | `SequenceEqual` is proven with a wrong comparer, or a comparison in any order although entries occur unequally often | The comparer's method is executed, a method that counts is proven, everything else stays open ([ADR-14](../adr/ADR-14-lists-comparers-any-order.md), [assumption A20](../assumptions.md)) | Unit; self-tests in Lean with eight wrong pairs of code and rule; model against the .NET runtime; real Lean on the sample Reconciliation and its broken variants | `StructuralComparisonTests`, `ProgramExtractorTests`, `ObjectProberTests`, `ProgramModelTests`, `Program/ConformanceExamples.lean`, `samples/Refuted/Acceptance/run.sh`; gap: another version of the runtime is not compared with the sources | PR, Proof | right comparisons proven, wrong ones never |
| R22 | A new array, a store into one or a clause about an entry says something else than the runtime, or two things of a program share a token | The same methods end alike in the model and on the runtime, Lean refuses an image with a token twice ([ADR-29](../adr/ADR-29-new-arrays.md), [assumption A27](../assumptions.md)) | Unit; self-tests in Lean; model against the .NET runtime, with and without optimization; real Lean on the sample Programs and its broken variants | `ProgramArraysTests`, `ArrayContractTests`, `ArrayProberTests`, `NewArrayTests`, `ProgramModelTests`, `Program/ConformanceExamples.lean`, `samples/Refuted/Acceptance/run.sh` | PR, Proof | right arrays proven, wrong ones never |
| R10 | Overflow, limits, enum values without a name | Reference value computed by hand or by the runtime | Unit | `AutoProofTests`, `EnumTests` | PR | all pass |
| R11 | Two verifications at once | Each run judges its own proof file | E2E, two projects with a method of the same signature | Gap | Proof | results as when run alone |
| R12 | Workflow sends twice | Independent model, 10 states and 60 transitions | Python model, corpus, `Selvage.Filing.Tests` | exists | PR | 6 of 6 broken variants found |
| R13 | Package lacks files | A project with an empty cache builds and proves | Real package from a clean checkout | `eng/release/pack.sh`, `eng/release/try.ps1` | Proof, RC | template proven, defect refuted |
| R14 | A run without tests counts as success | No tests found is a failure; AGENTS 9 | Test of the check itself | `eng/ci/check_tests.py`, `eng/ci/test_check_tests.py`, `eng/ci/test_plan.py` | PR, Proof | every project ran, every test that was found ran once in some part, none skipped |
| R15 | Release from an unchecked commit | The whole workflow `verify` passed for the tag | Workflow | `release.yml`, job `verify` | RC | no draft without it |
| R16 | Bad version is published | Return to the previous version | Drill with two versions | Gap: never done | RC | previous version proves again |
| R17 | Known vulnerability in a package | No finding of any severity | Semgrep, Trivy, scope check | exists | PR, daily | no open finding, nothing left out |

## Test first

The definition of done of an issue is written as tests before the development starts ([AGENTS.md, section 11](../../AGENTS.md)). Each of them has to fail first, because the behaviour is missing, and
carries the number of the issue. No check in the CI enforces this order. The pull request names the tests, and a review reads whether they test what the issue asks for.

## Test levels

| Suite | Trigger | Budget | Data and isolation | When it fails |
|---|---|---|---|---|
| `Selvage.Tests`, `Selvage.Frontend.Tests` | every PR, job `tests`, local | 7 min for the job | sources in the test, own temporary directory, no prover; in the CI the processes have no network (`eng/ci/offline.py`) and no Lean | PR blocked |
| `Selvage.Filing.Tests`, `Payments.Tests` | every PR, job `tests`, local | in the row above | corpus in the repository; sample code, not product | PR blocked |
| `Selvage.E2E.Tests` | every PR, job `e2e` in sixteen parts side by side, each with four processes | 8 min | own projects under the temporary directory, the library compiled once and copied for tests that change it, removed at the end | PR blocked |
| Acceptance scripts (`eng/acceptance/run.sh`) | every PR, job `acceptance` in the parts `models`, `samples` and `programs` | 7 min | the unchanged samples and their broken variants; logs kept as artifacts `acceptance-logs-*`; the SDK package is taken anew from `artifacts/packages` in every run | PR blocked |
| `lake build Selvage Selvage.Cil.Conformance Selvage.Program.Conformance` | every PR, job `acceptance`, part `models` | in the row above | recorded cases, bound to the library | PR blocked |
| The rules of Selvage itself ([ADR-16](../adr/ADR-16-self-verification.md)) | every PR, job `self-verification`, and every other Release build of the command-line tool that does not say `SelvageSelfVerification=false` | 8 min | the published `Selvage.Build`, pinned by digest; the job `proofs` compares the proven DLLs with those in the packages | PR blocked |
| The same rules, proven by the commit itself (`eng/ci/self_application.py`) | every PR, job `self-application` | 5 min 30 s | the package `Selvage.Build` from the job `packages`, every proof anew, and one method with an error put in, which has to be refuted with an input | PR blocked |
| Semgrep, Trivy | every PR, `main`, daily | 1 min | rules and vulnerability data are always current | PR blocked; an unchanged commit can turn red |
| `eng/release/try.ps1` | every PR and tag, jobs `windows` in the halves `Builds` and `Tool`, and `macos` | 5 min | fresh Windows machines and a fresh Mac with an Apple processor, only the packages of the commit | PR blocked; no draft release |
| The sample Starter on a Mac | every PR, job `macos` | in the row above | the SDK package of the commit and the Lean that `try.ps1` installed | PR blocked |

The budgets are targets for the wall time in CI. No test asserts a duration (AGENTS 7).

In `Selvage.E2E.Tests`, `SkillTests.EveryEntryOfTheTableHasACase` matches both columns of the assistant skill to
`SkillTable.cs`. `EveryEntryThatWorksIsProven` requires a proof of each supported example. `NoEntryThatDoesNotWorkIsProven`
checks source diagnostics for rejected clauses and requires an open or unsupported result for every other negative example.
The examples printed in the skill also run in `EveryRuleTheSkillShowsIsProven`.

**Jobs.** `tests`, `self-verification`, the three parts of `acceptance`, the sixteen parts of `e2e` and `packages` start at the same time, so a failed unit test stops none of the others; `self-application`, the two halves of `windows` and the job `macos` use the packages of `packages`.
`proofs` runs last, also when a job before it failed, passes only if all of them succeeded, compares the DLLs in the packages with those that `self-verification` has proven, and checks the coverage of all reports together. A new commit of a pull request cancels
the run of the one before; a run for `main`, `dev/**` or a tag is never cancelled.

**Tests side by side.** The tests of one process run one after the other, because they call the tool, which changes the console and the environment of its process. So `eng/coverage/run.sh` starts several processes on one machine, three for the unit tests and four for each part of the end-to-end tests.
`eng/ci/plan.py` distributes the tests of a project over parts and processes, by the weights in `eng/ci/*-weights.tsv`; the cases of one method stay together. The machines of GitHub are not equally fast: on 1 January 2027 the slowest of ten took almost twice as long as the fastest for tests of the same weight, so the parts never end together. A test without a weight gets the median, so a new test runs somewhere and cannot be left out. `proofs` compares the names of all tests that were found
with those that ran in any part, and fails if one is missing, ran twice or was skipped (`check_tests.py --complete`). The weights change only which machine has more to do. `eng/ci/weights.py` writes them anew from the results of a run.

**What a process costs.** The end-to-end tests call the tool several hundred times, so they run it as users have it: with the compiler that has native code (`-p:SelvagePrecompiledRoslyn=true`, set by `eng/coverage/run.sh`, on x64 under Linux and Windows) and with the runtime settings
of the tool. Without the first every call compiles Roslyn anew. The coverage changes only the DLLs of Selvage, not those of MSBuild, NuGet and Roslyn that the processes below the tests load. A library of which a test needs only the DLL is compiled in the test process.
On 1 January 2027 every tenth test method (55 methods, 89 results) took 1078 s of processor time on 4 cores without coverage, before these changes 1204 s. More than a quarter of it is the second kernel, which checks everything from nothing in each run ([ADR-11](../adr/ADR-11-second-kernel.md)).

**Budgets.** `eng/ci/budgets.json` has a target for the whole run and for each job. At the end of a run `eng/ci/times.py` writes a table with the wall time of each job, its budget and the slowest tests into the summary of the run, and marks what is over its target. It is a service and no gate: no time turns a run red.

**Stand-ins.** The prover is never replaced where a result is claimed. `FakeTool` stands in for Lean only
in tests of process handling and output decoding. What such a test leaves open: whether real Lean prints
this output. `ToolTests` and `VerifyTests` answer that. No container, emulator or external sandbox is
needed beyond the verifier image.

**Data.** All data is synthetic and in the repository. Evidence contains hashes, paths and tool versions
and no credentials. A test that checks deletion works on marker files it created itself.

**Assertions.** The recommended rules of MSTest are on, and a warning stops the build. A test uses the most exact assertion, such as `Assert.HasCount` instead of `Assert.AreEqual(3, list.Count)`, because that one shows the
value when it fails. A test that cannot run on one system says so with `OSCondition`, so that the report shows it as skipped. Which rules are off, and why, is in `tests/Directory.Build.props`.

**Unstable tests.** A test that fails once is a finding, also when the repetition passes. There is no
automatic retry.

## Commands

```bash
dotnet build Selvage.slnx -c Release
dotnet test tests/Selvage.Tests -c Release --logger trx --results-directory artifacts/tests   # and the other projects
python3 eng/ci/check_tests.py artifacts/tests --elsewhere Selvage.E2E.Tests                   # delete artifacts/tests first
bash eng/coverage/run.sh --part unit                                                          # the unit tests of the product as in the CI; on Linux with --offline without a network
python3 reference/check_workflow.py --check
```

With the SDK 11 first on the path and Lean installed:

```bash
bash eng/acceptance/run.sh               # all samples and broken variants; or one part: models, samples, programs
bash eng/coverage/run.sh                 # all unit and end-to-end tests, then the thresholds
bash eng/coverage/run.sh --part e2e-3    # one part of the end-to-end tests, as one machine of the CI runs it
```

Two builds of the same checkout at the same time lock each other's files. Use a copy or a worktree each.

## Mandatory checks

| Check | Required value | Evidence | If missed | Enforced by |
|---|---|---|---|---|
| Release build | 0 warnings, 0 errors, every rule of Selvage itself proven. The warnings are those of the .NET 11 analyzers and of `src/.editorconfig` and `tests/.editorconfig`, where each rule that is off has its reason | log and evidence of `self-verification` | no merge | job `self-verification`, through `proofs` |
| Unit tests | all pass, none skipped, every project ran | TRX in `coverage-unit` and `results-tests`, `check_tests.py` | no merge | jobs `tests` and `proofs` |
| End-to-end tests | as above, with real Lean | TRX in `coverage-e2e-1` to `coverage-e2e-16` | no merge | job `e2e`, through `proofs` |
| Acceptance | every method proven, every variant refuted | `acceptance-logs-*` | no merge | job `acceptance`, through `proofs` |
| Coverage | at least 90 % lines and 90 % branches | Cobertura in the seventeen artifacts `coverage-*` | no merge | job `proofs` |
| Conformance cases | `ConformancePrograms.lean` is what `eng/conformance/programs.py` writes | the step *The conformance cases are what their script writes* | no merge | job `tests` |
| SAST, SCA | no finding | code scanning | no merge | jobs `sast`, `sca` |
| Release files | the packages that were tried are the ones released: installed and used on fresh machines, with the DLLs that were proven | logs of `windows` and `macos`, digests of `self-verification` and `packages` | no draft | `verify.yml` for the tag, called by `release.yml` |
| The extension for VS Code | a mistake, its input, its repair, the settings and the trust, in a real VS Code with the real prover | logs of `journey` | no draft | job `journey` of `editors.yml`, called by `release.yml` |
| Build container | the two commands of the README prove the Starter and Invoice | log of `container` | repaired before the release | nobody: `container.yml` runs every Monday, by hand, and when the container is changed |
| Publication | approved by a person | environment `nuget` | no package | protection of the environment |

The repository configures the jobs. That they block is a setting on GitHub: the ruleset of `main` has to
require `tests`, `proofs`, `sast` and `sca`, and the environment `nuget` needs a required reviewer. Both
are read again for every release, because a file in the repository does not show them.

## Stages

| When | What |
|---|---|
| Pull request | everything but the build container, also the packages on fresh machines. The proof run takes minutes, so nothing is postponed to a nightly run |
| `main`, `dev/**` and daily | the same on every push to `main`, because the ruleset does not require an up-to-date branch and a merge can so produce a tree that no pull request has tested; `verify` also on every push to a branch `dev/**` and by hand; Semgrep and Trivy daily |
| Release candidate | tag, `verify` for the tag, whose packages become the release files; the workflow `container` started by hand for the commit of the tag; dated review with GO or NO-GO |
| Every Monday | the workflow `container`, also by hand and when the container is changed. Its image has about 9 GB and little to do with most changes, so a pull request does not wait for it |
| After publication | see below |

**After publication** (release owner):

1. On a machine without Selvage, run the quickstart against nuget.org: the template is proven and the defect
   from `try.ps1` is refuted.
2. Compare the SHA-256 of the files from GitHub with `SHA256SUMS` from the release run.
3. For seven days, check new issues, private reports ([SECURITY.md](../../SECURITY.md)) and the daily scans each working day.
4. Stop criteria: any false *proven*, any foreign file deleted, or an installation that fails.
   Then unlist the version on nuget.org (it cannot be deleted), publish an advisory that names the affected
   versions (made from the private report, if there is one), and publish a corrected version. Users return by entering the previous version in
   `global.json` and proving again; evidence of the faulty version is void.

## Performance

There is no service level. Watched are the duration of the workflow `verify` and the memory of Lean, which
decides how many verifications fit on one machine. `python3 eng/perf/bench.py` builds generated projects in fixed scenarios and writes the time of each build and what it did: how many processes ran in which phase, and how many
proofs were kept, to `artifacts/perf/<commit>.json` and as a table. `--compare <old.json>` marks every counter that differs. It is started by hand and is not a gate: it never fails because of a time, and times of two machines are not comparable.
What the counters say about an unchanged DLL, a changed body and a comment is checked by `KeptProofStartsNoProver` in every run of the end-to-end tests.

What each issue of 1.7.0 costs in time and size of the proof library stands in [library-size.md](../library-size.md), one row for each, written by `python3 eng/perf/library.py`. It is no gate either.

Measured on 2027-01-01 at `c2737a3` on a virtual machine with 4 cores and 15 GB (not the machine type of the CI), Linux x64, .NET SDK 11.0.100, Lean 4.37.1, library compiled before, the smallest of three builds. The projects have the ten methods of
`samples/Examples` repeatedly and one more rule; `branches-7` is one method with seven independent `if`:

| Build | examples-10 | examples-50 | examples-200 | branches-7 |
|---|---:|---:|---:|---:|
| every proof is run (`full`) | 4.4 s | 10.0 s | 34.9 s | 6.1 s |
| every proof is run and kept (`incr-full`) | 4.6 s | 10.3 s | 35.8 s | 6.2 s |
| nothing changed, the verifier runs (`incr-unchanged`) | 2.3 s | 2.6 s | 4.1 s | 2.1 s |
| a comment line (`incr-comment`) | 2.6 s | 3.1 s | 5.2 s | 3.3 s |
| the body of one method (`incr-body`) | 3.1 s | 3.5 s | 5.4 s | 6.2 s |
| the body of a called method (`incr-callee`) | 3.3 s | 3.8 s | 5.3 s | - |
| one contract (`incr-contract`) | 3.3 s | 3.8 s | 5.4 s | 6.4 s |
| a new method in the first class (`incr-new-method`) | 3.3 s | 3.8 s | 5.4 s | 3.3 s |
| nothing changed at all (`default-unchanged`) | 1.2 s | 1.1 s | 1.1 s | 1.1 s |

The five rows with one change of `examples-200` are from a second measurement: in the first, three of them took 11.6 s to 11.9 s, and nothing in the counters or in the steps of a later run explains that. At the state of 2026-12-30 the same table had 6.3 s, 17.0 s, 51.8 s and 9.2 s in its first row and 2.1 s to 2.3 s in its last.
How a build without a change behaves when little memory is free is in [ADR-54](../adr/ADR-54-unchanged-builds.md).

A change to one method runs one proof and searches all rules for counterexamples again, because the DLL is another one. In all runs of a scenario the counters were the same.

## Responsibilities

Roles, not names; one person can hold several. The business release of the rules (assumption A9) and the
publication should not be held by the author of the change.

| Role | Decides |
|---|---|
| Author | tests with the change, documentation in the same change |
| Reviewer | contracts, proof library and pinned toolchain |
| Release owner | GO or NO-GO on the dated review, publication, rollback |

## Definition of Done

The list in AGENTS.md, section 11, and in addition:

- A corrected defect has a test that failed before for the expected reason.
- A new rule in this matrix names its test, or is listed as a gap.
- A new test project is run by a job; otherwise `check_tests.py` fails.
- The effect of a central test was shown once by a counter-check, a defect put in and taken out again.
