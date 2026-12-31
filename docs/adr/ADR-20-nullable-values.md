# ADR-20 - Values that may be missing: `Nullable<T>`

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
   that reads are the value itself, also with a constant argument between, or with one load of a parameter or a local variable if the method takes one argument. C# writes the last form for
   `a ?? b` with a variable `b` ([issue 233](https://github.com/simon-ai-labs/selvage/issues/233)); the value is then read one instruction earlier than .NET reads it, and the load between changes nothing and
   cannot throw. The number of arguments matters: behind `ldarga a; ldarg b` a call of `HasValue` would be made on the value of `b`, which is no valid code, and the mark for the address of `a` would hide it. `ldloca n; ...; call .ctor` and `address; initobj` store a new value. Lean
   does this itself when it decodes (`markAddresses` in `Decode.lean`); a jump between address and use, or any other use, is `SEL1101`.
   The type `initobj` names has to be that of the variable or the field: it writes as many zeros as that type is long, whatever lies there.
4. **Nobody sees the reference.** Two equal values can be two objects in the model. Valid code cannot tell: the check of all paths ([ADR-08](ADR-08-valid-paths.md))
   gives a `Nullable` a shape of its own on the stack, so that a comparison, a branch or a cast on the reference makes the method invalid. A contract has no
   way to ask for it either: `a == b` compares the values. That shape is the same for every `T`, so Lean does not see an `int?` where a `long?` is expected. The runtime takes as many bytes as
   the type of the place has. Only the C# side checks that both are of one type, wherever a value is stored, passed, returned or read (`ProgramPaths.cs`), and it is trusted in that.
5. **Clauses read as in C#:** `a == null`, `a is null`, `a.HasValue`, `a.Value`, `a.GetValueOrDefault(...)`, `a ?? 5`, comparisons and arithmetic on two
   `Nullable` or a `Nullable` and a value, also for fields and the result. `a.Value` without a value makes the clause fail, like an overflow, also for the value of the constant `null`.
   Only the members of `Nullable<T>` itself count: one of an extension block that is called `GetValueOrDefault` as well is code of the user and refused like every call (`SEL1002`).
6. **A clause fails wherever C# throws while it evaluates it.** C# evaluates the argument of `GetValueOrDefault`, a value that becomes a `Nullable`, and both sides of a
   comparison or an operator before it asks whether a value is there. So `a.GetValueOrDefault(1 / d)`, `a < 1 / d` and `(a + 1 / d).HasValue` fail for `d == 0`, whatever `a` is, and
   `checked(a + 1).HasValue` fails for the largest `a`. The contract asks for such an operand with `x == x`, which is true or an error. It does so only where the operand can be an
   error: checked arithmetic, a division unless the divisor is a constant other than 0 and -1, or a place behind a reference that can be null. The right side of `a ?? 1 / d` is
   evaluated only if `a` has no value, as in C#. Version 1.1.0 did not ask for these operands ([issue 135](https://github.com/simon-ai-labs/selvage/issues/135)).

## Correction (issue 228)

`1.1.0` did not compare these types. Of an `int?` that `initobj` cleared as a `byte?` the value stayed in the DLL and was gone in the model, and a false rule was proven. The same was found for
an empty `int?` read as a `long?`, on the address of a variable, as an argument and through a delegate, also one whose type names a struct nothing else in the program uses: that struct was missing in
the table of classes and counted as a reference. No C# compiler writes such code; the runtime runs it.

## Limits

- `double?`, `decimal?`, `DateTime?`, `BigInteger?` and `Nullable` of any other struct stay outside, as do boxing (`object o = a`), `ToString`, `Equals`, `GetHashCode` and arrays or lists of `int?`.
- `Spec.SameValues` does not compare a class with a `Nullable` field.
- In the code `a.GetValueOrDefault(x)` is `SEL1101` if `x` is neither a constant nor a single parameter or local variable, and so is a new value for a parameter (`a = 5`, `a ??= 5`). `a ?? x` with any `x` of type `T` and a new value for a local
  variable are within.
- `a ?? b` with a `Nullable` on both sides, and `&` and `|` on `bool?`, are not in the contract language.
- The model does not know the type of a delegate. Where the program also makes one of a method that has another `Nullable`, a struct or another object in the place of a `Nullable` or a struct, with as many
  parameters and the same result, `ProgramPaths.cs` follows the types: through local variables, parameters, results, fields and the static fields in which C# keeps delegates. If it finds that every delegate
  comes only to calls of its type, the call is accepted. Otherwise it is `SEL1101`: a delegate out of an array, or one that was an `object` on the way, has no known type.
- Structs of the assembly are described in [ADR-23](ADR-23-structs.md); all others stay outside.

## How it is checked

`ConditionOnNullableMeansWhatCSharpSays` compares the contract of a condition with the compiled condition, for every comparison and every arithmetic operator, checked and unchecked, with the smallest
and the largest value, 0 and no value: both give the same truth value, or C# throws and the contract is an error. `OrdinaryRuleTests` has false rules about such operands refuted by the real prover, and the same with the missing precondition proven.

The soundness proof of the execution covers the new instructions like all others. That the described methods do what .NET does is an assumption (A21).
`ProgramModelTests` runs methods with `Nullable` in the model and on the .NET runtime, compiled with and without optimization, and compares every
result and every exception. `ProgramExtractorTests` exchanges the types in compiled code and expects the refusal, and `VerifyTests` does it with the real prover. `ConformanceExamples.lean` shows images that Lean refuses. `samples/Programs/Offers.cs` has two methods, proven, and with one defect each refuted.
