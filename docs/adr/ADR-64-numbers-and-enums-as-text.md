# ADR-64 - Numbers and enums as text

**Status:** accepted and implemented (2026-12-31). Extends [ADR-21](ADR-21-strings-by-content.md) and [ADR-31](ADR-31-joined-texts.md); [ADR-71](ADR-71-text-of-a-long.md) adds `long` and numbers the texts in another way (point 2). **The trusted model changes:** `Model.lean` says what the decimal text of an `int` is and which number it has, `Decode.lean` reads the calls and checks the numbers of the literals, `Paths.lean` knows
the new call, and in `Rule.lean` a clause can name such a text. No axiom and not the lock changes. There is a new assumption, A47.

## Context

`"R-" + number.ToString(CultureInfo.InvariantCulture)` and `state.ToString()` stand in much everyday code, and every method with one of them was `SEL1101` ([issue 115](https://github.com/simon-ai-labs/selvage/issues/115)).

## Decision

1. **`int.ToString(CultureInfo.InvariantCulture)` is the exact decimal text:** a minus sign for a negative number, then the digits without leading zeros. `Model.lean` computes it.
2. **Its number is the first character, 16 fixed bits and the `int` itself.** A text in the model is a number and a length (ADR-21). With this form two such texts are the same exactly if the two numbers are, and a proof needs nothing about digits for it. A literal such as `"42"` has the same number as `42.ToString(CultureInfo.InvariantCulture)`; a literal that
   is no such text, such as `"042"`, never has the 16 bits. Lean checks both for every literal of the program and the rule (`marksDecimal`), so nothing here rests on the tool.
3. **`ToString()` of an enum of the assembly** compares the value with every constant and takes the name, which the DLL has. A value without a name is written as its number, as .NET does it. The extractor writes this down as IL with the token of the enum.
4. **C# makes both calls on an address.** Where it is directly followed by the culture and the call, or by the type and the call, and nothing jumps between them, the value takes its place. Anything else about the address stays `SEL1101`.
5. **In a clause the same two calls are allowed.** The value is a parameter, a field or the result.

## Considered

- **An unknown function from numbers to texts.** The issue names it as enough for a first step. It cannot say that `7` is `"7"`, that the length is at most 11, or how a text begins, and needs a second function for enums. The exact text costs little more.
- **`long`.** 48 bits are left behind the first character, and there are more numbers than that. It would need another form for the number of every text. Not now; [ADR-71](ADR-71-text-of-a-long.md) has that form.
- **The text of an enum as a table for each enum in Lean.** The method in IL says the same with what the model already has.

## Limits

- **Outside, with `SEL1101` in the code and `SEL1001` in a clause:** `n.ToString()` without a culture, every other culture and every format, `byte` and all other numbers, a number or an enum as a hole of `$"..."`, `string.Format`, `TryFormat` and `StringBuilder`.
- An enum with `[Flags]`, with two constants of the same value, or over `uint`, `long` or `ulong`, and an enum of another assembly.
- A program that also calls `ToString()` on an object, or that uses `CultureInfo.InvariantCulture` directly before `ToString` of an `int` and elsewhere for something else, is refused as a whole.
- Joined digits are not calculated: that `"4" + "2"` is `42.ToString(CultureInfo.InvariantCulture)` stays open, and so does a character behind the first one.

## How it is checked

- `ProgramModelTests.NumbersAndNamesAreTheTextsOfTheRuntime` compares the model with the .NET runtime, compiled with and without optimization: every number of digits, zero, both ends of the range, enums over `int`, `byte` and `sbyte`, values with and without a name, variables, fields and joined texts.
- `Examples.lean` has code no compiler writes, such as a jump between the address and the call, the culture alone, and literals with a wrong number.
- `ProgramRuleTests.NumbersAndNamesAsTextsAreProvenAndRefuted` proves and refutes rules with the real prover; `WrittenContractTests` and `ProgramExtractorTests` have the neighbours that stay outside.
- `samples/Programs/Orders.cs`: one rule about a number and one about an enum, proven, and refuted where one order gets no number and where one name is not replaced.
