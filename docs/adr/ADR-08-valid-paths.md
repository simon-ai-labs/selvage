# ADR-08 - Every path of a proven method is valid code

**Status:** accepted and implemented. It extends
[ADR-04](ADR-04-own-cil-model.md) and changes the proof library and the obligation, so it needs a full
acceptance run (AGENTS.md, section 3).

## Context

The .NET runtime compiles a method as a whole. If an instruction on any reachable path is invalid, for
example a `ret` with an empty stack, it refuses the method with `InvalidProgramException` for every input.
The model of ADR-04 judged one run at a time. A rule whose precondition excludes the invalid path was
therefore provable, although every call throws. Random damaged programs, run in the model and on the
runtime, showed this. A hand-made or damaged DLL can contain such
a body. A C# compiler rarely writes one, but it does: that of SDK 11.0.100 ends a `switch` over list patterns that covers every case without a default
(`SwitchStatementExhaustiveness_01` in the tests of Roslyn) with a jump behind the last instruction, and every call throws `InvalidProgramException`.

## Decision

1. **Obligation.** `Obligation contract body` asks for `Valid contract.params contract.returns m` in addition
   to `Holds contract m`.
2. **Meaning of `Valid`** (`proofs/Selvage/Cil/Paths.lean`). Every offset that a path reaches has one stack
   shape, the widths of its values. Each instruction finds the operands it needs, stays within `maxStack` and
   leaves the shape its successors expect; `ret` finds exactly one value of the result type. A branch counts
   in both directions, whatever its condition. Code that no path reaches is not looked at, as in the runtime.
3. **Check instead of trust.** `shapes` computes the table of shapes, `consistent` checks it. A mistake in
   `shapes` can only reject a valid method.
4. **Diagnostic.** `CilPaths` in C# does the same check before Lean runs and names the reason and the IL
   offset as `SEL1101`. It is not trusted; the generated proof contains the check as `by decide +kernel`.
   For programs `ProgramPaths` does it, and it also tells one `Nullable<T>` or struct from another, and one delegate type from another where a delegate could bring one to a wrong place. In a program that calls `SequenceEqual` it tells the exact types of arrays, lists, comparers and delegates apart as well. Lean does neither; in that it is trusted ([ADR-20](ADR-20-nullable-values.md), [ADR-14](ADR-14-lists-comparers-any-order.md)).

## Consequences

- A method that `Valid` accepts never gets stuck in the model, for any arguments of its types
  (`valid_never_stuck` in `ConformanceLaws.lean`, proven).
- That the runtime accepts what `Valid` accepts is tested on whole programs, not proven.
- `Valid` is stricter than the runtime for operands of different widths and for a result of another width
  than declared: the runtime tolerates some of them and cuts the value off.
- Every generated proof has one more part. Evidence from before this change does not match the new proof file
  and has to be produced again.
- The Lean package of a project holds a copy of the library. The build renews a copy that differs from the
  library in the package of Selvage; with a copy without `Paths.lean` no proof of this version would hold (`SEL3001`).
