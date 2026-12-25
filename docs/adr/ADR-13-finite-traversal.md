# ADR-13 – Finite traversal of recent entries first

**Accepted, 2026-12-23; corrected 2026-12-25 (issue 151): the identity of the results is excluded by the check of the paths, see below.** This extends the trusted program model and the external method table of [ADR-14](ADR-14-lists-comparers-any-order.md).

## Scope

[RecentFirst](../../samples/Reconciliation/Manifests.cs) compares two finite histories of integer scans from the most recent end.
The rule says that the answer is exactly ordered equality of the original arrays. Both parameters must be non-null.
The application writes the same contract as for a forward loop.

The extractor reads the method specifications, member signatures and assembly references for
`Enumerable.Reverse<int>(int[])` and the two-argument `Enumerable.SequenceEqual<int>`.
The library theorem [verified](../../proofs/Selvage/Program/Traversal.lean) checks the decoded entry point,
signature, validity, six instructions and resolved tokens. The first call uses argument zero and the second uses argument one.
The only use of both results is the final comparison. Elapsed time is not observable, and nothing can ask for the identity of a result, see the next section.
Debug builds with extra locals or jumps can leave this proof open. Null inputs to Reverse throw.
The methods must operate on valid arrays that nobody modifies during the call, including through aliases.
Since [ADR-29](ADR-29-new-arrays.md) the model lets a method store into an array, and its iterator reads the array when it is asked, as the source below does.

## No identity of the results

For an empty array .NET returns [the shared empty array](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/Reverse.cs#L45-L48),
so the results of two calls can be one object, and even the array that was passed. The model makes a new object for every call. Up to and including `1.1.0` the result was an
ordinary reference there, and `(object)Enumerable.Reverse(a) == (object)Enumerable.Reverse(b)` was false in the model for two empty arrays and true on .NET. The automation proved nothing
about such a method, but the model said something wrong.

Now the question cannot be asked. For the check of the paths ([Paths.lean](../../proofs/Selvage/Program/Paths.lean)) the result has a shape of its own, `reversed`. Only the two-argument `SequenceEqual`
takes it, on both sides, and `dup` and `pop`, which ask nothing. Every other use is no valid code in the model: a comparison by reference or with null, a branch, `return`, a store to a variable or a field, and every
other call, also one in front of a `throw`, and a jump to a place that another path reaches with something else, as in `c ? Enumerable.Reverse(a) : b`. `ProgramPaths.cs` says the same and names the reason, and the method ends in `SEL1101`.
A model that shares the empty array would have to know for each method of LINQ when .NET shares an object. A later method that returns a sequence can use the same shape.

This also refuses methods that were open (`SEL3001`) before: one that compares a result with an array, as in `SequenceEqual(a, Enumerable.Reverse(b))`, and one that keeps a result in a local
variable. In a Release build the compiler drops most variables that are read once, but not all; in a Debug build they stay. So pass both results directly.
A method could also be proven with such a use on a path that the rule excludes, for example in the message of an exception. It ends in `SEL1101` now, because the check of the paths looks at every path.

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
in application IL remain outside the profile. An unsupported extraction and any other use of a result of `Reverse` report SEL1101. A recognized call for
which the instruction pattern or contract fails leaves the proof open (SEL3001), unless probing refutes the rule.
