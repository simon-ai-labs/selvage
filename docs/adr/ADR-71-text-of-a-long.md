# ADR-71 - The text of a long

**Status:** accepted and implemented (2027-01-01). Extends [ADR-64](ADR-64-numbers-and-enums-as-text.md) and replaces its point 2; changes how [ADR-21](ADR-21-strings-by-content.md) and [ADR-28](ADR-28-length-and-characters.md) number a text. **The trusted model changes:** in `Model.lean` the number of a text is an integer without a size
instead of 64 bits, and the text of a `long` gets a number; `Decode.lean` reads the calls and checks the numbers of the literals, and `Paths.lean` and `Rule.lean` know the larger numbers. No axiom and not the lock changes. Assumption A47 now also names `long`.

## Context

`id.ToString(CultureInfo.InvariantCulture)` is as common for a `long` as for an `int`, and most identifiers of a database are a `long`. Every method with it was `SEL1101` ([issue 574](https://github.com/simon-ai-labs/selvage/issues/574)). ADR-64 left it out because a text was known by 64 bits: 16 for the first
character and 48 for the rest. There are more values of `long` than 48 bits can tell apart, so two different texts would have had one number, and a rule that says they are the same could have been proven.

## Decision

1. **The number of a text is an integer without a size.** It is the first character times 2^80, 0 for the empty text, and a rest of 80 bits below it.
2. **The rest of a decimal text of a `long` is 2^64 and the `long` itself in 64 bits.** The text of an `int` is that of the same `long`, so `7` and `7L` give one text with one number. Only the texts .NET writes count: `"42"` is one, `"042"`, `"-0"`, `"+1"` and `"9223372036854775808"` are not.
3. **The rest of every other text is the first six bytes of the SHA-256** of its UTF-16 code units, as before. The bit 2^64 is 0 there, so no such text has the number of a decimal text. Two of them could in theory have one hash; the command-line tool compares the numbers of all texts of the rule and the code, and Lean does it again.
4. **Lean proves that the numbers tell the texts apart** (`Selvage/Program/Numbers.lean`), for every `long`:
   - `decimalUnits_same` and `decimal_same`: two decimal texts have one number exactly if they are one text, and that exactly if the two numbers are the same;
   - `literal_same`: a literal `load` accepts has the number of a decimal text exactly if it is this text;
   - `ordered_same`: two literals `load` accepts with one number are one text.
5. **The code compares numbers of texts with the comparison of `BigInteger` and not with `ceq`**, which takes 64 bits. The number of a literal is a constant outside the program, and its token is the position of the number among those of the texts that occur. So it does not depend on the order in the code, and a kept proof stays ([ADR-68](ADR-68-programs-without-tokens.md)).
6. **The first character is read from the number by an operation of its own.** It needs nothing but the number, so it does not depend on other threads, as before.
7. **The record of a contract keeps its form.** `spec/contract-ir-v1.md` writes the number of a literal as the `Int64` it was before, beside the text. Nothing computes with it. So the digest of an approved contract stays the same, and no rule about strings has to be approved again.

8. **The search for a counterexample tries the number that a text of the code or the rule names.** A method that compares the text of a number with `"4294967338"` is wrong for this one input, and nothing else would lead to it. The search only finds errors; it proves nothing.

## Considered

- **An unknown function from `long` to 48 bits, with the assumption that it tells all of them apart.** There is no such function. Everything follows from a false assumption.
- **A third number in every string.** Each comparison, join and search would compare one more field, and each proof would have one more value for each string.
- **The number and the length together.** They tell not enough apart: there are 9 · 10^17 texts with 18 digits alone.
- **`uint` and `ulong`.** Not part of the issue. The form has room for both: every `uint` is a `long`, and the texts of a `ulong` from 2^63 on begin with a digit, where the negative `long` with the same 64 bits begins with a minus sign. They would still need their own calls in the extractor and the clause, a description in Lean and a proof that their texts stay apart.

## Limits

- **Outside, with `SEL1101` in the code and `SEL1001` in a clause:** `n.ToString()` without a culture, every other culture and every format, `byte`, `uint`, `ulong` and all other numbers, and a `long` as a hole of `$"..."`.
- The other limits of ADR-64 stay. An enum over `long` is still outside.

## How it is checked

- The source of .NET 11.0.0 was read: [Int64.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Int64.cs) hands the call to `FormatInt64` of [Number.Formatting.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Number.Formatting.cs), which writes the digits of the amount
  without leading zeros and puts the negative sign of the culture before them if the number is below zero.
- `ProgramModelTests.LongsAreTheTextsOfTheRuntime` compares the model with the .NET runtime, compiled with and without optimization: every number of digits with both signs, zero, both ends of `long` and the numbers around the ends of `int` and `uint` and around 2^32, also joined with null and the empty text, in an array without entries, and behind a function that throws.
- `ConformanceExamples.lean` has images Lean refuses, such as a literal with the number of another text.
- `ProgramRuleTests.LongsAsTextsAreProvenAndRefuted` proves and refutes rules with the real prover; `WrittenContractTests` and `ProgramExtractorTests` have the neighbours that stay outside.
- `ObjectContractTests.TheRecordOfAContractAboutStringsIsTheOneOfEarlierVersions` compares the record of five contracts with digests made by the code before this change.
- `samples/Programs/Orders.cs` has a rule about the text of a `long`, proven, and refuted where the number is cut to an `int`.
