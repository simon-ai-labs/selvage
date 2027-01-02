# Selvage: Formal Verification in the .NET Build

Technical developer documentation for writing contracts in C#, proving them with Lean 4 against the compiled assembly, and releasing on the result.

German version: [README.de.md](README.de.md). The documents under [docs/](docs) and the tool's messages are in English; messages are quoted here as the tool prints them.

## Toolchain

Selvage supports:

- Contracts in ordinary C# at the method: `[Verify]`, `Spec.Requires`, `Spec.Ensures`, and `[Transition]` with `Spec.State` and `Spec.Step` for finite workflows
- Automatic proof generation by four general strategies; the project contains no Lean file and there is no handwritten proof as a fallback
- Proof checking with Lean 4 (`v4.37.1`) over the bytes of the method in the built assembly, bound to its SHA-256; what the instructions mean is defined by a CIL model in Lean that is part of Selvage. Beyond .NET and Lean nothing is needed
- Verification inside every `dotnet build`, Debug as well as Release; a refuted, open or missing proof is a build error at the source line, as with a compiler
- A Roslyn analyzer that reports invalid contracts in the editor, at the position in the expression
- A release decision over the evidence: `selvage approve`, `selvage accept`, `selvage check`

A discount on an order, in whole cents: nothing below 100.00, then 5 %; from 500.00 on 10 %, for members 15 %, and never more than 100.00. The rule does not repeat the tiers. It says what must hold whatever they are: the discount is never negative, never more than the order and never more than the cap.

```csharp
private const long MaxCents = 10_000L;

[Verify]
public static long DiscountCents(long totalCents, bool isMember)
{
    Spec.Requires(totalCents >= 0L && totalCents <= 1_000_000L);
    Spec.Ensures((long result) => result >= 0L && result <= totalCents);
    Spec.Ensures((long result) => result <= 10_000L);

    if (totalCents < 10_000L)
        return 0L;
    if (totalCents < 50_000L)
        return totalCents / 20L;
    if (isMember)
        return Capped(totalCents / 100L * 15L);
    return Capped(totalCents / 10L);
}

private static long Capped(long discount) => discount > MaxCents ? MaxCents : discount;
```

```text
$ dotnet build
  Discounts net11.0 succeeded → bin/Debug/net11.0/Discounts.dll (Selvage: all rules proven for the optimised form)

# after a defect in the code (Capped forgotten in the branch for members):
Discounts.cs(25,13): error SEL2001: Method DiscountCents is refuted. Input (totalCents = 999999, isMember = true):
  the optimised form returns 149985. Violated: (long result) => result <= 10_000L in Discounts.cs(16,22).
```

Both outputs are from builds of [samples/Discounts](samples/Discounts), the second with its broken variant; paths are shortened and the time of the build is left out.

A rule can also fix the result completely:

```csharp
[Verify]
public static long Outstanding(long total, long paid)
{
    Spec.Requires(total >= 0L && paid >= 0L);
    Spec.Ensures((long result) => result >= 0L);
    Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

    return total > paid ? checked(total - paid) : 0L;
}
```

A rule can also be about objects. `Spec.Old` is the value before the call:

```csharp
[Verify]
public bool TryWithdraw(long amount)
{
    Spec.Requires(_balance >= 0L);
    Spec.Ensures((bool done) => done == (amount > 0L && amount <= Spec.Old(_balance)));
    Spec.Ensures((bool done) => _balance == (done ? checked(Spec.Old(_balance) - amount) : Spec.Old(_balance)));

    if (amount <= 0L || amount > _balance)
        return false;
    _balance -= amount;
    return true;
}
```

The proof is a statement about the assembly, not about the source text: Lean checks a theorem over exactly the extracted instructions, for all inputs that satisfy the precondition.

