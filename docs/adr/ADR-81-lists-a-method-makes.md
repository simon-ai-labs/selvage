# ADR-81 - Lists a method makes and fills

**Status:** accepted and implemented (2027-01-01). Extends [ADR-12](ADR-12-exceptions-and-loops.md), [ADR-14](ADR-14-lists-comparers-any-order.md), [ADR-29](ADR-29-new-arrays.md) and [ADR-61](ADR-61-lists-in-fields-and-interfaces.md). **The trusted model changes:** `Model.lean` has three more members of .NET, `listNew`, `listAdd` and `listSet`,
and the extractor recognises them. No axiom and not the lock changes, and no rule about code that was within the model before means anything else.

## Context

A list could be read, and every method that made or changed one ended in `SEL1101` at `List<T>::.ctor` ([issue 573](https://github.com/simon-ai-labs/selvage/issues/573)). The model already had what is needed: a list is an object on the heap with entries, and a store changes the entries of an array.

## Decision

1. **Four members are described:** `new List<T>()`, `new List<T>(int)`, `Add` and the indexer, writing. `Count` and the indexer, reading, were there. Collection initializers such as `new List<int> { a, b }` consist of them. The entries are those of ADR-61: `int`, `long`, an enum over them, `string` or a sealed class of the assembly.
2. **They are members of the model and not IL around existing ones.** An array cannot grow and no instruction makes a list, so nothing that was there could say what `Add` does. Writing `List<T>` down as the class with its array, its size and its version would have given two kinds of list, one from the caller and one from the method.
3. **What they do was read in [`List.cs`](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Collections/Generic/List.cs) of dotnet/runtime, tag `v11.0.0`** (the runtime reports `11.0.0-rtm.26529.118+297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f`).
   An index that is negative or not below `Count` ends in `ArgumentOutOfRangeException` before anything is changed, also where it equals `Count` and there is room. A negative capacity does the same. A null reference ends in `NullReferenceException`, after the value and the index were computed.
4. **Capacity and version are not in the model, because nothing described can see them.** The capacity decides when .NET copies the array inside; entries and `Count` are the same afterwards. `Capacity`, `EnsureCapacity`, `TrimExcess` and `AsReadOnly` stay `SEL1101`.
   The version is read only by enumerators; for `foreach` the length takes its place ([ADR-80](ADR-80-foreach.md)), see the limits.
5. **A list of 2147483591 entries (`Array.MaxLength`) does not grow,** and a larger capacity is not made: .NET ends in `OutOfMemoryException` there, and the model has no next step. Below that the memory is assumed to suffice (A27).
6. **A list that leaves the method is not refused; the model makes it right.** A list is an address on the heap, and a variable, a field, an entry, a captured variable and a parameter hold that address. So a change through one name is a change for all, and there is no place where a check could be forgotten. Code that is not described cannot receive the list,
   because a program that calls such code is `SEL1101` as a whole.
7. **Nothing is proven about a method that changes a list that was there before the call.** It may be the same as another one of the caller. The proof search follows `Add` and the indexer, writing, only for an object made during the call, and has no next step for another one. Such a rule stays open (`SEL3001`), as for a store into an array of the caller. A wrong one is still refuted.
8. **`Contains` and a change do not go together.** ADR-62 gives a list one answer about a key for the whole run (A45). A program that calls `List<T>.Contains` and changes a `List<T>` with the same entries is refused (`SEL1101`), wherever the two stand and whichever lists they are. Lists with other entries cannot be the same list and do not matter.
9. **A comparer that changes a list while `SequenceEqual`, `Any` or `All` reads it** has no next step in the model, as since ADR-29 for an array. .NET goes through the entries of the start, and nothing is proven about that.
   **The loops that ADR-70 (issue 566) describes need the same when they arrive:** `Count(p)`, `First(p)`, `Where` and the others read the length once, so a function that changes the length of the list being gone through has to be refused or to have no next step, and never gets a meaning. Nothing of this issue ensures that for them.

### In a loop

10. **A list that a loop fills has another length in each round, so the state at the head holds the length as an unknown number.** With [issue 580](https://github.com/simon-ai-labs/selvage/issues/580) the objects made before the loop have a shape there. An object with fields and an array have the same fields and the same number of entries in every round. For a list whose length is not
    the same at every arrival there is one more shape, `Made.grown`: a length, and the first entries. That every arrival has it is shown by Lean, also that the length is from 0 to 2147483591; nothing about it is assumed. What is not in the shape is not known in the round, and only an invariant says it: `list.Count == i`, or `i == 0 || list[0] == a`.
11. **So many first entries are followed as the clauses at the loops name, at most eight.** Without a clause about an entry only the length is followed. Each entry that is followed makes `Add` ask whether it is the one that is added, so many of them would multiply the paths. A place behind the last entry has a value in the shape that says nothing, and reading it needs the proof that the list is longer.
12. **`Add` needs the proof that the list is not full** (point 5). Without a loop the number is in the code; in a loop it has to follow from the invariant and from `Spec.Requires`, for example `n <= 1000000`. A counter that goes up to `int.MaxValue` leaves the rule open, and rightly: that list cannot be made.
13. **Two names stay right in a loop for the reason of point 6.** A variable, a field or an entry with the list is a slot that holds the same object at every arrival, which is shown too. The indexer, writing, works in a loop also at a position that is no constant, if it is shown to be inside; the entries that are followed are compared with the position.
14. **`SequenceEqual` with a comparer has no next step while such a list exists.** Its rule says that the comparer leaves every list as it was, and from a list of which only the first entries are known that cannot be read off.

15. **`foreach (var x in xs) ys.Add(x)` needs nothing more.** That `ys` is not `xs` is not assumed and not asked either: a list made in the run is an address behind the heap the caller handed over, and everything of the caller is an address in it. So the search has two kinds of names for them (`.new` and `.loc`), and `Rep` says that the objects of the caller stay as they were.

`Model.lean` does not change for this part: what a program does was there, and only the search and its proof of correctness are new (`SObj.grown`, `changeGrownVC_sound`, `made_sound`).

## Limits

- **No statement about every entry,** as "each entry is positive" or "entry `i` is `i`", and so nothing about an entry that no clause names with a constant index. That needs a clause over all entries ([issue 567](https://github.com/simon-ai-labs/selvage/issues/567)).
- An entry of a list that a loop has filled is not read at a position that is no constant, not even where the value does not matter; `list[list.Count - 1]` stays open.
- No object made in a round, as in `list.Add(new Item())` ([ADR-12](ADR-12-exceptions-and-loops.md)), and no list made in a round. An object of the run has the address behind the heap of the caller that its number says. After rounds that each leave an object behind, that is right only for those made before the loop, so the address would need an unknown gap, in `SVal.den`, `Rep` and every proof about `new`. Objects that were there before go in. The ninth entry and those after it cannot be named in an invariant.

- No list as a result, and no clause that names one ([issue 570](https://github.com/simon-ai-labs/selvage/issues/570)). The rule is about values that are read from the list.
- Without a loop that fills the list an entry is read and replaced at a constant index. At any other one only the exception is proven, where the rule admits no index inside.
- Every other member, such as `Insert`, `Remove`, `Clear`, `AddRange` and `Sort`, and a collection expression with entries (`[a, b]`), which C# fills through `CollectionsMarshal`, is `SEL1101`.
- **A program with `foreach` over a list that also replaces an entry is refused as a whole** (`SEL1101`), whichever lists they are, by Lean (`Image.keepsLists`) and by the extractor. In .NET every `Add` and every replaced entry changes the version, and the next `MoveNext` throws `InvalidOperationException`. The model compares the length with the one at the start. It notices each `Add`, because a list never gets
  shorter here, and not a replaced entry ([ADR-80](ADR-80-foreach.md)). A version in each list would be exact and admit more programs, but makes every list of every proof larger.
- No `foreach` over a list the method made itself, because its entries are not read at a position that is no constant.
- **An entry that a loop has copied is not known to be the one it was copied from.** With `foreach (var x in xs) ys.Add(x)` the clause `passed == 0 || ys[0] == xs[0]` stays open: the entry at the position of the loop and the one at the constant index 0 are two unknown numbers, also where the position is 0. `ys[0] == a` for a value `a` that does not depend on the position is proven.
- **A list that a lambda captures cannot be named in `Spec.Invariant`,** so `Add` in a loop stays open for it. The compiler moves such a variable into an object of its own, and no variable of the method is left that the clause could mean. Without a loop, and with a method in place of the lambda, it works.
- C# writes a member called on the new object itself, as in `new List<int>().Count`, without the check for null (`call` instead of `callvirt`). That is `SEL1101` too; with a variable it works.

## How it is checked

- Lean proves that the search for proofs follows the model (`Sound.lean`, `Correct.lean`, `Outcomes.lean`) and that renumbering the tokens changes nothing (`Renaming.lean`). `ConformanceExamples.lean` has small programs with a true rule that is proven, a false one beside it that is not, and code no compiler writes.
- `ProgramModelTests` runs 53 methods in the model and on the .NET runtime, compiled with and without optimization: two names, a list in a field, in an object in an array or a list, in a closure and behind an interface, null for the list and for an entry, each index around the ends, each kind of capacity, the order in which .NET looks at value, null and index, and lists that loops fill, read and change.
- `OwnListTests` proves 35 rules with the real prover, 17 of them about a list in a loop, and three more about a list that `foreach` fills, each over an array, a `List<int>` and an `IReadOnlyList<int>`. It refutes 9 wrong ones with an input at their line, 3 of them about a loop, and one more for each of the three forms of `foreach`. It shows that a list of the caller, an invariant that is wrong or says too little, a list that may be full and the limits above stay open.
- Unit tests: which members are described with which types, and the neighbours that are not.
- `samples/Programs/Rounds.cs`: one list with two names, proven, and refuted where the second name is a copy; and a list that a loop fills, proven, and refuted where the first entry is another one.
