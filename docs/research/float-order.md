# Floating-point comparisons for the program model

Decision input for the ADR of [#351](https://github.com/simon-ai-labs/selvage/issues/351), from
[#361](https://github.com/simon-ai-labs/selvage/issues/361). The library proves the order lemmas
and the concrete program model runs floating-point methods in tests. The public scope for C# contracts
is recorded in [ADR-45](../adr/ADR-45-floating-comparisons.md).

Use separate single and double terms and a small tactic that applies the order lemmas to facts
on the current path. Keep the original bits available when constructing the two models.
A branch with a false comparison gives the reverse weak inequality only after both NaN cases
have been excluded. Use the model's `beq` for C# equality. A NaN compares unequal to itself
and the two zeros compare equal despite their different bits. Neither comparison licenses
substitution using Lean equality.

## Experiment with Lean 4.37.1

For binary64 I tried an integer key for use with `omega`:

```lean
def rank (x : Float.Model) : Int :=
  let n : Int := x.toBits.toNat
  if n < 2^63 then n else 2^63 - n
```

With `decide +kernel` the two zeros had the same rank, negative infinity preceded the
negative subnormal closest to zero, the two smallest nonzero magnitudes straddled zero,
and the largest finite positive value preceded positive infinity. For arbitrary non-NaN
`a` and `b` with `a.lt b`, unfolding the key and invoking `omega` left `rank a < rank b`
unproved. Using this approach would also require proving the connection from unpacking
to bit order for each format.

Instead, [Floats.lean](../../proofs/Selvage/Program/Floats.lean) proves that the comparison in
Lean's [unpacked model](https://github.com/leanprover/lean4/blob/v4.37.1/src/Init/Data/Float/Model/Unpacked/Operations/Compare.lean)
agrees with a lexicographic comparison after excluding NaN. This lets both formats use the
same transitivity proof. In [ConformanceFloatExamples.lean](../../proofs/Selvage/Program/ConformanceFloatExamples.lean)
two applications of `total` prove the remaining branch of the clamp in each format.
The NaN counterexample is checked there too.

On the Linux development machine a first `lake build Selvage.Program.ConformanceFloatExamples` took
1.07 s elapsed. Lake reported 619 ms for the order lemmas and 333 ms for their self-tests.
These are the times for the two added modules. A full parallel build can overlap them
with unrelated modules.

## CIL comparisons against .NET 11.0.0

For #351, `Floats.comparisonResult` maps a decoded comparison to its result on two
unpacked operands of the same format. For example, `clt.un` succeeds if the left
operand is smaller **or** either operand is NaN. It therefore negates the reversed
weak comparison. The lemmas `not_le` and `not_lt` prove both complement rules with
the unordered case included. The equality instruction uses `beq`, so the two
zeros compare equal and a NaN never compares equal to itself.

`ProgramModelTests.FloatingPointComparisonsAgreeWithTheRuntime` emits each of the
five comparison instructions and the short and long forms of ten conditional
branches. It reads the emitted opcode and operand bytes back from the method body,
decodes them in Lean and compares the decision with running that method on .NET.
On Linux x64, all 7,200 decisions agreed (12 × 12 inputs per instruction in each
of two formats). The inputs include two NaN encodings, both zeros, both infinities,
positive and negative minimum subnormals, ±1 and the finite extremes. The test also
compares NaN classification and the bits after negation for every non-NaN input.

## Reading constants from CIL

The C# and Lean program decoders read `ldc.r4` (0x22) and `ldc.r8` (0x23)
as four and eight little-endian bytes respectively. Lean stores the bits in
`UInt32` and `UInt64`. The C# instruction record uses a `long`, zero-extending
the shorter operand and retaining all bits of the longer one. Neither decoder
converts through a host floating-point value.

`FloatingPointComparisonsAgreeWithTheRuntime` also emits one constant load
and a return per input. The test checks the actual IL against both decoders,
including the next offset and the NaN payload before unpacking.
`FloatingLiteralsKeepWidthAndBits` checks every truncated length. The
extractor enables these loads for the floating-point program profile.

## Concrete stack execution

The C# and Lean path checkers track two distinct floating stack types.
The Lean interpreter loads the raw bits, flips the sign bit for `neg` and
unpacks both operands at their original width for a comparison. The top
operand is the right one. A comparison pushes an int32 flag or selects
the next instruction. Arithmetic, conversions, bitwise operations and
comparisons between different stack types remain outside this subset.

The runtime comparison test also replaces the two argument loads with
the corresponding literal loads. It keeps the emitted comparison, branch
displacement and return sequence. For each pair, `FloatExamples.stackFlag`
loads the tiny method, checks every reachable path and runs it. Its return
value must agree with the isolated comparison and the original .NET method.
The test exercises constants on the stack. It does not cover floating-point
method signatures, fields or locals.

## Parameters, results, locals and instance fields

The program extractor can opt into `Single` and `Double` for concrete runs.
The default used by verification keeps rejecting floating-point loads.
Each width has a separate slot type and a positive zero of that width for
initialization. An integer with the same number of bits cannot occupy the slot.
A store cannot change precision. The kernel checks that a negative zero and a
NaN encoding survive stores to a local and an argument. Array operations stay
outside this extension.

`FloatingSlotsAgreeWithCompiledMethods` compiles two clamps and two methods
that negate their argument and pass it through an instance field. It compares
the complete extracted bodies in Lean with the .NET methods in Debug and
Release, checking all non-NaN result bits and classifying NaNs without
requiring their payload to survive runtime execution. This exercises the
control flow selected by the compiler, including locals in Debug builds.

## Proving a path with variable bounds

The `sel_float` tactic unfolds `comparisonResult` and the comparisons of both
formats. It asks Lean's `grind` to reason about the unpacked operands with five
local rules. Equality means that both weak inequalities hold. Strict order
requires the forward weak inequality and excludes the reverse one. A weak
inequality rules out NaN for both operands and is transitive. For a pair of
operands at least one of the two weak inequalities holds or one operand is NaN.
These facts allow equal zeros with different sign bits.

The examples in `ConformanceFloatExamples.lean` use the decisions of `bge.un` and `ble.un`
to select a result for each precision. For arbitrary bounds satisfying
`lo.le hi` and an input satisfying `x.isNaN = false`, the tactic proves both
bounds on the result, including the branches that select an endpoint.
A separate proof shows that NaN takes both branches and violates the lower
bound. These examples supply the decoded instructions directly. They do
not establish which instructions a C# method contains or how it manipulates
the evaluation stack.

## Proving the extracted clamps

For each compiled clamp in `FloatingSlotsAgreeWithCompiledMethods`, Lean
checks that the image loads, its paths are valid and entry succeeds. For
every non-NaN input bit pattern and every initial world, the method returns
a value of the declared width between zero and one inclusive and leaves the
world unchanged. A second theorem runs the same body with a quiet NaN and
shows that the result is NaN and fails the lower bound.

`sel_float_run` uses `Returns.of_reaches` to follow the actual steps of the
frame. When a symbolic comparison blocks reduction, it splits the branch
or the intermediate flag stored by the Debug build. At return, `sel_float`
proves the bounds from each path's comparisons. The test also proves `Contract.Obligation` for the
extracted image. This checks the signature and the precondition and
postcondition under the standard contract semantics for all admissible
arguments and worlds. The test binds the `[Verify]` methods and their
`Spec.Requires` and `Spec.Ensures` calls from the same Roslyn compilation
that emits the assembly. It passes the resulting rule to
`LeanEmitter.ProgramContract` and supplies the endpoint bits independently
in the bounds proof.

## Generating the proof

For a static scalar rule whose arguments are all `float` or `double`,
`LeanEmitter.ProgramHull` selects `sel_float_program` on the ordinary
program path. Exception, loop and exhaustive case proofs keep their
existing tactics. The new tactic checks decoding, validity and the
signature, opens the typed argument list and follows the program with
`sel_float_run`. The kernel checks the NaN classification of each closed
operand used by the order tactic. The proof script contains no method
names or predetermined bounds.

The end-to-end test checks the generated files for both widths and
build configurations. Removing the precondition leaves an unproved
obligation. The separate concrete NaN proof identifies why. A kernel
example in `ConformanceFloatExamples.lean` checks the minimum of two variable inputs.

## Source binding

The test opts into floating-point binding. For a bound static scalar rule
with a floating-point parameter or result, the CLI proof planner enables
floating-point extraction and checks the width of every slot against the
compiled signature. It writes the first input admitted by the precondition
as unsigned IEEE bits in the corresponding Lean slots. Lean checks this
witness independently of the proof about all inputs. If the search finds
no admitted input, the file has no satisfiability theorem.

The binder reads the converted constants from Roslyn, preserving their
width and the sign of zero. It recognizes the static `IsNaN` method on
`System.Single` and `System.Double` by symbol. Comparisons including
equality operate on values, and field observations distinguish the value
before the call from the one afterwards. Arithmetic on variables and
conversions between widths remain unsupported.

## Contract expressions

`Ty.single` and `Ty.double` use distinct unsigned bit patterns in `Val`.
Observations and the method result retain the bits from their program
slots. A mismatched width fails to bind. Negation flips the sign bit,
`isNaN` uses the model at the declared width and all six comparisons use
the unpacked IEEE order. In particular `>=` reverses the arguments of
`<=`. Mixed widths and floating-point arithmetic yield `illTyped`.

The integer-only CIL model rejects both types in signatures. The integer
range and refinement tactics also exclude floating-point slots from
their enumeration and symbolic comparisons. The proof of the compiled
clamps uses the program model and the order lemmas above.

## Contract probes

The internal evaluator compares IEEE encodings at the declared width. Above infinity
the magnitude denotes a NaN. For the other values, reflecting the negative magnitudes
around zero gives the comparison order and makes the two zeros equal. Negation
toggles the sign bit. The probe protocol uses invariant round-trip text and retains
negative zero. All NaNs travel as `NaN`. The available operations cannot observe a
payload.

`FloatingRelationsAgreeWithRuntime` checks all six relations for 12 encodings per
width, including both signs of zero, the least subnormal, the greatest finite
number, infinity and two NaNs. `FloatingClampLeaksOnlyNaN` supplies the contract
directly and invokes both compiled overloads through the probe entry point. The
unguarded rule fails on NaN. Excluding NaN leaves no counterexample in the sample.
A successful probe gives no proof.

The CLI and editor enable this binding for attributed methods. See [ADR-45](../adr/ADR-45-floating-comparisons.md) for the supported scope.
