# ADR-25 - `null` where two paths meet

**Status:** accepted and implemented (2026-12-24). **The trusted library changes:** the check of all paths accepts more valid programs. The meaning of every instruction, the axioms
and the lock are unchanged.

## Context

`b ? "x" : null` as an argument leaves a string on the one path and `null` on the other one, and both meet with the value on the stack. The check of all paths
([ADR-08](ADR-08-valid-paths.md)) gave the two values different shapes and refused the method (`SEL1101`), although it is valid
([issue 99](https://github.com/simon-ai-labs/selvage/issues/99)).

## Decision

`null` has a shape of its own. Where it meets a reference, a string or another `null`, the slot has the shape of the other value. ECMA-335 III.1.8.1.3 merges the two types the same way. Every other
pair of different shapes stays invalid, so a string still never becomes an object ([ADR-21](ADR-21-strings-by-content.md)).

## How it is checked

The tables of shapes come from outside of the kernel, and Lean checks them at every offset (`consistent` in `Paths.lean`): a wrong table makes a valid method fail, never an invalid one pass. `ProgramModelTests` runs both
orders and both kinds of values in the model and on the .NET runtime.
