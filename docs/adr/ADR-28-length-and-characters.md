# ADR-28 - Length and characters of strings

**Status:** accepted and implemented (2026-12-24). Extends [ADR-21](ADR-21-strings-by-content.md); [ADR-31](ADR-31-joined-texts.md) changes what is said about characters (point 4). **The trusted model changes:** the object of a string has a length and characters, its comparisons read the length, and the number of a
literal is made in another way. The axioms and the lock are unchanged.

## Context

For a `switch` over many strings, and for one with a case for `""`, C# first asks for the length and for single characters. Such a method was `SEL1101`, like every use of `Length` ([issue 99](https://github.com/simon-ai-labs/selvage/issues/99)).

## Decision

1. **The object of a string has a field for its length.** Only the lower 31 bits count. So a proof about every content of the field is one about every length, and no length is negative.
2. **The number of a text holds its first character in the upper 16 bits** (since [ADR-71](ADR-71-text-of-a-long.md) above 80 bits), and below it the first six bytes of the SHA-256 of its UTF-16 code units. The command-line tool still refuses two texts of the rule and the code with the same number.
3. **Two strings are equal if they have the same length and, unless they are empty, the same number.** For every single run the texts that occur can be given numbers so that this is what .NET says; a proof covers all numbers.
4. **`text[i]` is described for the constant indices 0 to 255.** Behind the end it throws `IndexOutOfRangeException`. The first character comes out of the number. Any other one is known for the literals of the program, and for every other text it is
   an unknown function of the text ([ADR-31](ADR-31-joined-texts.md); at first it was a field that can hold every character).
5. **A clause may use `Length`** of a parameter, a field or the result. Of `null` it makes the clause fail, also where the constant `null` is chosen, as in `(b ? a : null).Length`.
6. **The library decides the comparisons of a path one by one** before it looks at their combinations, and drops conditions that hold on both sides of a choice. A comparison the path has already asked, also with its sides exchanged, is looked up (`sel_compared`); the
   others are decided by `omega` (`sel_decided`). That changes how a proof is found, not what a rule means.
7. **What two references have in common is used only where it is needed.** Any two strings that are read may be one object, and then they agree in length and number. For an `Equals` over two strings these are up to fourteen conditions with a choice, and `omega`
   went through their combinations on every path, until Lean gave up ([issue 108](https://github.com/simon-ai-labs/selvage/issues/108)). A path now tries `omega` without them, then
   decides those the path itself answers, and only then uses what is left (`sel_omega`).
8. **The answer of a joined comparison is found in the rule by what it speaks about.** Since [ADR-38](ADR-38-joined-calls.md) a path knows one statement about a comparison of two strings and no longer its single steps. The rule may ask for the same with the
   sides exchanged. The library takes each part of the question that speaks about the same unknowns as such an answer, and `omega` decides it with only what the path says about these unknowns (`sel_answered`).
   A part of an answered part is not asked again: its answer would change the outer part before that one is recognized.
9. **A string that the rule reads makes no path for `null`** (since 1.3.0, [issue 245](https://github.com/simon-ai-labs/selvage/issues/245)). What an observation yields has a condition under which it has a value. For the number and the length of a string from before
   the call that no store has touched, this condition is "the reference is not `null`", and the expression of the rule carries it on. Before, the proof split at every such reference: 256 cases for four pairs of strings, before the method ran. Everything else, a field of
   another object too, is read with a path for `null` as before. `omega` is also tried without only those assumptions that say two references may be one object, before it gets all of them (`sel_omega_apart`).
10. **A part of a choice that the path denies as a whole is removed** (since 1.3.0, `sel_denied`). `Spec.Throws` over several texts says that one of its conditions holds, and the path has denied each of them. With point 9 every such condition also carries "the
    reference is not `null`", and `omega` would go through the combinations of all their comparisons: a rule over eight texts stayed open. The proof now looks each part up before. The condition "a comparison has a value", which ends in `p ∨ ¬ p`, is no
    assumption any more (`or_neg`). This is proof search; what a rule means has not changed.

## Limits

- An index that is no constant, a character in a clause, `+` and interpolation beyond [ADR-31](ADR-31-joined-texts.md) and [ADR-40](ADR-40-built-texts.md), `Substring`, `Contains`, `ToString`, and every comparison that ignores case or follows a culture stay outside. `StartsWith` and `EndsWith` are described since [ADR-60](ADR-60-starts-and-ends-of-strings.md).
- A `switch` over many strings that C# sorts by a hash of all characters stays outside. The compiler does so without optimization, where Selvage does not prove, and may do so for texts whose lengths and characters tell them apart badly.
- **Characters one after another multiply the paths.** Reading one can throw, so the paths do not meet again after it ([ADR-38](ADR-38-joined-calls.md)). Characters at three places in a row are proven if each is compared once and the method decides little else; three that each have to be a
  digit, and four places, have more than 512 paths and stay open (`SEL3001`). So does a `switch` for which C# reads characters at several places, such as one over `"one"` to `"ten"` (one over `"one"` to `"seven"` is proven since 1.3.0, by point 10); the same texts with `==`, one after another, are proven.
- An `Equals` over six pairs of strings is proven. The work grows with each pair: eight pairs were proven as well when tried by hand, no test holds that, and with more Lean may reach its limit (`SEL3002`). A comparison of two strings adds its paths once
  ([ADR-38](ADR-38-joined-calls.md)), and what the rule reads of a string adds none (point 9).
- Two texts of which the program names none can agree in the model in length and number and still have different characters at an index above 0. A rule that needs the opposite stays open.

## How it is checked

`ProgramModelTests` runs `Length`, characters and a `switch` over ten texts in the model and on the .NET runtime. `samples/Programs/Deliveries.cs` has a `switch` over many strings and a method that asks for the length and a character, proven, and with one defect each refuted. `samples/Programs/Trips.cs` compares two objects with
two strings, one method with a number between them; both are proven, and refuted with one defect each. `OrdinaryRuleTests` proves an `Equals` over three strings with a number
between them, and over four and over six strings, and refutes each when one string is forgotten.
