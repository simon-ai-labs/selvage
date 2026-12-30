# ADR-40 - Texts that are built piece by piece

**Status:** accepted and implemented (2026-12-25). Extends [ADR-31](ADR-31-joined-texts.md) and makes one exception to [ADR-23](ADR-23-structs.md). **The trusted model changes:** the address of a local variable is a value, a local variable can hold a text that is being built, and
four members of `DefaultInterpolatedStringHandler` have a meaning. The axioms and the lock are unchanged.

## Context

Up to four parts C# turns `$"{a}: {b}"` into `string.Concat`. With five and more it makes a local variable of the type `System.Runtime.CompilerServices.DefaultInterpolatedStringHandler`, calls its constructor with the length of the constant parts and the number of holes,
then `AppendLiteral` or `AppendFormatted` for one part after the other, and at the end `ToStringAndClear` ([issue 248](https://github.com/simon-ai-labs/selvage/issues/248)). All these members are called on the address of the variable and change what is in it. The code of a hole runs while
the address lies on the stack, and it can branch: `$"{a}-{b ?? "none"}-{c}"`. ADR-23 leaves exactly such structs out.

## Decision

1. **The address is a value of its own** (`Value.place`) that names a local variable of the same frame. A member works on the variable whose address it finds on the stack. The model therefore never has to guess from the order of the instructions which variable a call means,
   also where a hole branches or where one of two addresses is chosen. The other way was to replace the calls while decoding, as ADR-23 does with constructors; then a pattern in the code would have to guarantee it, and the pattern would be trusted.
2. **The address goes nowhere else.** No parameter, field, entry, static field, result or local variable takes it (`Kind.accepts`, and the check of the paths gives it a shape of its own), so it never meets another frame and never outlives its variable. Only the four members use it;
   it may be copied on the stack or dropped.
3. **The variable holds the text built so far** (`Value.built`), as the number and the length of ADR-31. A part is joined to it from the left with the same function `join`, so a text that is built and one that is concatenated in the same steps are the same text to a rule.
4. **The four members** do what the runtime does: the constructor `(int, int)` starts with the empty text; `AppendLiteral(string)` adds the text and throws `NullReferenceException` for null; `AppendFormatted(string)` adds it, and null adds nothing; `ToStringAndClear()` makes the string,
   which is never null. Behind it the variable has no value until the next constructor, and before the first one it has none either; a run that uses it there gets stuck, so nothing is proven. C# never does that.
5. **The two numbers of the constructor have to be from 0 to 65535.** They only say how much memory it asks for, but for a sum no array can have it always throws, and a rule that the method returns would be false. C# passes the numbers of the text in the source. With others the rule stays open.
6. **A builder is not copied.** Two copies write to the same memory. The variable is never read as a whole. In a `try` C# makes the builder with `newobj` and stores it; so a new one may lie on the stack and be stored or dropped, but not duplicated.
7. **The type and its members are recognised** by the assembly with version and key, as in ADR-31, and by the bytes of the whole signature. That the runtime finds them is looked up as for every member of another assembly ([ADR-14](ADR-14-lists-comparers-any-order.md), decision 10). That a reference cannot read like the type and name another one is said for the whole
   assembly ([ADR-05](ADR-05-objects-enums-lambdas.md), names of types); the review of this change found that gap for the types of .NET. `newobj` for a struct of another assembly is refused, because the model would take the value for an object; only this one is let through. The parts and the finished text are strings to the check of the exact types as well, so
   no object of another class gets in. Only a local variable has the kind `builder`; in a field, a parameter or behind a reference the type stays one the model does not describe.
8. **A clause names the steps the compiler takes.** An interpolation, or a sum of nothing but interpolations, with more than four parts is built piece by piece: each part is a step of its own, also a constant in a hole, and such a text inside of another one is one part. Everything else is
   joined as ADR-31 says. The compiler takes a type with the name of the builder from the project first, without a warning; a clause with such a text is then refused (`SEL1001`), and so is the code (`SEL1101`).

## Limits

- A hole that is no string (a number, a character, an enum, an object, a span), an alignment and a format stay outside, also in a short text: C# calls other members for them. `SEL1101` names the member.
- A builder the user writes by hand is accepted only if it is used as C# uses one. `ToString()`, `Clear()`, `Text`, a format provider, a buffer of one's own, `default` and handing it on by reference stay outside, and so do handlers of other types.
- What ADR-31 leaves open stays open here: the same text put together in other steps. `$"{a}-{"x"}-{b}-{c}"` has the steps `-`, `x`, `-`, and `a + "-x-" + b + "-" + c` has one.
- A builder in the arguments of a constructor that works in place, as in `var p = new P($"…", 1)` for a struct, is accepted only without a branch in a hole ([ADR-23](ADR-23-structs.md)).
- A method with `Spec.Invariant` may have no such text, because its local variables have to be numbers or `bool` ([ADR-12](ADR-12-exceptions-and-loops.md)). The same text with `+` needs no variable.
- `AppendLiteral` with anything but a literal, and a builder that is used again behind `ToStringAndClear`, leave the rule open.
- More than 65535 constant characters in one interpolation leave the rule open.
- What a method does without memory is not part of a statement, as in ADR-31.

## How it is checked

That the members do what the model says was read in the runtime itself, in the `System.Private.CoreLib.dll` of .NET 11.0.1 that the pinned SDK brings, and is assumption A36. `ProgramModelTests` runs texts with five and more parts in the model and on the .NET runtime, for all combinations of null, the
empty text, one character and a surrogate pair, compiled with and without optimization: with a branch in a hole, one text inside of another, two texts in one variable, an exception in a hole that the method catches, a loop, and an address chosen from two variables. That comparison also
found the reason for point 5. The symbolic run is proven to follow the model (`builderVC_sound`). `ConformanceExamples.lean` and `ProgramBuilderTests` hold code no compiler writes: copies, addresses handed on, a missing constructor, a use behind `ToStringAndClear`. `JoinedTextTests` proves clauses that are written like the
code and refutes wrong ones. `samples/Programs/Names.cs` has a method, proven, and with a defect refuted.
