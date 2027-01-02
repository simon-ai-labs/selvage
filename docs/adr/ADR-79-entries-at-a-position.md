# ADR-79 - An entry at a position that a place says

**Status:** accepted and implemented (2027-01-01). Part of [issue 580](https://github.com/simon-ai-labs/selvage/issues/580). Extends [ADR-29](ADR-29-new-arrays.md) and [ADR-61](ADR-61-lists-in-fields-and-interfaces.md), and stands beside [ADR-73](ADR-73-conditions-over-entries.md).
**This changes what is trusted:** `Rule.lean`, where the meaning of a clause stands, has one observation more. It only adds: no clause of before means anything else. The axioms, `Model.lean`, `Decode.lean`, `Paths.lean`, the assumptions and the lock do not change.

## Context

A search returns the position of the first entry that meets a condition. ADR-73 says that none before it does and that -1 comes only if none does. That the one at the returned position does meet it could not be said: a clause could name an entry only at a constant position, and a condition over entries knows the entry and not where it
stands. So a method that returns the position of a wrong entry kept its rule.

## Decision

1. **`Observation.entry place position fields ty`** in `Rule.lean` is the entry of the array or the list at `place`, at the position that the `int` at `position` says, and from there on along `fields`. With a type it is the value, without one whether it is null.
2. **Each of the two places has its own `old`.** The one of `place` chooses the heap from which the entry and the fields behind it are read, the one of `position` that of the position. They can differ, and the meaning says which is which.
3. **In C# it is `xs[i]`**, in every clause, where `i` is an `int` that is a parameter, a local variable at a loop, a field or the result. Behind it may stand fields, the length of an array and an entry at a constant position: `lines[r].Units`, `lines[r] == null`.
4. **The position is a place and no expression.** `xs[r + 1]`, `xs[xs[k]]` and `xs[^1]` are refused at their place with `SEL1001`, and so is such an entry in a condition of `All` or `Any`, as a key, as a text and in a comparison of two objects.

## What it means

| | |
|---|---|
| `xs` is null, or the position is negative or not below the length | No value, so the clause does not hold, whether it is negated or not. C# throws there |
| The position comes from a place that does not exist | No value |
| `Spec.Old(xs[at.V])` | The entry before the call, at the position before the call |
| `xs[Spec.Old(at.V)]` | The entry after the call, at the position before the call |
| `xs[at.V]` | Both after the call. In `Spec.Requires` both before it |
| `xs[r]` | The result is a position after the call. Before it there is none, and `Spec.Old(xs[r])` is refused (`SEL1001`) |
| `lines[r].Units` and the entry is null | No value, as for every field behind null |

`r == -1 || xs[r] == k` has a value for -1, because `||` does not read its right side then, as in C#.

**In a list of tuples** (`xs[r].N`) the rule also assumes that no entry of the list is null, as it does where a clause has a condition for all entries ([ADR-78](ADR-78-tuples.md), decision 6). The position can be each of them, so all are named. This assumption leaves out no call: a tuple is a struct, and .NET has
no null for it. Null exists only in the model, where a tuple is a reference. It is made only for a parameter that is a list of tuples. For an entry that is an object of a class, which can be null in .NET, nothing is assumed, and the clause fails there as the table says.

## How it is proven

Nothing here is trusted; Lean checks each step.

- The symbolic reading goes the ways of the definition: null, negative, beyond the end, and there (`chosenVC` in `Symbolic.lean`, `entry_sound` in `Observe.lean`). What the method reads at the same position is the same term, and a condition over all entries is used at it (ADR-12).
- A position that is a constant on the way, such as that of a variable before its loop, is read as the constant one is, so `xs[best] >= xs[0]` holds for `best = 0`.
- Where a short `if` was joined into a choice between two values, the ways part again at the position (`eitherVC`).

## Considered

- **Conditions that know the position,** as in `xs.Where((x, n) => n == r)`. That says the same with a quantifier where there is one entry, and nobody writes it.
- **An expression as the position.** An observation would contain an expression over observations. A variable or a second clause says the same today; it can be added without changing this.
- **Reading the position in the heap of the entry.** One flag less, but `xs[Spec.Old(at.V)]` is C# that a user can write, and it would have meant something else.

## Limits

- That two different terms are the same number is used only for entries of the same list in a method with a clause at a loop ([ADR-80](ADR-80-foreach.md), decision 10), not after a change of a field: after `at.V = at.V + 1` the rule `xs[at.V] == Spec.Old(xs[1])` for `at.V == 0` stays open.
- Beside a condition for all entries or their number (`xs[i] == r && xs.All(x => x > 0)`) the rule stays open if the method itself calls `All`, `Any`, `Count`, `First` or `FirstOrDefault`. Without such a call both are proven together.
- In an array that the method has made, only a position that is a constant on the way is read; the rest stays open.
- Entries of the types that conditions over entries have (ADR-63), and the narrower integers and `bool` that a constant position has. No text.
- `selvage` decides with Lean whether a changed rule with such an entry is weaker, and names no input for it.

## How it is checked

- `TupleContractTests.AnEntryAtAPositionHasItsParts` has what a rule assumes of a list of tuples, and `NothingIsAssumedOfAnEntryThatIsNoTuple` that it assumes nothing of other entries.
- `ProgramModelTests.EntriesAtAPositionMeanWhatTheRuntimeSays` evaluates eleven clauses with `Rule.lean` and runs the same expressions on .NET, over arrays compiled with optimization and over lists without it: null, no entries, -1, the length, `int.MinValue` and `int.MaxValue`, null entries, a field as the position that the call changes, and entries that the call changes, so that the two heaps
  differ.
- `ConformanceExamples.lean` has the table above as examples that Lean checks.
- `LoopRuleTests` proves the search over arrays and lists, refutes three wrong ones with an input at the clause, and leaves one with a wrong invariant open. `AnEntryAtAPositionIsReadBeforeOrAfterTheCallAsTheClauseSays` does the same without a loop.
- `EntryContractTests` has what is bound, how it is evaluated in the search for inputs, and where what is refused; `IrTests` the check of the representation; `ContractComparisonTests` the recorded form.
- For 16 rules without such an entry the generated proof file was the same byte by byte before and after the change.
