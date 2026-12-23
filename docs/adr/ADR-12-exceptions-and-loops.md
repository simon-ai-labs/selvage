# ADR-12 - Exceptions as a result, and loops with an invariant

**Status:** accepted and implemented (2026-12-23). It extends the program model of [ADR-05](ADR-05-objects-enums-lambdas.md) with the kind of
an exception and adds the meaning of a rule with `Spec.Throws`, so it needs a full acceptance run (AGENTS.md, section 3).

## Context

A rule could only say what a method returns. A method that refuses its input with an exception, which is how C# code usually does it, had
to exclude that input with `Spec.Requires`, and that it is refused, and with which exception, stayed unproven. And apart from the comparison of two arrays
([ADR-10](ADR-10-arrays-and-loops.md)) a method with a loop was open unless its inputs could be counted.

## Decision

1. **`Spec.Throws<TException>(condition)` is part of the contract.** Where the condition holds, the method has to throw exactly this type, not
   one derived from it. Where none holds it has to return and keep `Spec.Ensures`. The conditions read the values before the call. An input for which two
   conditions with different exceptions hold, or for which a condition has no value (an overflow in `checked`, a division by zero), violates the
   rule: it cannot say two things.
2. **Twelve exceptions**, those of the namespace `System` that the instructions of the model raise themselves and those that code
   usually throws. Any other type is `SEL1016`. The model gives every exception it raises one of these kinds, or "another one".
3. **A `new` of such an exception counts only directly before `throw`** and with literals or `null` as arguments. Its constructor belongs to .NET and is not
   run in the model; that it returns is assumption A19 in [assumptions.md](../assumptions.md).
4. **Another statement.** A rule with `Spec.Throws` is proven as `contract.Throwing asked Extracted.body` instead of `contract.Obligation Extracted.body`. The
   decision about a release derives from the contract which of the two it demands, so a proof of the weaker one is refused (`SEL4012`). Rules without `Spec.Throws` keep their statement
   and their digest.
5. **`Spec.Invariant` and `Spec.Decreases` are no part of the contract.** They stand at the start of the body of a loop and only help the proof. Lean
   proves the same rule about the same bytes, whatever they say; a wrong one leaves the rule open (`SEL3001`). They are not recorded by `selvage approve` and
   may change without a new approval.
6. **What a clause at a loop is about.** It holds each time the loop decides whether to go on. If the code before the loop jumps to its condition,
   which the compiler writes for `for` and `while`, that is the place; otherwise it is the start of the body, as for `do` and in optimised code for `while (true)`.
   A parameter means its value there, and `Spec.Old` of it what was passed.
7. **Every loop ends because a number falls.** `Spec.Decreases` is required once for every loop: it is not negative at the place above and smaller each time. A loop without
   a bound is not accepted, because a rule claims that the method returns.
8. **Where the loops and the variables are is looked up, not trusted.** The jumps back in the IL give the loops, the PDB of the DLL the slots of the local variables. Both are recorded in the
   evidence (`loops`), so that `selvage check` can generate the same proof file for a DLL without its PDB. A wrong place gives a proof file that Lean does not accept.

## Consequences

- **Trust base.** `Model.lean` (the kinds of exceptions), `Decode.lean`, and the definitions `Asked`, `outcome`, `EndsAs`, `HoldsT` and `Contract.Throwing` in `Invariants.lean`.
  The conditions and the induction over the measure in the same file are proven, the tactic is untrusted. The axioms and the toolchain lock are unchanged.
- **Compared with the runtime.** The search runs the DLL, compares the type of the exception and reports a deviation as `SEL2001`. `ExceptionRuleTests` and `LoopRuleTests` prove, refute and leave open with
  the real prover.
- **Covered:** loops of the marked method that follow each other, whose clauses read numbers, `bool`, enums and fields.
- **Still outside:** `ArgumentNullException.ThrowIfNull` and the other helpers of .NET, messages put together at run time, exceptions of the assembly, `try`, `catch` and `finally`; `Spec.Throws` in a
  `[Transition]` or with a comparison of two arrays or lists; a loop inside another one, `foreach`, loops in called methods; a loop before or in which an object is made or a field is written; reading the entries of an array in such a loop;
  a method whose local variables are not all numbers or `bool`.
- **Less is said about such rules.** They have no hints (`SEL5001`, `SEL5002`) where these would need the invariant or an exception, the SAT solver is not asked for an input, and `SEL4004` does not say whether a changed `Spec.Throws` is weaker.
- **Evidence.** The digest of the library changes, so every rule is proven again.
