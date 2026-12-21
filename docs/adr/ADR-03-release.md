# ADR-03 - Release as a pure comparison of required and actual

**Status:** accepted (pilot)

**Decision.** Whether a release is granted is decided by a pure function
(`ReleaseEvaluator.Evaluate`) from the required set, the profile, the expectations and the stored
evidence. It calls no tool. `sizzle check` repeats exactly this decision on existing
evidence, for example before delivery with `--delivered`.

**Rules of the comparison.**
- The required set comes from the source code (every method with `[Verify]`), never from the existing results. A missing result is
  an error (SIZ4018); so is an empty required set (SIZ4019). A rule from
  `sizzle.required.json` that is missing in the source code blocks with SIZ4003.
- Every piece of evidence must match the catalog version, contract version, contract hash,
  required type, proof lemma, DLL hash, profile, toolchain state and proof tree.
- The original report of the Lean run is stored with its hash and decoded again during the comparison.
  Normalized fields that the original report does not carry do not count (SIZ4017).
- Observations on the DLL can refute, never prove. At least one admissible input must be
  confirmed on the DLL (SIZ1003).
- Precedence of the exit codes: 4 before 2 before 3 before 0.

**Reason.** A green result must not depend on what happens to be in the output
directory. The manipulation cases (different theorem, altered evidence, different DLL) are covered by
`tests/Sizzle.Tests/EvaluatorTests.cs`.
