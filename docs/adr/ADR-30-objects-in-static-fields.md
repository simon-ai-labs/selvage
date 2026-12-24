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
     static constructor or are `beforefieldinit`; such a one does not run, because nothing on this list reads a static field of theirs;
   - `new()` without arguments of `object`, `System.Threading.Lock`, `List<T>`, `Dictionary<K,V>` and `HashSet<T>`, the last two for `string` also with `StringComparer.Ordinal`;
   - `[key] = value` in the initializer of a new `Dictionary<K,V>`, with a constant key that is an integer, `bool`, `char`, an enum or a `string` and not `null`. The indexer replaces an entry with the same key and does not throw. That
     and what the constructors do was read in the code of `System.Private.CoreLib` that the .NET SDK 11.0.101 installs;
   - a lambda without captured variables as `Action`, `Func` or a delegate type of the assembly. Its code does not run.
3. **A field that gets one of these new objects always holds the same object and is never `null`.** This is the `Static.instance` that the model already has for the object of a lambda. The field is `readonly`, not
   `[ThreadStatic]`, and the store in the initializer is the only instruction of the assembly that stores to it or takes its address or token.
4. **The load is not a method that creates the object.** Then every load would give another one, and "always the same" would be false.

## What the model claims, and what not

- **The content is unknown.** Any code may have changed the object before the call. A rule about a field of it stays open, also if the class cannot change.
- **The class is known up to derived ones.** It is the class the initializer creates, which can be more than the type of the field says. That this is the exact class is stated only for a `sealed` one; a virtual
  call on an object of another class stays outside. Of an `object`, a `Lock` and a collection nothing but the two facts of decision 3 is known.
- **Whether two fields hold the same object is not claimed.**
- A `static readonly` field with a delegate and one that takes over the object of another field are harmless next to a constant, but reading them stays outside.

## Limits

- Arrays, also the empty one (`[]`), a collection with entries made by `Add` (`{ 1, 2 }`, `{ key, value }`), a capacity, every other comparer, collections of structs, and every other call.
- A constructor that calls a method, sets a property, makes an object of its own, such as a `List<T>`, or calls another constructor of its class (`: this(...)`).
- `double`, `float` and `decimal`, a computed value (`Limit + 1`), and a static constructor in the source.
- Like everywhere, an exception for want of memory is not considered (A25), and neither is IL that stores a value of another type than the field has into an enum of another assembly, which C# does not write.
- The search runs one process for many inputs. If a method depends on what an earlier call wrote into such an object, a counterexample can need that call as well.

## How it is checked

- `ProgramModelTests` runs methods that use such fields in the model and on the .NET runtime, compiled with and without optimization: a constant next to objects, that an object is never null, the same on every load
  and another one than a new one, its class, a write to it, a virtual call and a `lock`.
- `ProgramExtractorTests` has every case of the list, every neighbour that is refused, with its message, and initializers no compiler writes.
- `samples/Programs/Levels.cs` has three methods, proven, and with one defect each refuted.
