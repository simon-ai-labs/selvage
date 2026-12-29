# Floating-point comparisons for the program model

Decision input for the ADR of [#351](https://github.com/simon-ai-labs/selvage/issues/351), from
[#361](https://github.com/simon-ai-labs/selvage/issues/361). The library proves these facts. The
frontend and the program model do not yet accept floating-point methods.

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
same transitivity proof. In [FloatExamples.lean](../../proofs/Selvage/Program/FloatExamples.lean)
two applications of `total` prove the remaining branch of the clamp in each format.
The NaN counterexample is checked there too.

On the Linux development machine a first `lake build Selvage.Program.FloatExamples` took
1.07 s elapsed. Lake reported 619 ms for the order lemmas and 333 ms for their self-tests.
These are the times for the two added modules. A full parallel build can overlap them
with unrelated modules.
