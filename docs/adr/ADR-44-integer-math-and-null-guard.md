# ADR-44. Integer Math calls and the null guard

Accepted for 1.1.2. Extends [ADR-05](ADR-05-objects-enums-lambdas.md) and [ADR-12](ADR-12-exceptions-and-loops.md).

A common guard or bound should have the same meaning in a verified method as in the
.NET 11.0.0 runtime. We can describe a small set of pure comparisons and a null check
using the instructions and exceptions that Lean already checks.

## Decision

Bind `System.Math.Min`, `Max` and `Clamp` for `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`,
`long` and `ulong`. All parameters and the result have the same type. Also bind the static
`void System.ArgumentNullException.ThrowIfNull(object, string)`. The pointer overload,
native integers, floating point, decimal and the other guard methods remain outside.

The extractor checks the declaring type, runtime assembly identity, call instruction and
complete metadata signature. It gives the member reference a small static body in the
program image. Lean decodes the body and checks its paths as for other calls. The body
returns the smaller or larger argument, or bounds the first argument after checking the
order of the bounds. Reversed bounds throw `ArgumentException`. The guard evaluates both
arguments and throws `ArgumentNullException` exactly for a null first argument. Exception
messages and parameter names are outside the model. There is no new Lean axiom.

In clauses the binder checks that the Math symbol belongs to the core library of the
primitive result type. Comparisons and conditional expressions express the result.
A reversed interval selects an undefined expression (division by zero in the existing
contract representation). As with any exception in an evaluated clause, that violates
the rule. A branch skipped by a conditional never evaluates the expression. To bound
duplication of subexpressions, an expression may have at most 4096 terms when it is written
out. Larger ones produce SEL1001 at the smallest part that is too large.

Since 1.6.0 this limit holds for every construct ([issue 484](https://github.com/simon-ai-labs/selvage/issues/484)). Before, only a Math call
had it, but joined texts, `GetValueOrDefault` and conditionals over texts and nullable values
repeat their operands, too: the joined texts of three enums with 15 names each had 81,923 terms
and took 1.6 GB. The binder asks once behind each operation it translates, and for joined texts before
their forms are multiplied. The path of an open rule uses the same translator; it ends in front of a
condition that is too large. The size is not part of the contract representation.

The limit refuses a few clauses that were proven before. Tried with Lean 4.37.1 and the tool before this change:
`GetValueOrDefault` seven and eight levels deep, and a `checked` sum of 31, 40 and 60 `int?` values.
The other way round, a clause below the limit can still be too large for the proof: two joined
enums are proven with 8 names each and end with SEL3002 with 9.

## Trust and checks

We inspected the IL and attributes of the installed System.Private.CoreLib 11.0.0.
The integer Min and Max overloads have `NonVersionableAttribute`. Clamp and ThrowIfNull
lack it. Assumption [A38](../assumptions.md) binds the descriptions to the behavior of
that runtime. A replacement runtime must preserve it. Check again on a toolchain change.
The trusted code here is the translation into the program image and the contract,
including the choice of signed branches for the extended narrow values and unsigned
branches for uint and ulong.

`ProgramModelTests.IntegerMathAndNullGuardAgreeWithTheRuntime` compares the extracted
bodies in Lean with the runtime at the bounds of each type, including reversed intervals,
and for null and non-null references. `ExceptionRuleTests` checks proofs and counterexamples.
