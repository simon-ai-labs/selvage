# ADR-36 - BigInteger as a value

**Status:** accepted and implemented (2026-12-24). **The trusted model changes:** it has a value without a width, `initobj` for `BigInteger` and the meaning of the described members, and a clause can calculate with such a value. The axioms and
the lock are unchanged.

## Context

`System.Numerics.BigInteger` is a struct of .NET. Such structs are outside ([ADR-23](ADR-23-structs.md)), so every method with one was `SEL1009` or `SEL1101` ([issue 119](https://github.com/simon-ai-labs/selvage/issues/119)). Its values are the
integers of mathematics, which Lean has as `Int`, and code that computes with limits of `int` and `long` uses it because nothing overflows there.

## Decision

1. **A `BigInteger` is a value of its own**, neither a number with 32 or 64 bits nor a reference. No instruction computes with it; only the members below do. The check of the paths keeps it apart, so code that compares two of them with `ceq` is not valid.
2. **The model computes the described members itself**, instead of following their code. They are `Zero`, `One`, the conversions from `int` and `long`, unary `-`, `+`, `-`, `*`, the six comparisons, each also with a `long` on one side, `IsZero`, `IsOne`, and the
   conversions to `int` and `long`. The conversions back end in `OverflowException` where the number does not fit, in an unchecked context as well: `unchecked` has no effect on an operator of a type.
3. **A member is recognised by its whole signature**, with the type of the result, and only in the assembly `System.Runtime.Numerics` with the key of .NET. C# has many members of one name: `op_Explicit` to `int` and to `long` differ only in the result, and a
   comparison with `ulong` is not the one with `long`. Every other member ends in `SEL1101` with its name.
4. **`default`, `new BigInteger()` and an empty field are 0.** C# writes `initobj` on the address of a variable or a field for the first two. `IsZero` and `IsOne` are called on an address; it is replaced by the value where the call follows at once, as for `Nullable<T>`
   ([ADR-20](ADR-20-nullable-values.md)).
5. **It may be a parameter, a result, a local variable and a field** of a class or a struct of the assembly, and the methods, lambdas and loops of the assembly may pass it on.
6. **A clause may use the same members**, except the conversions back, which could throw. The contract language gets the type `BigInteger` and the node `widenbig`, which takes an `Int32` or `Int64` exactly. A rule on `long` alone can therefore compare a sum without a
   width: `(BigInteger)a + b > long.MaxValue`. Such a rule always uses the model of programs; the model of a single method ([ADR-04](ADR-04-own-cil-model.md)) refuses the type.
   The extractor never sees a type that only a clause uses. The binder therefore asks for the same name, version and key of the assembly before it reads a clause as a calculation in integers; a struct of the same name from elsewhere ends in `SEL1002` or
   `SEL1010` in a clause and in `SEL1009` in a signature.
7. **The search for a counterexample tries** small numbers, the limits of `int` and `long` with the first number behind them, one of more than 64 bits, and the constants of the rule and the code. The SAT solver sees numbers with a width only.

## Limits

- Division, remainder, shifts, bits, `++` and `--`, `Pow`, `Abs`, `Min`, `Max`, `MinusOne`, `Parse`, `ToString`, `GetHashCode`, `Equals`, `CompareTo`, the constructors with an argument and conversions from and to every other type stay outside.
- `BigInteger?`, arrays and lists of `BigInteger`, and static fields of this type stay outside. A property is read in a clause only if it returns its field, as for every other type.
- About a product of two variables Lean knows what follows from the laws of a ring: `(a + b) * (a + b) == a * a + 2 * a * b + b * b` is proven, and `a * a >= 0` too (the latter since `1.3.0`); `a * a + b * b >= 2 * a * b` stays open.
- `x.F = default` for a field needs one more place on the stack in the model than in the IL. Where the header of the method leaves none, the method is `SEL1101`.
- The key is compared, but no signature is checked, and .NET does not check it either. A library that is built with the name, the version and the public key of .NET counts as .NET, in a clause as in the code (assumption A34).
- A number of .NET has at most about 2^31 bits, and one of the model has no limit (assumption A34).

## How it is checked

`ProgramModelTests` runs every described member on pairs of numbers around 0, 1, the limits of `int` and `long` and beyond 64 bits in the model and on the .NET runtime, with and without optimization, among them `initobj` on a parameter, a local variable and a field and
the conversions back in an unchecked context. `BigIntegerTests` shows for every member which one of the table it is, and for each neighbour the message that refuses it. A clause over a struct of the same name is refused for each mark of the assembly that differs: name, version, culture and key. `samples/Programs/Ledger.cs` has a range check, a product of two `long`, a conversion back that throws and a
field of a class, proven, and with one defect each refuted. The laws of the library about these values are proven from the model and add no axiom.
