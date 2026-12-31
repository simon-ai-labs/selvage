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

*Stage*: **PR** = job `tests` (no prover), **Proof** = jobs `acceptance`, `e2e` and `proofs` (real Lean, on every pull request),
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
| R13 | Package lacks files | A project with an empty cache builds and proves | Real package from a clean checkout | `eng/release/pack.sh`, `eng/release/try.ps1` | RC | template proven, defect refuted |
| R14 | A run without tests counts as success | No tests found is a failure; AGENTS 9 | Test of the check itself | `eng/ci/check_tests.py` | PR, Proof | every project ran, none skipped |
| R15 | Release from an unchecked commit | The whole workflow `verify` passed for the tag | Workflow | `release.yml`, job `verify` | RC | no draft without it |
| R16 | Bad version is published | Return to the previous version | Drill with two versions | Gap: never done | RC | previous version proves again |
| R17 | Known vulnerability in a package | No finding of any severity | Semgrep, Trivy, scope check | exists | PR, daily | no open finding, nothing left out |

## Test first

The definition of done of an issue is written as tests before the development starts ([AGENTS.md, section 11](../../AGENTS.md)). Each of them has to fail first, because the behaviour is missing, and
carries the number of the issue. No check in the CI enforces this order. The pull request names the tests, and a review reads whether they test what the issue asks for.

## Test levels

| Suite | Trigger | Budget | Data and isolation | When it fails |
|---|---|---|---|---|
| `Selvage.Tests`, `Selvage.Frontend.Tests` | every PR, local | 1 min | sources in the test, own temporary directory, no prover and no network | PR blocked |
| `Selvage.Filing.Tests`, `Payments.Tests` | every PR, local | 1 min | corpus in the repository; sample code, not product | PR blocked |
| `Selvage.E2E.Tests` | every PR, job `e2e` in five parts side by side | 10 min | own projects under the temporary directory, one copy of the proof library per run, removed at the end | PR blocked |
| Acceptance scripts | every PR, job `acceptance` | 5 min | the unchanged samples and their broken variants; logs kept as artifact `acceptance-logs`; the SDK package is taken anew from `artifacts/packages` in every run | PR blocked |
| `lake build Selvage Selvage.Cil.Conformance Selvage.Program.Conformance` | every PR, job `acceptance` | 1 min | recorded cases, bound to the library | PR blocked |
| The rules of Selvage itself ([ADR-16](../adr/ADR-16-self-verification.md)) | every Release build of the command-line tool, so every PR in the jobs `acceptance` and `e2e` | not set | the published `Selvage.Build`, pinned by digest | PR blocked |
| Semgrep, Trivy | every PR, `main`, daily | 1 min | rules and vulnerability data are always current | PR blocked; an unchanged commit can turn red |
| `eng/release/try.ps1` | every PR (jobs `windows` and `macos`) and tag | 60 min limit | fresh Windows machine and fresh Mac with an Apple processor, only the packages of the commit | PR blocked; no draft release |
| The sample Starter on a Mac | every PR, job `macos` | 60 min limit, with the row above | the SDK package of the commit and the Lean that `try.ps1` installed | PR blocked |

The budgets are targets for the wall time in CI. No test asserts a duration (AGENTS 7).

In `Selvage.E2E.Tests`, `SkillTests.EveryEntryOfTheTableHasACase` matches both columns of the assistant skill to
`SkillTable.cs`. `EveryEntryThatWorksIsProven` requires a proof of each supported example. `NoEntryThatDoesNotWorkIsProven`
checks source diagnostics for rejected clauses and requires an open or unsupported result for every other negative example.
The examples printed in the skill also run in `EveryRuleTheSkillShowsIsProven`.

**Jobs.** `tests`, `acceptance`, the five parts of `e2e` and `packages` start at the same time, so a failed unit test stops none of the others; `windows` and `macos` use the packages of `packages`. `proofs` runs last, also when a job before it failed,
passes only if all of them succeeded, and checks the coverage over their reports together. `eng/coverage/run.sh` names the classes of the first four
parts; the fifth runs every other class, so a new test class cannot be left out. `run.sh` stops if a class it names does not exist or is named for two parts, and `eng/ci/test_parts.py` tests that in the job `tests`.

**Stand-ins.** The prover is never replaced where a result is claimed. `FakeTool` stands in for Lean only
in tests of process handling and output decoding. What such a test leaves open: whether real Lean prints
this output. `ToolTests` and `VerifyTests` answer that. No container, emulator or external sandbox is
needed beyond the verifier image.

**Data.** All data is synthetic and in the repository. Evidence contains hashes, paths and tool versions
and no credentials. A test that checks deletion works on marker files it created itself.

**Unstable tests.** A test that fails once is a finding, also when the repetition passes. There is no
automatic retry.

## Commands

```bash
dotnet build Selvage.slnx -c Release
dotnet test tests/Selvage.Tests -c Release --logger trx --results-directory artifacts/tests   # and the other projects
python3 eng/ci/check_tests.py artifacts/tests --elsewhere Selvage.E2E.Tests                   # delete artifacts/tests first
python3 reference/check_workflow.py --check
```

