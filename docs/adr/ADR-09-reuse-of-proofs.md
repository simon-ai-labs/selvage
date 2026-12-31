# ADR-09 - Keeping the proof of an earlier run

**Status:** accepted and implemented (2026-12-23); point 2 is extended by [ADR-19](ADR-19-reuse-per-method.md): the DLL may have changed where the proof file has not. It changes what a build may rely on; the default does not change, except for a build without `Optimize`, which keeps proofs since [ADR-41](ADR-41-every-build.md).

## Context

Every Release build proves every rule again, also when nothing changed, and `dotnet test` or `dotnet publish` without
`--no-build` do the same once more. A user measured 127 s for 36 rules in two projects on four cores (issue 29). The evidence
of the earlier run is still there, and `selvage check` already decides whether evidence holds for the current contract and DLL.

## Decision

1. **Opt in.** `selvage verify --reuse`, in the build the property `SelvageReuseProofs=true`. Without it every run proves every
   rule, as before. Since [ADR-41](ADR-41-every-build.md) a build without `Optimize` keeps proofs unless the property is `false`: nothing is delivered from it, and it runs many times a day.
2. **The rule for keeping a proof is the release decision.** Before proving, the run evaluates the evidence in its output
   directory exactly as `selvage check` does: contract, DLL and referenced enum DLLs by hash, the proof file generated anew, the
   original report of Lean decoded again, axioms, lock and proof library. A rule that is `Proven` there, and whose evidence names the
   same tools as this run, keeps its proof. Every other rule is proven, or refuted, as if nothing had been stored.
3. **No second cache.** There is no store besides the evidence and no key of its own that could forget an input. [ADR-55](ADR-55-no-stored-binding.md) asked this again for the bound contracts and confirms it.
4. **It is said.** The evidence carries `freshProof: false` and `provenIn`, the name of the run that proved it; a chain of builds keeps
   the name of the first. The run prints how many proofs it did not run again. Evidence that claims to be fresh and names an
   earlier run, or the reverse, is rejected (`SEL4017`).
5. **`accept` never keeps a proof.** It is the command for a release, and it proves everything twice. `--reuse` is an unknown
   option there (`SEL4022`).

## Consequences

- A run that keeps a proof trusts the evidence directory as `selvage check` does. The evidence is not signed: whoever may write to
  it can invent a report. That is why it is off by default in every build whose DLL can be delivered, and why a build agent that shares its `obj` directory with code
  it does not trust should leave it off ([soundness.md](../soundness.md)).
- A kept rule is not tried against the DLL again either; its observations are those of the earlier run about the same bytes.
- `Proven` keeps its meaning: Lean accepted this statement about these bytes. Only when it did so is different.
- The formats became `selvage.evidence/4` and `selvage.result/4`. Evidence in an older format is not kept but proven again.
