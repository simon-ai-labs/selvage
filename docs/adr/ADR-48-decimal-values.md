# ADR-48 - decimal as a value

**Status:** accepted and implemented (2026-12-30). **The trusted model changes:** it has a second value without a width, the meaning of the members of `System.Decimal` described below, and a clause can calculate with such a value. The axioms and the lock are
unchanged.

## Context

Amounts of money are `decimal` in C#. The type is a struct of .NET, so every method with one was `SEL1009` or `SEL1101` ([issue 350](https://github.com/simon-ai-labs/selvage/issues/350)). A value is a sign, a number below 2^96 and a power of ten from 0 to 28
to divide by. Sums are rounded and can overflow, so the numbers of mathematics alone would be a wrong model of it.

## Decision

1. **A `decimal` is the whole number of units of 10^-28 it stands for.** Each value is such a multiple, so the comparison of two values is the one of two integers. The value has a kind of its own: the check of the paths keeps it apart from a `BigInteger`, although both
   are an `Int` in Lean.
2. **The power of ten is not kept.** `1.0m` and `1.00m` are the same value here. Nothing the model describes can tell them apart; `ToString`, `Scale` and `GetBits` can and stay outside.
3. **A sum is the exact one, rounded as .NET rounds it**: to the largest power of ten that leaves a number below 2^96, and halfway to the even neighbour. A sum that fits no such number ends in `OverflowException`, in an unchecked context as well.
   The exact sum of two values and its rounding are read in `Decimal.DecCalc.cs` of .NET 11.0.0 (assumption A41).
4. **The described members** are the constants, `Zero`, `One`, `MinusOne`, the conversions from `int` and `long`, unary `-`, `+`, `-` and the six comparisons. For a constant C# calls a constructor with an `int`, `uint`, `long`, `ulong` or the five parts; `default` is 0.
   A member is recognised by its whole signature. Every other one ends in `SEL1101` with its name.
5. **It may be a parameter, a result, a local variable and a field** of a class or a struct of the assembly.
6. **A clause may use the same operators**, with the same rounding. A sum in a clause that overflows violates the clause, as C# would throw there. The contract language gets the type `Decimal` and the node `widendec`, which takes an `Int32` or `Int64`.
   `*`, `/` and `%` are `SEL1001`, except between constants, which the compiler calculates.
7. **The search for a counterexample tries** 0, 1, a cent, large and small numbers of either sign, the limits of the type, and the constants of the rule and the code. An input is shown as C# writes it: `19.99m`.
8. **The library knows when a sum is exact**: where some power of ten holds the whole number with 96 bits, it is not rounded. It knows exactly from which size on a sum overflows, and that rounding
   keeps an order: a sum that does not go beyond a `decimal` does not go beyond it after the rounding.
9. **The rule says that its input is a `decimal`.** Not every multiple of 10^-28 is one, and `paid + amount >= paid` is false for some that are not. So the `requires` of the proof file also asks that rounding leaves each parameter of this type alone,
   and each such field of `this` that the rule reads. This is true for every value of .NET (`round_ofParts` in the library) and takes no input out of the rule. A field behind another object is left out, because the condition has no value where that object is null. The precondition of a called method
   is checked without it.

## Limits

- `*`, `/`, `%`, `++`, `--`, `Math.Round`, `decimal.Round`, `Truncate`, `Abs`, `Min`, `Max`, `Parse`, `ToString`, `Equals`, `CompareTo`, the conversions to every other type and from any other than `int` and `long` stay outside.
- `decimal?`, arrays and lists of `decimal`, and static fields of this type stay outside, also `static readonly` ones; a `const` is covered.
- **What Lean does not know to be a `decimal` can be any multiple of 10^-28**: a field of another object, or one the rule does not read. The proof then covers more numbers than there are. This is safe, but a rule that needs the difference stays open.
- By how much a sum is rounded is not known. That a strict order survives stays open, and is false in general: `paid + amount > paid` does not follow from `amount > 0m`.
- Without bounds on the amounts a sum can overflow, and the rule is refuted or stays open.
- A method that makes a constant with a constructor is always said to need A14 ([ADR-47](ADR-47-other-threads.md)).

## How it is checked

`DecimalsBehaveInTheModelAsOnTheRuntime` runs every described member on pairs of numbers around 0, a half, the limits of 96 bits at several powers of ten and the limits of the type, in the model and on the .NET runtime, with and without optimization.
`DecimalTests` shows for every member which one of the table it is, for each neighbour the message that refuses it, and compares the evaluation of a clause with the one of C#. `DecimalRuleTests` proves and refutes rules with the real prover, also with the second kernel.
`samples/Programs/Bill.cs` has a comparison of a sum, a conversion with a difference and a field of a class, proven, and with one defect each refuted. The laws of the library about these values are proven from the model and add no axiom.
