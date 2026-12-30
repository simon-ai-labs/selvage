# ADR-45. Floating-point comparisons

Accepted for 1.1.2. Extends [ADR-05](ADR-05-objects-enums-lambdas.md).

A clamp that returns the input when neither comparison succeeds also returns NaN.
Treating a failed comparison as its reverse would prove false bounds.

## Decision

Use Lean's `Float32.Model` and `Float.Model` for binary32 and binary64.
The program model keeps the width and bits of constants, parameters, locals,
fields and results. Decode comparison branches with their ordered or unordered
meaning. Both zeros compare equal. NaN compares unequal to every value, including
itself, and satisfies none of the four order relations. Unary minus changes the
sign. The contract uses the same comparisons and recognizes the static
`float.IsNaN` and `double.IsNaN` methods.

The automatic order proof targets ordinary static scalar methods with one or
more inputs, all of type `float` or `double`. Each comparison has operands of
the same width. Code may store a value in a field. This does not give a general
proof strategy for rules about object graphs. Binary floating-point arithmetic,
conversions between widths, rounding-error bounds and transcendental functions
are outside this decision.

For example, consider this method.

```csharp
[Verify]
public static double Clamp(double x)
{
    Spec.Requires(!double.IsNaN(x));
    Spec.Ensures((double r) => r >= 0 && r <= 1);
    if (x < 0) return 0;
    if (x > 1) return 1;
    return x;
}
```

With the guard, the proof includes both infinities. Without it, the probe
executes the compiled method on NaN and reports the result as a counterexample.
The probe samples both zeros, both infinities and subnormals. It reports NaN
by classification and makes no guarantee about its payload.

## Precision and NaN

ECMA-335 I.12.1.3 permits an internal floating-point type with extra precision.
Step 1 has no operation that needs a rounded intermediate. For the pinned
.NET 11.0.0 runtime, the [x64 JIT](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/coreclr/jit/codegenxarch.cpp#L6372-L6375)
selects `ucomiss` or `ucomisd` by operand type. The [arm64 JIT](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/coreclr/jit/codegenarm64.cpp#L4603-L4627)
uses `fcmp` at the operand width. Negation flips the sign on
[x64](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/coreclr/jit/codegenxarch.cpp#L7335-L7342)
and uses [arm64 fneg](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/coreclr/jit/codegenarm64.cpp#L4134).
These source paths support the assumption for comparisons. Arithmetic would need a
separate decision about rounding and optimization. The runtime must retain its
normal floating-point environment, including gradual underflow.

Lean classifies all NaN encodings alike. Operations that expose the payload,
such as `BitConverter.DoubleToInt64Bits`, are outside the profile. For unordered
operands `clt` is false and `clt.un` is true. The same distinction applies to
`blt` and `blt.un`. A failed ordered comparison alone cannot establish the
reverse weak inequality.

## Trust and checks

[Assumption A39](../assumptions.md) concerns the target runtime, including
preservation of subnormals. The model requires no new axiom. Lean checks the
generated proof and separately checks a concrete input for the precondition.
`FloatingSlotsAgreeWithCompiledMethods` compares the model with the pinned
runtime in Debug and Release. `FloatingClampNeedsTheNaNGuard` exercises both
versions through the CLI for both widths. See the [proof notes](../research/float-order.md).
