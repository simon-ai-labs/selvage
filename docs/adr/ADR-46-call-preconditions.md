# ADR-46. Preconditions at calls

Accepted for 1.1.2 in [#293](https://github.com/simon-ai-labs/selvage/issues/293).
Extends [ADR-05](ADR-05-objects-enums-lambdas.md). This decision changes the
meaning of a proven caller. The release notes must flag that previously
successful builds can fail even when the program bytes stay the same.

## Decision

Keep the proof about the body of the caller, including every body it calls.
Require a second property of the same loaded program. From every start admitted
by the caller's contract, each method entry reached by a call must satisfy the
precondition of the method that actually runs. This includes recursive calls,
calls through unmarked methods, virtual dispatch and delegate calls. A dispatch
that throws before entering a body creates no entry for that body. A method
without a precondition adds no check. A transition includes its state predicate
and state and action bounds.

Use the resolved method token of the entered frame, its actual arguments
including the receiver, and its world immediately before the first instruction.
Use this heap for both reads of the pre-state and ordinary reads. A subsequent
write, return, throw or handler cannot undo an earlier failed check. For a list
of calls made by an instruction, check only the entries reached before short
circuiting, using the world left by each preceding call.

The obligation is universal over admitted inputs, including inputs unreachable
from the declared initial state of a workflow. A guard may establish the
precondition on just the path that calls the method. The callee's postcondition
never replaces executing its body. The guarantee starts at a verified caller.
Unverified entry points and callers in other assemblies have no such guarantee.

## Evidence

Bind preconditions to concrete same-assembly method tokens using the DLL's
signature and instance information. Include the predicates and all observations
they read in a deterministic table in the caller's proof file. Derive the table
from the supplied contracts and the extracted program again on verification,
reuse and check. An unresolved binding or an incomplete set of possible targets
must block the proof. Only methods with no applicable checks can retain the
previous statement. The single-method model has no internal call step. Methods
that call another body must use the program semantics even for finite input
enumeration. Preserve the strategy name for each finite enumeration.

For rules with checks, the kernel checks a stronger statement that includes the
table and the extracted body. This applies to normal and exceptional outcomes.
A change to the predicate, even with identical method bytes, changes the proof
source and invalidates reuse. A proof for the old statement must fail the
regenerated statement check with SEL4012.

## Proof strategies

For bounded scalar domains, enumerate the admitted cases and check each
execution to completion. The symbolic strategy follows branches and returns
with a shared bound on instruction depth. Each entry contributes a condition
that the callee predicate has a value and that its value is true. Both old and
current field reads in that predicate use the current heap of the caller.
The ordinary execution proof still checks the caller’s postcondition.

The symbolic call proof covers normal returns, exceptions that leave the
method and handlers of the program that go on after one. Whether an exception
is allowed is decided by the other half of the statement. A call that only the
model of .NET answers, such as the constructor of `object` or a text that is
joined, enters no method and has nothing to show. Shortcuts that
summarize several calls, such as a counted loop or an array comparison, lack
evidence for the individual entries. They leave the call goal open. The
concrete check can still identify a violation on a prefix of such a run,
including an entry before a throw.

## Confirmation

A successful run of the DLL cannot witness failure of a clause erased at
compilation. Use the probe to propose an input. Require a kernel-checked replay
of a concrete admitted start in the extracted program that reaches the named
call and fails its predicate. Record the caller input, calling method token,
IL offset, dispatched token and clause. Use the call's sequence point and
source expression to distinguish repeated calls. A nonterminating suffix or
an exception after the call cannot invalidate a witnessed prefix.

Report SEL2003 (Refuted) for a confirmed violation. Report SEL3003 (Unknown)
for an unresolved call obligation without a confirmed violation, but SEL3001 for
a method without a proof attempt whose only such call is one to itself. Include the
callee and clause at the call site. Do not convert an unavailable proof into
a counterexample. Infrastructure errors remain technical errors.

A rule whose proof is kept by `selvage.proofs.json` is not searched for such an input: the search needs Lean, and
the kept proof is one of the statement with `CallsHold`. `-p:SelvageReuseProofs=false` proves and searches again.
