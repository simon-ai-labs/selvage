# ADR-22 - Constants in `static readonly` fields

**Status:** accepted and implemented (2026-12-24). Extended by [ADR-30](ADR-30-objects-in-static-fields.md): next to the constants the initializers may also make certain objects. **The trusted model changes:** what a load of such a field gives is new. The axioms and the lock are
unchanged.

## Context

A limit is often a `static readonly` field and not a `const`, so that another assembly need not be compiled again when it changes. Until now every method that read
one was `SEL1101` ([issue 79](https://github.com/simon-ai-labs/selvage/issues/79)).

## Decision

1. **A field counts as its constant if the whole static constructor of its type stores nothing but constants** in fields of this type: numbers, `bool`, enums, strings
   ([ADR-21](ADR-21-strings-by-content.md)) and `null`. Such a constructor calls nothing and cannot throw, so no code reads the field before the store, on no thread:
   the runtime runs the initializer before the first access and lets other threads wait
   ([ECMA-335, II.10.5.3](https://www.ecma-international.org/publications-and-standards/standards/ecma-335/)).
2. **The extractor reads the value from the DLL, not from the source.** It requires that the field is `initonly` and has no attribute with the name `System.ThreadStaticAttribute`, whichever assembly declares it, that the type is not generic and has no
   static constructor in the source, and that the store in the initializer is the only instruction in the assembly that can store to the field. By its own token only `ldsfld` and this one `stsfld`
   may name it. `ldfld`, `ldflda` and `stfld` reach a static field too and ignore the object, so they put the field outside, as `ldsflda` and `ldtoken` do. A reference to a member
   that can be the field puts it outside whatever the instruction does with it, a load as well: one with the same name whose type has the same full name.
   Which assembly it names does not matter, because that can be this one, or a library that had the type before and forwards it to this one today
   ([issue 139](https://github.com/simon-ai-labs/selvage/issues/139)).
3. **In the model a load is the call of a described method** that has the token of the field and returns the constant with the instructions of the initializer. Lean replaces the load
   itself when it decodes (`markConstants` in `Decode.lean`). No method of an assembly has the token of a field.

## Limits

- One other initializer in the type that is not on the list of [ADR-30](ADR-30-objects-in-static-fields.md), such as `static readonly int[] Table = new int[3];` or `= int.Parse(...)`, puts all static fields of the type
  outside: it runs at the same moment and could throw. Move the constants to a type of their own, or make them `const`.
- Fields of another assembly, `static` fields that can change and `decimal` stay outside.
- A clause cannot name the field (`SEL1004`); it says the value or names a `const`.
- Code that writes to an `initonly` field from another assembly, which C# does not compile, and code that does so through reflection or unsafe memory, is not considered (A23).

## How it is checked

`ProgramModelTests` runs methods with such fields in the model and on the .NET runtime, compiled with and without optimization. `ConformanceExamples.lean` shows that Lean refuses the load
of a field without a described constant. `ProgramExtractorTests` has every instruction and every kind of reference with which another method of the assembly can write such a field, and an end-to-end test one
that C# compiles. `samples/Programs/Quota.cs` has a method, proven, and with one defect refuted.
