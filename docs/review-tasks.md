# Sizzle review and implementation tasks

Reviewed on 2026-12-21 at `a92a1a0` on `feat/pilot-g01-g12`. All tasks below are open.

**Release recommendation — block production use.** The release evaluator accepted a missing proof and a proof for a different method in controlled tests. Fix the release decision first. A successful build, a passing test suite or a working sample alone cannot establish that the intended contract was proved.

## Work order

| Order | Work | Prerequisite | Exit condition |
|---|---|---|---|
| 1 | P0-01, P0-02, F11, F12 | None | Missing, substituted, inconsistent and untrusted evidence blocks release |
| 2 | P0-03, F06–F09 | None | The bound rules match the actual C# compilation, including symbols, types and locations |
| 3 | P0-04, P0-05 | 1 and 2 | A release requires the complete approved contracts on the delivered DLL |
| 4 | F10, F13–F15 and the release checklist | Start regression tests with each fix | A clean checkout demonstrates the claims with the pinned prover |
| 5 | DX-01–DX-04, AI-01–AI-03 | Use the corrected contracts and decision model | A developer and an agent can repair a defect without weakening a rule |
| 6 | LANG-01–LANG-04 | Separate design decisions per feature | Each new capability has defined semantics, positive proofs and negative tests |

P0 items block release. F06–F15 retain the review IDs. F11 and F12 also block release because they affect trust and the final verdict. DX, AI and LANG are proposed product work. They are separate from the fixes required to substantiate today's claims.

For each item, add the failing regression first. Record the fixing commit, test names and run evidence before ticking the boxes. Follow [AGENTS.md](../AGENTS.md) and [ADR-03](adr/ADR-03-release.md). Keep the release evaluator pure and the CLI as the composition root.

## Release blockers

### P0-01 — A missing proof can yield Proven

**Reproduced in the evaluator.** With the verifier and raw report absent, an incomplete failure object deserialized to the default enum value `Proven`. The output was `Released=True`, exit 0, level `None`. Removing only the raw report correctly produced `SIZ4018`.

[ReleaseEvaluator.cs](../src/Sizzle.Evidence/ReleaseEvaluator.cs) lines 136–139, 218–224 and 339–363 · [Evidence.cs](../src/Sizzle.Evidence/Evidence.cs) · [Model.cs](../src/Sizzle.Evidence/Model.cs)

- [ ] Require valid status, code and message on every failure. Reject missing, null, unknown, numeric and success statuses in a failure object. Preserve compatibility intentionally when changing serialized enums.
- [ ] Restrict the failure path to valid non-success outcomes. Require concrete inputs for a refutation. Prevent any result below its required evidence level from authorizing release.
- [ ] Add cases to [EvaluatorTests.cs](../tests/Sizzle.Tests/EvaluatorTests.cs) and [CheckTests.cs](../tests/Sizzle.E2E.Tests/CheckTests.cs) for incomplete failure data, contradictory success and failure, missing report alone, valid open evidence and valid success.

**Accept when** malformed evidence gives `SIZ4007`, a missing required report without a valid recorded failure gives `SIZ4018`, both exit 4, and no failure produces `Proven`. A valid recorded open outcome stays open.

### P0-02 — Evidence for another method in the same DLL passes

**Reproduced in the evaluator.** Pairing the AddFee job with the genuine Capped report, its corresponding report hash, verifier fields and theorem name yielded `Released=True` and `GoalMatched=True`. A separate case with missing proof provenance also passed. The original reports were left intact. This tested the decision used by `check`, not a new two-run `accept` execution.

[ReleaseEvaluator.cs](../src/Sizzle.Evidence/ReleaseEvaluator.cs) lines 193–202, 246–285 and 307–335 · [LeanEmitter.cs](../src/Sizzle.Frontend/Emit/LeanEmitter.cs) · [LeanCilClient.cs](../src/Sizzle.Backend.LeanCil/LeanCilClient.cs)

