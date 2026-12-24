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
   - constants, `null`, strings, and fields of the type that an earlier initializer has set;
   - `new` of a class of the assembly whose constructors, up to `Object::.ctor`, only put parameters and constants into fields of the new object. The class and its base classes have no
     static constructor or are `beforefieldinit`; such a one does not run, because nothing on this list reads a static field of theirs. None of them has a finalizer;
   - `new()` without arguments of `object`, `System.Threading.Lock`, `List<T>`, `Dictionary<K,V>` and `HashSet<T>`, the last two for `string` also with `StringComparer.Ordinal`;
   - `[key] = value` in the initializer of a new `Dictionary<K,V>`, with a constant key that is an integer, `bool`, `char`, an enum or a `string` and not `null`. The indexer replaces an entry with the same key and does not throw. That
     and what the constructors do was read in the code of `System.Private.CoreLib` that the .NET SDK 11.0.101 installs;
   - a lambda without captured variables as `Action`, `Func` or a delegate type of the assembly. Its code does not run.
3. **The types have to load.** C# compiles types that no runtime loads, for example with an object and a number on the same bytes, of a gigabyte, or with generic interfaces that need ever new instances of each other.
   The first use of one throws. So the type of the field, the classes that are created, the types of the parameters and fields in their constructors, those of the static fields that get a value, and the type arguments of
   collections and delegates are checked with their base classes, interfaces and structs, the types around them, the constraints of their generic methods and the results of covariant overrides. Only what is known to load passes: from other assemblies the types
   of .NET itself and enums read from their DLL, and from this one types that are not generic, with automatic or sequential layout, methods with ordinary flags, at most 32 000 bytes (those of the structs in it
   included, estimated high on purpose), at most 10 000 members with those of the base classes, and at most 100 types that one needs or that stand in each other. Inline arrays and arrays with more than 32 dimensions are refused.
4. **References are compared by class.** A parameter or a field of a class of the assembly takes only an object of that class or a derived one, because the model believes the declared class of what it reads there. A `bool` takes only 0, 1 or another `bool`.
5. **A field that gets one of these new objects always holds the same object and is never `null`.** This is the `Static.instance` that the model already has for the object of a lambda. The field is `readonly`, not
   `[ThreadStatic]`, and the store in the initializer is the only instruction of the assembly that stores to it or takes its address or token. No other member reference names such a field, and no
   `UnsafeAccessor` of the assembly, with which .NET hands out private members, reaches a static member. The same holds for a constant and for the fields in which C# keeps delegates (ADR-05), whose class has to load as well; the runtime and so the extractor know `ThreadStatic` and `UnsafeAccessor` by their names, also when the
   assembly declares them itself.
6. **The load is not a method that creates the object.** Then every load would give another one, and "always the same" would be false.

## What the model claims, and what not

- **The content is unknown.** Any code may have changed the object before the call. A rule about a field of it stays open, also if the class cannot change.
- **The class is known up to derived ones.** It is the class the initializer creates, which can be more than the type of the field says. That this is the exact class is stated only for a `sealed` one; a virtual
  call on an object of another class stays outside. Of an `object`, a `Lock` and a collection nothing but the two facts of decision 5 is known.
- **Whether two fields hold the same object is not claimed.**
- A `static readonly` field with a delegate and one that takes over the object of another field are harmless next to a constant, but reading them stays outside.

## Limits

- An initializer with more than 20 000 instructions and a constructor with more than 100 parameters: the compiler of the runtime has limits.
- Arrays, also the empty one (`[]`), a collection with entries made by `Add` (`{ 1, 2 }`, `{ key, value }`), a capacity, every other comparer, collections of structs, and every other call.
- A constructor that calls a method, sets a property, makes an object of its own, such as a `List<T>`, or calls another constructor of its class (`: this(...)`).
- `double`, `float` and `decimal`, a computed value (`Limit + 1`), and a static constructor in the source.
- A type with a base class, an interface or a struct field from a generic type of the assembly or from a library outside of .NET, also as the type that has the constant.
- Every static field, also those with the delegates of lambdas, in an assembly with an `UnsafeAccessor` for a static field or a static method, whichever it names. Accessors for members of an object do no harm.
- Like everywhere, an exception for want of memory is not considered (A25). That types load is checked only for static fields. For the type of a method and those it uses in its body it is an assumption (A28): a rule about such a method can be
  proven although a call throws, also with `1.1.0` ([issue 130](https://github.com/simon-ai-labs/selvage/issues/130)).
  Flags and tables of metadata that contradict each other, a private type named from outside, and a class that lacks a method its interface asks for are not looked for: no compiler writes them, and the runtime
  throws where the type is used.
- Code that changes a string or the inside of a delegate, for example through `MemoryMarshal.AsMemory` or an `UnsafeAccessor` for a private field of .NET, writes to memory that .NET does not hand out. It is not considered,
  as in [ADR-22](ADR-22-constants-in-static-fields.md) (A23).
- The search runs one process for many inputs. If a method depends on what an earlier call wrote into such an object, a counterexample can need that call as well.

## How it is checked

- `ProgramModelTests` runs methods that use such fields in the model and on the .NET runtime, compiled with and without optimization: a constant next to objects, that an object is never null, the same on every load
  and another one than a new one, its class, a write to it, a virtual call and a `lock`.
- `ProgramExtractorTests` has every case of the list, every neighbour that is refused, with its message, and initializers no compiler writes.
- Several rounds of an independent attempt to get false rules proven found that a first version accepted types that do not load, some of them only as the type of a parameter or in a tuple, a `ThreadStatic` declared in the source, `UnsafeAccessor` and, in IL no compiler writes, objects of a wrong
  class. Decisions 3 to 5 are the answer; `ProgramExtractorTests` has these cases.
- `samples/Programs/Levels.cs` has three methods, proven, and with one defect each refuted.
