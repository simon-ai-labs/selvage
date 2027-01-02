# Comparing objects and order lines with Selvage

`Spec.SameValues` and `Spec.SameValuesInAnyOrder` are in the published package from `1.0.1` on. [Comparison.cs](../samples/Reconciliation/Comparison.cs) and [Manifests.cs](../samples/Reconciliation/Manifests.cs) have the contracts
and [Program.cs](../samples/Reconciliation/Program.cs) exercises the list operations.

## Choose what equality means

| Question | Expression | Scope |
|---|---|---|
| Is this the very same object? | `ReferenceEquals(a, b)` | Identity, including two nulls |
| Do all stored values agree? | `Spec.SameValues(a, b)` | Structural equality in a clause |
| Did the method preserve all stored values? | `Spec.SameValues(a, Spec.Old(a))` | Compares two heaps even if the addresses coincide |
| Is the result a distinct copy with the original content? | `!ReferenceEquals(copy, a) && Spec.SameValues(copy, Spec.Old(a))` | Distinct root. Children may be shared |
| Does only the business key matter? | `a.Sku == b.Sku` | Guard both objects against null first |
| Do two arrays or lists agree, position by position? | `Spec.SameValues(a, b)` on two array or `List<T>` parameters | Proven for every length, including null and null entries |
| Does order not matter, but multiplicity matter? | `Spec.SameValuesInAnyOrder(a, b)` on two array or `List<T>` parameters | Proven for every length if the code compares how often each entry occurs |
| The same for an `IEnumerable<T>`, or by sorting | `SameManifest(Sorted(a), Sorted(b))` | Runtime only, by a total key consistent with equality |

For two null operands the comparison is true. For one null it is false. Otherwise it compares each
instance field, descending into each child with the same null guards. Private storage and auto-property
backing fields count. Static fields, computed getters, `Equals`, `GetHashCode` and operators are never
invoked. An empty object has no differing fields. A shared child and two distinct children with equal
values give the same answer. Use separate identity clauses when ownership matters.

```csharp
[Verify]
public static bool SameLine(Line? a, Line? b)
{
    Spec.Ensures((bool same) => same == Spec.SameValues(a, b));

    if (a is null) return b is null;
    return b is not null && a.Sku == b.Sku && a.Units == b.Units && a.UnitCents == b.UnitCents;
}
```

Adding an instance field changes this contract automatically. A method that forgets the new field
must still establish equality for every possible value of it. Review the changed contract digest
before accepting it. Use a projection onto a smaller type if a cache, timestamp or other stored
state is deliberately irrelevant.

Operands must be object paths rooted at parameters, `this` or the result. Guard any intermediate
object before dereferencing it. For a literal null test use `a is null`. A precondition uses entry
state. In an Ensures clause, placing `Spec.Old` around either operand selects the entry heap for
its entire subtree. The result has no entry state. Direct runtime calls to the marker are errors.

In the example, `SameLine` compares immutable records. Its postcondition refers to the fields at
return. For mutable inputs, use `same == Spec.SameValues(Spec.Old(a), Spec.Old(b))` to specify the
answer from the original values. To also forbid a change in content, add an Ensures clause with
`Spec.SameValues(a, Spec.Old(a))` for each input. Neither clause alone forbids replacing a nested
object with an equal one.

The expansion accepts sealed, non-generic classes and sealed record classes from the current assembly
with `object` as base, and leaves of type `bool`, `int`, `long` or enums over int or long of the same assembly or of a DLL delivered with it.
It rejects recursive type graphs, instance events, ordinary classes with primary constructors,
unsupported fields (including strings, arrays in a field, and collections), and more than 128 expanded fields
per comparison. Every occurrence counts. This bounds frontend work on branching type graphs.
The Lean heartbeat limit and wall-clock budget are unchanged. Reaching a limit leaves the rule open.
See [diagnostics](diagnostics.md) and [the object model](adr/ADR-05-objects-enums-lambdas.md).

## Compare two arrays of any length

```csharp
[Verify]
public static bool SameLines(Line?[]? expected, Line?[]? actual)
{
    Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));

    if (expected is null) return actual is null;
    if (actual is null || expected.Length != actual.Length) return false;
    for (var i = 0; i < expected.Length; i++)
    {
        if (!SameLine(expected[i], actual[i])) return false;
    }

    return true;
}
```

