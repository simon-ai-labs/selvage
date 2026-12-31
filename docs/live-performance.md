# What the verification of edits costs

Measured on 2026-12-30 for 1.1.3 ([issue 374](https://github.com/simon-ai-labs/selvage/issues/374), [issue 380](https://github.com/simon-ai-labs/selvage/issues/380)). **The two targets for the build are missed**; [why](#the-targets) is below.

## How it was measured

One virtual machine with Linux, four cores of an Intel Xeon at 2.10 GHz and 16 GB, .NET SDK 11.0.100, Lean 4.37.1. The tool was the release package of revision `914b946`, that of `main` is the release package of `c01d5ab`; both have Roslyn compiled ahead of time. Everything ran on the same machine, one after the other and not in turns. The 40 methods of the column *40* are independent of each other. Each cell is *median / 95th percentile* in milliseconds by nearest rank, so with seven samples the second number is the slowest one. A single number is a single run. Raw samples: [live.json](benchmarks/2026-12-30/live.json), [main.json](benchmarks/2026-12-30/main.json), [lean.json](benchmarks/2026-12-30/lean.json), [rest.json](benchmarks/2026-12-30/rest.json).

Lean and the library were there before; neither restore nor their setup is in any number. Nothing was measured on Windows.

```bash
bash eng/release/pack.sh
unzip -q artifacts/release/Selvage.1.1.3-dev.nupkg -d artifacts/benchmark-tool
python3 eng/benchmark/live.py --tool artifacts/benchmark-tool/tools/net11.0/any --samples 7
```

`--rest` measures the costs while nobody types, `--builds` only the builds. For another version, `eng/benchmark` is copied into its checkout. `eng/benchmark/lean.py` compares the ways to call Lean ([ADR-51](adr/ADR-51-lean-for-edits.md)). The program ends without a report if a rule is missing, a verdict or the number of new and kept proofs is not the expected one, a broken method is not refuted with an input, or the tool, the SDK or Lean is not that of the checkout.

## In the editor

From the change to the verdict, for a client that speaks the protocol. The pause of 400 ms after the last key is included, except in *nothing changed*. What an editor needs to draw is not.

| Scenario | 1 | 10 | 40 | 100 | 500 |
|---|---:|---:|---:|---:|---:|
| open the project, service not started | 2 538 / 2 616 | 2 785 / 2 795 | 3 307 / 3 462 | 5 186 / 5 213 | 9 656 / 9 814 |
| nothing changed | 41 / 54 | 132 / 196 | 371 / 592 | 989 / 1 117 | 3 721 / 3 806 |
| one edit | 809 / 1 701 | 876 / 1 922 | 1 108 / 1 974 | 1 871 / 2 873 | 4 774 / 5 656 |
| break one method | 511 / 530 | 566 / 573 | 763 / 814 | 1 321 / 1 456 | 4 494 / 4 653 |
| undo it | 433 / 438 | 488 / 496 | 705 / 720 | 1 254 / 1 376 | 4 343 / 4 722 |
| change one contract only | – | – | 1 083 | 1 790 | 4 947 |
| twenty changes without a pause | – | – | 1 086 / 1 175 | 1 747 / 1 861 | 4 723 / 4 905 |
| invalid C# | – | – | 436 / 474 | 474 / 506 | 588 / 666 |
| back from another branch | – | – | 758 | 1 237 | 4 408 |
| add a method before all others | – | – | 15 139 | 43 488 | 177 618 |
| open the project, liveVerification false | – | – | 513 | 502 | 509 |

- *One edit* writes a text that nobody has seen, so its proof is new. The first one after the start also stores the state behind the imports; that is the slowest sample.
- *Break one method* searches for the input that refutes anew each time; it is found in about 0.15 s, before Lean could answer. *Undo it* finds the earlier proof and starts nothing.
- *Add a method before all others* moves every metadata token, so every rule has another proof file and is proven anew. This is the one frequent edit that costs as much as a first build.

What one edit costs with 40 methods, by phase and median, after the pause: compile 149 ms, tools 2, rules 5, counterexamples and Lean 513, decision 40. With 500 methods it is 1 824, 2, 14, 1 774 and 652: the compiler, the proof files of all rules and the decision about all rules are then the largest part, not Lean. One edit starts Lean twice (once for the editor, once more for the store) and two processes for the search; undoing it starts neither. The second proof is ready 0.5 s after the verdict.

The service holds 240 MB after 40 methods were opened, at most 533 MB during these scenarios. After ten times opening and closing the project it has 327 MB, and the last three grew by less than 1 MB together. In 60 seconds without a change it used 20 ms of processor time and the language server 80 ms. The proof store has 0.7 MB for all texts of the 40 methods and 6.5 MB for those of 500.

## In the build

| Scenario | 1 | 10 | 40 | 100 | 500 |
|---|---:|---:|---:|---:|---:|
| plain C#, unchanged | 468 / 512 | 310 / 351 | 298 / 317 | 328 / 415 | 337 / 377 |
| plain C#, one edit | 450 / 511 | 345 / 379 | 339 / 412 | 435 / 515 | 622 / 813 |
| first build | 3 871 / 3 912 | 8 000 / 8 360 | 24 899 | 74 549 | 313 226 |
| unchanged | 2 285 / 2 633 | 2 348 / 2 382 | 3 003 / 3 176 | 4 903 / 5 080 | 10 677 / 11 298 |
| unchanged, `liveVerification` false | – | – | 2 831 / 2 990 | 4 778 / 4 981 | 9 953 / 10 435 |
| one edit | 3 441 / 3 567 | 3 769 / 4 348 | 4 495 / 4 670 | 6 721 / 7 353 | 12 185 / 12 651 |
| one edit, proven in the editor before | 2 772 / 3 044 | 2 675 / 2 749 | 3 653 / 3 899 | 4 728 / 4 953 | 10 543 / 10 642 |
| one edit while the editor verifies another | – | – | 4 437 / 4 803 | 5 858 / 6 187 | 11 014 / 13 703 |
| `main`: first build | – | – | 24 922 | 57 061 | – |
| `main`: unchanged | – | – | 3 032 / 3 231 | 4 165 / 4 495 | – |
| `main`: one edit | – | – | 6 598 / 7 047 | 12 178 / 12 795 | – |

A mixed project (independent methods, calls into another file, a shared callee, cases and many branches), 40 methods:

| Scenario | 40 |
|---|---:|
| plain C#, unchanged | 295 / 314 |
| build, unchanged | 3 018 / 3 262 |
| build, one edit | 4 470 / 4 795 |
| build, one edit, proven in the editor before | 3 469 / 3 827 |
| `main`: one edit | 7 371 / 7 693 |
| live: one edit | 1 157 / 2 334 |
| live: break one method | 851 / 888 |
| live: undo it | 760 / 801 |

An edit that the editor has proven costs 0.8 s less than one it has not, and 2.9 s less than with `main`. About 2 s of that come from the proof store alone, which a build uses without an editor too. An unchanged build is as fast as with `main` (40 methods; with 100 it was 0.7 s slower, and the two series were not taken in turns).

## The targets

| Target for 40 simple methods | Measured | |
|---|---:|---|
| unchanged Debug build: less than 250 ms more than plain C# | 2 705 ms | **missed** |
| one edit proven before: less than 500 ms more than plain C# | 3 314 ms | **missed** |
| simple refutation after the pause: 95 % below 200 ms | 414 ms | **missed** |
| simple proof after the pause: 95 % below 1 s | 1 574 ms, median 708 ms | **missed** for the slowest |
| pause after typing: 300 to 500 ms | 400 ms, fixed | met |
| work on the thread of the editor: 95 % below 5 ms | VS Code: none on the thread that draws; Rider and Visual Studio not measured | [below](#the-thread-of-the-editor) |

The time of the build does not go to Lean, which does not run at all in an unchanged build. A project with a single method already costs 1.8 s more than plain C#. This is the start of a new process that asks MSBuild for the project, compiles it again with Roslyn to compare the source with the DLL, looks at the methods, generates every proof file and checks every kept proof. In one exploratory run with 40 methods, reading the project and Roslyn took 1.4 s, the methods 0.5 s, the library 0.2 s, the proof files 0.2 s, the version of Lean 0.1 s and the decision 0.1 s.

To reach the targets, a build would have to believe something that another process has said: that the source and the DLL belong together, or that a rule is still the same. The service must not be that process, because then a mistake in it could release a rule ([ADR-49](adr/ADR-49-verification-of-edits.md)). Compiling the parts of Selvage ahead of time was tried and gained about 0.1 s, so it was not adopted.

### The thread of the editor

In VS Code the extension runs in the process for extensions, so it does nothing on the thread that draws and takes the keys. All extensions share one thread there. Measured on 2026-12-31 in VS Code 1.151.1 on Linux, on a virtual machine with four cores: the longest time that this thread answered nobody, for each of 40 edits until the service had said its last word, and for the same text without Selvage. Both numbers contain the work of VS Code itself, and of the measurement.

| Run | with Selvage, median / 95th percentile | without |
|---|---:|---:|
| 1 | 1.2 / 5.0 ms | 1.5 / 8.4 ms |
| 2 | 1.3 / 6.1 ms | 1.5 / 6.8 ms |

So no work of Selvage can be told from that of VS Code. Raw samples: [vscode-thread.json](benchmarks/2026-12-31/vscode-thread.json). To repeat it: `node test/run.js <selvage.dll> <directory> thread.js` in `editors/vscode`. The clients never compile, wait for the service or prove anything themselves; they start `selvage lsp` and show its messages. For Rider and Visual Studio this follows from the code and was not measured.

What is left is known work: keeping the bound contracts of an unchanged project ([#187](https://github.com/simon-ai-labs/selvage/issues/187)), one process for the search of many rules ([#185](https://github.com/simon-ai-labs/selvage/issues/185)), sharing the Lean processes of a machine ([#194](https://github.com/simon-ai-labs/selvage/issues/194)) and their number ([#195](https://github.com/simon-ai-labs/selvage/issues/195)). [#224](https://github.com/simon-ai-labs/selvage/issues/224) collects what was looked at and is not worth it.
