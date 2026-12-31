# ADR-66 - A rule that holds for every object of a class

**Status:** accepted and implemented (2026-12-31). **What is trusted grows by one check in C#**, `ClassWrites` in the extractor, by the frontend that puts the rule of the class into the rules of the methods, and by assumption A48. `Model.lean`, `Decode.lean`, `Paths.lean`, `Rule.lean`, the axioms and the lock do not change.

## Context

That a balance is never negative had to be repeated as `Spec.Requires(_balance >= 0L)` in each method, and nothing proved that the constructors and the other methods keep it ([issue 354](https://github.com/simon-ai-labs/selvage/issues/354)).

## Decision

1. **`Spec.Always(condition)` in a private method of the class** that has no parameters, returns nothing and contains nothing else:

   ```csharp
   private void Holds() => Spec.Always(_balance >= 0L);
   ```

   The name is free. The calls are left out by the compiler like those of every clause, so the method is empty in the DLL. An attribute could not hold the condition, and the place says that it belongs to no single method.
2. **Every constructor and every method that writes one of the named fields has to keep it,** with or without `[Verify]`. Each has a rule of its own: a method starts from the condition, a constructor from an object whose fields are zero, false or null, and both end with it. A failure is reported at the method that breaks it.
3. **The other methods of the object that carry `[Verify]` start from it,** if code outside the class can call them. A private method that writes none of the fields does not: it can be called while the condition does not hold.
4. **A fact that one method breaks is no fact for any other.** If one constructor or writer is not proven, every rule that started from the condition is open (`SEL3004`), also one of another writer. This is decided with the evidence of all rules, not when a rule is proven. A changed writer changes the DLL, and with it every proof file is made anew.
5. **A writer has no `Spec.Requires`.** Nobody checks a precondition at the caller, so the condition would hold only if all callers are right. An input that would break it is refused with an exception and `Spec.Throws`.
6. **A constructor can carry `[Verify]`** and clauses of its own, also in a class without `Spec.Always`.
7. **The proofs say nothing about an object after an exception.** So the DLL is read for that: in a writer whose rule names an exception nothing that can throw may follow a write to one of the fields, and if a constructor names one, no constructor of the class may give `this` to other code. The check knows few instructions that do not throw and refuses all others.
8. **The DLL is read for all writes.** The frontend finds them in the source and reports what cannot be allowed at its line (`SEL1018`). `ClassWrites` looks at every method of the class and of the types in it for a store or an address of the fields. The result has to be the methods that have a rule.

## What the condition can name

Private instance fields of `this`: numbers, `bool`, enums, strings and `Nullable`. Of an array whether it is null and its length, of any other reference whether it is null. What lies behind a reference can change without a write to the class.

## What it means while a method runs

The condition holds when no method of the object is running. In between a writer may break it. The methods it calls then are part of its own proof, as they are and not as their rules say. A rule of a public method that a writer calls in this state says nothing about that call.

## Considered

- **A change of `Rule.lean` that describes the state after an exception.** It would allow writes before a throw, and changes the meaning of every `Spec.Throws`. The order "check first, then write" is the usual one and needs nothing of it.
- **Only a warning for writers without `[Verify]`.** Then the condition would rest on something nobody has proven.
- **The condition also for a second object of the class,** such as the other account of a transfer. It needs a rule about several objects. Not now; the method can call a method of the other object.

## Limits

- Sealed classes without a base class, type parameters or finalizer. No records: `with` makes an object without one of the constructors in the source. No structs.
- A field that is written for another object, by reference, in a lambda, a local function, an event accessor or a nested type is `SEL1018`.
- A constructor or a writer outside of the model blocks the rule of the class.
- In the approved contracts the condition stands as a precondition. `selvage approve` records the rules of constructors and writers as well, so removing `Spec.Always` is noticed because these are missing.

## How it is checked

- `ClassRuleTests` has the places, the classes and the fields that are refused, and what the rules of writers, constructors and other methods say.
- `ClassWritesTests` reads DLLs with writes the binder would not let through, throws after a write and constructors that give `this` away, each with an accepted neighbour.
- `EvaluatorTests.WhatStartsFromTheRuleOfAClassHoldsOnlyIfAllKeepIt` has the decision; `ProgramRuleTests.TheRuleOfAClassHoldsOnlyIfEveryWriterKeepsIt` runs the real prover.
- `samples/Programs/Wallets.cs`: a constructor, a writer and a reader, proven, and each refuted in a broken variant.
