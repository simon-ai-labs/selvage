# ADR-48 - The start and the end of a string

**Status:** accepted and implemented (2026-12-31). Extends [ADR-28](ADR-28-length-and-characters.md) and [ADR-31](ADR-31-joined-texts.md). **The trusted model changes:** the extractor describes `StartsWith` and `EndsWith`, and the unknown
function for the characters of a text also names places counted from the end. In the proof library that is a comment at `Texts.char` and the function a start uses (`Texts.of`); no instruction, no rule, no axiom and not the lock changes.

## Context

Every search in a string was `SEL1101` ([issue 116](https://github.com/simon-ai-labs/selvage/issues/116)). The model of a text is a number and a length. It knows the first character, all characters of the literals, and of any other text only an unknown function `char` of the text and an index.

## Decision

1. **`StartsWith` and `EndsWith` with a constant text and `StringComparison.Ordinal`, and with a `char`,** are described as methods in IL, as `==` and `text[i]` are. The text has to be a literal directly at the call, with up to 256 characters. The `char` can be any value.
2. **What the description says about a text looked for:** the empty one is always found. A longer one than the string is not found. One of the same length is found exactly if it is the same text, so if the numbers are the same. For a string that is a literal of the code or a text of the rule
   the answer is the one .NET gives. For every other string each character is compared with what `char` says at its place.
3. **Places at the end are counted from the end.** The index `0x1000 + n` of `char` is the place `n` characters before the last one. No index from the start is that high: a character is described up to index 255. For every run there is a function that says what .NET does, because each place of a text has one character;
   and a proof holds for all functions. So nothing is assumed about them.
4. **The two ways to count are not connected.** That the third character of a text with five is also the third one from the end is not known. A rule that needs it stays open.
5. **What else stands at the call ends in `SEL1101`:** a text that is no constant, another comparison and one that is no constant. If the code can come to the call with another text than the literal in front of it, the model stops there, and the rule stays open.
6. **The answers of a search meet again** ([ADR-38](ADR-38-joined-calls.md)). To read a character of a text changes nothing and cannot throw, so `quiet` allows it. The path limit counts for a call only the part of the description that belongs to one text.
7. **The search for counterexamples also tries** each text looked for with something behind and in front of it, and two of them with a character between.

### Why `Contains` and `IndexOf` stay outside

`Contains` says that a text stands at *some* place. The unknown function names single places, and how many there are depends on the length. A description would have to go through all of them, or be a third unknown function: "contains" as a yes or no about two texts. That would be true, and it would not know
that a text that starts with another one contains it, nor that the empty text is in every text, unless each such connection is written down and trusted. A rule about `IndexOf` nearly always uses the index to take the text apart, and `Substring` is outside. So the gain is small and the trusted part would grow.

## Limits

- A clause cannot use `StartsWith` or `EndsWith` (`SEL1001`), as it cannot use a character. It can name texts, `Length` and what follows from an answer: `!ok || label.Length >= 9`, `label != "PKG-17-AT" || !ok`.
- `StartsWith(string)` and `EndsWith(string)` without a comparison follow the culture and stay outside, as does every comparison that ignores the case.
- `Contains`, `IndexOf`, `Substring` and a search in a `ReadOnlySpan<char>` stay outside.
- Of a joined text ([ADR-31](ADR-31-joined-texts.md)) only the first character and the length are known. That `"PKG-" + n` starts with `"PKG-"` is not, only that it starts with `'P'`.

## How it is checked

- `ProgramModelTests` runs both methods with a text and with a character on the literals of a program and on joined texts, with null, the empty text, one character and halves of a surrogate pair, in the model and on the .NET runtime, compiled with and without optimization.
- `ProgramRuleTests` proves and refutes rules with the real prover, among them that no text starts with `"ab"` and with `"ac"`, and shows what stays open.
- Unit tests: which characters are described, the neighbours that are refused, the longest text, and that twelve searches one after the other are covered.
- `samples/Programs/Deliveries.cs`: a label with a start, an end and a least length, proven, and refuted without the length.
- That the two methods do what [String.Comparison.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/String.Comparison.cs) of .NET 11.0.0 says is part of assumption A22.
