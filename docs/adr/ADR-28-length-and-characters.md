# ADR-28 - Length and characters of strings

**Status:** accepted and implemented (2026-12-24). Extends [ADR-21](ADR-21-strings-by-content.md); [ADR-31](ADR-31-joined-texts.md) changes what is said about characters (point 4). **The trusted model changes:** the object of a string has a length and characters, its comparisons read the length, and the number of a
literal is made in another way. The axioms and the lock are unchanged.

## Context

For a `switch` over many strings, and for one with a case for `""`, C# first asks for the length and for single characters. Such a method was `SEL1101`, like every use of `Length` ([issue 99](https://github.com/simon-ai-labs/selvage/issues/99)).

## Decision

1. **The object of a string has a field for its length.** Only the lower 31 bits count. So a proof about every content of the field is one about every length, and no length is negative.
2. **The number of a text holds its first character in the upper 16 bits**, and below it the first six bytes of the SHA-256 of its UTF-16 code units. The command-line tool still refuses two texts of the rule and the code with the same number.
3. **Two strings are equal if they have the same length and, unless they are empty, the same number.** For every single run the texts that occur can be given numbers so that this is what .NET says; a proof covers all numbers.
4. **`text[i]` is described for the constant indices 0 to 255.** Behind the end it throws `IndexOutOfRangeException`. The first character comes out of the number. Any other one is known for the literals of the program, and for every other text it is
   an unknown function of the text ([ADR-31](ADR-31-joined-texts.md); at first it was a field that can hold every character).
5. **A clause may use `Length`** of a parameter, a field or the result.
6. **The library decides the comparisons of a path one by one** before it looks at their combinations (`sel_decided`), and drops conditions that hold on both sides of a choice. That changes how a proof is found, not what a rule means.

## Limits

- An index that is no constant, a character in a clause, `+` and interpolation beyond [ADR-31](ADR-31-joined-texts.md), `Substring`, `Contains`, `StartsWith`, `ToString`, and every comparison that ignores case or follows a culture stay outside.
- A `switch` over many strings that C# sorts by a hash of all characters stays outside. The compiler does so without optimization, where Selvage does not prove, and may do so for texts whose lengths and characters tell them apart badly.

## How it is checked

`ProgramModelTests` runs `Length`, characters and a `switch` over ten texts in the model and on the .NET runtime. `samples/Programs/Deliveries.cs` has a `switch` over many strings and a method that asks for the length and a character, proven, and with one defect each refuted.
