---
name: selvage
description: How to write C# in a project that uses Selvage, where rules at methods ([Verify], Spec.Requires, Spec.Ensures) are checked by every dotnet build, and a rule that does not hold stops it by default. Use when writing or changing C# in a project that references Selvage.Build or Selvage.Sdk, above all decisions about amounts, limits, permissions, state transitions or object state, when a method carries [Verify] or a Spec call, and when a build reports a diagnostic with a SEL code.
---

# Writing code with Selvage

Selvage proves in the build that a compiled C# method fulfils the rule written at its start, for every input the
rule admits. You write the rule and the code. Selvage writes the proof. Never write Lean, and never edit anything
under `obj/` or in a Lean package that `SelvageProofs` names.

**The way you work:** write the rule and the code, run `dotnet build`, read the message, correct the code, build again. A plain `dotnet build`
or `dotnet test` is enough. If it succeeds, every rule is proven. If a rule does not hold, it fails and names the file, the line, the rule and the inputs that break it.

## The rule that comes first

**Never change a rule only to make the build green.** A red build means code and rule disagree, or that the proof is
open. Do not remove `[Verify]`, drop or weaken a `Spec.Ensures`, or narrow a `Spec.Requires` to get past it, unless
the business rule really is different; then tell the user which rule you changed and why. Do not run
`selvage approve` or edit `selvage.required.json` on your own: they record what a person has accepted.

Take the rule from the requirement, not from the code. A rule that repeats a wrong implementation is proven too.
If the requirement does not say what should happen in a case, ask.

## When to use it

Add a rule when a method **decides or calculates** something that must never be wrong:

- amounts, balances, limits, quotas, fees, percentages, clamping
- permissions and yes/no decisions over flags, numbers and enums
- the next state of a workflow
- a method that changes fields of its object and must keep them consistent
- a comparison or copy that must cover every field

Do not add one to code that only passes data on, maps, logs, formats, or talks to a database or network, and not to
trivial getters. Test that code as usual.

**Much real code mixes both. Split it:** put the decision into a small method over plain values and prove that; let the
code around it load and store. Say that the code around it is not proven.

```csharp
public async Task<bool> PayAsync(Guid id, long amount)
{
    var invoice = await _store.LoadAsync(id);              // not proven
    if (!MayPay(invoice.Total, invoice.Paid, amount))      // proven
        return false;
    ...
}
```

## Bring it into existing code

The .NET tool `selvage` answers what the code alone does not show. Install it with `dotnet tool install selvage`, in the version of the package. Every command
below takes `--format json` for an answer in JSON. Only `dotnet build` proves something. None of these commands does.

| Question | Command |
|---|---|
| Can this project use Selvage, and what comes next? | `selvage status --project Shop.csproj` |
| Which methods can carry a rule? | `selvage candidates --project Shop.csproj` |
| What does a rule at this method need? | `selvage method Shop.Invoices.MayPay --project Shop.csproj` |
| Are the rules written correctly? | `selvage bind --contracts Shop.csproj` |
| What did the last build say, and is it still about these files? | `selvage result --project Shop.csproj` |
| What does a diagnostic mean in general? | `selvage explain SEL3001` |
| How does this or that work? | `selvage guide`, then `selvage guide <topic>` |

`dotnet selvage mcp --configure` offers the same seven as tools of an MCP server (`selvage_status`, `selvage_candidates`, `selvage_method`, `selvage_check` for `bind`, `selvage_result`,
`selvage_explain`, `selvage_guide`). Ask the user first: the entry in `.mcp.json` starts a program.

`candidates`, `method` and `bind` let MSBuild run targets of the project, as a build does. Use them only in a repository the user trusts.

`candidates` gives every method one verdict. `readable`: Selvage can read the code, which does not mean that a certain rule can be shown to hold. `smallChange`: only the outer form
prevents a rule, and the change is named. `outside`: something in the signature or the code prevents it, with its line. `hasRule` and `notUseful` need nothing.

1. Look at the `readable` methods that decide or calculate something. Leave the others alone.
2. Ask `selvage method`. It returns the clauses with holes such as `<<condition: ...>>`, and questions. Answer the questions **from the requirement**, and ask the user what it does not say.
   The code is not evidence: a rule read off a wrong implementation is proven too.
3. Fill the holes, run `selvage bind`, then `dotnet build`. If the rule is refuted, you may have found an old defect. Tell the user before you change what the code does.
4. If the decision stands in a method that is `outside`, move it into a small method over plain values and start again with that one.

The project must build `net11.0`. Do not change the target framework without asking the user.

## What can be proven

