# ADR-51. A process per proof stays, with the imports read from a file

Accepted for 1.1.3 ([issue 377](https://github.com/simon-ai-labs/selvage/issues/377)).

A proof of an ordinary method costs more time for starting Lean and importing the library than for the proof. Three ways were compared with the pinned Lean 4.37.1, commit `6be762c4573d467cf3159beda61a8e74cc269a36`: today's call through `lake env lean`, Lean itself with the search path that Lake would give it, and a process that keeps the imports. A fourth came up in the options of this version: `--incr-header-save` writes the state behind the imports into a file, and `--incr-load` reads it.

## Measured

40 proofs of independent methods, one after the other, on the machine of [live-performance.md](../live-performance.md) ([raw samples](../benchmarks/2026-12-30/lean.json)):

| Way | Median | 95th percentile | Once |
|---|---:|---:|---|
| `lake env lean` | 746 ms | 855 ms | |
| Lean without Lake | 632 ms | 795 ms | Lake once, for the search path |
| Lean with the state of the imports | 487 ms | 556 ms | 2.4 s and 21.6 MB for the state |
| a process that keeps the imports | 343 ms | 426 ms | 15.3 s until the first answer |

`eng/benchmark/lean.py` repeats this. It gives every file to every way, each time right after a file with a wrong proof and a leftover declaration, and ends without a result if an answer differs from the one of the ordinary call in a single byte. All were the same.

## Decision

1. **The verification of edits uses a fresh process with the state of the imports.** Lake is asked once for the executable and the search path. The state is written once for each beginning of a proof file, in the private directory of the service, and its digest is compared before every use. Lean compares the beginning to the letter, so it is taken from the proof file and not written anew.
2. **What this call says is shown in the editor and nowhere else.** What goes into the proof store ([ADR-50](ADR-50-local-proof-store.md)) is proven once more by the ordinary call, after the verdict was shown. A build, `accept` and `check` do not know the faster call. The two options belong to a new part of Lean; a mistake in them can show a wrong colour, but never release a rule.
3. **No persistent process.** It is the fastest for a single proof. But it needs a program of our own inside Lean's process that loads modules as the front end does, its first answer comes late, and what one proof leaves behind (declarations, options, memory, a crash) would have to be kept from the next one by us and not by the operating system. The rules of a project are checked beside each other anyway. The gain is not worth this for an answer that waits for the compiler as well.
4. **The runner is the place to change this.** `LeanRunner` takes a `PreparedLean` or none. Without one, or if the state cannot be written or was changed, Lean imports the modules itself, as in every build.

Since 1.2.0 a build also starts Lean without Lake ([issue 181](https://github.com/simon-ai-labs/selvage/issues/181)), so the ordinary call is the second row of the table. What is left between the two calls is the state of the imports.

`LiveTests.PreparedImportsGiveTheAnswersOfTheOrdinaryCall` compares the two calls that are used on real and on wrong proofs.
