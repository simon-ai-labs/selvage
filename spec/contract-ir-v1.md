# Contract representation v1 (`selvage.contract-ir/1`)

The contract representation is the only bridge between the C# contract and the Lean required type. It is
created from `Spec.Requires`, `Spec.Ensures` and `Spec.Throws` in the method. Its SHA-256 (over the canonical JSON output of one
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
| `target.type`, `target.method` | Declaring type and method name as the assembly has them, without the `@` that C# demands before a keyword; a constructor is `.ctor` and returns `Void` |
| `target.instance` | Only with `observe`: whether the method is an instance method |
| `target.parameters`, `target.returns` | Types from `Bool`, `Int32`, `Int64`, `UInt32`, `UInt64`, and for a parameter or result also `SByte`, `Byte`, `Int16`, `UInt16`, which expressions read as `Int32`, `BigInteger` and `Decimal`; with `observe` also `Ref` for a class or struct of the assembly, a `string` or a supported `Nullable<T>`, an array as its type of entry and `[]`, for example `Int32[]`, `Bool[]` and `Ref[]`, `List<Int32>`, `List<Int64>` and `List<Ref>` for a list as a parameter, and `Void` as the result |
| `target.signature` | CLR signature, for example `System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)` |
| `observe` | Only for a rule about objects: the places it reads, see below |
| `requires` | Expression of type `Bool` over the parameters, or `null` without a precondition. For each struct parameter of the assembly the binder first requires that its place is non-null ([ADR-23](../docs/adr/ADR-23-structs.md)) |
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

An instance method or a method returning `void` always carries `observe`. So does any method with an array,
list, class or struct of the assembly, `string`, supported `Nullable<T>`, `BigInteger` or `decimal` among its parameters or as its result.
With `observe`, a `param` index selects an observation. Otherwise it selects a method parameter.

| Field | Meaning |
|---|---|
| `o` | `value`: the number or truth value at a place; `isnull`: whether the reference there is null; `same`: whether two places hold the same reference; `items`: whether the arrays or lists at two places are both null, or have the same length and the same entry at every position; `joined`: the number (`Int64`) or the length (`Int32`) of a joined text; `asked`: whether the set, list or dictionary at a place has a key (`Bool`), or the value it has for the key; without that key there is no value; `entry`: what stands in the array or list at the first place, at the position that the `Int32` at the second says, as a value or whether it is null; null, a negative position and one beyond the end have no value ([ADR-79](../docs/adr/ADR-79-entries-at-a-position.md)) |
| `t` | Type of the observation |
| `p` | One place, two for `same`, `items` and `entry`, a third for `items` if only the entries before a position count, which the `Int32` there says ([ADR-12](../docs/adr/ADR-12-exceptions-and-loops.md)), for `joined` those of the text from left to right, and for `asked` the collection and, unless `key` is given, the place of the key |
| `joined` | Only for `joined`: the text. An index is the place in `p`, a string is a text the rule names, `null` the null reference, `{"decimal": index}` the decimal text of the `int`, `long` or enum at that place ([ADR-64](../docs/adr/ADR-64-numbers-and-enums-as-text.md), [ADR-71](../docs/adr/ADR-71-text-of-a-long.md)), and a list of two the text that joining them gives |
| `text` | Only for `asked`: whether the key is a string |
| `key` | Only for `asked`: the constant the rule asks for, as an expression. For a string it is the number of the text ([ADR-21](../docs/adr/ADR-21-strings-by-content.md)) |
| `observe`, `equal` | Only for `items`: what is read of two entries, and the expression of type `Bool` over it that says when they are the same. There root 0 is the entry of the first array or list and root 1 that of the second; root `n + 2` is argument `n` of the call, and `"result"` its result ([ADR-73](../docs/adr/ADR-73-conditions-over-entries.md)) |
| `anyOrder` | Only for `items`, and only if `true`: the position does not matter; every entry of the first occurs equally often in both |
| `below`, `null` | Only for `entry`: the fields behind the entry, and whether it is asked for null instead of its value. They and the entry are read as the first place says, before or after the call; the second place chooses for the position |

Each observation `items` is about two parameters, or about the result and itself ([ADR-76](../docs/adr/ADR-76-lists-as-a-result.md)), and at most one of a rule has `anyOrder`. `Any` and `All` with a condition are written as `items` of one parameter with itself, where `equal` is the condition for the entry of the first one ([ADR-63](../docs/adr/ADR-63-any-and-all.md)). An error in `equal` counts as not the same. With `"t": "Int32"` the observation is the number of entries for which `equal` holds, which null does not have; it then is about one parameter and has no `anyOrder` ([ADR-74](../docs/adr/ADR-74-searches.md)).

A place has a `root` (index of the argument as passed, `this` is 0 in an instance method; or `"result"`), `fields` (the way from there,
each as `Type::field`; into an array `[]::Length` for its length and `[]::0` to `[]::255` for the entry at that index) and `old` (the fields as they were before the call). A place behind a null reference
and an entry behind the end of its array have no value; reading it is an error like an overflow. `requires` reads only the state before the call.

### Nullable values and strings

For `int? n`, `isnull` on the place of `n` means that it has no value. A `value` observation reads
``System.Nullable`1<System.Int32>::value``. Reading `n.Value` on an empty place is an error. The same representation
applies to other supported underlying types with their own type names.

For a string, `isnull` distinguishes null from every text, including the empty string. Two null strings compare equal.
For two non-null strings the model compares the low 31 bits of their `Int32` lengths (`System.String::length`,
masked with `2147483647`). If the lengths agree and are nonzero, the `Int64` numbers in `System.String::value` must also agree.

The `Int64` is a form of this record only. A literal names its text in `text`, and the proof computes with the number of [ADR-71](../docs/adr/ADR-71-text-of-a-long.md), which has more than 64 bits. The record keeps the
number that versions before 1.7.0 computed with, so that the digest of an approved contract stays. It is made in this way:

For a literal, the high 16 bits of the number hold the first UTF-16 code unit, or zero for empty text.
The low 48 bits hold the first six bytes of SHA-256 of the UTF-16LE code units, with the first byte least significant.
The decimal text of an `int` (`0`, `42`, `-7`) has `0xDEC1` and the 32 bits of the `int` there instead; for another text whose hash has `0xDEC1` in that place, the lowest of these 16 bits is turned around ([ADR-64](../docs/adr/ADR-64-numbers-and-enums-as-text.md)).
The literal itself appears in `text`. Distinct texts in the proof with the same number of ADR-71 cause `SEL1101`.
See [ADR-21](../docs/adr/ADR-21-strings-by-content.md) and [ADR-28](../docs/adr/ADR-28-length-and-characters.md).

## Expression

Every node carries `k` (kind) and `t` (type). The internal operator `none` means that the writer omits `op`.

| `k` | Further fields | Meaning |
|---|---|---|
| `const` | `v` (text), also `text` for a string literal | `true`/`false` or a decimal number, including the number of a string literal |
| `param` | `i` | Parameter with index from 0 |
| `result` | | Return value, only in `ensures` |
| `unary` | `op` = `not`, `neg`; `checked` only for `neg`; `a` (1) | Negation; `neg` only of `Int32`, `Int64`, `BigInteger` and `Decimal` |
| `binary` | `op` = `add`, `sub`, `mul`, `div`, `rem`, `bitand`, `bitor`, `bitxor`, `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `and`, `or`; `checked` only for `add`, `sub`, `mul`; `a` (2) | |
| `cond` | `a` (3) | Condition, then branch, else branch |
| `widen` | `a` (1) | Widening from Int32 or UInt32 to Int64 |
| `widenun` | `a` (1) | Widening from UInt32 to UInt64 |
| `widenbig` | `a` (1) | The `BigInteger` with the value of an Int32 or Int64 |
| `widendec` | `a` (1) | The `Decimal` with the value of an Int32 or Int64 |

Over `BigInteger` there are `neg`, `add`, `sub`, `mul`, the comparisons and `cond`. Nothing overflows, so `checked` is `false` there.

A `Decimal` is the whole number of units of 10^-28 (ADR-48); a constant is written that way, `1.5m` as `15000000000000000000000000000`. There are `neg`, `add`, `sub`, the comparisons and `cond`. A sum is
rounded as .NET rounds it, and one that no `decimal` holds is an error, whatever `checked` says; it is always `false`.

### Internal probe expressions for #351

The probe tests also construct `Single` and `Double` expressions directly. These
types are outside the published v1 document format and C# binding. A constant
holds the unsigned decimal spelling of the 32 or 64 IEEE bits, with no sign or
leading zeros. The six comparisons take operands of the same width. Only `ne`
holds when either operand is NaN. The two zeros compare equal. Unary `isnan`
returns a Bool and `neg` flips the sign bit. Both branches of `cond` have the
same type. No operation accepts checked mode, arithmetic or implicit widening.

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
- For every input satisfying `requires` (all inputs if it is `null`), the method must throw exactly the specified exception when a `throws` condition holds. Otherwise it returns
  successfully, and `ensures` evaluates to `true` for the result. If `ensures` evaluates to
  an error, the rule counts as violated for this input.

## Not included

General calls, shifts, floating point and conversions that can change the number lie outside this language.
String clauses support comparison, `Length` and the joins in [ADR-31](../docs/adr/ADR-31-joined-texts.md)
and [ADR-40](../docs/adr/ADR-40-built-texts.md). Unsupported clauses receive a diagnostic such as `SEL1001`.
The catalog reserves `statement.kind = named` for protected definitions. A C# clause has no handwritten fallback.

Loops in the method stay outside the statement. `Spec.Invariant` and `Spec.Decreases` guide the proof
without changing the contract digest ([ADR-12](../docs/adr/ADR-12-exceptions-and-loops.md)).

## Examples

`Examples.IsOpen(string s)` ensures `r == (s == "open")` without a precondition.

```json
{
  "rule": "ISOPENE3D702C8",
  "target": {
    "assembly": "Sample",
    "type": "Examples",
    "method": "IsOpen",
    "instance": false,
    "parameters": ["Ref"],
    "returns": "Bool",
    "signature": "System.Boolean Examples::IsOpen(System.String)"
  },
  "observe": [{"o": "isnull", "t": "Bool", "p": [{"root": 0, "fields": [], "old": true}]}, {"o": "value", "t": "Int64", "p": [{"root": 0, "fields": ["System.String::value"], "old": true}]}, {"o": "value", "t": "Int32", "p": [{"root": 0, "fields": ["System.String::length"], "old": true}]}],
  "requires": null,
  "ensures": {"k": "binary", "t": "Bool", "op": "eq", "a": [{"k": "result", "t": "Bool"}, {"k": "cond", "t": "Bool", "a": [{"k": "param", "t": "Bool", "i": 0}, {"k": "const", "t": "Bool", "v": "false"}, {"k": "cond", "t": "Bool", "a": [{"k": "const", "t": "Bool", "v": "false"}, {"k": "const", "t": "Bool", "v": "false"}, {"k": "cond", "t": "Bool", "a": [{"k": "binary", "t": "Bool", "op": "eq", "a": [{"k": "binary", "t": "Int32", "op": "bitand", "a": [{"k": "param", "t": "Int32", "i": 2}, {"k": "const", "t": "Int32", "v": "2147483647"}]}, {"k": "const", "t": "Int32", "v": "4"}]}, {"k": "binary", "t": "Bool", "op": "eq", "a": [{"k": "param", "t": "Int64", "i": 1}, {"k": "const", "t": "Int64", "v": "31348212702660898", "text": "open"}]}, {"k": "const", "t": "Bool", "v": "false"}]}]}]}]}
}
```

`Examples.Read(int? n)` requires `n.HasValue` and ensures `r == n.Value`.

```json
{
  "rule": "READ1BF68DD3",
  "target": {
    "assembly": "Sample",
    "type": "Examples",
    "method": "Read",
    "instance": false,
    "parameters": ["Ref"],
    "returns": "Int32",
    "signature": "System.Int32 Examples::Read(System.Nullable`1<System.Int32>)"
  },
  "observe": [{"o": "isnull", "t": "Bool", "p": [{"root": 0, "fields": [], "old": true}]}, {"o": "value", "t": "Int32", "p": [{"root": 0, "fields": ["System.Nullable`1<System.Int32>::value"], "old": true}]}],
  "requires": {"k": "unary", "t": "Bool", "op": "not", "a": [{"k": "param", "t": "Bool", "i": 0}]},
  "ensures": {"k": "binary", "t": "Bool", "op": "eq", "a": [{"k": "result", "t": "Int32"}, {"k": "param", "t": "Int32", "i": 1}]}
}
```
