# ADR-23 - Structs of the assembly

**Status:** accepted and implemented (2026-12-24). **The trusted model changes:** what a struct of the assembly is, and which addresses of it are valid, is
new. The statements, the axioms and the lock are unchanged.

## Context

A small `readonly record struct` for an amount or a kind is ordinary C#. IL reads its fields and calls its methods on an address (`ldarga.s a; call get_Cents`),
and copies the whole value where a class copies a reference. [ADR-20](ADR-20-nullable-values.md) solved this for `Nullable<T>` only, so every other struct was
`SEL1009` or `SEL1101` ([issue 78](https://github.com/simon-ai-labs/selvage/issues/78)).

## Decision

1. **A struct is a reference to an object that only its constructor writes.** A copy of the value is then a copy of the reference, because nobody can
   change what it refers to. A model with addresses or with copies on every assignment would be needed only for code that changes a struct in place.
2. **Code that changes a struct in place is refused.** `l.A = 1` on a parameter or a local variable, or a method of the struct that writes a field, is `SEL1101`. A whole new value may be stored to a variable at any time.
3. **An address counts only as the value it names.** `ldarga` and `ldloca` before a field or a call read the variable (`markAddresses` in `Decode.lean`). A method that
   runs on such an address may read it and call further methods on it, not store or return it. While it is on the stack, a store to the same variable is refused,
   since the address would show the new value. `ldloca n; ...; call .ctor` makes a value and stores it, the same for a parameter; `initobj` stores
   an object with zeros.
4. **A struct is never null.** Each rule gets this as a precondition for its parameters, and the search tries no `null`. A local variable must be set on every path before it is
   read: the runtime would start it with zeros, the model with nothing. C# demands this anyway.
5. **Nobody sees the reference.** As for `Nullable<T>`, a struct has shapes of its own on the stack, so a comparison, a branch or a cast on the reference
   makes the method invalid. Lean checks all of this itself in `Program.valid`; the same check in C# only gives the reason.

## Correction (issue 122)

`1.1.0` refused only the explicit layout and took a struct with `[ExtendedLayout(ExtendedLayoutKind.CUnion)]`, whose fields share their bytes, for one with a place of its own for every
field, as point 1 needs it. A false rule could be proven. The extractor now accepts only automatic and sequential layout and refuses every other value of the two layout bits.

## Limits

- `[Verify]` at a method of the struct itself stays `SEL1009`: a lambda in a struct cannot read `this` in C# (CS1673), so there is no clause that could speak about it.
- Outside are structs of .NET (`DateTime`, `Guid`, tuples, spans), generic structs, structs with an explicit layout, the extended layout of .NET 11 (`[ExtendedLayout]`) or a static constructor, a struct in a field, in an array or in a
  list, methods of a struct that return nothing, `ref` and `in` parameters, and boxing.
- `a == b` for two record structs is outside: the method the compiler writes asks `EqualityComparer<T>.Default`. Compare the fields.

## How it is checked

The soundness proof of the execution covers the new instructions like all others. `ProgramModelTests` runs methods with structs in the model and on the .NET runtime, compiled
with and without optimization, and compares every result and every exception. `Examples.lean` shows images that Lean refuses, among them a write outside
the constructor and a store under an address in use. What the model leaves to C# is assumption A24. `samples/Programs/Amounts.cs` has two methods, proven, and with one defect
each refuted.
