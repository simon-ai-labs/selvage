# ADR-37 - Exception filters (`catch ... when`)

**Status:** accepted and implemented (2026-12-24). Extends [ADR-26](ADR-26-protected-regions.md). **The trusted model changes:** the model runs exception filters. The axioms and the lock are unchanged.

## Context

`catch (Exception e) when (e is IOException or FormatException)` is the usual way to treat a few exceptions alike, and it was `SEL1101` ([issue 120](https://github.com/simon-ai-labs/selvage/issues/120)). A filter has two traps.
.NET looks for the handler first and runs the `finally` blocks afterwards (ECMA-335 I.12.4.2.5, `ExceptionHandling.cs` of .NET 11.0.0). So a filter runs **before** the `finally` blocks further in, and it runs **again** if such a `finally`
ends in an exception of its own. The model knows one search, which runs every `finally` on its way.

## Decision

1. **The model runs a filter where the search reaches its clause: once, and after the `finally` blocks further in.** Lean refuses every filter that could tell this from the order of .NET (`markFilters` in `Decode.lean`):
   - it uses parameters, local variables and constants only. No heap, no call, no `static` field, no jump back;
   - no `finally` inside of its `try` changes a variable it reads;
   - what it stores nobody else reads. The compiler needs such a variable for a `switch` or a pattern with `or`; `++count > 1` is refused.
   The answer of such a filter is the same wherever and however often it runs.
2. **The answer 1 is the handler, 0 goes on with the next clause** (ECMA-335 III.3.34). **An exception inside of the filter is the answer 0**, also by the C# standard (13.11):
   it is dropped, and what goes on, to the next clause or out of the method, is the exception the filter was asked about. `Landing.out` in `Model.lean` therefore names the exception that leaves the method. Any other answer has no meaning in the standard and none in the model.
3. **The exception can only be asked for its type** (`caughtIs`). Which exceptions a type has is the table `caught` of ADR-26. IL answers with the object or null; the model answers 1 or 0 and accepts this only where the code asks for null at once.
   Where the exception `other` meets a type that may or may not have it, the model stops and the rule stays open.
4. **The type has to be a class that is known:** an exception of `System.Runtime` or a class of the assembly itself. Every exception is an `ISerializable`, so "none of the exceptions of the model derives from it" would be wrong for an interface.
   A `catch when` without a type accepts every exception. In the model its type is the number 0. A clause or a type test of the assembly that names 0 itself, or a type that is not there, is refused: the runtime
   ends every call of such a method with an `InvalidProgramException` or a `TypeLoadException`.
5. **Only the form that C# writes is read** (`readFilter`): the test of the type with 0 as the other answer, or the `pop` of a `catch when`, one `endfilter` at the end, and the handler behind it.

## Limits

- Refused with `SEL1101` are a filter that uses the exception in another way (`e.Message`, `e != null`, a type pattern with a variable that is read), one that reads a field, an element, a string or a `Nullable<T>` or calls a method, and the three cases of point 1.
  The way out for a value is a local variable that is set before the `try`.
- Some cases without any trap are refused too: a filter that reads a variable a `finally` inside sets to the value it has already, and in optimized code a filter whose helper variable shares its slot with another one.
- `e is OverflowException x` is refused in code that is not optimized, also if `x` is not used.
- A `fault` block, which C# writes for iterators only, stays outside.
- The JIT of .NET 11.0.1 itself can fail at a method with filters: two of the random methods below, each with filters inside of the handler of another filter, end the process with a segmentation fault while they are compiled with optimization.
  Such a method returns nothing and throws nothing, and a rule about it says nothing (A25).

## How it is checked

The soundness proofs of the symbolic execution cover the filters (`Correct.lean`, `Outcomes.lean`). `ConformanceExamples.lean` runs filters that answer yes, no and with an exception, and shows some that Lean refuses. `ProgramModelTests` runs methods
with filters in the model and on the .NET runtime, with and without optimization: several clauses, a `finally` further in that changes other variables or throws, also in a called method, `throw;`, and exceptions in filter and handler, also of another type than the one the filter was asked about.
Random methods with nested `try`, `catch`, `when` and `finally` were compared once in the same way (2026-12-24, no part of the test suite); this found that the model let the exception of a filter go on, which is repaired.
`TheRuntimeRunsAFilterBeforeTheFinallyAndTwice` there shows on the runtime that both traps are real. Extractor tests have every refused case with its message. `samples/Programs/Retries.cs` has two methods, proven, and with one defect each refuted.
