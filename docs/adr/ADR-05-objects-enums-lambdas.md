# ADR-05 - Enums, objects, `new` and lambdas in the CIL model

**Status:** accepted and implemented, steps 0 to 6. It extends [ADR-04](ADR-04-own-cil-model.md) and
[ADR-08](ADR-08-valid-paths.md), and adds a second model to the proof library, so it needs a full acceptance run
(AGENTS.md, section 3).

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

## Decision

1. **Program instead of method.** The proof file contains the bytes of the method and of every
   method it can call in the same assembly, and a table that resolves the tokens it uses: called
   method, field with type and flags, type with its base. The obligation names this table; reading
   it out of the metadata becomes part of the trust base. Before a token gets a line in it, the extractor asks
   whether the metadata has what it names, and whether that is what the instruction needs.
2. **Heap.** The model gets references (`null` or an address) and a heap of objects with typed
   fields. `ldfld`, `stfld`, `newobj` and calls work on it; a null reference ends in `threw`.
3. **Object parameters are arbitrary.** The theorem quantifies over `null`, over every value of the
   fields and over two parameters being the same object. A constructor does not guarantee anything
   about a parameter; what is needed is written as `Spec.Requires`.
4. **Calls are executed, not assumed.** A call runs the body of the called method in the model. Only a
   target that is fixed is followed: static, non-virtual, sealed, or an object created in the
   same run. Everything else is `SEL1101`. [ADR-46](ADR-46-call-preconditions.md) adds an entry check
   for each reached method with a precondition in the same assembly. The obligation starts at a
   `[Verify]` method. An unmarked caller has no independent proof.
5. **Lambdas.** `Invoke` is followed only for a delegate created in the same method. A `Func`
   parameter stays outside: nothing is known about it.
6. **Case splits come from the IL.** The generator follows the branches of the decoded method
   instead of the C# expressions. It stays untrusted.

## What was built

The model of ADR-04 is unchanged. Next to it, in `proofs/Selvage/Program/`, stands the model of a *program*: a method
with every method, constructor, override and lambda it can reach in the same assembly.

| File | Content | Trusted |
|---|---|---|
| `Model.lean` | Values, heap, tables of the metadata (`Image`) and the run of a program | yes |
| `Decode.lean`, `Paths.lean` | Bodies to instructions; every path of every method is valid code | yes |
| `Rule.lean` | What a contract about places means, and `Contract.Obligation` | yes |
| `Symbolic.lean`, `Conditions.lean`, `Terms.lean` | Symbolic run of the program and the conditions that are left | no, proven sound |
| `Values.lean`, `Observe.lean`, `Correct.lean`, `Sound.lean` | The proof that these conditions imply the obligation (`conditions_sound`) | no, checked by Lean |
| `Loop.lean`, `Count.lean` | Loops over arrays and lists, and methods that count (ADR-10, ADR-14) | no, checked by Lean |
| `Tactic.lean` | `sel_program n`: computes the conditions in the kernel, solves them with `omega` | no |
| `Bounded.lean` | `sel_linear`: `omega` that gives up before a step with too many constraints | no |

- **Contract.** A clause reads *places*: a parameter, `this` or the result, and from there fields. It can compare a
  reference with `null` and two references with each other (`ReferenceEquals`, or `==` where the class has no operator of
  its own). For a record `== null` is that question only if the record is sealed and neither it nor a base record has an `Equals` written by hand: the `==` of
  the compiler asks the virtual `Equals` of the object, which can say that an object equals `null`. `is null` asks it about every record. `null` is also `null` behind a conversion of the language that leaves it so, such as `(Money?)null`; a user-defined
  conversion runs code, which can make an object of `null`, and is refused like every call. A property counts as its field if it is an auto-property or only returns a field of the
  same type; what a partial property does stands in its implementing part.
  `Spec.Old(place)` reads the fields before the call. `Spec.SameValues(a, b)` is expanded by the frontend into these reads,
  for all stored fields of a sealed class ([structural comparison](../structural-comparison.md)). `Spec.Ensures(() => ...)` is for methods without a result.
- **Start.** The theorem quantifies over every heap of the right types: any field values, `null` wherever a reference is,
  and any two references to the same object. Only `this` is not `null`.
- **Question to a SAT solver.** If the proof of a rule about numbers stays open and the search found nothing, the conditions are given to
  `bv_decide` as a statement about bit vectors (`Selvage.Program.Oracle`), for at most 20 seconds. The input in its answer is run on the DLL; the
  translation is not proven, and neither a wrong nor a missing answer can change more than the time a run takes. Rules about
  objects are not asked about. `bv_decide` never proves a rule: it rests on an axiom that `SEL4008` rejects.
