# ADR-27 - `lock`

**Status:** accepted and implemented (2026-12-24). **The trusted model changes:** `Monitor.Enter` and `Monitor.Exit` have a meaning in the code of a `lock`. The axioms and the lock file are unchanged.

## Context

A `lock` around a change of a field is common, and its rule says nothing about threads. The method was `SEL1101`, because it calls `Monitor` in a `finally` ([issue 99](https://github.com/simon-ai-labs/selvage/issues/99)).

## Decision

1. **A run is that of one thread.** That nothing else changes the objects during the call is assumed already (A14). Then a `lock` only checks its object for null: `Enter` throws `ArgumentNullException` for null and
   otherwise notes that it was entered, and `Exit` does nothing.
2. **Only the code that C# writes for `lock` has this meaning** (`lockOf` in `Decode.lean`): the flag is cleared directly before the `try`, `Enter` is its first call, `Exit` stands in the `finally` behind the test of the flag
   and names the same variable, and nothing else changes the object or the flag. Any other call of `Monitor` is refused (`SEL1101`), because an `Exit` without an `Enter` throws.
3. **A clause may ask whether a field of type `object` is null**, as in `_gate != null`. Nothing else can be said about such a field.

## Limits

- **A rule about a method with `lock` is not a statement about threads.** It does not say that the lock is the right one, that every access takes it, or that no two methods wait for each other. That the call gets the lock at all is an assumption (A26).
- `System.Threading.Lock`, `Monitor.Wait`, `Pulse` and `TryEnter` stay outside.

- A method with a `lock` is always said to need A14 ([ADR-47](ADR-47-other-threads.md)).

## How it is checked

`ProgramModelTests` runs methods with `lock`, also nested, with null and with an exception inside, in the model and on the .NET runtime. Extractor tests show that `Monitor` in any other form is refused. `Hall.Release` in
`samples/Programs/Seats.cs` is proven, and with one defect refuted.
