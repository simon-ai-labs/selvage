# ADR-11 - A second kernel for a release

**Status:** accepted and implemented (2026-12-23). `Proven` in a release run now rests on two kernels; the statement and the proofs are unchanged.

## Context

A proof was accepted by one program: the kernel of Lean, inside the same process that elaborated the proof. A bug in that kernel, or a
way to bring a declaration past it, would not be noticed. Lean 4.37.1 ships two more tools: `leanexport`, which writes a compiled
theorem with everything it rests on as text, and `nanoda_bin`, a type checker for that text by other authors in another
language (Rust), which shares no code with Lean's kernel.

## Decision

1. **`selvage accept` always asks both kernels**, in each of its two runs. `selvage verify --second-kernel`, in the build the property
   `SelvageSecondKernel=true`, does the same outside a release. By default a build asks only Lean.
2. **The second kernel starts from nothing.** The export holds the theorem and every definition and lemma below it, those of the
   Selvage library and of Lean included, and all of them are checked. No compiled file is taken on trust.
3. **Its answer has to name what it checked.** It prints back the statement, the digest of the proof file (until [ADR-19](ADR-19-reuse-per-method.md) that of the DLL) and the axioms. The evidence keeps
   this answer unchanged, with the names and versions of the kernel and the exporter; no field says "accepted". The release decision derives that:
   exit code 0, the required statement, the digest of the proof file for the delivered DLL, and nothing besides the allowed axioms. Anything else,
   a crash included, is `SEL4028`. A kernel that cannot be started is `SEL4010`, a used-up time budget leaves the proof open (`SEL3001`).
4. **`selvage check --second-kernel` demands that answer.** Without the option an answer that is there still has to be an acceptance.
5. **Both tools come from the directory of the pinned Lean**, never from the search path.

## Alternatives

- `leanchecker` replays with Lean's own kernel: it finds a declaration that was smuggled in, but no bug of the kernel.
- `lean4lean` could not check a file of a proof package from the command line of the shipped version.
- `con-ron` and `con-leche` read the same export. A third opinion was not judged worth its time. [ADR-50](ADR-50-definitions-behind-the-statement.md) uses `con-leche` for something else: it compares what the names in the statement mean.

## Consequences

- An error must now be in both kernels, or in what they share: the exporter, the statement, the extraction and the library's meaning. The
  exporter is trusted to write what the compiled file holds; the names in the answer are those of the export.
- `nanoda` computes with its own built-in arithmetic for `Nat` and compares texts itself, as Lean does. Without that the proofs would not end in useful time.
- The export of one rule is about 30 MB. It is deleted after the check.
- The formats became `selvage.evidence/5` and `selvage.result/5`.
