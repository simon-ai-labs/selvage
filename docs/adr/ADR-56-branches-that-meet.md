# ADR-56 - Two sides of a branch that only compute meet again

**Status:** accepted and implemented (2026-12-30, issue 172). Extends [ADR-05](ADR-05-objects-enums-lambdas.md), [ADR-15](ADR-15-build-time.md) and [ADR-38](ADR-38-joined-calls.md). The trusted model, the statements, the axioms and the lock are unchanged.
The digest of the proof library changes, so evidence of an earlier version is not kept.

## Context

Everything behind an `if` was executed and proven twice. Seven `if` in a row were 128 paths, nine were 512, and the tenth was not tried: `SEL3001`, "the method has more than 512 paths".

A prototype without a soundness proof decided whether a merge pays, because `omega` splits a choice inside a number itself. Measured on Linux x64 with 4 cores and Lean 4.37.1, the time of `lake env lean` for one proof file, before and with the finished version:

| Method | before | now |
|---|---|---|
| nine `if` whose conditions depend on each other | 28.2 s | 1.7 s |
| nine independent `if` | 55.1 s | 2.6 s |
| twelve dependent `if` | refused by the limit | 2.7 s |
| twelve independent `if` | refused by the limit | 3.9 s |

The merge alone did not pay for independent conditions; points 4 and 5 below make the difference.

## Decision

1. **The shape.** A conditional jump whose two sides reach the same instruction, each within 16 instructions that only move numbers or add, subtract and multiply them without a check: constants, parameters, local variables, the stack, the conversion to `long` and an unconditional jump. A side may be empty. The code alone decides,
   never a name. `fuse` in `Symbolic.lean` recognises it.
2. **The step.** The run goes on once behind it. A place that both sides leave equal is kept. Where two numbers differ, the place holds a choice between them; what both have in common stands in front of it, so that a sum over many choices stays as long as the code. Two truth values become one truth value.
   Where anything else differs, such as two references, the sides stay apart. So they do on a path that already knows the condition, in a method with a protected region, and across the start of a loop.
3. **A constant where one is needed.** The index and the length of an array, a divisor, the amount of a shift and one factor of a product are taken apart again before the instruction, at most nine choices each.
4. **The library decides comparisons before `omega` sees them.** `VC.prune` knows the parameter ranges, the precondition and what the path has decided. It makes each choice whose condition is known, also from another constant (`10 < x` decides `0 < x`), and drops a comparison that follows from the least and the
   greatest value of both sides, and an equation between two sums that are the same.
5. **`sel_linear` gives up after 2000 cases for one goal.** Without a limit, a goal that needs many choices together ended Lean for lack of memory, which was reported as an error of the tool instead of an open rule. The most that a goal of `samples/Programs`, `Objects`, `Examples` and `Payments` needed was 749, measured while this was developed; every rule of Selvage itself is proven within the limit as well.
6. **The limit of 512 paths counts such a branch once.** `ProgramPaths.cs` recognises the shape as in point 1, and only for numbers. It counts fewer branches than Lean merges, never more: Lean also knows the values. In a method that has a loop it counts every branch as before.

`run_sound` and `runX_sound` prove that the merged run covers both sides (`fuse_sound`), `constantVC_sound` the third point and `prune_sound` the fourth. `conditions_sound` keeps its statement and its axioms, so nothing here is trusted. If the C# side counted wrongly, a method would be refused or its proof would take too long.

## Limits

- A side with a `checked` operation, a division, a call, a field or an array access, an object, a conversion other than to `long`, a `throw` or a `return` still doubles the paths. In a project with `CheckForOverflowUnderflow` that is every side that computes.
- A rule that depends on many choices together stays open. `r % 2 == 0` after eleven `if` that each add an even number is an example: no single choice and no bound decides it. The report is `SEL3001` or `SEL3002`.
- Branches in a method that counts with a loop or handles an exception are counted as before.

Not taken: merging at every join, also with objects and calls. The worlds would have to be merged as well, and every later read of a field would get a choice.

## How it is checked

- `Examples.lean`: equal and different places, an empty side, the neighbours that stay apart, and what `Term.settle` decides and does not decide.
- Unit tests of the count: ten branches of six shapes are covered; the same ten with checked arithmetic, a checked conversion, a division, a field, a call, a reference or a side of more than 16 instructions, and those in a `try`, are not.
- `ProgramRuleTests.SidesOfABranchThatOnlyComputeMeetAgain` proves twelve branches of these shapes with the real prover, which shows that Lean merges what C# counts once, and refutes a bound that is one too low and a side that stores the wrong value.
- `samples/Programs/Scores.cs`: twelve branches, proven, and refuted if one adds too much.
