# State of the pilot against the implementation plan

As of: 2026-12-20, branch `feat/pilot-g01-g12`. This page names what is built and verified and
what is missing.

**Principle (package 2.1):** The rule is written in the method as `[Verify]` with `Spec` calls. Sizzle
generates every proof itself. Handwritten proofs, the attributes `[Rule]`/`[Requires]`/`[Ensures]`
with strings, the switch `SizzleUnproved` and the proof skill are removed; under `proofs/` the
repository contains only the general library `Sizzle`.

## Verified

Everything was run natively on Windows, with the package `Sizzle.Sdk` from this state.

| What | Result |
|---|---|
| Unit tests | 179 of 179 passed (113 + 29 + 37) |
| `samples/Invoice/Acceptance/run.sh` | passed: `Outstanding`, `ApplyDiscount`, `Gross` proven; the broken variants I01 to I03 are refuted with named inputs |
| `samples/Filing/Acceptance/run.sh` | passed: `Decide` proven; the broken variants M1 to M6 are refuted with input, actual and expected value |
| `samples/Starter` | 4 of 4 methods proven |
| `samples/Examples` | 10 of 10 methods proven |
| `samples/Native` (examples from package 2.1) | 5 of 5 methods proven |
| `sizzle accept` on `samples/Starter` | release yes: two fresh runs, 4 of 4 each, same statements |
| Reference model `reference/check_workflow.py --check` | passed (10 states, 60 transitions, 6 of 6 broken variants) |
| VS Code | a disallowed call in the contract is marked red in the editor; the build task was not triggered |

## State against the 15 acceptance criteria

| No. | Criterion | State |
|---|---|---|
| 1 | New project | partial: `dotnet new sizzle -n Name` creates the project (run). Lean, LeanCIL and the SDK 11 still come from `eng/setup/install.ps1`, and the SDK package needs a `nuget.config` as long as it is on no feed |
| 2 | Existing project | verified: a new `[Verify]` method is found and proven without registration |
| 3 | Wrong version | verified: `SIZ2001` at the `return` line with named inputs, actual value, expected value and the violated postcondition with its location |
| 4 | Correction | verified: after the correction the next build proves; old evidence is removed automatically |
| 5 | Wrong type | not verified |
| 6 | Disallowed call | verified: `SIZ1002` at line and column in the build and as a red marker in the VS Code editor |
| 7 | Contradictory rules | partial: `SIZ1003` when none of the tried inputs satisfies the precondition (search, no proof of unsatisfiability) |
| 8 | Timeout | present (`SIZ3001`, no counterexample), not triggered in this version |
| 9 | Missing verifier | present (`SIZ4001`), not triggered in this version |
| 10 | Removed required rule | verified: `SIZ4003` as soon as a rule from `sizzle.required.json` is no longer marked. The file is in the project; there is no release authority independent of it |
| 11 | Swapped DLL | present (`sizzle check --delivered`, `SIZ4002`, by unit test); not run on the built sample in this version |
| 12 | Runtime | verified by test: the DLL contains neither Spec calls nor attributes and does not reference `Sizzle.Contracts` |
| 13 | Missing evidence | present (every Release build verifies anew); deleting a piece of evidence was not run in this version |
| 14 | Double dispatch | verified: `SIZ2001` with `Event sequence: start in state 0, ApproveB -> state 2, Send -> state 6, then Send: returns 22.` Every single transition is proven, not a theorem about whole sequences |
| 15 | Offline build | not verified |

Further points from package 2.1:

- **Two separate fresh runs:** `sizzle accept`; run on `samples/Starter` (twice 4 of 4, same statements). Not run as a pair for the ten pilot rules I01 to I03 and F01 to F07.
- **Result schema 2:** `result.json` carries `proofSource`, `strategy`, `strategySha256`, `applicationProofFiles`, `openGoals`, `kernelReplayed`, `goalMatched`, `freshProof`. Not validated by machine against `spec/result.schema.json` from the package; in Sizzle the rule identifiers are derived from the method (for example `OUTSTANDINGE681`), not `I01`.
- **Filing:** Sizzle proves the seven postconditions for each of the 72 pairs of state and action. The Lean domain model with trace theorems and the refinement theorem of the earlier version were dropped together with the handwritten proofs; the induction lemma over event lists required in the package does not exist.
- **Three unknown variants by a second person:** not carried out.

## Not implemented

| Package | Content | Reason |
|---|---|---|
| LS-41, LS-43, LS-44 (G09) | Adapter with database and outbox, failure and concurrency tests | deliberately omitted, see [assumptions.md](assumptions.md) |
| G10 package consumers | `samples/Consumers/`, `tests/ConsumerSmoke/`, `pack/compatibility/` | open; the package `Sizzle.Build` is built, but not installed and tried by any second project |
| G10 measurements | `eng/bench/`, runtime budgets | open; observed: about one minute for ten rules with the Lean library already built |
| G11 operations | Runbook, rollback test, restoring the toolchain state from an archive | open |
| G12 release | Signed packages, release decision, `eng/release/` | open |
| Manifest schema | `spec/manifest-v1.schema.json` | open; the formats are defined only in code |
| G01 leftovers | Negative variant of the Add example, `tests/fixtures/Add/` | open |

## Needs people

- Business release of the rules at the methods (assumption A9).
- Repeated check by a second, independent person (LS-52).
- Trial of the instructions by a second team without prior knowledge.
- Decision whether the restriction to .NET 11 ([ADR-02](adr/ADR-02-cil-binding.md)) is acceptable for real
  product code.

## Never run so far

- The image `eng/docker/Dockerfile.verifier` and the workflow `.github/workflows/verify.yml`.
- `eng/setup/install.ps1` in the version in the repository. What was tried is a preliminary version of the
  same script on one machine; the steps are the same.
- The compilation container `eng/docker/Dockerfile.build` in this version; the earlier image was deleted.
