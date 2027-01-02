# ADR-80 - `foreach` over an array or a list, with an invariant

**Status:** accepted and implemented (2027-01-01), for [issue 572](https://github.com/simon-ai-labs/selvage/issues/572). Extends [ADR-12](ADR-12-exceptions-and-loops.md), [ADR-14](ADR-14-lists-comparers-any-order.md) and [ADR-61](ADR-61-lists-in-fields-and-interfaces.md), and builds on [issue 580](https://github.com/simon-ai-labs/selvage/issues/580) and [issue 567](https://github.com/simon-ai-labs/selvage/issues/567).
**The trusted model changes, for lists only:** `Decode.lean` replaces the calls on an enumerator (`markEach`) and refuses an image that goes through a list and can change one otherwise than by making it longer (`keepsLists`), `Paths.lean` checks the depth of the stack against the code of the assembly (`asDeep`), and `Model.lean` has four names for the members, without a meaning in `exec`.
The extractor describes three of them by IL. No axiom and not the lock changes, and no rule about code that was within the model before means anything else. For arrays nothing trusted changes.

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

**What Selvage did before, run on commit `cc07793`:**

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
5. **The two variables are found in the condition, not in the PDB.** For an array `LoopPlaces` takes them from `ldloc index; ldloc array; ldlen`, for a list from what decision 6 puts there. A wrong place gives a proof Lean does not accept (ADR-12, point 8). An array that is null reaches the condition and throws there, so what the frontend adds (decision 2) says nothing
   about one that is null.
6. **The enumerator of a list becomes the list and two numbers, in `Decode.lean`** (`markEach`). The variable of the enumerator holds the list, and two variables behind those of the method hold the number of entries gone through (`p`) and the length at the start (`c`). Each call is replaced by instructions that exist already, in the bytes it has:

   | IL | in the model |
   |---|---|
   | `callvirt GetEnumerator; stloc e` | `dup; callvirt GetEnumerator; stloc c; ldc.i4.0; stloc p; stloc e` |
   | `MoveNext` on `e` | `ldloc e; ldloc p; ldloc c; call MoveNext; dup; stloc p` |
   | `get_Current` on `e` | `ldloc e; ldloc p; call get_Current` |
   | `Dispose` on `e` | `pop` of the reference |

   The tokens stay those of the assembly. The methods with these tokens are bodies in IL in the extractor (`ProgramEach`), like those of [ADR-28](ADR-28-length-and-characters.md), [ADR-62](ADR-62-questions-for-a-key.md) and [ADR-63](ADR-63-any-and-all.md): `GetEnumerator(list)` is `Count`, and as an instance method it refuses null;
   `MoveNext(list, p, c)` throws `InvalidOperationException` if `Count` is not `c`, and is `p < c ? p + 1 : 0` otherwise (behind an interface it is 0 without an exception if `c` is 0); `get_Current(list, p)` is the entry `p - 1` of the indexer. `Count` and the indexer are those of ADR-14 and ADR-61.
   `exec` stays as it is, and with it the proofs about it: no struct that changes in place, no object that is written in the loop.
7. **Only the code C# writes for `foreach` has a meaning.** Everything else becomes an instruction that is no valid code in Lean, and `SEL1101` in the extractor:
   - No jump leads between the replaced instructions.
   - `get_Current` is asked only where the `brtrue` behind `MoveNext` on the same variable leads, and nothing else. In .NET an enumerator that has not moved gives `default`.
   - `MoveNext` stands in a `try` with a `finally` that is entered only directly behind a new enumerator in the variable, and the `leave` behind it leads out of that `try`. So nobody asks again after the end: in .NET the end stays, and the 0 here would begin anew.
   - The variables of the enumerator and of the two numbers occur nowhere else. A copy, a parameter or a result of the type of an enumerator has no description at all.
   - The replacement needs up to two places more on the stack between the instructions. At those of the assembly itself Lean still asks for the depth their header allows, because .NET refuses a method that goes deeper.
8. **A list that got longer ends the loop in `InvalidOperationException`, and a program that can change one in another way is refused as a whole.** See below.
9. **What becomes trusted:** the replacement and its conditions in `Decode.lean`, the three bodies in IL, the assemblies and signatures of the members, as in A20, and for the interface one more sentence in A44: `GetEnumerator` gives the entries the indexer gives, in this order, and neither it nor `Dispose` does anything else.
   An assembly with a type that implements one of the interfaces of A44, or that derives from one of another assembly and names `IEnumerable<T>` anew, is refused.
10. **A clause can speak about the entries gone through:** `xs.Take(passed).All(x => x <= most)` and `xs.Take(passed).Any(...)`. That is the bound of [ADR-12](ADR-12-exceptions-and-loops.md), point 14, and nothing of it is new. A search that returns a position needs a counter of the method, because `passed` is only in the clause, and the invariant says `at == passed`.
    Then the loop reads the entry at the one variable and the rule names it at the other. So the proof search adds for two reads of the same array or list: the positions differ, or what stands there is the same (`Fact.moved` in `Instances.lean`). Lean proves that from the meaning; nothing trusted changes.

## Why a changed list cannot slip through

The model has no counter of changes. So it has to be shown that no run of the model goes on where .NET throws.

- **`MoveNext` compares the length with the one at the start**, at every call and before it looks at the position, as .NET compares its counter. That is exact as long as a list only gets longer: one that was changed has more entries than before, and no later change can hide it. In .NET the enumerator of an empty list behind an interface is one object for all lists and knows nothing of this one, so there it
  ends without an exception.
- **Lean refuses an image that has an enumerator of a list and a member that changes one in another way** (`Image.keepsLists`, read by `load`), and so does the extractor with `SEL1101` (`ProgramEach.Changed`). A replaced entry, `RemoveAt`, `Clear` or `Reverse` can leave the length as it was or bring it back, and .NET throws. The image has the table of all members of .NET the program uses. So this holds
  for the loop, for every method it calls, for delegates and for other names of the list. To look only into the loop would not be enough.
- **A new member has to say on which side it is.** `External.changesList` in Lean names every member and has no case for all others, so it does not compile with one more. `ProgramEach.Changed` has the list of those that are allowed, and counts any other as one that is not; a test goes through all of them.
- The generated `sequenceAdd` of a query appends to a new sequence; it is conservatively treated as a list change when a program also uses `foreach` over a list. A method of .NET without a description is `opaque` and has no result, so a run that comes to one is stuck and proves nothing. The ordinary store to entries, `storeEntry`, has a result only for an array.
- **What is to do when [issue 573](https://github.com/simon-ai-labs/selvage/issues/573) (its ADR-81) meets this.** It brings `listNew`, `listAdd` and `listSet`. In `External.changesList` the first two are `false` (`listAdd` only makes a list longer) and `listSet` is `true`. In `ProgramEach.Keeping` stand `ListNew` and `ListAdd`, and not `ListSet`.
  Then `foreach (var x in xs) ys.Add(x)` is a program of the model, and `xs.Add(x)` ends in the exception. An example in Lean has to show that an image with `listSet` and an enumerator is refused, and one with `listAdd` is not. Any later member that makes a list shorter or replaces an entry is `true`.
- **Behind the interface** the caller can pass a list the method also has as a `List<T>`. A44 excludes that it changes during the call, and a change by the method is noticed or refused like any other.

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
- *Without the length at the start*, refusing every program that goes through a list and changes one. Needs one variable less, but would refuse the most common use of the two together, `foreach (var x in xs) ys.Add(x)`.

**Lists of tuples** need nothing of their own: `foreach (var (n, open) in xs)` reads the entry and its parts, and is proven where a clause of the rule says something about the entries ([ADR-78](ADR-78-tuples.md), decision 6).

## Limits that stay

- `foreach` over a string, a span, a set, a dictionary, an `IEnumerable<T>`, an `IReadOnlyCollection<T>`, an array with two dimensions and any other sequence; a list with other entries than `int`, `long`, an enum over them, `string` or a sealed class of the assembly; `await foreach`.
- Without `Spec.Invariant` a rule stays open, as for any loop, and so does one about a method that calls another one with a loop or has a loop inside of another one.
- A loop that changes an object of the caller, or that comes after such a change, as for any loop with an invariant ([ADR-12](ADR-12-exceptions-and-loops.md)). The same change after the loop is proven, and so is one to an object that the method made before it.
- A program that goes through a list and can change one in another way than with `Add`, whichever list it is. Until issue 573 arrives that is every program that changes a list.
- An enumerator that is used by hand, if the compiler does not write the code of `foreach` for it.
- A condition about entries names a parameter, in an invariant also a local variable, and no list in a field, as everywhere ([ADR-73](ADR-73-conditions-over-entries.md)). It knows `int`, `long`, enums over them and sealed classes, and no strings. An invariant cannot say how many of the entries gone through meet a condition, only a bound of that number, and nothing about a sum but a bound.

## How it was checked

- `ForeachFactsTests` holds the table above for the IL, the names in the PDB, and eight kinds of change to a list, directly and behind the interface. These are facts about C# and .NET and were true before.
- `LoopClauseTests` has what a clause of a `foreach` means and where what is refused, `LoopPlacesTests` where the two variables are.
- **The model against .NET:** `ProgramModelTests` runs 14 methods with `foreach` in the model and on the .NET runtime, compiled with and without optimization, over arrays, over `List<T>`, and behind `IReadOnlyList<T>` with a list and with an array there. They end alike: null, no entry, an entry that is null, an overflow, `break`, `return` and an exception in the loop, two loops one after the other and
  one inside the other, a method with a loop that is called, and another list in the variable during the loop.
- **Refused code:** `ConformanceExamples.lean` has one method in the bytes C# writes and seven changes to them that no compiler makes, a header that allows one place less on the stack, a missing variable for the number, and enumerators that are asked again after their end. `ProgramEachTests` has the same changes for the extractor, and enumerators used by hand in C#.
- **A list that got longer:** `ProgramEachTests` runs the IL that stands for `MoveNext` next to the enumerators of .NET, for lists with up to three entries and one more before any question, directly and behind the interface. `ConformanceExamples.lean` has `MoveNext` with another length than at the start.
- **With the real prover** (`LoopRuleTests`), for an array, a `List<int>` and an `IReadOnlyList<int>`: three right rules are proven, a wrong one is refuted with an input at its line, and one with a wrong invariant stays open. Rules over strings, over objects of the assembly, over a list in a field and with two loops are proven. Six methods that change the list in the loop, also in a called method and under
  another name, are not proven to return.
- **The entries gone through** (`LoopRuleTests`), for an array, a `List<int>` and an `IReadOnlyList<int>`: whether all entries meet a condition, whether one does, a search that returns the entry, a search that returns its position, the largest entry, and a number with a bound are proven. For each a wrong method is refuted with an input at the line of its clause, and five wrong invariants
  leave the rule open. A `foreach` after or with a change to an object of the caller stays open, and is proven with the change behind it. The same with entries that are objects and can be null, and next to `Spec.Throws`. `samples/Programs/Readings.cs` has three of them, and each is refuted with one defect.
- `ConformanceExamples.lean` checks that Lean refuses the generated query append alongside a list enumerator. Other members that change a list are not described; issue 573 has to add their examples.

A program that combines `foreach` over a list with a query ending in `ToArray` or `ToList` is refused: the generated append can change a list, and the check does not distinguish the new list from another one.
