# ADR-05 - Enums, objects, `new` and lambdas in the CIL model

**Status:** proposed (draft). Nothing of it is implemented except steps 0 and 1. It extends
[ADR-04](ADR-04-own-cil-model.md).

## Context

Before this ADR `[Verify]` accepted only static methods over `bool`, `int` and `long`. Instance methods, `enum` and
object parameters are rejected (`SEL1009`); `new` and lambdas in the body stay open (`SEL3001`).
Thirty examples ([samples/Objects](../../samples/Objects)) show the workaround: the decision is a
proven static method, the object around it is not proven.

The compiled form is simpler than the C# suggests. Measured on a Release build for `net11.0`:

| C# | Instructions beyond the present model |
|---|---|
| `enum` parameter, `c == Color.Red` | none; an `enum` is its underlying integer |
| `amount <= _balance` in an instance method | `ldfld` |
| property of a record, `m.Cents` | `callvirt` of a getter that is `ldarg.0; ldfld; ret` |
| `new Money(a).Twice().Cents` | `newobj`, `stfld`, `call`, `callvirt` |
| lambda that captures a parameter | `newobj` closure, `dup`, `stfld`, `ldftn`, `newobj Func`, `callvirt Invoke` |
| lambda that captures nothing | the above plus `ldsfld`, `stsfld`, `brtrue` for the cached delegate |

## Proposed decision

1. **Program instead of method.** The proof file contains the bytes of the method and of every
   method it can call in the same assembly, and a table that resolves the tokens it uses: called
   method, field with type and flags, type with its base. The obligation names this table; reading
   it out of the metadata becomes part of the trust base.
2. **Heap.** The model gets references (`null` or an address) and a heap of objects with typed
   fields. `ldfld`, `stfld`, `newobj` and calls work on it; a null reference ends in `threw`.
3. **Object parameters are arbitrary.** The theorem quantifies over `null`, over every value of the
   fields and over two parameters being the same object. A constructor does not guarantee anything
   about a parameter; what is needed is written as `Spec.Requires`.
4. **Calls are executed, not assumed.** A call runs the body of the called method in the model. Only a
   target that is fixed is followed: static, non-virtual, sealed, or an object created in the
   same run. Everything else is `SEL1101`.
5. **Lambdas.** `Invoke` is followed only for a delegate created in the same method. A `Func`
   parameter stays outside: nothing is known about it.
6. **Case splits come from the IL.** The generator follows the branches of the decoded method
   instead of the C# expressions. It stays untrusted.

## Steps

Each step is usable by itself, keeps all tests green, and ends with the full acceptance run.

| Step | Result for the user | Size |
|---|---|---|
| 0 | Methods behind a static constructor or module initialiser are no longer proven (done) | small |
| 1 | `enum` parameters and results, over all values, also undefined ones (done, for enums over `int` and `long` of the same assembly); rule ids that include type and parameters (done); a Roslyn that reads C# 14 and 15 (done) | small |
| 2 | Local variables, `switch`, patterns | medium |
| 3 | Instance methods and record parameters that read fields and properties | medium |
| 4 | Calls to methods of the same assembly | large |
| 5 | `new` and changing fields, with an "old value" in the contract | large |
| 6 | Lambdas created in the method, first with captured variables, then without | large |

## What the .NET sources contribute

Read on 2026-12-21: `dotnet/runtime` at `v11.0.0` (`deae2e32`), `dotnet/roslyn` branch
`release/11.0.1xx` (`b7037d7c`), `dotnet/docs` (`614ef6a1`). Marked **checked** where it was also
reproduced with Selvage.

- **Which .NET classes.** `System.Reflection.Metadata` is enough: `MetadataReader`,
  `TypeDefinition`, `FieldDefinition`, `MemberReference`, `SignatureDecoder` with an
  `ISignatureTypeProvider`, `StandaloneSignature` for locals. A `TypeReference` carries only name and
  scope; a type of another assembly needs that assembly as well. `System.TypedReference` works on
  live objects and does not help. `MetadataLoadContext` is a separate package and shows no bodies.
- **Conformance vectors.** The runtime's own IL tests (`src/tests/JIT/IL_Conformance`) contain value
  tables for our arithmetic, comparisons and branches. 1576 of them run as a self-test
  (`proofs/Selvage/Cil/Conformance.lean`, imported by `eng/conformance/import.py`) and agree with the model.
- **Static constructors** run before a static method and can throw. Selvage reported such a method as
  proven (**checked**; fixed in step 0).
- **C# version.** Selvage read C# with Roslyn 4.14, which ends at C# 13; a project that used `field`
  anywhere could not be verified (**checked**; fixed, the CLI now carries the compiler of SDK 11).
- **Rule ids** were derived from the method name only, so two methods of the same name in one project
  collided (`SEL1008`, **checked**; fixed with `GetDocumentationCommentId()`, which names type and parameters).
- **The IL shape is no contract** of the compiler: `a && (b || c)` is compiled to one branch and an
  `or`. This is why case splits should come from the IL.
- **ILVerify** can run in CI as a second opinion on type safety. It reports no null dereference, and
  its silence proves nothing; it does not become part of the product.

## Traps

- `readonly`, `init` and records do not make an object unchangeable: reflection can write the field.
  That no other code changes the objects during the call becomes an assumption.
- A closure captures the variable, not its value at the time of creation.
- `callvirt` throws for `null` also on a non-virtual method; `call` does not check.
- `ldfld` on a static field is legal and performs no null check: outside the profile.
- Fields smaller than 32 bits are extended when read and truncated when written.
- Record equality compares the runtime type and is done last.

## Consequences

- **Gained.** Rules at the method where the data is, instead of a static core next to it.
- **Cost.** The trust base grows by the token table and the heap semantics, both our own code.
  Proofs grow with every call that is followed; whether they stay fast is measured in step 4 before
  step 5 starts.
- Delegates as parameters, virtual calls, exceptions as results, strings, collections and calls
  into .NET itself stay outside.
