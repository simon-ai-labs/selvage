# Diagnostics

Every diagnostic blocks the build. There is no switch that lets open proofs pass.

## Contract (analyzer in the editor and in the build)

| Code | Meaning |
|---|---|
| SIZ1001 | Unsupported construct or unsupported type in the contract |
| SIZ1002 | Unknown or disallowed call in the contract |
| SIZ1003 | No tried input satisfies the precondition (contradictory `Spec.Requires`) |
| SIZ1004 | Access to data outside the contract (fields, captured variables) |
| SIZ1005 | Incomplete rule (for example `[Verify]` without `Spec.Ensures`) |
| SIZ1006 | Unsupported conversion in the contract, also a `Spec.Ensures` whose lambda parameter has another type than the return value |
| SIZ1007 | Invalid rule ID |
| SIZ1008 | Duplicate rule ID |
| SIZ1009 | Target method outside the profile |
| SIZ1010 | Overloaded operator in the contract |
| SIZ1011 | `dynamic` in the contract |
| SIZ1012 | A `Spec` call is not a statement of its own at the start of the method body (in a branch, loop, lambda or local function, or after the first other statement). Only constants and local functions may stand between the clauses |
| SIZ1013 | A `Spec` call in a member without `[Verify]`; without the attribute nothing is proven |
| SIZ1101 | The method is outside the CIL model, with the reason: local variables, exception handlers, an opcode with its offset, or a static constructor or module initializer that runs before the method |

## Verification result

| Code | Status | Meaning |
|---|---|---|
| SIZ2001 | Refuted | Counterexample. The diagnostic is placed at the reached `return` line and names the inputs by parameter name, the actual value, the expected value where it is unambiguous, the violated postcondition with its location and, for `[Transition]`, the shortest event sequence from the initial state |
| SIZ2002 | Refuted | A recorded business example returns a different value on the DLL |
| SIZ3001 | Unknown | Proof open: the automation does not cover the method, Lean does not accept the generated proof, or the time budget is used up. No counterexample is invented |
| SIZ3002 | Unknown | Resource limit of Lean reached |

## Technical errors (code 4)

| Code | Meaning |
|---|---|
| SIZ4001 | A verifier component is missing: the build runs with a .NET SDK older than 11, or Lean is not installed and could not be fetched or unpacked |
| SIZ4002 | Evidence or contract does not belong to this DLL: another hash (also with `--delivered`) or other types in the signature; a declared DLL is missing, belongs to no required rule, or changed while the project was read |
| SIZ4003 | A required rule from `sizzle.required.json` is no longer marked in the project |
| SIZ4004 | Contract differs from the bound hash, or from the contract approved in `sizzle.required.json`; the message names the clauses that are missing or new |
| SIZ4005 | Target method not found |
| SIZ4006 | Target method ambiguous |
| SIZ4007 | Original report or evidence has an unknown format, for example a failure record without a status or with the status "proven" |
| SIZ4008 | Proof uses an axiom that is not allowed |
| SIZ4009 | Toolchain state differs from `toolchain.lock.json`, the Lean archive has another SHA-256 than the pinned one, or the lock is unusable |
| SIZ4010 | A tool or the probe process failed |
| SIZ4011 | The proof directory contains an application-specific Lean file, or a file violates the source rule |
| SIZ4012 | A different theorem than the required one was checked, or a proof file other than the one Sizzle generates for the current contract and the delivered method |
| SIZ4013 | Evidence level is not sufficient |
| SIZ4014 | Observations on the DLL contradict the contract |
| SIZ4015 | There is no contract for the rule |
| SIZ4016 | Evidence belongs to another profile |
| SIZ4017 | Evidence was altered, contradicts itself or does not state completely how the proof was produced |
| SIZ4018 | The result for a required rule is missing |
| SIZ4019 | Required set invalid or empty (no method with `[Verify]`, the file named with `--required` is missing or unreadable, an unknown rule in `--rule`, unusable compiler inputs) |
| SIZ4020 | The verification of a Release build was switched off by a property |
| SIZ4021 | The Release build of a project that does not build `net11.0`; nothing in it could be proven |

The summary diagnostics `SIZ2000`, `SIZ3000` and `SIZ4000` of the build target summarize the result.
