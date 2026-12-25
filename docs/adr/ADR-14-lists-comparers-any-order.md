# ADR-14 - Lists, the comparer that is passed, and comparison in any order

**Status:** accepted and implemented (2026-12-23). It extends the program model of [ADR-05](ADR-05-objects-enums-lambdas.md) and
[ADR-10](ADR-10-arrays-and-loops.md) with `List<T>`, three methods of .NET and a second way to compare, so it needs a full acceptance
run (AGENTS.md, section 3).

## Context

ADR-10 proves loops over arrays. Most code compares a `List<T>`, often with `SequenceEqual`, and there the mistakes are others: the comparer
that is passed leaves out a field, or a comparison without regard to the order takes "every line is there" for "every line is there as often".
Neither was noticed by a proof.

What the methods do was read in the sources of [dotnet/runtime](https://github.com/dotnet/runtime/tree/v11.0.0) (tag `v11.0.0`), and what the
compiler emits in [dotnet/roslyn](https://github.com/dotnet/roslyn) and in compiled samples:

| Read | Found | In the model |
|---|---|---|
| `List<T>.Count`, indexer | `_size`; `(uint)index >= (uint)_size` throws | `listCount`, `listItem`: the length, the entry, or `threw` |
| `EqualityComparer<T>.Create` | throws for a null delegate; `Equals` forwards both arguments unchanged | `comparerNew`: an object that holds the target and the method |
| `Enumerable.SequenceEqual` | throws for null; for exact arrays and lists compares the lengths first and then asks the comparer pair by pair until the first `false` | `sequenceEqual` runs the comparer's method in exactly this order |
| Roslyn, method group to `Create` | the delegate is cached in a static field of `<>O` | the cache of ADR-05 |
| Roslyn, `foreach` over a `List<T>` | a struct enumerator in `try`/`finally` | not covered |
| Roslyn, lambda that captures a variable | a display class | not covered as the condition of `All` or `Count` |

## Decision

1. **A list is an array with another access.** On the heap both are a type of entry and a list of values; a flag tells them apart, and an
   instruction for one is stuck on the other. No instruction of the profile changes a list, so the model needs neither capacity nor version counter.
2. **`Spec.SameValues(a, b)` on two `List<T>` parameters** means what it means for arrays: both null, or the same length and matching
   entries at every position. The types of entry are those of ADR-10.
3. **`Spec.SameValuesInAnyOrder(a, b)` compares numbers.** Both null, or the same length, and every entry of `a` occurs equally often in
   `a` and in `b`. `anyOrder_iff` (`Count.lean`) proves for every equivalence that this holds exactly if some order of `b`
   matches `a` at every position. The definition itself needs no permutation.
4. **The comparer is executed, not believed.** For `SequenceEqual` Lean checks, for two arbitrary entries at an arbitrary position, that the
   method behind the comparer returns what the rule says and changes nothing. A comparer that ignores a field leaves the rule open.
5. **A method that counts is proven once.** A loop in a called method is followed only for a rule in any order, and only if that method takes an array or
   a list and an entry, in this order, and returns an `int`. `count_sound` proves for every length that it counts the entries that are the same as the
   given one; the loop of the caller then uses the number.
6. **The generator guesses, Lean checks**, as in ADR-10: which methods count, where their loop starts, and which variable holds the position or the number.
7. **Other methods of .NET stay unknown.** The three are recognised by their full name and signature, not by the name alone.

## Consequences

- **Trust base.** `Model.lean`, `Paths.lean` and `Rule.lean` change; that the methods of .NET behave as in the table is the new assumption
  A20 ([assumptions](../assumptions.md)). `Decode.lean`, the axioms and the toolchain lock are unchanged. `Observe.lean` and `Count.lean` are new and proven.
- **Compared with the runtime.** `ProgramModelTests` runs methods over lists, compiled in Release and Debug, in the model and on the .NET runtime.
- **Preconditions and small ranges.** The input that shows that a precondition can be met (`Satisfiable.lean`) may hold lists; Lean checks that
  a list stands where the method has a list. A program that calls one of these methods of .NET is never proven by `small-range`, because the call uses the heap.
- **Exceptions.** The model names the exception these methods raise as [ADR-12](ADR-12-exceptions-and-loops.md) does: `ArgumentNullException` for a null
  argument, `ArgumentOutOfRangeException` for an index outside a list. `ProgramModelTests` compares it with the runtime. A rule cannot prove such an exception with
  `Spec.Throws` yet; there it stays open.
- **Counterexamples.** The search makes lists as it makes arrays: null, up to three entries, the same list twice, equal lists with one place changed.
- **Covered:** `for` and `while` with an index over a `List<T>`; `SequenceEqual` on two arrays or two lists with a comparer that the method makes with
  `EqualityComparer<T>.Create` from a method or a lambda without captured variables; in any order, a loop that compares the numbers of a counting method.
- **Later extensions.** [ADR-13](ADR-13-finite-traversal.md) covers the two-argument overload for a pair of finite reverse iterators over int arrays. Since
  [ADR-29](ADR-29-new-arrays.md) a comparer can change an array; then the rule stays open, because .NET reads each entry when its turn comes.
- **Outside ADR-14:** `foreach` over a list; `SequenceEqual` without a comparer, with one from a field or a parameter, or on entries that are a `Nullable<T>` or a struct; on arrays the call `a.SequenceEqual(b, …)`,
  which the compiler binds to `MemoryExtensions` (write `Enumerable.SequenceEqual(a, b, …)`); LINQ such as `All`, `Count` and `Order`; sorting; spans and `IEnumerable<T>`;
  a list as a result, in a field, or changed by the method; a list against an array; more than one pair in a rule.
- **Evidence.** The digest of the library changes, so every rule is proven again. The contract format gets `anyOrder` and the list types; a
  contract without them keeps its digest.
