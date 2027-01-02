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
   an object with zeros and has to name the type of the variable. Such a constructor writes one field after the other into the variable. If it throws, the variable keeps what has been
   written so far, and the model does not say what that is: the variable loses its value directly before the constructor runs (`unset` in `Model.lean`), and code that
   reads it before the next store is `SEL1101`. The arguments of the constructor still see the old value.
4. **A struct is never null.** Each rule gets this as a precondition for its parameters, and the search tries no `null`. A local variable must be set on every path before it is
   read. The runtime would start it with zeros; in the model it starts without a value, the same as in point 3 (`Image.unset` in `Model.lean`): every access to a field, store, call and
   result that uses it gets stuck, and nothing can be proven about such a run. The check in C# makes that `SEL1101` with the reason. C# demands a store before every read anyway, except for a
   struct without fields and one whose fields are all such structs.
5. **Nobody sees the reference.** As for `Nullable<T>`, a struct has shapes of its own on the stack, so a comparison, a branch or a cast on the reference
   makes the method invalid. Lean checks this point and points 2 and 3 itself in `Program.valid`. It does not ask whether a variable has a value when it is read,
   and accepts such a method; there the run gets stuck (points 3 and 4), so no rule about it is proven. The same checks in C# only give the reason. Which struct it is Lean does not check, as for `Nullable<T>`
   ([ADR-20](ADR-20-nullable-values.md), decision 4). The C# side refuses one in the place of another, and it is trusted in that.
6. **A static member of a struct can carry a rule, an instance member cannot** ([issue 111](https://github.com/simon-ai-labs/selvage/issues/111)). A clause of a static method or getter
   needs no `this`. The struct is only the place where the method is written; it may be the type of a parameter or of the result as well. In a struct no lambda can read `this`
   (CS1673), so a clause of an instance member could not speak about the value it works on. A new way to write such a clause would be a second contract language; the rule goes to a
   static method that takes the value as a parameter. The extractor and the model did not change for this.
7. **A static getter needs no input.** Until now every static member without parameters was refused. A getter stands for one value, and a rule can say which. Its proof covers every heap, and
   its counterexample is the one run it has, reported as `Input ()`. A static method without parameters stays `SEL1009`. The same holds for a static getter of a class.

Version `1.1.0` already took static methods with parameters in a struct, although this page and the README called every method of a struct `SEL1009`. New after it are the getters.

## Correction (issue 122)

`1.1.0` refused only the explicit layout and took a struct with `[ExtendedLayout(ExtendedLayoutKind.CUnion)]`, whose fields share their bytes, for one with a place of its own for every
field, as point 1 needs it. A false rule could be proven. The extractor now accepts only automatic and sequential layout and refuses every other value of the two layout bits.

## Correction (issue 228)

`1.1.0` did not tell one struct from another. The runtime copies only as many bytes as the variable is long, the model the whole value: a false rule about a longer struct stored to the variable of a
shorter one was proven. No C# compiler writes such code; the runtime runs it. A call of a delegate is refused as [ADR-20](ADR-20-nullable-values.md) says under its limits.

## Correction (issue 140)

In `1.1.0` a variable kept its old value when a constructor in place threw, and a false rule about a handler that reads the variable was proven. No C# method compiled for this contains such code: inside a `try`
the compiler made a value in place only if the variable is declared in the same `try`, and otherwise made the value first and stored it (`ProgramExtractorTests` pins that with and without
optimization). The runtime runs it. **The trusted model changes:** `markNew` in `Decode.lean` puts `unset` in front of the constructor, and `Model.lean` says what it does. A run that uses such a
variable gets stuck where it ended before.

## Correction (issue 148)

In `1.1.0` a local variable with a struct started as null in the model. Lean accepted a method that reads one before the first store, and its run ended in a `NullReferenceException`, where .NET finds zeros:
`Spec.Throws<NullReferenceException>(true)` was provable for `ldloca.s 0; ldfld; ret`. Only the check in C# kept such a method out, although this page called it a mere reason. No false rule is known: that check
refused these methods. **The trusted model changes:** `enter` in `Model.lean` starts the variable with `Image.unset`, so the run gets stuck. Fewer runs have a result, none has another one. A data flow check in `Program.valid`
would have been a second analysis over paths and handlers in the trusted part, and an object with zeros as the start would have made the heap of every proof larger.

## Limits

- `[Verify]` at an instance member of a struct stays `SEL1009`, also if its clauses do not speak about `this`.
- `SEL1009` are also static members of a generic struct and of one inside a generic type, and every member of a `ref struct`: .NET does not call a method of a `ref struct` by reflection
  (`NotSupportedException`, measured with .NET 11), so no run in the child process could refute its rule.
- A static member of a struct with a static constructor is `SEL1101`, as in a class. If only the initializer of a static field makes the constructor, a rule that does not work with a value of the
  struct is possible.
- Outside are structs of .NET except `Nullable<T>`, `BigInteger` ([ADR-36](ADR-36-biginteger-values.md)), `decimal` ([ADR-48](ADR-48-decimal-values.md)) and the one behind an interpolated string ([ADR-40](ADR-40-built-texts.md)) (`DateTime`, `Guid`, spans; tuples came with [ADR-78](ADR-78-tuples.md)), generic structs, structs with an explicit layout, the extended layout of .NET 11 (`[ExtendedLayout]`) or a static constructor, a struct in a field, in an array or in a
  list, methods of a struct that return nothing, `ref` and `in` parameters, and boxing.
- `a == b` for two record structs is outside: the method the compiler writes asks `EqualityComparer<T>.Default`. Compare the fields.

## How it is checked

The soundness proof of the execution covers the new instructions like all others. `ProgramModelTests` runs methods with structs in the model and on the .NET runtime, compiled
with and without optimization, and compares every result and every exception. `ConformanceExamples.lean` shows images that Lean refuses, among them a write outside
the constructor and a store under an address in use, and some that get stuck because a constructor in place has thrown or nothing has been stored to the variable yet.
`ProgramModelTests` takes the constructor out of compiled methods and shows that Lean accepts what is left and the run gets stuck, where .NET returns 0. What the model leaves to C# is assumption A24. `samples/Programs/Amounts.cs` has two methods, proven, and with one defect
each refuted, `samples/Programs/Weights.cs` one in the struct itself. `OrdinaryRuleTests` proves and refutes static methods and getters of a readonly struct and of one that is not, and shows
those that stay `SEL1101`; `ObjectContractTests` checks every case that stays `SEL1009` with its place.
