# ADR-56. A release compares the definitions behind a proven statement with those of Selvage

Accepted (2026-12-30). Since 2026-12-31 the comparison is made once for all rules of a run (addition below). It adds to [ADR-11](ADR-11-second-kernel.md) ([issue 363](https://github.com/simon-ai-labs/selvage/issues/363)). The proof library, the pinned Lean and the axioms are unchanged; `con-leche` of the pinned Lean is a new part of a release run.

## Context

Lean and the second kernel say that a theorem **with the text** of the required statement is proven. Neither says what the names in that text mean. If the compiled library is another one, `Contract.Obligation` can say less, and both accept a correct proof of the wrong statement.

[ADR-55](ADR-55-one-library-for-the-machine.md) closes this where the library of the machine is used. A project or a command can still name a Lean package of its own (`SelvageProofs`, `--proofs`). Its sources and its lakefile are compared (`SEL4029`), its compiled files are not. An experiment (2026-12-30) shows what that means: in a copy of the library `Contract.Obligation` says `... ∨ True`, and its compiled modules were put into the `.lake` of a package with untouched sources. `selvage accept` then released a method that does not do what its rule says, with both kernels, in both runs. The search for counterexamples had not found the input. With the original modules the same rule is refuted. Now the release is refused with `SEL4033`, and the message names `Contract.Obligation`.

## Decision

1. **A run with the second kernel compares.** That is `accept` always, and `verify --second-kernel`.
2. The tool writes the **challenge**: the proof file it generated itself, with `sorry` in place of each proof. It is compiled against the library of this version (ADR-55), with nothing of the other package on the search path.
3. `leanexport` writes it as text, as it did with the proof. `con-leche --compare` then checks the proof, and accepts the challenge only if every definition behind it is the same in both.
4. **The answer has to name both theorems**, `required` and `satisfiable`. Two empty texts are accepted too, with code 0, so the code alone says nothing. The evidence keeps the answer as it is (`definitions`), and the release decision derives the rest.
5. **Anything else is `SEL4033`**: a difference (code 1), something the program does not know (2), or a failure (every other code), each with a message of its own. If the program or the compilation of the challenge cannot be run, it is `SEL4010`; a used-up time budget leaves the rule open (`SEL3001`). Nothing is skipped.
6. `check --second-kernel` demands the answer. An answer that is there has to say yes also without the option.
7. **A tool from a checkout brings no library**, so it has nothing to compare with. Its result says that nothing was compared, as before.
8. The challenge, its compiled form and its text lie in the directory of the rule while the programs run and are deleted afterwards. Nothing reads them as a proof.

## Next to nanoda, and once for each rule

`con-leche` also checks the whole proof before it compares. It could replace `nanoda`. Both stay: they have different authors, and a release is the place for that.
Lean 4.38 no longer contains `nanoda`; what that means for this choice is in [ADR-11](ADR-11-second-kernel.md#the-next-lean).

One comparison for all rules of a run would check the shared library once. It was not built: the messages would no longer belong to a rule, every rule already waits for `nanoda` in the same way, and `accept` is not run in the daily build.

## Measured

2026-12-31, 4 cores, 15 GB, Linux x64, Lean 4.37.1. `selvage accept` over the ten rules of `samples/Examples` with the same tool; without the comparison means that it had no library to compare with:

| | Without | With |
|---|---:|---:|
| `accept`, both runs (the very first one without took 159 s) | 86 s | 139 s and 141 s |
| one of its two runs | 43 s | 69 s to 71 s |
| second kernel for one rule, average, four rules at a time | 13 s | 23 s |

For one rule alone the comparison takes about 3.5 s: the challenge is compiled in 0.3 s and written as 16 MB of text in 1.8 s, and `con-leche` checks both. One comparison for each run instead of each rule was not measured, and neither was the time on Windows.

## Consequences

- An error must now be in Lean, `nanoda` and `con-leche` alike, or in what they share: the exporter, the generator of the statement, the library that Selvage ships.
- An ordinary `verify` does not see a replaced compiled file in a package named with `--proofs`. Projects that name none are not concerned.
- `selvage.evidence/8` has the new field `definitions`.

## Addition of 31 December 2026: once for all rules

[Issue 460](https://github.com/simon-ai-labs/selvage/issues/460) reverses the decision above against one comparison for all rules of a run. The reasons were that the messages would no longer belong to a rule and that `accept` is not run in the daily build. The first does not hold any
more: a shared answer counts only if it is clean for every rule, otherwise each rule is compared alone and gets its own message. The second is no reason to let a release wait. How it works, what the evidence keeps and what it costs is in the
[addition to ADR-11](ADR-11-second-kernel.md#addition-of-31-december-2026-one-call-for-all-rules-of-a-run). The challenge of each rule is still compiled on its own, against the library of this version, with no other challenge or proof imported.
The answer names both theorems of every rule, and each rule looks for its own two.
