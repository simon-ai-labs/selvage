# ADR-78 - Tuples

**Status:** accepted and implemented (2027-01-01). The proof library, the axioms and the lock are unchanged. What is trusted in C# grows: the extractor describes `System.ValueTuple` of .NET (assumption A24).

## Context

A method that returns two values without a type of its own returns a tuple, such as `(int Count, string? Problem)`. Every one was `SEL1009`, as a parameter and as a result
([issue 579](https://github.com/simon-ai-labs/selvage/issues/579)). [ADR-70](ADR-70-sequences.md) expected that the structs of [ADR-23](ADR-23-structs.md) are enough and left open what the compiler writes for `==`.

## What was read and looked at

- [`ValueTuple.cs`](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/ValueTuple.cs) of .NET 11.0.0: `ValueTuple<T1, T2>` to `ValueTuple<T1, ..., T7>` are structs with the public fields
  `Item1` to `Item7` and nothing else, and the constructor stores its arguments there in this order. `ValueTuple<T1, ..., T7, TRest>` has another tuple in the field `Rest`.
- [Tuple equality](https://github.com/dotnet/csharplang/blob/main/proposals/csharp-7.3/tuple-equality.md) of C# 7.3: both operands are evaluated first, from left to right; then the parts are compared from left to right, each pair with the
  `==` of its types, until one differs. The names of the parts do not count.
- The IL of the pinned compiler, with and without optimization: `==` and `!=` copy both operands into variables and compare part by part with `ldfld` and the comparison of the part (`ceq` or a branch, `String.op_Equality`, `Decimal.op_Equality`,
  `GetValueOrDefault` and `HasValue` of a `Nullable<T>`). A nested tuple is read with two `ldfld`. No method of `ValueTuple` is called. `default` is `initobj` with the type of the tuple, `new` in a variable is a call of the constructor on its address, and a
  deconstruction reads the parts with `ldfld`.

## Decision

1. **A tuple is a struct of ADR-23.** Each list of part types is one class of the model with the fields `Item1` to `Item7` and a constructor that stores them. Lean sees the same tables as for a struct of the assembly, so no definition and no theorem changed.
   `default` is an object with zeros, and with zeros in the tuples inside it, and never null.
2. **Two to seven parts.** A part has any type a parameter of a rule can have, also another tuple, a struct, a `Nullable<T>`, a string, an array, a list or a set. Not `float` and `double`: a rule about objects has no numbers of this kind.
   One part that the model has no type for makes the whole tuple `SEL1009`, and the message names the part.
3. **The place of a part decides, never its name.** In the DLL the names stand in an attribute that nobody has to write truthfully. A clause names a part by `Item1` or by the name in the source, and Roslyn says which field that is (`CorrespondingTupleField`).
   The lambda of `Spec.Ensures` has to write the type as the method does: `((int Count, string? Problem) r) => ...`. Other names are `SEL1006`, because `(int Down, int Up)` in place of `(int Up, int Down)` would give another meaning to the same clause.
4. **`==` and `!=` in a clause are the same comparison part by part.** Strings, `Nullable<T>`, numbers of different width and nested tuples are compared as the clause compares them alone. A part that is written out and can fail, as in `(a / b, 1) == t`, fails for the whole
   comparison, also if an earlier part differs. Two parts that are objects, or structs of the assembly, have no comparison in a clause: compare the parts one by one.
5. **That a tuple is not null is a precondition nobody has to write.** For the model it is a reference and could be null. Each rule assumes for its parameters that it is not, as for a struct, and the same for every tuple and struct inside one. .NET has no such null,
   so nothing is lost by it.
6. **An entry of a list that is a tuple** (`List<T>`, `IReadOnlyList<T>`) is not null by the same reason. The rule assumes it for the entries that a clause names with a constant index, if the list has one there
   (`xs == null || xs.Count <= 0 || the entry is there`), and for all entries where a clause has a condition for them with `All`, `Any` or `Count` or, for a list that is a parameter, names one at a position that is no constant ([ADR-79](ADR-79-entries-at-a-position.md)), as a condition over entries of its own ([ADR-73](ADR-73-conditions-over-entries.md)). With that a loop over a list of tuples is proven, also `foreach (var (n, open) in xs)` with `Spec.Invariant` ([ADR-80](ADR-80-foreach.md)).
   Of an entry that no clause names nothing is assumed, and a rule whose code reads one stays open (`SEL3001`). The condition is not added where no clause speaks of the entries.
7. **Code that changes a tuple in place is refused** (`t.Item1 = 1`), as for every struct (ADR-23, decision 2). Assign a new tuple to the variable.
8. **The search for counterexamples makes tuples of .NET** with the parts that the model names, never null, and shows a returned one as C# writes it: `the DLL returns (0, 1)`.

## Limits

- `SEL1009` or `SEL1101` are tuples of eight and more parts, `(int, int)?`, arrays of tuples, and sets and dictionaries of them. Arrays and further entries belong to [issue 571](https://github.com/simon-ai-labs/selvage/issues/571).
- A tuple in a field of a class or struct is outside, as a struct is (ADR-23). A list of tuples in a field works.
- `Equals`, `GetHashCode`, `CompareTo`, `ToString`, `ValueTuple.Create` and boxing are outside. They ask `EqualityComparer<T>.Default` and `Comparer<T>.Default` for every part, which need not say what `==` says.
- A property or a method of a struct in a tuple runs on the address of the part (`t.Price.Cents`) and is `SEL1101`. Take the part into a variable first: `var price = t.Price;`. A public field works, and so do `HasValue` and `Value` of a `Nullable<T>`.
- A tuple that the compiler makes directly in a variable, with a `?:`, `??`, `&&`, `||` or `switch` in one of its parts, is `SEL1101`, and the message says so. Put the value of that part into a variable first.
- `Spec.Invariant` and `Spec.Decreases` cannot name a local variable that holds a tuple (`SEL1001`). Take its parts into variables. Only the clauses of the rule say that the entries of a list are not null, not those at a loop.
- `All` and `Any` over a list of tuples can stand in a clause. In the method such a call is `SEL1101`, because the described ones take other entries ([issue 571](https://github.com/simon-ai-labs/selvage/issues/571)); write the loop.

## How it is checked

- `ProgramTuplesTests`: what the extractor describes, and every neighbour that stays refused, with and without optimization.
- `ProgramModelTests.TuplesBehaveInTheModelAsOnTheRuntime` and `TuplesInAListBehaveInTheModelAsOnTheRuntime` run the same compiled methods in the model and on the .NET runtime, in Release and in Debug: made, read, compared, nested, `default`, taken apart, and read from a list.
- `TupleContractTests`: names, places, `==`, what a rule assumes, and where what is refused.
- `ObjectProberTests`: the tuples of the search. `TupleRuleTests`: right rules proven with the real prover, the same with two parts exchanged refuted with an input, loops over a list, and an entry that no clause names, which stays open.
- `samples/Programs/Shares.cs`: three rules, proven, and refuted with exchanged parts, a count that stays too large and the wrong part of an entry.
