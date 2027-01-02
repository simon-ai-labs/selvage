# ADR-21 - Strings that are compared, not taken apart

**Status:** accepted and implemented (2026-12-24), extended by [ADR-28](ADR-28-length-and-characters.md), which adds the length and characters and makes the numbers of texts in another way (point 2), and by [ADR-31](ADR-31-joined-texts.md), which joins strings. **The trusted model changes:** the meaning of a string literal and of the comparisons of two strings is
new. The axioms and the lock are unchanged.

## Context

Much business code only asks whether a string is null or equal to another one: a status, a code, the name of an owner. Until now every method with a `string`
in its signature was `SEL1009`, and one that compared a string was `SEL1101` ([issue 79](https://github.com/simon-ai-labs/selvage/issues/79)).

## Decision

1. **A string is a reference to an object that holds a number.** Two strings are equal if they hold the same number. The class of that object is not in the assembly, and nothing
   changes the object. A proof covers every number, and so every text, also those the program does not name.
2. **The number of a literal is its first character and six bytes of the SHA-256 of its UTF-16 code units** (until [ADR-28](ADR-28-length-and-characters.md) eight bytes of the hash; the decimal text of an `int` has a number of its own, [ADR-64](ADR-64-numbers-and-enums-as-text.md), and since [ADR-71](ADR-71-text-of-a-long.md) that of a `long` too). The command-line tool compares the numbers of all texts of the rule and the
   code, and refuses the method (`SEL1101`) if two different ones have the same number; since [ADR-31](ADR-31-joined-texts.md) Lean checks it again. Nothing has to be assumed about the texts of the input: a proof holds for
   all numbers, so for every single run each text the program does not name can be given a number no other text of that run has.
   A literal is a method of the program under the token of its `ldstr`. So the extractor accepts only a token that names an entry of the heap of strings, with the odd length every entry has
   (ECMA-335 II.24.2.4); any other one would stand in the place of a method, or be a text where the runtime throws (`SEL1101`).
3. **The comparisons are described as IL on that object:** `==`, `!=`, `string.Equals(a, b)`, `a.Equals(b)`, both also with `StringComparison.Ordinal`, and
   `string.IsNullOrEmpty`. They follow
   [String.Comparison.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/String.Comparison.cs) and
   [String.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/String.cs) of .NET 11.0.0. For another `StringComparison` the described
   method stops the model, so such a call stays open (`SEL3001`) unless it is never reached. The extractor accepts the methods only from the assembly of .NET that declares them.
4. **Nobody sees whether two strings are the same object.** Whether two equal strings are one object depends on the runtime. The check of all paths ([ADR-08](ADR-08-valid-paths.md))
   gives a string a shape of its own: it can be compared with null, and with nothing else. It cannot become an `object`, neither by
   an assignment nor through a delegate of another signature. A method outside the assembly, such as the constructor of an exception, may take it, because the model
   assumes nothing about what that method does with it.
5. **Strings are described only where a method needs it.** Where nothing asks for the content, a string stays an object about which nothing is known, as before.
6. **Clauses read as in C#:** `a == "x"`, `a != b`, `a is null`, `string.Equals(a, b)`, `string.IsNullOrEmpty(a)`, `a ?? "none"` and a conditional, also for fields and the
   result. `ReferenceEquals` of two strings is refused. A counterexample shows the text: `label = "question"`.

## Limits

- `+` and interpolation beyond [ADR-31](ADR-31-joined-texts.md) and [ADR-40](ADR-40-built-texts.md), `Substring`, `Contains`, `ToString`, `CompareTo`, every comparison that ignores case or follows a culture, and `string.Empty` (write `""`) stay outside.
- Lists of strings stay outside; arrays of them came with [ADR-29](ADR-29-new-arrays.md). `Spec.SameValues` does not compare arrays of strings or a class with a `string` field.
- In `a ?? "none"` the left side is a string itself; an object that a user-defined conversion makes one is refused.
- A clause does not know `a.Equals(b)`, because it would have to fail for a null `a`; `a == b` says the same.

## How it is checked

The soundness proof of the execution covers the new instructions like all others. That the described methods do what .NET does is an assumption (A22). `ProgramModelTests` runs methods with strings in the model and on the .NET runtime, compiled with and without optimization, and
compares every result and every exception. `ConformanceExamples.lean` shows images that Lean refuses. `samples/Programs/Tickets.cs` has two methods, proven, and with one defect each refuted.
