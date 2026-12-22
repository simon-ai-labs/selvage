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
- The decision generates the proof file of every rule anew from the bound contract and the delivered
  bytes. The theorem in the original report and the digest of the proof file in the evidence must be
  exactly these (SIZ4012); what the evidence says about itself is no expected value.
- A failure record never carries a positive or undefined status (SIZ4007), and evidence with a failure
  and a successful check at once is rejected (SIZ4017).
- `sizzle check` builds nothing and writes no DLL. A DLL handed over with `--assembly` or
  `--delivered` is never the target of a build either. Every declared DLL must exist and belong
  to a required rule; the allowed names come from the rules alone. If both lists name an assembly, both files
  must be the same bytes. Otherwise there is no release (SIZ4002). This holds with a catalog and a contract
  project as well: what is not built yet is an error (SIZ4019), not a reason to build.
- The profile names a directory in which earlier results are deleted. An invalid or unknown profile is
  rejected before any file is changed (SIZ4019). A run deletes only the files that Sizzle writes.
- Every piece of evidence records the .NET SDK that supplied the compiler inputs. It must be the one in the
  toolchain lock, or one that its `rollForward` admits (SIZ4009). Evidence without this entry is rejected.
- A run that proved every rule itself writes `verified.txt`: its identifier, the profile, and name and digest
  of each DLL. The build gives every verification a new identifier and demands exactly this entry for its own
  DLL (SIZ4023). An exit code alone, or the success of an earlier build, does not count.
- `sizzle accept` takes no rule filter, removes the results of an earlier release run first and accepts
  only evidence that carries the identifiers of its own two runs.
- The original report of the Lean run is stored with its hash and decoded again during the comparison.
  Normalized fields that the original report does not carry do not count (SIZ4017).
- The build hands its compiler inputs (sources, symbols, references, checked arithmetic) to the
  verification. The contract is bound against exactly these; the project is not built a second time.
  The output of source generators belongs to them: the compiler of this build writes it to
  `obj/.../sizzle-generated`; no generator is run a second time. As a cross-check, every method of the DLL
  that the recorded sources do not contain is an error (SIZ4019).
- Observations on the DLL can refute, never prove. At least one admissible input must be
  confirmed on the DLL (SIZ1003).
- Precedence of the exit codes: 4 before 2 before 3 before 0.

**Reason.** A green result must not depend on what happens to be in the output
directory. An exit code can be zero without a check, for example when a wrong argument asks for help. The manipulation cases (different theorem, altered evidence, different DLL) are covered by
`tests/Sizzle.Tests/EvaluatorTests.cs`.
