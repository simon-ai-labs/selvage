# Contract representation v1 (`selvage.contract-ir/1`)

The contract representation is the only bridge between the C# contract and the Lean required type. It is
created from `Spec.Requires` and `Spec.Ensures` in the method. Its SHA-256 (over the canonical JSON output of one
rule) is recorded as `contractSha256` in the derived required set and in every piece of evidence.

## Document

```json
{ "schema": "selvage.contract-ir/1", "rules": [ <Rule>, ... ] }
```

## Rule

| Field | Meaning |
|---|---|
| `rule` | Rule ID, for example `I01` |
| `target.assembly` | Simple assembly name |
| `target.type`, `target.method` | Declaring type and method name |
| `target.parameters`, `target.returns` | Types from `Bool`, `Int32`, `Int64` |
| `target.signature` | CLR signature, for example `System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)` |
| `requires` | Expression of type `Bool` over the parameters |
| `ensures` | Expression of type `Bool` over the parameters and the result |

## Expression

Every node carries `k` (kind) and `t` (type).

| `k` | Further fields | Meaning |
|---|---|---|
| `const` | `v` (text) | Literal; `true`/`false` or a decimal number |
| `param` | `i` | Parameter with index from 0 |
| `result` | | Return value, only in `ensures` |
| `unary` | `op` = `not`, `neg`; `checked`; `a` (1) | Negation |
| `binary` | `op` = `add`, `sub`, `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `and`, `or`; `checked`; `a` (2) | |
| `cond` | `a` (3) | Condition, then branch, else branch |
| `widen` | `a` (1) | Widening from Int32 to Int64 |

## Meaning

The semantics is defined in `proofs/Selvage/Expr.lean` and reproduced in `IrEvaluator.cs` for the
counterexample search.

- Evaluation yields a value or an error. `checked` arithmetic that leaves the value range
  is an error; without `checked` the arithmetic is two's complement.
- `and`, `or` and `cond` evaluate with short-circuiting as in C#.
- `Obligation`: for all arguments for which `requires` evaluates to `true`, the method returns
  successfully, and `ensures` evaluates to `true` for the result. If `ensures` evaluates to
  an error, the rule counts as violated for this input.

## Not included

Loops, calls, objects, strings, floating point, multiplication and division. Rules
about these use `statement.kind = named` with a protected Lean definition.
