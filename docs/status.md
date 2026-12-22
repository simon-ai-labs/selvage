# State of the pilot against the implementation plan

As of: 2026-12-22, version `0.1.0-pilot.2`. The runs below were made on the branch `release/candidate-2`, before the version number was raised. This page names what is built and verified and
what is missing.

**Principle (package 2.1):** The rule is written in the method as `[Verify]` with `Spec` calls. Sizzle
generates every proof itself. Handwritten proofs, the attributes `[Rule]`/`[Requires]`/`[Ensures]`
with strings, the switch `SizzleUnproved` and the proof skill are removed; under `proofs/` the
repository contains only the general library `Sizzle`.

## Verified

Everything was run natively on Windows from this state, after the change from LeanCIL to Sizzle's own
CIL model ([ADR-04](adr/ADR-04-own-cil-model.md)), unless a row says otherwise.

| What | Result |
|---|---|
| Unit tests | 828 of 828 passed (553 + 212 + 47, and 16 for `samples/Payments`) |
| End-to-end tests with the real Lean | 135 of 135 passed in one run. After it only `sizzle doctor` and the renewal of an old Lean package were changed; the 14 tests of `init`, `doctor` and the invalid path were run again |
| Coverage of both together | 97.4 % lines (4364/4479), 93.6 % branches (3860/4122), measured by `eng/coverage/run.sh` as a whole in a copy, before the same change |
| Self-tests of the CIL model (`proofs/Sizzle/Cil/Examples.lean`) | checked by `lake build Sizzle` |
| Conformance of the CIL model (`proofs/Sizzle/Cil/Conformance.lean`) | 1732 of 1732 cases agree between model and .NET runtime (1576 from the runtime's IL tests, 156 own); eight deliberately wrong models were all noticed (2026-12-22, not in the repository) |
| Whole programs in the CIL model (`ConformanceRuns.lean`) | 160 valid programs: 1280 of 1280 runs agree between model, independent interpreter and .NET runtime (10.0.16 and 11.0.0). 240 damaged programs: 960 of 960 runs agree between model and interpreter; 71 of these programs are still valid code, and their runs agree with the runtime as well. 80 of 80 bodies outside the profile are refused by both decoders |
| Every path is valid code ([ADR-08](adr/ADR-08-valid-paths.md)) | Lean, C# and the generator script agree on all 400 programs; `valid_never_stuck` is proven; a DLL with one changed byte on a path the precondition excludes is `SIZ1101` and not proven (end-to-end test). 21 changes to `Paths.lean` and the obligation, one at a time in copies, were all noticed (2026-12-22, not in the repository) |
| Laws of the CIL model (`ConformanceLaws.lean`) | checked by `lake build Sizzle.Cil.Conformance`: arithmetic, overflow, comparison, refusals and header for all values or all bytes, and rules that must not be provable. 55 changes were put into copies of `Semantics.lean` and `Decode.lean` one at a time: one changes nothing (a condition stated twice), the other 54 were all noticed; the self-tests before these files noticed 36 of them (2026-12-22, not in the repository) |
| `samples/Invoice/Acceptance/run.sh` | passed: `Outstanding`, `ApplyDiscount`, `Gross` proven; the broken variants I01 to I03 are refuted with named inputs |
| `samples/Filing/Acceptance/run.sh` | passed: `Decide` proven; the broken variants M1 to M6 are refuted with input, actual and expected value |
| `dotnet build` with properties on the command line | end-to-end tests with the files of `Sizzle.Sdk`: a symbol, a conditional source file and checked arithmetic apply to the contract as to the DLL; both return values with and without the symbol |
| `samples/Starter` | 4 of 4 methods proven |
| `samples/Examples` | 10 of 10 methods proven |
| `samples/Objects` | 30 of 30 methods proven |
| `samples/Enums` | 6 of 6 methods proven |
| `samples/Payments` | 3 of 3 methods proven. The list code around them (`PaymentAllocator`) is not proven but tested: 16 of 16 tests in `tests/Payments` passed, and seven defects put into the list code one at a time were all noticed (not in the repository). These tests are not part of the coverage measurement, which covers product code |
| `samples/Native` (examples from package 2.1) | 5 of 5 methods proven |
| `samples/Refuted/Acceptance/run.sh` | passed: the six samples (Starter, Examples, Objects, Enums, Payments, Native) are proven, and with one defect in each method (`#if REFUTED`) 58 of 58 methods are refuted. Every method, its source line and its inputs are compared with `expected.tsv`. The parts were run separately in a copy. Without the lines for Payments in `expected.tsv` the script failed |
| `sizzle accept` on `samples/Starter` | release yes: two fresh runs, 4 of 4 each, same statements, with a newly approved required set of schema 2 (in a copy) |
| Old Lean package of a project (library from before ADR-08) | renewed by the Release build with the new SDK package, without a command by the user; afterwards the rules of Starter, Native and Examples are proven |
| `eng/release/pack.sh` | the first pack of a copy without `artifacts` contains all 31 required files of `Sizzle.Build` and of `Sizzle.Sdk` |
| Project from the template (`dotnet new sizzle`) | 1 of 1 method proven against the packed SDK with an empty package cache; the whole build including the Lean library took 20 seconds. The template files were copied; `dotnet new` itself was run with an earlier state |
| The packages used as a user does (`eng/release/try.ps1`), before this state | passed on Windows with the SDK 11, without Lean, package cache or template on hand: `dotnet add package Sizzle.Build` to a new class library and `dotnet new sizzle`; both projects proven, and with one defect both refuted (`SIZ2001`, inputs total = 0, paid = 1). The packages came from `eng/release/pack.sh`, Lean from the pinned archive as a file (`-LeanArchive`) |
| The same with the packages of this state | passed, with a copy of `try.ps1` that uses the Lean installed by elan instead of fetching it. Afterwards `sizzle doctor`, `approve`, `accept` and `check --delivered` as in [quickstart.md](quickstart.md) passed, and a foreign DLL as `--delivered` was rejected |
| Lean fetched by the build, before this state | passed on Windows: a class library and a web project built at the same time without Lean; one build downloaded, checked and unpacked it, the other waited. Download, unpacking, library and proof took 71 seconds on one machine |
| The compilation container `eng/docker/Dockerfile.build` | built from `adfbf6e`, before Lean was fetched in the build, with Docker on Windows (2026-12-22): Starter 4 of 4 proven while building, and Invoice 3 of 3 with the finished image, run as root. Not run as the unprivileged user of the image with a mounted project |
| Rules from source generators | end-to-end tests: such a rule is proven or refuted at its line in the generated file; compiler inputs without the generated file are rejected (`SIZ4019`) |
| Reference model `reference/check_workflow.py --check` | passed (10 states, 60 transitions, 6 of 6 broken variants) |
| SAST with Semgrep 1.190.0, community rules (`.github/workflows/semgrep.yml`) | no open finding in 323 files; seven findings are excepted at the line with rule id and reason. The commands were run locally with the image of the workflow; a finding of the lowest severity, an exception without rule id and an empty scan were each rejected |
| SCA with Trivy 0.77.0 (`.github/workflows/trivy.yml`) | no finding in the NuGet packages of the 18 projects, transitive packages included, before `samples/Payments` was added. Run locally as above; a package with a finding of severity LOW and an empty report were each rejected. Not covered: the .NET SDK, Lean and the container images |
| VS Code | a disallowed call in the contract is marked red in the editor; the build task was not triggered |

## State against the 15 acceptance criteria

| No. | Criterion | State |
|---|---|---|
| 1 | New project | partial: `dotnet new sizzle -n Name` or `dotnet add package Sizzle.Build`, then a Release build (both run). The .NET SDK 11 is a precondition; Lean comes with the first build. Nothing is published yet, on nuget.org or on GitHub |
| 2 | Existing project | verified: a new `[Verify]` method is found and proven without registration |
| 3 | Wrong version | verified: `SIZ2001` at the `return` line with named inputs, actual value, expected value and the violated postcondition with its location |
| 4 | Correction | verified: after the correction the next build proves; old evidence is removed automatically |
| 5 | Wrong type | not verified |
| 6 | Disallowed call | verified: `SIZ1002` at line and column in the build and as a red marker in the VS Code editor |
| 7 | Contradictory rules | partial: `SIZ1003` when none of the tried inputs satisfies the precondition (search, no proof of unsatisfiability) |
| 8 | Timeout | observed once: a build of `samples/Starter` hit the 900 s limit while Lean rebuilt its library and reported `SIZ3001 ... is not proven. Timeout after 900 s`, without a counterexample; the next build proved all rules. Not triggered deliberately, and not tested: no test runs into a time budget (AGENTS.md, section 7), so stopping a process after its budget, `SIZ3001` for a used-up budget and the time budget of the probe process are untested. How a recorded timeout is evaluated from evidence is tested |
| 9 | Missing verifier | verified by an end-to-end test (`SIZ4001`) |
| 10 | Removed required rule | verified: `SIZ4003` as soon as a rule from `sizzle.required.json` is no longer marked, `SIZ4004` as soon as its contract is another one than the approved (schema 2 of the file). `samples/Starter` has schema 2 with the digest of the contract for each of its four rules, so presence and contracts are protected. A file in the old schema 1 is still read; it protects only the presence, and the run says so. The file is in the project; there is no release authority independent of it |
| 11 | Swapped DLL | verified on `samples/Starter`: `sizzle check --delivered` with a different DLL rejects every rule with `SIZ4002` (run before the translation; also covered by an end-to-end test) |
| 12 | Runtime | verified by test: the DLL contains neither Spec calls nor attributes and does not reference `Sizzle.Contracts` |
| 13 | Missing evidence | verified on `samples/Starter`: after deleting one `evidence.json` the next Release build proves again and writes it anew (run before the translation) |
| 14 | Double dispatch | verified: `SIZ2001` with `Event sequence: start in state 0, ApproveB -> state 2, Send -> state 6, then Send: returns 22.` Every single transition is proven, not a theorem about whole sequences |
| 15 | Offline build | not verified |

Further points from package 2.1:

- **Two separate fresh runs:** `sizzle accept`; run on `samples/Starter` (twice 4 of 4, same statements). Not run as a pair for the ten pilot rules I01 to I03 and F01 to F07.
- **Result schema 3:** `result.json` carries `proofSource`, `strategy`, `strategySha256`, `applicationProofFiles`, `openGoals`, `kernelChecked`, `goalMatched`, `freshProof`. Not validated by machine against `spec/result.schema.json` from the package; in Sizzle the rule identifiers are derived from the method (for example `OUTSTAND` and eight hexadecimal digits of the hash over type, name and parameters), not `I01`.
- **Filing:** Sizzle proves the seven postconditions for each of the 72 pairs of state and action. The Lean domain model with trace theorems and the refinement theorem of the earlier version were dropped together with the handwritten proofs; the induction lemma over event lists required in the package does not exist.
- **Three unknown variants by a second person:** not carried out.

## Not implemented

| Package | Content | Reason |
|---|---|---|
| LS-41, LS-43, LS-44 (G09) | Adapter with database and outbox, failure and concurrency tests | deliberately omitted, see [assumptions.md](assumptions.md) |
| G10 package consumers | `samples/Consumers/`, `tests/ConsumerSmoke/`, `pack/compatibility/` | partial: `eng/release/try.ps1` installs `Sizzle.Build` and `Sizzle.Templates` and builds two projects with them |
| G10 measurements | `eng/bench/`, runtime budgets | open; observed: about one minute for ten rules with the Lean library already built |
| G11 operations | Runbook, rollback test, restoring the toolchain state from an archive | open |
| G12 release | Signed packages, release decision, `eng/release/` | partial: `eng/release/` builds the packages, checks their content and tries them; signing and the release decision are open. What is missing for a candidate is in [release-evidence.md](release-evidence.md) |
| Manifest schema | `spec/manifest-v1.schema.json` | open; the formats are defined only in code |
| G01 leftovers | Negative variant of the Add example, `tests/fixtures/Add/` | open |

## Needs people

- Business release of the rules at the methods (assumption A9).
- Repeated check by a second, independent person (LS-52).
- Trial of the instructions by a second team without prior knowledge.
- Decision whether the restriction to .NET 11 ([ADR-02](adr/ADR-02-cil-binding.md)) is acceptable for real
  product code.

## Never run so far

- The workflow `.github/workflows/verify.yml` with `samples/Payments`, with the check that every test project
  ran (`eng/ci/check_tests.py`) and as a part of `release.yml`. Without these three it passed on GitHub for
  `adfbf6e`, the acceptance scripts in the image `eng/docker/Dockerfile.verifier` included.
- `dotnet build` with the package on Linux. Only its parts were run there, in a container with the .NET SDK 10:
  `sizzle setup` downloaded, checked and unpacked Lean, and `sizzle init` built the library with it.
- The time limits of the download (no connection, no data) are not tested, as section 7 of `AGENTS.md` demands.
- The workflow `.github/workflows/release.yml` with this state, including its job that installs and uses the packages
  on a fresh Windows machine and its precondition `verify` before a draft is created. An earlier version ran once for the tag `v0.1.0-pilot.1`; that draft release
  still contains the version with LeanCIL.
- The workflow `.github/workflows/publish.yml`, which puts the packages of a published release on nuget.org, and
  the restore of the packages from there.
- The workflows `semgrep.yml` and `trivy.yml` as a precondition in `release.yml`. On pull requests and on `main`
  they passed on GitHub.
