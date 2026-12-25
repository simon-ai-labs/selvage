# ADR-13 – Finite traversal of recent entries first

**Accepted, 2026-12-23.** This extends the trusted program model and the external method table of [ADR-14](ADR-14-lists-comparers-any-order.md).

## Scope

[RecentFirst](../../samples/Reconciliation/Manifests.cs) compares two finite histories of integer scans from the most recent end.
The rule says that the answer is exactly ordered equality of the original arrays. Both parameters must be non-null.
The application writes the same contract as for a forward loop.

The extractor reads the method specifications, member signatures and assembly references for
`Enumerable.Reverse<int>(int[])` and the two-argument `Enumerable.SequenceEqual<int>`.
The library theorem [verified](../../proofs/Selvage/Program/Traversal.lean) checks the decoded entry point,
signature, validity, six instructions and resolved tokens. The first call uses argument zero and the second uses argument one.
The only use of both results is the final comparison. Neither identity nor elapsed time is observable.
Debug builds with extra locals or jumps can leave this proof open. Null inputs to Reverse throw.
The methods must operate on valid arrays that nobody modifies during the call, including through aliases.
Since [ADR-29](ADR-29-new-arrays.md) the model lets a method store into an array, and its iterator reads the array when it is asked, as the source below does.

## Traversal and cleanup

The sources reviewed are [.NET 11 Reverse](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/Reverse.cs),
[Iterator](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/Iterator.cs) and
[SequenceEqual](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/SequenceEqual.cs).
An empty array takes the empty shortcut. Two empty arrays can be compared as spans.
Otherwise at least one source is a ReverseIterator. Its first advance buffers the unchanged array.
The remaining suffix of the reversed list describes the buffer and cursor. There is no user code in the producer
or in the default equality operation on integers. Resource exhaustion is outside the runtime assumptions.

[Finite.lean](../../proofs/Selvage/Program/Finite.lean) records calls to both enumerators.
The left advances first. On left exhaustion there is one last advance of the right.
If the right finishes first there is no read. Both currents are read only after two successful advances.
A mismatch stops the loop. Each further comparison consumes one entry from each side,
so the length remaining on the left strictly decreases.
`walk_eq` proves both directions of equality and `recent_eq` relates the result to the original order.
The program semantics executes this traversal. The proof relates equality of typed entries to the expression in the contract
and handles aliased inputs and an arbitrary initial heap.

The trace records explicit disposal by the caller, including the two nested finally blocks.
No enumerator is acquired on failure of the first acquisition. Failure of the second disposes the first.
After both acquisitions the right is disposed first, then the left, even if the right disposal fails.
`cleanup` covers the normal and injected fault exits. Fault injection models a failure on the first indicated call.
The differential test wraps real reverse iterators to observe each call, force enumeration for two empty inputs,
inject faults and repeat the comparison. The unwrapped calls are also compared in the model and on .NET.
A test of injected faults does not admit a throwing producer to verification.

## Boundary

The mapping to framework behavior is assumption A20. The kernel checks the application IL in that model.
Framework assembly identities and the hashes of the verifier's CoreLib and LINQ binaries enter the regenerated proof file.
The deployment must use compatible runtime semantics. Changing a deployed runtime after verification is outside the check.
Arbitrary enumerables, user-defined iterators, stateful sources, versioned list enumerators and exception handlers
in application IL remain outside the profile. An unsupported extraction reports SEL1101. A recognized call for
which the instruction pattern or contract fails leaves the proof open (SEL3001), unless probing refutes the rule.
