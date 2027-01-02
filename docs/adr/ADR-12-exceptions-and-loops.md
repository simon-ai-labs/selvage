# ADR-12 - Exceptions as a result, and loops with an invariant

**Status:** accepted and implemented (2026-12-23), point 3 extended on 2026-12-25 to arguments that are no literals ([issue 109](https://github.com/simon-ai-labs/selvage/issues/109)), points 10 to 16 added on 2027-01-01 ([issue 580](https://github.com/simon-ai-labs/selvage/issues/580)). It extends the program model of [ADR-05](ADR-05-objects-enums-lambdas.md) with the kind of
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
3. **A `new` of such an exception counts only directly before `throw`.** Its constructor belongs to .NET and is not run in the model; that it returns, whatever it is given, is assumption A19 in
   [assumptions.md](../assumptions.md). The model first runs what stands before the `new`, so the arguments can be literals, `null`, parameters, fields and what methods of the assembly return, and an exception on the way to
   them comes first: `throw new InvalidOperationException(slot.Name)` throws a `NullReferenceException` for a null `slot`. Every argument has to be a reference. An exception can be an argument if it is read from a field, but not if the method makes it or has caught it; see the limits below. Literals at the end of the arguments are skipped together with the `new` (`markThrows` in `Decode.lean`),
   because the model has no meaning for `ldstr` where nothing describes strings; for a rule with `Spec.Throws` a literal in front of another argument, or a join of strings ([ADR-31](ADR-31-joined-texts.md)), asks the extractor to describe them ([ADR-21](ADR-21-strings-by-content.md)), unless the method would be outside the model then. Until issue 109 all arguments had to be literals, and a rule about `value ?? throw new InvalidOperationException(name)` stayed open.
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
9. **An open loop names its condition (issue 215).** The conditions of all loops go to Lean as separate theorems in one file (`Obligations.lean`), after the proof as a whole has failed: before the loop, at the start, a pass, kept, not negative, falling. The first open one of each loop
   is named with its clause. For this `firstVC` and `roundVC` take what is asked at the end of a run as a parameter; the theorems are about the same conditions as before. An answer names what is open and decides nothing. If no part is shown, the message stays the general one, because then the
   time is used up or something else is in the way. The evidence records it as `open.openLoops`, format `selvage.evidence/8`.
10. **The state at the head of a loop has a shape (issue 580).** Until then every variable had to be a number, and nothing could be made before the loop. Now the proof names for each parameter, each local variable and each field or entry
    of an object the method has made one of two things (`HeadShape` in `Invariants.lean`): the value it has at every arrival, or any value of its type. So a variable that the loop does not assign keeps its value, also a reference to an array,
    and one that the loop assigns can hold null or any object of the caller. What is known about it beyond its type is said by `Spec.Invariant`.
11. **What the loop leaves alone is proven.** At every arrival Lean is shown that the state has the shape, that there are the same objects of the method as before, and that nothing was written to an object from before the call or to a static field.
    A loop can therefore write to an object or an array that the method made before it. A loop that writes to anything else leaves the rule open, and so does a method that has written to an object of the caller **before** the loop, whatever the rule says about it; the same write after the loop is covered. Nothing about it is assumed.
    An object with an unknown field, or a query sequence whose construction is in progress or just completed, is not carried through a loop head by the shape check. The rule stays open instead of assuming a value for the field or sequence.
12. **The shape is guessed.** The tactic runs the method to each head and around each loop until the shape no longer changes. A wrong guess leaves the rule open. The shape is an argument of the theorem and not of the statement; neither the statement nor the generated file names it.
13. **An entry is read at a position that is no constant.** The position is a term, and what has to be shown is that it is not negative and below the length. This holds outside of a loop too, and for an array as for a list. Two reads at the same term give the same entry. That two different terms are the
    same number is used only at a loop with clauses, for two reads of the same array or list ([ADR-80](ADR-80-foreach.md), decision 10).
14. **A clause can speak about the first `n` entries:** `xs.Take(n).All(x => …)`, `xs.Take(n).Any(x => …)` and `xs.Take(n).Count(x => …)`, where `n` is an `int` that is a parameter, a local variable at a loop, a field or the result. It is the bound `upTo` that `Items` in `Rule.lean` has since [ADR-73](ADR-73-conditions-over-entries.md): no entry for zero and below, all of them beyond the
    length, no value for null. So an invariant says what holds for the entries passed so far, and a postcondition what holds before the returned position. At a loop a condition may also name local variables, what a parameter is there and what was passed.
15. **Conditions over entries at a loop are proven by instances.** Each such condition gets a name for its truth, and the proof search adds what it says at the positions the run reads: what holds below `i` and at `i` holds below `i + 1`, and what holds below `n` holds at every position below `n` (`Entries.lean`, `Instances.lean`). Lean proves that each instance
    follows from the meaning. This also serves a rule without a loop that has a bound, and one with `Spec.Throws` beside `Spec.Invariant`. The comparison of two sequences, and one in any order, keep their own proof and stay open at a loop.
    **A number of entries gets a name too** (`Term.amount`), and Lean proves what the proof search adds about it: it is not negative and not above the length or the bound; with a bound that is greater by one it is greater by one exactly if the entry in between meets the condition; and for two bounds that reach the same entries it is the same.
    So `n == xs.Take(i).Count(x => x > 0)` in an invariant proves a loop that counts against `xs.Count(x => x > 0)` in the rule, also with `foreach`.
16. **An entry at a position that a variable or the result says** can stand in a clause: [ADR-79](ADR-79-entries-at-a-position.md). With both, the rule of a search is complete: none before the position meets the condition, the one there does, and -1 comes only if none does.

## Consequences

- **Trust base.** `Model.lean` (the kinds of exceptions), `Decode.lean`, and the definitions `Asked`, `outcome`, `EndsAs`, `HoldsT` and `Contract.Throwing` in `Statements.lean`.
  The conditions and the induction over the measure in the same file are proven, the tactic is untrusted. The axioms and the toolchain lock are unchanged.
- **Compared with the runtime.** The search runs the DLL, compares the type of the exception and reports a deviation as `SEL2001`. `ExceptionRuleTests` and `LoopRuleTests` prove, refute and leave open with
  the real prover.
- **Covered:** loops of the marked method that follow each other, whose clauses read numbers, `bool`, enums, fields, references in local variables, and the length of arrays and lists.
- **Covered since issue 580:** reading the entries and the length of arrays and lists in a loop, references in local variables, and writing to an object or an array that the method made before the loop; clauses about the entries passed so far, and about the entry at a position (points 14 to 16).
- **Covered since 1.1.2:** `ArgumentNullException.ThrowIfNull(object, string)` and the integer Math calls in [ADR-44](ADR-44-integer-math-and-null-guard.md).
- **Still outside:** other guard helpers of .NET, messages made by a call of .NET that the model does not describe, as in `new ArgumentException(name.Trim())`; an exception that is made and not thrown at once, which is an inner one as in `throw new InvalidOperationException("w", new FormatException())`, one kept in a variable, and one of the two in `throw c ? new ArgumentException(x) : new FormatException(x)`; a caught exception that the code uses, as in `catch (FormatException e) { throw new InvalidOperationException("w", e); }`, whereas a `catch` that does not use it is covered ([ADR-26](ADR-26-protected-regions.md)); `Spec.Throws` for an exception class of the assembly, and a `catch` that names one. Making and throwing it is covered ([ADR-26](ADR-26-protected-regions.md), decision 4). Only the inputs that come to one of these are open, and `SEL3001` names them all as possible reasons. Also outside: `Spec.Throws` in a
  `[Transition]` or with a comparison of two arrays or lists; a loop inside another one, `foreach` (since [ADR-80](ADR-80-foreach.md) covered over an array or a list), loops in called methods; a loop that makes an object in a pass, and a literal text in a pass is one (take it into a local variable before the loop); a loop that writes to an object of the caller, or that comes after such a write, or that lets a variable hold now one and now another object the method has made;
  storing at a position that is no constant; at a loop a comparison of two sequences; `All`, `Any`, `Count`, `First` or `FirstOrDefault` called in a method with a clause at a loop, inside of the loop or beside it; how two numbers of entries are related whose bounds are further apart than one or whose conditions differ; `Take` of a number that is calculated or a constant (`Take(i + 1)`, `Take(3)`).
- **Less is said about such rules.** They have no hints (`SEL5001`, `SEL5002`) where these would need the invariant or an exception, the SAT solver is not asked for an input, and `SEL4004` does not say whether a changed `Spec.Throws` is weaker.
- **Evidence.** The digest of the library changes, so every rule is proven again.
