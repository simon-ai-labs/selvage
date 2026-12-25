# Diagnostics

Every diagnostic blocks the build, except the warning SEL1102 and the information SEL5001 and SEL5002. There is no switch that lets open proofs pass.

## Contract (analyzer in the editor and in the build)

| Code | Meaning |
|---|---|
| SEL1001 | Unsupported construct or unsupported type in the contract. For [Spec.SameValues](structural-comparison.md) this includes open classes, recursion, unsupported fields, expansion beyond 128 fields, arrays or lists that are not parameters, and a second pair of them. `Spec.SameValuesInAnyOrder` needs two such arrays or lists |
| SEL1002 | Disallowed call in the contract: every method, and every property except one that only returns a field of the same type. `ReferenceEquals`, `Spec.Old` and `Spec.SameValues` are allowed, and `Zero`, `One`, `IsZero` and `IsOne` of `BigInteger` ([ADR-36](adr/ADR-36-biginteger-values.md)) |
| SEL1003 | It is not proven that an input satisfies the precondition, usually because the `Spec.Requires` contradict each other. The proof file names such an input and Lean checks it; which one comes from the search, so an input that the search does not find is missing here too |
| SEL1004 | Access to data outside the contract: static fields, also `static readonly` ones, and captured variables. Instance fields are read from a parameter, `this` or the result |
| SEL1005 | Incomplete rule (for example `[Verify]` without `Spec.Ensures` and `Spec.Throws`), or `Spec.Old` where there is no value before the call: outside `Spec.Ensures`. Also reported for a direct call to `Spec.SameValues` outside a clause, for `Spec.Throws` in a `[Transition]`, and at a loop: when one loop of the method has `Spec.Invariant` or `Spec.Decreases`, every loop needs exactly one `Spec.Decreases`, and none may stand inside another one |
| SEL1006 | Unsupported conversion in the contract, also a `Spec.Ensures` whose lambda parameter has another type than the return value |
| SEL1007 | Invalid rule ID |
| SEL1008 | Duplicate rule ID |
| SEL1009 | Target method outside the profile: `[Verify]` on an operator, a finalizer, the accessor of an event, a local function or a lambda, a generic method, an instance member of a struct or an interface (in a struct no lambda can read `this`, CS1673; a static method or getter can carry a rule), any member of a `ref struct`, of a generic type or of an extension block, more than five parameters, a static method without parameters (a static getter is allowed), a static method on values that is not visible within the assembly, or a parameter or result of another type than `bool`, an integer type from `sbyte` to `ulong`, an enum (not one of .NET itself), a `Nullable<T>` of one of these, `BigInteger`, `string` and a class or struct of the assembly; a parameter may also be an array or a `List<T>` of `int`, `long`, an enum over them or a sealed class of the assembly |
| SEL1010 | Overloaded operator in the contract, except those of `BigInteger` in [ADR-36](adr/ADR-36-biginteger-values.md) |
| SEL1011 | `dynamic` in the contract |
| SEL1012 | A `Spec` call is not a statement of its own at the start of the method body (in a branch, loop, lambda or local function, or after the first other statement). Only constants and local functions may stand between the clauses. `Spec.Invariant` and `Spec.Decreases` belong at the start of the body of a `for`, `while` or `do` loop of the method itself and are reported anywhere else |
| SEL1013 | A `Spec` call in a member without `[Verify]`; without the attribute nothing is proven |
| SEL1014 | The initial state of a `[Transition]` does not satisfy `Spec.State`. The proof would say nothing about the state in which every sequence starts |
| SEL1015 | `Spec.Step` leads from a valid state, with an action that `Spec.Requires` admits, to a state below `StateCount` that `Spec.State` excludes. A value that is no state number, such as an error value or an encoded result, is not reported |
| SEL1016 | `Spec.Throws` names an exception that the model does not tell apart. It has to be exactly one of `ArgumentException`, `ArgumentNullException`, `ArgumentOutOfRangeException`, `ArithmeticException`, `DivideByZeroException`, `FormatException`, `IndexOutOfRangeException`, `InvalidOperationException`, `NotImplementedException`, `NotSupportedException`, `NullReferenceException` and `OverflowException` of the namespace `System`; a base class such as `Exception` says nothing about the type |
| SEL1101 | A structural owner or its complete instance field layout differs from the DLL, a LINQ producer is outside the supported [finite traversal](adr/ADR-13-finite-traversal.md), or the method or one it calls is outside the CIL model, with its name and the reason: a call into another assembly, a struct other than `Nullable<T>`, `BigInteger` and those of the assembly ([ADR-23](adr/ADR-23-structs.md)), a member of `BigInteger` that [ADR-36](adr/ADR-36-biginteger-values.md) does not describe, a struct that is changed in place or stands in a field, the address of a variable for anything but reading a struct or calling its methods, a string for anything but the comparisons of [ADR-21](adr/ADR-21-strings-by-content.md) and the length and characters of [ADR-28](adr/ADR-28-length-and-characters.md), a character at an index that is no constant from 0 to 255, two different strings with the same number in the model, a static field other than a `static readonly` one with a constant or a new object, or an initializer of its type that may throw or run other code, with its offset ([ADR-30](adr/ADR-30-objects-in-static-fields.md)), a virtual call or delegate whose target is not known, an exception filter (`when`) that uses more than the type of the exception, parameters and local variables, stores to a variable that is read elsewhere, reads one that a `finally` inside of the `try` changes, or asks for an interface or a type of another assembly ([ADR-37](adr/ADR-37-exception-filters.md)), a jump into or out of a protected region, a `catch` for a generic type or for something that is no type of the assembly, an explicit implementation of `IDisposable.Dispose` ([ADR-26](adr/ADR-26-protected-regions.md)), `Monitor` otherwise than `lock` uses it ([ADR-27](adr/ADR-27-lock.md)), an opcode with its offset, a path that is not valid code with its offset (the runtime refuses such a method as a whole; compilers rarely write one), the use of a member the method has no access to, or of an abstract method or class as if it were not (compilers do not write these), a static constructor or module initializer that runs before the method, a method for which the runtime does more than its IL says, for example takes the lock of `MethodImplOptions.Synchronized`, or an enum of another assembly whose DLL has other members than the one the contract was compiled with |
| SEL1102 | Warning of the build: the project builds only a framework for which there is no evidence, so its rules are unverified |

