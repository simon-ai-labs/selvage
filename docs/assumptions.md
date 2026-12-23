# Environment assumptions (LS-42)

The proof covers one method, with the methods of the same assembly it calls. Everything around it is an assumption. This list names every assumption,
its scope and how it is safeguarded.

| No. | Assumption | Safeguarded by | If it does not hold |
|---|---|---|---|
| A1 | The Lean kernel and the three permitted axioms are correct | not checked; state pinned | all evidence is void |
| A2 | The CIL model in `proofs/Selvage/Cil/` says what ECMA-335 says for its instructions, and the extractor reads the body of the named method | not proven; opcode table, 1732 executed cases and 1280 runs of whole programs compared with the .NET runtime, laws and self-tests in Lean, tests of the extractor | CIL evidence is void |
| A3 | The .NET runtime executes the instructions as ECMA-335 describes them | runtime cross-checks (business examples, `tests/Filing`) as a sample; the search and the conformance cases run the same inputs with unoptimised and with optimised code (SEL4026); a DLL with native code, which the runtime runs instead of the instructions, is refused (SEL4025) | behaviour can differ |
| A4 | The shipped DLL is byte-identical to the verified one | `selvage check --delivered` (SEL4002) | release is refused |
| A5 | Callers of `Invoice.Amounts` satisfy the preconditions (no negative amounts, no overflow for I03) | not checked; task of the adapter | the rule says nothing for this call |
| A6 | Callers of `Filing.Core.Decide` encode state and event correctly and check the error value -1 | `samples/Filing/Selvage.Filing` (tested, not proven), round-trip theorems in `proofs/Filing/Encoding.lean` for the Lean side | a wrong state is decided |
| A7 | "Who is B", "which tenant" and "which revision is current" are determined correctly outside the core | not implemented | F02 and F03 hold only for the values passed in |
| A8 | The state change and the output of the send intent are stored atomically; retries do not create a second entry | not implemented (see below) | duplicate output possible despite a proven core |
| A9 | The rules at the methods say what the business means | business release by a human, open | the wrong thing is proven |
| A10 | Nobody weakens code and rule together | review of every change to `Spec.Requires`, `Spec.Ensures`, `Spec.State`, `Spec.Step`; `selvage.required.json` blocks a contract other than the approved one (SEL4004), but lies in the same project ([ADR-01](adr/ADR-01-contract-language.md)) | a wrong rule is proven |
| A13 | The program model in `proofs/Selvage/Program/` says what ECMA-335 says about objects, arrays, calls and delegates, and the tables in the proof file say what the metadata of the DLL says ([ADR-05](adr/ADR-05-objects-enums-lambdas.md)) | not proven; the same methods run in the model and on the .NET runtime (`ProgramModelTests`), self-tests in Lean, unit tests of the extractor | evidence about objects is void |
| A14 | During the call nothing else changes the objects: no other thread, no reflection, no finalizer. `readonly`, `init` and records do not prevent it | not checked | the rule says nothing for this call |
| A15 | An instance method is called with an object, not with `null` | not checked; C# calls it with `callvirt`, which throws for `null` | the rule says nothing for this call |
| A16 | The frontend finds every stored field of the classes that `Spec.SameValues` compares ([structural comparison](structural-comparison.md)) | The CLI independently matches all declared layouts against DLL instance fields before proving or reusing evidence. The kernel still trusts this correspondence and the translation of each field into an expression. Tests cover private and compiler-generated storage and layout changes | two objects that differ in a missed field count as equal |
| A17 | An array or list parameter has fewer than 2^31 entries, and all of them have its type of entry ([ADR-10](adr/ADR-10-arrays-and-loops.md)) | not checked by Lean; guaranteed by the runtime (`Array.MaxLength`, checks when an array is written), and only arrays of `int`, `long`, enums over them and sealed classes are accepted | the rule says nothing for this call |
| A19 | `List<T>.Count`, its indexer, `EqualityComparer<T>.Create` `Enumerable.SequenceEqual` and the [finite reverse traversal](adr/ADR-13-finite-traversal.md) do what their sources in .NET 11.0.0 say ([ADR-12](adr/ADR-12-lists-comparers-any-order.md)), and an object passed as `List<T>` is not of a derived class that implements the interfaces of the list anew | The extractor checks assembly identities and signatures. Verification and release bind the verifier's CoreLib and LINQ file hashes. The mapping to .NET semantics is tested in `ProgramModelTests` and remains trusted. Deployment must preserve those semantics | a proof about such a call or list is void |
| A12 | The DLL handed over with `--assembly` or `--delivered` was built with the .NET SDK its project is read with | checked where the portable PDB of the DLL is present: compiler version, C# version, `checked`, preprocessor symbols and the checksum of every C# file with code (SEL4027). Without a PDB, or if that SDK is not installed where the check runs, not checkable from the DLL; the build records its own SDK, and the proof is about the bytes | the recorded SDK version is wrong, the proof is not |
| A11 | Callers pass `bool` arguments as 0 or 1 | not checked; the C# compiler writes only these two values and assumes them ([Boolean Representation](https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/docs/compilers/Boolean%20Representation.md) in Roslyn); ECMA-335 admits any nonzero value, which `unsafe` code or another language can pass | the rule says nothing for this call |
| A18 | The runtime executes the method bodies of the verified DLL and nobody replaces them in the running process. Three mechanisms do so without changing the file: a startup hook (`DOTNET_STARTUP_HOOKS`) runs foreign code before `Main` ([host-startup-hook.md](https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/docs/design/features/host-startup-hook.md)), a profiler can replace bodies (ReJIT), and Hot Reload replaces them | not checked; the environment and the permissions of the process decide it. A4 compares the file only | the proof is about code that does not run |

## Not implemented: adapter with database (LS-41, LS-43, LS-44)

For stage G09 the implementation plan provides for a transactional sample adapter with an outbox and
failure tests. At the client's request this was not built: Selvage is a
verification tool and needs no database itself. Assumptions A7 and A8 are therefore only
described, not tested. The core proof implies no delivery guarantee and no statement about
concurrency.
