# Selvage 1.1.2 — Release notes

## Check your project before upgrading

- **A green build can become red although neither the code nor the DLL changed.** A `[Verify]` method that calls a method of the same assembly now has to satisfy the `Spec.Requires` (or `Spec.State`) of that method at the call, also through helper methods without `[Verify]` ([#293](https://github.com/simon-ai-labs/selvage/issues/293), [ADR-46](adr/ADR-46-call-preconditions.md)). A violation is `SEL2003` with an input, an unproven call is `SEL3003`. There are two ways to fix such a build:
  1. add the missing condition to the `Spec.Requires` of the caller, or
  2. guard the call with an `if`, so that only admitted arguments reach it.

  Do not weaken the precondition of the called method to silence the message. In a method with a loop such a call stays open unless Selvage can run all admitted inputs one by one. Callers without `[Verify]` and callers in other assemblies are not checked.
- **A changed Lake configuration is refused.** If the build configuration of the Lean package differs from the ones Selvage writes, the run stops with `SEL4029` ([#281](https://github.com/simon-ai-labs/selvage/issues/281)). Up to `1.1.1` such a file could replace the proof library or switch off the kernel without a message. Move the changed file away and run `selvage init` as the message says, then prove the project again: results made with such a file do not count.
- **A framework that is not verified gives a warning.** A project that builds other frameworks next to `net11.0` gets `SEL1102` for each of them ([#158](https://github.com/simon-ai-labs/selvage/issues/158)).
- **The search for counterexamples has a memory limit** of 256 MiB of managed memory for each process ([#294](https://github.com/simon-ai-labs/selvage/issues/294)). Running out of memory no longer refutes a rule.

## What can be proven now

- Calls of `Math.Min`, `Math.Max`, `Math.Clamp` and `ArgumentNullException.ThrowIfNull` ([ADR-44](adr/ADR-44-integer-math-and-null-guard.md)).
- Comparisons of `float` and `double` in static methods ([ADR-45](adr/ADR-45-floating-comparisons.md)).
- `decimal`: constants, comparisons, `+`, `-` and conversions from `int` and `long`, with the rounding and the overflow of .NET ([#350](https://github.com/simon-ai-labs/selvage/issues/350), [ADR-48](adr/ADR-48-decimal-values.md)).

## What a result says now

- Each proven rule says whether it holds although other threads write during the call: `needsA14` in `result.json`, "Other threads" in `report.md`. `false` is a theorem that Lean checked. A second read of a field that stands in the way is named at its line with the information `SEL5003` ([#352](https://github.com/simon-ai-labs/selvage/issues/352), [ADR-47](adr/ADR-47-other-threads.md)).

The proof library changed. The toolchain lock and the allowed axioms are unchanged. All proofs are made again on the first build; commit the new `selvage.proofs.json`. See the [status report](status.md) for what was run.
