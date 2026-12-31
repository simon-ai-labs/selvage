# ADR-19 - Keeping a proof while its method stays the same

**Status:** accepted and implemented (2026-12-24). It extends point 2 of [ADR-09](ADR-09-reuse-of-proofs.md) and changes what a kept proof is bound to.

## Context

ADR-09 kept a proof only while the whole DLL stayed the same. One changed method makes another DLL, and every rule of the project was proven again.

The proof itself does not need the whole DLL. The theorem speaks about `Extracted.body`: the bytes of the method and of everything it can reach, and what
their metadata tokens name. The digest of the DLL stood next to it in the proof file and was printed into the report; no statement used it.

## Decision

1. **The proof is bound to its proof file, the evidence to the DLL.** The proof file no longer names the DLL. It carries `proofSha256`, the digest of
   everything else in it. Lean prints it into the report, and the decision compares it with that of the file it expects (`SEL4012`). Without it the report would
   name only the theorem and not say which bytes it was about.
2. **Every run generates every proof file anew from the current DLL**, as the release decision already did. A proof is kept only if the digest in the
   original report is that of the new file. There is no list of dependencies that could forget one: a changed callee, field, base class, override, contract
   or strategy changes the file.
3. **The rest of ADR-09 stays.** The report is decoded again; axioms, lock, proof library and tools must be the same. It is opt in with the same
   switch, `--reuse` or `SelvageReuseProofs=true`; there is no store besides the evidence, and `accept` proves everything.
4. **The DLL is still compared.** The evidence names the DLL of the current run, `verified.txt` its digest, and publishing takes only that DLL
   (`SEL4002`, `SEL4023`, `SEL4024`). `selvage check` does not carry evidence over to another DLL; only a run does.
5. **What was observed on the old DLL is not carried over.** If the DLL changed, the examples and the counterexample search of a kept rule run again on the
   new one. A refutation there wins over the kept proof. The hints get their lines from the new PDB.
6. **It is said.** `provenFor` in evidence and result names the DLL for which Lean accepted a kept proof, next to `provenIn`, the run. Evidence that has one of
   them without the other, or either on a fresh proof, is rejected (`SEL4017`). `durationMs` belongs to the same run as `provenIn`: a kept rule has the time
   from the evidence it was kept from, for the same DLL and for another one. No decision reads it, and what the kept rule cost in the current run is not recorded.
7. **Another rule does not concern this one.** The version of a catalog made from the source is a digest of all rules, so one changed contract gave every
   rule another version. A run takes the current version for evidence it looks at; each rule stays bound by the digest of its own contract. A
   protected catalog has a version that somebody gave it, and evidence for another one is not kept.

## Why this is sound

Lean accepted `Obligation contract body`. If the file generated from the new DLL is the same, then `contract` and `body` are the same, and it is the same
theorem. That the file says what is in the DLL was trusted before as well ([soundness.md](../soundness.md)): the extractor is the same, and it runs on the new DLL.

Two things do change. The report no longer names the DLL, only the evidence does. And one invented report can be used for every later DLL with this method,
not only for one. Whoever may write to the evidence directory could invent reports before, so the rule of ADR-09 for shared `obj` directories stays and
becomes more important.

## Consequences

Measured on four cores, three rules at a time, with the SDK 11.0.101 and Lean 4.37.1. The rules are the ten methods of `samples/Examples`, repeated, in one project:

| Build with `SelvageReuseProofs=true` | Before | After | Kept after |
|---|---:|---:|---:|
| 40 rules, nothing changed | 3.9 s to 4.1 s | 4.2 s to 5.6 s | 40 of 40 |
| 40 rules, the body of one method changed | 22.0 s to 24.2 s | 6.9 s to 7.7 s | 39 of 40 |
| 40 rules, a comment line added | 24.1 s to 25.1 s | 6.6 s to 6.7 s | 40 of 40 |
| 40 rules, a new method in the first class | 24.7 s | 23.5 s | 0 of 40 |
| 200 rules, nothing changed | not measured | 6.2 s to 6.5 s | 200 of 200 |
| 200 rules, the body of one method changed | not measured | 18.3 s to 18.5 s | 199 of 200 |

- The first build takes as long as before (200 rules: 102 s), and so do `accept` and a build after a change of the tools or the library.
- After a change the time still grows with the number of rules, by about 0.07 s for each: the search for counterexamples starts processes of its own for every rule. Since [ADR-53](ADR-53-shared-search-processes.md) several rules share them.
- **Tokens that move cost their proofs.** A new method or class can move the tokens of all that follow, and rules whose proof file names tokens are proven again.
  Rules proven in the model of a single method (ADR-04) name none. Numbering the tokens independently of their place would avoid the rest, but tokens also stand in the IL
  bytes: Lean would then check bytes that are not in the DLL, and the renumbering would have to be trusted, or proven to change nothing. That is a decision of its own.
  Since [ADR-52](ADR-52-token-labels.md) this holds only for tokens in the bytes: the others are numbered independently of their place. [ADR-68](ADR-68-programs-without-tokens.md) proves that renumbering those in the bytes changes nothing, and carries the proofs over.
  Measured with `eng/perf/bench.py`, scenario `incr-new-method` (2026-12-30, 4 cores): the new method stands in the first class of the DLL, and of 41, 51 and 201 proofs one is run again each time, that of the method that calls another one. The builds took
  6.5 s, 5.8 s and 8.8 s.
- The formats became `selvage.evidence/6` and `selvage.result/6`. Older evidence is proven again once. The proof library, the statements, the axioms and the lock are unchanged.
