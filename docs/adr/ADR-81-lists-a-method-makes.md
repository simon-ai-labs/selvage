# ADR-81 - Lists a method makes and fills

**Status:** accepted and implemented (2027-01-01), for code without a loop. Extends [ADR-14](ADR-14-lists-comparers-any-order.md), [ADR-29](ADR-29-new-arrays.md) and [ADR-61](ADR-61-lists-in-fields-and-interfaces.md). **The trusted model changes:** `Model.lean` has three more members of .NET, `listNew`, `listAdd` and `listSet`,
and the extractor recognises them. No axiom and not the lock changes, and no rule about code that was within the model before means anything else.

## Context

A list could be read, and every method that made or changed one ended in `SEL1101` at `List<T>::.ctor` ([issue 573](https://github.com/simon-ai-labs/selvage/issues/573)). The model already had what is needed: a list is an object on the heap with entries, and a store changes the entries of an array.

## Decision

1. **Four members are described:** `new List<T>()`, `new List<T>(int)`, `Add` and the indexer, writing. `Count` and the indexer, reading, were there. Collection initializers such as `new List<int> { a, b }` consist of them. The entries are those of ADR-61: `int`, `long`, an enum over them, `string` or a sealed class of the assembly.
2. **They are members of the model and not IL around existing ones.** An array cannot grow and no instruction makes a list, so nothing that was there could say what `Add` does. Writing `List<T>` down as the class with its array, its size and its version would have given two kinds of list, one from the caller and one from the method.
3. **What they do was read in [`List.cs`](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Collections/Generic/List.cs) of dotnet/runtime, tag `v11.0.0`** (the runtime reports `11.0.0-rtm.26529.118+297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f`).
   An index that is negative or not below `Count` ends in `ArgumentOutOfRangeException` before anything is changed, also where it equals `Count` and there is room. A negative capacity does the same. A null reference ends in `NullReferenceException`, after the value and the index were computed.
4. **Capacity and version are not in the model, because nothing described can see them.** The capacity decides when .NET copies the array inside; entries and `Count` are the same afterwards. The version is read only by enumerators. `Capacity`, `EnsureCapacity`, `TrimExcess`, `AsReadOnly` and `foreach` stay `SEL1101`.
   An enumerator would read the version; see the limits.
5. **A list of 2147483591 entries (`Array.MaxLength`) does not grow,** and a larger capacity is not made: .NET ends in `OutOfMemoryException` there, and the model has no next step. Below that the memory is assumed to suffice (A27).
6. **A list that leaves the method is not refused; the model makes it right.** A list is an address on the heap, and a variable, a field, an entry, a captured variable and a parameter hold that address. So a change through one name is a change for all, and there is no place where a check could be forgotten. Code that is not described cannot receive the list,
   because a program that calls such code is `SEL1101` as a whole.
7. **Nothing is proven about a method that changes a list that was there before the call.** It may be the same as another one of the caller. The proof search follows `Add` and the indexer, writing, only for an object made during the call, and has no next step for another one. Such a rule stays open (`SEL3001`), as for a store into an array of the caller. A wrong one is still refuted.
8. **`Contains` and a change do not go together.** ADR-62 gives a list one answer about a key for the whole run (A45). A program that calls `List<T>.Contains` and changes a `List<T>` with the same entries is refused (`SEL1101`), wherever the two stand and whichever lists they are. Lists with other entries cannot be the same list and do not matter.
9. **A comparer that changes a list while `SequenceEqual`, `Any` or `All` reads it** has no next step in the model, as since ADR-29 for an array.

## Limits

- No loop: a loop whose method makes an object stays open ([ADR-12](ADR-12-exceptions-and-loops.md)). [Issue 580](https://github.com/simon-ai-labs/selvage/issues/580) is about that.
- No list as a result, and no clause that names one ([issue 570](https://github.com/simon-ai-labs/selvage/issues/570)). The rule is about values that are read from the list.
- An entry is read and replaced at a constant index. At any other one only the exception is proven, where the rule admits no index inside.
- Every other member, such as `Insert`, `Remove`, `Clear`, `AddRange` and `Sort`, and a collection expression with entries (`[a, b]`), which C# fills through `CollectionsMarshal`, is `SEL1101`.
- **A condition for `foreach` over a list ([issue 572](https://github.com/simon-ai-labs/selvage/issues/572)), which that issue has to enforce.** `foreach` over a `List<T>` is `SEL1101` today, so nothing is wrong yet. In .NET every `Add` and every replaced entry changes the version, and the next `MoveNext` throws `InvalidOperationException`.
  A model that compares the length with the one at the start notices each `Add`, because a list never gets shorter here. It does not notice a replaced entry, also of the same value. So a program that has both an enumerator of a list and `listSet` has to be refused as a whole (`SEL1101`), and by Lean as well as by the extractor:
  where Lean reads the image (`load`), which has the table of all members of .NET the program uses. To look only into the loop is not enough, because a called method can change the list under another name. A version in each list would be exact and admit more programs, but makes every list of every proof larger.
- C# writes a member called on the new object itself, as in `new List<int>().Count`, without the check for null (`call` instead of `callvirt`). That is `SEL1101` too; with a variable it works.

## How it is checked

- Lean proves that the search for proofs follows the model (`Sound.lean`, `Correct.lean`, `Outcomes.lean`) and that renumbering the tokens changes nothing (`Renaming.lean`). `ConformanceExamples.lean` has small programs with a true rule that is proven, a false one beside it that is not, and code no compiler writes.
- `ProgramModelTests` runs 38 methods in the model and on the .NET runtime, compiled with and without optimization: two names, a list in a field, in an object in an array or a list, in a closure and behind an interface, null for the list and for an entry, each index around the ends, each kind of capacity, and the order in which .NET looks at value, null and index.
- `OwnListTests` proves 18 rules with the real prover, refutes 6 wrong ones with an input at their line, and shows that a list of the caller stays open.
- Unit tests: which members are described with which types, and the neighbours that are not.
- `samples/Programs/Rounds.cs`: one list with two names, proven, and refuted where the second name is a copy.
