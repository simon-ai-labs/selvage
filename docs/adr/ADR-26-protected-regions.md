# ADR-26 - `catch`, `finally` and `using`

**Status:** accepted and implemented (2026-12-24). Replaces [ADR-24](ADR-24-finally.md). **The trusted model changes:** the model runs protected regions. The axioms and the lock are unchanged.

## Context

[ADR-24](ADR-24-finally.md) put a `finally` without decisions and calls into the ordinary code. A `catch` cannot be treated like that, because the run goes on with the heap as it was at the
exception, and `using` calls a method in its `finally` ([issue 99](https://github.com/simon-ai-labs/selvage/issues/99)).

## Decision

1. **The model runs the regions as they are** (ECMA-335 I.12.4.2). An exception goes to the first clause of the table whose `try` holds the instruction and that catches it; the heap, the parameters and the local
   variables stay as they are. If there is none, it goes on in the caller behind the call. `leave` runs every `finally` on its way. An exception in a `finally` replaces the one before.
2. **The table is checked** (`tidy` and `placed` in `Decode.lean`): regions are apart or one lies in the other, the inner one comes first, no handler starts the method, no jump leads into or out of one except `leave`,
   `endfinally` stands only in a `finally` itself, and `throw;` only in a `catch`. Everything else is refused.
3. **Which exceptions a type catches is part of the image** (`caught`): the exceptions of [ADR-12](ADR-12-exceptions-and-loops.md) that are of the type or derive from it, by the sources of .NET 11.0.0. All others are one exception, `other`.
   A `catch` for `Exception` or `object` catches it too. Where a `catch` for another type meets it, the model stops, so the rule stays open.
4. **The type of `catch` must be one of the core library or of the assembly itself.** One of the core library is recognised by the name, the version and the key of the assembly the DLL refers to, not by its name
   alone: a library called `mscorlib` can declare a `System.OverflowException` of its own, and the runtime then catches that one ([A13](../assumptions.md)). A `throw` of an exception class of the assembly is `other`.
   The method may make that object if its class derives, directly or through other classes of the assembly, from `Exception` or one of the twelve exceptions of ADR-12
   ([issue 234](https://github.com/simon-ai-labs/selvage/issues/234)): the constructor of that base class, called with references as arguments, is a small body in the image. It throws `NullReferenceException`
   for no object and otherwise casts it to the base class and returns ([A43](../assumptions.md)). Where the object is of another class, the cast has no result, so nothing is proven about such a call, which only other IL than that of C# makes.
   An own class that derives from another exception of .NET, such as `ApplicationException`, stays outside (`SEL1101`). `Spec.Throws` cannot name an own class (`SEL1016`), and a rule about a method in which a `catch` for another type than
   `Exception` or `object` meets one stays open, also a `catch` for that very class.
5. **`using` calls `Dispose` of a class of the assembly.** The call through `IDisposable` is a virtual call: the class must be sealed or made in the method, and implement `Dispose` as a public method. An explicit implementation is refused.
6. **Methods with a `catch` are proven like those that name exceptions** (`sel_outcomes`), because there an exception is a result and not the end of the search.

## Limits

- A `fault` block stays outside (`SEL1101`), and so does everything that asks the caught exception for something, such as `e.Message`. Exception filters (`when`) are described in [ADR-37](ADR-37-exception-filters.md).
- A `try`, `using` or `lock` directly inside a `finally` stays open (`SEL3001`). In a method that the `finally` calls they are proven, and so they are inside a `try`.
- A loop with clauses is proven in a `try`, but stays open in a `catch` or a `finally`. In a method with `using` or `lock` it stays open wherever it stands, because C# keeps their object in a local variable and
  [ADR-12](ADR-12-exceptions-and-loops.md) covers loops only where all local variables are numbers or `bool`.
- `using` with a variable of an interface type and `await using` stay outside. `foreach` over a list is described in [ADR-80](ADR-80-foreach.md).
- After an exception that leaves the method a rule still says nothing about the state.
- That the runtime itself fails, for example for want of memory or stack, is not described, also not for a `catch` that would catch it (A25).

## How it is checked

The soundness proofs of the symbolic execution cover the regions (`Correct.lean`, `Outcomes.lean`). `ConformanceExamples.lean` runs regions with and without an exception and shows tables Lean refuses. `ProgramModelTests` runs methods with
nested regions, `throw;`, `using` and exceptions in a `finally` in the model and on the .NET runtime, and all IL tests of ILVerify about regions. `samples/Programs/Seats.cs` and `Fees.cs` have a method with `using` and one with
`catch`, proven, and with one defect each refuted.
