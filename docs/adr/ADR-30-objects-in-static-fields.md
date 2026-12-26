# ADR-30 - Objects in `static readonly` fields

**Status:** accepted and implemented (2026-12-24). Extends [ADR-22](ADR-22-constants-in-static-fields.md). **The trusted extractor changes:** it accepts more static constructors, and it names
more fields that always hold the same object. The Lean definitions, the axioms and the lock are unchanged; only two comments of the proof library say more.

## Context

By ADR-22 a `static readonly` field counted only if every static field of its type got a constant. One table, one cache or one shared object in the type put all its static fields
outside (`SEL1101`), also the constants ([issue 113](https://github.com/simon-ai-labs/selvage/issues/113)).

## Decision

1. **The whole static constructor is checked, and all of it has to be harmless.** The runtime runs it once, before the first access to a static field of the type
   ([ECMA-335, II.10.5.3](https://www.ecma-international.org/publications-and-standards/standards/ecma-335/)). Three things could go wrong:
   - An exception in it turns every use of the constant into a `TypeInitializationException`, whichever initializer threw.
   - A method called from it could read the constant while it is still 0.
   - The runtime chooses the moment of the run, because the type is `beforefieldinit`. That is not observable only if nothing in it has an effect outside of the new objects.
2. **Harmless is a list, and everything else is refused.** The body runs in a straight line, without jumps, protected regions and local variables, and stores to static fields of its own type only:
   - constants, `null`, strings whose token names an entry of the heap of strings, and fields of the type that an earlier initializer has set;
   - `new` of a class of the assembly whose constructors, up to `Object::.ctor`, only put parameters and constants into fields of the new object. The class and its base classes have no
     static constructor or are `beforefieldinit`; such a one does not run, because nothing on this list reads a static field of theirs. None of them has a finalizer;
   - `new()` without arguments of `object`, `System.Threading.Lock`, `List<T>`, `Dictionary<K,V>` and `HashSet<T>`, the last two for `string` also with `StringComparer.Ordinal`;
   - `[key] = value` in the initializer of a new `Dictionary<K,V>`, with a constant key that is an integer, `bool`, `char`, an enum or a `string` and not `null`. The indexer replaces an entry with the same key and does not throw. That
     and what the constructors do was read in the code of `System.Private.CoreLib` that the .NET SDK 11.0.101 installs;
   - a lambda without captured variables as `Action`, `Func` or a delegate type of the assembly. Its code does not run.
3. **The types have to load, so only simple ones pass.** C# compiles types that no runtime loads, for example with an object and a number on the same bytes, of a gigabyte, or a sequential class derived from an
   ordinary one. The first use of one throws, and the reasons for that are too many to list. So an initializer may name only numbers, `bool`, `char`, `string`, `object`, reference types of .NET, one-dimensional arrays
   and, of the assembly, enums, delegate types and **simple classes**: not generic, without interfaces, with the layout C# gives a class by default, derived from `object` or another simple class, with fields of the types
   in this list only, no generic, imported or specially marked method, and no override with another result type. What a type on the list names, and the type around a nested one, has to be on it as well; at most 100 types
   and 10 000 members. A constant in an enum, also one of .NET or of a library, passes anywhere; only an enum of the assembly with the mark of a `ref struct` does not.
   **The type that holds the field** can be any class, struct or interface, as before. It is checked for the causes known by now: an explicit or extended layout, inline arrays, size, constraints of generic methods, results
   of covariant overrides, method flags, and types of the assembly that are generic or of a library in its base classes, interfaces and struct fields. That this finds every cause is not claimed (A28).
4. **References are compared by class.** A parameter or a field of a class of the assembly takes only an object of that class or a derived one, because the model believes the declared class of what it reads there. A `bool` takes only 0, 1 or another `bool`.
5. **A field that gets one of these new objects always holds the same object and is never `null`.** This is the `Static.instance` that the model already has for the object of a lambda. The field is `readonly`, not
   `[ThreadStatic]`, and the store in the initializer is the only instruction of the assembly that can store to it, as [ADR-22](ADR-22-constants-in-static-fields.md) says in decision 2. No
   `UnsafeAccessor` of the assembly, with which .NET hands out private members, reaches a static member. The same holds for a constant and for the fields in which C# keeps delegates (ADR-05), whose class has to load as well; the runtime and so the extractor know the attributes
   `ThreadStatic`, `UnsafeAccessor`, `IsByRefLike` and `UnmanagedCallersOnly` by their names, also when the assembly declares them itself, with any constructor.
6. **The load is not a method that creates the object.** Then every load would give another one, and "always the same" would be false.

## What the model claims, and what not

- **The content is unknown.** Any code may have changed the object before the call. A rule about a field of it stays open, also if the class cannot change.
- **The class is known up to derived ones.** It is the class the initializer creates, which can be more than the type of the field says. That this is the exact class is stated only for a `sealed` one; a virtual
  call on an object of another class stays outside. Of an `object`, a `Lock` and a collection nothing but the two facts of decision 5 is known.
- **Whether two fields hold the same object is not claimed.**
- **"Always" means during one call of the verified method.** IL can call a static constructor again, which no compiler writes, and then the field holds another object. If the method itself does that,
  the model carries out the store; between two calls no rule can notice it.
- A `static readonly` field with a delegate and one that takes over the object of another field are harmless next to a constant, but reading them stays outside.

**This also changes what counts as the code of a method anywhere, not only here:** a method, constructor or lambda with an attribute of the name `UnmanagedCallersOnly` is outside the model (`SEL1101`). The runtime throws when managed
code calls it. C# refuses such a call itself, but not if the assembly declares the attribute with another constructor.

## Types in method bodies

Until [issue 130](https://github.com/simon-ai-labs/selvage/issues/130) nothing looked at the types a method uses. A rule about a method that creates an object of a type that does not load was proven although the call throws, if the search
did not reach that path. So the check for the type that holds a field now covers every method the program reaches: the type around it, the types of its parameters, result and variables, and those its instructions and
handlers name. A method that needs a type with a known obstacle is `SEL1101`, with the type as the reason. Two things differ from the check around a constant, so that no ordinary method is lost:

- **Generic types of the assembly** pass, unless their definition names one of them with a type argument put together from type parameters (`A<A<T>>`, `A<List<T>>`): such a type can need ever new instances and does not load.
  One type may do so if that ends: in its base class, an interface or a constraint, with an argument that becomes at most about twice as large, and with no way from there back to it (`class Table<K, V> : Items<KeyValuePair<K, V>>`).
  A second one next to it is refused, also where the runtime would load both. So is a type that names itself in a generic interface or base class of the assembly (`struct Id<T> : IValue<Id<T>>`); with an interface of .NET, such as `IEquatable<Id<T>>`, it passes.
  All definitions together may need 500 instances of the generic types of the assembly: if each type names the next one with two different arguments (`struct A<X, Y, Z> { static B<Y, Z, int> a; static B<Y, Z, string> b; }`), their number
  doubles with every type as long as there are type parameters left, and with 22 such types of 22 parameters the runtime ended the process. The definitions count with their own type parameters as arguments, too: a struct with eight
  of them that names itself in two static fields with these in another order ended it as well.
  A type argument may take 1024 bytes, estimated from above: each field counts eight bytes more than it takes, and one with a struct 64 more. Arrays with up to 32 dimensions pass outside of constraints.
- **Types of libraries outside .NET** pass if the library next to the DLL has them, open to it, as a struct or not as the signature says, with as many type parameters, and as an interface, a base class or a `ref struct` only where one can stand (since 2026-12-25, [ADR-14](ADR-14-lists-comparers-any-order.md), decision 10). Its base classes, interfaces, constraints and overrides are looked at as those of the assembly are, in the same decision, and so are the layout it names, how its fields lie and how large it is.

The causes found with it count everywhere: a struct that stands in its own fields as a type argument (`struct S { A<S?> a; }`), also by way of another one; an interface with a variant type parameter in the constraint of
a static method; an explicit layout in a generic type or one nested in it; more than 32 000 bytes of arguments, where each counts at least eight, and more than 100 parameters. A struct may name itself only where the runtime was seen to load it: directly as the
argument of `ImmutableArray`, `ArraySegment`, `Memory` or `ReadOnlyMemory`, or of a generic struct whose own values, beside addresses, do not depend on the type argument. An explicit layout passes if no reference is in it, and an inline array if
it is small.

Measured on the Release DLLs of Selvage and of all samples: 2969 of 6778 methods are accepted, with the check and without it. Refusing the types of libraries as well would have cost 98 of 2567 in an earlier measurement.

## Limits

- An initializer with more than 20 000 instructions and a constructor with more than 100 parameters: the compiler of the runtime has limits.
- Arrays, also the empty one (`[]`), a collection with entries made by `Add` (`{ 1, 2 }`, `{ key, value }`), a capacity, every other comparer, collections of structs, and every other call.
- A constructor that calls a method, sets a property, makes an object of its own, such as a `List<T>`, or calls another constructor of its class (`: this(...)`).
- `double`, `float` and `decimal`, a computed value (`Limit + 1`), and a static constructor in the source.
- An object of any other class: with an interface, a record, one with a struct such as `int?` or `DateTime` in a field, a `[Serializable]` one. A list, a set or a dictionary of structs or of enums of .NET or a library.
- A constant in a type with a base class, an interface or a struct field from a generic type of the assembly or from a library outside of .NET.
- In method bodies some types are refused though the runtime loads them (`SEL1101`). An explicit layout with a struct of .NET in it passes only for `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`, `decimal`,
  `Half`, `Int128` and `UInt128`, not for others such as `FILETIME`, `Vector4`, `Index` or `Range`. A ref struct of the assembly as a type argument passes only for `Func` and `Action`, not for `Predicate`, `Comparison`,
  `IEnumerable`, `IEquatable` (`ref struct R : IEquatable<R>`) or a generic type of the assembly, also where that says `allows ref struct`.
  A struct with 13 fields of `decimal` or `DateTime`, or with 64 of `int`, is too large by the estimate to be a type argument of a generic type of the assembly (`Page<Order>`); for one of .NET (`List<Order>`) it passes.
  A generic class or struct of the assembly with a field of a generic struct of the assembly whose argument is put together from type parameters (`class Cache<K, V> { Option<(K, V)> last; }`) is refused, although the runtime loads it.
  A struct that stands in its own fields behind an `ImmutableArray` in a generic struct of the assembly (`struct Items<T> { ImmutableArray<T> a; }`) is refused, too.
- Every static field, also those with the delegates of lambdas, in an assembly with an `UnsafeAccessor` for a static field or a static method, whichever it names. Accessors for members of an object do no harm.
- Like everywhere, an exception for want of memory is not considered, and neither is the end of the stack (A25): a method that passes a struct of 31 000 bytes 270 times needs more than the 8 MB a thread has on Linux. That the types of an initializer load follows from the list. For the type with the field and the types in method bodies only the known causes are
  looked for (A28). A class that lacks a method its interface asks for is refused since [ADR-14](ADR-14-lists-comparers-any-order.md), decision 10. Flags and tables of metadata that contradict each other, and a base class, an interface, a constraint or a struct in a field
  that is private somewhere else, are refused there as well; no compiler writes them.
- Code that changes a string or the inside of a delegate, for example through `MemoryMarshal.AsMemory` or an `UnsafeAccessor` for a private field of .NET, writes to memory that .NET does not hand out. It is not considered,
  as in [ADR-22](ADR-22-constants-in-static-fields.md) (A23).
- The search runs one process for many inputs. If a method depends on what an earlier call wrote into such an object, a counterexample can need that call as well.

## How it is checked

- `ProgramModelTests` runs methods that use such fields in the model and on the .NET runtime, compiled with and without optimization: a constant next to objects, that an object is never null, the same on every load
  and another one than a new one, its class, a write to it, a virtual call and a `lock`.
- `ProgramExtractorTests` has every case of the list, every neighbour that is refused, with its message, and initializers no compiler writes.
- Seven rounds of an independent attempt to get false rules proven found that a first version accepted types that do not load, in each round for other reasons, a `ThreadStatic` declared in the source, `UnsafeAccessor` and, in IL no compiler writes, objects of a wrong
  class. Decisions 3 to 5 are the answer; `ProgramExtractorTests` has these cases.
- `samples/Programs/Levels.cs` has three methods, proven, and with one defect each refuted.
