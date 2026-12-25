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
| `target.type`, `target.method` | Declaring type and method name as the assembly has them, without the `@` that C# demands before a keyword |
| `target.instance` | Only with `observe`: whether the method is an instance method |
| `target.parameters`, `target.returns` | Types from `Bool`, `Int32`, `Int64`, `UInt32`, `UInt64`, and for a parameter or result also `SByte`, `Byte`, `Int16`, `UInt16`, which expressions read as `Int32`, and `BigInteger`; with `observe` also `Ref` for a class of the assembly, an array as its type of entry and `[]`, for example `Int32[]`, `Bool[]` and `Ref[]`, `List<Int32>`, `List<Int64>` and `List<Ref>` for a list as a parameter, and `Void` as the result |
| `target.signature` | CLR signature, for example `System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)` |
| `observe` | Only for a rule about objects: the places it reads, see below |
| `requires` | Expression of type `Bool` over the parameters |
| `ensures` | Expression of type `Bool` over the parameters and the result; `true` for a rule that has only `Spec.Throws` |
| `throws` | Only for a rule with `Spec.Throws`: a list of `exception`, the full name of the type, and `when`, an expression of type `Bool` over the parameters (with `observe` over the values before the call). Where one holds the method has to throw exactly this exception, where none holds it has to return. Two that hold with different exceptions, or one without a value, violate the rule |

## Observation

A structural comparison of objects also carries `storage`, an ordinally sorted array of layouts.
Each layout contains the metadata name `owner` and a `fields` object mapping every instance field name to
its type. Primitive names use CLR spelling such as `System.Int32`. Other types use `[Assembly]Namespace.Type`
and nested names use `/`. Empty classes have an empty field map. Each owner is recorded once, including
children and collection element classes. Explicit field projections add no layout. The contract digest
includes these layouts. Before evidence is accepted the CLI independently enumerates the corresponding
DLL types and requires the same field sets. Existing object comparisons without this information need fresh evidence.

A rule whose method is an instance method, has a class, an array or a list as parameter or a class or an array as result, or returns nothing carries `observe`.
A `param` node then means the observation with that index, not the parameter of the method. A rule without
`observe` has the same text and the same digest as before.

| Field | Meaning |
|---|---|
| `o` | `value`: the number or truth value at a place; `isnull`: whether the reference there is null; `same`: whether two places hold the same reference; `items`: whether the arrays or lists at two places are both null, or have the same length and the same entry at every position; `joined`: the number (`Int64`) or the length (`Int32`) of a joined text |
| `t` | Type of the observation |
| `p` | One place, two for `same` and `items`, and for `joined` those of the text from left to right |
| `joined` | Only for `joined`: the text. An index is the place in `p`, a string is a text the rule names, `null` the null reference, and a list of two the text that joining them gives |
| `observe`, `equal` | Only for `items`: what is read of two entries, and the expression of type `Bool` over it that says when they are the same. There root 0 is the entry of the first array or list and root 1 that of the second |
| `anyOrder` | Only for `items`, and only if `true`: the position does not matter; every entry of the first occurs equally often in both |

A rule has at most one observation `items`, about two parameters. An error in `equal` counts as not the same.

A place has a `root` (index of the argument as passed, `this` is 0 in an instance method; or `"result"`), `fields` (the way from there,
each as `Type::field`; into an array `[]::Length` for its length and `[]::0` to `[]::255` for the entry at that index) and `old` (the fields as they were before the call). A place behind a null reference
and an entry behind the end of its array have no value; reading it is an error like an overflow. `requires` reads only the state before the call.

## Expression

Every node carries `k` (kind) and `t` (type).

| `k` | Further fields | Meaning |
|---|---|---|
| `const` | `v` (text) | Literal; `true`/`false` or a decimal number |
| `param` | `i` | Parameter with index from 0 |
| `result` | | Return value, only in `ensures` |
| `unary` | `op` = `not`, `neg`; `checked`; `a` (1) | Negation; `neg` only of `Int32`, `Int64` and `BigInteger` |
| `binary` | `op` = `add`, `sub`, `mul`, `div`, `rem`, `bitand`, `bitor`, `bitxor`, `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `and`, `or`; `checked`; `a` (2) | |
| `cond` | `a` (3) | Condition, then branch, else branch |
| `widen` | `a` (1) | Widening from Int32 or UInt32 to Int64 |
| `widenun` | `a` (1) | Widening from UInt32 to UInt64 |
| `widenbig` | `a` (1) | The `BigInteger` with the value of an Int32 or Int64 |

Over `BigInteger` there are `neg`, `add`, `sub`, `mul`, the comparisons and `cond`. Nothing overflows, so `checked` is `false` there.

## Meaning

The semantics is defined in `proofs/Selvage/Expr.lean`, that of observations in `proofs/Selvage/Program/Rule.lean`, and both are reproduced in `IrEvaluator.cs` and `IrHeap.cs` for the
counterexample search.

- Evaluation yields a value or an error. `checked` arithmetic that leaves the value range
  is an error; without `checked` it wraps around in the type.
- `div` rounds towards zero and `rem` has the sign of the dividend, as in C#. The divisor 0 is an error, and so is the smallest
  number of a signed type by -1; neither depends on `checked`.
- `and`, `or` and `cond` evaluate with short-circuiting as in C#. Where C# evaluates an operand that the result does not need,
  as the argument of `GetValueOrDefault` or a side of a comparison of two `Nullable<T>`, the contract asks for it with `eq` of the operand and
  itself, which is `true` or an error. It does so only for an operand that can be an error.
- `Obligation`: for all arguments for which `requires` evaluates to `true`, the method returns
  successfully, and `ensures` evaluates to `true` for the result. If `ensures` evaluates to
  an error, the rule counts as violated for this input.

## Not included

Loops, calls, strings, floating point, shifts and conversions that can change the number. Rules
about these use `statement.kind = named` with a protected Lean definition.
