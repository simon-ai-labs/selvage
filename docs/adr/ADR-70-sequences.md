# ADR-70 - Sequences and the calls that go through them

**Status:** accepted (2027-01-01), tried in Lean, not implemented. Part of [issue 566](https://github.com/simon-ai-labs/selvage/issues/566). Extends [ADR-61](ADR-61-lists-in-fields-and-interfaces.md) and [ADR-63](ADR-63-any-and-all.md).
**This change trusts nothing new.** `Model.lean`, `Decode.lean`, `Paths.lean`, `Rule.lean`, the axioms and the lock are as before, and no method is proven that was not proven already. What the seven issues that wait for this will add is in [What is trusted](#what-is-trusted).

## Context

`All` and `Any` are a comparison of a list with itself (ADR-63). `Count(p)`, `First(p)`, `Where` and `Select` are none: they yield a number, an entry or a new sequence, and the last two call nothing until somebody reads. Seven issues wait for one answer to what a sequence is:
[567](https://github.com/simon-ai-labs/selvage/issues/567), [568](https://github.com/simon-ai-labs/selvage/issues/568), [569](https://github.com/simon-ai-labs/selvage/issues/569), [570](https://github.com/simon-ai-labs/selvage/issues/570),
[571](https://github.com/simon-ai-labs/selvage/issues/571), [579](https://github.com/simon-ai-labs/selvage/issues/579) and [580](https://github.com/simon-ai-labs/selvage/issues/580).

## Decision

1. **A sequence is an array or a list in the heap, as it is today** (`Obj.items`: whether it is a list, the type of the entries, the entries). There is no second kind of sequence in the model, and no value that is "a function that yields entries".
2. **Behind `IEnumerable<T>` stand three things**: an array or a list that the model follows, an object of the caller that behaves like a list, and a query that the method has made itself. The second is an assumption about the caller, as A44 is for `IReadOnlyList<T>`. If a type of the verified
   assembly implements `IEnumerable<T>` for the type of the entries, the call is refused.
3. **A call that goes through a sequence is a method the extractor writes as IL, with an ordinary loop**: read the length once, then for each position read the entry and call the function. The model runs loops already, and calls of a delegate too. So the order and the number of calls, what a call
   changes, and an exception in it are what the model says about any other code, and nothing has to be said about them again.
4. **Nobody writes the invariant of such a loop, the library has it.** For each described method there is one theorem, proven once for every length and for every function that returns. The proof search then uses the theorem in the place of the call and asks for the code of the function only once, with an
   arbitrary entry. It does so today for methods that count (`count_sound`, `countVC`). These theorems are not trusted; Lean checks them.
5. **`Where` and `Select` make an object and call nothing.** It holds the sequence and the function. Reading it goes through the sequence then, and reading it again calls the function again. That is the meaning of .NET, not only that of chains that end at once.
6. **Such a query does not leave the method, and nobody asks who it is.** Its class is listed in `Image.optionals`, as the class of a `Nullable` is (ADR-20). Then Lean itself refuses code that compares it, asks it for null, casts it, stores it as an object or merges it with an array. .NET gives the shared empty
   array instead of a new object for some sources without entries, so a comparison of references would say something else there. Returning it or passing it to a method of the user is refused by the extractor, because Lean allows it.
7. **A chain of more than one call pulls entry by entry.** Every query has two virtual methods, `Length` (how many positions there are at most) and `Take(i)` (whether there is an entry at position `i`; it is then in a field). `Where` asks its source and then its condition, `Select` asks its source and then its function. So the functions of a
   chain are called for each entry in turn, as in .NET, and `ToArray` is one method for every chain.

### The four questions

| Question | Answer |
|---|---|
| What is a sequence, and what may stand behind `IEnumerable<T>`? | Decisions 1 and 2. A44 and A46 stay and get a neighbour for `IEnumerable<T>` (issue 571). |
| Lazy evaluation | Modelled: decisions 5 to 7. A query that is stored in a local variable and read later, or twice, has the meaning of .NET. One that leaves the method is refused. |
| Order, number of calls, exceptions | Decision 3. One call for each entry, from the front; `Any` and `First` stop at the first match. An exception of the function ends the method with it, and what earlier calls have changed stays changed. An entry is read when its turn comes, so a function that writes into the source is seen. |
| `Model.lean` or IL of the extractor? | IL. The objection was that a loop needs an invariant nobody writes. Decision 4 answers it, and the trial shows that it works. |

## The trial

[`ConformanceSequences.lean`](../../proofs/Selvage/Program/ConformanceSequences.lean) has the bodies as bytes and proves with the pinned Lean, for an array or a list of **every** length and with the model as it is:

- `counts`: `Count(xs, p)` returns the number of entries that meet `p` and changes nothing, for every `p` that answers and changes nothing. `filters`: `ToArray` of `Where(xs, p)` returns an array with exactly these entries in their order, and everything that was there before is unchanged.
- `positives_proven`, the whole obligation of a rule as the product asks for it: `xs.Count(x => x > 0)` with `r >= 0 && r <= xs.Count && (r == xs.Count) == xs.All(x => x > 0)`.
- `onlyPositives_proven`, likewise: `xs.Where(x => x > 0).ToArray()` with `r != null && r.All(x => x > 0) && r.Length <= xs.Length && (r.Length == xs.Length) == xs.All(x => x > 0)`. It has two conditions over entries and one of them about the result, both with the `Rule.lean` of today.
- `tooFew_refuted`: for the wrong rule `r < xs.Count` no proof exists.
- Misuse of a query is no valid code, runs with null, an exception, a function that writes into the source, and no entry left. `Where(…).Select(…).ToArray()` after decision 7 is valid code and gives the right entries for two arrays.

The axioms Lean 4.37.1 lists are `propext`, `Classical.choice` and `Quot.sound`, compared when the file is compiled (the limit of that list is in [soundness.md](../soundness.md)). The unit test `SequenceTrialTests` runs **the same bytes** of `Count`, `Where` and `ToArray` on the .NET runtime beside `System.Linq`: 8 sources with 4 functions each, and compares the calls, the result or exception, the
source afterwards and whether an empty result is `Array.Empty`.

CI compiles the file with the other self-tests (`lake build Selvage.Program.Conformance`). No package contains it, so no build of a user gets slower.

**Not tried:** the automation (the proofs here are written by hand; that the proof search can use such a theorem is known only from `count_sound`), a theorem about a chain of two calls, `Select` on its own, `First`, and entries that are objects or structs.

## Considered

- **A new step in `Model.lean` that folds a function over a sequence.** The meaning would be shorter to read. But `Step` has a case for each way to go on, and `Correct.lean`, `Loop.lean`, `Outcomes.lean` and `Threads.lean` split over them; the trusted core would grow by a step, by the state between two calls and by what an exception
  in between leaves. The described loop needs none of it.
- **The step of ADR-63 for all of them** (`SequenceEqual` of the sequence with itself and a comparer that counts). It works for `Count` and `First` with an object that holds the state, and not for `Where`: the model reads all entries before the first call and gets stuck when a call changes an array. It also has no texts as entries.
- **Copy the source first, then go through the copy.** Wrong: if the function writes into the source, .NET sees it. The trial has the case (`[1, 2, 3]` becomes `[1, 2]`).
- **Describe only chains that end at once,** and read `xs.Where(p).ToArray()` as one call. C# creates the delegate of a lambda between the two calls, with a branch for its cache. The extractor would have to recognise code instead of calls, and the order of the null checks would be lost. Decision 6 gives the same protection without that.
- **The IL of `System.Linq` itself.** It uses spans, `IEnumerator<T>` and type tests for its fast paths, far outside of the profile (as ADR-63 found).
- **A sequence as a function from positions to values in the rules only.** A clause would speak of something the code does not have, and the connection between the two would be trusted.

## What is trusted

Nothing changes with this ADR. These are the additions to expect. Every pull request names its own again.

| Addition | Issue | Why it cannot be avoided |
|---|---|---|
| IL of each described method in the extractor, and an assumption that it does what the source of .NET says | 568, 569 | The same kind as A46. The first of the two issues adds one assumption for all of these methods, the other extends its list |
| Two externals in `Model.lean`: the length and the entry of "an array or a list" | 568 | `Count<int>(IEnumerable<int>)` is one method in the metadata, for both. Today one external reads lists and an instruction reads arrays |
| `isinst` on an array or a list says null for a class of the image | 569 | `Where<int>` is one method too, and its source is an array in one call and a query in the next. Today the model is stuck there. Without it, a method with both has to be refused |
| An external "new list with the entries of this array" | 569 | `ToList`; the model can make arrays and no lists |
| `Items` in `Rule.lean` sees the arguments and can end at a bound | 567 | The meaning of a clause. See there |
| A kind of sequence for `IEnumerable<T>` and the assumption about the caller | 571 | See there |

No issue needs a new case of `Step`, of `Obj` or of `Kind`, and none a new axiom. If one does, this ADR is wrong at that point and is changed first.

## What .NET does

Read at the tag `v11.0.0` of [dotnet/runtime](https://github.com/dotnet/runtime/tree/v11.0.0/src/libraries/System.Linq/src/System/Linq): `Count.cs`, `AnyAll.cs`, `First.cs`, `Where.cs`, `Where.SpeedOpt.cs`, `Select.cs`, `Select.SpeedOpt.cs`, `ToCollection.cs`, `Take.cs`, `Iterator.cs`, `Enumerable.cs`, and `List.cs`, `ImmutableArray_1.cs`,
`ImmutableArray_1.Minimal.cs`, `ImmutableArrayExtensions.cs`, `ValueTuple.cs`.

- `Count(p)`, `Any(p)`, `All(p)`, `First(p)` throw `ArgumentNullException` for a null source and then for a null function. They go through a span if the source is **exactly** a `T[]` or a `List<T>` (`TryGetSpan` compares `GetType()`), and otherwise through the enumerator. An array of a derived type is not exactly a `T[]`. The entries are the same.
- On the way through the span nobody looks at the version of the list. A function that changes a list does not cause an exception there, and the loop keeps the length and the buffer of the start. `List<T>.Enumerator` throws `InvalidOperationException` after a change. **So a function that changes the length of the list it is called for has no meaning here.** No
  described method changes a list today; the issue about `Add` ([573](https://github.com/simon-ai-labs/selvage/issues/573)) has to refuse it or get stuck.
- `First(p)` without a match throws `InvalidOperationException`, `FirstOrDefault(p)` yields `default`.
- `Count()` and `Any()` ask `ICollection<T>.Count` and call nothing for a list. For a query `Count()` calls every function of the chain, also that of `Select`.
- `Where` and `Select` check both arguments for null at once and call nothing. For an empty array they return an empty array and no new object. `Where(p).Where(q)` is combined into one condition that calls `q` only if `p` holds, `Where(p).Select(f)` into one iterator, and `f` is called after `p` for each entry. An enumerator is made
  for each reading, and a second reading calls everything again.
- `ToArray()` of a query without entries returns `Array.Empty<T>()`, so two empty results can be one object. `ToList()` always makes a new list.
- `Take(n)` is empty for `n <= 0` and everything for an `n` beyond the end; null is an `ArgumentNullException`.
- `ImmutableArray<T>` has one field, the array, which is null for `default`. `Length`, `IsEmpty` and the indexer throw `NullReferenceException` then, `IsDefault` and `IsDefaultOrEmpty` do not. `==` compares the references of the arrays. `IEnumerable<T>.GetEnumerator()` throws `InvalidOperationException` for `default`. `ImmutableArrayExtensions` has its own `Select`, `Where`, `Any`, `All`,
  `First` and `ToArray`, which C# prefers; it has no `Count(p)`.
- `ValueTuple<T1, T2>` is a struct with two public fields `Item1` and `Item2` and a constructor that stores them.

## For the issues that wait

The order is 567, then 568, then 569. 570 is needed for a rule about the result of `ToList`. 571 and 579 need only this ADR, and go further with 567. 580 is 1.8.0 and needs 567.

### 567: conditions over entries

**Mechanism.** `Items` in `Rule.lean` stays the meaning of a clause. Three changes, all in `Rule.lean`:

1. `Items.entries` evaluates with `args := [x, y] ++ v.args` and keeps `result`, instead of `args := [x, y]` and no result. A condition then reads argument `n` of the call at `n + 2`. Every contract of today reads only 0 and 1 there, so it means what it did.
2. `Items` gets `upTo : Option Observation := none`, a number of the type `int`. With it both sequences are cut with `List.take n.toInt.toNat` before they are compared. Without it nothing changes.
3. `Contract.items` is a list already. Only `IrTypeChecker.Check` and the proof search stop at one; the trial has a proven rule with two.

**What #580 asked of the clause:**

- *A local variable as the sequence or in the condition:* accepted. A place is `.arg n`, and `Invariant` sees the arguments of the call, then those at the head of the loop, then the local variables. `Place.at` has no upper limit for `n`, so `Items.left` can be one already, and change 1 lets the condition name them.
- *A bound that is a value:* accepted, change 2. It is an `Observation`, so it can be a parameter, a local variable, a field or a length. `entryStep n` with a constant stays as it is.
- *Null, a negative bound, a bound above the length:* accepted, with the meaning of `xs.Take(n).All(p)` in .NET: a negative bound is no entry, one above the length is all entries, null is no value, because the clause also reads the length (ADR-63, decision 3). All of it is computed from the state at the head of the loop, and `old` of a place chooses the heap as for every other place.
- *Both directions in the proof search:* accepted as a demand on 580, not on 567. The two facts are `below_next` ("below i + 1" is "below i" and the entry at i) and `below_entry` (the clause gives the entry at a position below the bound), both proven in the trial.
- *One form for a symbolic position:* accepted; **580 introduces it and 567 does not need one.** A condition over all entries is proven at the one position that `Env.index` stands for, and its entry is `Loc.item`. 567 must not add a second form.

C# writes the bound as `xs.Take(i).All(x => …)`. 567 puts the meaning into `Rule.lean`, so that it changes once, and the binder refuses `Take` with `SEL1002` until 580 can prove something with it.

**Files.** `Rule.lean`; `Loop.lean`, `Renaming.lean`, `Observe.lean`, `Tactic.lean` and `Terms.lean` (`Compared` has one `Items`, it becomes a list); `Ir/IrTypeChecker.cs`, `Ir/IrObjects.cs`, `Ir/IrHeap.cs`, `Binding/Predicates.cs`, `Binding/ObjectTranslator.cs`, `Emit/LeanEmitter.cs`, `Ir/IrJsonWriter.cs`.

**Refuse:** a condition inside of another one; a condition that reads a list, a set or a dictionary of an entry; a condition that has no value for some entry (`IsTotal`).

**Traps.** `Items.entries` says false where the expression has no value. Behind `!` that turns into true while C# throws: `!xs.All(x => x < limits.Max)` with `limits` null. So `IsTotal` has to cover the places of the call as well, and a place that can be null makes the clause refused unless the condition itself asks first. (Corrected with [ADR-73](ADR-73-conditions-over-entries.md): a place that C# reads for every entry is read once more beside the comparison, so the
clause has no value where C# throws, and a place that `Spec.Requires` names as not null is there. Refused is what is read only for some entries.) Two conditions over the same array must
not be taken for one (ADR-63, decision 5). `old` has to be allowed in a condition on purpose or refused, never ignored.

**Done** in [ADR-73](ADR-73-conditions-over-entries.md), with `count` for 568. `Observation`s of the condition start at `IrObservation.CallRoot` for the arguments of the call, and `Items.own`, `Items.late` and `Items.plain` in `Symbolic.lean` say what a condition reads.

### 568: `Any()`, `Count()`, `Count(p)`, `First(p)`, `FirstOrDefault(p)`

**Mechanism.** Described loops with the body of `countBody`, over the two new externals. `Any()` and `Count()` on an array or a list read the length, without a loop. `All` and `Any` with a condition stay as ADR-63 has them. Each loop gets its theorem in a new file beside `Count.lean`, written like `counts`, and a place in `Symbolic.lean` where the call is replaced, as `isCounter` and `countVC` do it. There
the function is run once at the position `Env.index`; it has to return and to leave the heap as it was, otherwise the rule stays open.

`First(p)` ends at some position. After it the run goes on with `Env.index` as this position, so the entry is `Loc.item`, with the facts that it lies below the length and that the condition holds there. A second `First` on the same path stays open until 580 has its form for positions.

In a clause `xs.Any(p)` is there already, `xs.Any()` and `xs.Count()` are the length. `xs.Count(p)` as a number needs `List.countP` in `Items.read`, a switch beside `anyOrder`. Do it in 567 if both are in work at the same time, so that `Rule.lean` changes once.

**Files.** `Model.lean`, `Paths.lean`, `Decode.lean` only for the two externals and what splits over externals; `Symbolic.lean`, `Correct.lean`, `Loop.lean` and the new file; `ProgramPredicates.cs`, `ProgramExtractor.cs`, `ProgramPaths.cs` (it refuses loops unless the contract has one; a described loop is allowed by its token), `SyntheticTokens.cs`, `ProgramText.cs`; `Predicates.cs` for the clauses.

**Refuse:** `First()` and `Last` until somebody asks; a function that is no lambda or method group the model knows; `FirstOrDefault` where the entry is a struct or a tuple, until its default exists as an object. `Kind.zero` is null for them, and that is not the default of .NET.

**Traps.** The null checks come in the order source, function. `First` throws `InvalidOperationException` both for no entries and for no match. An entry null of `FirstOrDefault` and no match look alike. `Count` cannot overflow here, because the model has at most `0x7FFFFFC7` entries. An object behind `IReadOnlyList<T>` goes through its
**enumerator**, while A44 speaks only of `Count` and the index: extend A44 to "its enumerator yields the same entries in the same order".

**Done** in [ADR-74](ADR-74-searches.md). `First` needed no position that stays: the position of the match is put into the facts of the run, and the entry follows from it.

### 569: `Where` and `Select` with `ToList` or `ToArray`

**Mechanism.** Decisions 5 to 7, as `chained` in the trial: one class for an array or a list, one for `Where`, one for `Select`, below one class with `Length`, `Take` and `current`; `ToArray` and `ToList` over that class. The field `current` is read into a local variable before the function is called and written after it, so a function that reads the same query again does no harm.
All classes are in `Image.optionals`.

The theorem is about one class at a time: if the source yields the entries `ys`, then `Where` yields `ys.filter p` and `Select` yields `ys.map f`. `filters` is the case without the virtual calls. The proof search needs a new object with an unknown number of entries, and about its entries what the clauses of the rule say (567): that a condition `q` holds for every entry of the result of
`Where(p)` follows from "`p` gives `q`" at one position, and for `Select(f)` from "`q` holds for `f` of the entry". Without 567 nothing can be said about the result but its length.

**Files.** As 568, and `ProgramModel.cs` and `ProgramOverrides.cs` for the synthetic classes. A range of its own in `SyntheticTokens.cs`.

**Refuse:** a query that is returned, passed to a method of the user, stored in a field, an array or a captured variable (`SEL1101`); `Where` and `Select` with the index as a second parameter; any other method on a query; `Select` to a type the model does not have.

**Traps.** `ToArray` without entries is `Array.Empty` and can be the same object as another result; `ToList` never is. `ToArray` of an array is a copy. The function is called again for each reading. `Count()` of a query calls the function of `Select`. An array of structs that the described body makes holds null in the model where .NET has zeros; it may be seen only inside the body, after every position was written. The
first part of `Where(p).Where(q)` is asked first, and `q` only if it holds.

**Done** in [ADR-75](ADR-75-queries.md). One theorem about the loop of the end covers `Where`, `Select` and both ends. Instead of an external that makes a list from an array, the model has one for a new array or list and one that puts an entry at its end. `Any`, `Count`, `First` and `All` behind a query are not covered.

### 570: a list as a result

**Mechanism.** Nothing new in the model: the kind of the result is `.items true k`, `resultVal` is not used for a reference, and `Image.step` and `Items` read the length and the entries of a place at `.result` already (`onlyPositives` has an array there).

**Files.** `SignatureProfile.cs` and `ContractBinder.cs` (`SEL1009`), `ObjectTranslator.cs`, `Predicates.cs` (it refuses `IrPlace.ResultRoot`), `ProgramExtractor.cs`; `SourceTrace.cs`, `IrHeap.cs` and the search for counterexamples, which has to show the list.

**Refuse:** `IEnumerable<T>` as a result, because it may be a query that runs after the method has ended; `IList<T>` and `ICollection<T>`; a query behind `IReadOnlyList<T>` cannot occur, because it does not implement it.

**Traps.** The result can be the list of the caller itself, or a field: that is allowed and has to be seen, `r.Count` after the call is then also that of the parameter. An array can be returned as `IReadOnlyList<T>`; `Image.step` and `Items.read` do not ask which of the two it is, so a clause reads both. `Kind.accepts` takes any reference for `.items`, so the type of the returned object is a matter of the
type check in the extractor (`ProgramTypes`) and not of Lean. Null is a possible result; a clause about entries then has no value.

**Done** in [ADR-76](ADR-76-lists-as-a-result.md). The model needed nothing, as said here. What was missing above is the proof search: a condition over the entries of the result (`r.All(…)`) had none, and has one now for a new array, for null and for a parameter that is returned.

### 571: `IEnumerable<T>`, `ImmutableArray<T>` and more entries

Decided and built in [ADR-77](ADR-77-more-sequences-and-entries.md). It corrects one point of this section: an `ImmutableArray<T>` is the reference to its array and not a struct with one field.

**Mechanism.** A parameter of the type `IEnumerable<T>` is a list in the heap, as for `IReadOnlyList<T>`, and only the described methods of 568 and 569 take it. The assumption (a new one beside A44): the object yields finitely many entries of the type, the same ones in the same order at every pass, without an exception and without an effect that the method or the rule can see.

`ImmutableArray<T>` is a struct of ADR-23 with one field, the array. `default` is the struct with null there. `Length`, `IsEmpty` and the indexer are an access to the array and end in `NullReferenceException` by themselves; `IsDefault` is a comparison with null. Its LINQ methods are those of `ImmutableArrayExtensions`, with their own exceptions, and are described separately.

**Files.** `ProgramTypes.cs`, `ProgramExtractor.cs` (`HasReadOnlyLists` has the check for implementing types), `ProgramAddresses.cs`, `SignatureProfile.cs`, `ContractBinder.cs`, `ReferencedLayout.cs`; `docs/assumptions.md`.

**Refuse:** `IEnumerable<T>` if a type of the assembly implements it for `T` or something that converts to `T`, which includes the classes C# makes for `yield`; `foreach` over it until 572; `default(ImmutableArray<T>)` behind `IEnumerable<T>` belongs to the caller and is excluded by the assumption (its enumerator throws).

**Traps.** `string` is an `IEnumerable<char>`. An `IEnumerable<Base>` can be a `List<Derived>` and an array `Base[]` a `Derived[]`: entries of an open class can be of a class the model does not know, and a store into such an array can throw `ArrayTypeMismatchException`. Two parameters can be the same list. `==` of two immutable arrays asks for the same array, not for the same entries. An entry that is a struct is a reference in the model
and can be null there, which .NET excludes: `World.Ok` does not say it is not, so either the rule gets it as a hidden condition over all entries (567), or the rule stays open. It must not be taken for granted in the proof search alone.

### 579: tuples

Decided and built in [ADR-78](ADR-78-tuples.md), which also says what the IL of `==` is.

**Mechanism.** ADR-23 is enough, and the Lean model does not change. `ValueTuple<…>` with two to seven parts is a class in `Image.structs` with the fields `Item1` to `Item7` and a described constructor that stores them, one class for each list of type arguments. A tuple is then a reference to an object that only its constructor writes. The names in the source are
another name for the same field; Roslyn says which (`IFieldSymbol.CorrespondingTupleField`).

**Files.** `ProgramExtractor.cs` and `ProgramAddresses.cs` (the structs), a range in `SyntheticTokens.cs`; `SignatureProfile.cs`, `ContractBinder.cs`, `ObjectTranslator.cs`, `IrObjects.cs`; the search for counterexamples and `SourceTrace.cs` to show a tuple.

**Refuse:** a store into a part (`t.Item1 = 1`), as for every struct (ADR-23, decision 2); eight parts and more, which .NET nests in a field `Rest`; `Equals`, `GetHashCode`, `CompareTo` and `ToString`; a part of a type the model does not have.

**Traps.** `==` of two tuples is no call but what the compiler writes, part by part; it was not looked at in the IL for this ADR, so look first. `default` of a tuple is an object with zeros, not null. A tuple inside of a tuple and one in an array are references that Lean can take for null; see 571. `List<(int, string)>` and the tuple itself have different tokens for the same type in
different signatures: number them by type, not by token.

### 580: loops of the user

**Mechanism.** A loop with `Spec.Invariant` and a described loop are the same thing for the model, and both are proven with `loop_rule`. So nothing in `Model.lean` changes. 580 adds to the proof search what the described loops do not need: an entry at a position that is an expression.

**The form.** One form, added by 580 and used from then on by everybody: an entry of an array or a list at a position, as `Loc.entry` for a reference and `Term.entry` for a number, as 580 plans it. `Loc.item` is the special case where the position is `Env.index`, and becomes one. `Loc` does not know `Term` today, and the two would become mutual definitions; if that costs too much, the position can be a number that names a value of `Env`, with an
equation as an assumption. This was not tried. That two reads at equal positions are equal is not covered, as 580 says: 567 and 568 do not need it, `First` twice does.

**Files.** `Terms.lean`, `Facts.lean`, `Symbolic.lean`, `Correct.lean`, `Invariants.lean` (`arriving` wants all local variables to be numbers, `opening` and `closing` fail if a rule has `items`), `Loop.lean`, `Tactic.lean`; `LoopTranslator.cs`, `IrLoop.cs`.

**Refuse:** a store into an array or a list that was there before the call, in the first step; a list as a local variable that the loop replaces, unless the invariant says what it is.

**Traps.** A wrong invariant must leave the rule open: it is an input of the proof and no part of the statement (ADR-12), and it stays that way with conditions over entries. The proof of a position inside is needed before the read, otherwise the exception is the result. A `Spec.Invariant` inside of a function that a described loop calls is not followed.

## Limits

- This ADR proves nothing for a user. Until the issues above are done, `Count(p)`, `First`, `Where` and `Select` stay `SEL1101`.
- Functions that change something are followed by the model and not by the theorems of the trial. A method with one stays open.
- A query that is returned or stored stays outside for good: what it yields depends on what happens after the method.