A name in a clause means what it means at that place in the source. A constant (`const`, enum member,
`nameof`) of any type and visibility stands for its value, as long as the expression around it is a `bool`, `int`,
`long` or enum value. An enum that is `private` or `file` local cannot be converted to in a clause (SEL1001). A clause that
does not compile, for example because of an unknown name, is blocked by the error of the C# compiler (`CS...`); no
second diagnostic is added.

## Verification result

| Code | Status | Meaning |
|---|---|---|
| SEL2001 | Refuted | Counterexample. The diagnostic is placed at the reached `return` line and names the inputs by parameter name, the actual value or the exception the DLL throws, for a rule about objects also the fields it names after the call, the expected value where it is unambiguous, the violated postcondition with its location, or the clause whose own `checked` arithmetic overflows for this input, and, for `[Transition]`, the shortest event sequence from the initial state. The input comes from the catalog, from the search or, where a proof about numbers stayed open, from the SAT solver of Lean; in every case the DLL was run with it |
| SEL2002 | Refuted | A recorded business example returns a different value on the DLL |
| SEL3001 | Unknown | Proof open: the automation does not cover the method and the search found no counterexample, Lean does not accept the generated proof, or the time budget is used up. The message names the clauses that could not be shown, or that the method may not return for every input, how many inputs were tried, and one path on which each of them is open: its decisions with their lines and how they went, up to the line at which it leaves the method. The path ends earlier where a decision cannot be expressed through the values before the call, for example after a call, and is missing in a method without a decision, or if each path is shown on its own; after 32 questions to Lean about one rule it is not followed further; what Lean printed is in the evidence only. With `--catalog` also a rule without source code to generate a proof from: it names a statement instead of a contract, or the contract project does not declare it with `[Verify]` at the method; the message says which. No counterexample is invented |
| SEL3002 | Unknown | A fixed limit of Lean was reached: its number of steps, or the 4096 MB it may use for one rule; the message says when it was memory. A larger time budget does not help; separate `if`s, fewer clauses or a narrower `Spec.Requires` do |

## Technical errors (code 4)

