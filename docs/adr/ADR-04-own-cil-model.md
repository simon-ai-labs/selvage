# ADR-04 - Own CIL model in Lean instead of LeanCIL

**Status:** accepted and implemented. The acceptance run in step 8 passed natively on Windows with the
real prover on 2026-12-21; in the Linux image the job `proofs` runs it for every pull request. It replaces [ADR-02](ADR-02-cil-binding.md).

## Context

Selvage proves a rule about the compiled method. Up to now LeanCIL (NethermindEth, pinned
revision `c0e6d185…`) supplies three things for this: the extractor that reads the method out of
the DLL, the Lean model of what the CIL instructions mean, and the symbolic execution the
generated proofs run on. Consequences of that:

- The meaning of every proof rests on a third-party development state without a stable version
  ([soundness.md](../soundness.md)).
- Only `net11.0` Release assemblies are accepted, because that is what LeanCIL accepts (ADR-02).
- The first verification on a machine builds the LeanCIL library once: 10 to 40 minutes and
  about 1.2 GB.
- Selvage uses a small part of LeanCIL. A survey of every `[Verify]` method in the samples,
  including the deliberately broken variants, found 30 distinct opcodes, no locals, no
  exception handling and no calls (measured with `System.Reflection.Metadata` on the Release
  builds of `samples/`, December 2026).

## Decision

Selvage drops LeanCIL. The toolchain uses only .NET and Lean 4 (`v4.37.1`); everything in
between is Selvage's own code:

