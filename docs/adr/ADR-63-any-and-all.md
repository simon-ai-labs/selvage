# ADR-63 - `Any` and `All` with a condition

**Status:** accepted and implemented (2026-12-31); decisions 3 and 4 and the first three limits are extended by [ADR-73](ADR-73-conditions-over-entries.md). Extends [ADR-14](ADR-14-lists-comparers-any-order.md). **What is trusted grows by one description** of two methods of .NET in the extractor and by assumption A46. `Model.lean`, `Decode.lean`, `Paths.lean` and `Rule.lean`, the axioms and the lock do not change. The proof search in `Symbolic.lean` keeps more facts;
its correctness is proven in `Correct.lean`.

## Context

"All lines have units", "one weight is above the limit": such rules were `SEL1101` in the code and `SEL1002` in a clause ([issue 118](https://github.com/simon-ai-labs/selvage/issues/118)). The way out was a loop with an index, and a clause could not say it at all.

## Decision

1. **`xs.All(p)` is `xs.SequenceEqual(xs, c)`**, where the comparer `c` calls `p` with the first of its two entries. The model knows `SequenceEqual` already: from the front, one call for each pair, until the first one that says false. That is the order and the number of calls of `All` in the source of .NET. `xs.Any(p)` is the negation of `All` with the negated condition:
   it stops at the first entry that meets `p`, and is false without entries.
2. **The extractor writes both down as IL** with tokens of their own, as it does for other methods of .NET ([ADR-28](ADR-28-length-and-characters.md)). A null reference as the sequence or as the condition ends in `ArgumentNullException`.
3. **In a clause the same comparison is used.** `xs.All(x => e)` is the comparison of `xs` with itself, with `e` as the equality of two entries. C# throws for null, so the clause also reads the length and has no value for null.
4. **The condition in a clause is a lambda with one expression about its entry alone.** It has to have a value for every entry: `x.Units > 0` ends in an exception for a null entry and is refused, `x != null && x.Units > 0` is accepted. The comparison has no place for an exception, and to leave it out silently would change what the rule says.
5. **Two comparisons of the same arrays are the same only if their conditions are.** Until now the types of the entries decided the comparison, so the places were enough. They no longer are; otherwise a rule with two different conditions would have been read as one with the first of them twice.
6. **The proof search keeps what it knows about the whole call** when it looks at one entry. That the list is not null does not depend on the position. Without it no condition behind a null check was proven.

## Considered

- **A quantifier in the language of rules.** It would allow several conditions and values from outside, and changes `Rule.lean`, the meaning of every clause and the proof search. Not now; what stands here needs nothing of it.
- **Reading the IL of `System.Linq`.** It uses `IEnumerator<T>`, spans and type tests for its fast paths. Far outside of the profile.

## Limits

- The array or the list is a parameter in a clause. Entries are `int`, `long`, enums over them or a sealed class of the assembly. Since [ADR-77](ADR-77-more-sequences-and-entries.md) also other classes, structs and tuples, and strings in a clause, and the source can be an `IEnumerable<T>` or an `ImmutableArray<T>`.
- ~~A rule has one comparison of arrays or lists, and a condition in a clause cannot name another parameter, a field of `this` or the result.~~ Both are possible since [ADR-73](ADR-73-conditions-over-entries.md).
- In the condition of the **code** a string literal is a new object for the model, so `x.Name == "big"` stays open there.
- `Spec.Throws` and `Spec.Invariant` do not go together with a comparison, as before.
- `Any()` without a condition, `Count`, `First`, `FirstOrDefault`, `Contains` of `Enumerable`, `Where`, `Select` and `SequenceEqual` without a comparer stay outside. For `xs.Any()` write `xs.Count > 0`.

## How it is checked

- `ProgramModelTests.ConditionsForEntriesBehaveInTheModelAsOnTheRuntime` runs both methods over lists and arrays in the model and on the .NET runtime, compiled with and without optimization: null in the place of the source and of the condition, no entry, a condition that throws, and how often it is called.
- `ProgramRuleTests.ConditionsForAllEntriesAreProvenAndRefuted` proves and refutes rules with the real prover and shows what stays open.
- `PredicateContractTests` has what a clause means and where what is refused; `ProgramExtractorTests` has the neighbours that stay `SEL1101`.
- `samples/Programs/Checkout.cs`: one rule with `All` and one with `Any`, proven, and refuted without the question for an empty cart and with a limit that is one off.