With the SDK 11 first on the path and Lean installed:

```bash
bash samples/Invoice/Acceptance/run.sh
bash samples/Filing/Acceptance/run.sh
dotnet pack pack/Selvage.Sdk -c Release -o artifacts/packages && bash samples/Refuted/Acceptance/run.sh
bash eng/coverage/run.sh
```

Two builds of the same checkout at the same time lock each other's files. Use a copy or a worktree each.

## Mandatory checks

| Check | Required value | Evidence | If missed | Enforced by |
|---|---|---|---|---|
| Release build | 0 warnings, 0 errors | log of `tests` | no merge | job `tests` |
| Unit tests | all pass, none skipped, every project ran | TRX, `check_tests.py` | no merge | job `tests` |
| End-to-end tests | as above, with real Lean | TRX in `coverage-e2e-1` to `coverage-e2e-5` | no merge | job `e2e`, through `proofs` |
| Acceptance | every method proven, every variant refuted | `acceptance-logs` | no merge | job `acceptance`, through `proofs` |
| Coverage | at least 90 % lines and 90 % branches | Cobertura in the six artifacts `coverage-*` | no merge | job `proofs` |
| SAST, SCA | no finding | code scanning | no merge | jobs `sast`, `sca` |
| Release files | installed and used on a fresh machine | log of `try` | no draft | `release.yml` |
| Publication | approved by a person | environment `nuget` | no package | protection of the environment |

The repository configures the jobs. That they block is a setting on GitHub: the ruleset of `main` has to
require `tests`, `proofs`, `sast` and `sca`, and the environment `nuget` needs a required reviewer. Both
are read again for every release, because a file in the repository does not show them.

## Stages

| When | What |
|---|---|
| Pull request | everything except the release files. The proof run takes minutes, so nothing is postponed to a nightly run |
| `main`, `dev/**` and daily | the same on every push to `main`, because the ruleset does not require an up-to-date branch and a merge can so produce a tree that no pull request has tested; `verify` also on every push to a branch `dev/**` and by hand; Semgrep and Trivy daily |
| Release candidate | tag, `verify` for the tag, packages, trial on a fresh machine, dated review with GO or NO-GO |
| After publication | see below |

**After publication** (release owner):

1. On a machine without Selvage, run the quickstart against nuget.org: the template is proven and the defect
   from `try.ps1` is refuted.
2. Compare the SHA-256 of the files from GitHub with `SHA256SUMS` from the release run.
3. For seven days, check new issues and the daily scans each working day.
4. Stop criteria: any false *proven*, any foreign file deleted, or an installation that fails.
   Then unlist the version on nuget.org (it cannot be deleted), publish an advisory that names the affected
   versions, and publish a corrected version. Users return by entering the previous version in
   `global.json` and proving again; evidence of the faulty version is void.

## Performance

There is no service level. Watched are the duration of the workflow `verify` and the memory of Lean, which
decides how many verifications fit on one machine. `python3 eng/perf/bench.py` builds generated projects in fixed scenarios and writes the time of each build and what it did: how many processes ran in which phase, and how many
proofs were kept, to `artifacts/perf/<commit>.json` and as a table. `--compare <old.json>` marks every counter that differs. It is started by hand and is not a gate: it never fails because of a time, and times of two machines are not comparable.
What the counters say about an unchanged DLL, a changed body and a comment is checked by `KeptProofStartsNoProver` in every run of the end-to-end tests.

Measured on 2026-12-30 on a virtual machine with 4 cores and 15 GB (not the machine type of the CI), Linux x64, .NET SDK 11.0.100, Lean 4.37.1, library compiled before, the smallest of three builds. The projects have the ten methods of
`samples/Examples` repeatedly and one more rule; `branches-7` is one method with seven independent `if`:

| Build | examples-10 | examples-50 | examples-200 | branches-7 |
|---|---:|---:|---:|---:|
| every proof is run (`full`) | 6.3 s | 17.0 s | 51.8 s | 9.2 s |
| every proof is run and kept (`incr-full`) | 7.7 s | 18.0 s | 50.9 s | 9.6 s |
| nothing changed, the verifier runs (`incr-unchanged`) | 4.0 s | 4.4 s | 6.1 s | 3.7 s |
| a comment line (`incr-comment`) | 4.7 s | 4.8 s | 8.3 s | 5.3 s |
| the body of one method (`incr-body`) | 5.5 s | 5.6 s | 9.8 s | 9.7 s |
| the body of a called method (`incr-callee`) | 5.6 s | 6.0 s | 10.0 s | - |
| one contract (`incr-contract`) | 5.6 s | 6.1 s | 9.4 s | 9.8 s |
| a new method in the first class (`incr-new-method`) | 5.5 s | 5.8 s | 8.8 s | 5.2 s |
| nothing changed at all (`default-unchanged`) | 2.3 s | 2.1 s | 2.1 s | 2.2 s |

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
