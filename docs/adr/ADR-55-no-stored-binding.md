# ADR-55 - The bound contracts are not kept between runs

**Status:** accepted (2026-12-31). Confirms point 3 of [ADR-09](ADR-09-reuse-of-proofs.md), "no second cache". Nothing changes in the code.

## Context

In a build in which nothing changed and every proof is kept, `selvage verify` still reads the whole project with Roslyn, to bind the contracts and to compare the assembly with its sources. [Issue 187](https://github.com/simon-ai-labs/selvage/issues/187) asks whether the result should be kept in a file. When it was written, the time up to the first call of Lake was 8.4 s for `Selvage.Cli`. Since then the binder asks for less ([issue 178](https://github.com/simon-ai-labs/selvage/issues/178)), and the Roslyn of the package is precompiled ([issue 179](https://github.com/simon-ai-labs/selvage/issues/179)).

## Measured

4 cores, 15 GB, Linux x64, SDK 11.0.100, Lean 4.37.1, the package built from this state, compiler inputs as the build records them, `--reuse`, median of the three runs after the first. The time to the first call of Lake is the upper limit of what a stored binding could save; starting .NET, reading the DLL and reading the stored file would remain.

| Project | To the first call of Lake | The whole run, all proofs kept |
|---|---:|---:|
| `Selvage.Cli`, 17 rules | 3.2 s | 5.0 s |
| `Selvage.Backend.Lean`, 77 rules | 3.5 s | 6.3 s |
| `Selvage.Evidence`, 12 rules | 1.4 s | 2.4 s |
| synthetic: 100 files, 4,000 methods, one rule | 2.3 s | 3.1 s |

## Decision

**No.** At most two to three seconds in an unchanged Release build do not pay for a file that decides what a rule says.

- Today a forged or outdated file in `obj` can at worst claim that a proof was checked. A stored binding could make the run take the **old contract** for the current one. A contract that was weakened together with the code would then agree with `selvage.required.json`, and a new `[Verify]` would be missing. No later check would notice, because all of them start from the binding.
- An input that somebody forgets in the key is the same mistake without an attacker. The remedies in the issue, recorded reads and a comparison in one of 32 runs, make it less likely and add code that has to be trusted.
- The large project shows that the time grows slowly with the source: 4,000 methods take less than `Selvage.Cli`.

## What would reopen it

A measured project in which the time before Lake is more than ten seconds in an unchanged build. Whether the tool is started at all for an unchanged project is another question ([issue 264](https://github.com/simon-ai-labs/selvage/issues/264)).
