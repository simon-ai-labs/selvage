# ADR-75 - `Where` and `Select` with `ToArray` or `ToList`

**Status:** accepted and implemented (2027-01-02). Part of [issue 569](https://github.com/simon-ai-labs/selvage/issues/569). Carries out [ADR-70](ADR-70-sequences.md), uses the mechanism of [ADR-74](ADR-74-searches.md) and needs the results of [ADR-76](ADR-76-lists-as-a-result.md).
**This changes what is trusted:** two externals in `Model.lean` ("a new array or list without entries" and "one more entry at its end"), which `Paths.lean` lets the type check follow, `isinst` in `Model.lean`, which now says null for an array or a list instead of nothing, the instructions and the classes that the extractor writes for `Where`, `Select`, `ToArray` and `ToList`, and A49, which now names them. `Rule.lean`, `Decode.lean`, the axioms and the lock do not change.

## Context

`xs.Where(p).Select(f).ToList()` was `SEL1101`. The difficulty is not the filter but the time: `Where` reads nothing. It makes an object that remembers the source and the function, and the entries are read when something asks that object for them.

## Decision

1. **A query is an object of a class that the extractor writes.** `Where` and `Select` become methods that check the source, then the function, and make that object. Nothing is read there. The classes are written once for each type of entries: one for a query over an array or a list, one for `Where`, and one for `Select` from one type to another. In .NET the source of `Where` can be an array as well as a query, so these methods ask with `isinst` which of the two it is.
2. **`ToArray` and `ToList` are a loop over that object** (`QueryRows.cs`). It asks each position of the source from the front whether there is an entry, takes it, and puts it at the end of a new array or list. They also take an array or a list directly, which is a copy. So the source is read at the end, and a second end reads it again and calls the functions again.
3. **The loop needs no invariant.** `gatherOf` in Lean recognises exactly these instructions, and one theorem for both ends, `gather_sound`, says for every length what they return: a new object whose entries are the results of the positions that were taken, in their order. As in ADR-74, nobody trusts the recognition. A body that is not exactly this one is an ordinary loop, and the rule stays open.
4. **A query does not leave its method.** It may be the source of another `Where` or `Select` or of an end, and may stand in a local variable. Everything else is `SEL1101` with what to do about it: a query in a field, a parameter, a static field, an array or a captured variable, as an argument or a result, compared, asked for its type, or read by `foreach`. A query that runs later would read a source that the rule knows nothing about.
5. **`Any`, `Count`, `First` and `All` over a query are refused.** `xs.Where(p).Count()` needs a theorem of its own, and `xs.Count(p)` says the same. For `Any`, `First` and `All` the condition can be written into the call as well.

## What .NET does

Read in [dotnet/runtime](https://github.com/dotnet/runtime/tree/v11.0.0/src/libraries/System.Linq/src/System/Linq) at the tag `v11.0.0`: `Where.cs`, `Where.SpeedOpt.cs`, `Select.cs`, `Select.SpeedOpt.cs`, `ToCollection.cs`, `Count.cs` and `Iterator.cs`.

- A source that is null is an `ArgumentNullException` at the call of `Where` or `Select`, before a null function is looked at, and not at the end.
- For arrays and lists .NET has iterators of their own, and joins `Where` with `Select`. They still ask the filter and then the projection for one entry, then go to the next. So an exception of the projection for the first entry comes before the filter sees the second. `Where(p).Where(q)` asks `q` only if `p` holds.
- `Where` and `Select` of an array without entries give `[]` and not an iterator. Nobody can see that here, because a query is not compared.
- `ToArray` without entries gives the one empty array of `Array.Empty<T>()`; with entries it is new. `ToList` always makes a new list. Neither is ever null.
- A source that changed between the query and its end is read as it is at the end.

## How it is proven

- The chain runs once, at a position of which nothing is known (`gatherVC` in `Symbolic.lean`). It has to return and to leave every object as it was. What is known on the path to the end holds at that position too (`pathVC`).
- **The length.** It is between 0 and that of the source. It is that of the source if every position is taken, as for `Select` alone, and that of `xs.Count(q)` if the chain takes an entry exactly if `q` holds.
- **The entries.** `r.All(q)` follows from "if the chain takes this entry, `q` holds for what it makes of it", at that one position, together with what the rule requires of all entries.

## Considered

- **Refusing a source that is written between the query and its end.** It is not needed: the loop reads the heap at the end, as .NET does.
- **Writing `Where` as if it read at once.** That is shorter, and wrong as soon as the source changes or the query is used twice.
- **One theorem for each of `Where`, `Select` and their order.** The theorem is about the loop of the end and what one position gives, so a chain of any length needs no more.

## Limits

These rules stay open; none is ever reported as proven or refuted for that reason.

- What a certain entry of the result is, such as `r[0] == xs[0]`, and that the entries keep their order. The model has both; the proof search does not use them.
- `r.Any(…)`, and a condition `r.All(…)` that the rule does not claim on every path, such as `all || r.All(x => x > 0)`. Written as `r.All(x => all || x > 0)` it is proven.
- A source that the method itself makes, a function that changes or makes an object, and one that can throw for an entry that `Spec.Requires` does not exclude.
- `Spec.Throws` next to a query, as next to a search (ADR-74).

These are refused (`SEL1101`):

- a query that leaves the method, and every other method on a query (decisions 4 and 5);
- `Where` and `Select` with the index, entries that are strings, structs, tuples or `Nullable`, and a `Select` to one of them, and an `ImmutableArray<T>`, which has methods of its own for that;
- `list.ToArray()` of `List<T>`, which is a method of the list and not of LINQ; `Enumerable.ToArray(list)` is read.

The source can also be an `IEnumerable<T>` that the caller passes, and its entries objects of a class that is not `sealed` ([ADR-77](ADR-77-more-sequences-and-entries.md)). `ToArray` of such objects is refused, because an array of them is no kind of the model.

## How it is checked

- `ProgramModelTests.QueriesBehaveInTheModelAsOnTheRuntime` runs methods in the model and on .NET, with and without optimization: a `List<T>`, an array, and both behind `IReadOnlyList<T>` and `IEnumerable<T>`; null for the source and the functions, no entries, the order and the number of the calls, functions that throw, a source that changes before the end, a query read twice, overflow, and whether a result is a new object.
- `ConformanceQueries.lean` has the bytes and examples that Lean proves, three wrong ones for which it finds no proof, and a loop with one instruction more, which is not recognised and about which a right rule stays open. `DescribedCodeTests.BodiesOfQueries` has the same bytes on the side of the extractor.
- `QueryRuleTests` proves and refutes rules with the real prover, the refuted ones with an input at the line of the rule, and shows what stays open and what is refused.
- `ProgramExtractorTests` has which calls are read and where a query that leaves the method is refused.
- `samples/Programs/Checkout.cs`: one method with `Where`, `Select` and `ToList` and one with `Select` and `ToArray`, each with a wrong variant.

A program that also goes through a list with `foreach` is refused: the generated append is conservatively treated as a list change ([ADR-80](ADR-80-foreach.md)).
