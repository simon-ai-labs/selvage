# ADR-61 - Lists in fields and behind an interface

**Status:** accepted and implemented (2026-12-31). Extends [ADR-14](ADR-14-lists-comparers-any-order.md) and [ADR-29](ADR-29-new-arrays.md). **The trusted model changes:** the extractor takes `IReadOnlyList<T>` and `IReadOnlyCollection<T>` for a list,
the indexer in `Model.lean` says which exception an index outside ends in, and in `Rule.lean` a step to the length or to an entry works for a list as for an array. No axiom and not the lock changes. There is a new assumption, A44.

## Context

`Count` and the indexer were described for a `List<T>` that is a parameter. A list in a field could not be named in a clause, `Count` of a list in a clause was `SEL1002`, a parameter of type `IReadOnlyList<int>` was `SEL1009`, and every call through the interface `SEL1101`
([issue 117](https://github.com/simon-ai-labs/selvage/issues/117)). An exception of an instruction that reads an entry was never proven, for arrays and for lists.

## Decision

1. **A list is read like an array, everywhere.** `Count` and `list[0]` with a constant index from 0 to 255 are the steps of ADR-29 in a clause, for a parameter and for a field, in `Spec.Requires`, `Spec.Ensures`, `Spec.Throws` and in `Spec.Old`.
   The entries are `int`, `long`, an enum over them, `string` or a sealed class of the assembly.
2. **Behind `IReadOnlyList<T>` and `IReadOnlyCollection<T>` the model takes a list for granted.** Any class can implement these interfaces, and one could count differently at every call. So this is an assumption about the caller (A44): the object answers like a list. It has a number of entries that is not negative,
   and each question is answered the same way during the call. A `List<T>`, an array, an `ImmutableArray<T>`, a `ReadOnlyCollection<T>` over one of them and what C# makes for `[a, b]` do so.
3. **If a type of the verified assembly names one of the two interfaces as its own, no such call is described** (`SEL1101`). Then the object can be one of the assembly, and its code would have to be looked at. The classes C# writes for collection expressions do not count.
4. **The exception behind the interface has no name.** For an index outside, `List<T>` and an array throw `ArgumentOutOfRangeException`, and the class C# makes for `IReadOnlyList<int> x = [1]` throws `IndexOutOfRangeException`. Lean says `other` there, as for an exception the model does not follow: a rule cannot prove with
   `Spec.Throws` which one it is, and a `catch` of a certain type stays open. That the method does not throw at all is proven where the index lies inside.
5. **An exception of reading an entry can be proven.** For arrays and for lists the automation now follows both ways: null (`NullReferenceException`), an index outside (`IndexOutOfRangeException` for an array, `ArgumentOutOfRangeException` for a `List<T>`), and the entry. It does so only where the rule names an exception or the code has a handler,
   because each way costs a goal. That was a limit of ADR-29. Only the search for proofs and its soundness proof (`Outcomes.lean`) change for it.

## Limits

- In the method an entry can be read at any position since [issue 580](https://github.com/simon-ai-labs/selvage/issues/580) ([ADR-12](ADR-12-exceptions-and-loops.md), point 13). In a clause the index can be a parameter, a field or the result ([ADR-79](ADR-79-entries-at-a-position.md)). A list as a result is possible since [ADR-76](ADR-76-lists-as-a-result.md). Changing a list stays outside. `foreach` is described in [ADR-80](ADR-80-foreach.md).
- An array that is handed on as `IReadOnlyList<T>` inside of the verified code goes on as an object, but nothing is known about its entries through the interface: the rule stays open (`SEL3001`).
- **An array behind the interface counts as an object of its own.** If the caller passes the same array also as `int[]`, the model says that these are two objects. A44 excludes that. No rule is proven today that would need it: a store into an array of the caller stays open, and so does a comparison of the two references.
- `IList<T>`, `ICollection<T>` and lists of `object` or other numbers stay outside. Lists of open classes, structs and tuples came with [ADR-77](ADR-77-more-sequences-and-entries.md). `Contains` of a list, sets and dictionaries came with [ADR-62](ADR-62-questions-for-a-key.md).
- The search for counterexamples puts a `List<T>` behind the interface, with up to three entries.

## How it is checked

- `ProgramModelTests` runs the methods over lists a second time with `IReadOnlyList<T>`, with a list and with an array behind it, in the model and on the .NET runtime, compiled with and without optimization. Another test shows the exceptions of point 4.
- `ProgramRuleTests` proves and refutes rules with the real prover, among them both exceptions, and shows what stays open.
- Unit tests: how a clause is bound and what is refused where, which calls are described, and the neighbours: `IList<T>`, `ICollection<T>`, a class and an interface of the assembly behind the interface.
- `samples/Programs/Baskets.cs`: a list in a field, texts behind an interface and an exception for an article that is not there, proven, and refuted without the question whether there is one.