| | Works | Does not work |
|---|---|---|
| Parameters and result | `bool`, `int`, `long`, `uint`, `ulong`, `byte`, `sbyte`, `short`, `ushort`, enums over these, `Nullable<T>` of these (`int?`), `string`, `BigInteger` with `+`, `-`, `*`, comparisons and conversions from and to `int` and `long`, `decimal` with constants, comparisons, `+`, `-` and conversions from `int` and `long`, classes, records and structs of the same assembly, tuples of two to seven of these (a clause names a part by its name or `Item1`, and compares two tuples with `==`; write the type in the lambda exactly as the method does: `Spec.Ensures(((int Count, string? Problem) r) => r.Count >= 0)`), `float`, `double` | `char` (fine inside a method, see Strings), `*`, `/`, `%` and rounding of `decimal`, `decimal?`, floating-point addition, `DateTime`, `Guid`, `object`, other structs of .NET such as `TimeSpan`, tuples with a `float` or `double` or with eight and more parts, `(int, int)?`, arrays of tuples, generic structs, interfaces, `Func`, enums of .NET itself |
| Strings | `==`, `!=`, `Equals` (also with `StringComparison.Ordinal`), `string.IsNullOrEmpty`, `switch`, `Length`, a character at a constant index from 0 to 255 (`code[0] == 'P'`), `StartsWith` and `EndsWith` with a literal and `StringComparison.Ordinal` or with a `char` (in the code, not in a clause), a `char` in a local variable or handed to a method of the same assembly, joining strings (`+` and `$"{a}: {b}"` with any number of parts, `string.Concat` with two to four; write the clause with the same parts in the same order as the code); an `int` or a `long` as text with `n.ToString(CultureInfo.InvariantCulture)` and an enum of the project with `state.ToString()`, in the method and in clauses (`r == "R-" + n.ToString(CultureInfo.InvariantCulture)`) | a number, an enum, a `char`, an alignment or a format in `$"…"` (write `{n.ToString(CultureInfo.InvariantCulture)}`), `ToString()` of a number without a culture, with a format or of `uint` or `ulong`, `ToString()` of an enum with `[Flags]` or two names for one value, `Substring`, `Trim`, `string.Join`, `StartsWith("x")` without `StringComparison.Ordinal`, `Contains`, `IndexOf`, `string.IsNullOrWhiteSpace`, comparisons that ignore case, `char.IsDigit` (write `c >= '0' && c <= '9'`), `s[i]` with a variable, `s[^1]`, `foreach` over a string. Open for too many paths: characters at four places in a row, or at three if each is compared twice, as for a digit, or the method decides more besides; a `switch` over texts such as `"one"` to `"ten"` that C# tells apart by several characters (compare with `==` one after another, also twenty texts) |
| Collections | new arrays of a constant length up to 256 with integers, `bool`, enums, strings or objects of the assembly, stores at constant indices, `[]` and `Array.Empty<T>()`; arrays as parameter, result and in fields, there not of `short`, `sbyte` or `char`; in the method an entry at any position (`xs[i]`, `list[i]`), if it follows from `Spec.Requires`, the code before it or `Spec.Invariant` that the position is inside; `r.Length` and `r[0]` with constant indices, in the method and in clauses; `Count` and `list[0]` with constant indices of a `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>` (this one has only `Count`) of `int`, `long`, enums over them, strings, or classes, structs or tuples of the same assembly, as parameter, result or field, in the method and in clauses (as a result only with sealed classes); an `IEnumerable<T>` of what a `List<T>` can hold, as a parameter, to ask it with `Any` and `All`, also more than once; an `ImmutableArray<T>` of what an array or a `List<T>` can hold, as parameter or field: `Length`, `IsEmpty`, `IsDefault`, `IsDefaultOrEmpty`, `==` of two of them, `xs[0]` unless the entries are strings, structs or tuples, and `Any` and `All`. The one of `default` has no array: `Length` and `xs[0]` throw `NullReferenceException`, so write `Spec.Requires(!xs.IsDefault)`; in a clause also an entry of `int`, `long`, `bool`, an enum or a class at an `int` that is a parameter, a field, the result or a variable at a loop (`r == -1 \|\| xs[r] == k`, `lines[r].Units`, `lines[r] == null`), false if the index is outside; `Spec.Throws` for a null array or list and for an index outside when an entry is read (`IndexOutOfRangeException` for an array, `ArgumentOutOfRangeException` for a `List<T>`); two array or two `List<T>` parameters, only to compare them with `Spec.SameValues` or `Spec.SameValuesInAnyOrder`: with an index, or with `Enumerable.SequenceEqual(a, b, comparer)` and a comparer made by `EqualityComparer<T>.Create` | a new array of any other length, three or more constants in one array initializer (assign them one by one), `x[i]++`, storing into an array of the caller, storing at a variable index, a clause with an entry at a calculated index (`xs[r + 1]`, `xs[xs[k]]`, `xs[^1]`), that `xs[i]` and `xs[j]` are the same because `i == j`, in a method without `Spec.Invariant`, `xs.Length == 0`, `!= 0` or `> 0` in the method (write `xs.Length < 1` or `xs.Length >= 1`; in clauses all work), `Spec.Throws` for a store outside an array or for an index outside an `IReadOnlyList<T>` (state the length in `Spec.Requires`), `IReadOnlyList<T>`, `IReadOnlyCollection<T>` and `IEnumerable<T>` in an assembly with a class that implements the same one, for `IEnumerable<T>` also with a method that uses `yield`, an `IEnumerable<T>` in a field, and one or an `ImmutableArray<T>` as a result, making an `ImmutableArray<T>`, an array of structs, of tuples or of a class that is not `sealed` (take a `List<T>`), `a.SequenceEqual(b, …)` on two arrays (C# takes a method for spans; write `Enumerable.SequenceEqual`), `SequenceEqual` on a new array, handing a `string[]` on as another type where the program also reads entries of an array of objects, everything else about arrays, `List<T>` and the rest of LINQ, also making a list with `new List<T>()` (return an array as `IReadOnlyList<T>`, or use `ToList()` as below), changing a list and `foreach` without an invariant |
| `Any` and `All` | with a condition over an array, a `List<T>`, an `IEnumerable<T>` or an `ImmutableArray<T>` of `int`, `long`, enums over them or a class, struct or tuple of the assembly (in an array only a sealed class), in the method and in clauses: `Spec.Ensures((bool r) => r == lines.All(l => l != null && l.Units > 0))`. An entry that is a struct or a tuple is never null, so the condition does not ask. A clause can ask strings as well, with a loop in the method: `r == names.Any(x => x == name)`. In a clause the source is a parameter or the result, and the condition is a lambda with one expression about its entry that asks for null before it reads a field. Require that the source is not null. The condition may read parameters, fields of objects that are not null and the result, and a rule may have several: `r == (lines.All(l => l != null && l.Units <= most) && lines.All(l => l != null && l.Cents >= 0))`. A loop that looks at each entry and returns at the first that decides. A loop over a list of tuples as well: `r == xs.All(x => x.Count > 0)`, without asking for null, also `foreach (var (count, problem) in xs)` with `Spec.Invariant`. In a clause `xs.Take(n).All(…)` and `xs.Take(n).Any(…)` speak about the first `n` entries, where `n` is an `int` that is a parameter, a field, the result, a variable at a loop or what a `foreach` has gone through; with `Spec.Invariant` a loop can find the first entry or the largest one, see below. What the method asks has to stand in the rule too; what follows from it can stand beside it: `r == xs.All(x => x <= k) && (!r || xs.All(x => x < k + 1))`. About a returned list: `Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0))` for `return xs.All(x => x > 0) ? xs : null;`, or for a new array with such entries | a condition that the method asks and no clause says, only a weaker one (`!r || xs.All(x => x < k + 1)` alone); a condition of the method over structs or tuples if no clause has one over the same list (`r == null || r.All(x => x.N > 0)` alone; write `(r != null) == xs.All(x => x.N > 0)` beside it); a condition inside of another one, or one that reads something for some entries only that may be null (`x > 9 && x > limits.Max` without `limits != null` in `Spec.Requires`); a method that changes an object next to such a clause; a condition for the entries of a returned list that comes from a field (`r.All(x => x > 0)` for `return Numbers;`); `Take(n + 1)` and `Take(3)` in a clause; a method that calls `All`, `Any`, `Count` or `First` itself next to `Take` or `xs[r]` in a clause, or next to `Spec.Invariant`, also inside of the loop; the largest entry found by a loop without `Spec.Invariant`; `Spec.Throws` next to it without `Spec.Invariant`; `Spec.SameValues` next to `Spec.Invariant`; strings as entries in the condition of the method (write a loop); a string literal in the condition of the method (`l.Name == "big"`); `Sum` |
| `Count` and `First` | over an array, a `List<T>` or an `IEnumerable<T>` of the same entries: `xs.Any()` and `xs.Count()`, in the method and in clauses. `Count` with a condition in both: `Spec.Ensures((int r) => r == lines.Count(l => l != null && l.Units > 0))`; `r <= xs.Length` and `(r == xs.Length) == xs.All(x => x > 0)` are proven beside it. In a clause `xs.Take(n).Count(…)` counts among the first `n` entries; with `Spec.Invariant` a loop that counts is proven against `Count`, see below. `First` and `FirstOrDefault` with a condition in the method only. Say in the rule what holds for the entry, and for `FirstOrDefault` when there is none: `xs.Any(x => x > 0) ? r > 0 : r == 0`. `First` without a match throws `InvalidOperationException`, so require a match: `Spec.Requires(xs != null && xs.Any(x => x > 0))` | that the entry is the first one; `First` or `FirstOrDefault` in a clause; `First()` and `FirstOrDefault()` without a condition, `FirstOrDefault` with a default of your own, `Last`, `Single`, `LongCount`; entries that are structs or tuples in the method; an `ImmutableArray<T>`; `First` behind `if (xs.Any(x => x > 0))` when no clause names `xs.Any(x => x > 0)`; an array that the method itself makes; `Spec.Throws` next to it; a loop that counts, against `Count` in the rule, without `Spec.Invariant`; that one number is at most another one (`xs.Take(k).Count(…) <= xs.Count(…)`); `Count` with a condition about a returned list (`r.Count(x => x > 0)`) |
| `Where` and `Select` | over arrays, lists and an `IEnumerable<T>` that is a parameter, with entries of `int`, `long`, enums over them or classes of the assembly, in the method only, one behind the other in any order, with `ToArray()` or `ToList()` at the end, or one of these two alone as a copy: `return lines.Where(l => l.Cents > 0).Select(l => l.Cents).ToList();`. The query may stand in a local variable. Say in the rule how many come back and what holds for each: `r.Count == lines.Count(l => l != null && l.Cents > 0) && r.All(c => c > 0)`. `Select` alone keeps the length: `r.Length == xs.Length`. If a function may throw for an entry, exclude that for all entries: `Spec.Requires(lines != null && lines.All(l => l != null))`. A condition that depends on a parameter goes inside: `r.All(x => all \|\| x > 0)` | what a certain entry is (`r[0] == xs[0]`); `r.Any(x => x > 0)` about such a result; `all \|\| r.All(x => x > 0)`; a query that is returned, stored in a field, assigned to a parameter, captured by a lambda, handed to a method or read by `foreach` (end it with `ToArray()`); `xs.Where(x => x > 0).Count()` and `Any`, `First` or `All` behind a query (write `xs.Count(x => x > 0)`); `Where` or `Select` with the index; entries or results that are strings, structs or tuples; an `ImmutableArray<T>`; `ToArray()` with entries of a class that is not `sealed` (use `ToList()`); `list.ToArray()` of a `List<T>` (write `Enumerable.ToArray(list)`); `Spec.Throws` next to it; a source that the method itself makes; a query ending in `ToArray` or `ToList` in a program that also goes through a list with `foreach` |
| Sets and dictionaries | asking for a key, in the method and in clauses: `Contains` of a `HashSet<T>`, `IReadOnlySet<T>` or `List<T>`; `ContainsKey` and `map[key]` of a `Dictionary<K, V>` or `IReadOnlyDictionary<K, V>`, and `TryGetValue` and `GetValueOrDefault` in the method only (in a clause write `map.ContainsKey(k) ? r == map[k] : r == -1`). As parameter or field. Keys are integers, `bool`, `char`, enums or strings, values `int`, `long` or enums over them (with other values only `ContainsKey`). Require that the collection, and a string key, is not null | `Add`, `Remove`, `map[key] = value`, `Count` of a set or dictionary, `foreach`, `ISet<T>`, `IDictionary<K, V>`, sorted, frozen and immutable collections; in a clause a computed key (`a + 1`) or one of the type `uint` or `ulong`; the two interfaces in an assembly with a class that implements them; that a list contains its own `list[0]`; `Spec.Throws<KeyNotFoundException>` (require `map.ContainsKey(key)`) |
| Body | `+ - * / %`, shifts, `& \| ^ ~`, comparisons, `if`, `switch`, `?:`, `??`, local variables, fields, `new`, `is`, `as`, `switch` and casts with a class of the same assembly, lambdas made in the method, calls to methods of the same assembly, integer `Math.Min`, `Math.Max` and `Math.Clamp` (also in clauses), `ArgumentNullException.ThrowIfNull(object, string)`, `throw new` of a common exception of .NET or of an exception class of your own that derives from `Exception` or a common one, `try` with `catch` of such an exception or of `Exception`, `throw;`, `when` that asks for the type of the exception, parameters and local variables, `finally`, also with an `if` or a call, `using` with a class of the same assembly that has a public `Dispose` and is `sealed` or made in the method, `lock` on an `object`, loops with `Spec.Invariant` and `Spec.Decreases`, also over the entries of an array or a list with an index, with references in local variables, and with changes to an object that the method made before the loop, `foreach` over an array, a `List<T>` or an `IReadOnlyList<T>` with `Spec.Invariant` | `t.Item1 = 1` (assign a new tuple), `Equals` and `ToString` of a tuple (write `==`), a property of a struct in a tuple (`t.Price.Cents`; take it out first: `var price = t.Price;`), an entry of a list of structs or tuples that no clause names (say something about it in a clause, by its index or with `Any` or `All`), a local variable that holds a tuple in `Spec.Invariant` (take its parts into variables), `try`, `using` or `lock` directly inside a `finally` (call a method that has it), loops in the places named below, loops inside loops, `foreach` without `Spec.Invariant`, `foreach` over an `IEnumerable<T>`, `foreach` over a list in a program that changes one, an enumerator used by hand, loops that make an object in a pass, loops with a literal text in a pass (`x.Name == "big"`; take it into a local variable before the loop), loops that change an object of the caller, or that come after such a change (make the change after the loop), recursion, `e.Message` and everything else about a caught exception, a field or a call in `when` (copy it into a local variable before the `try`), `Spec.Throws` or `catch` with an exception class of your own (`catch (Exception)` works), an exception class of your own that derives from another one of .NET such as `ApplicationException`, `using` with a type of .NET, `System.Threading.Lock`, other calls into .NET (including `Math.Abs` and `ArgumentException.ThrowIfNullOrEmpty`), for an `int? a`: `a.GetValueOrDefault(b + 1)` with a calculation in it (write `a ?? b + 1`) and assigning to the parameter `a` (copy it first), static fields other than `static readonly` ones with a constant or a new object, or in a type with a field initializer that calls a method or makes an array, `is` with an interface or a type of .NET, changing a field of a struct in place (make a new one), a struct in a field, `==` of two record structs (compare the fields) |
| Method | static or instance, or a constructor of a class, at most 16 parameters; `get`, `set` and `init` of a property with a body (`[Verify]` before the accessor) | operator, local function, lambda, generic, `async`, `ref`, `out` and `in` parameters, instance method of a struct (use a static method that takes the struct); static method: without parameters (a static getter works) |

**Amounts in `decimal`.** `+` and `-` round and overflow as in .NET, in the method and in the clause. State a sum in the clause as the code computes it (`paid + amount <= total`).
A sum keeps the order (`paid + amount >= paid` for `amount >= 0m`), but not the strict one. Bound the amounts in `Spec.Requires`: a sum that can overflow is refuted or stays open.

**Floating-point bounds.** Use a static method with `float` or `double` arguments. Compare values of the same width.
Constants, branches, unary minus and `float.IsNaN` or `double.IsNaN` work. Binary arithmetic and conversions between widths are outside this model.
For a clamp that returns its input when both comparisons fail, NaN passes through. If the caller excludes NaN, write
`Spec.Requires(!double.IsNaN(x));` before `Spec.Ensures((double r) => r >= 0 && r <= 1);`. Otherwise handle NaN in the method.

**Bounds and null guards.** With `Math.Clamp(value, min, max)`, reversed bounds throw `ArgumentException` in a method and violate an evaluated clause.
Use `Spec.Throws<ArgumentNullException>(order == null)` for `ArgumentNullException.ThrowIfNull(order)`.

**Size of a clause.** An expression with more than 4096 terms when it is written out is refused (`SEL1001`). Short code can reach that, because `Math.Min`, `Max` and `Clamp`, `GetValueOrDefault`, conditionals over texts and nullable values,
and joined texts use their operands more than once: two joined enums with 14 names each are too many, and so are eight conditionals joined into one text. Below that the proof can still need too much memory (`SEL3002`): two joined enums are proven with 8 names each and not with 9. Split such a clause into smaller ones, or join the texts of fewer enums.
A condition with more than 500 operations inside each other, or clauses that are more than that together, are refused too.

**Where a loop can stand.** Except for comparing two arrays or lists: in the marked method itself, not in one it calls, and not in a `catch` or `finally`. That method has only numbers and `bool` as
local variables, so no `lock` and no `using`, and makes no object and writes no field before or in the loop. Otherwise the rule stays open. To store the result
under a `lock`, run the loop first and hand the result to a method that has the `lock`. A static method on numbers and `bool` that admits at most 256 inputs is run for
each of them; there loops without clauses, loops inside loops and short recursion work. For that it and the methods it calls use no object, no array and no `Nullable`; otherwise it
gets the ordinary proof, and a loop needs its clauses.

**`lock`.** The rule needs `Spec.Requires(_gate != null)` for the field, and it says nothing about other threads.

**Other threads.** A rule about objects assumes that no other thread changes them during the call, unless `result.json` says `needsA14: false` for it. That is so for a method on values only, and for
one that writes nothing, reads no field twice on any path, also not in a method it calls or on another object, and does not combine a field with a loop, a handler, a virtual call, a string literal or an
entry of an array. `SEL5003` names a second read that alone stands in the way: read the field once into a local variable and use that. The rule then holds for the values the method read. It says nothing about
methods that write or about a check in the caller that is out of date when the method runs, so do not call a method thread-safe because of it.

Represent money as `long` in the smallest unit and time as `long`. Where a value cannot be expressed, compute it
outside and pass the outcome in, for example `bool isExpired`. About a product of two
variables, a quotient and bit operations Selvage knows some facts, for example bounds, and that `x * x` and `(x - y) * (x - y)` are not negative where they do not overflow. With one operation `&`, `|` or `^` in the code, a rule with the same operation is proven, as `r == (a | b)`,
`(a & n) == n` or `r == (a | 4)`, also for a flags enum and with the operands exchanged. Regrouping stays open, as in `(a & b) & c` against `a & (b & c)`: write the rule in the order of the code. A sum in a loop
is proven against its formula if the invariant is the formula for the numbers added so far, as `sum == (i - 1) * i / 2` for 1 to n; with three factors, as in a sum of squares, it stays open. A division whose dividend can be negative often stays open;
exclude that in `Spec.Requires` if the callers allow it.

## How to write a rule

The `Spec` calls are the first statements of the body. They are not in the compiled DLL and cost nothing at run time;
in particular `Spec.Requires` **checks nothing at run time**.

A proven `[Verify]` method satisfies the preconditions of the methods it calls in the same assembly,
including calls through unmarked helpers. The check uses the arguments and field values at each call.
A confirmed violation gives `SEL2003`. An unresolved call gives `SEL3003`. Callers without `[Verify]`
and callers in other assemblies remain responsible for meeting the preconditions.
In a method with a loop, a call to a method with a precondition stays open unless the inputs are few enough to try each one.

```csharp
using Selvage;

[Verify]
public static bool MayPay(long total, long paid, long amount)
{
    Spec.Requires(total >= 0L && paid >= 0L && paid <= total);
    Spec.Ensures((bool ok) => ok == (amount > 0L && amount <= checked(total - paid)));

    return amount > 0L && amount <= total - paid;
}
```

| Element | Meaning |
|---|---|
| `[Verify]` | prove this method |
| `Spec.Requires(condition)` | what the caller guarantees |
| `Spec.Ensures((T result) => condition)` | what must hold afterwards; several are allowed. `T` is exactly the return type |
| `Spec.Ensures(() => condition)` | the same for `void` |
| `Spec.Throws<T>(condition)` | where the condition holds, the method throws exactly `T`; otherwise it returns. The condition reads the values before the call |
| `Spec.Always(condition)` | what holds for every object of a class, see below |
| `Spec.Invariant(() => condition)` | first in the body of a loop: what holds each time the loop decides whether to go on. In a `foreach` write `Spec.Invariant((int passed) => condition)`: `passed` is the number of entries gone through, 0 before the first pass. The entry itself cannot stand in it |
| `Spec.Decreases(() => number)` | there too, once per loop: a number that is never negative and gets smaller each time |
| `Spec.Old(value)` | in `Ensures`: the fields named in it as they were before the call |
| `Spec.SameValues(a, b)` | all stored fields agree; for two array or list parameters every entry, in order |
| `Spec.SameValuesInAnyOrder(a, b)` | for two array or list parameters: the same entries, each equally often |

A condition may use `+ - * / %`, `& | ^ ~` on numbers and enums, comparisons, `&& || ! ?:`, literals, constants, enum members, parameters, the result,
their fields, comparison with `null` (`a == null`, `a is null`, `a is not null`) and `ReferenceEquals`. For a `string` also `string.Equals(a, b)`,
`string.IsNullOrEmpty`, `Length`, `a ?? b` and joining; for an `int?` also `HasValue`, `Value`, `GetValueOrDefault` and `a ?? b` with an `int b`; for an array `Length` and an entry at
a constant index or at an `int` from a parameter, a field, the result or a variable at a loop; for an array or a list `All`, `Any`, `Count` and `Take(n)` before one with a condition. Nothing else: no other method calls, no characters of a string, no other `is` patterns, no shifts.

**Refusing an input, and loops.** `Spec.Invariant` and `Spec.Decreases` only help the proof: a wrong one leaves the rule open.

```csharp
[Verify]
public static long Sum(int count, int price)
{
    Spec.Requires(price >= 0 && price <= 1_000);
    Spec.Throws<ArgumentOutOfRangeException>(count < 0);
    Spec.Ensures((long r) => r >= count - 1L || price == 0);

    if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
    long sum = 0;
    for (var i = 0; i < count; i++)
    {
        Spec.Invariant(() => i >= 0 && sum >= 0L && sum <= 1_000L * i && (price == 0 || sum >= i));
        Spec.Decreases(() => (long)count - i);
        sum += price;
    }

    return sum;
}
```

A loop over an array or a list uses an index or `foreach`. With an index, say in the invariant that it is inside, and what is known about each variable that the loop changes; a variable it does not change keeps its value, if that is the same on every way to the loop (otherwise say what you need about it).
A query result made before a loop cannot be carried through the loop; a query that leaves a field of an object unknown before the loop can also leave the rule open.

It can write to an object that the method made before the loop:

```csharp
public static class Orders
{
    public sealed class Order { public int Price; }
    public sealed class Totals { public int Count; public long Sum; }

    [Verify]
    public static Totals Collect(IReadOnlyList<Order> orders)
    {
        Spec.Requires(orders != null);
        Spec.Ensures((Totals r) => r != null && r.Count >= 0 && r.Count <= orders.Count && r.Sum >= 0L && r.Sum <= 1_000L * r.Count);

        var totals = new Totals();
        for (var i = 0; i < orders.Count; i++)
        {
            Spec.Invariant(() => i >= 0 && i <= orders.Count && totals.Count >= 0 && totals.Count <= i);
            Spec.Invariant(() => totals.Sum >= 0L && totals.Sum <= 1_000L * totals.Count);
            Spec.Decreases(() => (long)orders.Count - i);
            var order = orders[i];
            if (order == null || order.Price < 0 || order.Price > 1_000)
                continue;
            totals.Count++;
            totals.Sum += order.Price;
        }

        return totals;
    }
}
```

A search or a maximum needs an invariant about the entries passed so far, with the same condition as the rule (`using System.Linq`):

```csharp
[Verify]
public static int First(int[] xs, int k)
{
    Spec.Requires(xs != null);
    Spec.Ensures((int r) => r >= -1 && r < xs.Length);
    Spec.Ensures((int r) => r == -1 || xs[r] == k);              // the one returned meets it
    Spec.Ensures((int r) => xs.Take(r).All(x => x != k));        // none before it does
    Spec.Ensures((int r) => r != -1 || xs.All(x => x != k));     // -1 only if none does
    for (var i = 0; i < xs.Length; i++)
    {
        Spec.Invariant(() => 0 <= i && i <= xs.Length && xs.Take(i).All(x => x != k));
        Spec.Decreases(() => (long)xs.Length - i);
        if (xs[i] == k) return i;
    }

    return -1;
}
```

For a maximum `best` the invariant is `xs.Take(i).All(x => x <= best) && xs.Take(i).Any(x => x == best)`, and for a number `n` of entries `n == xs.Take(i).Count(x => x > 0)`.

A `foreach` needs no `Spec.Decreases`, and its condition takes the number of entries gone through:

```csharp
[Verify]
public static int FirstAbove(IReadOnlyList<int> prices, int limit)
{
    Spec.Requires(prices != null);
    Spec.Ensures((int r) => r >= -1 && r < prices.Count);
    Spec.Ensures((int r) => r == -1 || prices[r] > limit);
    Spec.Ensures((int r) => prices.Take(r).All(x => x <= limit));
    Spec.Ensures((int r) => r != -1 || prices.All(x => x <= limit));
    var at = 0;
    foreach (var price in prices)
    {
        Spec.Invariant((int passed) => at == passed && prices.Take(passed).All(x => x <= limit));
        if (price > limit) return at;
        at++;
    }

    return -1;
}
```

The entry (`price`) cannot stand in the invariant; say it of the entries gone through. For a sum write `sum >= 0L && sum <= 100L * passed`, for a count `n >= 0 && n <= passed`.

**Changing an object.** Say what changes, and also what does not: a field that no clause mentions may change.

```csharp
public sealed class Account
{
    private long _balance;
    private int _bookings;

    [Verify]
    public bool TryWithdraw(long amount)
    {
        Spec.Requires(_balance >= 0L);
        Spec.Ensures((bool done) => done == (amount > 0L && amount <= Spec.Old(_balance)));
        Spec.Ensures((bool done) => _balance == (done ? checked(Spec.Old(_balance) - amount) : Spec.Old(_balance)));
        Spec.Ensures((bool done) => _bookings == Spec.Old(_bookings));

        if (amount <= 0L || amount > _balance)
            return false;
        _balance -= amount;
        return true;
    }
}
```

**What holds for every object of a class.** Say it once with `Spec.Always` instead of repeating it as `Spec.Requires` in each method:

```csharp
public sealed class Wallet
{
    private long _cents;

    private void Holds() => Spec.Always(_cents >= 0L);     // alone in a private method without parameters

    [Verify]
    public Wallet(long cents)
    {
        Spec.Throws<ArgumentOutOfRangeException>(cents < 0L);
        if (cents < 0L) throw new ArgumentOutOfRangeException(nameof(cents));
        _cents = cents;
    }

    [Verify]
    public long Available(long limit)
    {
        Spec.Requires(limit >= 0L);
        Spec.Ensures((long cents) => cents >= 0L && cents <= limit);
        return Math.Min(limit, _cents);
    }
}
```

Every constructor and every method that writes such a field is proven to keep it, also without `[Verify]`; so all of them have to be inside of what can be proven. They have no `Spec.Requires`:
refuse the input with an exception and `Spec.Throws`, and do that before the first write. The class is sealed, no record, not generic and has no base class. The condition names
private fields of the object, of a reference only whether it is null, and of an array also `Length`. Write the fields only in methods of the object itself, never through another object, by `ref` or in a lambda.

**A workflow.** States and actions are numbers from 0; the method is `int M(int state, int action)`.

```csharp
// States: 0 open, 1 closed, 2 locked. Actions: 0 close, 1 lock.
[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
public static int Decide(int state, int action)
{
    Spec.Step(state == 0 && action == 0 ? 1 : state == 1 && action == 1 ? 2 : state);

    if (state == 0 && action == 0) return 1;
    if (state == 1 && action == 1) return 2;
    return state;
}
```

Write good rules:

- **Describe the result completely.** `result >= 0L` alone is also fulfilled by `return 0L`. Prefer `result == ...`
  or `ok == (...)` over an implication in one direction.
- **Write business limits as literals** in the rule (`<= 1_800L`), not through the constant the code uses. With a
  shared constant a mistyped value stays proven.
- **Use `checked` for arithmetic in the rule.** An overflow then counts as a violation instead of wrapping silently.
- **Keep `Spec.Requires` as wide as the callers are.** Nothing is proven about inputs it excludes, so check that every
  caller really satisfies it. Better still, handle bad input in the method and state the outcome in `Spec.Ensures`.
- Guard an object with `null` before reading its fields, in the rule and in the code. A proof covers `null` for every
  object parameter, and two parameters that are the same object.

## Check it

```bash
dotnet build
```

Every build proves, in every configuration, and `dotnet test` builds first. A rule that is refuted, open or not covered is an error at its line:

```text
Amounts.cs(13,9): error SEL2001: Method Outstanding is refuted. Input (total = 0, paid = 1): the optimised form returns -1. Violated: (long result) => result >= 0L in Amounts.cs(11,22).
```

Read it from left to right: the `return` the input reaches, the input, what the method did, and the clause it broke, with its place. Correct the code and build again.

The proof is done when the output says `all rules of <project> are proven`; a terminal shows `(Selvage: all rules proven…)` behind the DLL instead, and
every line with `-tl:off`. With `-v q` a proven build prints nothing, like one that proved nothing, so do not use it to check a rule. Say "proven" only then, and only about methods with `[Verify]`. `dotnet build --no-restore` proves as well; `dotnet test --no-build` and
`dotnet run --no-build` prove nothing, so build before them. The first build on a machine that has to prove a rule downloads the prover (about 1 GB) and takes minutes: let it finish. If every proof is kept (`selvage.proofs.json`), the build needs no prover.

Reference the package only in projects with rules, never in a `Directory.Build.props` for the whole repository: a project without any `[Verify]`, such as a test project, stops with `SEL4019`.

A Debug build proves the **optimised form** of the code: the same sources compiled with optimisation and without the symbol `DEBUG`. So do not put what a rule
depends on below `#if DEBUG`. Publish and pack with `-c Release`; the output of a Debug build is refused (`SEL4024`).

If a successful Release build is followed by `SEL4024`, check whether signing or rewriting changed the DLL after verification.
Use `TargetsTriggeredByCompilation` to update `@(IntermediateAssembly)` before verification. Guard the target with
`Condition="'$(SkipCompilerExecution)' != 'true'"` so that reading the project leaves the DLL alone.

The counterexample search gives each child process a 256 MiB managed heap. A call that throws `OutOfMemoryException`,
even explicitly, is inconclusive. The search skips it and tries the next input. A skipped input cannot confirm an example.

Details are in `obj/selvage-Debug/net11-release/report.md`, for Release in `obj/selvage/net11-release/report.md`, with a runtime identifier in a directory of that name between the two. If the build notes that no approved rules are recorded, pass that on to the user.

`dotnet selvage explain SEL3001` prints what a diagnostic means, an example and its correction, for every code and without a network. If the project has no command-line tool, the build prints the links to the same text.
The table names only what matters for you besides that.
`dotnet format analyzers --diagnostics SEL1013 --severity error` adds `[Verify]` to every method that already has clauses.

| Diagnostic | Meaning | What to do |
|---|---|---|
| `SEL2001` | Refuted. The message names an input, what the DLL returns (in Debug: its optimised form) and the violated clause | Follow that input through the code. Normally the **code** is wrong. If the input cannot occur, make sure the callers rule it out before adding it to `Spec.Requires` |
| `SEL2003` | An input violates a precondition at a call | Check the arguments and field values at the call. Guard it or fix the arguments. |
| `SEL3003` | A call precondition remains open. **Not a success** | Check every path to the invocation, including unmarked helpers. If the caller has a loop, call the method before and hand its result to the loop as a parameter. |
| `SEL3001` | Open: not refuted, but not proven either. **Not a success** | Follow the next step at the end of the message; it depends on what is open. Read the clause and path in it. For a loop it names the first condition that is not shown: correct that one, build again. For `Spec.Throws`, a text from a call of .NET that is not covered, such as `name.Trim()`, and an inner exception that is made or caught in the method keep the rule open: pass a constant or a value to the exception. Otherwise move the hard part out and prove the decision that remains |
| `SEL3002` | Open: the proof is too large for the prover. **Not a success** | Split the method or the rule: fewer branches, fewer clauses, shorter texts. A larger `SelvageTimeoutSeconds` does not help |
| `SEL3004` | The rule starts from `Spec.Always`, and the method named in the message does not keep that | Correct that method first; it has a message of its own. Check the input before the first write to a field |
| `SEL1018` | `Spec.Always` cannot be used as written | The message says what is in the way. Do not drop the rule; write the field in a method of the object itself |
| `SEL1102` | The named target framework is unverified, even if the build, pack or publish succeeds | Only rely on the proof for `net11.0`. Check the framework you deliver, including with `--no-build`. |
| `SEL1101` | The method or one it calls is outside what can be proven | Move that call or type out of the method and pass its result in |
| `SEL4029` | Proof library or Lake configuration differs | Only a project that sets `SelvageProofs`, or a command with `--proofs`, can have it. If a custom lakefile is named, ask its owner to move it out of that directory. Then run `selvage init --proofs <directory> --name MyAssembly` with the assembly name, or drop the setting. |
| `SEL4031` | Invalid or unreadable `selvage.config` | Check permissions, syntax and the exact keys and values (`selvage guide settings`). |
| `SEL1105` | Warning: the local proof store or an entry of it was refused. The rules were proven again | Nothing. If it comes back, run `dotnet selvage live purge` |
| `SEL4032` | Only from `selvage live` or an editor: no verdict about unsaved text | Not about your code. Run `dotnet build` |
| `CS8784`, `CS8785` | A source generator failed, so its files, and the rules in them, are missing. That is an error here and not only a warning | Correct what the generator reads, or the generator (update its package). Do not hide the two with `NoWarn` or a response file: the build stops all the same |
| `SEL1009` | Signature not supported | See "What can be proven" |
| `SEL4003`, `SEL4004` | A rule approved by a person was removed or changed | Restore it. If the change is intended, tell the user; they approve it |
| `SEL4034` | The rule is proven, but this build demands that a person approved it | Not your decision. Tell the user which rule it is and what it says; they approve it with `selvage approve` |
| `SEL4035` | The command was stopped (Ctrl+C, `kill`) before it was done | Nothing was decided. Run it again if nobody wanted it to stop |
| `SEL4030` | The code compiles only with the symbol `DEBUG` | The errors of the compiler before it name the lines. Move what they miss out of `#if DEBUG`, or what uses it into it |
| `SEL4001` and "Lean could not be installed" | The prover is missing and could not be downloaded or unpacked | Not your code. Tell the user what the message names: network access, or the archive with `-p:SelvageLeanArchive=<file>`; or about 5 GB of free space, elsewhere with the environment variable `SELVAGE_HOME` |
| `SEL4019`, "No method ... carries a [Verify] attribute" | The package is referenced, but the project has no rule | Write the rule. In a project that is to have none, such as a test project, tell the user that the reference to `Selvage.Build` does not belong there |
| `SEL5001`, `SEL5002` | Information about a proven method: a branch no admitted input takes, checked arithmetic that never overflows | Remove the dead branch or widen `Spec.Requires` if that was not intended. Nothing has to be done. If a line says that hints were left out, that is no failure; `-p:SelvageHintSeconds=<seconds>` gives the search more than its 20 seconds |
| `SEL4010` with code 137 | Somebody else ended Lean, most often the system because the memory of the machine was used up. It says nothing about the rule | Build again when other programs need less memory. Do not change the rule for it |
| other `SEL40xx` | Setup or evidence, not your code | Report the message to the user. Do not switch the verification off |

While you work on one contract and the command-line tool is installed (`dotnet selvage --version`), `dotnet selvage prove <method>` checks that method alone. It is no release: finish with a build of the whole project.

If a rule stays open after a real attempt, tell the user and leave the choice to them. Do not hide it.

## When you are done

Tell the user which methods are proven, what their rules say in plain words, what you assumed in `Spec.Requires`, and
which code around them is not proven. Whether a rule says what the business means is for a person to decide.

Debug and Release regenerate the proof for each rule. If its digest matches the entry in `selvage.proofs.json` beside the project, the build skips Lean for that rule. A new method, class or string elsewhere does not cost a proof either; the build changes lines under `portable` and `proofs` in that file. If nothing changed at all, the build prints `Selvage: nothing changed since the last verification of <Project>.` and does not verify again; warnings of the earlier run do not appear again. Commit this generated file and never edit it. A contributor can invent a matching digest. For untrusted changes run `dotnet build -p:SelvageReuseProofs=false` to prove everything and refresh the file. A second kernel always requires fresh proofs. `selvage accept` neither reads nor writes the file.

All diagnostics and limits: https://github.com/simon-ai-labs/selvage

An update of Selvage replaces this file. Instructions of the project belong in a file of their own.

Check the nearest `selvage.config` above or beside the project. With `warning`, a successful build can have refuted or open rules. Read the diagnostics and fix the rules. Never change this policy to silence a failure. The settings are `debug` without optimisation, `release` with it and `publish` separately for delivery. All default to `error`. `liveVerification` (`true` or `false`) concerns editors only; leave it as it is.

`dotnet tool exec selvage start` sets up a project, the tool and the extension of the editor. It asks questions, so let the user start it; without a terminal it is `dotnet tool exec --yes selvage -- start --yes`. An editor with the Selvage extension verifies unsaved text and says "proven for this text". That is no proof of the build. Always finish with `dotnet build`. A Debug build can take proofs that Lean accepted for this user before (`local proof store`); they count like others.

Skill revision: 8
