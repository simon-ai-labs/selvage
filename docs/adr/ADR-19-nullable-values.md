# ADR-19 - Values that may be missing: `Nullable<T>`

**Status:** accepted and implemented (2026-12-24). **The trusted model changes:** the meaning of `Nullable<T>`, and of the addresses its methods are
called on, is new. The axioms and the lock are unchanged.

## Context

`int?` is a struct, and IL calls its methods on an address: `ldarga.s a; call Nullable<int>::get_HasValue`. The model of programs has neither structs nor
addresses, so every method with an `int?` was `SEL1009` or `SEL1101` ([issue 78](https://github.com/simon-ai-labs/selvage/issues/78)).

## Decision

1. **A `Nullable<T>` is a reference in the model.** Without a value it is null, with one it refers to an object that holds the value. The class of
   that object is not in the assembly; its token belongs to a table metadata does not have. `T` is `bool`, an integer type from `sbyte` to
   `ulong` or an enum over one.
2. **The methods are described as IL on that object:** `HasValue`, `Value`, both `GetValueOrDefault` and the constructor. They follow
   [Nullable.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Nullable.cs) of .NET 11.0.0. `Value` without a value throws
   `InvalidOperationException`, which `Spec.Throws` can name. Nothing else in the proof library had to learn what a `Nullable` is. The extractor accepts them only from the
   assembly of .NET that declares them.
3. **An address counts only where its use follows at once.** `ldarga`, `ldloca` and `ldflda` directly before the call of a described method
   that reads are the value itself, also with a constant argument between. `ldloca n; ...; call .ctor` and `address; initobj` store a new value. Lean
   does this itself when it decodes (`markAddresses` in `Decode.lean`); a jump between address and use, or any other use, is `SEL1101`.
4. **Nobody sees the reference.** Two equal values can be two objects in the model. Valid code cannot tell: the check of all paths ([ADR-08](ADR-08-valid-paths.md))
   gives a `Nullable` a shape of its own on the stack, so that a comparison, a branch or a cast on the reference makes the method invalid. A contract has no
   way to ask for it either: `a == b` compares the values.
5. **Clauses read as in C#:** `a == null`, `a is null`, `a.HasValue`, `a.Value`, `a.GetValueOrDefault(...)`, `a ?? 5`, comparisons and arithmetic on two
   `Nullable` or a `Nullable` and a value, also for fields and the result. `a.Value` without a value makes the clause fail, like an overflow.

## Limits

- `double?`, `decimal?`, `DateTime?` and `Nullable` of any other struct stay outside, as do boxing (`object o = a`), `ToString`, `Equals`, `GetHashCode` and arrays or lists of `int?`.
- `Spec.SameValues` does not compare a class with a `Nullable` field.
- `a ?? b` with a `Nullable` on both sides, and `&` and `|` on `bool?`, are not in the contract language.
- Other structs stay outside. A struct of the assembly has several fields that code changes through its address, and that needs a model of addresses or of
  copies.

## How it is checked

The soundness proof of the execution covers the new instructions like all others. That the described methods do what .NET does is an assumption (A21).
`ProgramModelTests` runs methods with `Nullable` in the model and on the .NET runtime, compiled with and without optimization, and compares every
result and every exception. `Examples.lean` shows images that Lean refuses. `samples/Programs/Offers.cs` has two methods, proven, and with one defect each refuted.