The rule says: both arrays are null, or they have the same length and matching entries at every position. It is proven for
every length, without a precondition and without an invariant written by the user. The entries may be `int`, `long`, an enum over them, or a
sealed class that `Spec.SameValues` accepts by itself. An open class is refused, because its array may really be one of a derived class.

The proof follows one loop with a counter from 0 in steps of 1, in the method itself; the loop may call other methods of the assembly.
Both operands are parameters. A rule can compare several pairs, one of them in any order ([ADR-73](adr/ADR-73-conditions-over-entries.md)). Another loop leaves the rule open (`SEL3001`). The reasons are in
[ADR-10](adr/ADR-10-arrays-and-loops.md).

## Compare two lists

The same line of contract works for two `List<T>` parameters with the same types of entry, and the same loop with `Count` and an index is proven.
With `SequenceEqual` there is no loop to write, and the rule is about the comparer that is passed:

```csharp
[Verify]
public static bool SameSequence(List<Line?> expected, List<Line?> actual)
{
    Spec.Requires(expected is not null && actual is not null);
    Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));

    return expected.SequenceEqual(actual, EqualityComparer<Line?>.Create(Comparison.SameLine));
}
```

`SequenceEqual` throws for null, so the precondition is needed. A comparer that looks only at the article is refuted with two lines that differ in the units.
The comparer has to be made in the method, from a method or from a lambda that captures nothing.

For arrays write `Enumerable.SequenceEqual(a, b, comparer)`. The compiler binds `a.SequenceEqual(b, comparer)` on arrays to `MemoryExtensions`, which the model does not know.

## Compare in any order

`Spec.SameValuesInAnyOrder(a, b)` says: both are null, or they have the same length and every entry occurs equally often in both. That is
the same as "some order of `b` matches `a` at every position"; Lean has a proof of it (`anyOrder_iff`).

```csharp
if (ordered.Count != packed.Count) return false;
for (var i = 0; i < ordered.Count; i++)
{
    if (Occurrences(ordered, ordered[i]) != Occurrences(packed, ordered[i])) return false;
}

return true;
```

`Occurrences` is an ordinary method with one loop that takes the list and the entry, in this order, and returns an `int`. It needs no contract. If the code only asks whether
every line is there at all, it is refuted with lists that contain a line unequally often. The run time grows with the square of the length.

A comparison written with `foreach`, LINQ with a condition other than `Any`, `All`, `Count`, `First`, `FirstOrDefault` and `Where` ([ADR-63](adr/ADR-63-any-and-all.md), [ADR-74](adr/ADR-74-searches.md), [ADR-75](adr/ADR-75-queries.md)), sorting, and a comparer from a field or a parameter leave the rule open or are refused. The full list is in
[ADR-14](adr/ADR-14-lists-comparers-any-order.md).

## Run the application

Use the repository toolchain and a fresh NuGet package directory. Every local build of the SDK has the
same version, so NuGet would otherwise keep using an earlier copy from its cache.
Run from the root with a .NET 11 SDK satisfying the lock and the pinned Lean installation available.

```sh
dotnet pack pack/Selvage.Sdk -c Release -o artifacts/packages
(export NUGET_PACKAGES="$(mktemp -d)" && cd samples/Reconciliation && dotnet run -c Release)
```

The example checks new instances, shared lines, missing positions, reordered manifests, price changes,
duplicate counts, empty sequences and lazy enumerators. Its two-position dispatch document has fixed
slots, including empty ones. The program also compares variable-length lists using
`EqualityComparer<Line?>.Create(Comparison.SameLine)`. The comparer is used only for equality.
A hash-based collection would need a consistent hash function too. The sorting key must evolve with
the element fields. An unordered set comparison would lose multiplicity.

## Review of the .NET implementation

Reviewed on 2026-12-23. The [release index](https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json)
listed SDK 11.0.101 and runtime 11.0.1. The repo [lock](../eng/toolchain.lock.json) selects SDK
11.0.100 with patch roll-forward and Lean 4.37.1. The installed 11.0.100 compiler reported
`5.12.0-1.26529.118`. The following layers have different responsibilities.