- **Integers.** A number on the evaluation stack is a 32-bit or 64-bit word without a sign; the instruction decides how it is read
  (ECMA-335 III.1.1). `Kind.num` names the width and sign of a parameter or field, and a smaller one is cut and extended when it is
  stored (I.12.1). In a contract a `sbyte`, `byte`, `short` or `ushort` is its `int`, as in C#. `/` and `%` are errors for the divisor 0 and for
  the smallest number by -1; the runtime throws in both cases, for `%` too.
- **Facts beyond linear arithmetic.** `omega` knows no product of two variables. `sel_facts` (`Program/Facts.lean`) adds facts about each such
  term, each of them a theorem: bounds of a product from the bounds of its factors, `0 <= a * a`, `0 <= a * a - 2 * a * b + b * b` and the same with `+` where all three products occur
  ([issue 175](https://github.com/simon-ai-labs/selvage/issues/175)), two products with a common factor in order,
  sums as factors, `q * b <= a < q * b + b` for a quotient with `a >= 0` and `b >= 1`, and for `&` that the result does not exceed an operand and
  that disjoint bits add up. Since `1.3.0` also ([issue 427](https://github.com/simon-ai-labs/selvage/issues/427), [issue 428](https://github.com/simon-ai-labs/selvage/issues/428)): two products
  without a common factor in the order of their factors, a product of two neighbours is not negative, an unknown takes its bounds from what it is compared with; `&`, `|` and `^` stay within
  the width of their operands whatever the signs, the order of the operands does not matter, equal operands give equal results, and `(a | b) & a` is `a`. Two terms are compared by a truth value
  and not by a decidable equality, whose proof the kernel evaluated without a limit for `r == (a | 4)`. `sel_ranges` removes a wrap whose operand provably stays in range. Both only add proven
  hypotheses or rewrite by theorems, so they can leave a goal open and never close a wrong one.
  A choice (`known ? price : 7`) inside such a term is hidden from `omega`, so `sel_choices` takes at most four of them apart per path and decides
  each case by itself. A quotient whose divisor becomes a constant only then stays open.
  `omega` removes one unknown after the other, and a step can make as many new constraints as there are pairs of a lower and an upper bound. With the
  facts about a few products that was more than two million for one question, and it never ended. For every generated goal the scripts therefore call
  `sel_linear` (`Program/Bounded.lean`), which is `omega` with a limit of 25000 new constraints per step: a path that needs more is left open, and the
  rule is reported with its clause. The limit counts constraints and not time, so the answer is the same on every machine. It is this high because ordinary
  rules need some thousands: `(a - b) * c + d * d <= 1110000` for bounded numbers is proven with a step of 2006.
- **Many independent choices** (2026-12-30, issue 362). `omega` splits every `cond ? k : 0` in a sum, so its work doubles with each. From six choices in one goal on, `sel_bounds` (`Program/Facts.lean`) first replaces each choice between
  constants by an unknown of which only the bounds are known (`choice_bounds`), and asks `omega` then. A condition that several choices ask stays, so that they are answered alike. If the bounds are not enough, the goal
  goes on as it was. A choice of something that is no constant, such as `a > b ? a : b`, has no bounds here and is left to `omega`.
- **Impossible paths** (2026-12-30, issue 171). `branch` follows both sides of a condition only if the path does not decide it. `verdict` (`Program/Symbolic.lean`) decides comparisons with a constant from the bounds that the path and the parts
  of the number give, everything else only if it stands on the path word for word. This is part of the executor, so it is proven (`verdict_sound`, used by `conditions_sound`) and not trusted. The numbers are in [ADR-15](ADR-15-build-time.md).
- **Strategy.** Finite cases keep the strategies `bool-cases` and `transition-cases` of ADR-04. If the types and the precondition
  leave at most 256 inputs of a static method on numbers, `small-range` runs the program in the kernel for each of them
  (`Selvage.Program.byCases`). Lean computes the ranges from the precondition itself (`span`), and `run_free` shows that a program without
  access to objects runs the same on every heap. Measured with Lean 4.37.1: 11 ms and 2 MB for a case of 15 instructions, hence
  the limit; where the paths could be followed as well, cases times instructions stay below 16384. Everything else gets the
  strategy `program`, chosen by signature and body. It follows at most 512 paths; since
  [ADR-38](ADR-38-joined-calls.md) those of a called method that answers yes or no and only reads meet again after the call, and since [ADR-59](ADR-59-branches-that-meet.md) a branch whose sides only move and compute numbers counts once. The third strategy of ADR-04, `paths`, was
  removed after 1.0.0: it left rules with negative constants open, reached the limit of Lean depending on the order of
  conditions, and its memory grew with the value of a constant. `program` proves these rules.
- **Enums of other assemblies.** Added after 1.0.0. The metadata of the verified DLL names such an enum but not its
  underlying type, so the extractor reads it from the DLL next to it. The values stand in the contract as the compiler saw
  them; if the DLL has other members, the rule is refused (SEL1101). The evidence records the hash of that DLL, and
  the decision compares it (SEL4002). Enums of .NET itself stay outside: their file is not delivered with the application.
- **Types of .NET.** What an exception, `object`, `Action`, `Func` or `IDisposable` means, and whether a type is a struct, an enum or a delegate, follows from a type of .NET.
  The extractor compares the name, the version and the key of the assembly the reference names, as it does for lists and `Nullable<T>`; up to and including 1.1.0 it
  compared the name alone. A type whose base only has the name `System.ValueType`, `System.Enum` or `System.MulticastDelegate` is refused and does not count as a class.
- **The class of an object** (2026-12-25, [issue 280](https://github.com/simon-ai-labs/selvage/issues/280)). In the model a value is a reference, and every question about its class goes to the object. The runtime does not check either which object comes to a parameter, a result, a field or a local variable, but its optimizing
  compiler believes the class the DLL names there. For a sealed class it calls the method of that class directly, it answers `is` without a look at the object, and it reads a field where that class has it. So for a DLL in which one token had been changed after the compilation, a false rule was proven, and what the method returned depended on whether the runtime had
  compiled it with optimization. The published 1.0.1 and 1.1.0 prove such a rule; 1.0.0 refuses the parameter (`SEL1009`). No C# compiler writes such code.
  Now a value goes only where its class is known to fit, and one whose class is not known may not be asked for it; everything else is `SEL1101`. The check is the last pass of `ProgramPaths.cs`, trusted and described in [ADR-14](ADR-14-lists-comparers-any-order.md), decision 8.
  An array entry stays a question to the array: a store of an object that does not fit has no result in the model.
- **Names of types** ([issue 292](https://github.com/simon-ai-labs/selvage/issues/292)). The metadata has a column for the namespace and one for the name of a type, and a nested one names the type around it. The runtime looks for a type by exactly these: a reference to `System.ArgumentException`
  without a namespace finds nothing and throws a `TypeLoadException`. Selvage writes them as one text, `N.T/C`, and up to and including 1.1.0 took that reference for the one of .NET.
  - *Extractor* (`ProgramNames.cs`). It refuses an assembly that refers to a type with a dot or a slash in its name, or to a nested one with a namespace, and one with two types that read alike. That the method does not name the type itself does not matter. To give such a name another text is not enough: an exception that the
    code never comes to is then an unknown one, the rule stays proven, and the runtime still throws. A bracket and a bar are refused too, because `ProgramTypes` uses them for arrays and for one of several types. A single type of the assembly with a dot in its name is accepted.
  - *Bytes.* The runtime compares the bytes of a name, and a text has U+FFFD for each one that is no UTF-8. Two methods, or two types of a library, read alike then, and an override counted for the wrong one. So the extractor refuses an assembly in which
    the name of a type, a method, a field or a referenced assembly, or a namespace, holds U+FFFD, also where the character itself is written out: the DLL of a library can have the other name.
  - *Primitive types.* `newarr` and `initobj` name `Int32` like any other type. The extractor compares the name with those it knows; up to and including 1.1.0 it also took the number of the type, blanks and signs, such as `    8` for `Int32`, which the runtime does not find.
  - *Attributes.* For one that it knows the runtime joins the two and compares the text, wherever the name is split and also if the assembly declares the attribute (tried on .NET 11.0.1 with `ThreadStatic`, `UnmanagedCallersOnly`, `InlineArray`, `IsByRefLike` and `UnsafeAccessor`). The extractor does the same now; before, it did not see such a mark.
  - *Signatures* (`AssemblyInspector`). A rule finds its method by a text, and an enum of another DLL its declaration. A backslash marks there what a contract cannot name: a dot, a slash or a comma within a name, and a type that has the name of a primitive one but is named by a token (`\System.Int32`). An enum counts only if its base is the `System.Enum`
    of .NET, and not if its DLL has two types of that name.
  - *Compilers write none of this.* C# puts `-` for a dot into the names of its classes, and `_` into that of a type of one file. In the shared frameworks of .NET 10.0.16 and 11.0.1, the SDK 11.0.101 (with the compilers of F# and Visual Basic) and the DLLs of Selvage and of the samples no definition and no reference has such a name, and no DLL has two types that read alike; in those of the frameworks, of the SDK and of Selvage none of the names above holds U+FFFD (looked at on 2026-12-25).
- **Multiplication.** `*` is allowed in a clause since then. Multiplication by a constant is linear arithmetic. A product of two
  variables is one unknown number to the proof: it can be compared with the same product, and nothing else is known about it.
- **Cached lambdas.** The compiler keeps a lambda that captures nothing in a static field. The model accepts such a field
  because every store in the whole assembly puts the same delegate there; the extractor checks this. The only other static fields that are read are `static readonly` ones with a constant ([ADR-22](ADR-22-constants-in-static-fields.md)) or a new object ([ADR-30](ADR-30-objects-in-static-fields.md)).
- **Counterexamples.** The search makes objects without running a constructor, sets their fields, and tries `null`,
  new and shared references, two objects deep.
- **Order of the steps.** The plan was to measure proof times after step 4. All steps were built on one symbolic run, so
  there was no point between them at which to measure; no figure is claimed.

## Steps

Each step is usable by itself, keeps all tests green, and ends with the full acceptance run.

| Step | Result for the user | Size |
|---|---|---|
| 0 | Methods behind a static constructor or module initialiser are no longer proven (done) | small |
| 1 | `enum` parameters and results, over all values, also undefined ones (done, for enums over every integer type, also of another assembly that is delivered with it); rule ids that include type and parameters (done); a Roslyn that reads C# 14 and 15 (done) | small |
| 2 | Local variables, `switch`, patterns over values (done) | medium |
| 3 | Instance methods and record parameters that read fields and properties (done) | medium |
| 4 | Calls to methods of the same assembly (done) | large |
| 5 | `new` and changing fields, with an "old value" in the contract (done) | large |
| 6 | Lambdas created in the method, with captured variables and without (done) | large |

Each construct has a method in [samples/Programs](../../samples/Programs), proven, and with one defect refuted.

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
  its silence proves nothing; it does not become part of the product. Its test files do: they are a self-test of extractor and path check
  (`IlVerificationTests`, `ProgramModelTests`). They showed that the model ran on where the runtime throws because a method has no access to a member;
  the extractor refuses such code now.
- **The shapes of the compiler.** `eng/conformance/roslyn` compiles the sources of Roslyn's IL tests with a chosen version of the compiler and lists
  which methods Selvage accepts. Two such lists are compared before the compiler is updated; it is not part of the build.

## Traps

- `readonly`, `init` and records do not make an object unchangeable: reflection can write the field.
  That no other code changes the objects during the call becomes an assumption.
- A closure captures the variable, not its value at the time of creation.
- `callvirt` throws for `null` also on a non-virtual method; `call` does not check.
- `ldfld`, `ldflda` and `stfld` on a static field are legal, ignore the object and perform no null check: outside the profile. The model knows only fields that every
  object has for itself, so the extractor asks for the flag `Static` of the field and refuses such an instruction. The other way round, `ldsfld` and `stsfld` on a field of an
  object, the runtime does not run the method; that is refused too ([issue 138](https://github.com/simon-ai-labs/selvage/issues/138)).
- An explicit override (`.override` in IL, a row of the table `MethodImpl`) puts a method in the place of another one, whatever their names are. C# writes one for an override with another
  result type and for an explicit implementation of an interface; other compilers and IL rewriters can write any. The model does not know them, and following overrides by name is not enough
  to see them ([issue 141](https://github.com/simon-ai-labs/selvage/issues/141)): the row can stand below a method that starts a new slot of the same name, name a method that the called one
  overrides itself, or stand in the class of the method. In its own class the runtime runs the replacement for every use, also for `call`, `ldftn` and a sealed class. And a row
  ties two places: its body stands in both, and what a class below puts into one of them, the runtime can put into the other too. `PreserveBaseOverridesAttribute` asks for that, but on
  .NET 11.0.1 it also happened for an override by name whose method a row puts somewhere else, and even for the objects of the base class once the derived one was loaded.
  The extractor therefore looks at the rows of all classes of the assembly from that of the method to that of the object and above them, also of generic ones, whose type arguments it
  puts in; for a tied place also at the classes of the assembly derived from it. It follows the ties whether the attribute is there or not, and refuses the method if another one can take
  its place. A row that only gives the method itself a further place, that is for an interface, or whose method has other parameters or another number as the result does not count.
- The rows of a base class in another assembly are not read, and it can tie any of its methods to each other. A method that overrides one of them (or stands in such a place through a row) is
  refused if a class below it puts another method with a row somewhere, that one also goes into a place of the base class, and the class does not override the first one itself. That is how
  the runtime of .NET 11.0.1 carries a method over (`PropagateCovariantReturnMethodImplSlots` in its sources). `Object` has no rows. A class of another assembly derived from one of the
  assembly with such a tie is not seen.
- A reference can lead back to the assembly, if the other one forwards the type (as in [ADR-22](ADR-22-constants-in-static-fields.md)). Where an override depends on that, because the
  signatures, the base class or the class a row names differ only in the assembly of a type of the same name, the extractor does not guess and refuses. This also holds for overrides by name.
- Fields smaller than 32 bits are extended when read and truncated when written.
- Record equality compares the runtime type and goes through `EqualityContract` and `EqualityComparer`; it stays outside.

## Consequences

- **Gained.** Rules at the method where the data is, instead of a static core next to it.
- **Cost.** The trust base grows by the token table and the heap semantics, both our own code.
  Proofs grow with every call that is followed.
- **A field the contract does not mention may change.** "Nothing else changes" has to be written with `Spec.Old`.
- **Changed diagnostics.** A static method that used to be open or outside the model because of a local variable, a call or an
  unchecked addition is now proven or refuted. Reasons in `SEL1101` name the method and the construct.
- **Outside, and reported as such:**
  - types: structs except `Nullable<T>` ([ADR-20](ADR-20-nullable-values.md)), `BigInteger` ([ADR-36](ADR-36-biginteger-values.md)), `decimal` ([ADR-48](ADR-48-decimal-values.md)), the one behind an interpolated string ([ADR-40](ADR-40-built-texts.md)) and those of the assembly that no code changes in place ([ADR-23](ADR-23-structs.md)), interfaces, generic classes, strings except comparing them ([ADR-21](ADR-21-strings-by-content.md)), collections and arrays except those of [ADR-10](ADR-10-arrays-and-loops.md) and [ADR-14](ADR-14-lists-comparers-any-order.md), floating point;
  - control flow: loops and recursion outside `small-range`, except the comparison of two arrays or lists in ADR-10, ADR-14 and ADR-13 and loops with `Spec.Decreases` in the marked method as described in ADR-12 (open, `SEL3001` or `SEL4010`), exception filters that use more than the type of the exception and local values ([ADR-37](ADR-37-exception-filters.md)) and `fault` blocks ([ADR-26](ADR-26-protected-regions.md)), exceptions other than the twelve of ADR-12 as a result;
  - calls: into .NET itself (also `ArgumentNullException.ThrowIfNull`), except to make an exception that is thrown and the methods of ADR-14, ADR-13 and ADR-36;
    virtual calls on an object whose class is not fixed; explicit or covariant overrides; generic methods;
  - delegates: as parameters or in fields of a parameter, of another type than `Action`, `Func` or one of the assembly, or
    to a method of another assembly; local functions that capture variables;
  - patterns: `is`, `as` and casts with anything but an ordinary class of the assembly ([ADR-18](ADR-18-classes-of-objects.md)), equality of two records;
    `is`, `as`, casts and `using` also with such a class, where a value of a type of a library other than the core library of .NET was put into a place of another type:
    `e is Tick` for a parameter `EventArgs e` that gets the content of a field of type `PropertyChangedEventArgs` ([ADR-14](ADR-14-lists-comparers-any-order.md), decision 8);
  - numbers: about a product of two variables, a quotient by a variable and `&`, `|`, `^` only what follows from the facts below; a quotient whose
    dividend can be negative or whose divisor can be below 1; floating point, `char`;
  - state: static fields other than those of [ADR-22](ADR-22-constants-in-static-fields.md) and [ADR-30](ADR-30-objects-in-static-fields.md), static constructors, a module initialiser, explicit field layout, `SkipLocalsInit`.
- **Overrides.** A rule at a virtual method is about its own body, not about an override in a subclass.
