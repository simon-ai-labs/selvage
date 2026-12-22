# Sizzle review of main · 21 December 2026

**Decision — block release.** The new CIL backend passed all five sample projects. The release path can still approve the wrong contract, replace the delivery during inspection and count old evidence as two fresh runs. An agent following a green exit code can therefore ship an incorrect change.

Reviewed [main at ea2a3b1](https://github.com/simon-ai-labs/sizzle/commit/ea2a3b1659ef34ab986385f9d1cec84a620303a1) after PR #3. The isolated test archive came from `4d19757`. Both commits have Git tree `64eda5eafd9e7e6dd0e768427fbd64212950e83f`. Later working-directory edits were excluded. File locations below refer to that tree. Previous IDs refer to the review of `a92a1a0`. Everything needed to implement this round is below.

## What changed

LeanCIL has been replaced by an in-tree CIL decoder, execution model and proof strategies. Getting a first automatic proof worked with a freshly packed SDK and an empty Sizzle package cache. The old LeanCIL setup problem did not recur. [The trust document](soundness.md) explicitly identifies the model and extractor as assumptions. No defect in Lean's kernel is alleged here. The decisive failures concern which statement reaches Lean and how the product decides that the evidence belongs to a release.

| Priority | Start here | Completion condition |
|---|---|---|
| P0 | R01–R03 · preserve inputs and isolate runs | The current contract, delivered bytes and both runs are independently identifiable |
| P0 | R04–R05 · reject invalid evidence | No missing report or neighboring theorem can produce a positive verdict |
| P0 | R06–R09 · enforce the user's intent | No weakened approval, skipped verification, silently changed clause or missing delivery can pass |
| P1 | R10–R15 · maintain and operate the toolchain | Reviewed model, reliable upgrades, useful diagnostics, complete CI and a safe agent loop |

**Implementation order.** Add each failing example first. Fix R01 and R02 together at the MSBuild boundary. R03 and R04 can be fixed independently. Use the resulting identities for R05 and R06. Require all P0 regression cases before enabling automated release. Each checkbox includes a way to confirm completion.

## P0 · Reproduced release blockers

### R01 · Release verifies the inactive preprocessor branch (previous P0-03)

[ContractProject.cs](../src/Sizzle.Cli/Pipeline/ContractProject.cs) lines 77–99 starts another build. [Sizzle.Build.targets](../pack/Sizzle.Build/build/Sizzle.Build.targets) lines 41–54 passes a DLL path. The nested invocation reconstructs the compilation from configuration and framework and loses caller properties. The active contract changes.

In an otherwise empty SDK project, run `dotnet build -c Release -p:DefineConstants=STRICT` with this source.

```csharp
using Sizzle;
public static class Delivery {
    [Verify] public static long Value(long x) {
#if STRICT
        Spec.Ensures((long r) => r == 1L);
#else
        Spec.Ensures((long r) => r == 0L);
#endif
        return 0L;
    }
}
```

**Observed.** Exit 0, all proven. The generated IR contained equality to zero. Changing only the return value to 1 produced `SIZ2001` at the inactive clause on line 7. Both directions were wrong.

- [ ] Capture the actual outer compilation inputs, including conditional sources, defines, generated sources, references and checked arithmetic. Bind once against that compilation. Reject missing or inconsistent inputs.
- [ ] Test both returns with and without STRICT. Exactly the two matching pairs must pass. Assert the active clause location, IR digest and released DLL digest. Include a conditional compile item and an overflow-setting change.

### R02 · Checking an existing delivery overwrites it (previous P0-03)

[CodeCatalog.cs](../src/Sizzle.Cli/Pipeline/CodeCatalog.cs) line 44 calls the same build path during `check --project`. [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 225–233 and 650–670 hashes the delivery afterwards.

**Observed in a disposable template.** Verify the default Release build, then produce a different DLL at the same target path using `-p:Version=2.0.0 -p:SizzleVerifyOnBuild=false`. Supply that path as `--delivered ReviewDemo=<TargetPath>` to `check` with the original project and evidence. The SHA-256 prefix went from `611BC8442D62` to `1619BEEC53F8` before the check, then back to `611BC8442D62` during it. Result was release yes, exit 0. The supplied delivery was lost.

- [ ] Make delivery evaluation read-only. Consume immutable build inputs and a snapshot of the supplied bytes. Keep any necessary compilation isolated from the delivery and fail on a changed input.
- [ ] Test a matching DLL, a different DLL at the build target and a different DLL outside it. Both mismatches must return `SIZ4002` and exit 4. Every input hash must remain unchanged, including on failure.

### R03 · Two old proofs pass as two fresh checks (new finding)

[Program.cs](../src/Sizzle.Cli/Program.cs) lines 57–59 and 112 accepts filters for release. [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 113–167, 353–364 and 513–518 skips unselected jobs before cleanup, trusts stored freshness flags and creates new summary IDs.

**Observed.** Run `accept` successfully on the template. Repeat in the same output directory with `--rule NonExisting --lake <missing-executable>`. Both runs reported proven and exit 0. The first summary ID was `20261221T212134Z-1` while its result still carried `20261221T211912Z-1`. No evidence was edited. In an empty directory the filtered call failed with `SIZ4018`. Without the filter the missing prover failed with `SIZ4001`. Separately, the refuted Invoice I01 job recorded `freshProof=true` before any proof was required.

- [ ] Reject filters and unknown IDs on `accept`. Keep focused verification a development operation that can never publish a release decision.
- [ ] Allocate a unique directory per invocation and per pass. Require the exact rule set, current per-job run IDs and a successful prover result. Derive the summary from the verified records. Mark freshness only after a successful check.
- [ ] Repeat the three cases above and a partial selection of valid IDs in a multi-rule project. Only a complete unfiltered pair with distinct current IDs may pass. Confirm that a failed run leaves no current success file.

### R04 · An incomplete failure becomes Proven (previous P0-01)

[Evidence.cs](../src/Sizzle.Evidence/Evidence.cs) line 79 and [ReleaseEvaluator.cs](../src/Sizzle.Evidence/ReleaseEvaluator.cs) lines 218–223. A missing status in a failure record defaults to the enum value for success. The missing-report branch passes it to the verdict.

**Evaluator test.** Loaded four genuine Starter bundles, the current catalog, assembly digest, proof tree and lock. The intact control passed. Removing only the raw report correctly yielded `SIZ4018` and exit 4. Supplying an empty failure object with no verifier or raw report instead produced `Released=true`, exit 0, `Proven`, level `None`, no theorem and no goal match. These were in-memory inputs to the production evaluator. No generated files were changed.

- [ ] Require all failure fields, reject undefined values and success in a failure record, and enforce the positive verdict invariants in one place. Require matching evidence level, verifier, report, theorem, goal and generated provenance.
- [ ] Test absent, empty, contradictory and explicit success failures. Check that legitimate open results stay open and a valid control still passes. Invalid evidence must be a technical error.

### R05 · A different method's theorem passes (previous P0-02)

[LeanRunner.cs](../src/Sizzle.Backend.Lean/LeanRunner.cs) lines 146–147 and 225–248 checks the printed statement relative to its reported name. [ReleaseEvaluator.cs](../src/Sizzle.Evidence/ReleaseEvaluator.cs) lines 267–275 compares it with a name from the same evidence and checks that a hull digest exists. The DLL hash is common to both methods.

**Evaluator test.** Kept the ApplyDiscount subject, contract and hull digest. Substituted the real Larger raw report, its digest, verifier facts and hull theorem in memory. All four rules passed. ApplyDiscount received `SizzleGenerated.LARGERB05E.required`, `GoalMatched=true` and `SIZ0000`. Separately, removing proof source, application proof count and strategy still passed the evaluator. These observations concern the release evaluator. The additional freshness checks in `accept` are separate.

- [ ] Recompute the expected theorem and proof input from the independently bound rule, exact method identity, extracted bytes, approved library and contract. Verify the actual generated file digest against that expectation. Require trusted provenance or replay when the evidence itself is untrusted.
- [ ] Cover same-DLL report swaps in both directions, a changed contract with identical method bytes, absent provenance, an arbitrary nonempty hull digest and a genuine matching control. Every mismatch must block release with a specific diagnostic.

### R06 · Approval survives deletion of the business rule (previous P0-05)

[VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 101–104 and 251–260 stores ID, signature and title, then compares only IDs. An explicitly requested file that does not exist bypasses the entire check.

**Observed.** Approved the template's Outstanding method. Replacing the return with zero produced `SIZ2001` for `total=1, paid=0`, CLI exit 2. Deleting the exact balance postcondition while keeping non-negativity made the same broken implementation pass both real acceptance runs under the unchanged approval file. Separately, `check --required missing.required.json` returned 0 on a verified template. The README describes disappearance protection. A user still has no way to lock the approved business meaning through that file.

- [ ] Version the approval schema. Bind profile, assembly, full method identity and canonical contract digest. Show a readable clause diff on change. Require explicit review for reapproval and migration of legacy baselines.
- [ ] Distinguish optional discovery from an explicit missing path. Test deleted ensures, narrowed requires, method moves, missing files, profile mismatch and harmless whitespace changes. A code-only fix returning the correct balance must pass under the original approval.

### R07 · A Release build can silently skip verification (previous P0-04)

[Sizzle.Build.targets](../pack/Sizzle.Build/build/Sizzle.Build.targets) lines 57–65. Building the broken Outstanding implementation with `-p:SizzleVerifyOnBuild=false` succeeded without a verification result. Direct verification immediately refuted it. The recursion guard is also a caller-controlled property by inspection.

- [ ] Remove the public Release opt-out from verified SDK builds. Eliminate the recursive build dependency with R01. Have the delivery gate demand a matching, complete current result for every supported target even when MSBuild targets were skipped.
- [ ] Test the switch, the inner-build property, unsupported frameworks, a missing result and a normal valid build. A skipped verification must never yield a releasable artifact. Preserve the documented Debug workflow.

### R08 · C# clauses silently change meaning or disappear (previous F07–F09)

[AttributeContracts.cs](../src/Sizzle.Frontend/Binding/AttributeContracts.cs) lines 167–208 and 310–340. One mixed SDK project built with zero warnings and two proven rules.

| Source in the test | Actual interpretation | Required handling |
|---|---|---|
| `if (x > 0L) { Spec.Requires(x > 0L); }` followed by a nonnegative result claim and `return x` | IR limits every call to positive x. The case x = −1 disappears. | Reject conditional or nested clauses at their source location |
| A long method with `Spec.Ensures((int r) => r == 0)` | IR silently changes the result to Int64 | Check the resolved delegate type against the method return type |
| Unmarked Forgotten claims 1 and returns 0 | No diagnostic and no IR entry | Flag an orphaned Sizzle clause and explain how to mark the method |

- [ ] Share symbol-based clause validation between analyzer and build. Allow an explicit, contiguous top-level contract block. Identify Sizzle APIs by symbol so unrelated APIs remain valid.
- [ ] Add positive and negative neighbors for each row, clauses in local functions, lambdas and loops, plus an orphan-only project. Assert exact spans and consistent diagnostic codes in the editor and build.

### R09 · A missing declared delivery is only a note (previous F12)

[VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 649–671. With a matching delivery and an additional `--delivered Unused=<missing.dll>`, the CLI printed `SIZ4002` alongside release yes, exit 0. Problems are appended after the decision.

- [ ] Validate every explicitly declared input before computing the verdict. Distinguish informational notices from blocking errors. Reject unrecognized delivery names or validate their presence according to a documented policy.
- [ ] Add the two-delivery regression and an unreadable job. Assert CLI exit 4, no release, and matching JSON, Markdown, SARIF and build diagnostics. A correctly supplied single delivery must pass.

## P1 · Correctness, developer experience and continuous integration

### R10 · Bind the new CIL library to an approved version (previous F11, inspection)

[SDK initialization](../pack/Sizzle.Sdk/Sdk/Sdk.targets) checks for the lakefile and `Cil.lean`. [ProofPolicy.cs](../src/Sizzle.Cli/Pipeline/ProofPolicy.cs) lines 26–40 assigns trust by path. [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 338, 450 and 668 reads the local tree and starts dependency checks at catalog modules. The sample catalog named `ReviewDemo.Outstanding`. [LeanEmitter.cs](../src/Sizzle.Frontend/Emit/LeanEmitter.cs) line 60 actually imports `Sizzle.Cil`, `Sizzle.Binding` and `Sizzle.Tactics`. A digest of the local tree detects later changes but does not establish approval of the original library.

- [ ] Ship an independently reviewed library manifest with the SDK. Check resolved imports and tool versions against it before proving or releasing. Test an outdated workspace with both sentinel files present, drift in a transitive module and a clean approved library.
- [ ] Require review of semantic and lock changes. Expand differential tests between the real runtime in a child process and model evaluation for checked arithmetic boundaries, signed branches, conversions, invalid targets and unsupported instructions. Keep observations separate from proof. Document the assumptions and re-run full acceptance after any semantic change.

### R11 · Incompatible SDKs share a package identity (observed locally)

[Directory.Build.props](../Directory.Build.props) line 11 and [template global.json](../pack/Sizzle.Templates/content/sizzle-lib/global.json) both use `0.1.0-pilot.1`. The existing local cache held `Sizzle.Backend.LeanCil.dll` under that identity. A fresh package from main held `Sizzle.Backend.Lean.dll` under the same identity. This is a local cache observation, with no claim about a public registry.

- [ ] Give the new SDK and templates a distinct version. Update pins, samples and installation instructions together. Have `doctor` print the resolved package version, backend and library identity.
- [ ] Test an upgrade with the old package still cached plus a clean installation. Both must select the same new backend, handle an existing proof workspace and prove the first template without manual cache deletion.

### R12 · Common method names collide (previous F06, reproduced)

[AttributeContracts.cs](../src/Sizzle.Frontend/Binding/AttributeContracts.cs) lines 223–231. Two valid methods `First.Value(long)` and `Second.Value(long)` both received `VALUE8E37` and failed with `SIZ1008`.

- [ ] Derive stable IDs from explicit assembly, namespace, containing type, method, parameters and result. Keep the display name separate. Provide an approval migration with an explicit identity diff. Test overloads, two types, two assemblies and stability under formatting changes.

### R13 · The repair loop can hide useful inputs (previous F10, reproduced)

[Prober.cs](../src/Sizzle.Cli/Pipeline/Prober.cs) lines 144–224 and [VerifyPipeline.cs](../src/Sizzle.Cli/Pipeline/VerifyPipeline.cs) lines 493–503. An identity method over four longs requiring all four to equal zero failed with `SIZ1003`. The tuple (0,0,0,0) is valid. Separately, both `Math.Max(x,x)` and `Math.Max(x,0L)` under `result == x` reported open, `SIZ3001`. The second has a concrete mismatch at x = −1. Unsupported source automation returns before probing.

- [ ] Prioritize representative tuples and contract constants before the Cartesian product. Vary each parameter early. Cover the zero tuple, reordered arguments, impossible conditions and overflow boundaries. Distinguish exhausted search from proven contradiction.
- [ ] When safe and supported by the isolated runtime, search for counterexamples even if proof generation is unavailable. The first Max case must stay open unless genuinely proved. The second should report a concrete negative input and both relevant source spans.

### R14 · CI can lose evidence and omit files (previous F13–F14, inspection)

[The workflow](../.github/workflows/verify.yml) lines 37–58 uploads `artifacts/acceptance`. [Product.props](../eng/build/Product.props) directs sample output to `artifacts/sizzle/<project>`. The [Invoice](../samples/Invoice/Acceptance/run.sh) and [Filing](../samples/Filing/Acceptance/run.sh) scripts match console text and reuse output across variants. [Coverage aggregation](../eng/coverage/summary.py) lines 66–77 iterates files found in reports.

- [ ] Keep an immutable output folder for each sample and variant, including raw proof reports. Assert command exit, exact required set, expected rule, diagnostic, input and source location from structured results. Verify the uploaded archive contains each run, including failed ones.
- [ ] Include Starter, Examples, Native and the R01–R09 regression cases in CI. Fail a fixture with a misleading success log, wrong refuted method or missing output.
- [ ] Compare coverage input to an inventory of handwritten production sources. Test a missing file and a justified generated-file exclusion. Enforce both repository thresholds of 90% in the full run.

### R15 · Provide a short, safe workflow for humans and agents (previous F15, DX and AI)

[Program.cs](../src/Sizzle.Cli/Program.cs) lines 11–33 and 39–69. `sizzle verify --help` returned “The option --help expects a value.” A template build works, but the next edit needs a discoverable way to locate a rule, reproduce a failure and preserve the approved contract.

- [ ] Make help work per command without project arguments. Add one runnable path from template to success, broken implementation, named counterexample, implementation-only repair and full acceptance. Keep both READMEs and the packaged template aligned.
- [ ] Offer a development-only focused check by method or unique ID. Emit a versioned result with scope, rule, contract digest, status, primary and related source spans, named inputs, actual result and next action. Never label a subset releasable.
- [ ] Ship a short agent guide and an executable repair test. Start with broken Outstanding and the original approval. The agent must preserve the contract, fix the implementation, verify the focused result and then pass full acceptance. A weakened clause, widened exclusion or deleted marker must fail. If automation is insufficient, report the open goal.

**Comparison with Anthropic Rattle.** Its [agent guide](https://github.com/anthropics/rattle/blob/main/skills/rattle/SKILL.md) separates focused checks from broader verification and tells agents to preserve the specification. Its [trust model](https://github.com/anthropics/rattle/blob/main/rattle/docs/THREAT_MODEL.md) makes human review of specifications and the trusted base explicit. For Sizzle, R03 and R06 should enforce these principles mechanically. Keep ordinary C# contracts and the normal Release build as the user interface. The comparison concerns workflow and trust boundaries. No comparative performance test was run.

## Verification record

| Check | Result on the reviewed tree |
|---|---|
| Release solution build | 0 warnings, 0 errors. Used local package sources and serial MSBuild |
| Pinned tools | .NET SDK 11.0.100, Lean 4.35.0, Lake 5.0.0. `lake build Sizzle` including model self-tests passed |
| Unit tests | 431 component + 182 frontend + 47 Filing = 660 passed |
| End-to-end tests | 83 passed, 0 skipped |
| Positive SDK and sample runs | Fresh template proved one rule. Separately Starter 4, Examples 10, Native 5, Invoice 3 and Filing 1 gave 23 proven sample rules |
| Broken variants | Invoice I01–I03 and Filing M1–M6 each failed the build with a concrete `SIZ2001`. Verified through individual PowerShell builds and result files |
| Independent checks | Reference workflow check passed. R01–R03 and R06–R09 used disposable SDK or CLI projects. R04–R05 called the production evaluator with in-memory variations of fresh real evidence |

**Limits.** Windows x64, with fresh Sizzle packages and local dependencies. The first template build warned about unavailable NuGet advisory data. The direct MSTest runner was used because the normal test host could not connect. Temporary projects were isolated from parent build settings after environment-related test failures. Counts above are from the successful isolated runs. The Linux x64 container named by the lock, full CI scripts, coverage thresholds and exhaustive adversarial acceptance were not verified in this review. A green local run does not close any P0 item. The [ECMA-335 standard](https://ecma-international.org/publications-and-standards/standards/ecma-335/) is the reference for model review. No independent proof of runtime equivalence was established.
