# ADR-77 - `IEnumerable<T>`, `ImmutableArray<T>` and more types of entries

**Status:** accepted and implemented (2027-01-01). Part of [issue 571](https://github.com/simon-ai-labs/selvage/issues/571). Carries out [ADR-70](ADR-70-sequences.md) and extends [ADR-61](ADR-61-lists-in-fields-and-interfaces.md), [ADR-63](ADR-63-any-and-all.md) and [ADR-78](ADR-78-tuples.md).
**The proof library, the axioms and the lock are unchanged.** What is trusted in C# grows: the extractor takes an `IEnumerable<T>` that is passed for a list (assumption A50) and describes members of `ImmutableArray<T>` of .NET (assumption A51).

## Context

A parameter of the type `IEnumerable<T>` or `ImmutableArray<T>` was `SEL1009`, and so was a list of structs or of a class that is not `sealed`. Strings were refused in a condition over entries, and a loop over a list of tuples stayed open (ADR-78).

## What was read and compared

In the sources of .NET 11.0.0:

- [`ImmutableArray_1.Minimal.cs`](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Collections.Immutable/src/System/Collections/Immutable/ImmutableArray_1.Minimal.cs) and
  [`ImmutableArray_1.cs`](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Collections.Immutable/src/System/Collections/Immutable/ImmutableArray_1.cs): the struct has one field, the array. `default` has null there. `Length`, `IsEmpty` and the indexer touch the array and end in
  `NullReferenceException` for the one of `default`; an index outside ends in `IndexOutOfRangeException`. `IsDefault` and `IsDefaultOrEmpty` throw nothing. `==` and `!=` ask whether both have the same array, not the same entries.
- [`ImmutableArrayExtensions.cs`](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Collections.Immutable/src/System/Linq/ImmutableArrayExtensions.cs): C# takes `All` and `Any` of this class and not those of `Enumerable`. They look at the array first, so `default` is a `NullReferenceException` also if the
  condition is null, and then at the condition (`ArgumentNullException`). There is no `Count` with a condition.

`ProgramModelTests` runs the same compiled methods in the model and on the runtime.

## Decision

1. **An `IEnumerable<T>` that is passed is a list of the model,** as `IReadOnlyList<T>` is since ADR-61. The model describes `All` and `Any` with a condition on it, in the method and in a clause, and asking twice reads the same entries twice. The methods of [ADR-74](ADR-74-searches.md) (`Any()`, `Count`, `First`, `FirstOrDefault`) take it as they take a list. That it is finite, yields the same entries in the same order each time, throws nothing and does nothing anybody can see is an
   assumption about the caller (A50).
2. **If a type of the verified assembly is an `IEnumerable<X>` where `X` converts to `T`, the method is refused** (`SEL1101`, and the message names the type). That includes the classes C# makes for `yield`. Otherwise the object could be one of the assembly, and its code would count. Not counted are the classes C# writes for collection expressions.
3. **A query that the method makes** (`Where`, `Select`) is read since [ADR-75](ADR-75-queries.md) where `ToArray` or `ToList` ends it, and refused everywhere else. Refused is `foreach` over an `IEnumerable<T>`. Something else that is put in the place of the parameter, such as a set, is an object of which nothing is known.
4. **An `ImmutableArray<T>` is the reference to its array,** and the one of `default` is null. ADR-70 planned a struct with one field. The reference says the same, because the struct has nothing else: a copy is the same reference, and `==` compares references. So the rows of ADR-29 for arrays serve a parameter and a field without a change in Lean.
   Described are `Length`, `IsEmpty`, `IsDefault`, `IsDefaultOrEmpty`, `==`, `!=`, the indexer, and `All` and `Any` with a condition, as IL with tokens of their own.
   The extractor keeps the two types apart: an array never goes where an `ImmutableArray<T>` is wanted, and never the other way round.
5. **Entries of a list, an `IEnumerable<T>` or an `ImmutableArray<T>` can be objects of a class that is not `sealed`.** An entry may then be of a class nobody knows, and two entries may be the same object; the model says both for a parameter already. An **array** of such a class stays refused: a `Base[]` can be a `Derived[]`.
6. **Entries can be structs and tuples of the assembly,** in the same three. For the model such an entry is a reference and could be null. .NET has no such null. **A rule with `All` or `Any` over the list therefore has one more precondition that nobody has to write:** each entry, and each struct inside of it, is there. It is written into the
   statement Lean proves, once for each list, and nothing in the proof search takes it for granted. It excludes no input that .NET can have. With a constant index it is the precondition of ADR-78 for this one entry.
   **Without such a clause nothing is assumed**, and a loop or a condition of the method that reads the entries stays open, also if a clause has a condition about the list that is returned.
   A method can return a list of structs as it can return one of tuples ([ADR-76](ADR-76-lists-as-a-result.md)).
7. **A condition in a clause can ask strings:** `xs.Any(x => x == name)`, `x != null`, a literal and, behind a question for null, `x.Length`. The comparison is the one a clause has for strings already.

## Limits

Refused, each with the reason:

- **Strings in the condition of the code** (`names.Any(x => x == name)` in the method, `SEL1101`). A string is not an object like others for the model: it does not say which strings are the same object. A delegate may take an object where its method takes a string, so `Paths.lean` lets no string go through a delegate and `Model.lean` none to a comparer. To allow it, both trusted files
  would need a check that the delegate and its method agree about what is a string. Write a loop.
- **Arrays of structs and of tuples.** They are read with `ldelem` and `ldelema` and the type, and the second one gives an address into the array, which can change an entry in place.
- **`xs[i]` of an `ImmutableArray<T>` of strings, structs or tuples in the code.** The indexer is described once for an array of references, and the check of paths would take a string or a struct for an object.
- **Making an `ImmutableArray<T>`** (`[1, 2]`, `Create`, `ToImmutableArray`, a builder), boxing it, `As`, its enumerator and every other member.
- **`IEnumerable<T>` and `ImmutableArray<T>` as a result, and `IEnumerable<T>` in a field.** What is returned or kept as `IEnumerable<T>` can be a query that runs later. An `ImmutableArray<T>` is not made anywhere in the model.
- **A list of objects of a class that is not `sealed` as a result.** [ADR-76](ADR-76-lists-as-a-result.md) rests on the fact that no list with another type of entry can be behind an interface, which holds for numbers, strings, structs and sealed classes only. In a returned list of structs or tuples nothing says that an entry is not null, because a precondition knows no result: a clause about the same list as a parameter says it, and without one the rule stays open.
- **`SequenceEqual` in a program that takes an `IEnumerable<T>`.** For two lists .NET compares the lengths first. Otherwise it calls the comparer before it knows that one is longer, and the model does not follow that.
- **`foreach`** over the new sequences, which is [#572](https://github.com/simon-ai-labs/selvage/issues/572), and what [ADR-75](ADR-75-queries.md) leaves of LINQ.
- **`Count`, `First` and `FirstOrDefault` of ADR-74 with entries that are structs or tuples, in the method.** `FirstOrDefault` returns zeros without a match, and the model would return null. A clause can count such entries. `ImmutableArray<T>` has an `Any()` and a `First` of its own, which are not described, and for `Count` C# boxes it.
- Entries that are a `Nullable<T>`, `bool`, `short`, `decimal`, `double` and the like, `object`, and interfaces.

- A virtual call on an entry of an open class, as on a parameter. A field and a method that is not virtual work.

Open, not refused:

- A literal in a condition over strings, `xs.Any(x => x == "big")`, if a loop in the method compares with the same literal. With a parameter in its place it is proven.
- `Spec.Throws` beside a condition over entries (ADR-63).

**The same object under two types.** A caller can pass one list as `List<T>` and as `IEnumerable<T>`, or an array that is also in an `ImmutableArray<T>`. A50 and A51 exclude it, as A44 does for an array. No rule is known that is proven for that reason: that two such parameters are not the same object stays open, and so does a store into an array of the caller.

## Considered

- **A struct with one field for `ImmutableArray<T>`,** as ADR-70 planned it. Each parameter would need the hidden precondition of decision 6, and each read one step more, for the same meaning.
- **Saying in the model that an entry that is a struct is not null.** It changes `World.Ok`, which is trusted, and is a statement about every list of every program. A precondition of the one rule stands where everybody can read it.

## How it is checked

- `ProgramModelTests.MoreSequencesBehaveInTheModelAsOnTheRuntime` compares the model with .NET, compiled with and without optimization: a list and an array behind `IEnumerable<T>`, `ImmutableArray<T>`, entries that are numbers, objects of an open class and structs, null and `default`, no entries, a condition that throws, the same sequence twice, and how often a condition is called.
- `SequenceRuleTests` proves right rules with the real prover, refutes wrong ones with an input at their line, and shows what is refused. `TupleRuleTests` has the loop that is proven with a condition and stays open without one.
- `PredicateContractTests` has what a clause means, the hidden precondition and the exact place of every refusal; `ProgramExtractorTests` the described calls and their neighbours.
- `samples/Programs/Intake.cs`: four rules, proven, and refuted with one defect each.
