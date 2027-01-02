# ADR-10 - Comparing arrays of any length

**Status:** accepted and implemented (2026-12-23). It extends the program model of [ADR-05](ADR-05-objects-enums-lambdas.md) with
arrays and the meaning of a rule with a comparison of two arrays, so it needs a full acceptance run (AGENTS.md, section 3).

## Context

`Spec.SameValues` compares two objects. The code that uses it usually compares two lists of them, and that loop was only tested:
a caller that leaves out the last entry or takes a different length for equal was not noticed by a proof. A run over at most 512
paths cannot cover a loop whose length is an argument. The [research notes](../research/roslyn-runtime.de.md) (German) showed by
hand that the compiled bytes can be proven for every length.

## Decision

1. **The rule is the same line.** `Spec.SameValues(a, b)` on two array parameters: both null, or the same length and matching
   entries at every position. The user writes no invariant.
2. **Arrays in the model.** An array is an object of the heap with a type of entry and a list of values. New instructions: `ldlen`,
   `ldelem.i4`, `ldelem.i8`, `ldelem.ref`. An index outside the array and a null array end in `threw`. `ldlen` gives a native
   integer (ECMA-335 III.4.12); the model lets only `conv.i4` read it, everything else is refused.
3. **Only arrays whose entries have one known type:** `int`, `long`, an enum over them, or a sealed class of the assembly. An array of an
   open class may really be one of a derived class (ECMA-335 I.8.7.1). Such an array is an object nothing is known about.
4. **A comparison of arrays is part of the contract**, not a loop in it: `Contract.items` names the two places, what is read of two
   entries, and when they are the same. `Rule.lean` defines its value for lists of any length.
5. **One general theorem about loops.** `Loop.lean` proves once that a loop with a counter keeps "every position before the counter
   matches" and ends. Lean checks for each method one pass of the loop, with an arbitrary counter, and the paths before and after it.
   Calls in the loop are followed as everywhere else.
6. **The generator guesses, Lean checks.** Where the loop starts and which local variable counts is read from the body. A wrong guess leaves the
   rule open (`SEL3001`); it cannot make it proven.
7. **Chosen by the contract.** The strategy stays `program`. A jump back is followed only if the rule compares arrays, and only in the method
   itself.

## Consequences

- **Trust base.** `Model.lean`, `Decode.lean`, `Paths.lean` and `Rule.lean` change. `Loop.lean`, `Symbolic.lean`, `Sound.lean`,
  `Correct.lean` and `Tactic.lean` are proven or untrusted. The axioms and the toolchain lock are unchanged.
- **Compared with the runtime.** `ProgramModelTests` runs 13 methods over arrays, compiled in Release and Debug, in the model and on the .NET
  runtime: null, empty and missing entries, the same array twice, and indices before, in and beyond the array.
- **Counterexamples.** The search tries null, arrays of up to three entries and the same array twice, and starts from equal arrays with one
  place changed. A defect that shows only in a longer array is not found; the rule then stays open, not proven.
- **Covered:** one loop whose counter starts at 0 and grows by 1, in the method itself, that changes no object.
- **Still outside:** more than one pair of arrays in a rule (possible since [ADR-73](ADR-73-conditions-over-entries.md)); arrays of open classes or arrays; loops in called methods, several loops, loops that count down or add up (without a comparison of arrays they are covered with an invariant, [ADR-12](ADR-12-exceptions-and-loops.md)); spans and
  `IEnumerable<T>`. `List<T>`, `SequenceEqual`, comparison in any order and the methods that count for it came with
  [ADR-14](ADR-14-lists-comparers-any-order.md); arrays as a result and in a field, of `bool` and strings, new ones and stores into them with [ADR-29](ADR-29-new-arrays.md). `Spec.SameValues` still compares two parameters with the entries of point 3. A rule without a comparison of arrays has no loops, as before.
- **Evidence.** The digest of the library changes, so every rule is proven again.
