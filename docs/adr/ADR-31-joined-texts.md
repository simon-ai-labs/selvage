# ADR-31 - Texts put together from strings

**Status:** accepted and implemented (2026-12-24). Extends [ADR-21](ADR-21-strings-by-content.md) and [ADR-28](ADR-28-length-and-characters.md). **The trusted model changes:** `string.Concat` with two to four strings or an array of them has a meaning, a character of a text
is a function of the text, the image names the texts of the program and the rule, and a rule can read a joined text. The axioms and the lock are unchanged.

## Context

`a + b`, `$"{a}: {b}"` and `string.Concat` were `SEL1101` ([issue 114](https://github.com/simon-ai-labs/selvage/issues/114)). In the model a text is a number and a length. To compute the joined text the model would have to hold characters, and every proof
would have to reason about sequences. But most rules only name the text they expect, built in the same way as in the code.

## Decision

1. **A join is an unknown function of the two texts.** The world of a run has a function `join`, which no instruction changes, and a statement holds for every such function. Of `a + b` the model says exactly this: null counts as the empty text; an empty part leaves the other
   one as it is; otherwise the length is the sum, the first character is that of `a`, and the rest of the number is `join` of the two numbers. The result is never null. Three and four parts are joined from the left.
   Nothing is assumed about `join`, so there is no hypothesis that could be wrong. For every single run there is a function that says what .NET does with the finitely many texts that occur, if each of them has a number of its own; and a proof covers all functions.
2. **So the same text joined in two ways is neither equal nor different.** `"a" + "bc"` and `"ab" + "c"` are one text. The model cannot show that they are equal, and it cannot show that they differ; a rule that needs either stays open (`SEL3001`).
3. **A sum of lengths that no `int` holds becomes the largest one.** `string.Concat` makes no such text, it throws `OutOfMemoryException`, and what a method does without memory is not part of a statement. For every text .NET can make the length is the sum.
4. **A character behind the first one is an unknown function of the text as well** (`char`). Until now it was a field of the object, and a new object has 0 there: `(a + b)[1] == '\0'` could have been proven. The first character still comes out of the number, and those of the literals are known.
5. **Lean gets the texts of the program and the rule** (`Image.literals`): the number and the UTF-16 code units of each, in the order of the numbers. `load` refuses an image in which two texts have the same number, a number does not begin with the first character of its text, or the
   method that stands for a literal makes another number or another length than a text of the list. Until now only the command-line tool compared the numbers.
6. **A clause may join strings too:** `+`, interpolation whose holes are strings without alignment and format, and `string.Concat`, over parameters, fields, the result, `Spec.Old`, constants, `a ?? b` and conditionals. It reads the text with the same function in Lean as the code.
   Because the steps matter, the frontend names them as the C# compiler does: nested `+` and interpolation become one row from the left, neighbouring constants become one, and constants that are null or empty are left out; if one part is left, it is `a ?? ""`.
   The arguments of a `string.Concat` that stands alone stay as they are written. A clause may have more than four parts.
7. **A clause that throws in C# is violated.** A joined text is never null, but `r != o.Name + "x"` still throws for a null `o`, whatever `r` is. The question whether a joined text is null therefore reads the text. The same holds since this change for a `Nullable` that a
   clause makes of a quotient, checked arithmetic or a field, for both sides of an operator on two of them, for the argument of `GetValueOrDefault`, and for `Value` and `Length` of a `null` the clause itself writes; before, such a clause could be proven although it throws. An operator
   or a conversion that the user has written is refused (`SEL1001`), also with `null` as its operand.
8. **Null and empty parts are no paths.** A join is one term of the symbolic run. `sel_joins` takes the cases of an empty part only where the proof needs them. What would hold if two strings were the same object is dropped there, unless the path says that they are.
9. **Before a `throw` nothing changes.** A join that only makes the message of an exception does not ask for a description of strings.
10. **An assembly with a type `System.String` of its own is refused** (`SEL1101`). The class that stands for a string has this name in the contract and in the inputs of the search, and the two could not be told apart there.
11. **Five and more parts are an array** ([issue 247](https://github.com/simon-ai-labs/selvage/issues/247)). For `a + b + c + d + e` C# makes a `string[]`, stores the parts and calls `string.Concat(string[])`. The model reads the entries of the array ([ADR-29](ADR-29-new-arrays.md)) at the call and joins them from the left with the
   same function; a later store into the array does not change the text. It does so only for an array whose entries are strings, also if it is empty. The symbolic run follows it only for an array made in the run.

### That a precondition can be met

`Contract.Satisfiable` asks for one start. With an arbitrary `join`, a start could meet `Requires(a + "x" == "y")`, which no text does. The start in the proof file therefore names the texts that occur (`Start.texts`): those of its objects, all literals, and every text the rule joins on the way. Its functions join and
read exactly these texts and are 0 elsewhere. `Start.check` decides that the texts have different numbers, that no text stands there twice, that the objects and the literals are among them, and that every text the rule joins is there; what the join of two of them is, Lean finds by putting their code units
one behind the other. `Joined.real_read` proves that a rule then reads the length and the number of the real text. So the entries rest on nothing the tool claims: a wrong or missing one makes the check fail. What still rests on the tool is that the number of a text of the *rule* in its expressions is the one in the list.

If the search finds no input that meets the precondition, the rule ends in `SEL1003` as before. For a rule that joins texts the search also tries the beginnings and ends of the texts the rule names, so that `a + "-" + b == "left-right"` is met. It does not take a text apart into more than a beginning and an end: `a + "-" + b + "-" + a == "x-y-x"` can be met, but the search finds no input for it, and the rule ends in `SEL1003`.

## Limits

- Only strings are joined: a `char` variable, a number, an enum or an object as a part stays outside, also in a hole. A constant character is part of the constant text.
- An interpolation with five or more parts, constants included, stays outside: C# writes it through a `DefaultInterpolatedStringHandler`, a struct of .NET that is changed in place ([issue 248](https://github.com/simon-ai-labs/selvage/issues/248)). The same text with `+` is covered. `string.Concat` with five or more
  arguments written out goes through a span and stays outside too.
- An array of the caller, as a parameter or from a field, stays open (`SEL3001`): how many entries it has is not known. For an array that is null the model has no next step, so an `ArgumentNullException` of `string.Concat` is never proven.
- An alignment, a format, `string.Join`, `Substring`, `Replace` and `StringBuilder` stay outside.
- What depends on how texts are made of characters stays open: the two ways to join one text, `a + b == a + c` with the conclusion `b == c`, and any character of a joined text but the first. A literal is a text like any other here: that `"sys" + "."` is `"sys."` is not known.
- A choice inside a clause is moved out of the join. Where a choice in the code contains a join of its own and is not its first part, the steps differ and the rule stays open.
- An exception whose message is joined is not followed by `Spec.Throws`; its arguments have to be literals ([ADR-12](ADR-12-exceptions-and-loops.md)).

## How it is checked

The soundness proof of the execution covers the new instructions like all others (`Texts.lean`). That `string.Concat` does what [String.Manipulation.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/String.Manipulation.cs) of .NET 11.0.0 says is assumption A29.
`ProgramModelTests` joins null, the empty text, one character and a surrogate pair in all combinations of two to five parts, also through an array that changes after the join, in the model and on the .NET runtime, compiled with and without optimization, and compares the texts, the lengths and the first characters. `JoinedTextTests`
proves clauses that write the same text as the code in 18 ways, shows what stays open in both directions, and that no clause that throws is proven. `Examples.lean` shows starts and lists of texts that Lean refuses. `samples/Programs/Names.cs` has four methods, proven, and with one defect each refuted.
