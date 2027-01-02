# ADR-11 - A second kernel for a release

**Status:** accepted and implemented (2026-12-23), asked once for all rules of a run since 2026-12-31 (addition below). `Proven` in a release run now rests on two kernels; the statement and the proofs are unchanged.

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
   this answer unchanged (since the addition below its digest), with the names and versions of the kernel and the exporter; no field says "accepted". The release decision derives that:
   exit code 0, the required statement, the digest of the proof file for the delivered DLL, and nothing besides the allowed axioms. Anything else,
   a crash included, is `SEL4028`. A kernel that cannot be started is `SEL4010`, a used-up time budget leaves the proof open (`SEL3001`).
4. **`selvage check --second-kernel` demands that answer.** Without the option an answer that is there still has to be an acceptance.
5. **Both tools come from the directory of the pinned Lean**, never from the search path.

## Alternatives

- `leanchecker` replays with Lean's own kernel: it finds a declaration that was smuggled in, but no bug of the kernel.
- `lean4lean` could not check a file of a proof package from the command line of the shipped version.
- `con-ron` and `con-leche` read the same export. A third opinion was not judged worth its time. [ADR-56](ADR-56-definitions-behind-the-statement.md) uses `con-leche` for something else: it compares what the names in the statement mean.

## Consequences

- An error must now be in both kernels, or in what they share: the exporter, the statement, the extraction and the library's meaning. The
  exporter is trusted to write what the compiled file holds; the names in the answer are those of the export.
- `nanoda` computes with its own built-in arithmetic for `Nat` and compares texts itself, as Lean does. Without that the proofs would not end in useful time.
- The export of one rule has about 112 MB (1 January 2027; it was 30 MB when this was decided). It is deleted after the check.
- The formats became `selvage.evidence/5` and `selvage.result/5`.

## Addition of 31 December 2026: one call for all rules of a run

[Issue 460](https://github.com/simon-ai-labs/selvage/issues/460). Each call checks the library and what it uses of Lean from nothing. That was done once for each rule, and it is nearly all of the work: in `accept` over ten rules each rule waited
about 22 s for the second kernel. What is checked, by which programs and from which files stays as decided above. Only the number of calls changes.

1. **After the last proof all proofs that Lean accepted are checked in one call**: one text of `leanexport`, one run of `nanoda`, one comparison of the definitions ([ADR-56](ADR-56-definitions-behind-the-statement.md)). The proof files stay compiled until then,
   each as a module named after its rule. The search for hints begins after that.
2. **The shared answer counts only if it is clean for every rule of the call**, by the same function that the release decision uses. If it is not, nothing is concluded from it, not even for the rules it seems to accept: the run says so and checks each proof alone. A refusal,
   a crash and a used-up time limit so belong to the rule that caused them, with the message they had before.
3. **The answer has to name the rule.** The decision looks for the statement, its satisfiability, the verdict about other threads if there is one, and the digest of the proof file, in this order and next to each other. Anything else in the answer has to be an allowed axiom or
   to belong to another rule of the same decision; a theorem that nobody asked for is `SEL4028` as before.
4. **The answers lie in `kernel/` beside the directories of the rules**, each text unchanged in a file named after its SHA-256, and the evidence of a rule names the digest. A missing file is `SEL4018`, a changed one `SEL4017`, as for the original report of Lean. The format is `selvage.evidence/10`.
   Evidence of an older format is not read; the next run writes it anew.
5. **At most 100 proofs in one call.** The names of the modules and theorems stand on the command line of `leanexport`, which has 32,767 characters on Windows, and a proof needs up to 220. More rules get more calls, one after the other.

Measured on 4 cores, 15 GB, Linux x64, Lean 4.37.1, with the packages before and after this change:

| | Before | Now |
|---|---:|---:|
| `accept` over the ten rules of `samples/Examples`, both runs | 127.8 s | 32.9 s and 31.1 s |
| of one of its two runs, the second kernel | in the time of the rules, 59.7 s and 63.2 s | 11.4 s to 12.3 s |
| `verify --second-kernel` over the 68 rules of `samples/Programs`, which have the longest proofs | 406 s | 83 s |
| of it the second kernel | in the time of the rules, 387 s | 39 s |
| `verify --second-kernel` over 200 rules (those of `samples/Examples` twenty times) | not run | 83 s |
| of it the second kernel, in two calls | | 49 s |

The largest processes at 200 rules were `leanexport` with 1.3 GB and `nanoda` and `con-leche` with 0.3 GB each, for `samples/Programs` all three between 1.2 GB and 1.4 GB. So the 2 GB for a place of [ADR-15](ADR-15-build-time.md) hold for them too. The time on Windows was not measured.

**The export goes to its file byte for byte** (1 January 2027, [issue 564](https://github.com/simon-ai-labs/selvage/issues/564)). The tool used to read it line by line into a string and to write that to the file. For a method of one line with one rule the text has 112 MB at this state of the library, a good deal
more than the 30 MB of the first version. Nothing on the way decodes it any more, so both kernels read exactly what `leanexport` wrote.
Since [issue 486](https://github.com/simon-ai-labs/selvage/issues/486) `leanexport` has the file itself as its output, so the export never passes through Selvage.

**Rejected.** To take a clean part of an answer that is not clean as a whole: the second kernel stops at the first error, and what it had printed until then says nothing about the rest. To keep the answer in the evidence of each rule: with 100 rules each would carry the text about all of them.

**Limits.** If one proof is refused, the run takes as long as before, plus the shared call. A rule of a catalog whose id is `LEAN`, `INIT`, `STD`, `LAKE` or `SELVAGE` could be taken for a module of Lean or of the library where file names ignore case; the exporter then fails and the rule is `SEL4010`, never proven.
The ids that Selvage makes itself end in a digest and cannot be one of these.

## The next Lean

Added on 1 January 2027, [issue 558](https://github.com/simon-ai-labs/selvage/issues/558). Lean 4.38 no longer contains `nanoda_bin` ([pull request 16903 of Lean](https://github.com/leanprover/lean4/pull/16903), in the
[notes of 4.38.0-rc2](https://lean-lang.org/doc/reference/latest/releases/v4.38.0/), the newest version of 4.38 on this day). The notes call this temporary, until `nanoda` has caught up with the changed kernel, and name no date.
The action `lean-action` of the same organization no longer supports `nanoda` from 4.38 on, and [its pull request 206](https://github.com/leanprover/lean-action/pull/206) says that it will not be bundled again. So its return is not certain.
With such a Lean, `accept` and `--second-kernel` would end with `SEL4010`; this was read in the code and not run.

**Selvage stays on Lean 4.37.1 until one of these ways is chosen**, by a decision recorded here:

1. Wait until `nanoda` is in the archive again.
2. Ship a pinned `nanoda` of our own, with its version and digest in `eng/toolchain.lock.json`. That changes point 5 of the decision above.
3. Use only what is still in the archive, `con-leche` or `con-ron`. `con-ron` is a [port of `con-leche`](https://github.com/leanprover/con-ron), so the two are not independent of each other, and the reason of
   [ADR-56](ADR-56-definitions-behind-the-statement.md#next-to-nanoda-and-once-for-each-rule) for two checkers by different authors is lost.

The choice is between 1 and 2 and is made when 4.38 is final. Way 3 is the smallest change, because `con-leche` already checks the whole proof at every release, but it gives up one independent kernel.

Lean 4.38 also makes theorems opaque to the kernel (14896), and `#print axioms` collects the axioms in a new way (15556). Both are looked at before the update, which changes the pinned toolchain and needs a full acceptance run.