| Code | Meaning |
|---|---|
| SEL4001 | A verifier component is missing: the build runs with a .NET SDK older than 11 (when a `net11.0` project uses the package `Selvage.Build`, the restore of such an SDK fails first, with its own `NETSDK1045`), or Lean is not installed and could not be fetched or unpacked |
| SEL4002 | Evidence or contract does not belong to this DLL: another hash (also with `--delivered`) or other types in the signature; an enum in the rule comes from another DLL than the one the evidence was made with; a declared DLL is missing, belongs to no required rule, differs between `--assembly` and `--delivered`, or changed while the project was read |
| SEL4003 | A required rule from `selvage.required.json` is no longer marked in the project |
| SEL4004 | Contract differs from the bound hash, or from the contract approved in `selvage.required.json`; the message names the clauses that are missing or new and says whether the new contract is weaker (with an input that shows it), at least as strong or equivalent (proven by Lean), or that this is not decided. It is an error in every case |
| SEL4005 | Target method not found |
| SEL4006 | Target method ambiguous |
| SEL4007 | Original report or evidence has an unknown format, for example a failure record without a status or with the status "proven" |
| SEL4008 | Proof uses an axiom that is not allowed |
| SEL4009 | Toolchain state differs from `toolchain.lock.json`: another Lean, a Lean archive with another SHA-256 than the pinned one, or evidence whose compiler inputs came from a .NET SDK that the pinned version and its `rollForward` do not admit, or that records no SDK; also a lock that is unreadable or not set |
| SEL4010 | A tool or the probe process failed (for example the method did not end within the time budget, ended the process, or needs an assembly that is not next to the DLL), or the directory of the proofs is not set |
| SEL4011 | The proof directory contains an application-specific Lean file, or a file violates the source rule |
| SEL4012 | A different theorem than the required one was checked, or a proof file other than the one Selvage generates for the current contract and the delivered method, or the report of the verifier is about another proof file |
| SEL4013 | Evidence level is not sufficient |
| SEL4014 | Observations on the DLL contradict the contract, or an example of the catalog has a value that is not one of its type |
| SEL4015 | There is no contract for the rule |
| SEL4016 | Evidence belongs to another profile |
| SEL4017 | Evidence was altered, contradicts itself or does not state completely how the proof was produced |
| SEL4018 | The result for a required rule is missing |
| SEL4019 | Required set invalid or empty (no method with `[Verify]`, the file named with `--required` is missing, unreadable or names no rule or one signature twice, an unknown rule in `--rule`), a catalog with contract rules but without `--contracts`, with another description of the profile or without a rule for a method that carries `[Verify]` in the project of `--contracts`, an invalid or unknown profile (rejected before any file is changed), or unusable compiler inputs: sources or references that do not exist yet, or a method in the DLL that the recorded sources do not contain, for example the output of a source generator |
| SEL4020 | The verification of a Release build was switched off by a property |
| SEL4021 | The Release build of a project that does not build `net11.0`; nothing in it could be proven |
| SEL4022 | Unusable argument: an unknown command or option, a missing or repeated one, an argument the command does not take, or a value outside its range, for example `--timeout` (whole seconds from 1 to 86400) or `--format` (`text` or `msbuild`). The same check applies to `SelvageTimeoutSeconds` and `SelvageProfile` in the build |
| SEL4023 | The verifier ended without an error in the build but left no receipt that this very run proved the DLL of this build |
| SEL4024 | Publishing or packing a Release output was refused: the last verification did not prove the bytes of the DLL to be delivered. This happens above all with `--no-build` after a build that failed, was not verified or never ran; also when the project builds no `net11.0`, or when the DLL was changed after the verification. It is also raised when another project is published that references the one with the rules |
| SEL4025 | The DLL to be verified or delivered contains native code besides its IL (ReadyToRun or mixed mode). The runtime runs that code, and the proof is about the IL. An unchanged ReadyToRun DLL is refused as well: that its native code does what its IL says is a statement about the compiler that wrote it. Verify and deliver the DLL as the C# compiler wrote it |
| SEL4026 | The search ran the method twice on the same input, with the default settings of the runtime and with full optimisation (`DOTNET_TieredCompilation=0`), and the results differ. Either the runtime does not execute the instructions as ECMA-335 describes them (assumption A3), or the method depends on more than its input. Reported only for a method the model covers and for which no counterexample was found |
| SEL4027 | The DLL named with `--assembly` or `--delivered` does not come from the project as it was read. The portable PDB next to it or inside it, if it belongs to the DLL, records the checksum of every C# file with code and the options of the compiler; one of the files has another content, or the compiler version, the C# version, `checked` or the preprocessor symbols differ. A file that holds only assembly attributes is left out, because the SDK writes version and source revision into one. Also reported for such a PDB that cannot be read. Without a PDB nothing is compared (assumption A12) |
| SEL4028 | Lean accepted the proof, but the second kernel ([ADR-11](adr/ADR-11-second-kernel.md)) did not: it ended with an error, or its answer does not name the required statement, the delivered DLL and only allowed axioms. Also reported if the decision requires the second kernel (`accept`, `--second-kernel`) and the evidence has no answer of it |

## Information about a proven method

They have no influence on status, exit code or release, and that nothing is said means nothing. `--no-hints` or
`<SelvageHints>false</SelvageHints>` switches them off. They need the PDB of the DLL for the line, and are not given for the strategies `bool-cases` and `transition-cases`.

| Code | Meaning |
|---|---|
| SEL5001 | No input that the precondition admits takes this branch; Lean proved it. Either the code is dead, or the precondition is tighter than intended. A branch that ends in a `throw` is not reported: that a guard is never reached is part of every proof. At most 32 branches of a method are asked about, none of a called method |
| SEL5002 | The checked arithmetic of the method never overflows for an input that the precondition admits. The proof of the rule includes this, because the method returns for every such input |

The summary diagnostics `SEL2000`, `SEL3000` and `SEL4000` of the build target summarize the result.

Which test produces which diagnostic is listed in [diagnostics-tests.md](diagnostics-tests.md).
