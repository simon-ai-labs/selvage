# Production readiness review, 2026-12-22

**NO-GO for `adfbf6e`, version `0.1.0-pilot.1`.** `sizzle accept` deletes a foreign directory when it gets a
path as the profile, and three ways lead to a release statement that is not covered by a proof. All of them
were reproduced on the candidate. The corrections exist, uncommitted, and passed the same probes.

This is a technical recommendation. The release itself is decided by the release owner.

## Second assessment: the merged candidate

**Still NO-GO, but no longer because of the product.** On 2026-12-22 the pull request (by then `83a6b22`), the
corrections and the working tree were merged on the local branch `release/candidate-2`. All product defects
that were run again are closed. What blocks is the release itself: B7 and B8, and B6 until `release.yml` ran for a tag.

| Check on the merged state | Result |
|---|---|
| Release build of the solution | exit 0, 0 warnings |
| Unit tests | 809 of 809 (534 + 212 + 47 + 16) |
| End-to-end tests with real Lean | 134 of 134, in parts. First run 132 of 133: a test of the corrections expected an error for top-level statements, which `83a6b22` supports on purpose. It was replaced by one test for the support and one for the error path (`extern alias`) |
| Coverage | 97.4 % lines (4310/4427), 93.3 % branches (3771/4040) |
| Acceptance | six samples proven, 58 of 58 refuted; Invoice I01 to I03 and Filing M1 to M6 refuted; each compared by method, line and inputs |
| The 14 probes from outside | 0 defects (B1, B2, B4, B5, B9) |
| Parallel probe, 6 rounds of 3 projects (B10) | 0 wrong results |
| Packages from a clean copy, used by two new projects | proven, defect refuted; `doctor`, `approve`, `accept`, `check` passed. Lean was the installed one, not fetched |
| Semgrep 1.190.0, whole tree | 0 findings in 323 files |

| Finding | State on the merged branch |
|---|---|
| B1, B2, B4, B5, B9, B10 | closed, shown by the probes above |
| B3 | closed, shown by the end-to-end tests for source generators |
| B13 | the corrections are merged with their tests; no probe of its own |
| B6, B11 | closed in the workflows, not yet run on GitHub |
| B7, B8, B14 | open |
| B12 | open. `install.ps1` is gone, and both images install the Lean archive of the toolchain lock and compare its SHA-256; packages are still unsigned, and there is no SBOM. `SECURITY.md` is there (issue 524); its form works once the release owner turns on private reporting |

Not run on the merged state: GitHub Actions, Linux, the containers, the download of Lean by the build, Trivy.
Diagnostic codes: `SIZ4021` belongs to the package check of `83a6b22`; an unusable argument is `SIZ4022`, a missing
receipt `SIZ4023`. The sections below are the first assessment, of `adfbf6e`, and stay as they were.

## What was assessed

