# Time and size of the proof library

Every new machine compiles the proof library once, and the collections of [1.7.0](https://github.com/simon-ai-labs/selvage/issues/576) add to it. This table shows what each issue of that version and of 1.8.0 cost
([issue 575](https://github.com/simon-ai-labs/selvage/issues/575)). The row above an issue is the state before it.

| After | Commit | Library | Processor time | Lines of Lean | Compiled | Jobs | Programs | Its proofs | Examples | Its proofs |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| before | `cc07793` | 78.0, 71.7, 71.7 s | 189, 174, 174 s | 30,299 | 275.0 MB | 101 | 137 s | 83 rules, 779,306 bytes | 4.7 s | 10 rules, 34,437 bytes |
| #575 | `72f3e02` | – | – | 30,299 | 275.0 MB | 101 | – | 83 rules, 779,306 bytes | – | 10 rules, 34,437 bytes |
| #574 | `02c0e45` | – | – | 31,278 | 278.2 MB | 103 | – | 84 rules, 795,303 bytes | – | 10 rules, 34,437 bytes |
| #567 | `e8a8569` | – | – | 32,006 | 284.0 MB | 103 | – | 86 rules, 814,206 bytes | – | 10 rules, 34,437 bytes |
| #580 | `221893db` | – | – | 34,213 | 308.0 MB | 107 | – | 89 rules, 851,397 bytes | – | 10 rules, 34,437 bytes |
| #572 | `d2dec7b7` | – | – | 34,446 | 309.8 MB | 107 | – | 92 rules, 895,580 bytes | – | 10 rules, 34,437 bytes |
| #570 | `c06542a0` | – | – | 33,658 | 299.5 MB | 105 | – | 93 rules, 884,162 bytes | – | 10 rules, 34,437 bytes |

- *Library* is `lake build Selvage` from nothing, every run in its order; *processor time* is the time in user mode of the same runs. *Compiled* is the sum of all files in `.lake/build`, in millions of bytes.
- *Programs* and *Examples* are these samples built by `samples/Refuted/Acceptance/run.sh`, with the library compiled before and every proof made anew. *Its proofs* counts the generated proof files.
- A dash means that nobody measured it. Nothing in the table is estimated.

**Where the numbers come from.** The times of the first row were measured by hand on 2027-01-01 on a virtual machine with Linux x64, 4 cores and 15 GB that did nothing else, .NET SDK 11.0.100, Lean 4.37.1. There
`samples/Starter` took 72 s including the compilation of its library. The sizes and counts were measured at `72f3e02` with the script below; they do not depend on what else runs. They stand
in both rows, because the files of the library, the samples and the code that writes the proofs are the same in the two commits. So #575 added nothing to them, and its times were not measured.
Times of two machines say nothing about each other, so a row from another machine names it here.

## How a row is added

After an issue that changes the library or the generated proofs, on its last commit and on a machine that does nothing else:

```bash
python3 eng/perf/library.py "#566"
```

It compiles the library three times in a copy, runs the two samples and prints the row; add it at the end of the table. With `--sizes` it leaves the times out, for a machine that is busy. The times can be
measured later on the same commit, and the row is then replaced. `eng/perf/test_library.py` checks that the table has the columns of the script and one row for each issue.

It is no gate. No run fails because of a time or a size (AGENTS.md, section 7); what to do about a row that grows too much is decided by a person.