1. **Build inputs.** [SDK C# targets](https://github.com/dotnet/sdk/blob/v11.0.101/src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.Sdk.CSharp.targets)
   add configuration symbols. [SDK dependencies](https://github.com/dotnet/sdk/blob/v11.0.101/eng/Version.Details.xml)
   include Roslyn. [Selvage.Build.targets](../pack/Selvage.Build/build/Selvage.Build.targets) captures
   the actual sources, generated files, defines, references, language version, checked mode and output
   path. Re-parsing the project with defaults could bind different branches, especially `REFUTED`.
2. **Compiler semantics.** Roslyn's [record operator](https://github.com/dotnet/roslyn/blob/release/11.0.1xx/src/Compilers/CSharp/Portable/Symbols/Synthesized/Records/SynthesizedRecordEqualityOperator.cs)
   can call typed Equals. [SynthesizedRecordEquals](https://github.com/dotnet/roslyn/blob/release/11.0.1xx/src/Compilers/CSharp/Portable/Symbols/Synthesized/Records/SynthesizedRecordEquals.cs)
   considers equality contracts, base equality and emitted fields. [Object.Equals](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Object.cs)
   can dispatch to user code. Treating record `==` as a field conjunction would change its meaning.
   The new marker is resolved by symbol. [StructuralComparison.cs](../src/Selvage.Frontend/Binding/StructuralComparison.cs)
   uses instance field symbols and metadata names, sorted ordinally. Existing explicit property reads
   can use [AssociatedSymbol](https://github.com/dotnet/roslyn/blob/release/11.0.1xx/src/Compilers/Core/Portable/Symbols/IFieldSymbol.cs).
   Observation indices now use a dictionary with the existing structural equality and retain first-use
   order in the emitted list. This removes a linear scan on every insertion. Hashing still walks a path.
3. **Assembly binding.** [ProgramExtractor](../src/Selvage.Backend.Lean/ProgramExtractor.cs)
   resolves named fields via [TypeDefinition.GetFields](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Reflection.Metadata/src/System/Reflection/Metadata/TypeSystem/TypeDefinition.cs)
   and adds their tokens even if the method never reads them. For each structural owner the CLI
   independently checks the full set of instance field names and types against the contract, including
   empty types and private backing fields. A mismatch blocks proof generation and reuse (SEL1101).
   The choice of owners, metadata decoding and translation to observations remain trusted (A16).
   An explicit projection only requires its named fields.
4. **Lean.** The marker expands to existing null checks, conditionals, conjunctions and scalar equality.
   [Rule.lean](../proofs/Selvage/Program/Rule.lean) quantifies over admissible arguments and heaps.
   [Symbolic.lean](../proofs/Selvage/Program/Symbolic.lean) tracks whether each expression is defined.
   Conditional guards make a missing child below null harmless only on a skipped branch.
   [Conditions.lean](../proofs/Selvage/Program/Conditions.lean) connects the symbolic conditions to
   the obligation. The change to symbolic execution and its soundness proof is described below.
   The collection extensions change the execution model. The toolchain lock and allowed axioms are unchanged.
5. **Collections.** [List](https://github.com/dotnet/runtime/blob/v11.0.1/src/libraries/System.Private.CoreLib/src/System/Collections/Generic/List.cs)
   has storage, logical size and a version. Equality of backing storage would depend on capacity and
   mutation history. [Enumerable.SequenceEqual](https://github.com/dotnet/runtime/blob/v11.0.1/src/libraries/System.Linq/src/System/Linq/SequenceEqual.cs)
   can take [spans for exact lists and arrays](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/Enumerable.cs),
   compare counts and indexers, or enumerate both sources. [MemoryExtensions](https://github.com/dotnet/runtime/blob/v11.0.1/src/libraries/System.Private.CoreLib/src/System/MemoryExtensions.cs#L3482-L3528)
   checks lengths and uses the supplied comparer for reference elements. [EqualityComparer.Create](https://github.com/dotnet/runtime/blob/v11.0.1/src/libraries/System.Private.CoreLib/src/System/Collections/Generic/EqualityComparer.cs#L28)
   supplies the element delegate. The SequenceEqual, MemoryExtensions and EqualityComparer source
   files matched between v11.0.0 and v11.0.1 in this review.

## Follow a price field through the compiled example

After the acceptance script, open `artifacts/acceptance/Reconciliation/net11-release/`.
The token numbers below identify rows in this particular module and may change on a rebuild.

1. In `SAMELINE635B3A55/hull.lean`, the entry method `0x06000025` branches on nulls, then
   calls the getters for Sku, Units and UnitCents in that order. The final two `callvirt`
   instructions name `get_UnitCents` (`0x06000007`). Both return 64-bit integers for `ceq`.
   Earlier branches can return false before either price is read.
2. That getter loads its receiver and uses `ldfld` on `0x04000003`, the backing field
   `<UnitCents>k__BackingField`. The table identifies it as an Int64 field on Line
   (`0x02000002`). There is no call to the contract marker in the compiled method.
3. Independently, the contract has eight observations. The first two test nulls. The next
   six form three pairs ordered by metadata name. The price is at zero-based indices 4 and 5,
   before Units even though the method checks Units first. Both paths use `0x04000003`.
   The proof therefore relates the control flow to a separately constructed condition.
4. In `SNAPSHOT4A325A1A/hull.lean`, the path to the second price contains two tokens,
   `[0x04000006, 0x04000003]`. The result path uses the final heap and the argument path
   uses the entry heap. A separate `.same` observation tests root identity. Sharing either
   line remains legal. The method uses `newobj` and stores the original line references.
5. The generated theorem has type `contract.Obligation Extracted.body`. To establish it,
   Lean checks decoding, valid paths, the method signature and total correctness under the
   precondition. A counterexample instead executes a concrete input against the DLL. In the
   broken price comparison, both lines have SKU −2 and two units, but one costs
   4,611,686,018,427,387,903 cents and the other 7. The omitted comparison changes the answer.

## Why the symbolic execution changed

With the library before the change both methods of the example exhaust the default heartbeat budget and stay
open. The change keeps the ordinary C# code and the default limits.

The symbolic run reads fields while preparing the precondition, evaluating instructions and checking
the postcondition. When `a.Sku` and `b.Sku` are read, the two locations could alias. The solver gets
the fact that their addresses differ or their original Sku values agree. Previously every subsequent
read could introduce that disjunction again. The cost of splitting on redundant disjunctions can grow
quickly. Changing how many times the C# getter runs does not eliminate the other reads.

[Symbolic.lean](../proofs/Selvage/Program/Symbolic.lean) now consults the current path's read history
using the pair of symbolic location and field token. On the first read it emits congruence with
previous locations for this field. On a repeat there are no new pairs. Any location added in between
already compared itself to the first one. No object values are memoized. `readOld` still checks
writes, including writes through an alias, before reaching `readBase`. Null and numeric range
checks are unchanged. [Sound.lean](../proofs/Selvage/Program/Sound.lean) applies the existing
congruence lemma to the selected history for both numeric and reference fields. Even a missing
assumption would leave a stronger proof obligation. No new equality is assumed.

[Kernel self-tests](../proofs/Selvage/Program/ConformanceExamples.lean) distinguish a repeated read from a
different field on the same object. The digest of the library changes, so evidence has to be generated
again. The Release build renews the library of a project when it differs from the one in the package.

## Measured effect on the example

Both runs used the same frontend, SDK 11.0.100 and Lean 4.37.1 on Linux x64 with the default limits;
only the Lean library differed (2026-12-23).

| Method | Library before the change | Library after the change |
|---|---|---|
| SameLine | Unknown, SEL3002 | Proven, SEL0000 |
| Snapshot | Unknown, SEL3002 | Proven, SEL0000 |

Both proofs list only `Classical.choice`, `Quot.sound` and `propext`. The console application passed
7,212 runtime checks. These results describe the two methods and this application. They give no
speedup estimate for other methods.

## Finite traversal

For two non-null `int[]` parameters the following body also establishes ordered `Spec.SameValues`.

```csharp
return Enumerable.SequenceEqual(Enumerable.Reverse(expected), Enumerable.Reverse(actual));
```

[ADR-13](adr/ADR-13-finite-traversal.md) describes the exact Release instruction sequence, termination
and disposal. The CLI binds the framework assembly identities and records hashes of the verification
runtime in the generated proof file. Lists represent entries from zero up to Count, regardless of capacity.
A result of `Reverse` goes directly into `SequenceEqual`; any other use of it is `SEL1101`. Use ordinary lists with valid storage. Aliases are allowed. No thread or callback may modify the
collections or their elements during comparison. The LINQ path assumes no derived list replaces interface methods.

## What remains

Arrays and `List<T>` parameters are proven, see above. An arbitrary `IEnumerable<T>` needs a model of `MoveNext`, `Current`, exceptions and disposal, and
`foreach` with an invariant is covered by [ADR-80](adr/ADR-80-foreach.md), but not as a loop that compares. Sorting before a comparison needs a proof that the result is a permutation.
How the methods of .NET behave was read in their sources and is an assumption (A20 in [assumptions](assumptions.md)); it does not follow from the name of a method.
