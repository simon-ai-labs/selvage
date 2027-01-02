# ADR-73 - Conditions over entries that name the call

**Status:** accepted and implemented (2027-01-01). Part of [issue 567](https://github.com/simon-ai-labs/selvage/issues/567). Carries out [ADR-70](ADR-70-sequences.md) and extends [ADR-10](ADR-10-arrays-and-loops.md), [ADR-14](ADR-14-lists-comparers-any-order.md) and [ADR-63](ADR-63-any-and-all.md).
**This changes what is trusted:** `Rule.lean`, where the meaning of a clause stands. The axioms, `Model.lean`, `Decode.lean`, `Paths.lean`, the assumptions and the lock do not change.

## Context

After ADR-63 a rule had one condition over entries, about the entry alone. "No line has more units than `most`, and no price is negative" was `SEL1001` twice: for the parameter and for the second condition.

## Decision

1. **A condition is evaluated with the arguments of the call behind the two entries, and with its result.** `Items.entries` uses `args := x :: y :: v.args` and keeps `result`. So argument `n` of the call is argument `n + 2` in the condition (`IrObservation.CallRoot` in C#), and the result is `.result`, as
   everywhere. A condition of before reads only arguments 0 and 1 and means what it did.
2. **`Items` has two more fields:** `upTo`, a number of the type `int` up to which entries count, and `count`, which asks for the number of entries instead of a `Bool`. When this was decided no clause yielded one of them. They are for [#580](https://github.com/simon-ai-labs/selvage/issues/580) and [#568](https://github.com/simon-ai-labs/selvage/issues/568), and stand here
   so that the meaning of a clause changes once. `Count` with a condition yields a number since [ADR-74](ADR-74-searches.md), and `xs.Take(n).All(…)`, `Any` and `Count` yield `upTo` since #580 ([ADR-12](ADR-12-exceptions-and-loops.md), points 14 and 15).
3. **A rule can have several comparisons.** That was allowed by `Contract.items` already. At most one of them is in any order, because the proof by counting (ADR-14) follows one.
4. **What a condition reads of the call has to have a value.** See "Null and exceptions".
5. **A condition inside of another one, and one that reads entries of a second list stay refused** at their place with `SEL1001`. A condition in a clause of a loop was refused too, until #580.

## What it means

`c.read` in `Rule.lean`, for the sequence `xs` and the condition `p`:

| | |
|---|---|
| Null in the place of `xs` | The comparison says true for two null references, as before. The clause also reads the length, which null does not have, so the clause has no value, as C# throws. A number of entries has no value for null |
| No entries | `All` is true, `Any` false, the number 0. The condition is not asked, and neither is what it reads of the call |
| `upTo` zero or below | No entry counts, as with `Take` |
| `upTo` above the length | All entries count. A bound that is no `int` has no value |
| Before and after the call | The place of the list chooses the heap for the entries, and each place in the condition chooses for itself. So `Spec.Old(limits.Max)` and `limits.Max` can stand in one condition |
| The result | The value the method returns. Before the return there is none: a place there does not exist. A precondition cannot name it |
| No value in the condition | Counts as not met. The frontend therefore refuses each condition that can end in an exception |

**Null and exceptions.** Behind `!` a condition without a value would turn into true while C# throws. The frontend goes through the condition in the order of C# and asks for each place whether it can be missing. A place is there if the condition has asked for null before, if `Spec.Requires` says `limits != null`, or if it is `this`, a struct or a parameter without a field. What C# reads
for **every** entry, as `limits.Max` in `xs.All(x => x < limits.Max)`, is accepted too: the clause then reads the same place once more outside, as `xs.Length == 0 || <limits.Max has a value>`. If `limits` is null, the clause has no value as soon as there is an entry, and C# throws for the first one. What is read only for some entries, as
in `xs.Any(x => x > 9 && x > limits.Max)`, is refused, because nobody knows whether there is such an entry. So is checked arithmetic.

## How it is proven

Nothing here is trusted; Lean checks each step.

- `Compared` in `Terms.lean` has a list of pairs, and a term `same n` for the answer of the comparison `n`. If the method calls `SequenceEqual`, `All` or `Any`, `sequenceVC` looks for a comparison of the rule about the same places that says the same at one position of which nothing is known (`Loc.item`, `Env.index`). If there are several with the same places, `Tactic.lean` tries them out. `sequenceVC_sound` proves that a wrong choice
  leaves the rule open.
- On a way without a loop, one comparison may be the **witness**: if it is false, the position is one that refutes it, and all others are looked at there. So `All(x > 5)` gives `All(x > 3)`, and a condition about the result follows from one about a parameter (`witnessVC`, `loop_sound`).
- In a loop all entries before the position agree for every comparison of the rule (`passVC`). The precondition is known there too. It was not before, and a loop over an array the rule only requires to be there stayed open.
- The bodies of the conditions are goals of their own. So their paths are added to those of the method and not multiplied with them (`ProgramPaths`); otherwise two conditions in the code were more than 512 paths.
- The search for counterexamples takes constants from the conditions, and fields of the call a condition reads are filled.

## Considered

- **A quantifier in the language of rules.** Every expression would get a scope, and every theorem about expressions would change. With the arguments behind the entries nothing in `Expr.lean` changes.
- **Refusing each place of the call that can be null,** as ADR-70 had it. Then `Spec.Requires(limits != null)` would not help, and every condition would have to ask for null, which the method does not do. The reading beside the comparison says exactly what C# does. ADR-70 is corrected there.
- **Several comparisons in any order.** The proof counts with a method of the program, and would have to know which of them it counts for. Nobody asked.

## Limits

- **A call of `All`, `Any` or `SequenceEqual` in the method needs a comparison in the rule that says the same.** `Spec.Ensures((bool r) => !r || xs.All(x => x < k + 1))` for `return xs.All(x => x <= k)` stays open; `r == xs.All(x => x <= k) && (!r || xs.All(x => x < k + 1))` is proven.
- A condition about the result is proven for a method without a loop, or where the loop has nothing to do with it, and with `Spec.Invariant` for a loop that computes it, such as the largest entry of a list ([ADR-12](ADR-12-exceptions-and-loops.md), point 15).
- A method whose rule has such a condition changes no object that was there before, and its loop is that of the rule, unless it has `Spec.Invariant`; `Spec.Throws` beside it stays open without `Spec.Invariant`.
- One comparison in any order. Literals in the condition of the **code** stay open (ADR-63).
- Whether a changed rule is weaker than the approved one is not decided if it has such a condition, as before.

## How it is checked

- `ProgramModelTests.ClausesForEntriesMeanWhatTheRuntimeSays` evaluates thirteen clauses (and three more since ADR-74) with `Rule.lean` and runs the same expressions on .NET, compiled with and without optimization, each for 360 calls: null for the list and the object, no entries, null entries, a parameter, a field before and after the call, the result, and conditions that throw. Two of them have a bound. It compares `upTo` with `Take(k).All(p)`, `count`
  with `Count(p)` and both with `Take(k).Count(p)`, for bounds from `int.MinValue` to `int.MaxValue`.
- `ProgramModelTests.ConditionsForEntriesBehaveInTheModelAsOnTheRuntime` has two conditions in a method and one that reads a parameter.
- `ConformanceExamples.lean` has the table above as examples that Lean checks, and that no proof is found for `count`.
- `ProgramRuleTests.ConditionsThatNameTheCallAreProvenAndRefuted` proves and refutes rules with the real prover, the refuted ones with an input at the line of the rule, and shows what stays open.
- `PredicateContractTests`, `IrTests` and `SizeOfARuleTests` have what is bound and where what is refused, `ArrayProberTests` the search, `ProgramExtractorTests` the paths.
- `samples/Programs/Checkout.cs`: two conditions, one with a parameter, and one about the result.