| | |
|---|---|
| Candidate | `adfbf6e05409716536d9bf96c650987aae8938d2`, tree `7da12390`, pull request [simon-ai-labs/sizzle#11](https://github.com/simon-ai-labs/sizzle/pull/11), open |
| Correction | branch `fix/code-review`, uncommitted on `a93c9d7`. It was being edited during the review, so two snapshots were taken: S1 at 10:40 (file digest `38f78e71`), S2 at 11:00 (`a1bafac0`) |
| Working tree | `ci/sast-sca` at `a93c9d7` with uncommitted changes: the content of the candidate, `samples/Payments`, and the changes of this review |
| Product | command-line tool and analyzer (.NET 10), MSBuild SDK, project template; proves Release builds for .NET 11 |
| Target | developer machines and CI, Windows x64 and Linux x64, delivered through GitHub releases and nuget.org |
| Environment | Windows 11, SDK 10.0.400 and 11.0.100, Lean 4.35.0; GitHub Actions on Ubuntu 24.04 |

Not given by the project: expected load, availability, latency, RTO and RPO. The tool keeps no persistent
data of its own, so RPO does not apply. A proposal for the return to the previous version is in
[test-strategy.md](test-strategy.md); it is not an agreed target.

The findings with an earlier ID come from `CODE_REVIEW.md` (not in the repository), which assessed `1d8cdc8`. They
were run again here, not taken over, unless the table says so.

## Criteria

All criteria that apply are mandatory for this release.

| Area | Candidate | Evidence |
|---|---|---|
| Business correctness | **FAILED** | 64 of 64 broken variants refuted and all samples proven in CI, but B2 and B3 report a broken method as proven |
| Runtime and configuration | **FAILED** | release build without warnings, package installs and proves; an invalid option value ends in a crash or in success (B2, B9) |
| Data integrity | **FAILED** | no database. For files: B1 deletes foreign ones |
| Interfaces and resilience | **FAILED** | altered evidence and a swapped delivery are rejected; B4, B5, and wrong results when run in parallel (B10) |
| Access and data protection | **NOT SHOWN** | no accounts and no tenants. Semgrep and Trivy without a finding on `adfbf6e`; .NET SDK, Lean and images are not scanned; no way to report a vulnerability (B12) |
| Load and resources | **NOT SHOWN** | no agreed profile. Largest project that was run: 58 methods; no durations or memory were measured |
| Observability and support | **NOT SHOWN** | defects are reported with code, line and inputs. Nobody is named for support, no runbook existed |
| Delivery and return | **FAILED** | the packages work, but B6, B7 and B8 |
| Restore | **NOT SHOWN** | no data to restore. Return to an earlier version was never tried (B8) |
| CI and release | **FAILED** | `main` requires `tests`, `proofs`, `sast`, `sca` without bypass; the release path did not (B6), and a run without tests passed (B11) |

## Findings

*Kind*: **D** confirmed defect, **T** gap in tests or CI, **E** missing evidence. Lines refer to `adfbf6e`.
Roles as in the strategy.

| ID | Severity, kind | Place | Expected and actual | Effect | Smallest step, done when | Role |
|---|---|---|---|---|---|---|
| B1 (CR-016) | **P0** D | `VerifyPipeline.cs:153` | An unknown profile is rejected before any change. `accept --profile <path>` deleted that directory with its content, then ended with 4 | Loss of the user's files by one wrong argument | Merge the correction; marker file survives, exit 4 | Author |
| B2 (P0-04) | **P1** D | `Program.cs:41`, `Sizzle.Build.targets` | No proof, no success. With `SizzleTimeoutSeconds=--help` the broken variant I01 built with exit 0 and "all rules of Invoice are proven", without `result.json` | False release | Merge the correction; the build fails without a fresh receipt | Author |
| B3 (P0-03) | **P1** D | `Sizzle.Build.targets`, `ContractProject.cs` | Every marked method is a required rule. A wrong method from a source generator was not seen, the build reported "all rules proven" | False release in projects with generators | Merge the correction; generated method refuted | Author |
| B4 (F12) | **P1** D | `VerifyPipeline.cs`, `DecideAsync` | Each declared DLL exists and belongs to a rule. A missing one and an unrelated one were both accepted with exit 0 | A delivery is confirmed with a file nobody checked | Merge the correction; SIZ4002 | Author |
| B5 (CR-017) | **P1** D | `Program.cs:297`, `ReleaseEvaluator.cs` | Evidence matches the lock. With SDK 11.0.999 in the lock, `doctor` and `check` ended with 0 | Old evidence stays valid after a change of the SDK | Merge the correction; SIZ4009 | Author |
| B6 | **P1** T | `release.yml` | Release files only from a proven commit. A tag on any commit led to a draft without the acceptance run; only a comment asked for it | Release from an unchecked commit | Closed in the working tree (job `verify`), done when it ran for a tag | Release owner |
| B7 | **P1** E | GitHub, `publish.yml` | A person approves the publication, which cannot be undone. The environment `nuget` does not exist, so GitHub would create it without protection. A draft `v0.1.0-pilot.1` from `59fcc47` exists with the same version and other bytes (SDK package `524de6d0` instead of `4e4952cd`) | Publishing the wrong draft puts old packages on nuget.org for good | Create the environment with a required reviewer, delete the old draft, use a new version number | Release owner |
| B8 | **P1** E | operation | Return to a working version is rehearsed. There is no earlier published version and no rehearsal | A bad version stays in use | Prove a project with version n+1, return to n, prove again; keep the log | Release owner |
| B9 (P0-05, DX-02) | P2 D | `ApprovedContracts.cs`, `Program.cs:119` | An empty approval is SIZ4019; it was accepted with exit 0. `--timeout abc` is a usage error; it ended in an unhandled exception | Approval without effect; no usable message | Merge the correction | Author |
| B10 (U3) | P2 D | `VerifyPipeline.cs:606-613` | Parallel runs judge their own proof. Two projects with a method of the same signature and one shared proof directory: in 6 of 6 rounds one correct project ended with an error. No false proof occurred | False alarm in solutions built in parallel | Merge the correction; add the case as an E2E test | Author |
| B11 | P2 T | `verify.yml`, `run.sh` | No tests found is a failure. `dotnet test` ends with 0 | A broken discovery would stay unnoticed | Closed in the working tree (`eng/ci/check_tests.py`), done when it ran on GitHub | Author |
| B12 | P2 E | repository | Public tool with a way to report vulnerabilities, signed packages, traceable origin. No `SECURITY.md`, private reporting is off, packages unsigned, no SBOM. `install.ps1` and both images run the elan installer from the branch `master`, unpinned | Users cannot verify the origin | Turn on private reporting and add `SECURITY.md`; decide on signing | Release owner |
| B13 (CR-018, F13, DX-01) | P2 D | see CODE_REVIEW.md | Not run again here | | Merge the correction | Author |
| B14 | P2 E | [assumptions.md](../assumptions.md), A2 and A9; LS-52 | The CIL model and the business rules are reviewed by a second person. Open | An error in the model makes proofs wrong without a sign | Name a reviewer, or state the risk in the release notes | Release owner |

## What was run

| Check | State | Result |
|---|---|---|
| [CI run 51021726206](https://github.com/simon-ai-labs/sizzle/actions/runs/51021726206) | candidate; the merge commit has the same tree | 464 + 212 + 47 unit tests passed. Acceptance: samples proven, 64 of 64 broken variants refuted (55 Refuted, 3 Invoice, 6 Filing). End-to-end 103 of 103. Coverage 97.4 % lines (4087/4196), 94.0 % branches (3506/3730) with the end-to-end tests |
| Release build of the solution | candidate, S1, S2, working tree | exit 0, 0 warnings each |
| Unit tests, local | candidate | 723 of 723 |
| Unit tests, local | S1, S2 | 779 of 779 each |
| Unit tests with `check_tests.py` | working tree | 739 of 739 (with 16 for Payments), check passed |
| End-to-end tests with real Lean | S1 | 122 of 125. Three failed: two expected the proof file in its old place, one an error about a compiler switch that was now accepted |
| End-to-end tests with real Lean | S2 | 127 of 127, `check_tests.py` passed over all four projects (906 tests) |
| 14 probes from outside (B1, B2, B4, B5, B9, controls) | candidate / S1 and S2 | 8 defects / 0 defects |
| Generator probe (B3) | candidate / S1 and S2 | "proven", exit 0 / refuted with `b = false` |
| Parallel probe, 6 rounds of 3 projects (B10) | candidate / S1 and S2 | 6 wrong results / 0 |
| `pack.sh` in a clean copy, project with an empty package cache | candidate | 34 files, tool included; template proven, defect refuted with total = 0, paid = 1 |
| Acceptance Payments and Refuted, Invoice, Filing | working tree | Payments proven, 58 of 58 refuted; Invoice proven, I01 to I03 refuted; Filing proven, M1 to M6 refuted |
| Build container `Dockerfile.build` | candidate | built, exit 0, Starter 4 of 4 proven during the build, 11.3 GB; Invoice 3 of 3 proven in the container (run as root) |
| Semgrep 1.190.0 | the changed pipeline files | 0 findings in 9 files |
| `dotnet test` with a filter that finds nothing | candidate | exit 0, which is B11 |

Discarded runs, for completeness:

- The first solution build in the shared checkout failed because another process held a file. Three copies built without an error.
- One build waited without end on the shared MSBuild server while other builds ran on the machine; repeated without the server.
- A first parallel probe was wrong: its variants shared one `obj` directory. Its results are not used.

Limits: durations were not compared, because other work ran on the machine. The coverage figures are those of the
candidate; the correction was not measured. Nothing was run against nuget.org, and no release was created.

## Are the tests effective?

- **Strong.** Each sample method has a variant with one defect that must be refuted by the real prover.
  Tampering tests start from real evidence and assert the code. The workflow has an independent Python model.
- **Weak.** 97.4 % line coverage did not show any of B1 to B5: the lines were run, but with the arguments
  they were written for. The defects lay between components, in MSBuild and in option values.
- **Counter-check for the new test gate.** Results of the real run pass. Without one project, with no
  test, with a skipped test and with an exception for a project that is gone, it fails (seven tests).

## Before and after this review

| | Before | After (working tree, uncommitted) |
|---|---|---|
| Draft release without a proof run | possible | blocked by the job `verify` |
| Test project without tests, or not run by a job | unnoticed | job fails |
| Tests in the job `tests` | 739 | 739, plus 7 for the gate |
| B1 to B5, B9, B10 | open | open here; corrected on `fix/code-review` |
| Parallel verification | unknown (U3) | confirmed as a defect |

Product code was not changed: it was not requested, and the corrections are being made on `fix/code-review`.

## Way to GO

1. Push `release/candidate-2` and merge it with all four required checks green. Closes B1 to B5, B9, B10 and B13.
2. Raise the version, delete the old draft, create the environment `nuget` with a required reviewer (B7).
3. Tag it. `release.yml` must run completely, `verify` and `try` included (B6, B11).
4. Rehearse the return to an earlier version with two locally packed versions (B8).
5. Assess the new commit against this table. Decide on B12 and B14 in writing: correct them, or name the
   accepted risk and who accepted it.