The published version is [1.5.0](docs/release-notes-1.5.0.md); this checkout develops 1.8.0. There has been no independent review. **Versions 1.0.0, 1.0.1 and 1.1.0 can report false rules as proven.** Check [affected patterns and next steps](docs/status.md#false-proofs-of-published-versions) before relying on old evidence. What is proven, what is assumed and what is missing is in [docs/claims.md](docs/claims.md), [docs/assumptions.md](docs/assumptions.md) and [docs/status.md](docs/status.md).

## Selvage and unit tests

A unit test checks the inputs somebody thought of. A proof covers every input that the precondition admits, and a broken rule usually comes with an input that shows it. No value has to be known at build time: in the example above `totalCents` stands for every amount from 0 to 1,000,000. Tests are still needed for I/O, for the interplay of the parts, for everything outside the model, and for whether the rule itself is the right one: a wrong rule is proven too.

**What it is for:** decisions on values, such as amounts, limits, permissions and state transitions.

**What it is not for:**

- code that mostly calls .NET or other packages: only a few of these calls are inside the model ([limitations](#limitations)); any other one leaves the rule unproven (`SEL1101`)
- `async` methods (`SEL1009`), and statements about several threads
- the callers of a method: a rule says nothing for a call that violates its precondition, and Selvage does not check that callers keep to it ([assumption A5](docs/assumptions.md))

Related tools: Code Contracts had the same idea. Its static checker used [abstract interpretation](https://www.microsoft.com/en-us/research/publication/static-contract-checking-with-abstract-interpretation/) and [accepted some unsoundness on purpose](https://link.springer.com/chapter/10.1007/978-3-662-46081-8_19), and it is [not supported from .NET 5 on](https://learn.microsoft.com/en-us/dotnet/framework/debug-trace-profile/code-contracts). [Dafny](https://dafny.org) is a language of its own that compiles to C#, among others; here the code stays C#, and the compiled DLL is checked.

## Setup

**Precondition:** the [.NET SDK 11.0.1xx](https://dotnet.microsoft.com/download/dotnet/11.0), from 11.0.100 on. It runs the build, so no package can bring it; with an older SDK the build stops. A later feature band (11.0.2xx and up) stops the build with `SEL4009` before Lean is fetched; a `global.json` selects the right one: `{ "sdk": { "version": "11.0.100", "rollForward": "latestPatch" } }`. For a `net11.0` project with the package the SDK's own `NETSDK1045` appears, because the restore already fails and loads no targets of a package; where the restore succeeds, and with `Selvage.Sdk`, it is `SEL4001`. The project must build `net11.0`.

From 1.5.0 on, `dotnet tool exec selvage start` sets everything up, the editor too, and asks before it changes anything ([quickstart](docs/quickstart.md#1-add-the-package)). By hand:

```powershell
dotnet add package Selvage.Build
```

The package holds the attributes, the analyzer, the command-line tool, the build targets and the Lean library. It has about 30 MB, because it brings the C# compiler precompiled for Windows and Linux on x64. The project keeps its own SDK, so this also works for `Microsoft.NET.Sdk.Web`.

**Lean** is not in the package, because it is too large for one. The first build on a machine that has to prove a rule downloads the version pinned in [`eng/toolchain.lock.json`](eng/toolchain.lock.json), compares its SHA-256 with the lock and unpacks it to `%USERPROFILE%\.selvage\lean` (`SELVAGE_HOME` moves it). The download has about 1 GB (Windows 992 MB, Linux 1,018 MB, Mac 973 MB), unpacked it takes 3.8 GB on Windows, 3.7 GB on Linux and 3.5 GB on a Mac. Another file than the pinned one is rejected (`SEL4009`). Windows and Linux on x64 are supported, and after `1.1.1` Macs with an Apple processor; elsewhere, also on a Mac with an Intel processor, Lean has to be installed with elan. A pinned Lean that elan already installed is used.

**For AI assistants** the package brings a skill, [`SKILL.md`](pack/skills/selvage/SKILL.md): when a rule is worth writing, what can be proven, how to write it, and what to do about a diagnostic. The first build writes it to `.claude/skills/selvage/` and `.agents/skills/selvage/` at the root of the Git repository, or next to the project where there is none; commit it. **An update of the package replaces the file** if its text is newer: the last line, `Skill revision:`, has a higher number. The build says so, and an edit is then only in Git, so put instructions of your own into a file of their own. `-p:SelvageSkill=false`, or the property in the project, writes and replaces nothing. It has no part in the verification: if it cannot be read or written, the build gives a warning of MSBuild and goes on. The packages contain it from `1.0.1` on; those up to `1.1.0` never replace a file that is there.

**Without network access:** fetch the archive named in the lock on another machine and build with `-p:SelvageLeanArchive=<file>`. The same digest is required.

The packages are on [nuget.org](https://www.nuget.org/packages/Selvage.Build); the author has not signed them. To use a state of this repository instead, `bash eng/release/pack.sh` (on Windows or Linux, x64) builds the packages into `artifacts/release`, and the project needs a `nuget.config` that names this directory as a source.

**Container (Linux x64):**

```bash
docker build -f eng/docker/Dockerfile.build -t selvage-build .
docker run --rm --user "$(id -u)" -v "$PWD:/work" selvage-build samples/Invoice/Invoice/Invoice.csproj
```

**The command `selvage`** is a .NET tool, from version `1.0.1` on. The build does not need it; it is for `doctor` and for the [release](#release):

```powershell
dotnet new tool-manifest
dotnet tool install selvage
dotnet selvage doctor
```

`doctor` checks that SDK and Lean match the pinned state. This installs the tool for one repository, in the version its manifest names; it has to be the version of `Selvage.Build`: `check` rejects evidence made with the proof library of another version. With `--global` the command is `selvage`. Without `--lock` the toolchain lock that came with the tool applies.

**Questions about a project** are answered by the same tool. None of these commands proves anything; each takes `--format json` ([answers.md](docs/answers.md)).

| Question | Command |
|---|---|
| Can this project use Selvage, and what comes next? | `selvage status --project Shop.csproj` |
| Which methods can carry a rule, and what prevents it for the others? | `selvage candidates --project Shop.csproj` |
| What does a rule at this method need? | `selvage method Shop.Invoices.MayPay --project Shop.csproj` |
| Are the rules written correctly? | `selvage bind --contracts Shop.csproj` |
| What did the last build say, and is it still about these files? | `selvage result --project Shop.csproj` |
| What does this diagnostic mean, and what is to be done? | `selvage explain SEL3001` |
| How does this or that work? | `selvage guide` |

`selvage mcp` offers the same seven to an AI assistant as tools of a local MCP server. `dotnet selvage mcp --configure` enters it in `.mcp.json` at the root of the repository; a build never does. The server takes
projects below that directory, starts one process for each call and cannot approve or release anything. Three of the tools build the project, which runs its MSBuild code. In a [trial](docs/research/assistant-server-trial.md) an
assistant did not do better with it than with the skill alone ([ADR-69](docs/adr/ADR-69-server-for-assistants.md)).

`dotnet add package selvage` does not work: NuGet refuses a tool as a package reference (`NU1212`). A project references `Selvage.Build`.

The first build on a machine compiles the Lean library (measured on 4 cores with Lean 4.37.1: 60 seconds). It is kept under `~/.selvage/library`, and all projects check their proofs against it there, after a comparison with the list in the package ([ADR-55](docs/adr/ADR-55-one-library-for-the-machine.md)).

## Projects

### Existing project

`dotnet add package Selvage.Build`, then write a rule at a method.

### New project

```powershell
dotnet new install selvage
dotnet new selvage -n MyProject
```

`Selvage.Templates` holds the same template; install only one of the two.

The template creates a class library with the package, a `global.json` that asks for the SDK 11.0.1xx, and one proven example method.

### Build

```bash
dotnet build
```

A proven `[Verify]` method satisfies the preconditions of the methods it calls in the same assembly,
including calls through unmarked helpers. The check uses the arguments and field values at each call.
A confirmed violation gives `SEL2003`. An unresolved call gives `SEL3003`. Callers without `[Verify]`
and callers in other assemblies remain responsible for meeting the preconditions.

Selvage generates the proof and Lean checks it against the built DLL. A rule that is refuted, open or not covered stops the build in every configuration; `dotnet test` and `dotnet run` build first and stop there too.

A Debug build is not optimised, and the compiler writes other instructions for it than for what is shipped. So Selvage has the compiler of the build compile the same sources once more with the command line of the build, but with optimisation, without the symbol `DEBUG` and with `RELEASE`. The rules are proven for this **optimised form**, and the build says so. The DLL in `bin/Debug` stays the one of the compiler, byte for byte, for running and debugging; what stands below `#if DEBUG` is not part of the proof ([ADR-41](docs/adr/ADR-41-every-build.md)). Version `1.1.0` verifies only builds that set `Optimize`, as Release does.

Results are written to `obj/selvage-Debug/net11-release/`, those of a Release build to `obj/selvage/net11-release/`, with a runtime identifier to `obj/selvage/<identifier>/net11-release/` and with a platform to `obj/selvage/<platform>/net11-release/`: `result.json` ([`selvage.result/7`](#release)), `report.md`, `timings.json` with the time of every step (`-p:SelvageTimings=true` prints a summary, see the [quickstart](docs/quickstart.md#where-the-time-went)) and the evidence per rule. A configuration of your own, such as `Production`, has its results in `obj/selvage-Production/`. If it sets `Optimize`, its own DLL is verified, as in Release; if not, its optimised form. Only a DLL that was itself proven can be published or packed, so none of a build without `Optimize`.

A green build shows that code and rule agree. That nobody removed a rule or changed it together with the code is noticed only against a recorded set: as long as there is none, the build says so. Record it with `selvage approve` as soon as the first rules are proven (see [Release](#release)).

A terminal shows the result behind the DLL, as above. `dotnet build -tl:off` shows every line of Selvage, and so does output that goes to a file. The first build that has to prove a rule also fetches Lean; `dotnet selvage setup` does that before. If `selvage.proofs.json` is committed and nothing changed since, a fresh checkout needs no Lean at all.

Debug and Release regenerate the proof for each rule. If its digest matches the entry in `selvage.proofs.json` beside the project, the build skips Lean for that rule. If a new member only moved the numbers by which the IL names others, the proof is kept as well, and Lean checks briefly that it holds for the new bytes ([ADR-68](docs/adr/ADR-68-programs-without-tokens.md)). If nothing at all changed since a verification that proved every rule, the build does not start the verifier ([ADR-54](docs/adr/ADR-54-unchanged-builds.md)). Commit this generated file and never edit it. A contributor can invent a matching digest. For untrusted changes run `dotnet build -p:SelvageReuseProofs=false` to prove everything and refresh the file. A second kernel always requires fresh proofs. `selvage accept` neither reads nor writes the file. See [ADR-43](docs/adr/ADR-43-proof-digests.md).

### While you type

With a [client for VS Code, Rider or Visual Studio](editors/README.md) the text in the editor is verified before it is saved: a refuted rule is marked at its `return` with the input that breaks it. A local service of the user does it with the same proofs as a build. It is no evidence; only a build proves.
A Debug build after it takes over what Lean has already accepted. It is on by default once a client is installed; `{"liveVerification":false}` in [selvage.config](docs/quickstart.md#selvageconfig) switches it off. See the [quickstart](docs/quickstart.md#6-verify-while-you-type) and the [measurements](docs/live-performance.md).

## Contract language

The rule is written inside the method, at the start of its body:

| Element | Meaning |
|---|---|
| `[Verify]` | Every build checks this method |
| `Spec.Requires(condition)` | Precondition over the parameters, and the fields of `this` and of parameters |
| `Spec.Ensures((T r) => condition)` | Postcondition over the parameters, the return value and their fields after the call; several are allowed |
| `Spec.Ensures(() => condition)` | The same for a method that returns nothing |
| `Spec.Throws<TException>(condition)` (from `1.0.1` on) | Where the condition holds before the call, the method has to throw exactly this exception of the namespace `System`; where none holds it has to return ([ADR-12](docs/adr/ADR-12-exceptions-and-loops.md)). A rule with it needs no `Spec.Ensures` |
| `Spec.Always(condition)` (from `1.5.0` on) | Said once in a private method of a sealed class: what holds for the private fields of every object. Every constructor and every method that writes one of them is proven to keep it, also without `[Verify]`, and the other public methods start from it ([ADR-66](docs/adr/ADR-66-rules-of-a-class.md)) |
| `Spec.Invariant(() => condition)`, `Spec.Decreases(() => number)` (from `1.0.1` on) | At the start of the body of a `for`, `while` or `do` loop: what holds each time the loop decides whether to go on, and a number that is never negative there and falls with every pass. In a `foreach` over an array, a `List<T>` or an `IReadOnlyList<T>` the condition can take the number of entries gone through, `Spec.Invariant((int passed) => sum <= 10L * passed)`, and `Spec.Decreases` is not needed ([ADR-80](docs/adr/ADR-80-foreach.md), not published yet). They help the proof and are no part of the contract |
| `Spec.SameValues(left, right)` (from `1.0.1` on) | [Compare stored fields recursively](docs/structural-comparison.md) for sealed classes and records, including nulls, and two array or `List<T>` parameters entry by entry for every length. Use `Spec.Old` on either side in a postcondition |
| `Spec.SameValuesInAnyOrder(left, right)` (from `1.0.1` on) | The same for two array or `List<T>` parameters whose order does not matter: every entry occurs equally often in both |
| `Spec.Old(value)` | Only in `Spec.Ensures`: the fields named in it as they were before the call, for example `Spec.Old(_balance)` |
| `[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]` | `int Decide(int state, int action)` is the transition of a finite workflow, 1 to 64 states and 1 to 64 actions. `[Transition]` only adds to `[Verify]`; without `[Verify]` the `Spec` calls are `SEL1013` |
| `Spec.State((int s) => ...)` | Which states within the bounds are valid; it works like a precondition, and nothing is proven about the other states. The initial state must be valid (`SEL1014`), and `Spec.Step` must not lead from a valid state to an excluded one (`SEL1015`) |
| `Spec.Step(expression)` | The expected next value for valid pairs of state and action |

Attributes and `Spec` calls are conditionally compiled: the compiler checks names and types but writes none of them into the DLL. The shipped assembly does not reference `Selvage.Contracts`.

A clause about objects may read instance fields, properties that only return a field, compare with `null`, and compare two references with
`ReferenceEquals`. About a `Nullable<T>` it may also say `HasValue`, `Value`, `GetValueOrDefault` and `a ?? 5`; `a.Value` without a value counts as a violation ([ADR-20](docs/adr/ADR-20-nullable-values.md)). Strings it may compare with `==`, `!=`, `string.Equals` and `string.IsNullOrEmpty`, it may ask for their `Length` ([ADR-21](docs/adr/ADR-21-strings-by-content.md), [ADR-28](docs/adr/ADR-28-length-and-characters.md)), and it may join them with `+`, `$"{a}: {b}"` and `string.Concat` ([ADR-31](docs/adr/ADR-31-joined-texts.md); not in version `1.1.0`). A clause that throws in C# counts as a violation. With `BigInteger` it may calculate and compare without an overflow, also about `long`: `(BigInteger)a + b <= long.MaxValue` ([ADR-36](docs/adr/ADR-36-biginteger-values.md)). A field of type `object` it may compare with null. A field that no clause mentions may change; `_count == Spec.Old(_count)` says that it does not.

For example, `Spec.Ensures((bool same) => same == Spec.SameValues(a, b));` specifies the element
comparer in [Reconciliation](samples/Reconciliation). The application passes it to `SequenceEqual`.
`SameLines` there compares two arrays of any length with the same line of contract, and its loop is proven
([ADR-10](docs/adr/ADR-10-arrays-and-loops.md)). `Manifests` does the same for a `List<T>`: with an index, with `SequenceEqual` and the comparer that is
passed, and in any order ([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md)). `RecentFirst` compares two finite reverse iterators on `int[]` ([ADR-13](docs/adr/ADR-13-finite-traversal.md)). Sorting is covered by runtime checks only. Build the SDK from this checkout
for this example. The marker is in the published package from `1.0.1` on.

A clause may use:

| Kind | Allowed |
|---|---|
| Arithmetic | `+`, `-`, `*` and the unary `-`, with `checked` or without; an overflow in a `checked` clause counts as a violation. `/` and `%`; a clause that divides by zero counts as a violation |
| Bits | `&`, `\|`, `^` and `~` on integers and enums |
| Comparison | `==`, `!=`, `<`, `<=`, `>`, `>=` |
| Logic | `&&`, `\|\|`, `!`, `?:` |
| Values | parameters, the result, fields as described above, the length of an array and its entries at a constant index (`r.Length`, `r[0]`, [ADR-29](docs/adr/ADR-29-new-arrays.md)) or at one that a parameter, a field, the result or a variable at a loop says (`xs[r]`, [ADR-79](docs/adr/ADR-79-entries-at-a-position.md)), literals, constants, enum members, conversions that keep the number (`int` or `uint` to `long`, `uint` to `ulong`, a smaller type to `int`) and those between an enum and its number |

Everything else is refused: other constructs, for example shifts, with `SEL1001`, any other call with `SEL1002`, and conversions that are not named here with `SEL1006`, for example to a smaller type, from `byte` or `ushort` to `uint` or `ulong`, and from a `char` of a string.

A method with `[Verify]` has at most 16 parameters, `this` not counted (five before `1.5.0`). A static method on values has at least one (a static getter has none; version `1.1.0` still refuses it). It can be `private`, and so can its class.

The accessor of a property or an indexer can carry `[Verify]` as well: it stands before `get`, `set` or `init`, and the clauses are the first statements of its body. Reports call it `get_Name` and `set_Name`. An operator, a local function or a lambda cannot; `[Verify]` on one is `SEL1009`. This works from `1.1.0` on. `1.0.1` reports the clauses in an accessor as `SEL1013`, and `[Verify]` in such a place without a clause not at all.

**A proven method also says something about its code.** A branch that no admitted input takes is named at its line (`SEL5001`), and so is checked arithmetic that never overflows (`SEL5002`). That is information only and never changes a result; `<SelvageHints>false</SelvageHints>` or `--no-hints` switches it off. The search for such branches starts after all proofs, only if every rule was proven, and ends after `SelvageHintSeconds` (20). Guards that throw are not reported.

**Each proven rule says whether it holds although other threads write.** `needsA14` in `result.json` and the line "Other threads" in `report.md` are `false` or "not needed" if Lean checked that the method, with those it calls, does the same as alone in one fixed state of the memory. That is so for a method on values only, and for one that writes nothing and reads no field twice on any path. A second read is named at its line (`SEL5003`). In every other case the rule assumes that no other thread changes during the call what the method reads. This is no statement about races in general, see [ADR-47](docs/adr/ADR-47-other-threads.md).

**A limit that comes from the business belongs into the clause as a literal.** In `Spec.Ensures((long r) => r == checked(now + Lifetime))` rule and code use the same constant, so a mistyped `Lifetime` stays proven. With `1800L` in the clause it is refuted. `selvage approve` protects the other way: it records the value, and a change is `SEL4004`.

No registration, no separate contract project and no Lean file are needed. A new `[Verify]` method is found and proven by the next build.

## Proof strategies

Selvage chooses a strategy by signature and body, never by a method, type or sample name:

| Strategy | For | How |
|---|---|---|
| `bool-cases` | `bool` parameters only, `bool` return | Evaluates the compiled method for every assignment; any body within the CIL model |
| `transition-cases` | `[Transition]` | One lemma per pair of state and action (at most 64 x 64); any body within the CIL model |
| `small-range` | Static methods on numbers and `bool` whose types and precondition leave at most 256 inputs, for example `month >= 1 && month <= 12`; the method and those it calls use no objects, no arrays and no `Nullable` | Runs the compiled method in the kernel for every input. Loops, recursion and products are fine here ([ADR-05](docs/adr/ADR-05-objects-enums-lambdas.md)) |
| `program` | Everything else: numbers and enums as parameters or result, instance methods, classes, branches, local variables, `switch`, calls within the assembly, `new`, lambdas made in the method | Runs the method with every method it reaches symbolically, over all heaps and at most 512 paths, where a branch whose sides only compute numbers counts once ([ADR-59](docs/adr/ADR-59-branches-that-meet.md)); what is left is linear arithmetic ([ADR-05](docs/adr/ADR-05-objects-enums-lambdas.md)) |

Outside the automation, where the build reports `SEL3001`: loops and recursion over more than a small range (other than the comparison of two arrays or lists with `Spec.SameValues` or `Spec.SameValuesInAnyOrder`, and loops of the marked method with `Spec.Invariant` and `Spec.Decreases`, [ADR-12](docs/adr/ADR-12-exceptions-and-loops.md), which can read entries of arrays and lists at an index, say something about those passed so far (`xs.Take(i).All(x => x <= best)`) and change what the method itself made before the loop), and statements about whole event sequences (each single transition is proven). About a product of two variables, a quotient and `&` the proof uses a fixed set of proven facts: bounds that follow from the bounds of the operands, a square and the written-out square of a sum or a difference are not negative, `x * (y + z)` as two products, `q * b <= a < q * b + b` for `q = a / b` with `a >= 0` and `b >= 1`; for `&`, `|` and `^` that the order of the operands does not matter and that the result has their width. What needs more stays open, for example that `(a & b) & c` is `a & (b & c)`, or that swapping the two bytes of a `ushort` swaps them. A path also stays open when the facts about its products lead to more than 25000 new linear constraints in one step, for example `x * x - 4 * x * y + 4 * y * y >= 0`; the limit counts constraints and not time, so the answer is the same on every machine.

The counterexample search runs for such a method too: a violation it finds is reported as `SEL2001`; without one the rule stays `SEL3001`. Where a proof about numbers stays open, the SAT solver that comes with Lean is asked as well: an input it names is run on the DLL, and only what the DLL confirms is reported. That it names none is never used. If the search itself fails or does not end within 60 seconds, for example in a loop without an upper bound, the result is `SEL4010`. The search runs the DLL. One built for arm64 is searched on x64 and the other way round, with a note in the result; one for 32 bits (`win-x86`, `linux-arm`) cannot be searched and is `SEL4010` as well. Set `PlatformTarget` to `AnyCPU` for it.

Examples, all proven without a Lean file in the project: [samples/Discounts](samples/Discounts) (the example above), [samples/Examples](samples/Examples) (ten methods), [samples/Objects](samples/Objects) (thirty proven decisions inside classes, records, lambdas, collections and state machines), [samples/Enums](samples/Enums) (six methods), [samples/Programs](samples/Programs) (99 methods with local variables, loops with an invariant, `switch`, objects and their classes, joined strings, `Spec.Old`, calls, `new` and lambdas), [samples/Payments](samples/Payments) (an incoming payment spread over a list of open invoices; the three rules about the amounts are proven, the code that filters, sorts and walks through the list is not), [samples/Native](samples/Native) (five methods), [samples/Invoice](samples/Invoice), [samples/Filing](samples/Filing), [samples/Starter](samples/Starter).

Every proven method also has a falsification: under `#if REFUTED` it has a body with one defect and the same contract. [samples/Refuted](samples/Refuted/Refuted.csproj) compiles the files of Starter, Native, Examples, Discounts, Objects, Enums, Payments, Programs and Reconciliation that way; its build must fail, with a counterexample for every method. Invoice and Filing have their own broken variants. `bash samples/Refuted/Acceptance/run.sh` checks both directions.

## Diagnostics

Open rules stop the build by default. To keep running tests during development, put `{"debug":"warning"}` in [selvage.config](docs/quickstart.md#selvageconfig) beside the project. Optimised builds and delivery still require proofs. Tool failures and invalid evidence always stop the build.

### Status and exit codes

| Status | Meaning | Exit code |
|---|---|---|
| `Proven` | Theorem checked, all bindings match | `0` |
| `Refuted` | A concrete counterexample on the DLL exists (`SEL2001`, `SEL2002`) | `2` |
| `Unknown` | Proof open, time or resource limit (`SEL3001`, `SEL3002`), or it starts from `Spec.Always` and another method breaks that (`SEL3004`) | `3` |
| `Unsupported` | The method, or one it calls, is outside the CIL model (`SEL1101`) | `3` |
| `Error` | Evidence is missing, does not match or was altered (`SEL40xx`) | `4` |

When several are present, `4` takes precedence over `2`, and `2` over `3`. `selvage accept` is the exception: it ends with `0` for a release and with `4` for everything else, also when a rule is refuted or open. The exit code of each run is in `acceptance.json`.

### Code ranges

| Range | Raised by | Examples |
|---|---|---|
| `SEL10xx` | Contract binding; analyzer in the editor and in the build, except `SEL1003`, which only the verification finds | `SEL1001` unsupported construct or type, `SEL1002` call that is not allowed, `SEL1005` incomplete rule |
| `SEL1101` | Verification, never the editor | the method, or one it calls, is outside the CIL model |
| `SEL20xx` | Verification result, refuted | `SEL2001` counterexample with concrete inputs |
| `SEL30xx` | Verification result, open | `SEL3001` proof open, `SEL3002` resource limit of Lean reached, `SEL3004` the rule of the class is not kept everywhere |
| `SEL1102` | Build, warning | the project builds only a framework without evidence |
| `SEL1103` | Build, warning | unusable proof file, proving again |
| `SEL1104` | Build, warning | could not update the proof file |
| `SEL1105` | Build, warning | local proof store or an entry of it refused, proving again |
| `SEL40xx` | Technical and evidence errors | `SEL4001` verifier component missing, `SEL4002` evidence belongs to another DLL, or the DLL was written again after it was compared with its sources, `SEL4003` required rule removed, `SEL4008` axiom not allowed, `SEL4012` a different theorem was checked, `SEL4017` evidence altered, `SEL4025` DLL with native code (ReadyToRun) |
| `SEL50xx` | Information about a proven method | `SEL5001` branch that no admitted input takes, `SEL5002` checked arithmetic that never overflows, `SEL5003` second read of a field that another thread can change |

The complete list is [docs/diagnostics.md](docs/diagnostics.md): for every code what it means and what to do, for those about your code with an example and its correction. `dotnet selvage explain SEL3001` prints the same without a network.

### What the build reports

| Case | Diagnostic |
|---|---|
| Code violates the rule | `SEL2001` at the reached `return` line, with the inputs by parameter name, the actual value, and the violated postcondition with its location |
| Disallowed second dispatch in a workflow | `SEL2001 ... Input (state = 6, action = 4): the DLL returns 22, expected 6. ... Event sequence: start in state 0, ApproveB -> state 2, Send -> state 6, then Send: returns 22.` |
| `Spec.Throws` is violated | `SEL2001` with the input, what the DLL does and the exception expected |
| `Spec.Throws` names an exception the model does not tell apart | `SEL1016` at the type |
| Call that is not allowed in a contract | `SEL1002` at the position in the expression |
| Static field or other data in a contract that is neither reached from a parameter, `this` or the result nor a constant | `SEL1004` at the position in the expression |
| Not proven that any input satisfies the precondition | `SEL1003` |
| Method outside the automation, no counterexample found | `SEL3001 Proof open: ...` with the clauses that could not be shown, for each a path on which it is open (`on the path where a <= 0 is false (line 12), up to line 15`), and how many inputs were tried |
| Clause in a branch, after other code, or in a method without `[Verify]` | `SEL1012`, `SEL1013` at the clause |
| Rule written as `Verify.For(...)` instead of in the method, which would not be checked | `SEL1017` at `Verify.For` |
| A proven rule that nobody approved, if the build demands it (`SelvageRequireApproval=true`, `--require-approval`) | `SEL4034` |
| Required rule removed | `SEL4003`, when `selvage.required.json` names it; `verify`, `accept` and `check` find the file next to the project, as the build does |
| Compiled proof library of a project with `SelvageProofs` (`--proofs`) in which a definition behind the statement is another one, at `accept` or with `--second-kernel` | `SEL4033` |
| Initial state of a workflow excluded by `Spec.State`, or a step into an excluded state | `SEL1014` at the condition, `SEL1015` at the step |
| Approved contract changed | `SEL4004` with the clauses that are missing or new, and whether the contract became weaker (with an input), stronger or stayed equivalent |
| Verification switched off by a property, in whichever configuration | `SEL4020` |
| Code that compiles only with `DEBUG`, in a build without `Optimize` | the error of the compiler at its line, and `SEL4030` |
| Project builds no `net11.0` | `SEL4021` |
| Optimised build that writes no portable PDB, or one in which a tool such as Fody rewrites the DLL after the compiler, so nothing shows from which sources the DLL was compiled | `SEL4027` |
| Project that takes its compiler from the package `Microsoft.Net.Compilers.Toolset` instead of from the .NET SDK | `SEL4027`; remove the package |
| DLL that was compiled with another version of a library than the one the rules are read with, for example because a run by hand does not repeat a property of the build | `SEL4027`, with the name of the library |
| Run by hand with another signing key than the build, if a library shows its internal members to one of the two only | `SEL4027`; repeat for example `SignAssembly=true` |
| Unusable argument or property, for example a timeout that is no number | `SEL4022` |
| Verifier ended without an error but proved nothing in this run, or did not compare the approved rules | `SEL4023` |
| Publishing or packing, in every configuration and also with `--no-build`, a DLL whose bytes the last verification did not prove, also one of a project in `SelvageProject`; so also `dotnet publish -c Debug` | `SEL4024` |
| A DLL with native code besides its IL (ReadyToRun), at the verification or with `check --delivered` | `SEL4025` |

A counterexample is reported only with concrete inputs; for an open proof none is invented.

A build that fails leaves its DLL in `bin` and `obj`. `dotnet publish --no-build` and `dotnet pack --no-build` deliver a Release DLL only if it is, byte for byte, the one the last verification proved; no new proof is run. This also holds when another project is published that references the one with the rules. Not covered: `dotnet run --no-build`, another project that is built with `--no-build` and brings the DLL along or that puts it into its own package, and the other frameworks of a project that also builds `net11.0` (see [docs/soundness.md](docs/soundness.md)).

To ask about one method while you write its contract, name it: `selvage prove Checks.Sign`. The answer and the exit code are about this method alone. It is no release and leaves nothing behind that one could rest on.

## Release

```bash
selvage approve --project <Project.csproj> --out obj/selvage --required selvage.required.json
selvage accept  --project <Project.csproj> --out obj/selvage-accept --required selvage.required.json
selvage check   --project <Project.csproj> ... --assembly <Name>=<built.dll> --delivered <Name>=<shipped.dll>
```

| Command | Effect |
|---|---|
| `approve` | Records the required rules in `selvage.required.json`. With the file in the project, every build reports `SEL4003` as soon as one of these rules disappears and `SEL4004` as soon as one of their contracts is weakened or changed. |
| `accept` | Verifies every rule (no filter) twice from scratch in separate directories, has every proof checked by a second kernel as well ([ADR-11](docs/adr/ADR-11-second-kernel.md)), compares the definitions behind each statement with those of this version of Selvage ([ADR-56](docs/adr/ADR-56-definitions-behind-the-statement.md)), and writes `acceptance.json`. Both runs must prove every rule automatically and show the same statement about the same DLL. |
| `check` | Repeats only the decision over existing evidence and compares the shipped bytes (`SEL4002`); a DLL with ReadyToRun code is refused (`SEL4025`). Nothing is verified again, and nothing is built. |

The `schema` field of `result.json` is `selvage.result/7` and `schemaVersion` is 7. The top-level `run` identifies the decision that wrote the file. Each rule has its own `run` identifying its evidence. These can differ after `verify --rule` or `check`. Outside Release, both identifiers end with `@` and a hash of the configuration name.

Per-rule proof details include `proofSource`, `strategy`, `strategySha256`, `applicationProofFiles`, `openGoals`, `kernelChecked` and `goalMatched`.

- `freshProof` says whether Lean checked the whole proof in this run. A kept proof has `freshProof: false`, names `selvage.proofs.json` in `provenIn` and omits `axioms`. One from the local proof store of a Debug build names `local proof store` and keeps its report.
- `provenFor` used to name the earlier DLL by digest. A portable entry names no earlier DLL, so a valid proof in this format omits the field. A proof from the local proof store names the DLL it was made for.
- `needsA14` says for a proven rule whether it assumes that no other thread writes during the call ([ADR-47](docs/adr/ADR-47-other-threads.md)). It has no influence on the release.
- `secondKernel` identifies the independent kernel and its version when a second check was performed.
- `hints` contains optional observations about the implementation. They do not affect the decision.

Further commands: `selvage start`, `setup`, `init`, `verify`, `catalog`, `bind`, `emit-lean`, `doctor`, `inspect`, `live`, `lsp`.

`selvage catalog` writes the required set as a file. `selvage verify --catalog <file> --contracts <Project.csproj> --assembly <Name>=<built.dll> ...` proves the project against that file: a contract or method that differs from it, or a `[Verify]` method for which it requires no rule in the profile of the run, blocks. Without `--contracts` there is no source code to generate a proof from.

## What a proof claims

When a rule is reported as `Proven`, Lean has accepted a theorem that

1. quantifies over **all** inputs that satisfy the precondition,
2. refers to the instructions of the method in **exactly the DLL** whose SHA-256 is in the evidence,
3. has as its statement exactly the type generated from the `Spec.Requires`, `Spec.Ensures` and `Spec.Throws` of the method,
4. uses only the axioms `propext`, `Quot.sound` and `Classical.choice`,
5. was generated by Selvage itself (`proofSource = SelvageGenerated`).

A release (`released = true`, exit code `0`) requires this for every required rule and, in addition, at least one admissible input per rule confirmed on the DLL.

Not claimed:

- Anything about code outside the method and the methods of the same assembly it calls: callers, adapters, encoding, database, network.
- Anything about another build. A rebuilt DLL has another hash and needs a new run.
- Anything about the JIT, the runtime, the hardware, or the correctness of Lean and of the CIL model themselves ([docs/soundness.md](docs/soundness.md)).
- For `[Transition]`, a theorem about whole event sequences; the theorem holds for every single transition.
- That the rule is the right rule. Whether a postcondition says what the business means is decided by people, not by Lean.

Observations such as examples and the counterexample search can refute a rule but never prove one.

## Limitations

- Whatever lies outside the four strategies stays open and blocks the build.
- Only `net11.0` is verified, and only optimised code ([ADR-02](docs/adr/ADR-02-cil-binding.md)): for a build without `Optimize`, such as Debug, the optimised form and not the DLL in `bin/Debug` ([ADR-41](docs/adr/ADR-41-every-build.md)). A tool that rewrites that DLL after the compiler does not rewrite the optimised form.
- `[Verify]` accepts non-generic static and instance methods and constructors of classes with `bool`, the integer types from `sbyte` to `ulong`, enums over them, `Nullable<T>` of these (`int?`, [ADR-20](docs/adr/ADR-20-nullable-values.md)), `string` as a value that is compared, measured and joined ([ADR-21](docs/adr/ADR-21-strings-by-content.md), [ADR-28](docs/adr/ADR-28-length-and-characters.md), [ADR-31](docs/adr/ADR-31-joined-texts.md), [ADR-40](docs/adr/ADR-40-built-texts.md)), `BigInteger` with sums, products, comparisons and conversions from and to `int` and `long` ([ADR-36](docs/adr/ADR-36-biginteger-values.md)), `decimal` with constants, comparisons, `+`, `-` and conversions from `int` and `long` ([ADR-48](docs/adr/ADR-48-decimal-values.md)), and classes, records and structs of the same assembly. An enum may also come from another assembly whose DLL lies next to the verified one, but not from .NET itself; the evidence is then bound to the bytes of that DLL too. A proof about an enum covers all values of the underlying type, also those without a name, because `(Light)7` is legal C#. A proof about an object covers every value of its fields, also those its constructor would refuse, `null` for every parameter, and two parameters that are the same object.
- A struct of the assembly may be a parameter, a result or a local variable. Code that changes one in place, a struct in a field or an array, one with explicit or extended layout, and `[Verify]` at an instance member of a struct are outside; a static method or getter of a struct can carry a rule ([ADR-23](docs/adr/ADR-23-structs.md)).
- A program that uses `foreach` over a list and a query ending in `ToArray` or `ToList` is refused: the generated append is conservatively treated as a list change ([ADR-80](docs/adr/ADR-80-foreach.md)).
- A query result made before a loop cannot be carried through it. If a query leaves an object field unknown before a loop, its rule can remain open ([ADR-12](docs/adr/ADR-12-exceptions-and-loops.md)).
- A tuple of two to seven parts may be a parameter, a result, a local variable or an entry of a list, and a clause names its parts as the source does or as `Item1` ([ADR-78](docs/adr/ADR-78-tuples.md)). A tuple changed in place (`t.Item1 = 1`), one with a `float` or `double`, arrays of tuples, `Equals` and the other methods of `ValueTuple` are outside. A loop over a list of tuples is proven where a clause of the rule says something about its entries with `All`, `Any` or `Count` or names one at a position (`xs[r].N`), also `foreach` with `Spec.Invariant`.
- A parameter can be an `IEnumerable<T>`, which `Any` and `All` ask, or an `ImmutableArray<T>` with `Length`, `IsEmpty`, `IsDefault`, `IsDefaultOrEmpty`, `==` and entries; the one of `default` throws as in .NET. Entries of these and of lists can be classes, also open ones, structs and tuples of the assembly. Behind `IEnumerable<T>` the proof assumes a finite sequence that is the same each time; a class of the assembly that is one is refused. Arrays of structs, strings in a condition of the method, making an `ImmutableArray<T>` and returning one of the two are outside ([ADR-77](docs/adr/ADR-77-more-sequences-and-entries.md)).
- Static methods with `float` or `double` arguments can use same-width comparisons, constants, branches, unary minus and `IsNaN`. For a clamp that returns its input when both comparisons fail, `Spec.Requires(!double.IsNaN(x));` lets Selvage prove `Spec.Ensures((double r) => r >= 0 && r <= 1);`. Without the guard, NaN is a counterexample. Binary floating-point arithmetic and conversions between widths are outside the model. See [ADR-45](docs/adr/ADR-45-floating-comparisons.md).
- Methods and clauses can use `Math.Min`, `Math.Max` and `Math.Clamp` on the eight integer types. Reversed bounds throw `ArgumentException` in a method and violate an evaluated clause. In methods, `ArgumentNullException.ThrowIfNull(order)` matches `Spec.Throws<ArgumentNullException>(order == null)`. See [ADR-44](docs/adr/ADR-44-integer-math-and-null-guard.md).
- Outside are structs of .NET other than `Nullable<T>`, tuples, `BigInteger` and `decimal`, generic structs, interfaces, everything about strings but comparisons, `Length`, characters at constant indices, a constant start or end ([ADR-60](docs/adr/ADR-60-starts-and-ends-of-strings.md)), the text of an `int` or a `long` with the invariant culture or of an enum ([ADR-64](docs/adr/ADR-64-numbers-and-enums-as-text.md), [ADR-71](docs/adr/ADR-71-text-of-a-long.md)) and joining them ([ADR-31](docs/adr/ADR-31-joined-texts.md) names what of it is covered), collections, lists other than parameters, results ([ADR-76](docs/adr/ADR-76-lists-as-a-result.md)) and fields of type `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>` and parameters of type `IEnumerable<T>` ([ADR-61](docs/adr/ADR-61-lists-in-fields-and-interfaces.md), [ADR-77](docs/adr/ADR-77-more-sequences-and-entries.md)), of sets and dictionaries everything but asking for a key ([ADR-62](docs/adr/ADR-62-questions-for-a-key.md)), of LINQ everything but `SequenceEqual` with a comparer, `Any()` and `Count()`, `Any`, `All` and `Count` with a condition and, in the method only, `First` and `FirstOrDefault` with one and `Where` and `Select` with `ToArray` or `ToList` behind them ([ADR-63](docs/adr/ADR-63-any-and-all.md), in a clause also about parameters, fields and the result, [ADR-73](docs/adr/ADR-73-conditions-over-entries.md), [ADR-74](docs/adr/ADR-74-searches.md), [ADR-75](docs/adr/ADR-75-queries.md)), arrays beyond [ADR-29](docs/adr/ADR-29-new-arrays.md) (among them new ones whose length is no constant, with three or more constants in one initializer, or of structs or floating point), `Func` parameters, calls into .NET except the calls above, the constructors of `Exception` and of the twelve exceptions of ADR-12 (also as the base of an exception class of your own, [ADR-26](docs/adr/ADR-26-protected-regions.md)), the methods of [ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md) and [ADR-13](docs/adr/ADR-13-finite-traversal.md) and the members of `BigInteger` in [ADR-36](docs/adr/ADR-36-biginteger-values.md) and of `decimal` in [ADR-48](docs/adr/ADR-48-decimal-values.md), `is`, `as` and casts with anything but a class of the assembly ([ADR-18](docs/adr/ADR-18-classes-of-objects.md)), and also with such a class, like `using`, where a value of a library type outside the core library of .NET was put into a place of another type ([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md)), equality of two records, static fields other than `static readonly` ones with a constant ([ADR-22](docs/adr/ADR-22-constants-in-static-fields.md)) or a new object, whose content stays unknown ([ADR-30](docs/adr/ADR-30-objects-in-static-fields.md)), a result that is an exception other than the twelve of [ADR-12](docs/adr/ADR-12-exceptions-and-loops.md), types of the assembly that .NET may not load ([ADR-30](docs/adr/ADR-30-objects-in-static-fields.md)), calls of native methods (`DllImport`) of a library and into a library that has one with `SuppressGCTransition` ([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md)), and exception filters that use more than the type of the exception and local values ([ADR-37](docs/adr/ADR-37-exception-filters.md)). `catch`, `finally` and `using` are covered ([ADR-26](docs/adr/ADR-26-protected-regions.md)), and so is `lock`, about which a rule says nothing regarding other threads ([ADR-27](docs/adr/ADR-27-lock.md)). The full list is in [ADR-05](docs/adr/ADR-05-objects-enums-lambdas.md). [samples/Objects](samples/Objects) shows how such code calls a proven method; the code around it is not proven.
- If a method with a rule, or one it calls, names a type or a method of a library, the DLL of this library has to lie next to the verified DLL and has to have it; otherwise the rule ends in `SEL1101`. In a class library, `CopyLocalLockFileAssemblies` puts the DLLs of its packages there ([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md), decision 10).
- A rule at a virtual method is about its own body, not about an override in a subclass.
- A rule is released only with a proof that its precondition can be met. The input for it comes from a search over trial inputs, so `SEL1003` does not prove that the precondition is contradictory.
- The CIL model covers integer arithmetic, bits, shifts and conversions of every width and sign, comparisons, branches, local variables, objects, and calls within the assembly. Floating point and exception filters other than those of [ADR-37](docs/adr/ADR-37-exception-filters.md) are outside it (`SEL1101`), and so is a method with a path that is not valid code, which no compiler writes. The model is Selvage's own code and has no outside review ([docs/soundness.md](docs/soundness.md)).
- The counterexample search runs the assembly under test in a child process: every `[Verify]` method, also one outside the automation, usually up to 4096 times with inputs its precondition admits, and up to 4096 times more with the constants written in the code, and with whatever that method calls. Verify foreign assemblies only in an isolated environment (`eng/docker/`).
- The author has not signed the packages; they carry only the repository signature of nuget.org. The open items are listed in [docs/status.md](docs/status.md).

## Recommended workflow

1. Set up the verifier and confirm it with `selvage doctor`.
2. Create a project from the template, or add `Selvage.Build` to an existing project.
3. Mark a method with `[Verify]` and write `Spec.Requires` and `Spec.Ensures` at the start of its body.
4. Run `dotnet build` and correct the code or the rule until every rule is proven.
5. Record the required rules with `selvage approve`, as soon as the first ones are proven.
6. Confirm with `selvage accept`, and compare the shipped assembly with `selvage check --delivered`.

## Selvage on itself

Selvage uses the published `Selvage.Build` `1.1.2` on its own code: a Release build of the command-line tool proves 212 rules about its decisions, such as
the exit codes, the condition for a release and the typing rules of contracts. In CI the package of the commit itself proves the same rules a second time and has to refute
an error that is put in. Most methods are outside what Selvage can prove, among them everything that uses LINQ or calls Roslyn, and with it the parts that read the DLL and
write the proofs. What is covered and what is not is in [ADR-16](docs/adr/ADR-16-self-verification.md).

## Repository layout

| Path | Content |
|---|---|
| `src/Selvage.Contracts` | `[Verify]`, `[Transition]` and the `Spec` calls |
| `src/Selvage.Frontend` | Binds contracts (IR v1), generates the Lean statement types and the proofs |
| `src/Selvage.Analyzers` | Reports invalid contracts while typing, at the position in the expression |
| `src/Selvage.CodeFixes` | Offers the correction in the editor where there is only one |
| `src/Selvage.Backend.Lean` | Extracts the method body from the DLL, runs Lean and decodes its output |
| `src/Selvage.Evidence` | Evidence format, comparison of required and actual, release decision |
| `src/Selvage.Reporting` | Reports from the results |
| `src/Selvage.Cli` | `selvage start / setup / init / prove / verify / accept / approve / check / catalog / status / candidates / method / bind / result / guide / explain / mcp / emit-lean / doctor / inspect / live / lsp` |
| `editors/` | Clients of `selvage lsp` for VS Code, Rider and Visual Studio |
| `eng/benchmark` | Measures builds and the verification of edits |
| `pack/Selvage.Build` | The package for any project: attributes, analyzer, CLI, build targets and Lean library |
| `pack/Selvage.Sdk` | The same content as an MSBuild SDK (`<Project Sdk="Selvage.Sdk" />`); the samples use it |
| `src/Selvage.Cli` as a package | `Selvage`: the .NET tool and the project template, `dotnet tool install selvage` and `dotnet new install selvage` |
| `pack/skills` | The skill for AI assistants that both packages put into the user's repository |
| `pack/Selvage.Templates` | Project template: `dotnet new selvage -n MyProject` |
| `eng/release`, `eng/docker` | Building and trying the packages; build containers |
| `proofs/` | Lean library `Selvage` (contract semantics, CIL model, tactics); no proofs of individual methods |
| `samples/` | Sample projects: Discounts, Starter, Examples, Objects, Enums, Programs, Payments, Reconciliation, Native, Refuted (their broken variants), Invoice, Filing |
| `tests/` | Unit and end-to-end tests; acceptance scripts are under `samples/*/Acceptance` |

Getting started step by step: [docs/quickstart.md](docs/quickstart.md). What came with each version, and why: [change log (PDF)](docs/datasheet/Selvage-Changelog-EN.pdf).

Found a false proof or a weakness? Report it privately: [SECURITY.md](SECURITY.md).

## License

MIT, see [LICENSE](LICENSE). Lean is a separate project under its own license.
