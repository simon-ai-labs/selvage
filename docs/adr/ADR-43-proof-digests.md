# ADR-43. Commit a digest for each proven method

Accepted. Extended by [ADR-65](ADR-65-programs-without-tokens.md): schema `selvage.proofs/2` has a second object, `portable`. Supersedes ADR-09 points 1–4, ADR-19 points 2, 3 and 6 and the configuration default of ADR-41.

A clean checkout has no evidence. Keeping the evidence of every job in Git would couple independent changes to paths, times and runs. Instead commit the generated `selvage.proofs.json` beside each project. Never edit it by hand.

## Decision

1. Debug and Release regenerate each proof from the current assembly. A matching line saves the call to Lean. The lock and the bundled Lean sources are hashed with LF endings. The library digest uses ordinal relative paths with forward slashes for Selvage.lean and the Lean files under Selvage/. The machine, checkout path and compiled library cache play no part.
2. Schema `selvage.proofs/1` has a `proofs` object ordered by signature, one line per entry. Each value is the SHA-256 cache key of the fields `selvageVersion`, `leanToolchain`, `proofLibrarySha256`, `lockSha256` and the regenerated `proofSha256`. Thus a merge with a new header cannot authorise an old line. An explicitly versioned catalog also binds its catalog version. Switching configurations can change IL. Under A20, proofs naming the base library may differ across Windows and Linux even with the same SDK.
3. Only observations and hints can carry over from a proven job with the same assembly, neighbours, tools and proof. Otherwise repeat the search. A counterexample overrides any line. In evidence and result schema 7 a kept proof has `freshProof=false`, `provenIn=selvage.proofs.json`, no earlier assembly, prover report or list of axioms. The decision independently regenerates the theorem and checks the line again, also on `check`.
4. After the decision, update proven signatures and drop refused and deleted ones even on a failed build. Under a lock read again, preserve concurrent additions and replace atomically only on change. SEL1103 requests fresh proofs after invalid input. SEL1104 reports an unsuccessful write. The file stays out of delivery.
5. The file is unsigned. Anyone able to change it can invent entries and a search can miss a counterexample. In CI for untrusted changes use `-p:SelvageReuseProofs=false` to prove everything and rewrite the file. A second kernel always needs a fresh proof. For release use `selvage accept`, which ignores the file entirely.
