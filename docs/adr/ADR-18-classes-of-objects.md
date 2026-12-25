# ADR-18 - Asking an object for its class

**Status:** accepted and implemented (2026-12-24). **The trusted model changes:** two instructions are new. The axioms and the lock are unchanged.

## Context

`shape is Box`, a `switch` over the classes of an object, `as` and a cast were outside the profile (`SEL1101`), because the model of
programs had neither `isinst` nor `castclass`. They were among the most frequent reasons why a method of Selvage itself could not carry a rule
([issue 79](https://github.com/simon-ai-labs/selvage/issues/79)).

## Decision

1. **`isinst` for a class of the assembly.** Every object of the model carries the list of the classes of the assembly it is an object of; the invariant
   of the heap says that this list contains the base classes of the declared one. `isinst` leaves the reference if the class is in the list,
   otherwise null; null stays null (ECMA-335, III.4.6).
2. **`castclass` likewise.** The compiler emits it for a cast, and also inside a `switch` it has already tested. A cast that fails throws `InvalidCastException`.
   No rule can name that exception, so the model has no answer there: the rule stays open, and the search refutes it if it finds such an input.
3. **An object from before the call may be of any class derived from the declared one**, also of one that Selvage does not know. The proof splits into
   "is of the class" and "is not"; on the first path the fields of that class can be read. For an object made in the method the class is known.
4. **Two answers about one object are not related.** That an object of `Mast` is also one of `Pole`, and that no object is a `Box` and a `Mast`, is not used by
   the proof if the code asks for both. A rule that needs it stays open.
5. **The search tries the classes the code asks for.** For an abstract class it makes an object of a derived one the code does not
   ask for, if there is one: that is the case a `switch` has forgotten.

## Limits

- An object whose exact type is not known cannot be asked: one of a class of a library that stands in a place of another type ([ADR-14](ADR-14-lists-comparers-any-order.md), decision 8).
- Only ordinary classes of the same assembly. A test for an interface, a generic type, a string or a type of another assembly is `SEL1101`.
- A contract cannot ask for a class. It speaks about the fields of the declared one.
- `EqualityContract` and `GetType()` stay outside, and so does the equality of two records.

## How it is checked

`exec_sound` proves the two instructions like all others. `ProgramModelTests` runs the same methods in the model and on the .NET runtime.
`samples/Programs/Parcels.cs` has two methods, proven, and with one defect each refuted.
