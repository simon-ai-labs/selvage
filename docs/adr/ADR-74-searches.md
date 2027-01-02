# ADR-74 - `Count`, `First` and `FirstOrDefault` over arrays and lists

**Status:** accepted and implemented (2027-01-01). Part of [issue 568](https://github.com/simon-ai-labs/selvage/issues/568). Carries out [ADR-70](ADR-70-sequences.md) and extends [ADR-14](ADR-14-lists-comparers-any-order.md) and [ADR-63](ADR-63-any-and-all.md).
**This changes what is trusted:** two externals in `Model.lean` ("how many entries has this array or list" and "the entry at this position"), the instructions of five methods of .NET in the extractor, the new assumption A49, and A44, which now also speaks of the enumerator. `Rule.lean`, `Decode.lean`, the axioms and the lock do not change.

## Context

After ADR-63 a method could ask whether all or some entries meet a condition. How many do, and which is the first, was `SEL1101`, and so was `Any()`.

## Decision

1. **The five calls become methods of the program.** The extractor writes their bodies in IL (`ProgramSearches.cs`), as for the other described members. `Any()` and `Count()` read the length. `Count(p)`, `First(p)` and `FirstOrDefault(p)` are an ordinary loop from the front that calls the condition.
2. **The loop needs no invariant.** `scanOf` in `Scans.lean` recognises exactly these instructions, and `scan_sound` proves for every length what the call returns. The proof search puts that in place of the call. Nobody trusts the recognition: a body that is not exactly this one is an ordinary method with a loop, and the rule stays open.
3. **Null is refused as .NET does it,** with `ArgumentNullException`, first for the sequence and then for the condition. `First(p)` without a match ends in `InvalidOperationException`, `FirstOrDefault(p)` in the default value: 0, `false`, or null for a class or a string.
4. **In a clause** `xs.Any()` and `xs.Count()` are questions about the length, and `xs.Count(p)` is a number, `Items.count` in `Rule.lean`, which came with [ADR-73](ADR-73-conditions-over-entries.md). The condition follows the rules of ADR-73. Null has no number, so the clause has no value, as C# throws. `xs.Take(n).Count(p)` counts among the first `n` entries. `First` and `FirstOrDefault` stay `SEL1002` in a clause: `r == xs.First(p)` would
   need a position in the language of rules.
5. **Refused in the method** (`SEL1101`): `First()` and `FirstOrDefault()` without a condition, `FirstOrDefault` with a default of its own, `Last`, `Single`, `LongCount`, and entries that are structs, tuples or `Nullable`, for which the model has no default value.

## What .NET does

Read in [dotnet/runtime](https://github.com/dotnet/runtime/tree/v11.0.0/src/libraries/System.Linq/src/System/Linq) at the tag `v11.0.0`: `Count.cs`, `AnyAll.cs`, `First.cs` and `Enumerable.cs`.

- The methods with a condition read a span if the source is exactly a `T[]` or a `List<T>` (`TryGetSpan`), and the enumerator otherwise. The entries, their order and the calls of the condition are the same. For an object behind `IReadOnlyList<T>` that is neither, the model reads the index where .NET reads the enumerator. A44 now says that both give the same.
- `Count(p)` adds with `checked`. An array or a list has fewer than 2^31 entries (A17), so that never overflows.
- A condition that changes the list while the method reads it has no meaning here. No method of the model changes the length of a list.

## How it is proven

- The condition runs once, at a position of which nothing is known (`scanVC` in `Symbolic.lean`). It has to return and to leave every object as it was; otherwise the rule stays open.
- **`Count`** yields a number between 0 and the length. If the rule has a comparison or a number about the same array or list, Lean looks at the one position and proves how the two conditions are related there: one implies the other, they exclude each other, or one of them always holds. From that follows the relation of the numbers (`Count.lean`): the same number, at most as many, together at most the length, or together exactly the length. So `r == xs.Count(x => x > 0)` is
  proven for `xs.Length - xs.Count(x => x <= 0)` too.
- **`First` and `FirstOrDefault`** go on with the position of the match. There the condition holds, and what the rule says about all entries holds there as well. Without a match the condition holds nowhere.
- The body of the condition is a goal of its own, so the paths of two calls are added and not multiplied (`ProgramPaths`).

## Considered

- **A new instruction or a new value in the model for each method.** Every theorem about a run would get a case, and the meaning would be trusted. A method in IL needs neither.
- **Writing the calls down as a `SequenceEqual`,** as ADR-63 did for `All` and `Any`. That answers yes or no, never how many or which.
- **Saying in the rule that the entry is the first.** Nobody can write that in C# without a position; `xs.Any(x => x == r)` and the condition itself can be said and are proven.

## Limits

These rules stay open; none is ever reported as proven or refuted for that reason.

- That `First` returns the **first** match: the proof knows only that the entry is in the sequence and meets the condition.
- Two searches that the rule does not relate to each other, such as `First(p)` behind `if (xs.Any(p))` where no clause names `xs.Any(p)`, or the results of two `First`.
- A condition that changes an object, makes one, or reads the result of an earlier search.
- `Spec.Throws` next to a search, as next to `All` and `Any` (ADR-10), so `Spec.Throws<InvalidOperationException>(!xs.Any(p))` is not proven. And a search in a method that also calls a method with `Spec.Requires`.
- A search through an array that the method itself makes, as with `SequenceEqual`.
- A loop written by hand that counts, against `xs.Count(p)` in the rule, if it has no `Spec.Invariant`. With `n == xs.Take(i).Count(p)` there it is proven since 1.8.0 ([ADR-12](ADR-12-exceptions-and-loops.md), point 15).
- A search in a method that has a clause at a loop (`Spec.Invariant`), inside of that loop or beside it, also with `foreach`; and a search beside a clause with `xs[r]` or `xs.Take(n)`. The theorem about the scan is for a rule without them.

## How it is checked

- `ProgramModelTests.SearchesBehaveInTheModelAsOnTheRuntime` runs nineteen methods in the model and on .NET, with and without optimization, over `List<T>`, arrays and arrays behind `IReadOnlyList<T>`: null for the sequence and the condition, no entries, no match, the number of calls, and a condition that throws. `TheEnumeratorOfAnotherCollectionGivesTheSameAnswers` does it for a collection that is neither an array nor a list.
- `ProgramModelTests.ClausesForEntriesMeanWhatTheRuntimeSays` compares the number of a clause with that of .NET.
- `ConformanceScans.lean` has the bytes and examples that Lean proves, and four wrong rules for which it finds no proof. `DescribedCodeTests.BodiesOfSearches` has the same bytes on the side of the extractor.
- `ProgramRuleTests.SearchesAreProvenAndRefuted` proves and refutes rules with the real prover, the refuted ones with an input at the line of the rule, and shows what stays open.
- `PredicateContractTests`, `IrTypeCheckerTests`, `ContractComparisonTests` and `ProgramExtractorTests` have what is bound and read, and where what is refused.
- `samples/Programs/Checkout.cs`: one method with `Count` and one with `FirstOrDefault`, each with a wrong variant.
