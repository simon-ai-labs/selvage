# ADR-24 - `try` with `finally`

**Status:** replaced by [ADR-26](ADR-26-protected-regions.md) on 2026-12-24, before any version with it was published. What follows describes the earlier state. **The trusted model changes:** Lean reads the table of exception handlers and puts a `finally` into the ordinary
code. The axioms, the lock and the meaning of every instruction are unchanged.

## Context

A `finally` that clears a flag or counts something is common in methods whose rule is otherwise easy. Until now every method with an exception handler was `SEL1101`
([issue 79](https://github.com/simon-ai-labs/selvage/issues/79)). In the model an exception ends the run, and what the heap looks like then is not kept: no rule can
speak about it.

## Decision

1. **Without an exception a `finally` is a piece of the ordinary code.** `leave` jumps into it and `endfinally` jumps to where `leave` pointed
   ([ECMA-335, I.12.4.2 and III.3.46](https://www.ecma-international.org/publications-and-standards/standards/ecma-335/)). Lean replaces both by these jumps when it decodes
   (`inlineFinally` in `Decode.lean`), so all statements about execution hold unchanged. For that every `leave` of the `try` must point to the same place.
2. **With an exception the run ends in the model at once, although the `finally` still runs.** That is right only if the `finally` changes nothing about the end. So it may
   contain nothing that can throw or repeat: it is one straight piece of constants, parameters, local variables, unchecked arithmetic, comparisons, conversions,
   and fields of `this` (`quiet` in `Decode.lean`). What it stores after an exception no rule can observe.
3. **Fields of `this` only in the method with the rule**, because only there `this` is surely an object. The program may neither call this method without the check for
   null nor make a delegate of it.
4. **The table is read strictly:** one section, only `finally`, directly behind its `try`, none in or over another, no jump into or out of a region except the ones above,
   and nothing on the stack where a `try` or a `finally` starts. Everything else is refused.

## Limits

- `catch`, exception filters, `using`, `lock` and `foreach` over a list stay outside (`SEL1101`); the last one is covered since [ADR-80](ADR-80-foreach.md). The first two need the state of the heap at the exception, the others call a method in the
  `finally`.
- A `finally` with `if`, a call (also the setter of a property), a checked operation, a division or a field of another object stays outside, and so does a `try` in a `try`.
- A `return` in the `try` is covered if the code goes on at one place, as with a `return` as the only end of the `try`; with a second end it stays outside.
- After an exception the rule says nothing about the state, with or without a `finally`.

## How it is checked

`ConformanceExamples.lean` runs a body with a `finally` with and without an exception and shows that Lean refuses a `catch`, a `try` entered with a value on the stack and a `finally` that can throw.
`ProgramModelTests` runs methods with a `finally` in the model and on the .NET runtime, compiled with and without optimization. The extractor has a test for each limit.
`samples/Programs/Meter.cs` has a method, proven, and with one defect refuted.
