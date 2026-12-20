# Trust base and residual risks

## What a `Proven` rests on

1. Lean 4 (`v4.35.0`) and its kernel.
2. LeanCIL at the pinned revision: decoding, semantics of the instructions, binding of the
   body bytes. Its own assumptions are in its `docs/SOUNDNESS.md`.
3. The reviewed Lean library `proofs/Sizzle/` (expression semantics, `Obligation`).
4. The Sizzle code that generates wrappers, computes hashes and compares.
5. The rules at the methods.

## Defence against false proofs

Proof files outside `proofs/Sizzle/` are subject to a source rule (SIZ4011): no
`axiom`, `sorry`, `native_decide`, `macro`, `syntax`, `notation`, `elab`, `unsafe`,
`implemented_by`, `extern`, `#eval`, no new `OfNat` or coercion instances. `set_option`
is allowed (the Filing proof raises `maxHeartbeats`). In addition, the comparison checks the axioms reported by Lean (SIZ4008).

## Known residual risks

- **The source rule is a text filter.** It recognizes patterns, not semantics. A proof author with
  malicious intent could find Lean mechanisms that the filter does not know (for example local
  instances that reinterpret literals). Countermeasures: review of the proof files and the comparison of
  the theorem type reported by LeanCIL with the expected text.
- **Name binding of the required type.** The wrapper names definitions fully qualified. Whoever
  changes `proofs/Sizzle/` changes the meaning of all rules. The hash of the
  proof tree is in the evidence; a business release of these directories is mandatory.
- **No independent second verifier.** The plan requires a repeated check by a second
  person (LS-52). This is open.
- **Development state of LeanCIL.** No stable version, no security commitments by its maintainers.
- **The probe process runs the DLL.** Business examples and the counterexample search load the DLL under
  test in a child process. Verify foreign DLLs only in an isolated environment (`eng/docker/`).
- **Coverage.** LeanCIL supports only part of CIL. Loops, objects, calls and
  floating point are not tried in the pilot; tried are integer arithmetic and branches.