- [ ] Derive the expected entry signature, theorem name, contract digest, generated source digest and required statement from the current bound rule and approved inputs. Pass these expectations into the evaluator independently of the submitted job.
- [ ] Compare the decoded entry, DLL hash, theorem, statement, binding facts and axioms against expectations. Validate consistency with the normalized evidence. A matching theorem name alone cannot establish the definition of its contract.
- [ ] Require generated proof provenance, strategy identity and zero application proof files for automated rules. Derive `GoalMatched`, `KernelReplayed` and `OpenGoals` only from facts supported by the pinned verifier. Unavailable mandatory facts block release.
- [ ] Document what binds a stored report to a trusted run. A mutable report and a hash stored beside it cannot authenticate their producer. Keep offline `check` within its documented trust boundary and require fresh trusted verification for release.
- [ ] Test cross-method substitution with **two real reports from one DLL**, a different statement with the same name, a substituted generated source, missing provenance, inconsistent tool exit and report, and an untouched control.

**Accept when** a different required theorem produces `SIZ4012`, a different DLL produces `SIZ4002`, altered evidence produces `SIZ4017` and each rejected case has exit 4 and `released=false`. Both original unmodified jobs must pass independently.

### P0-03 — The verifier can bind a different build configuration

**Reproduced in an SDK project.** The second MSBuild invocation reconstructed the project without the outer build's `DefineConstants`. With `STRICT`, the generated IR still required 0. Returning 1 produced `SIZ2001` at the inactive branch. A false positive was not established.

[ContractProject.cs](../src/Sizzle.Cli/Pipeline/ContractProject.cs) lines 75–139 · [Sizzle.Build.targets](../pack/Sizzle.Build/build/Sizzle.Build.targets) · [CodeCatalog.cs](../src/Sizzle.Cli/Pipeline/CodeCatalog.cs)

```csharp
using Sizzle;

public static class Delivery
{
    [Verify]
    public static long Value(long x)
    {
#if STRICT
        Spec.Ensures((long r) => r == 1L);
#else
        Spec.Ensures((long r) => r == 0L);
#endif
        return 1L;
    }
}
```

- [ ] Capture the actual compiler inputs and bound contracts in the producing build. Include conditional symbols, source-generator output, references, checked arithmetic, language version, configuration and target framework. Bind that snapshot to the output DLL.
- [ ] Remove the second restore/build from verification of an existing build. Ensure `check --delivered` cannot overwrite the supplied artifact. Fail if the exact snapshot is unavailable or mismatched.
- [ ] Build the example with and without `-p:DefineConstants=STRICT`, then reverse the return value. Assert all four verdicts, the IR, active clause location and DLL identity. Test conditional source inclusion and a generated method as well.

**Accept when** each configuration proves only its matching implementation. The opposite implementation is refuted at the active source location with a concrete input. Checking an existing delivery leaves its bytes unchanged.

### P0-04 — Release verification can be disabled

**Reproduced for the public property.** Returning 0 unconditionally in the template produced `SIZ2001` for `total=1, paid=0`. The same Release build with `-p:SizzleVerifyOnBuild=false` succeeded without evidence. The `SIZZLE_INNER` guard is a second skip condition identified by inspection.

[Sizzle.Build.props](../pack/Sizzle.Build/build/Sizzle.Build.props) · [Sizzle.Build.targets](../pack/Sizzle.Build/build/Sizzle.Build.targets) lines 57–66 · [Sdk.props](../pack/Sizzle.Sdk/Sdk/Sdk.props) · [verify.yml](../.github/workflows/verify.yml) · [release.yml](../.github/workflows/release.yml)

- [ ] Make verification mandatory for supported Release builds of Sizzle SDK projects. Remove the externally controllable recursion guard once P0-03 eliminates the nested build. Define explicit behavior for the standalone build package and multi-target projects.
- [ ] In trusted CI, independently require the expected verified profile, complete rule set and evidence for the exact artifact to publish. Bind the release to the tested commit and prevent stale outputs from satisfying the gate.
- [ ] Test the broken template with defaults, the disable property, the inner-build environment flag, a different target profile, a missing verifier and a stale success from a previous build.