1. **Extractor (C#).** `System.Reflection.Metadata` reads the assembly as data; it is not
   loaded or executed. The extractor locates the method by its signature and writes the raw
   method body, header and IL bytes, unchanged into `Extracted.lean` as `def body : List Nat`,
   together with the SHA-256 of the DLL.
2. **Decoder (Lean).** `Selvage.Cil.decode : List Nat → Option Method` reads the tiny and fat
   method headers (ECMA-335 II.25.4) and the instructions of the profile. It returns `none` for
   anything outside the profile: extra sections (exception handlers), a local signature, a code
   size that does not match, an unknown opcode, a branch before the start of the method.
   The C# extractor also emits the decoded method, but it is not trusted: the generated file
   contains `theorem decoded : decode body = some method`, and the Lean kernel checks it.
3. **Semantics (Lean).** `Selvage.Cil.run` executes a decoded method on an evaluation stack of
   32- and 64-bit values, following ECMA-335 Partition III for the instructions of the profile.
   A jump to an offset that starts no instruction ends in `stuck` as well.
   A checked overflow ends in `threw`; a stack deeper than `maxStack`, mixed operand types, a
   `ret` with anything but exactly one value on the stack, or a jump outside the method end in
   `stuck`. Execution is bounded by fuel; a proof has to show a run that returns.
4. **Obligation.** A rule is proven when Lean accepts
   `contract.Obligation Extracted.body`: the body decodes, and for all arguments that have the
   parameter types and satisfy `requires`, the method returns a value of the result type that
   satisfies `ensures`. The statement names the bytes, not the C# source text.
5. **Proof automation (Lean, in the reviewed library).** Symbolic paths run with `sel_run`, a
   simp-based step tactic over `run`; concrete cases (bool parameters, state transitions) are
   decided by `checkAt`, an executable check whose soundness lemma `checkAt_sound` is proven in
   the library. The generated proofs stay free of `sorry`, `native_decide` and new axioms; the
   allowed axioms are unchanged (`propext`, `Quot.sound`, `Classical.choice`).
6. **Prover run.** Selvage runs Lean itself on a generated check file (up to 1.1.1 through `lake env lean`; since then Lake is asked
   once per run for `LEAN` and `LEAN_PATH`, and that Lean is started directly, never one from the search path) and
   reads the result from Lean's own output: errors, the axioms printed by `#print axioms`, and a
   type ascription that makes Lean confirm the exact statement. The original output is stored
   with its hash, as before (ADR-03). For a rule any error in this output is a failure. The questions that decide
   no rule (the hint SEL5001 and the comparison of two contracts for SEL4004) are read in spite of an error, because
   several of them share a file. There Lean also has to say that its kernel holds the theorem: after an error that ends
   more than the proof, such as used-up heartbeats, `#check` still prints the statement, and `#print axioms` says that
   there are no axioms, because it finds no theorem.

## Profile of the model

Exactly the instructions the samples use: `ldarg.0`–`ldarg.3`, `ldarg.s`, `ldc.i4.m1`–`ldc.i4.8`,
`ldc.i4.s`, `ldc.i4`, `ldc.i8`, `conv.i8`, `add`, `sub`, `mul`, `add.ovf`, `sub.ovf`, `mul.ovf`,
`and`, `or`, `xor`, `ceq`, `cgt`, `clt`, `nop`, `dup`, `pop`, `ret`, `br`, `brfalse`, `brtrue`
and the signed compare-and-branch forms (`beq`, `bne.un`, `bge`, `bgt`, `ble`, `blt`), short and
long. Operands are `int32` and `int64`; `bool` is an `int32` that is 0 or 1. Everything else
is outside the profile and ends as an open result, never as a proof.

**Extended by [ADR-08](ADR-08-valid-paths.md):** the obligation also asks that every path of the method is valid code.

**Sources of the model.** ECMA-335, Partition II and III, together with the
[addendum](https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/docs/design/specs/Ecma-335-Augments.md)
in which the .NET runtime maintains corrections to it. For the model three of its sections matter: backward branch constraints
(what the stack may hold after an unconditional branch), module initializers (code that runs before the method) and
unsigned conversion with overflow detection. Where the two differ, the addendum describes what the runtime does. That a `bool` is 0
or 1 is a convention of the C# compiler, not of ECMA-335
([Boolean Representation](https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/docs/compilers/Boolean%20Representation.md)).

## Trust base after the change

1. Lean 4 `v4.37.1`, its kernel and the three allowed axioms (unchanged).
2. The CIL model in `proofs/Selvage/Cil/`: that decoder and semantics say what ECMA-335 says for
   the profile. This replaces "LeanCIL models CIL correctly". It is Selvage's own code and is
   reviewed by nobody else.
3. The extractor: that the bytes in `Extracted.lean` are the body of the method with that
   signature in the DLL with that hash.
4. The .NET runtime executes the instructions as ECMA-335 describes them (unchanged, A3).
5. Callers pass `bool` arguments as 0 or 1. CIL allows any non-zero byte as `true`; a call with
   another value is not covered by the proof.

## Consequences

- **Gained.** No third-party code between C# and Lean; no 1.2 GB library build; the lock pins
  Lean and the .NET SDK only. The framework restriction of ADR-02 comes from LeanCIL and falls
  away; whether `net10.0` is then accepted is decided in its own step, not as a side effect.
- **Lost.** LeanCIL's wider coverage (locals, loops, calls, objects) and the fact that a second
  team stands behind the model. Every method outside the profile stays open.
- **Risk.** A mistake in the model makes proofs wrong without a test noticing it. Countermeasures:
  the model is small and names the part of ECMA-335 it follows; the opcode table is tested against
  `System.Reflection.Emit.OpCodes`; runtime cross-checks (business examples, counterexample
  search) keep refuting broken variants on the real runtime; and the acceptance run requires every
  sample to be proven and every broken variant to be refuted, as before.
- This is a change to the proof library and the pinned toolchain; it requires the full
  acceptance run (AGENTS.md, section 3).

## Migration steps

Each step leaves the build and the unit tests green.

1. **Lean model.** `proofs/Selvage/Cil/` with `Semantics`, `Decode`, `Run` (step tactics) and
   `Check` (`checkAt` with its soundness lemma), with self-tests on real method bodies. It is
   added next to the existing library and imports only Lean core.
2. **Extractor.** Reading the method body with `System.Reflection.Metadata`, emitting
   `Extracted.lean`; unit tests on compiled test assemblies, and a test that compares the
   decoder's opcode table with `System.Reflection.Emit.OpCodes`.
3. **Obligation and proof generation.** `Binding.lean` states the obligation over the bytes;
   `LeanEmitter` and `AutoProof` emit proofs for the new model, all three strategies
   (`paths`, `bool-cases`, `transition-cases`). `paths` was later replaced by `program` ([ADR-05](ADR-05-objects-enums-lambdas.md)).
4. **Prover run.** A Lean runner in the backend project replaces `LeanCilClient`: check file,
   process start, decoding of Lean's output into the stored report, failure kinds as before.
5. **Pipeline and evidence.** `VerifyPipeline` and `ProofWorkspace` without LeanCIL; the lock
   (`selvage.toolchain-lock/2`) without the `leanCil` entry; the tool identity names the Lean
   toolchain only, because the hash of the proof tree already in the evidence covers the model; `doctor` checks Lean and the SDK only.
6. **Removal.** The project `Selvage.Backend.LeanCil` becomes `Selvage.Backend.Lean`; LeanCIL leaves
   `install.ps1`, the Dockerfiles, CI and the acceptance scripts.
7. **Documentation.** Trust base, assumptions, claims, status, README, diagnostics; ADR-02 is
   marked as replaced.
8. **Acceptance.** Unit tests, coverage floors, end-to-end tests and the acceptance runs of all
   samples with the real prover: every sample method proven, every broken variant refuted, every
   tampering case rejected.

## Decided during the migration

- **Diagnostics.** `SEL1101` keeps its code and meaning (the method is outside the CIL model); its
  text now names the reason, for example the opcode and its offset. `SEL4001`, `SEL4009` and
  `SEL4010` keep their meaning and no longer refer to LeanCIL.
- **Formats.** `selvage.evidence/2` and `selvage.result/3`: the binding facts of LeanCIL are gone,
  and `kernelReplayed` became `kernelChecked`. LeanCIL replayed the finished proof through the
  kernel in a second pass; now the kernel checks it once, when Lean checks the proof file.
  Later, `selvage.evidence/3` added the .NET SDK ([ADR-03](ADR-03-release.md)), and `selvage.evidence/4` with
  `selvage.result/4` the run a kept proof comes from ([ADR-09](ADR-09-reuse-of-proofs.md)),
  version 5 of both the answer of a second kernel ([ADR-11](ADR-11-second-kernel.md)), and version 6 of both the DLL a kept proof was made for
  ([ADR-19](ADR-19-reuse-per-method.md)).
- **Place of the proof file.** Lean checks `hull.lean` in the output directory of the run. The proof package
  is shared by simultaneous builds; a file there could be overwritten between writing and checking.
  Lean gets the full path of the file, because it runs in the package, and the package may be a link: a path
  relative to it would then start at the target of the link and could end at the proof file of another project.
- **Statement.** The comparison requires the printed type of the theorem to be exactly the
  obligation of this rule about the body extracted for this rule, not only a matching name.
- **No proof cache.** Every run checks every proof afresh; the option `--fresh` is gone. Since
  [ADR-09](ADR-09-reuse-of-proofs.md) a run can keep an earlier proof if it is asked to.
- **Step tactic.** Each step looks the instruction up before it unfolds its meaning, and simplifies
  that step only. Simplifying the rest of the run along with it made the kernel check grow
  exponentially with the number of instructions; seven of the ten methods in `samples/Examples` stayed open because of it.
