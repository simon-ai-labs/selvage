# ADR-14 - Lists, the comparer that is passed, and comparison in any order

**Status:** accepted and implemented (2026-12-23). It extends the program model of [ADR-05](ADR-05-objects-enums-lambdas.md) and
[ADR-10](ADR-10-arrays-and-loops.md) with `List<T>`, three methods of .NET and a second way to compare, so it needs a full acceptance
run (AGENTS.md, section 3).

## Context

ADR-10 proves loops over arrays. Most code compares a `List<T>`, often with `SequenceEqual`, and there the mistakes are others: the comparer
that is passed leaves out a field, or a comparison without regard to the order takes "every line is there" for "every line is there as often".
Neither was noticed by a proof.

What the methods do was read in the sources of [dotnet/runtime](https://github.com/dotnet/runtime/tree/v11.0.0) (tag `v11.0.0`), and what the
compiler emits in [dotnet/roslyn](https://github.com/dotnet/roslyn) and in compiled samples:

| Read | Found | In the model |
|---|---|---|
| `List<T>.Count`, indexer | `_size`; `(uint)index >= (uint)_size` throws | `listCount`, `listItem`: the length, the entry, or `threw` |
| `EqualityComparer<T>.Create` | throws for a null delegate; `Equals` forwards both arguments unchanged | `comparerNew`: an object that holds the target and the method |
| `Enumerable.SequenceEqual` | throws for null; for exact arrays and lists compares the lengths first and then asks the comparer pair by pair until the first `false` | `sequenceEqual` runs the comparer's method in exactly this order |
| Roslyn, method group to `Create` | the delegate is cached in a static field of `<>O` | the cache of ADR-05 |
| Roslyn, `foreach` over a `List<T>` | a struct enumerator in `try`/`finally` | not covered |
| Roslyn, lambda that captures a variable | a display class | not covered as the condition of `All` or `Count` |

## Decision

1. **A list is an array with another access.** On the heap both are a type of entry and a list of values; a flag tells them apart, and an
   instruction for one is stuck on the other. No instruction of the profile changes a list, so the model needs neither capacity nor version counter.
2. **`Spec.SameValues(a, b)` on two `List<T>` parameters** means what it means for arrays: both null, or the same length and matching
   entries at every position. The types of entry are those of ADR-10.
3. **`Spec.SameValuesInAnyOrder(a, b)` compares numbers.** Both null, or the same length, and every entry of `a` occurs equally often in
   `a` and in `b`. `anyOrder_iff` (`Count.lean`) proves for every equivalence that this holds exactly if some order of `b`
   matches `a` at every position. The definition itself needs no permutation.
4. **The comparer is executed, not believed.** For `SequenceEqual` Lean checks, for two arbitrary entries at an arbitrary position, that the
   method behind the comparer returns what the rule says and changes nothing. A comparer that ignores a field leaves the rule open.
5. **A method that counts is proven once.** A loop in a called method is followed only for a rule in any order, and only if that method takes an array or
   a list and an entry, in this order, and returns an `int`. `count_sound` proves for every length that it counts the entries that are the same as the
   given one; the loop of the caller then uses the number.
6. **The generator guesses, Lean checks**, as in ADR-10: which methods count, where their loop starts, and which variable holds the position or the number.
7. **Other methods of .NET stay unknown.** The three are recognised by their full name and signature, not by the name alone.
8. **The types of the entries have to fit** (2026-12-25). `SequenceEqual<T>` calls its arguments through `IEnumerable<T>` and the comparer through `IEqualityComparer<T>`, and nothing before the call checks that they are that: the types are only in the signatures.
   Measured on .NET 11.0.1: for a comparer or a `List` of another class the runtime does not find the interface and throws `EntryPointNotFoundException`. An array of another class it takes, throws nothing, and the comparer runs its method on objects of a class the method was not compiled for. The model has no place for them, because an array there knows only that its entries are objects. So a last pass of `ProgramPaths.cs` follows the exact types of all objects, and `ProgramTypes.cs` says which converts to which without a cast. Everything else ends in `SEL1101` with the offset.
   At first the pass ran only in a program that calls `SequenceEqual` and followed arrays, lists, comparers and delegates; since [issue 280](https://github.com/simon-ai-labs/selvage/issues/280) it runs in every program and follows the classes of the assembly as well. Why a class matters without `SequenceEqual` is in [ADR-05](ADR-05-objects-enums-lambdas.md), "The class of an object".
   - A type that is known to be another one is refused where it is used as the other. A place for a class of the assembly takes nothing else than null and what is known to be of that class.
   - Into any other place, such as one for an interface, may also go a value whose type does not say whether it converts, such as a collection of a library for an `IEnumerable<T>`. The type of that place then counts for nothing, and what is read there is refused where the type matters: in `SequenceEqual`, `EqualityComparer<T>.Create`, a member of `List<T>`,
     the call of a delegate, a type test, a cast, `Dispose`, a field, and a place for a class of the assembly. The pass runs until it finds no more such places.
   - C# conversions stay: a class to its base classes and interfaces, an array to its generic interfaces, an array of a derived class to one of the base class, `out` and `in` type arguments, a method that takes a base class in a delegate, null, and one of several types behind `?:`.
   - The delegate counts as well. It calls its method without a check, so an entry of another class would come to a method compiled for its own class.
   - The object a delegate is made on is one more argument of its method. Its type is compared with the class of the method like any other argument.
   - What the initializer of a `static readonly` field stores ([ADR-30](ADR-30-objects-in-static-fields.md)) counts like a store of the program, also through the parameters of the constructors it calls. The delegate of a lambda in such an object has the type its constructor names if the lambda takes and returns exactly what that says; otherwise its type is not known.
   - What comes from elsewhere is believed to be what its signature says: the arguments of the method with the rule, and what other code of the assembly has stored in the fields of the objects it gets.
   - What a type of the assembly derives from comes from the DLL, with the arguments of a generic one put in. For a type of the core library it comes from the .NET the tool runs on. A type of any other assembly is known to be `object` and nothing else.
9. **The signature of a reference is that of a member .NET has** (2026-12-25). A reference to `Func<Row, bool>.Invoke` can ask for a `Row` where the member takes the type parameter. For the model both are references, but the runtime looks for a method with exactly this signature and throws a `MissingMethodException`.
   So the whole signature of a described member of `object`, `string`, `IDisposable`, `Nullable<T>`, `Action`, `Func` and of the exceptions of [ADR-12](ADR-12-exceptions-and-loops.md) is compared with the members of the .NET the tool runs on, and the constructor of a delegate type of the assembly with `void (object, native int)`. The members of `List<T>`, `EqualityComparer<T>`, `Enumerable`, `Monitor` and `BigInteger` were
   compared before.
10. **Every member of another assembly has to be there** (2026-12-25, [issue 288](https://github.com/simon-ai-labs/selvage/issues/288)). Decision 9 left out the members that are known by their types alone, before a `throw`. The proof never comes to them, but the runtime looks for them when it compiles the method, so one that is not there breaks every call.
    That needs no changed DLL: a later version of a library next to the DLL, without the method, is enough. Now `ReferencedAssemblies.cs` looks up every type and every member of another assembly that a reached method names, the described ones of decision 9 included, and no longer asks by reflection. It reads files as data and loads none.
    - **Which file.** The one the runtime takes: for .NET that of the shared framework the tool runs on (`Microsoft.NETCore.App`), for a library `<name>.dll` next to the verified DLL. If both have the name, the file of .NET counts, unless the other one has a higher assembly version, or the same and a higher file version. Then the runtime takes the higher one if the `.deps.json` of the application lists it with these versions, as the SDK writes it, and that of .NET otherwise
      (`deps_resolver.cpp` in .NET 11.0.0, and tried with both). The tool does not know the application, so both files have to have what the DLL names; one with a lower version than the reference asks for is left out. What is not in `Microsoft.NETCore.App` is looked for in the other shared frameworks installed with the same version, such as `Microsoft.AspNetCore.App`.
      Whether the application refers to these is not known either, so a file there and one next to the DLL both have to have it.
      The facades of .NET (`System.Runtime`, `netstandard`) and libraries can say that another assembly has the type now; that is followed.
    - **Whether it loads.** A library next to the DLL is refused if it is a reference assembly, is no pure IL and no ReadyToRun file, has the resources of a language, or is built for another platform than the process: that of the DLL if this is built for one, that of the tool if it is `AnyCPU`. The runtime finds or loads none of them.
    - **What is compared.** The assembly has the name of the reference and at least its version. The type is there, open to the DLL (public, or internal with an `InternalsVisibleTo` for it), a struct if the signature says so, and has as many type parameters. For `newobj` and `callvirt` no signature need say what the type is; there it must not be a struct, because the model takes the value for an object. The one exception is `newobj` for the builder of an interpolated string in .NET, which the model describes as a value of its own ([ADR-40](ADR-40-built-texts.md)).
      An interface that a type of the assembly implements is an interface, and its base class is neither one nor `sealed`. A `ref struct` stands only as an argument of a type that says `allows ref struct`, or in a field of another one. The method is there, in the type or (not a constructor) in a base class, with the same calling convention, number of type parameters, result and parameters. Every type in these is compared by the assembly that declares it, and modifiers count.
      The method is public, protected or open to a friend. `newobj` needs a constructor of a class that is not abstract, `callvirt` a method of an object, `call` one that is not abstract. The methods of interfaces and base classes that a loaded type implements explicitly are looked for as well and have to be ones that can be overridden: virtual and not `sealed`. Whether a protected method may be called here the runtime asks only at the call itself, where the model has no next step.
    - **If it is not so**, the rule ends in `SEL1101` with the name of the member or type. The same holds if the library is not next to the DLL, as for an enum of another assembly ([ADR-05](ADR-05-objects-enums-lambdas.md)): the counterexample search could not run the method either. The output directory of a class library has the DLLs of its projects but not those of its packages; `CopyLocalLockFileAssemblies` puts them there.
    - **What the types are built on** ([issue 295](https://github.com/simon-ai-labs/selvage/issues/295)). A later version of a library can have everything the DLL names and still keep a type from loading, also one of the assembly. So `ReferencedLoading.cs` goes through the types a reached method names, with their base classes, interfaces, type arguments, constraints and the structs in their fields, in the DLL and in the libraries,
      and asks what the loader asks (`methodtablebuilder.cpp`, `methodtable.cpp`, `typedesc.cpp`, `siginfo.cpp` and `class.cpp` in .NET 11.0.0):
      a class that is not abstract has code for every method without a body, its own, inherited, or a default implementation in one of the interfaces; an overridden method is not `sealed`, is open to the class, gets no less access, no more constraints and a result that is one of the class above, also where a class between the two changed it; what a class implements explicitly belongs to one of its interfaces or base classes;
      no class, no static field and no struct but a `ref struct` holds a `ref struct`, no array has one as its entry, and no struct holds itself behind another one;
      every type argument meets the constraints, with `in` and `out` as .NET converts them; and `in` and `out` of an interface still go with the interfaces it names. `unmanaged` and `notnull` are marks of the compiler that the runtime does not read; an `unmanaged` one still asks for a struct. Which of two default implementations is the better one, .NET asks only at the call, where the model has no next step.
      A generic type is looked at once, with its type parameters in the place of the arguments.
      Its virtual methods have places, as in .NET: `A(X)` and `A(string)` of a class `B<X>` keep one each in `B<string>`, where they have the same signature, and an override in a class of `B<string>` takes the last of them, whatever the other one says. So the order in which a library declares them decides whether the class loads.
      A constraint such as `where X : IEnumerable<int[,]>` keeps a type from loading in .NET 11.0.1, which reads the generic interface wrongly behind an array with several dimensions (`DoAccessibilityCheckForConstraintSignature`), so it is refused with every version of the library.
      What the type parameters of a generic method ask for is looked at like that of a type. .NET asks some of that only at the call, so a type can be refused here that .NET loads. The types of .NET itself count as ones that load, and their constraints are asked like all others.
      The message names the type, the member and the file: `K, which has no code for Its.I::More in Lib.dll`.
    - **Compared with the runtime.** A program outside the repository made random libraries with interfaces, abstract classes, overrides with other results and access, constraints, variance, `ref struct`s in fields and structs that hold each other. In half of the trials, a second library was compiled against the first version, too.
      In the other versions some types were made anew, had the same members in another order, or had one more method somewhere, which a type argument gives the same signature as one that was there. The program compiled a DLL against one version and asked the extractor and .NET 11.0.1 about each type of the DLL and of the second library with the others:
      6000 trials, 44 935 pairs of a DLL or a second library and a version of the first one, 231 975 types. No type that .NET does not load was accepted. 31 714 were refused by both and 435 only by the extractor: 397 for a type argument that does not meet a constraint where the loader does not ask, as in a result type or for a method, 27 for an override of a method of a base class with other type arguments now, 11 for other reasons.
      The first comparison had only the DLL itself, no such methods and no such structs. In 1800 trials of this kind, the extractor from before accepted 511 of 69 930 types that .NET does not load: it took the first of two such methods, and did not ask about a `ref struct` in a field or an array, a struct that holds itself and a constraint with an array of several dimensions.
      The 13 427 types of .NET 11.0.1 (`Microsoft.NETCore.App`) and the 10 630 types next to a program with 13 packages, such as Entity Framework Core, Autofac and Newtonsoft.Json, are all accepted by this question, and all of them load. Not in the comparison: how large a type is, how its fields lie, and generic types that need each other without an end (A28).
    - **Attributes** are not looked up. The runtime reads the ones that matter here by their name alone, and the model does the same. Fields of other assemblies are outside the profile, whether they are there or not.
    - **What is refused although it works:** a nested type that is protected and used by a derived class, such as `EventSource.EventData`, and `new` for a struct of another assembly whose value nobody uses.
    - **What is left** is in A28 in [assumptions.md](../assumptions.md).

## Correction (2026-12-25)

Until then nothing compared the types of decision 8. In a DLL in which the call named another class than its arrays have, or the comparer or its delegate was one for another class, a rule that says the result is `Spec.SameValues` was proven, while the DLL throws because of the comparer, or runs the method behind it on objects of another class. No C# compiler writes such code, and the search finds the input
only if it tries it. The published 1.0.1 and 1.1.0 prove such a rule; 1.0.0 does not know the call.

Neither did anything compare the signatures of decision 9 for `Invoke` of an `Action` or a `Func`: with a reference to a method that .NET does not have a false rule was proven. In a trial with one such rule 1.1.0 proves it, 1.0.1 leaves it open (`SEL3002`) and 1.0.0 refuses it (`SEL1009`).

## Consequences

- **Trust base.** `Model.lean`, `Paths.lean` and `Rule.lean` change; that the methods of .NET behave as in the table is the new assumption
  A20 ([assumptions](../assumptions.md)). `Decode.lean`, the axioms and the toolchain lock are unchanged. `Observe.lean` and `Count.lean` are new and proven.
- **Compared with the runtime.** `ProgramModelTests` runs methods over lists, compiled in Release and Debug, in the model and on the .NET runtime.
- **Preconditions and small ranges.** The input that shows that a precondition can be met (`Satisfiable.lean`) may hold lists; Lean checks that
  a list stands where the method has a list. A program that calls one of these methods of .NET is never proven by `small-range`, because the call uses the heap.
- **Exceptions.** The model names the exception these methods raise as [ADR-12](ADR-12-exceptions-and-loops.md) does: `ArgumentNullException` for a null
  argument, `ArgumentOutOfRangeException` for an index outside a list. `ProgramModelTests` compares it with the runtime. A rule cannot prove such an exception with
  `Spec.Throws` yet; there it stays open.
- **Counterexamples.** The search makes lists as it makes arrays: null, up to three entries, the same list twice, equal lists with one place changed.
- **Covered:** `for` and `while` with an index over a `List<T>`; `SequenceEqual` on two arrays or two lists with a comparer that the method makes with
  `EqualityComparer<T>.Create` from a method or a lambda without captured variables; in any order, a loop that compares the numbers of a counting method.
- **Later extensions.** [ADR-13](ADR-13-finite-traversal.md) covers the two-argument overload for a pair of finite reverse iterators over int arrays. Since
  [ADR-29](ADR-29-new-arrays.md) a comparer can change an array; then the rule stays open, because .NET reads each entry when its turn comes.
- **Refused although .NET runs it** (decision 8): what C# converts because of a class of another assembly than the core library, if the type then matters. That is `SequenceEqual` on such a collection (`SortedSet<T>`) or on an array of such a class as one of its base class, the call of a delegate that became one of another type through such a class,
  and a type test, a cast or `using` on a variable, a parameter, a result or a field of another type that such an object was put into (a method with the parameter `Exception e` that asks `e is MyException` and is called with an exception of a library). Also the call of a delegate whose type has a pointer among its arguments, and these questions about an array of pointers.
  **A rule about such a method can have been proven and now ends in `SEL1101`**, without a search.
- **Outside ADR-14:** `foreach` over a list; `SequenceEqual` without a comparer, with one from a field or a parameter, or on entries that are a `Nullable<T>` or a struct; on arrays the call `a.SequenceEqual(b, …)`,
  which the compiler binds to `MemoryExtensions` (write `Enumerable.SequenceEqual(a, b, …)`); LINQ such as `All`, `Count` and `Order`; sorting; spans and `IEnumerable<T>`;
  a list as a result, in a field, or changed by the method; a list against an array; more than one pair in a rule.
- **Evidence.** The digest of the library changes, so every rule is proven again. The contract format gets `anyOrder` and the list types; a
  contract without them keeps its digest.
