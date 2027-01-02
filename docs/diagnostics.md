# Diagnostics

By default, errors stop the build. SEL1102 to SEL1105 are warnings and SEL5001, SEL5002 and SEL5003 are informational. With [selvage.config](quickstart.md#selvageconfig), only SEL1101, SEL2001, SEL2002, SEL3001, SEL3002 and SEL3004 can become build warnings after a completed check of the DLL. SEL4024 can warn on delivery of those same bytes with open rules when `publish` is `warning`. Tool failures and altered evidence remain errors.

Every code has a section here: what it means, what to do, and for the codes that a user meets in the code also an example that fails and its correction. `selvage explain SEL1013` prints the section without a network.
Every section has an anchor, for example `#sel1013`. The link behind a message of the analyzer leads to it, on
the page as it was at the release of the installed version. The packages up to 1.1.0 link to the page of the main branch.

## Contract (analyzer in the editor and in the build)

SEL1003 and SEL1101 are found by the verification and SEL1102 by the build; the editor does not show them.

### SEL1001

The contract uses a construct or a type that a clause cannot use.

Unsupported construct or unsupported type in the contract, including a condition with more than 500 operations inside each other (`a + b + c` counts as two) and clauses that are more than that together ([ADR-72](adr/ADR-72-rules-that-are-too-large.md)), and an expression with more than 4096 terms when it is written out: some constructs use an operand more than once, such as the joined texts of two enums with 14 names each, a conditional in the condition of another one, `GetValueOrDefault` or `Math.Clamp`, and inside each other they multiply it ([ADR-44](adr/ADR-44-integer-math-and-null-guard.md)). Also a part of a joined text that is no string, a number as text in another way than `ToString(CultureInfo.InvariantCulture)` of an `int` or a `long`, the text of an enum with a format, with `[Flags]`, with two constants of one value, over `uint`, `long` or `ulong` or of another assembly ([ADR-64](adr/ADR-64-numbers-and-enums-as-text.md)), or a hole with an alignment or a format ([ADR-31](adr/ADR-31-joined-texts.md)), and an interpolated text with five and more parts in a project that has a `DefaultInterpolatedStringHandler` of its own ([ADR-40](adr/ADR-40-built-texts.md)). For [Spec.SameValues](structural-comparison.md) this includes open classes, recursion, unsupported fields, expansion beyond 128 fields, arrays or lists that are not parameters, arrays of other entries than `int`, `long`, an enum over them or a sealed class of the assembly, and a second pair of them in any order. The condition of `Any`, `All` or `Count` is refused if it is no lambda with one expression, stands in another one, reads an entry of another array or list, or ends in an exception for some entry ([ADR-63](adr/ADR-63-any-and-all.md), [ADR-73](adr/ADR-73-conditions-over-entries.md), [ADR-74](adr/ADR-74-searches.md)); it may name parameters, fields and the result, and at a loop local variables. `Take(n)` before it needs an `int` that is a parameter, a variable at a loop, a field or the result. It also stands for an entry of an array or a list at an index that is neither a constant from 0 to 255 nor such an `int` (`xs[r + 1]`: say it with a variable or a second clause), for one at such an index that is read for anything but a number, a truth value or a comparison with null ([ADR-79](adr/ADR-79-entries-at-a-position.md)), and for an access after `Spec.Old(a)`, which has to stand around the whole access ([ADR-29](adr/ADR-29-new-arrays.md)). `Spec.SameValuesInAnyOrder` needs two such arrays or lists. Also a key of a set, a list or a dictionary that is no constant, parameter, field or result, or of the type `uint` or `ulong`, and such a question through an interface that a class of the assembly implements ([ADR-62](adr/ADR-62-questions-for-a-key.md)). Also a user-defined conversion where a clause names an object, a string or a `Nullable`, as in `r == (Money)(string?)null`: the operator is code of the user.

```csharp fails
[Verify]
public static int Tax(int cents)
{
    Spec.Requires(cents is >= 0 and <= 1000);
    Spec.Ensures((int r) => r >= 0 && r <= cents);

    return cents / 5;
}
```

**What to do.** Write the clause with the operators and types of [ADR-01](adr/ADR-01-contract-language.md). A value that needs more belongs into the method; the clause then says what is true of the result.

```csharp works
[Verify]
public static int Tax(int cents)
{
    Spec.Requires(cents >= 0 && cents <= 1000);
    Spec.Ensures((int r) => r >= 0 && r <= cents);

    return cents / 5;
}
```

### SEL1002

The contract calls a method or a property that a clause cannot call.

Disallowed call in the contract: every method, and every property except one that only returns a field of the same type and the `Length` of an array or a string; for a partial property the getter of the implementing part counts. Allowed are integer `Math.Min`, `Math.Max`, `Math.Clamp` ([ADR-44](adr/ADR-44-integer-math-and-null-guard.md)), `ReferenceEquals`, `Spec.Old`, `Spec.SameValues`, `Spec.SameValuesInAnyOrder`, for strings `string.Equals` (with a `StringComparison` only `Ordinal`), `string.IsNullOrEmpty` and `string.Concat` with two to four strings, `ToString(CultureInfo.InvariantCulture)` of an `int` or a `long` and `ToString()` of an enum ([ADR-64](adr/ADR-64-numbers-and-enums-as-text.md)), for a `Nullable<T>` `HasValue`, `Value` and `GetValueOrDefault` ([ADR-20](adr/ADR-20-nullable-values.md)), asking a set, a list or a dictionary for a key with `Contains`, `ContainsKey` and the indexer ([ADR-62](adr/ADR-62-questions-for-a-key.md)), `Any`, `All` and `Count` with a condition over an array or a list ([ADR-63](adr/ADR-63-any-and-all.md)), `Any()` and `Count()` of one ([ADR-74](adr/ADR-74-searches.md)), and `Zero`, `One`, `IsZero` and `IsOne` of `BigInteger` ([ADR-36](adr/ADR-36-biginteger-values.md)).

```csharp fails
private static bool IsSmall(int a) => a < 100;

[Verify]
public static int Same(int a)
{
    Spec.Requires(IsSmall(a));
    Spec.Ensures((int r) => r == a);

    return a;
}
```

**What to do.** Write the condition out in the clause, for example the comparison that a helper method makes. A clause has to be readable without its helpers, because the proof is about exactly what it says.

```csharp works
[Verify]
public static int Same(int a)
{
    Spec.Requires(a < 100);
    Spec.Ensures((int r) => r == a);

    return a;
}
```

### SEL1003

No input is known that satisfies the precondition.

It is not proven that an input satisfies the precondition, usually because the `Spec.Requires` contradict each other. The proof file names such an input and Lean checks it; which one comes from the search, so an input that the search does not find is missing here too.

```csharp fails
[Verify]
public static int Same(int a)
{
    Spec.Requires(a > 10);
    Spec.Requires(a < 5);
    Spec.Ensures((int r) => r == a);

    return a;
}
```

**What to do.** Read the `Spec.Requires` together: usually two of them contradict each other, and the rule would say nothing. Correct them. If an input exists that the search does not find, make the conditions simpler, or bound the values by constants.

```csharp works
[Verify]
public static int Same(int a)
{
    Spec.Requires(a > 5);
    Spec.Requires(a < 10);
    Spec.Ensures((int r) => r == a);

    return a;
}
```

### SEL1004

The contract reads data that is not part of the call.

Access to data outside the contract: static fields, also `static readonly` ones, and captured variables. Instance fields are read from a parameter, `this` or the result.

```csharp fails
private static int limit = 100;

[Verify]
public static int Cap(int a)
{
    Spec.Ensures((int r) => r <= limit);

    return a > limit ? limit : a;
}
```

**What to do.** Hand the value in as a parameter, or use a `const`. The rule then says for which value it holds.

```csharp works
private const int Limit = 100;

[Verify]
public static int Cap(int a)
{
    Spec.Ensures((int r) => r <= Limit);

    return a > Limit ? Limit : a;
}
```

### SEL1005

The rule is incomplete.

Incomplete rule (for example `[Verify]` without `Spec.Ensures` and `Spec.Throws`), or `Spec.Old` where there is no value before the call: outside `Spec.Ensures`. Also reported for a direct call to `Spec.SameValues` outside a clause, for `Spec.Throws` in a `[Transition]`, and at a loop: when one loop of the method has `Spec.Invariant` or `Spec.Decreases`, every loop needs exactly one `Spec.Decreases`, and none may stand inside another one.

```csharp fails
[Verify]
public static int Half(int a)
{
    Spec.Requires(a >= 0);

    return a / 2;
}
```

**What to do.** Add what is missing: usually a `Spec.Ensures` that says what is true of the result. A method without a statement worth proving needs no `[Verify]`. If a further `Spec.Ensures` names the return value differently, the editor offers the name of the first one.

```csharp works
[Verify]
public static int Half(int a)
{
    Spec.Requires(a >= 0);
    Spec.Ensures((int r) => r >= 0 && r <= a);

    return a / 2;
}
```

### SEL1006

The contract converts a value in a way a clause cannot.

Unsupported conversion in the contract where it names a value, for example a user-defined or a narrowing one, also a `Spec.Ensures` whose lambda parameter has another type than the return value.

```csharp fails
[Verify]
public static int Sum(int a, int b)
{
    Spec.Ensures((int r) => r == (int)((long)a + b));

    return a + b;
}
```

**What to do.** Compare values of the same type, or use a conversion that keeps every value, such as `int` to `long`. The parameter of the lambda in `Spec.Ensures` has the type of the return value. If the parameter of `Spec.Ensures` has another type than the method returns, the editor offers the return type.

```csharp works
[Verify]
public static int Sum(int a, int b)
{
    Spec.Ensures((int r) => r == (long)a + b);

    return checked(a + b);
}
```

### SEL1007

The rule ID is invalid.

Invalid rule ID.

**What to do.** Use a letter followed by letters and digits. With `[Verify]` at the method no ID has to be written.

### SEL1008

Two rules have the same ID.

Duplicate rule ID.

**What to do.** Give one of them another ID. With `[Verify]` at the method no ID has to be written.

### SEL1009

`[Verify]` stands at a member that cannot carry a rule.

Target method outside the profile: `[Verify]` on an operator, a finalizer, the accessor of an event, an event without accessors (`[method: Verify]`), a local function or a lambda, on a primary constructor (`[method: Verify]` at the class; it has no body in which a clause could stand, and only one that has to keep a `Spec.Always` is checked), at a place where the compiler ignores it with the warning CS0657, such as a property, a generic or an `async` method, one with a `ref`, `out` or `in` parameter, an instance member of a struct or an interface (in a struct no lambda can read `this`, CS1673; a static method or getter can carry a rule), any member of a `ref struct`, of a generic type or of an extension block, more than 16 parameters, a static method without parameters (a static getter is allowed), or a parameter or result of another type than `bool`, an integer type from `sbyte` to `ulong`, an enum (not one of .NET itself), a `Nullable<T>` of one of these, `BigInteger`, `decimal`, `string`, a class or struct of the assembly and a tuple of two to seven parts of types that a parameter can have (the message names a part that is none); a parameter or result may also be an array of `bool`, `byte`, `ushort`, `int`, `uint`, `long`, `ulong`, an enum over them, `string` or a sealed class of the assembly, or a `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>` of `int`, `long`, an enum over them, `string`, a sealed class or a struct of the assembly or a tuple ([ADR-61](adr/ADR-61-lists-in-fields-and-interfaces.md), [ADR-76](adr/ADR-76-lists-as-a-result.md)). A parameter may further be such a list of any other class of the assembly, an `IEnumerable<T>` of what a list can hold, or an `ImmutableArray<T>` of any of these entries ([ADR-77](adr/ADR-77-more-sequences-and-entries.md)). `IEnumerable<T>` is no result: a query behind it would run after the method has ended.

```csharp fails
[Verify]
public static bool TryHalf(int a, out int half)
{
    Spec.Ensures((bool r) => r == (a >= 0));

    half = a / 2;
    return a >= 0;
}
```

**What to do.** Move the decision into a static method that takes values, or into an ordinary method of a class, mark that one and call it from here.

```csharp works
public static bool TryHalf(int a, out int half)
{
    half = a / 2;
    return IsAllowed(a);
}

[Verify]
public static bool IsAllowed(int a)
{
    Spec.Ensures((bool r) => r == (a >= 0));

    return a >= 0;
}
```

### SEL1010

The contract uses an overloaded operator.

Overloaded operator in the contract, except those of `BigInteger` in [ADR-36](adr/ADR-36-biginteger-values.md) and of `decimal` in [ADR-48](adr/ADR-48-decimal-values.md). For a record this includes `==` and `!=` between two objects, and with `null` unless the record is sealed and neither it nor a base record has an `Equals` written by hand: the operator of the compiler asks the `Equals` of the object. `is null` is always allowed.

```csharp fails
public record Price(int Cents);

[Verify]
public static bool Same(Price a, Price b)
{
    Spec.Requires(a is not null && b is not null);
    Spec.Ensures((bool r) => r == (a == b));

    return a.Cents == b.Cents;
}
```

**What to do.** Compare the fields that matter, or use `is null` or `ReferenceEquals` for the object itself.

```csharp works
public record Price(int Cents);

[Verify]
public static bool Same(Price a, Price b)
{
    Spec.Requires(a is not null && b is not null);
    Spec.Ensures((bool r) => r == (a.Cents == b.Cents));

    return a.Cents == b.Cents;
}
```

### SEL1011

The contract uses `dynamic`.

`dynamic` in the contract.

```csharp fails
[Verify]
public static int Same(int a)
{
    Spec.Requires((dynamic)a > 0);
    Spec.Ensures((int r) => r == a);

    return a;
}
```

**What to do.** Give the value its type.

```csharp works
[Verify]
public static int Same(int a)
{
    Spec.Requires(a > 0);
    Spec.Ensures((int r) => r == a);

    return a;
}
```

### SEL1012

A `Spec` call stands where it cannot be read as a clause.

A `Spec` call is not a statement of its own at the start of the method body (in a branch, loop, lambda or local function, or after the first other statement). Only constants and local functions may stand between the clauses. `Spec.Invariant` and `Spec.Decreases` belong at the start of the body of a `for`, `foreach`, `while` or `do` loop of the method itself and are reported anywhere else. In a `foreach` the lambda can take the number of entries the loop has gone through, `Spec.Invariant((int passed) => ...)`, and `Spec.Decreases` can be left out ([ADR-80](adr/ADR-80-foreach.md)).

```csharp fails
[Verify]
public static int Limit(int a)
{
    if (a < 0) return 0;

    Spec.Ensures((int r) => r >= 0);
    return a;
}
```

**What to do.** Move the clauses to the start of the method body, before the first other statement; those of a loop to the start of the body of that loop. The editor offers to move a clause that reads nothing but parameters the method never assigns.

```csharp works
[Verify]
public static int Limit(int a)
{
    Spec.Ensures((int r) => r >= 0);

    if (a < 0) return 0;
    return a;
}
```

### SEL1013

A `Spec` call stands in a member without `[Verify]`.

A `Spec` call in a member without `[Verify]`; without the attribute nothing is proven.

```csharp fails
public static int Half(int x)
{
    Spec.Ensures((int r) => r <= x);

    return x / 2;
}
```

**What to do.** Mark the method with `[Verify]`, or remove the clause. The editor offers the attribute.

```csharp works
[Verify]
public static int Half(int x)
{
    Spec.Requires(x >= 0);
    Spec.Ensures((int r) => r <= x);

    return x / 2;
}
```

### SEL1014

The initial state of a workflow does not satisfy `Spec.State`.

The initial state of a `[Transition]` does not satisfy `Spec.State`. The proof would say nothing about the state in which every sequence starts.

```csharp fails
[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
public static int Next(int state, int action)
{
    Spec.State((int s) => s == 1 || s == 2);
    Spec.Step(state);

    return state;
}
```

**What to do.** Correct `InitialState`, or the condition in `Spec.State` that excludes it.

```csharp works
[Verify, Transition(InitialState = 1, StateCount = 3, ActionCount = 2)]
public static int Next(int state, int action)
{
    Spec.State((int s) => s == 1 || s == 2);
    Spec.Step(state);

    return state;
}
```

### SEL1015

A step of a workflow leads to a state that `Spec.State` excludes.

`Spec.Step` leads from a valid state, with an action that `Spec.Requires` admits, to a state below `StateCount` that `Spec.State` excludes. A value that is no state number, such as an error value or an encoded result, is not reported.

```csharp fails
[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
public static int Next(int state, int action)
{
    Spec.State((int s) => s <= 1);
    Spec.Step(action == 1 ? 2 : state);

    return action == 1 ? 2 : state;
}
```

**What to do.** Follow the state and the action that the message names. Correct the step, or `Spec.State` if the state is a valid one.

```csharp works
[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
public static int Next(int state, int action)
{
    Spec.State((int s) => s <= 1);
    Spec.Step(action == 1 ? 1 : state);

    return action == 1 ? 1 : state;
}
```

### SEL1016

`Spec.Throws` names an exception that cannot be told apart.

`Spec.Throws` names an exception that the model does not tell apart. It has to be exactly one of `ArgumentException`, `ArgumentNullException`, `ArgumentOutOfRangeException`, `ArithmeticException`, `DivideByZeroException`, `FormatException`, `IndexOutOfRangeException`, `InvalidOperationException`, `NotImplementedException`, `NotSupportedException`, `NullReferenceException` and `OverflowException` of the namespace `System`; a base class such as `Exception` says nothing about the type.

```csharp fails
[Verify]
public static int Checked(int a)
{
    Spec.Throws<Exception>(a < 0);
    Spec.Ensures((int r) => r == a);

    if (a < 0) throw new ArgumentOutOfRangeException(nameof(a));
    return a;
}
```

**What to do.** Throw one of the exceptions named above. An exception class of your own can be thrown, but the rule cannot name it; if the rule should only be about the inputs for which the method returns, exclude the others with `Spec.Requires`, provided the callers rule them out.

```csharp works
[Verify]
public static int Checked(int a)
{
    Spec.Throws<ArgumentOutOfRangeException>(a < 0);
    Spec.Ensures((int r) => r == a);

    if (a < 0) throw new ArgumentOutOfRangeException(nameof(a));
    return a;
}
```

### SEL1017

A rule is written with `Verify.For` in a project that is verified.

`Verify.For(...)` outside a contract project of its own, at its line. The required rules of a project are its methods with `[Verify]`, so such a rule would be read and then not checked. It is reported in a project in which a method carries `[Verify]`, by the analyzer as well and also when the project is read with `--contracts`, and in every project read with `--project` or verified by the build. A rule in this form is never proven, not even in a contract project of its own. Write the rule in the method, with `[Verify]` and `Spec.Ensures` ([ADR-01](adr/ADR-01-contract-language.md)). In a project without `[Verify]` the analyzer is silent, because it cannot know whether the project is read as a contract project.

**What to do.** Write the rule in the method, with `[Verify]`, `Spec.Requires` and `Spec.Ensures`.

### SEL1018

The rule of a class, `Spec.Always`, cannot be used.

`Spec.Always` stands at a wrong place, in a class that cannot have such a rule, names something else than private fields of the object, or one of these fields is written where no rule can be proven: for another object, by reference, in a lambda, a local function, an event accessor or a nested type. The message says which, at its place. A constructor or a method that writes one of the fields cannot have a `Spec.Requires`, because nothing checks it at the caller ([ADR-66](adr/ADR-66-rules-of-a-class.md)).

```csharp fails
public class Wallet
{
    private readonly long _cents;

    private void Holds() => Spec.Always(_cents >= 0L);

    [Verify]
    public Wallet(long cents)
    {
        Spec.Throws<ArgumentOutOfRangeException>(cents < 0L);

        if (cents < 0L) throw new ArgumentOutOfRangeException(nameof(cents));
        _cents = cents;
    }
}
```

**What to do.** Make the class sealed, put `Spec.Always` alone into a private method without parameters, and write the fields only by an assignment in a constructor, a method or an accessor of the object itself. Refuse an input that would break the rule with an exception and `Spec.Throws`.

```csharp works
public sealed class Wallet
{
    private readonly long _cents;

    private void Holds() => Spec.Always(_cents >= 0L);

    [Verify]
    public Wallet(long cents)
    {
        Spec.Throws<ArgumentOutOfRangeException>(cents < 0L);

        if (cents < 0L) throw new ArgumentOutOfRangeException(nameof(cents));
        _cents = cents;
    }
}
```

### SEL1101

The method, or one it calls, does something that is outside the model.

A structural owner or its complete instance field layout differs from the DLL, a LINQ producer is outside the supported [finite traversal](adr/ADR-13-finite-traversal.md), a query of `Where` or `Select` goes somewhere else than into another one, `ToArray` or `ToList`, for example into a field, a lambda, another method or the result ([ADR-75](adr/ADR-75-queries.md); end it with `ToArray()` where it is made), a result of `Enumerable.Reverse` goes somewhere else than directly into `Enumerable.SequenceEqual` with another one (into a variable, a comparison by reference or another call), or the method or one it calls is outside the CIL model, with its name and the reason: a call into another assembly, a struct other than `Nullable<T>`, `BigInteger`, `decimal` and those of the assembly ([ADR-23](adr/ADR-23-structs.md)), a member of `BigInteger` or `decimal` that [ADR-36](adr/ADR-36-biginteger-values.md) or [ADR-48](adr/ADR-48-decimal-values.md) does not describe, a number or an enum as text in another way than [ADR-64](adr/ADR-64-numbers-and-enums-as-text.md) and [ADR-71](adr/ADR-71-text-of-a-long.md) describe, a struct that is changed in place or stands in a field, the address of a variable for anything but reading a struct or calling its methods, a struct read from a local variable before anything has been stored to it on every path (C# writes that only for a struct without fields, or one whose fields are all such structs) or from a variable after a constructor that writes to it in place has thrown, an `initobj` for another type than that of the variable, a `Nullable<T>` or a struct in the place of one of another type (compilers do not write these three), a call of a delegate where the program also makes one that takes another `Nullable<T>` or struct in the same place and it is not known that this one cannot come there ([ADR-20](adr/ADR-20-nullable-values.md)), an object, an array, a list, a comparer or a delegate used as one of another type to which it does not convert without a cast (compilers do not write that), or one whose type is not known, because an object of a class of a library stands in a place of another type, given to `SequenceEqual` or to a comparer, asked for its class by `is`, `as`, a pattern or a cast, disposed of or, as a delegate, called ([ADR-05](adr/ADR-05-objects-enums-lambdas.md), [ADR-14](adr/ADR-14-lists-comparers-any-order.md)), a type or member of another assembly that is not there as the reference names it, is not open to the DLL, takes any number of arguments (`__arglist`), is a native method (`DllImport`), belongs to a library that has a native method with `SuppressGCTransition` or leads to one (.NET can look for that before the call; the same for a method marked `AggressiveOptimization` if the assembly has or leads to one), or is used in another way than it is declared (a `new` for a struct as if it were an object, an explicit implementation of a method that is not virtual), also in front of a `throw` that is never reached (the runtime looks for it when it compiles the method; in the .NET the tool runs on, or in the library next to the DLL, for example because that is another version), or a type that the runtime cannot load with the library next to the DLL, because it has no code for a method of an interface or an abstract class, overrides one that is `sealed` or closed there, has a type argument that does not meet a constraint, holds a struct that needs its own layout (`struct S { ImmutableArray<S?> a; }`), names an interface that is a class or a struct there or is above itself, or two that its type arguments make the same, has two overrides for one method, has an interface or an abstract class as a type argument that leaves a static method of its constraint without code or has two for it, needs itself with ever larger type arguments, may be too large, has too many members, belongs to a chain of more than 100 structs in fields of an object, 200 structs or interfaces or 1000 types, has a layout or a flag of a method that .NET does not take there, or belongs to a library with a module initializer, which can throw before the method runs (the message names the type, the member and the file; build the DLL against that version), or whose library is not next to the DLL or cannot be loaded, because it is built for another platform or is a reference assembly (the message names the file; for the packages of a class library set `CopyLocalLockFileAssemblies`; [ADR-14](adr/ADR-14-lists-comparers-any-order.md)), an `EqualityComparer` for a `Nullable<T>` or a struct, a string for anything but the comparisons of [ADR-21](adr/ADR-21-strings-by-content.md), the length and characters of [ADR-28](adr/ADR-28-length-and-characters.md), the joins of [ADR-31](adr/ADR-31-joined-texts.md) and the interpolation of [ADR-40](adr/ADR-40-built-texts.md) (so not for a `char`, a number, an alignment, a format or `string.Join`), an assembly with a type `System.String` of its own, one that refers to a type whose name holds a dot, a slash, a square bracket or a bar, or to a nested one with a namespace, or that has two types whose namespace and name read alike (compilers write none of these, [ADR-05](adr/ADR-05-objects-enums-lambdas.md)), one in which the name of a type, method, field or referenced assembly holds U+FFFD, as every byte reads that is no UTF-8, a character at an index that is no constant from 0 to 255, a new array whose length is no constant from 0 to 256, that holds something else than integers, `bool`, enums, strings or objects of the assembly, or that has three or more constants other than 0, `false` and null, the address of an entry of an array, an array of strings handed on as another type where the program also reads entries of an array of objects, the length of an array compared with 0 by `==`, `!=` or `>` ([ADR-29](adr/ADR-29-new-arrays.md)), two different strings with the same number in the model, a static field other than a `static readonly` one with a constant or a new object, one that something else in the assembly than its initializer can write ([ADR-22](adr/ADR-22-constants-in-static-fields.md)), or an initializer of its type that may throw or run other code, with its offset ([ADR-30](adr/ADR-30-objects-in-static-fields.md)), a static field used as a field of an object (`ldfld`, `ldflda` or `stfld`, with which the runtime ignores the object; compilers do not write that) or a field of an object used as a static one ([ADR-05](adr/ADR-05-objects-enums-lambdas.md)), a virtual call or delegate whose target is not known, a method that another one replaces by an explicit override (`.override` in IL, also what C# writes for an override with another result type) in its class or in one down to that of the object, or can replace because a base class of another assembly can tie the two, or an override that depends on whether two types of the same name from different assemblies are the same ([ADR-05](adr/ADR-05-objects-enums-lambdas.md)), an exception filter (`when`) that uses more than the type of the exception, parameters and local variables, stores to a variable that is read elsewhere, reads one that a `finally` inside of the `try` changes, or asks for an interface or a type of another assembly ([ADR-37](adr/ADR-37-exception-filters.md)), a jump into or out of a protected region, a `catch` for a generic type or for something that is no type of the assembly, a `catch` or a base type that has the name of one of .NET and comes from another assembly than the core library (compilers write that only with `extern alias`), an explicit implementation of `IDisposable.Dispose` ([ADR-26](adr/ADR-26-protected-regions.md)), the enumerator of a list used in another way than `foreach` does, a `foreach` over a `List<T>` whose entries are not described, a program that goes through a list with `foreach` and can replace or remove an entry of one ([ADR-80](adr/ADR-80-foreach.md)), `Monitor` otherwise than `lock` uses it ([ADR-27](adr/ADR-27-lock.md)), an opcode with its offset, a path that is not valid code with its offset (the runtime refuses such a method as a whole; compilers rarely write one), the use of a member or a type argument the method has no access to, or of an abstract method or class as if it were not, a token in the code that names no string, type or member where the instruction needs one (compilers do not write these), a type, field or method with metadata flags the model does not know, with these flags as a hexadecimal number ([ADR-16](adr/ADR-16-self-verification.md); C# writes such flags for example for `ComImport` and `SuppressUnmanagedCodeSecurity`), an abstract method with a body or without an override where a class can have objects (compilers do not write that), a type whose flags, signatures or tables contradict each other, or an assembly whose tables are out of order (compilers do not write these; [ADR-14](adr/ADR-14-lists-comparers-any-order.md), decision 10), a type that the runtime may not load, for example with overlapping fields, too large, or in need of too many instances of generic types, or arguments of more than 32 000 bytes together ([ADR-30](adr/ADR-30-objects-in-static-fields.md)), a static constructor or module initializer that runs before the method, a method for which the runtime does more than its IL says, for example takes the lock of `MethodImplOptions.Synchronized`, or an enum of another assembly whose DLL has other members than the one the contract was compiled with. The next step at the end of the message is to take what it names out of the method and to pass its result in.

```csharp fails
[Verify]
public static int Rounded(int cents)
{
    Spec.Requires(cents >= 0 && cents <= 100000);
    Spec.Ensures((int r) => r >= 0);

    return (int)Math.Round(cents / 100.0);
}
```

**What to do.** Take what the message names out of the method and pass its result in. The decision that remains can be proven. If the message names a DLL or a type that cannot be loaded, build against the version that is next to the DLL.

```csharp works
public static int Rounded(int cents) => NotNegative((int)Math.Round(cents / 100.0));

[Verify]
public static int NotNegative(int rounded)
{
    Spec.Ensures((int r) => r >= 0 && (rounded < 0 || r == rounded));

    return rounded < 0 ? 0 : rounded;
}
```

### SEL1102

The named target framework is not verified.

The named target framework has no evidence. Only `net11.0` is verified. For a project targeting several frameworks, each other target produces this warning in every configuration, including when packing or publishing with `--no-build`. A project without a `net11.0` target fails to build with SEL4021. Overriding the verification target can cause SEL4020.

**What to do.** Rely on the proof only for `net11.0`. Check which framework is delivered, also with `--no-build`.

### SEL1103

The file with the kept proofs cannot be used.

This is a warning. The proof file could not be read, has an unknown format or belongs to other tools or libraries. The build proves every rule again. Commit the regenerated file.

**What to do.** Nothing in the code. Commit the file that the build has written anew; never edit it.

### SEL1104

The build could not write the file with the kept proofs.

This is a warning. The build could not write the proof file. Check permissions and free space, then build again.

**What to do.** Give the build write access to the project directory, or free space on the disk.

### SEL1105

The local proof store could not be used, or an entry of it was refused.

This is a warning. The [local proof store](adr/ADR-50-local-proof-store.md) of this user could not be used, or an entry of it was refused because it was changed, is incomplete, or belongs to another proof, user or machine. Lean proves the affected rules again, and a refused entry is deleted.

**What to do.** Nothing, the rules were proven again. If the message comes back, run `selvage live purge`; if it names the key, delete the key and the store.

Every build of `net11.0` is verified, in every configuration. One without `Optimize`, such as Debug, is compiled once more with the same command line, but optimised and without the symbol `DEBUG`, and its rules are proven for this
optimised form ([ADR-41](adr/ADR-41-every-build.md)). The diagnostics are the same. Its own DLL is not delivered (SEL4024).

A name in a clause means what it means at that place in the source. A constant (`const`, enum member,
`nameof`) of any type and visibility stands for its value, as long as the expression around it is a `bool`, `int`,
`long` or enum value. An enum that is `private` or `file` local cannot be converted to in a clause (SEL1001), and neither can one of a library that no name
leads to, because the project declares a type with the same full name and the reference has no alias. A clause that
does not compile, for example because of an unknown name, is blocked by the error of the C# compiler (`CS...`); no
second diagnostic is added.

## Verification result

### SEL2001

The rule is refuted: an input was found for which the DLL violates it.

Status: Refuted.

Counterexample. The diagnostic is placed at the reached `return` line and names the inputs by parameter name, the actual value or the exception the DLL throws, for a rule about objects also the fields it names after the call, the expected value where it is unambiguous, the violated postcondition with its location, or the clause whose own `checked` arithmetic overflows for this input, and, for `[Transition]`, the shortest event sequence from the initial state. The input comes from the catalog, from the search or, where a proof about numbers stayed open, from the SAT solver of Lean; in every case the DLL was run with it. In a build without `Optimize` the message says `the optimised form` in place of `the DLL`: it is not about the one in `bin/Debug`.

```csharp fails
[Verify]
public static long Outstanding(long total, long paid)
{
    Spec.Requires(total >= 0 && paid >= 0);
    Spec.Ensures((long open) => open >= 0);

    return total - paid;
}
```

**What to do.** Follow the input through the code. Normally the code is wrong. If the rule is wrong, correct what it says. Only if the callers guarantee that the input cannot occur, exclude it with `Spec.Requires`; the rule then says nothing about it any more.

```csharp works
[Verify]
public static long Outstanding(long total, long paid)
{
    Spec.Requires(total >= 0 && paid >= 0);
    Spec.Ensures((long open) => open >= 0);

    return total > paid ? total - paid : 0;
}
```

### SEL2002

A recorded business example returns another value on the DLL.

Status: Refuted.

A recorded business example returns a different value on the DLL.

**What to do.** Correct the code. If the example is wrong, whoever is responsible for the rule corrects it in the catalog.

### SEL2003

A call violates the precondition of the method it calls.

Status: Refuted.

The input shown reaches a call that violates the named precondition. Lean checks the call arguments and the heap at entry.

**What to do.** Correct the arguments or guard the call.

### SEL3001

The rule is open: it is not proven, and no input that violates it was found.

Status: Unknown.

Proof open: the automation does not cover the method and the search found no counterexample, Lean does not accept the generated proof, or the time budget is used up. Lean also leaves a path open that needs too many linear constraints, which happens with products of variables ([ADR-05](adr/ADR-05-objects-enums-lambdas.md)). The message names the clauses that could not be shown, or that the method may not return for every input, how many inputs were tried, and one path on which each of them is open: its decisions with their lines and how they went, up to the line at which it leaves the method. The path ends earlier where a decision cannot be expressed through the values before the call, for example after a call, and is missing in a method without a decision, or if each path is shown on its own; after 32 questions about the paths of one rule none is followed further. Lean is asked in one process for all clauses, in one more for the conditions of loops, and in one more for each decision that the paths go on. `SelvageTimeoutSeconds` is the limit for the proof. All questions after it share a quarter of that, at least 60 seconds and never more than the limit itself; what is not asked when it is used up is named like what was refused. If the proof reached its limit, the message says `The proof did not end within ... s. Not decided in the time left: ...` and names, without a path, what Lean did not show on its own either. That is not decided, and does not mean that it is wrong. If a rule names exceptions and it is open whether the method ends as it says, the message also names what the model does not describe before a `throw`, in the method and the ones it calls: methods of .NET, for example `System.String::Trim`, exceptions that are not thrown at once, for example an inner one, and a caught exception that the code uses ([ADR-12](adr/ADR-12-exceptions-and-loops.md)). An input for which the code comes to one of them leaves the rule open. The message names them all, also those that the path above does not come to, so they are possible reasons and need not be the only one; what Lean printed is in the evidence only. With `--catalog` also a rule without source code to generate a proof from: it names a statement instead of a contract, or the contract project does not declare it with `[Verify]` at the method; the message says which. No counterexample is invented. The message ends with the next step for what is open: a clause, the return, a loop, the time or a method that is not covered. None of them starts with `Spec.Requires`: a condition there makes the rule say less and is right only if the callers guarantee it.

For a loop the message names the first condition that is not shown, in this order: the code before the loop ends without an exception; the invariant holds before the first pass and `Spec.Decreases` is not negative there; a pass and the code after it end without an exception;
a pass keeps the invariant; `Spec.Decreases` is never negative; it is smaller after each pass. "Not shown" does not mean "false". If the loops are shown and a clause is not, it does not follow from what `Spec.Invariant` says where the loop ends.
That a pass keeps the invariant is also named where a pass makes an object (a literal text is one), or writes to an object from before the call. No clause helps there: make the object, or take the text into a local variable, before the loop ([ADR-12](adr/ADR-12-exceptions-and-loops.md)).

```csharp fails
[Verify]
public static int Discount(int cents, int quantity)
{
    Spec.Requires(cents >= 0 && cents <= 1000 && quantity >= 0 && quantity <= 1000);
    Spec.Ensures((int r) => quantity < 10 || r % 4 != 2);

    var square = cents * cents;
    return quantity >= 10 ? square : 0;
}
```

**What to do.** Follow the next step at the end of the message. First check the clause by hand for the path that is named, because an open rule can be a wrong one that the search did not refute. If it holds, move the hard part out of the method and prove the decision that remains. A condition in `Spec.Requires` makes the rule say less; add one only if the callers guarantee it.

```csharp works
private static int Square(int cents) => cents * cents;

public static int Discount(int cents, int quantity) => Discounted(Square(cents), quantity);

[Verify]
public static int Discounted(int square, int quantity)
{
    Spec.Requires(square >= 0);
    Spec.Ensures((int r) => r == (quantity >= 10 ? square : 0));

    return quantity >= 10 ? square : 0;
}
```

### SEL3002

The proof is too large for the prover.

Status: Unknown.

A fixed limit of Lean was reached: its number of steps, its depth of recursion, or the 4096 MB it may use for one rule; the message says when it was memory. Only what Lean itself calls its limit counts here. A Lean that was ended from outside or crashed is `SEL4010` ([ADR-72](adr/ADR-72-rules-that-are-too-large.md)). A larger time budget does not help; fewer branches and fewer clauses in one method do, which is also the next step the message names.

**What to do.** Split the method or the rule: fewer branches and fewer clauses in one method. A larger time budget does not help.

### SEL3003

It is open whether a call meets the precondition of the method it calls.

Status: Unknown.

A call precondition remains open and no violating input was confirmed. With several possible sites the diagnostic points to the caller.

**What to do.** Check the named clause on each path to the call.

### SEL3004

The proof starts from the rule of the class, and that is not kept everywhere.

Status: Unknown.

The method relies on `Spec.Always` of its class. That is a fact only if every constructor and every method that writes one of its fields is proven to keep it, and the one named in the message is not. The same code says that the DLL writes such a field somewhere without a rule, that a method can throw after it has written one although its rule names an exception, or that a constructor that can throw gives `this` to other code ([ADR-66](adr/ADR-66-rules-of-a-class.md)). If it says that a method "has code that this check does not read", the method contains IL that the check does not know, or that is not valid because the DLL was damaged or changed after it was compiled. Only the rules of this class are open then.

**What to do.** Correct the method that is named; if it has a rule, it has a message of its own. If the DLL was changed after it was compiled, build the project again. Check the input first and write the fields last, and store or hand on `this` only after the constructor has returned.

## Technical errors (code 4)

### SEL4001

A component of the verifier is missing.

A verifier component is missing: the build runs with a .NET SDK older than 11 (when a `net11.0` project uses the package `Selvage.Build`, the restore of such an SDK fails first, with its own `NETSDK1045`), or Lean is not installed and could not be fetched or unpacked.

**What to do.** Install the .NET SDK 11 and run `selvage setup`, or build once with access to the network. With a Lean of your own, name its Lake in `SELVAGE_LAKE`.

### SEL4002

The evidence or the contract does not belong to this DLL.

Evidence or contract does not belong to this DLL: another hash (also with `--delivered`) or other types in the signature; an enum in the rule comes from another DLL than the one the evidence was made with; a declared DLL is missing, belongs to no required rule, differs between `--assembly` and `--delivered`, or changed while the project was read. Also reported, by `verify`, `accept` and `check`, if the DLL is not the one that was compared with the sources of its project, because it was written again after that or was not there yet: with several `--project`, or with `SelvageProject` in a build, a later project compiles an earlier one again with other options, or another process writes the file during the run. Give the project the same options in every build. They differ, for example, if `Directory.Build.props` has a condition on `TargetFramework`: Selvage names the framework, the build of a project that refers to this one does not, and the project file sets the property only later. A run for each project alone does not help, because the next one can compile the first project again and leave a DLL that was not verified. The same bytes written again are no change.

**What to do.** Build again and verify the DLL that is delivered. If the message names options, give the project the same options in every build.

### SEL4003

A required rule is no longer marked in the project.

A required rule from `selvage.required.json` is no longer marked in the project. The file is the one in `--required` or `SelvageRequired`; if none is named, it is looked for next to each project of the run, also by `verify`, `accept` and `check` ([ADR-03](adr/ADR-03-release.md)).

**What to do.** Put `[Verify]` and its clauses back. If the rule is meant to go, the person responsible for it records the change with `selvage approve`.

### SEL4004

The contract is another one than the approved or bound one.

Contract differs from the bound hash, or from the contract approved in `selvage.required.json`; the message names the clauses that are missing or new, or what can be the reason if they read the same (their order, something they use, or another version of Selvage that reads them in another way), and says whether the new contract is weaker (with an input that shows it), at least as strong or equivalent (proven by Lean), or that this is not decided, and why: for example "the approval does not record the contract itself" (the next `selvage approve` does), "the contract in the approval cannot be read" if the file was changed by hand or written by another version of Selvage, or "Lean does not compare contracts about float or double", where only the search for an input that shows a weaker contract answers. It is an error in every case.

**What to do.** Read the clauses that the message names. If the change was not intended, revert it. If it was, the person responsible for the rule records it with `selvage approve`; a weaker contract needs a reason.

### SEL4005

The method of the rule is not in the DLL.

Target method not found, also by `selvage method`. The same code says that a DLL cannot be read, for example because it was cut off or changed while it was copied. That is also said if its metadata has no order or no end: a table that is not sorted, a type that is nested in itself or its own base class, more than 1,000 types in each other in a signature, or a signature with more parameters than it has bytes. No compiler writes such a file. If a library next to the DLL is like that, the rules that need it get `SEL1101` with its name.

**What to do.** Build again. If the method was renamed or has another signature, renew the catalog with `selvage catalog`.

### SEL4006

The method of the rule is in the DLL more than once.

Target method ambiguous, also by `selvage method`.

**What to do.** Name the whole signature in the catalog, or renew the catalog with `selvage catalog`.

### SEL4007

A report or the evidence cannot be read.

Original report or evidence has an unknown format, for example a failure record without a status or with the status "proven", a list with `null` as an entry, a place without a file, or a status as a number; or a file of it cannot be opened, for example because of missing access rights. Then the message gives the reason of the system.

**What to do.** Delete the output directory and verify again.

### SEL4008

The proof uses an axiom that is not allowed.

Proof uses an axiom that is not allowed.

**What to do.** Remove Lean files of your own from the proof directory, run `selvage init` and verify again. If it stays, report it.

### SEL4009

The toolchain is not the pinned one.

Toolchain state differs from `toolchain.lock.json`: another Lean, a Lean archive with another SHA-256 than the pinned one, or a .NET SDK that the pinned version and its `rollForward` do not admit (another feature band, such as 11.0.2xx where 11.0.1xx is pinned). A build with the package, `verify` and `accept` report the SDK once for the run, before Lean is fetched or started; the message names both versions and the `global.json` that selects an admitted one. `init` compares the version of Lean before it compiles the library that all projects of the machine share, and reports it on standard error; the remedy is a `SELVAGE_LAKE` that names the Lake of the pinned version, or none and `selvage setup`. For `check` it is the SDK that the evidence names, reported for each rule; evidence that records none is refused as well. Also a lock that is unreadable, not set or made for another version of Selvage.

**What to do.** Run `selvage doctor`, which names both versions. Then `selvage setup` for Lean, or `global.json` for the .NET SDK.

### SEL4010

A tool failed or a directory cannot be used.

If a file or directory that a command reads or writes cannot be used, the message is `'<path>' cannot be used: <reason>`: the place that `--out` or `--required` names, a file of the evidence that cannot be written or deleted, its lock, `.mcp.json`, also because the disk is full. The command ends with exit code 4 and without a receipt. `selvage bind --format json` answers with one document.

A tool or the probe process failed, or a tool used up its time limit (the message names it: two hours for `lake build Selvage`, one hour for a step of `selvage start`), or a step of `selvage start` failed, whose reason stands above the message; what was done before it stays (for example the method did not end within the time budget, ended the process, needs an assembly that is not next to the DLL or a native library that is not found, or the DLL or one next to it is built for an architecture that cannot run here, such as `x86`: set `PlatformTarget` to `AnyCPU` in its project; a DLL for arm64 is searched on x64 and the other way round, but not one with native code, such as a ReadyToRun DLL that .NET or a package puts next to it: that needs its build without native code or the one for this machine, for example through `RuntimeIdentifier`), or a file of the compiled Lean library is not the one this version was released with, also after a new compilation (nothing is proven then; install the package again and report it), or that library or a proof directory named with `--proofs` or `SelvageProofs` is not found or cannot be created, or that of the evidence cannot be created (in a read-only project directory set `SelvageOutput`), or a file in it cannot be read (for example a link to nothing that an editor leaves while a file is being changed) or changed while the library was compiled. If Lean, Lake or the second kernel ended with an error code, the message gives the code and the first lines of what the tool wrote, at most four lines and 400 characters, with "the generated proof file" in place of its path and without the command line that Lake prints; "without an error message" means that it wrote nothing else. Code 137 means that somebody else ended Lean, most often the system because the memory of the machine was used up; it says nothing about the rule ([ADR-72](adr/ADR-72-rules-that-are-too-large.md)). For the proof of a rule, everything Lean wrote to standard error is in `lean.stderr.txt` in the output directory of the rule, for the build package below `obj/selvage` (if it was more than 16 million characters, Lean was ended and only the first lines are there); for the library, `lake build Selvage` in the directory of the proofs shows everything. A counterexample is still searched for and reported as `SEL2001` if Lean ended this way.

If the method ends the process of the search at one input, for example because recursion gets so deep that the stack overflows, or through `Environment.Exit`, the inputs before it run again. If one of them violates the rule, the result is `SEL2001` with that input. If none does, the message ends with "It was running the input (…)", which names the one at which the process ended.

**What to do.** Read what the message names: a time budget that is used up, a file that is missing next to the DLL, a directory without write access, or memory that other programs take. Correct that and repeat the run.

### SEL4011

The proof directory contains a Lean file that is not allowed there.

The proof directory contains an application-specific Lean file, or a Lean file in it violates the source rule ([soundness](soundness.md#defence-against-false-proofs)), also one of the library. A violation ends `verify`, `accept`, `check` and `approve` before anything is proven or decided, and the message names the file, the line and the construct.

**What to do.** Remove the file that the message names, and run `selvage init`. Selvage writes every proof itself.

### SEL4012

Something else than the required statement was checked.

A different theorem than the required one was checked, or a proof file other than the one Selvage generates for the current contract and the delivered method, or the report of the verifier is about another proof file.

**What to do.** Delete the output directory and verify again. If it stays, report it.

### SEL4013

The rule is proven at a lower level than it requires.

Evidence level is not sufficient.

**What to do.** Verify the DLL instead of a model of it, or have the required level in the catalog changed by the person responsible for the rule.

### SEL4014

Observations on the DLL and the contract contradict each other.

Observations on the DLL contradict the contract, or an example of the catalog has a value that is not one of its type.

**What to do.** Correct the example in the catalog or the precondition that excludes it.

### SEL4015

There is no contract for a rule of the catalog.

There is no contract for the rule.

**What to do.** Name the project with `--contracts`, or renew the catalog with `selvage catalog`.

### SEL4016

The evidence belongs to another profile, or the DLL is not optimised.

Evidence belongs to another profile. In a build: the DLL is not optimised, because `Optimize` is switched off in Release, or a response file does it, or a project in `SelvageProject` does not set it in the configuration of the build. The same with `--configuration` and a configuration without `Optimize`. The message calls every such DLL Debug.

**What to do.** Set `Optimize` to `true` in the configuration that is verified, in the project and not in a response file.

### SEL4017

The evidence was altered or is incomplete.

Evidence was altered, contradicts itself or does not state completely how the proof was produced.

**What to do.** Delete the output directory and verify again. Evidence is never edited.

### SEL4018

The result for a required rule is missing.

The result for a required rule is missing, or what Lean, the second kernel or the comparison of the definitions printed for it is no longer there, or `selvage result` finds no result yet.

**What to do.** Verify all required rules in one run, without `--rule`. After `selvage result`, build the project first.

### SEL4019

The set of required rules cannot be used.

Required set invalid or empty (no method with `[Verify]`, which the build says before it fetches Lean, the file named with `--required` is missing, unreadable or names no rule or one signature twice, an unknown rule in `--rule`), several projects that build an assembly with the same name (verify each in a run of its own), a catalog with contract rules but without `--contracts`, with a rule for another assembly than the one its contract belongs to, with another description of the profile or one that does not require, in the profile of the run, a method that carries `[Verify]`, or a rule written with `Verify.For`, in the project of `--contracts` (the rule is not there, belongs only to other profiles or has `supersededBy`), a catalog with a level or a kind of proof as a number instead of its name (`"Cil"`, not `2`), an invalid or unknown profile (rejected before any file is changed), an app of a single file (`dotnet run app.cs`), which has no project that could be read, or unusable compiler inputs: sources or references that do not exist yet, the key file of a signed project that is not there (also for `check`, which signs nothing), or a method in the DLL that the recorded sources do not contain, for example the output of a source generator. Also unusable is a command line that cannot be read as the compiler read it: an option or response file its parser rejects, the command lines of two calls of the compiler in the item `CscCommandLineArgs`, none at all because the compiler was skipped and a target of the project then changed its files (build again), another output than that of the project, `/generatedfilesout` in a response file, a response file or a target of the project that hides that a source generator fails (`/nowarn` for CS8784 or CS8785, `/warnaserror-`, `/warn:0`: remove it there), an unreadable application configuration, a file name with a percent sign and two hexadecimal digits, a file with compiler inputs that cannot be read or comes from another version of Selvage, or one from another configuration than the run reads (name it with `--configuration`) ([ADR-03](adr/ADR-03-release.md)). Also unusable is a source file whose characters are not known: one that is not UTF-8 in a project without `CodePage`, if the DLL was not compiled in this build (save the file as UTF-8 or set `CodePage`), and one that a source generator wrote without a byte order mark or with the character U+FFFD (the generator has to use `Encoding.UTF8`, and an escape sequence for that character).

**What to do.** Read what the message names. Most often no method has `[Verify]`, or the file in `--required` is missing: mark a method, or record the rules with `selvage approve`.

### SEL4020

The verification of the build was switched off by a property.

The verification of a build of `net11.0` was switched off by a property (`SelvageVerifyOnBuild`, `SelvageTargetFramework`). No configuration may do that.

**What to do.** Remove `SelvageVerifyOnBuild` and `SelvageTargetFramework` from the project, the command line and `Directory.Build.props`.

### SEL4021

The project does not build `net11.0`.

A build of a project that does not build `net11.0`; nothing in it could be proven. Also where a single `TargetFramework` takes the place of a `TargetFrameworks` list that names `net11.0`.

**What to do.** Add `net11.0` to its target frameworks, or move the methods with rules into a project that builds it and remove Selvage from this one.

### SEL4022

An argument cannot be used.

Unusable argument: an unknown command or option, a missing or repeated one, an argument the command does not take, an empty path (`The option --project expects a path.`; spaces alone count as empty), `--catalog` or `--contracts` beside `--project` (their rules would not be checked), or a value outside its range, for example `--timeout` (whole seconds from 1 to 86400) or `--format` (`text` or `msbuild`; `text` or `json` for the commands in [answers.md](answers.md)). `selvage mcp` answers with it if a tool has no such input, if the project is not below its root or not clear, and `selvage mcp --configure` if `.mcp.json` is no JSON that can be completed (a file that cannot be read or written is `SEL4010`). The same check applies to `SelvageTimeoutSeconds` and `SelvageProfile` in the build.

**What to do.** Compare the call with `selvage --help`.

### SEL4023

The verifier ended without an error, but nothing shows that it proved this DLL.

The verifier ended without an error in the build but left no receipt that this very run proved the DLL of this build, or none that it compared the approved rules of the project (`selvage.required.json`, or the file in `SelvageRequired`), for example because the file was changed in the meantime. The message names the file.

**What to do.** Build again. Do not change `selvage.required.json` or the output directory while a build runs.

### SEL4024

The DLL is not delivered, because these bytes are not proven.

Publishing or packing was refused, in whichever configuration: the last verification did not prove the bytes of the DLL to be delivered. This happens above all with `--no-build` after a build that failed, was not verified or never ran, and always in a configuration that does not set `Optimize`, **`Debug` included**: what was proven is the optimised form of its build and not the DLL in the output directory, and the message says so. A project with `GeneratePackageOnBuild` packs in every build, so its Debug build ends with this error; the message names the condition that limits packing to optimised builds, `<GeneratePackageOnBuild Condition="'$(Optimize)' == 'true'">true</GeneratePackageOnBuild>`. That line belongs in the project file, below any line there that sets `Optimize`; in `Directory.Build.props` `Optimize` is still empty, and no build would pack. Also when the project builds no `net11.0`, when the DLL was changed after verification (for example by a signing target that runs after `Build`, see [Signing or rewriting the DLL](quickstart.md#signing-or-rewriting-the-dll)), or when a `selvage check` on the evidence of the build (`obj/selvage`, with a runtime identifier for example `obj/selvage/linux-x64`, for a configuration other than Release `obj/selvage-<configuration>`) did not confirm the release. The message names the DLL and the receipt it looked for. Also when that verification did not compare the approved rules of the project as they are now: it was a run by hand with another file in `--required`, or without the one that `SelvageRequired` names, or `selvage.required.json` was written or changed after it. Then the message names this file. It also holds for the DLL of a project in `SelvageProject`, which the receipt names too: a file that is published or packed under the name of such a DLL must have the proven bytes, also the copy beside the DLL of the project with the rules, which another project can take. That project is verified in the configuration of the build and without the other properties of the command line, so with `-p:Platform=x64` or `-p:DefineConstants=...` another DLL can be proven than the one that is delivered; set such a property in that project or in a `Directory.Build.props`. It is also raised when another project is published, or packed as a tool, that references the one with the rules; without `Optimize` only for `dotnet publish` and `dotnet pack`, or with `NoBuild` or `DeployOnBuild` ([limits](soundness.md)). A build that only computes what a publish would take, as the SDKs for iOS, Mac Catalyst and MSIX packages do, is not refused.

**What to do.** Build with `-c Release` first, then publish or pack exactly that build. For `GeneratePackageOnBuild` take over the condition that the message names.

### SEL4025

The DLL contains native code.

The DLL to be verified or delivered contains native code besides its IL (ReadyToRun or mixed mode). The runtime runs that code, and the proof is about the IL. An unchanged ReadyToRun DLL is refused as well: that its native code does what its IL says is a statement about the compiler that wrote it. Verify and deliver the DLL as the C# compiler wrote it.

**What to do.** Remove `PublishReadyToRun` and similar settings for this DLL, and deliver it as the compiler wrote it.

### SEL4026

The same input gave two different results.

The search ran the method twice on the same input, with the default settings of the runtime and with full optimisation (`DOTNET_TieredCompilation=0`), and the results differ. Either the runtime does not execute the instructions as ECMA-335 describes them (assumption A3), or the method depends on more than its input. Reported only for a method the model covers and for which no counterexample was found.

**What to do.** Remove what the method reads besides its input, such as the time or a static field that changes. If there is nothing of that kind, run it on another version of the runtime and report the difference to its authors.

### SEL4027

The DLL does not come from the project as it was read.

The DLL does not come from the project as it was read. This holds for one named with `--assembly` or `--delivered` and for the one the project builds, also if `selvage verify --project` has just built it. The portable PDB next to it or inside it, if it belongs to the DLL, records how many source files were compiled, the checksum of each, and the options and references of the compiler. One of the files has another content, a file was read that was not compiled, or the compiler version, the C# version, `checked`, the preprocessor symbols or the code page of the sources (`CodePage`) differ. The compiler has to be that of the .NET SDK the project is read with: a project that takes another one from the package `Microsoft.Net.Compilers.Toolset` is refused, so remove the package. Also reported if a DLL is to be proven with the inputs of an earlier build (`--compilation`) whose SDK is no longer installed; build the project again. Also reported if a reference differs: another version of a library or added module, other `Aliases`, another `EmbedInteropTypes`, or one more or less. The message names it; its path does not count. Repeat the properties of the build that decide where the project finds its libraries as environment variables, for example `Flavor=b selvage verify ...`. The build of another project can also have written the library again with other options, in the same run too: give the library the same options in every build. Or build the DLL again: a project it refers to gets another identity if it is compiled from another commit, and with `ProduceReferenceAssembly=false` also in another directory. Also reported if a library shows its internal members (`InternalsVisibleTo`) under the name and key of the DLL and not under those the project was read with, or the other way round: a clause can then name another member. The message names both and the library; repeat the properties the build signed with, for example `SignAssembly=true selvage verify ...`. Another key alone is no difference. To name UTF-8 or no code page is the same if every file is UTF-8. The PDB records the name of a code page and not its number, and the pages 20932 and 51932 are both `euc-jp`: if one of them is named and a file has other characters in one than in the other, only the DLL of the captured build is accepted, for any other one save the file as UTF-8 with a byte order mark. In a file that holds only assembly attributes, the texts of the attributes that describe the assembly (those of `System.Reflection`, without the ones for a key) may be others, because the SDK writes version and source revision there; every other difference in such a file counts, also an attribute more or less, as after a property like `Description` was set for the first time (check out the commit of the DLL then, or build it again). Also reported if the PDB lists fewer files than were compiled: a tool that rewrites the DLL after the compiler writes the PDB again and can leave files out, as Fody does with every file without code. Keep the methods with `[Verify]` in a project without such a tool. Also reported if a file was changed between being read and being compared; run the verification again. Also reported by a build without `Optimize` if a file that the compiler reads was written while the build ran: it compiles twice, and the two could have read another content. Build again; if several builds of one project with different properties run at the same time, give each its own `IntermediateOutputPath`. Also reported for such a PDB that cannot be read, or that records a checksum with an algorithm this version of Selvage does not know (known are SHA-1, SHA-256, SHA-384 and SHA-512, all that `ChecksumAlgorithm` allows). Also reported if a DLL to be proven has no such PDB, or one that does not record the options or references of the compiler: then nothing shows what it was compiled from. A Release build says so before the proofs if `DebugType` is `none` or empty, on Windows also if it is `full` or `pdbonly`; use `portable` or `embedded`, and `CopyOutputSymbolsToPublishDirectory=false` to publish without the PDB. `check` accepts a DLL without a PDB and then compares only to whom the libraries show their internal members (assumption A12).

**What to do.** Save all files and build again. Take the compiler of the .NET SDK, without the package `Microsoft.Net.Compilers.Toolset`.

### SEL4028

The second kernel did not confirm the proof.

Lean accepted the proof, but the second kernel ([ADR-11](adr/ADR-11-second-kernel.md)) did not: it ended with an error, or its answer does not name the required statement, the delivered DLL and only allowed axioms. Also reported if the decision requires the second kernel (`accept`, `--second-kernel`) and the evidence has no answer of it.

**What to do.** Run it again with `--second-kernel`. If the kernels still disagree, do not release, and report the proof file to the authors of Selvage.

### SEL4029

The proof library is not the one of this version.

If this names a lakefile, move custom `lakefile.toml` and `lakefile.lean` files outside the proof directory and run `selvage init --proofs <directory> --name MyAssembly` with the assembly name. The tool checks the complete Lake configuration even in a checkout. Otherwise, a file of the library in the directory of the proofs, `Selvage.lean` or one below `Selvage/`, is missing or is not the one of this version of Selvage. These files say what a rule means, so a proof with others is one about something else. Reported by `verify`, `accept` and `check` before anything is proven or decided, and by `approve` if the directory holds any file of the library. `selvage init` renews the files; a build with `Selvage.Build` does that itself. If the tool and the package have different versions, each asks for its own library: bring both to the same version. `CR LF` instead of `LF` and further files make no other library; a byte order mark or another encoding than UTF-8 does, because Lean refuses such a file. A tool started from a checkout brings no library: it cannot compare, and the result has a note that says so.

**What to do.** Run `selvage init --proofs <directory> --name MyAssembly` with the name of the assembly, and bring the tool and the package to the same version.

### SEL4030

The optimised form of a build without `Optimize` does not compile.

A build without `Optimize`, such as Debug: its optimised form does not compile, so nothing could be proven. The errors of the compiler before it name the lines. Usually the code needs the symbol `DEBUG`: a member stands below `#if DEBUG` and what uses it does not. A Release build ends with the same errors, unless the project defines `DEBUG` there as well. A source generator that fails only in this form (CS8784, CS8785) stops the build here too; one that fails in the compilation of the build itself stops it there, in every configuration, because the rules in its files would be missing ([ADR-41](adr/ADR-41-every-build.md)). If a response file of the project (`CompilerResponseFile`, `csc.rsp`) defines `DEBUG` or switches the optimisation or the portable PDB off, the build says that with SEL4019 instead ([ADR-41](adr/ADR-41-every-build.md)).

**What to do.** Correct the errors of the compiler before this line. Usually a member below `#if DEBUG` is used outside of it.

### SEL4031

`selvage.config` cannot be read.

Cannot read `selvage.config`. Check access and JSON syntax. Use each of `debug`, `release` and `publish` at most once with the exact string `error` or `warning`, and `liveVerification` at most once with `true` or `false`. Other keys are invalid. An editor shows it in the file itself, and no edit is verified until it is corrected.

**What to do.** Correct the key or value that the message names; only `debug`, `release` and `publish` with `error` or `warning`, and `liveVerification` with `true` or `false`, are known.

### SEL4032

An edit could not be verified.

The [verification of edits](quickstart.md#6-verify-while-you-type) gave no verdict. The message says why: the service could not be started or ended, the project was not built yet or was changed since, the text does not compile, or `--trust` is missing. Builds are not affected and never report it.

If the editor sends a change of a file that cannot be read, Selvage does not know the text on the screen any more. It takes back what it said about the projects of that file and names the file. Nothing is verified for them until the file is closed or opened again. If the input of `selvage lsp` is no message at all, the process writes the reason to standard error and ends with exit code 4.

**What to do.** Follow the reason that the message names, for example build the project once. `dotnet build` gives the verdict in any case.

### SEL4033

The definitions behind the statement are not those of this version.

Both kernels accepted the proof, but the definitions behind its statement are not those of this version of Selvage, could not be compared, or were not compared although a release demands it ([ADR-56](adr/ADR-56-definitions-behind-the-statement.md)). Only runs with the second kernel (`accept`, `--second-kernel`) say this. The message names the definition.

**What to do.** Look for what replaces the library in the Lean package named with `--proofs` or `SelvageProofs`, or drop the setting.

### SEL4034

The rule is proven, but nobody approved its contract.

The proof is accepted, but nobody approved this contract, and the build (`SelvageRequireApproval=true`) or the command (`--require-approval`) demands that for every rule. The contract is missing in `selvage.required.json`, or its entry has the old schema, which records none. Reported for each such rule at its method. A refuted or open rule is reported as such instead.

**What to do.** Read the rule. If it says what is meant, record it with `selvage approve`.

### SEL4035

The command was stopped before it was done.

Somebody ended Selvage while it worked, for example with Ctrl+C or `kill` (SIGINT or SIGTERM). Every tool that it had started was ended first. Nothing was decided: there is no receipt, and nothing counts as proven. A second signal ends Selvage at once and without this line. It says nothing about the code or the rules.

**What to do.** Run the command or the build again.

## Information about a proven method

They have no influence on status, exit code or release, and that nothing is said means nothing. `--no-hints` or
`<SelvageHints>false</SelvageHints>` switches them off. SEL5001 needs Lean once more. It is searched after all proofs of the run, only if every rule of the run was proven, and for 20 seconds
altogether; `--hint-seconds` or `SelvageHintSeconds` sets another limit. If the time is used up, a line says for how many rules the search was left out, and the next run that keeps their proofs makes up for it. SEL5002 needs no search. Both need the PDB of the DLL for the line, and are not given for the strategies `bool-cases` and `transition-cases`.
The terminal display of `dotnet build` leaves them out; `-tl:off` shows them ([quickstart](quickstart.md#4-build)).

### SEL5001

A branch of the method is never taken.

No input that the precondition admits takes this branch; Lean proved it. Either the code is dead, or the precondition is tighter than intended. A branch that ends in a `throw` is not reported: that a guard is never reached is part of every proof. At most 32 branches of a method are asked about, none of a called method.

**What to do.** Check whether the branch is dead code, or `Spec.Requires` excludes more than intended. If both are right, nothing has to be done.

### SEL5002

The checked arithmetic of the method never overflows.

The checked arithmetic of the method never overflows for an input that the precondition admits. The proof of the rule includes this, because the method returns for every such input.

**What to do.** Nothing has to be done.

### SEL5003

The rule holds only if no other thread writes a field between two reads.

The method, or one it calls, may read this field a second time in the same run. The rule then holds only if no other thread changes the field between the two reads (A14). Two objects count as one, because they can be the same, and a read in a loop counts as a second one. It is given only if nothing else stands in the way of a rule that holds whatever other threads write ([ADR-47](adr/ADR-47-other-threads.md)).

**What to do.** Read the field once into a local variable, if other threads write it. The rule then holds whatever they write.

## Summary of the build

### SEL2000

Summary of the build: at least one rule is refuted.

**What to do.** Look at the `SEL2001` or `SEL2002` before this line. It names the input and the place.

### SEL3000

Summary of the build: at least one rule is not proven.

**What to do.** Look at the `SEL3001`, `SEL3002`, `SEL3004` or `SEL1101` before this line. It names what is open and the next step.

### SEL4000

Summary of the build: the verification could not be run.

**What to do.** Look at the error before this line. It names the reason.

Which test produces which diagnostic is listed in [diagnostics-tests.md](diagnostics-tests.md).
