# State of the pilot against the implementation plan

As of: 2026-12-22, branch `feat/enums`. This page names what is built and verified and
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
| Unit tests | 723 of 723 passed (464 + 212 + 47) |
| End-to-end tests with the real Lean | 103 of 103 passed |
| Coverage of both together | 97.4 % lines, 94.0 % branches |
| Self-tests of the CIL model (`proofs/Sizzle/Cil/Examples.lean`) | checked by `lake build Sizzle` |
| Conformance of the CIL model (`proofs/Sizzle/Cil/Conformance.lean`) | 1732 of 1732 cases agree between model and .NET runtime (1576 from the runtime's IL tests, 156 own); eight deliberately wrong models were all noticed (2026-12-22, not in the repository) |
| `samples/Invoice/Acceptance/run.sh` | passed: `Outstanding`, `ApplyDiscount`, `Gross` proven; the broken variants I01 to I03 are refuted with named inputs |
| `samples/Filing/Acceptance/run.sh` | passed: `Decide` proven; the broken variants M1 to M6 are refuted with input, actual and expected value |
| `dotnet build` with properties on the command line | end-to-end tests with the files of `Sizzle.Sdk`: a symbol, a conditional source file and checked arithmetic apply to the contract as to the DLL; both return values with and without the symbol |
| `samples/Starter` | 4 of 4 methods proven |
| `samples/Examples` | 10 of 10 methods proven |
| `samples/Objects` | 30 of 30 methods proven |
| `samples/Enums` | 6 of 6 methods proven |
| `samples/Payments` | 3 of 3 methods proven. The list code around them (`PaymentAllocator`) is not proven but tested: 16 of 16 tests in `tests/Payments` passed, and seven defects put into the list code one at a time were all noticed (not in the repository). These tests are not part of the coverage measurement, which covers product code |
| `samples/Native` (examples from package 2.1) | 5 of 5 methods proven |
| `samples/Refuted/Acceptance/run.sh` | passed: the six samples (Starter, Examples, Objects, Enums, Payments, Native) are proven, and with one defect in each method (`#if REFUTED`) 58 of 58 methods are refuted with inputs at the source line. The parts were run separately, the proofs in parallel in copies of the samples; when `samples/Payments` was added, only it and Refuted were run again. Before that, with one defect undone in a copy, the script failed (54 of 55) |
| `sizzle accept` on `samples/Starter` | release yes: two fresh runs, 4 of 4 each, same statements, with a newly approved required set of schema 2 (in a copy) |
| Project from the template (`dotnet new sizzle`) | 1 of 1 method proven against the packed SDK with an empty package cache; the whole build including the Lean library took 20 seconds. The template files were copied; `dotnet new` itself was run with an earlier state |
| The release packages used as a user does (`eng/release/try.ps1`) | passed on Windows in an empty profile directory: `install.ps1 -PackageSource` with the download of Lean and the SDK 11, `dotnet new sizzle`, the template proven, and with one defect refuted (`SIZ2001`, inputs total = 0, paid = 1). The packages came from `eng/release/pack.sh` in a clean clone. Run a second time over the existing setup it passed as well |
| The compilation container `eng/docker/Dockerfile.build` | built from `adfbf6e` with Docker on Windows (2026-12-22): Starter 4 of 4 proven while building, and Invoice 3 of 3 with the finished image, run as root. Not run as the unprivileged user of the image with a mounted project |
| Reference model `reference/check_workflow.py --check` | passed (10 states, 60 transitions, 6 of 6 broken variants) |
| SAST with Semgrep 1.190.0, community rules (`.github/workflows/semgrep.yml`) | no open finding in 305 files, before `samples/Payments` was added; seven findings are excepted at the line with rule id and reason. The commands were run locally with the image of the workflow; a finding of the lowest severity, an exception without rule id and an empty scan were each rejected |
| SCA with Trivy 0.77.0 (`.github/workflows/trivy.yml`) | no finding in the NuGet packages of the 18 projects, transitive packages included, before `samples/Payments` was added. Run locally as above; a package with a finding of severity LOW and an empty report were each rejected. Not covered: the .NET SDK, Lean and the container images |
| VS Code | a disallowed call in the contract is marked red in the editor; the build task was not triggered |

## State against the 15 acceptance criteria

| No. | Criterion | State |
|---|---|---|
| 1 | New project | partial: `dotnet new sizzle -n Name` creates the project (run). Lean and the SDK 11 still come from `eng/setup/install.ps1`. The SDK package comes from nuget.org with the first build, but nothing is published yet, there or on GitHub |
| 2 | Existing project | verified: a new `[Verify]` method is found and proven without registration |
| 3 | Wrong version | verified: `SIZ2001` at the `return` line with named inputs, actual value, expected value and the violated postcondition with its location |
| 4 | Correction | verified: after the correction the next build proves; old evidence is removed automatically |
| 5 | Wrong type | not verified |
| 6 | Disallowed call | verified: `SIZ1002` at line and column in the build and as a red marker in the VS Code editor |
| 7 | Contradictory rules | partial: `SIZ1003` when none of the tried inputs satisfies the precondition (search, no proof of unsatisfiability) |
| 8 | Timeout | observed once: a build of `samples/Starter` hit the 900 s limit while Lean rebuilt its library and reported `SIZ3001 ... is not proven. Timeout after 900 s`, without a counterexample; the next build proved all rules. Not triggered deliberately, and not tested: no test runs into a time budget (AGENTS.md, section 7), so stopping a process after its budget, `SIZ3001` for a used-up budget and the time budget of the probe process are untested. How a recorded timeout is evaluated from evidence is tested |
| 9 | Missing verifier | verified by an end-to-end test (`SIZ4001`) |
| 10 | Removed required rule | verified: `SIZ4003` as soon as a rule from `sizzle.required.json` is no longer marked, `SIZ4004` as soon as its contract is another one than the approved (schema 2 of the file; `samples/Starter` still has schema 1, which protects only the presence). The file is in the project; there is no release authority independent of it |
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
| G10 package consumers | `samples/Consumers/`, `tests/ConsumerSmoke/`, `pack/compatibility/` | partial: `eng/release/try.ps1` installs `Sizzle.Sdk` and `Sizzle.Templates` and builds a project with them; the package `Sizzle.Build` is built, but not installed and tried by any second project |
| G10 measurements | `eng/bench/`, runtime budgets | open; observed: about one minute for ten rules with the Lean library already built |
| G11 operations | Runbook, rollback test, restoring the toolchain state from an archive | open |
| G12 release | Signed packages, release decision, `eng/release/` | partial: `eng/release/` builds the packages and tries them; signing and the release decision are open |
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
- The download of the packages from a GitHub release by `eng/setup/install.ps1` (none is published). The rest of
  the script ran with local release files. A tampered package was rejected by the checksum, but in the version
  before LeanCIL was removed.
- The workflow `.github/workflows/release.yml` with this state, including its job that installs and uses the packages
  on a fresh Windows machine and its precondition `verify` before a draft is created. An earlier version ran once for the tag `v0.1.0-pilot.1`; that draft release
  still contains the version with LeanCIL.
- The workflow `.github/workflows/publish.yml`, which puts the packages of a published release on nuget.org, and
  the restore of `Sizzle.Sdk` from there.
- The workflows `semgrep.yml` and `trivy.yml` as a precondition in `release.yml`. On pull requests and on `main`
  they passed on GitHub.
- The data sheet `docs/datasheet` was not regenerated; it does not name `SIZ1012`, `SIZ1013` and `SIZ4020`,
  the approved contracts and the changes to `accept` and `check`.
