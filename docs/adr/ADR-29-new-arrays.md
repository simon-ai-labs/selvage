# ADR-29 - New arrays of a constant length

**Status:** accepted and implemented (2026-12-24). Extends [ADR-10](ADR-10-arrays-and-loops.md). **The trusted model changes:** creating an array, storing into it, reading entries of every width, `Array.Empty<T>()`
and the steps of a clause into an array are new, and an iterator of `Enumerable.Reverse` now reads the entries when it runs. The axioms and the lock are unchanged.

## Context

Small arrays are everywhere: `new[] { a, b }` as an argument or a result, `[]` for nothing. Until now every method that made one was `SEL1101`, no clause could speak about an entry, and an array could be neither a result nor read out of a field
([issue 112](https://github.com/simon-ai-labs/selvage/issues/112)).

## Decision

1. **An array is an object with a type of entry and a list of values, and it knows the type it was made with.** `newarr` adds one to the heap, full of zeros, `false` or null (ECMA-335 III.4.20). What the compiler does not store, because it is one
   of these values, is therefore right as well: `new[] { 0, a }` has a single store.
2. **A store replaces one entry.** `stelem` checks null first, then the index, and then what it stores (III.4.26, III.4.27; `CastHelpers.StelemRef` in
   [CastHelpers.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/CastHelpers.cs)). A store behind the end is `IndexOutOfRangeException`.
   An object goes only into an array whose class of entry it is known to be of. For any other object .NET may throw `ArrayTypeMismatchException`; there the model has no next step and the rule stays open (`SEL3001`).
3. **The type of an entry says its bits, not its name.** The runtime takes a `uint[]` for an `int[]` and an array of an enum for one of its numbers (I.8.7.1). The tables therefore name the entries of `int`, `uint` and enums over them alike, and those of `long` and
   `ulong` too; the instruction that reads says how. An instruction works only on entries of its size.
4. **An array of a class from outside is one of that class only if the class is sealed**, as in ADR-10: an array in a field, a parameter or a result of type `Open[]` may really be a `Derived[]`. A new array has exactly the type in the code, so there the class may be open.
5. **An array of strings has a shape of its own.** Whether two strings are one object must stay invisible ([ADR-21](ADR-21-strings-by-content.md)). The check of all paths ([ADR-08](ADR-08-valid-paths.md)) knows such an array and gives its entries the shape of a string.
   Two arrays may be compared by reference, because that says nothing about the strings in them. A method outside the assembly may take one, because the model assumes nothing about what that method does.
6. **An array of strings may go on as another type only where no entry of an object is read.** `new Holder(n.Items)` for a parameter of type `IReadOnlyList<string>` gives the array the shape of any object, and `ldelem.ref` on an object would then bring a string back as a
   reference. So a program is valid in one of two ways, and all its methods in the same one: either no array of strings goes on as an object, or none of its methods reads an entry with `ldelem.ref` from anything but an array of strings (`handed` in `Paths.lean`).
7. **`Array.Empty<T>()`, and `[]` where C# writes it for that, is a static that is there before the call.** Every call for the same `T` returns the same array without entries, as
   [Array.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Array.cs) says, so two of them are one object and no new array is it. Lean replaces the call by the load of the static when it decodes (`markStatics`).
   That the world with these statics exists is part of the proof that the precondition can be met. The runtime asks for access to `T`, as it does for the type arguments of every generic method and type; the extractor refuses code that has none.
8. **A clause names the length and entries at constant indices:** `r.Length`, `r[0]`, `a.Items[1].Name`, of a parameter, a field or the result, for the indices 0 to 255. Each is a step of a place like a field. An entry behind the end has no value, so a clause that reads
   it is not met. Reading does not say how long the array is: write `r.Length == 2 && r[0] == a`.
9. **Tokens that no assembly has come from one table** (`SyntheticTokens.cs`). Strings and the zeros of structs shared the range `0x7A` before; now every use has its own first byte, and Lean refuses an image in which two methods, two fields or two
   classes share a token. An instruction of the assembly cannot use one: the extractor refuses every token that names no string, type or member of the assembly.

| First byte | For |
|---|---|
| `0x70` | literals of the assembly (this is their real table) |
| `0x77` | what asks a condition for every entry ([ADR-60](ADR-60-any-and-all.md)) |
| `0x78` | questions for a key ([ADR-59](ADR-59-questions-for-a-key.md)) |
| `0x79` | steps into an array: `0x79000000` the length, `0x79010000` + k the entry k |
| `0x7A` | `initobj` of a struct ([ADR-23](ADR-23-structs.md)) |
| `0x7B` | `string`, its fields and its constructor ([ADR-21](ADR-21-strings-by-content.md)), and its characters from index 1 on ([ADR-28](ADR-28-length-and-characters.md)) |
| `0x7C` | constructors of exceptions that described methods call |
| `0x7D`, `0x7E` | the fields and the class of a `Nullable` ([ADR-20](ADR-20-nullable-values.md)) |

The shared range had an effect in `1.1.0` ([issue 229](https://github.com/simon-ai-labs/selvage/issues/229)): the constructor of a string had the token of `default` for the second type of the DLL. The extractor kept only one of the two, so a method with a string literal and
`default` of that struct was refused (`SEL1101`, "has an invalid path"), and accepted if the struct stood elsewhere. The check of all paths refused it, so no false proof is known from it. Lean sees only the image and cannot notice that the extractor dropped an entry.
Therefore every such token is made from its range in `SyntheticTokens.cs`, and `Selvage.Tests` checks that no two of them are the same: over all fixed ones, and over all tables of a program with a literal, a character, `default` of a struct and a `Nullable`.

## Entries that are read late

Until now nothing changed an array, so it did not matter when .NET reads it. Now it does:

- `Enumerable.Reverse` returns an object that reads the array only when somebody asks it for the first entry
  ([Reverse.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/Reverse.cs)). The model keeps the address of the array and not its entries.
- `Enumerable.SequenceEqual` reads two entries, calls the comparer and reads the next two. The model reads all of them first. A comparer that changes an array therefore stops the model, and the rule stays open.

## Limits

- `SEL1101`: a length that is no constant from 0 to 256; arrays with several dimensions; three or more constants other than 0, `false` and null in one initializer, which C# copies out of the data of the DLL (store them one by one); a spread `[..xs]`, and a collection
  expression for an interface, a `List<T>` or a span; `x[i]++` and `x[i].F = v` for a struct, which take the address of an entry; new arrays of `double`, `decimal`, `object`, structs, `Nullable<T>`, arrays, types of .NET and enums of another assembly; `Array.Empty<T>()` for
  floating point and for types of another assembly.
- `SEL1101` as well: a program that hands an array of strings on as another type, such as `IReadOnlyList<string>` or `object`, and reads an entry of an array of objects, in this or another method. **With `1.1.0`, for which such an array was an object like any other, a
  method of this kind could be proven**; that was given up, because now a method can put strings into an array. An entry of an array of strings goes on as a string only, not as `object`, and is not compared by reference.
- As a parameter, a result or a field that a clause names an array has entries of `bool`, `byte`, `ushort`, `int`, `uint`, `long`, `ulong`, an enum over them, `string` or a sealed class of the assembly. `sbyte`, `short`, `char` and open classes stay outside there (`SEL1009`).
- A comparison of a length with 0 by `==`, `!=` or `>` in the code of a method stays `SEL1101`: the compiler compares the length without converting it to `int`, and the model lets only a conversion read it (ADR-10). `xs.Length < 1` and `xs.Length >= 1` are within, and the
  message says so. In a clause all of them work.
- **An exception of an instruction that writes an entry is never proven.** The model says when an index lies outside or an array is null, but the automation goes on only where it can show that this does not happen. For reading an entry this limit is gone ([ADR-58](ADR-58-lists-in-fields-and-interfaces.md)). `Spec.Throws<IndexOutOfRangeException>(...)` and
  `Spec.Throws<NullReferenceException>(...)` about a store stay open (`SEL3001`), also if they are true. That `x.Length` of a null array throws is proven. A rule that such an exception breaks is refuted.
- `Enumerable.SequenceEqual` with a comparer is proven only for two parameters that a rule compares with `Spec.SameValues` (ADR-14). With a new array, or with an array of strings, it stays open (`SEL3001`).
- A store into an array of the caller stays open (`SEL3001`).
- A clause takes no variable as an index. `Spec.Old` stands around the whole access: `Spec.Old(a.Items[0])`, not `Spec.Old(a.Items)[0]`. `Spec.SameValues` compares two parameters with the entries of ADR-10, as before.
- The search for a counterexample gives an array in a field up to three entries. For entries whose type the DLL does not tell apart, such as `int` and `uint`, it tries no negative ones there.
- That the memory suffices for the new array is assumed (A27).

## How it is checked

`ProgramModelTests` runs methods that create, fill and read arrays in the model and on the .NET runtime, compiled with and without optimization: every width with its limits, values the compiler does not store, stores before, in and behind the array, null, two names for one array,
`Array.Empty`, and arrays that change after `Reverse` or within a comparer. A test of its own asks the runtime which arrays it takes for one another. `ConformanceExamples.lean` shows programs that Lean refuses. `ArrayContractTests` has the clauses and what they refuse. `NewArrayTests` proves and refutes with
the real prover, and shows what stays open. `ProgramArraysTests` has what the extractor refuses, among it a type without access, which the runtime refuses as well. `samples/Programs/Routes.cs` has six methods, proven, and with one defect each refuted.
