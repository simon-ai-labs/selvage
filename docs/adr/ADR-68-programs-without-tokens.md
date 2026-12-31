# ADR-68. Prove the program without its tokens, and let Lean carry the proof over

Accepted (2026-12-31). The second stage after [ADR-52](ADR-52-token-labels.md), and it amends point 2 of [ADR-19](ADR-19-reuse-per-method.md) and point 2 of [ADR-43](ADR-43-proof-digests.md) ([issue 200](https://github.com/simon-ai-labs/selvage/issues/200)).

## Context

Since ADR-52 a new method costs only the proofs of rules whose IL names a member that moved. These are the rules with calls, fields, objects, strings and local variables. Their bytes are others, so the theorem about them is another one, although the method does the same.

The issue left the choice between a `load` that translates tokens (A) and a theorem that renaming changes nothing (B).

## Decision

1. **B.** The new file `Program/Renaming.lean` proves that exchanging tokens changes nothing that a rule says: `Contract.Obligation.bind`, and the same for exceptions and for preconditions at calls. `load`, `Image`, `Holds` and `Obligation` stay as they are, so what a rule means does not change and the trusted code of the library does not grow.
2. **A proof file whose bytes name a token of the DLL has two parts.** `Portable` holds the program with numbers in the place of the tokens, the contract with the same numbers, and the theorem that is expensive to prove. After it comes everything that was there before: the bytes of the DLL, its tables, the contract and the theorem `required` about them. `required` is now proven from the first part. Lean computes that the bytes of the DLL, with the listed tokens exchanged, are those of the first part. A file whose bytes name no token stays as it was.
3. **The numbers** keep the table in the high byte, because the model reads it, and count each table in the order in which the program first names a member. So they do not depend on where the member stands. Tokens of literals (`ldstr`), of the signature of local variables and of the class in a `catch` are replaced as well; a string that is new in front moves the first.
4. **The exchange is a list of pairs, applied one after the other.** An exchange of two tokens can be undone, so any list of them gives different tokens different numbers. A list that gives two tokens one number cannot be written down. The theorem asks that no pair touches a number with which the model computes, and Lean checks that.
5. **`selvage.proofs.json` has the schema `selvage.proofs/2`**: next to `proofs` an object `portable` with the digest of the first part for each rule that has one, bound to version, Lean, library and lock like the other. If the line of the whole file matches, Lean is not started. If only the line of the first part matches, Lean checks the file `carried.lean`: the first part without its theorem, the second part, and `carried`, which says that the obligation of the first gives that of the second. Afterwards both lines are written, and the next build starts no Lean.
6. **How Lean gets the kept theorem: it does not.** The decision puts two things together, the line in the project file for the first part and the report of Lean for `carried`. The alternative, an import of the compiled `.olean` of an earlier run, would need a file that no checkout has, and Lean does not check it again. The line is trusted exactly as every kept proof is since ADR-43.
   Where the local proof store ([ADR-50](ADR-50-local-proof-store.md)) has the report about exactly this file, that report counts and nothing is carried over. A report about `carried` never goes into the store, because it does not show the rule alone.
7. **The evidence says so** (`selvage.evidence/9`): `freshProof` is false, `provenIn` names the project file, `portableSha256` and `carriedSha256` are the digests of the two parts, and the report is the one about `carried`. The decision generates both parts anew and compares: another digest or a line that does not match is `SEL4012`, evidence that says two things at once is `SEL4017`. The result shows the required theorem and no axioms, as for every kept proof.
8. **What proves everything afresh proves both parts in one file**: `accept`, `SelvageReuseProofs=false` and a second kernel. There `#print axioms` of `required` covers both, and the statement is word for word that of the version before. Questions about open rules, hints and `prove` start from the file without the first part.

## Why this is sound

In a fresh proof nothing new is trusted: `required` is the same statement about the bytes of the DLL, and Lean checks how it follows. A wrong number, a forgotten place or a wrong exchange lets the proof fail. `LeanCarriesAProofOnlyToTheSameProgram` changes the first part and the list of exchanges in four ways, and Lean refuses all of them in both files.

For a proof that is carried over, the line in the project file stands for the theorem of the first part, as a line stands for a whole theorem in every build that keeps proofs. Whoever can write the file can invent either. That a table entry belongs to its token stays trusted as before ([soundness.md](../soundness.md)).

## Consequences

Measured on 2026-12-31 on the 152 rules of Selvage about itself in five projects, with 4 cores, Linux x64, the SDK 11.0.100 and Lean 4.37.1, each project once, with `selvage verify --reuse`. A class with a field, two methods, a string and a reference to another type of .NET was put in front of the first type of every
source file. "Before" is commit `e2aeb58`. The time of Lean is the sum over all rules, up to four at a time.

| | Before | After |
|---|---:|---:|
| proofs kept after the new classes | 91 of 152 | 152 of 152 |
| Lean after the new classes | 94.2 s for 61 whole proofs | 70.9 s for 61 proofs carried over |
| the longest call of Lean there | 8.9 s | 3.4 s |
| the five runs after the new classes together | 103.9 s | 89.4 s |
| Lean for all proofs made afresh | 197.7 s | 233.5 s |
| `--second-kernel` for the 39 rules of `Selvage.Frontend` | 234 s | 292 s |

- **The gain is in slow proofs.** A proof carried over takes 1.2 s on average, much of it the import of the library, and a fast proof takes hardly more. In the same run most of the time goes to reading the project and to the search for counterexamples, which this decision does not touch.
- **A fresh proof costs more**, because the kernel compares the bytes twice: about a sixth for Lean in these projects, and a quarter with the second kernel.
- One Lean process for each proof that is carried over. Several in one process, as the issue proposed, would save the import of the library, but one file that fails would then have to be asked again rule by rule. The numbers above do not ask for it.
- The digest of the library and of every rule with tokens in its bytes changes, so every kept proof is made again once.
- A changed callee, field type, base class or override changes the first part, and the proof runs again.

## What would reopen it

A project in which the processes for proofs that are carried over take a large part of a build.
