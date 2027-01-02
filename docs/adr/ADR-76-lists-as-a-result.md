# ADR-76 - Lists as a result

**Status:** accepted and implemented (2027-01-02). Part of [issue 570](https://github.com/simon-ai-labs/selvage/issues/570). Carries out [ADR-70](ADR-70-sequences.md) and extends [ADR-61](ADR-61-lists-in-fields-and-interfaces.md), [ADR-29](ADR-29-new-arrays.md) and [ADR-73](ADR-73-conditions-over-entries.md).
**Nothing that is trusted changes:** the axioms, `Model.lean`, `Decode.lean`, `Paths.lean`, `Rule.lean`, the assumptions and the lock are the same. In the proof library only the proof search changes (`Loop.lean`, `Symbolic.lean`, `Sound.lean`, `Tactic.lean`), and Lean checks each of its steps.

## Context

A method that returned a `List<T>`, an `IReadOnlyList<T>` or an `IReadOnlyCollection<T>` could not carry a rule (`SEL1009`), although an array could be a result and the model read the length and the entries of any result. A condition over the entries of a returned array (`r.All(x => x > 0)`) was `SEL1001`.

## Decision

1. **A method with a rule may return `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>`** with the entries that such a list has as a parameter: `int`, `long`, an enum over them, `string`, a sealed class of the assembly or a tuple ([ADR-78](ADR-78-tuples.md)). A clause names `r.Count`, `r[0]` with a constant index (not for `IReadOnlyCollection<T>`, which has none in C#), `r == null` and `r == xs`.
2. **`r.All(…)` and `r.Any(…)` are possible for a returned list or array**, except for strings as entries, with the conditions of ADR-73.
3. **`IEnumerable<T>`, `IList<T>` and `ICollection<T>` stay refused as a result** (`SEL1009`). Behind the first may be a query that runs after the method has ended. The other two are no parameter type either.
4. **The result is read after the call.** `Spec.Old` of the result stays `SEL1001`. So is a condition that reads an entry of the result before the call (`r.All(x => Spec.Old(x.Units) > 0)`): the method may have made the object, and then it was not there.
5. **A clause says `Count` and an index, also if the method returns an array.** C# decides that by the type of the result, and the clause means the same for both.
6. **The message of a refuted rule shows the list as C# writes it**, and the same for an array, which was "an array, afterwards result.Length = 2" before:

| Returned | Shown |
|---|---|
| Null | `null` |
| No entries | `[]` |
| Numbers, enums, texts | `[1, 2]`, `[Road (0), Rail (1)]`, `[null, "b"]` |
| Objects | `[Line { Units = 3 }, null]`: the class, and the fields the rule reads of an entry |
| Tuples | `[(0, false), (3, true)]` |
| More than 10 entries | The first 10, and the number of all: `[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, ...] with 12 entries`. An entry behind them that the rule reads stands beside it: `afterwards result[10] = 5` |

## What it means

| | |
|---|---|
| The result is the list of the caller, or that of a field | `r == xs` says so. `r.Count` and the entries are those after the call, also for `xs`; `Spec.Old(xs.Count)` is the number before it. So a clause can compare both |
| Null | `r.Count`, `r[0]`, `r.All(…)` and `r.Any(…)` have no value, as C# throws, whether they stand behind `!` or not. A clause that allows null says `r == null \|\| …` |
| No entries | `r.All(…)` is true, `r.Any(…)` false, `r[0]` has no value |
| An entry that is null | `r[0] == null`; a condition has to ask for it before it reads a field |
| Another type of entry behind the interface | Cannot occur: entries are numbers, strings or sealed classes, so `IReadOnlyList<Base>` with a `List<Derived>` behind it is outside already |

## How it is proven

- The length, an entry at a constant index, null and the identity need nothing new: `Image.step` reads them at `.result`.
- **A condition over the entries of the result is decided at the return** (`returnedVC` in `Loop.lean`). Null is true, and the length beside it has no value. Of a new array all entries are known, and the condition is asked for each. For a list that was a parameter, the same condition is followed about this parameter
  from the start, as if the rule compared it too (`compared`, `Loop.origins`). So `return xs.All(p) ? xs : null;`, a precondition about `xs` and a loop that returns null at the first wrong entry all give it. `returnVC_sound` and `loop_sound` prove that this is the value `Rule.lean` gives the clause.
- In a loop the condition about a parameter would have to hold at every position. `Tactic.lean` tries it for all parameters the method could return, for one of them, and for none. A wrong choice leaves the rule open.
- Of every other list, such as one from a field or `Array.Empty<T>()`, the condition is shown only if the list has no entries (`emptyVC`).
- The length of a null the method itself returns has no value (`stepVC`). Before, a clause that read it ended the search.

## The search for counterexamples

The child process reports the entries of a returned array, `List<T>` and of what C# makes for `[a, b]` behind an interface. It does not look into another class that implements `IReadOnlyList<T>` or `IReadOnlyCollection<T>`, such as a `HashSet<T>`. Then it refutes nothing, because a clause without a value would look like a wrong one.

## Considered

- **Naming `Length` or `Count` in the message.** The clause says one and the returned object may have the other. The entries in brackets show the length without a name.
- **Copying the condition to the parameters in the frontend.** The contract is what is trusted, and it would contain more than the user has written.

## Limits

- **A method makes a list only with `ToList` behind `Where` or `Select`** ([ADR-75](ADR-75-queries.md)). `new List<T>()` and `Add` are [#573](https://github.com/simon-ai-labs/selvage/issues/573). Otherwise the result is a parameter, a field, null, or a new array behind an interface.
- `r.All(…)` and `r.Any(…)` stay open for a list from a field, unless it is known to be empty, and for a method that changes an object that was there before (ADR-10).
- Beside a condition for the entries of the result, a loop has to run over a parameter, as ADR-10 asks. A `foreach` over an array the method made stays open.
- `r.Count(…)` with a condition ([ADR-74](ADR-74-searches.md)) is understood, and a wrong number refuted, but no number of entries of a result is proven. `r.Any()` and `r.Count()` ask for the length and are proven.
- `Spec.SameValues` of the result stays `SEL1001`. An entry at a position that a parameter or a field says (`r[k] == xs[k]`, [ADR-79](ADR-79-entries-at-a-position.md)) is proven for a list of the caller, and stays open in an array that the method made.
- A method that returns an array behind an interface can carry a rule; one that reads `Count` or an entry of what such a method returned stays open, as before: the model reads an array behind an interface only in a clause (A44).
- That a tuple or a struct in a returned list is not null is known only if a clause says something about the same list as a parameter: the precondition, where ADR-78 puts it, has no result. So a loop over `xs` that returns it stays open beside `r.All(x => x.Count > 0)` alone. An array of tuples cannot be made yet.
- Structs of the assembly are entries of a returned list since [ADR-77](ADR-77-more-sequences-and-entries.md), and objects of a class that is not sealed are not.

## How it is checked

- `ProgramModelTests.ReturnedListsBehaveInTheModelAsOnTheRuntime` runs methods that return a list they were given, null, an array or an empty one, or that throw, in the model and on .NET, compiled with and without optimization.
- `ProgramModelTests.ClausesForAReturnedListMeanWhatTheRuntimeSays` evaluates nine clauses with `Rule.lean` and the same expressions on .NET: for null, no entries, another list, and the list of the caller after the method has changed it.
- `ListResultTests` proves and refutes rules with the real prover, the refuted ones at the line of the rule and with the list in the message, and shows what stays open.
- `SequenceResultTests` has what is bound and where what is refused, `ListResultProberTests` the search and the messages, `ConformanceExamples.lean` the meaning as examples that Lean checks.
- `samples/Programs/Checkout.cs`: the cart itself or null, and a new array behind an interface.
