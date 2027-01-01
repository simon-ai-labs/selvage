# ADR-80 - `foreach` over an array or a list, with an invariant

**Status:** proposed (2027-01-01), for [issue 572](https://github.com/simon-ai-labs/selvage/issues/572). Extends [ADR-12](ADR-12-exceptions-and-loops.md), [ADR-14](ADR-14-lists-comparers-any-order.md) and [ADR-61](ADR-61-lists-in-fields-and-interfaces.md).
**Present:** the clauses of a `foreach` are read and checked (decisions 1 to 4). **Missing:** everything that proves such a rule. It needs [issue 580](https://github.com/simon-ai-labs/selvage/issues/580), and for lists a change of the trusted `Decode.lean` (decision 6). Today every rule about a `foreach` over an array is
`SEL3001` or refuted, and over a list `SEL1101`.

## Context

What the compiler writes was compiled with the SDK 11.0.100 (Roslyn 5.12.0-1.26529.118), with and without optimization. What .NET does was read at tag `v11.0.0` of [dotnet/runtime](https://github.com/dotnet/runtime/tree/v11.0.0); `List.cs`, `Array.cs`, `Array.CoreCLR.cs` and `Array.Enumerators.cs` there are byte for byte those of
commit `297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f` of [dotnet/dotnet](https://github.com/dotnet/dotnet/tree/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f), from which the installed SDK and runtime were built.

| | `T[]` | `List<T>` | `IReadOnlyList<T>` |
|---|---|---|---|
| Variables without a name | a copy of the reference, and the index | `List<T>.Enumerator`, a struct | `IEnumerator<T>`, a reference |
| Before the loop | copy, index 0 | `callvirt GetEnumerator`, outside of the `try` | `callvirt IEnumerable<T>.GetEnumerator`, outside of the `try` |
| The condition | `index < ldlen` | `ldloca; call MoveNext` | `ldloc; callvirt IEnumerator.MoveNext` |
| The entry | `ldelem` | `ldloca; call get_Current` | `ldloc; callvirt get_Current` |
| `finally` | none | `ldloca; constrained. Enumerator; callvirt IDisposable.Dispose` | `if (e != null) e.Dispose()` |

- The code before each loop jumps to its condition, in both configurations. The variable of the entry is set after that, at the start of the body. **Where an invariant holds there is no entry yet**, or still that of the pass before.
- The PDB names the entry and the variables of the user, and none of the others. Its scope for the entry does not contain the condition.
- `MoveNext` of `List<T>` compares the counter `_version` with the one it was made with, at every call and before it looks at the index, and throws `InvalidOperationException`. So a change in the last pass is noticed too, and one before `break` or `return` is not. There is no `MoveNextRare` any more in .NET 11. `get_Current` checks nothing, and `Dispose` is empty.
- `Add`, a store through the indexer (also of the same value), `Insert`, `RemoveAt`, `Clear`, `Reverse`, `Sort` and `CollectionsMarshal.SetCount` change the counter. Adding nothing with `AddRange`, `RemoveAll` without a match, `Capacity`, `EnsureCapacity`, `TrimExcess`, and a store through `CollectionsMarshal.AsSpan` do not.
- Behind the interface an empty list and every array give a `SZGenericArrayEnumerator<T>`, which has no counter. For an empty list nobody can tell: no pass runs.
- An array is read as it is in each pass. A store into it is seen and ends in no exception.
- Null ends in `NullReferenceException` before the first pass, in all three.

**What Selvage did before, measured on commit `cc07793`:**

| Method | Result |
|---|---|
| a clause in any `foreach` | `SEL1012` at the clause and `SEL1005` at `foreach`, from the frontend |
| `T[]` without clauses | `SEL3001` from `ProgramPaths` ("contains a loop"), also with `xs.Length <= 2` in `Spec.Requires`; a wrong rule is `SEL2001` with an input |
| `List<T>` | `SEL1101` from the extractor: "calls a method of arrays or generic types through its type (constrained.)". Nothing searches for an input |
| `IReadOnlyList<T>` | `SEL1101` from the extractor: uses `IEnumerable<T>.GetEnumerator`, "which is not part of the assembly" |
| `xs.Add(x)` in the loop | `SEL1101`, as for any `List<T>` |

## Decision

1. **The position is the parameter of the clause:** `Spec.Invariant((int passed) => sum <= 10L * passed)`. It is the number of entries the loop has gone through: 0 before the first pass, and the number of all entries where the loop ends. `Spec.Ensures((int r) => ...)` names its result in the same way. The form without a parameter stays for a clause that does not need it.
   In another loop a clause with a parameter is `SEL1005`.
2. **What holds in every `foreach` is not written.** The frontend adds `0 <= passed && passed <= length`, and the measure `length - passed`. `Spec.Decreases` can be left out, and one that is written takes the place of the measure. Point 7 of ADR-12 stays true: no loop is without a measure. Nothing of this is trusted, like every invariant.
3. **The entry cannot stand in an invariant** (`SEL1001` at its place). Before the first pass there is none.
4. **The same two variables for all three forms:** what the loop goes through, and the number of entries gone through. They are the first two of `IrLoop.Locals`, with names C# cannot have. So the invariant, the contract in Lean and the evidence do not depend on the form. A `foreach` over anything else next to clauses is `SEL1005` at what it goes through.
5. **Arrays first.** The two variables are in the IL of an array already. `LoopPlaces` finds them in the condition (`ldloc index; ldloc array; ldlen`), not in the PDB. A wrong place gives a proof Lean does not accept (ADR-12, point 8). Nothing trusted changes, apart from what issue 580 changes.
6. **The enumerator of a list becomes the list and a number, in `Decode.lean`.** The variable of the enumerator holds the list, and a second variable behind the last one holds the number of entries gone through. Every call is replaced by instructions that exist already, in the bytes it has:

   | IL | in the model |
   |---|---|
   | `callvirt GetEnumerator; stloc e` | `call Begin; stloc e; ldc.i4.0; stloc p` |
   | `MoveNext` on `e` | `ldloc e; ldloc p; call Step; dup; stloc p` |
   | `get_Current` on `e` | `ldloc e; ldloc p; ldc.i4.1; sub; call get_Item` |
   | `Dispose` on `e` | nothing, or `pop` of the reference |

   `Begin(list)` reads the length, which refuses null, and returns the list. `Step(list, p)` is `p < Count ? p + 1 : 0`. Both are bodies in IL in the extractor, like those of [ADR-28](ADR-28-length-and-characters.md), [ADR-62](ADR-62-questions-for-a-key.md) and [ADR-63](ADR-63-any-and-all.md).
   Lean replaces a call only where the next instruction is no target of a jump, `MoveNext` only directly before `brtrue` or `brfalse`, and refuses the method if `e` or `p` occurs anywhere else. So the 0 that `Step` gives at the end is never read as a position.
   `Model.lean` stays, and with it the proofs about it: no struct that changes in place, no object that is written in the loop.
7. **A changed list ends in the exception or is refused.** See below. In the model as it is now it is always refused.
8. **What becomes trusted:** the replacement in `Decode.lean`, `Begin` and `Step`, the assemblies and signatures of the methods, as in A20, and for the interface one more sentence in A44: `GetEnumerator` gives the entries the indexer gives, in this order, and neither it nor `Dispose` does anything else.

## Why a changed list cannot slip through

The model has no counter. So it has to be shown that no run of the model goes on where .NET throws.

- **Today nothing in the model changes a list.** The only store to entries is `storeEntry` in `Model.lean`, and it has a result only for an array (`.items false`). Every method of .NET without a description is `opaque` and has no result, so a run that comes to one is stuck and proves nothing. This holds for the loop, for every method it calls, for delegates and for other names of the list,
  because it is about the instructions and not about the text of the loop. So the length and the entries at `MoveNext` are those at `GetEnumerator`, and the comparison that is left out would always have been equal.
- **Issue 573 brings `Add`.** Then a third variable keeps the length at `GetEnumerator`, and `Step` first throws `InvalidOperationException` if the length is another one. That is exact as long as `Add` is the only change: each one makes the length larger, and it never gets smaller. It fits into the bytes, also for the interface:
  `ldloc e; ldloc p; ldloc c; call Step; dup; stloc p` are six instructions in the six bytes of `ldloc.0; callvirt`.
- **Any other change** (a store through the indexer, `RemoveAt`, `Clear`, `Reverse`) can leave the length as it was or bring it back, and .NET throws. A program that reaches such a method and an enumerator has to be refused as a whole, `SEL1101`, and by Lean too, until the model has a counter. To look only into the loop would not be enough: a called method can change the list under another name.
- **Behind the interface** the caller can pass a list the method also has as a `List<T>`. A44 excludes that it changes during the call. Issue 573 changes only lists the method has made itself. Where such a list is handed on as `IReadOnlyList<T>`, it is the same object, and the comparison of the length notices it.

## Considered

**For the position**

| | For | Against |
|---|---|---|
| **parameter of the clause** (chosen) | the form of `Spec.Ensures`; the compiler checks the type; no name that could be taken; a second loop inside has its own | the name is written in each clause |
| `Spec.Passed`, a property | short | has a meaning only in some lambdas, and the compiler cannot say where; in a loop inside another one it is unclear which one is meant |
| a counter of the user (`var i = 0; ... i++`) | nothing new | that it agrees with the hidden index is an invariant itself, and nothing can say it |
| `foreach (var (i, x) in xs.Index())` | ordinary C# | an iterator of LINQ, far outside of the model, and `i` has no value where the invariant holds |
| the entry `x` | nothing new | has no value before the first pass |

**For `Spec.Decreases`:** demanding it, as for other loops, would ask for the same line in every `foreach`. There is only one useful answer.

**For the enumerator**

- *An object the extractor describes, with fields for list and index.* Needs no new step in Lean for the interface. But each pass then writes to an object, which a loop with an invariant may do only after the second step of issue 580, and `ldloca` and `constrained.` need `Decode.lean` anyway.
- *A struct that changes in place.* [ADR-23](ADR-23-structs.md) makes a struct an object nobody changes. To give that up touches every proof about structs.
- *A value of its own in `Model.lean`*, as for the builder of texts ([ADR-40](ADR-40-built-texts.md)). Changes `Model.lean`, the symbolic execution and its proof of correctness, and an invariant would need a new way to read the index.
- *The IL of .NET.* It is in another assembly, and `_items` has more places than entries.
- *A counter in every list.* Exact for every change. It makes each list of every proof larger, and is not needed for `Add`.

## What issue 580 has to bring

1. A loop of a method whose local variables are not all numbers (`m.locals.all (·.isNumber)` in `Invariants.lean`). Every `foreach` has at least one reference among them.
2. That a reference in a local variable the loop does not assign is at the head what it was before the loop. Without it nothing says that the copy is `xs`, and a rule about `xs.Length` cannot follow.
3. `ldelem` and the indexer of a list in a pass, with the facts `0 <= p`, `p < length`.
4. In an invariant the length of an array or a list in a local variable: a place with the root of a local variable and the step `Length`.
5. In `LoopPlaces` the places of `IrLoop.Entries` and `IrLoop.Position`, which are not in the PDB.

The second step, writing to objects the method has made, is not needed for decision 6. Rules about the entries themselves ("all so far are positive") need [issue 567](https://github.com/simon-ai-labs/selvage/issues/567) too.

## Limits that stay

`foreach` over a string, a span, a set, a dictionary, an array with two dimensions and any other sequence; a `foreach` inside of another loop; `await foreach`; a loop in a called method.

## How it was checked

- `ForeachFactsTests` holds the table above for the IL, the names in the PDB, and eight kinds of change to a list, directly and behind the interface. These are facts about C# and .NET and were true before.
- `LoopClauseTests` has what a clause of a `foreach` means and where what is refused.
- `ProgramModelTests.ForeachOverAnArrayBehavesInTheModelAsOnTheRuntime` runs 14 methods in the model and on the .NET runtime, compiled with and without optimization. They agreed without a change.
- **Tried by hand, no test holds it:** the same 14 methods over lists with `foreach` written as decision 6 has it, in C#. Model and runtime agreed in all 2940 runs, with and without optimization, and on the runtime the form gave the same as `foreach` in 1000 runs of the ten methods over `List<int>`. `Step` with the comparison of the length gave the same as `foreach` in 90 runs with an `Add` in any pass, also before
  `break` and `throw`. The replacement in `Decode.lean` itself does not exist yet.
- **Not run:** no rule about a `foreach` was proven, and no acceptance run was made.