**Accept when** no skipped path can authorize a verified release. Debug and unsupported targets are clearly identified as unverified. A valid Release build still works with the documented command.

### P0-05 — Approval protects method presence but misses contract changes

**Partly reproduced.** The generated approval contained ID, signature and title. Removing the exact amount condition while retaining non-negativity passed the approved-set comparison and reached the verifier. A final positive proof was not obtained. Inspection also found that a missing explicit `--required` path is ignored and existing entries are matched only by ID.

[VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 91–107 and 260–276 · [IrJsonWriter.cs](../src/Sizzle.Frontend/Ir/IrJsonWriter.cs) · [assumptions.md](assumptions.md) A9–A10

- [ ] Version the approval schema. Bind assembly, canonical signature, profile, required level, contract IR digest and all relevant transition semantics. Validate schema, profile, uniqueness and completeness before comparison.
- [ ] Reject missing explicitly requested files, malformed or empty sets, removed rules, signature changes and unapproved contract changes. Require an explicit migration for old approvals after F06. Never silently regenerate approvals.
- [ ] Keep ordinary local development possible before first approval. Require a separately protected approved baseline for release. Separate the ability to propose changes from authority to approve them.
- [ ] Test weakened postconditions, strengthened preconditions, changed transition bounds, removed attributes, a missing file, an obsolete schema, implementation-only edits and formatting-only edits.

**Accept when** removing an approved rule yields `SIZ4003`, changing its bound contract yields `SIZ4004`, and an invalid required set yields `SIZ4019`. A repair preserving the approved contract needs no reapproval.

## Binding, diagnostics and evidence

### F06 — Same method names collide across types

**Reproduced.** Two classes declaring `Value(long)` both received `VALUE8E37`, causing `SIZ1008`. See [AttributeContracts.cs](../src/Sizzle.Frontend/Binding/AttributeContracts.cs) lines 219–233.

- [ ] Derive IDs from canonical assembly, namespace, containing types, method, parameter types and return type. Keep a readable prefix and sufficient digest length within the documented ID grammar. Detect remaining collisions explicitly.
- [ ] Test same names across types, namespaces and assemblies, overloads, nested types, parameter renames and source reordering. Regenerate affected baselines through the approval workflow.

**Accept when** distinct targets have distinct IDs, harmless reordering preserves them, and a genuine duplicate is diagnosed at both declarations.

### F07 — Explicit result type is discarded

**Reproduced.** A method returning `long` with `Spec.Ensures((int r) => r >= 0)` entered the catalog. See [AttributeContracts.cs](../src/Sizzle.Frontend/Binding/AttributeContracts.cs) lines 328–378.

- [ ] Compare the resolved original lambda parameter type with the method return type before rewriting. Validate every postcondition and use a stable documented diagnostic at the offending type.
- [ ] Test mismatched and matching `int`, `long` and `bool` declarations in the binder, analyzer and build. Include multiple postconditions.

**Accept when** the bad declaration never reaches proof generation and editor and build point to the same source span.

### F08 — Conditional clauses become unconditional contracts

**Reproduced.** An `if (x > 0) { Spec.Requires(x > 0L); }` clause appeared as a global precondition in the IR. See [AttributeContracts.cs](../src/Sizzle.Frontend/Binding/AttributeContracts.cs) lines 206–217 and 290–350.

- [ ] Permit clauses only as direct statements in the initial contract block. Reject calls inside branches, loops, nested functions and lambdas, and clauses after executable statements.
- [ ] Test all four clause kinds, comments and blank lines, valid consecutive clauses and misplaced clauses. Assert identical source positions across tools.

**Accept when** misplaced clauses are diagnosed before lowering and cannot silently narrow the input domain.

### F09 — Unmarked contracts are silently ignored

**Reproduced.** A valid marked method and an unmarked method containing a false `Spec.Ensures` yielded a one-rule catalog without a diagnostic. See [ContractAnalyzer.cs](../src/Sizzle.Analyzers/ContractAnalyzer.cs) and [AttributeContracts.cs](../src/Sizzle.Frontend/Binding/AttributeContracts.cs).

- [ ] Detect real Sizzle clause calls and orphaned transition attributes independently of marked-method discovery. Use resolved symbols to avoid matching unrelated APIs.
- [ ] Test mixed projects, a project with only orphaned clauses, ordinary unmarked code and unrelated methods named `Spec.Ensures`.

**Accept when** every orphaned Sizzle clause has an actionable source diagnostic and ordinary C# remains unaffected.

### F10 — Candidate enumeration misses obvious valid inputs

**Reproduced.** For four `long` parameters with `a >= 0L` and `return a`, [Prober.cs](../src/Sizzle.Cli/Pipeline/Prober.cs) exhausted 4,096 candidates with only two first arguments. There were 2,744 occurrences of `long.MinValue` and 1,352 of its successor.

- [ ] Prioritize representative tuples and vary every parameter before filling the remaining budget. Include bounds, zero, contract constants, neighbors, boolean combinations and targeted admissible witnesses.
- [ ] Test four and five parameters, reordered parameters, narrow valid ranges, contradictory conditions, overflow boundaries and the largest supported transition domain.

**Accept when** the example gets a concrete admissible witness. A failed search reports only that no tried input qualified. Search results can refute a rule or support the witness requirement and can never establish a universal proof.

### F11 — Proof policy starts from the wrong imports

**Code inspection.** [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) line 459 starts from catalog modules. [AutoHull](../src/Sizzle.Frontend/Emit/LeanEmitter.cs) imports the generated proof's actual dependencies, including `Sizzle.Tactics`.

- [ ] Derive reachable dependencies from the emitted proof and resolved module graph. Pin reviewed library contents independently of their directory names. Treat an unresolved dependency or unapproved library change as a blocking error.
- [ ] Test a forbidden construct in a reachable transitive dependency, an unrelated file, an added application proof, a changed reviewed library and a forbidden reported axiom.

**Accept when** the policy covers what the verifier actually loads. Source-policy violations yield `SIZ4011` and forbidden axioms yield `SIZ4008`. A source scan alone cannot establish the trustworthiness of a proof.

### F12 — Late errors can disagree with the release verdict

**Code inspection.** [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) line 656 appends problems after [ReleaseEvaluator.cs](../src/Sizzle.Evidence/ReleaseEvaluator.cs) has calculated the verdict.

- [ ] Classify blocking problems separately from informational notices. Pass all blocking issues into the pure decision before computing status, exit code and release. Invalidate stale success reports when input loading fails.
- [ ] Test valid evidence plus an unreadable extra job, a missing declared delivery, duplicate jobs, stale unrelated jobs, missing profiles and mixed outcomes. Check CLI, MSBuild, JSON, Markdown and SARIF together.

**Accept when** a blocking error cannot coexist with exit 0 or a positive release. Preserve CLI precedence `4 > 2 > 3 > 0` and document the separate process exit behavior of MSBuild.

## Test infrastructure and documentation

### F13 — Acceptance scripts can pass on a matching log fragment

**Code inspection.** [Invoice acceptance](../samples/Invoice/Acceptance/run.sh) and [Filing acceptance](../samples/Filing/Acceptance/run.sh) search for success or counterexample text without validating the complete outcome.

- [ ] Capture the build exit code and a fresh structured result for each variant separately. Assert the exact method, status, code, input values, actual result, clause and C# source location. Reject unrelated failures and stale reports.
- [ ] Include Starter, Examples and Native in [CI](../.github/workflows/verify.yml). Check every marked method and the full expected method inventory. Upload reports from the actual output paths.
- [ ] Add negative controls for the wrong failing method, a missing required method, an unrelated build failure and a stale success. Verify all Invoice I01–I03 and Filing M1–M6 variants with the pinned prover.

**Accept when** every unchanged sample proves completely and every broken variant fails for its intended reason. A missing prover or result fails the run.

### F14 — Missing source files can disappear from coverage

**Code inspection.** [summary.py](../eng/coverage/summary.py) measures only files present in collected reports and treats a zero denominator as fully covered.

- [ ] Compare the measured inventory with the actual handwritten production inputs. Document exclusions and distinguish files without executable lines from missing instrumentation. Detect absent projects, incomplete reports and unavailable branch data.
- [ ] Add fixtures with a missing production file, a missing report, no branch information, valid branchless code, overlapping reports and each threshold just below and exactly at 90%.

**Accept when** [run.sh](../eng/coverage/run.sh) fails on incomplete evidence or either missed threshold, and the summary names missing inputs. Record only measured coverage.

### F15 — Documentation and public interfaces disagree

**Code inspection.** Old contract-project examples remain in [Verify.cs](../src/Sizzle.Contracts/Verify.cs). [assumptions.md](assumptions.md) refers to a removed Filing proof. Build comments still mention warning behavior. [status.md](status.md) and release scripts need reconciliation.

- [ ] Inventory legacy commands, APIs, comments and links. Decide which legacy entry points need documented compatibility or explicit deprecation. Keep the ordinary C# method workflow primary.
- [ ] Align [README.md](../README.md), [README.de.md](../README.de.md), [quickstart.md](quickstart.md), [claims.md](claims.md), [soundness.md](soundness.md), [diagnostics.md](diagnostics.md), assumptions and status with tested behavior. Explicitly document current blockers until fixed.
- [ ] Remove the sleep-based cleanup in [FakeTool.cs](../tests/Sizzle.Tests/FakeTool.cs) and use deterministic resource disposal. Document untested elapsed-time behavior separately from evaluation of recorded timeout evidence.

**Accept when** documented commands run from their stated starting directory, local links resolve, and all guarantees and limitations match measured behavior.

## Developer experience

These are proposed interfaces. Do not advertise a command as available until the packaged version passes its consumer test.

### DX-01 — Make the first verified build reproducible

- [ ] Provide one documented installation path from a clean Windows machine and one from a clean Linux container. Make the CLI discoverable after setup. Until a release exists, give a runnable local-package path first.
- [ ] Teach `sizzle doctor` to discover the project and lock, check the selected SDK and pinned tools, and diagnose missing or unwritable workspaces, caches and temporary directories. Show the failing operation and a corrective action.
- [ ] Exercise package installation, `dotnet new sizzle -n MyProject`, changing into the created directory and `dotnet build -c Release` outside the repository. Repeat after provisioning with network access disabled. Keep missing dependencies fatal.

**Accept when** a new developer proves the template, introduces the zero-return defect, sees a named counterexample and proves the corrected version using only the quickstart. Record clean and offline results separately.

### DX-02 — Make the CLI discoverable

**Reproduced.** `sizzle verify --help` demanded a value for `--help`. The short `approve` example in CLI help failed because `--lock` was missing. See [Program.cs](../src/Sizzle.Cli/Program.cs).

- [ ] Support help for every command with working examples, supported flags and exit meanings. Validate unknown, repeated and missing arguments, malformed numbers and invalid paths through stable diagnostics.
- [ ] Resolve a unique project, SDK lock, profile and output directory from the working directory. When ambiguous, list candidates and require an explicit selection. Keep explicit overrides for CI.
- [ ] Design safe onboarding for existing projects. Preview edits, preserve existing SDK and NuGet settings and report unsupported project types. Avoid changing the existing meaning of `init` without a migration plan.

**Accept when** help exits 0 without building or modifying files, every documented example is covered by a CLI test, and basic usage requires no knowledge of the Lean directory layout.

### DX-03 — Give developers and agents the same diagnostic

**Reproduced.** The template's MSBuild error named inputs and both source locations. JSON and SARIF lost context. See [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 687–716, [SourceTrace.cs](../src/Sizzle.Frontend/Emit/SourceTrace.cs) and [Reports.cs](../src/Sizzle.Reporting/Reports.cs).

- [ ] Enrich a shared diagnostic before rendering. Include method, file, line, column, named inputs, actual result or exception, violated clause and its location, and the expected value only when unambiguous. Include workflow steps only when established.
- [ ] For an open proof, identify the unsupported expression or blocker, explain what remains unproved and suggest a supported implementation change. Keep technical logs and generated names behind explicit detail output.
- [ ] Version and validate structured output. Render the same facts in console, MSBuild, JSON, Markdown and SARIF. Separate internal IDs from user-facing method names. Test long paths, spaces, Unicode and missing optional information.

**Accept when** an editor can navigate to the correct C# span, an agent can consume the result without parsing prose, and an unknown outcome never invents an expected value or counterexample.

### DX-04 — Shorten the edit and verification cycle

- [ ] Allow selection by qualified method name, including overload disambiguation. Explain the active contract, approved changes and open obligations. Evaluate interactive commands such as `sizzle explain`, `sizzle diff` and `sizzle watch`.
- [ ] Keep a focused run isolated from complete release results. Reject unknown selectors. Prevent `accept` from using a filter, a previous run's unselected jobs or mixed run IDs to satisfy either fresh pass.
- [ ] Provide tested VS Code and Visual Studio navigation for supported diagnostics. Exercise cancellation with an already cancelled token and ensure the last complete verdict cannot be mistaken for the current edit.

**Accept when** a single-method run reports only that scope, can never authorize release, and the next full build verifies every required rule.

## Coding agents

### AI-01 — Ship a short agent guide

- [ ] Package a consumer-facing guide with examples of supported C# patterns, preconditions, postconditions, transitions, common diagnostics and recovery. Keep repository-maintainer instructions separate.
- [ ] Describe the loop explicitly. Read the requirement, inspect the approved contract, edit implementation, run a focused check, inspect the structured outcome, then require a complete Release build. Stop and report a contract conflict or unsupported proof.
- [ ] Forbid autonomous approval, strengthening preconditions to exclude failing inputs, weakening postconditions, removing markers, editing generated output or disabling verification. Enforce these boundaries through P0-04 and P0-05.

**Accept when** an agent can fix an assigned defect using the packaged instructions, leaves the approved contract unchanged and reports an unresolved case accurately.

### AI-02 — Make the repair loop testable

- [ ] Design a machine-readable diagnostic schema using DX-03. Include the run scope, contract-change state and a safe next action. Distinguish invalid contract, refuted implementation, incomplete proof, unsupported construct and infrastructure failure.
- [ ] Offer a regression-test draft only for concrete counterexamples. Derive assertions from the approved requirement. Never use observed faulty output as the expected answer.
- [ ] Add end-to-end scenarios for a repairable defect, an altered requirement, an ambiguous expected value, an unsupported operation and missing infrastructure. Require a human decision for a changed requirement.

**Accept when** an agent repairs the approved example without modifying its contract, can reproduce the original failure, and cannot report success on a partial or blocked run.

### AI-03 — Evaluate optional MCP access

- [ ] First document the use case and architecture decision. Reuse existing CLI behavior and structured results. Keep approval and publication outside the agent interface.
- [ ] Evaluate narrowly scoped operations for method verification, contract explanation, diagnostic retrieval, counterexamples, contract diffs, supported features and verification status. Keep foreign assembly execution isolated.

**Accept when** any adopted interface produces the same verdict as the CLI, exposes no secrets and cannot grant approval. Defer the integration if the CLI already satisfies the use case.

## Language roadmap

These extensions require separate scope decisions. Start with a minimal supported subset for each. Check the pinned [toolchain](../eng/toolchain.lock.json), official C# and runtime specifications and LeanCIL support before making a claim. Call out changes to the trusted library or toolchain and rerun full acceptance. Keep unsupported cases open.

| ID | Proposed scope | First acceptance example |
|---|---|---|
| LANG-01 | Local variables, typed temporaries and verified calls | Refactor a discount into a helper. Prove the caller meets its preconditions and reject a broken helper or stale callee proof. |
| LANG-02 | Division, remainder, variable multiplication, decimal arithmetic and explicit rounding | Prove a bounded calculation. Exercise zero divisors, signed limits, overflow, decimal scale and midpoint cases with concrete counterexamples. |
| LANG-03 | Enums, records, structs, nullable values, arrays and collections | Prove a bounded operation with explicit null and index conditions. Refute a missing boundary check. |
| LANG-04 | Loops, composition, workflow sequences, then strings and dates where feasible | Prove an invariant across a sequence, including the initial state, and refute a broken transition. Keep single-step claims separate from sequence claims. |

- [ ] LANG-01 — Define call binding, dependency invalidation, precondition discharge and the treatment of unsupported calls. Cover locals before composing calls.
- [ ] LANG-02 — Split integer and decimal work. Define overflow, exceptions, conversions and rounding against official specifications before implementing a proof strategy.
- [ ] LANG-03 — Define value, identity, aliasing and bounds assumptions. Add one supported type family per change with analyzer and extraction tests.
- [ ] LANG-04 — Separate loop termination, invariant preservation and sequence induction. Scope string comparison, culture and date semantics independently. Never require users to supply Lean files.

## Release checklist

Apply the relevant checks to every change. Complete the entire checklist before declaring a release candidate verified.

- [ ] Record commit, tool versions, reviewed assumptions, target profile and delivered assembly hashes. Confirm the lock and proof library match the authorized versions.
- [ ] Run `dotnet build Sizzle.slnx -c Release` without warnings. Run all three unit projects offline, with no prover or container dependency.
- [ ] Cover each diagnostic and its neighboring valid case. Assert exact locations for analyzer and binding errors. Test boundary values and already cancelled tokens. Evaluate recorded timeout evidence without forcing elapsed-time failures.
- [ ] Execute all unchanged samples, all broken variants and the adversarial suite with the real pinned prover. Include each regression above. A missing verifier fails the run.
- [ ] Execute two independent fresh acceptance runs over the complete approved set. Compare rule inventories, statements, contract digests and DLL hashes. Check the exact delivered artifact.
- [ ] Run combined coverage with [eng/coverage/run.sh](../eng/coverage/run.sh). Enforce at least 90% line and 90% branch coverage on handwritten production code, including inventory validation.
- [ ] Verify package consumption outside this checkout, both online and offline after provisioning. Exercise the CI workflow on a clean runner. Retain reports and evidence with the run, never as hand-edited source.
- [ ] Update claims, assumptions, diagnostics, status and user instructions with measured results. Record remaining limitations and any checks that could not run.

## Review baseline and limitations

| Check at the reviewed commit | Observed result |
|---|---|
| Release solution build with existing restore assets | Passed with zero warnings and zero errors |
| Unit projects via direct MSTest runner | 404 component, 187 frontend and 47 Filing tests passed, 638 total. VSTest could not connect to its test host. |
| Template and broken implementation | Template created. The ordinary verified build refuted the defect with a named input. |
| Evaluator experiments | Used existing genuine reports and in-memory changes. No new proof was claimed for the altered inputs. |
| Fresh positive Lean proof | Not completed. Cache write access failed, a local library rebuild failed and the supplied library failed its identity or integrity check. |
| Examples delivery | Rebuilding the DLL changed its hash. The existing evidence was correctly rejected with `SIZ4002`. Regenerate evidence before reusing this sample. |
| Full acceptance, adversarial suite and coverage | Not completed in this review. No coverage percentage or release approval is established. |

### Design references

- [Anthropic Rattle agent guide](https://github.com/anthropics/rattle/blob/main/skills/rattle/SKILL.md) — focused development checks, explicit open goals and contract preservation.
- [Rattle example programs](https://github.com/anthropics/rattle/blob/main/rattle/tests/programs/README.md) — broken variants and neighboring valid changes.
- [Rattle trust model](https://github.com/anthropics/rattle/blob/main/rattle/docs/THREAT_MODEL.md) — explicit assumptions and limitations.
- [LeanCIL soundness boundary at the pinned revision](https://github.com/NethermindEth/LeanCIL/blob/c0e6d185186cccf398ba25e630d18fcc25e82624/docs/SOUNDNESS.md) — evidence and verification boundaries to check when implementing the fixes.
