# Selvage

**Vibe coding in C# with a safety net.** Your AI assistant writes the code. You decide the rules that must never break, and
every `dotnet build` proves them for every input they admit, or stops with an error at the source line.

- **Tests try examples, a proof covers all admitted inputs.** A refuted rule comes with a concrete input, which the assistant can use to fix the code.
- **The assistant learns it from the package.** The first build puts a skill into your repository that explains when and how to write rules.
- **Nobody writes proofs.** Rules are ordinary C#. Selvage generates the proof and Lean 4 checks it against the compiled assembly.

Only methods with `[Verify]` are proven, and only against the rules written there. So read the rules, even if you do not
read all of the code: a rule that says the wrong thing is proven too.

A unit test checks the inputs somebody thought of; Selvage is for decisions on values, such as amounts, limits, permissions and state transitions, where every
admitted input counts. It is not for code that mostly calls .NET or other packages, for `async`, or for statements about several threads, and a rule says
nothing for a call that violates its precondition. Those, and the question whether the rule is the right one, still need tests and review.

```powershell
dotnet add package Selvage.Build
```

- `Selvage.Build`: the package for any `net11.0` project, with the contract attributes, the analyzer, the verifier CLI and the Lean library.
- `Selvage.Sdk`: the same as an MSBuild SDK.
- `Selvage`: the command `selvage` for the setup check, questions about a project and the release (`dotnet tool install selvage`), the same questions as a local MCP server for AI assistants (`selvage mcp`), and the project template
  (`dotnet new install selvage`, then `dotnet new selvage -n MyProject`). A project cannot reference it; that is `Selvage.Build`.
- `Selvage.Templates`: the same template on its own. Install only one of the two.

The .NET SDK 11.0.1xx must be installed and selected. With a later feature band, such as 11.0.2xx, the build stops with `SEL4009`;
a `global.json` selects the right SDK: `{ "sdk": { "version": "11.0.100", "rollForward": "latestPatch" } }`. The first build on a machine that has to prove a rule fetches the pinned version of Lean
(about 1 GB, unpacked 3.8 GB on Windows, 3.7 GB on Linux and 3.5 GB on a Mac) and checks its SHA-256. It does so on Windows and Linux with x64 and on
Macs with an Apple processor; elsewhere install Lean with elan.

The first build also puts a skill for AI assistants into the repository (`.claude/skills/selvage/SKILL.md` and
`.agents/skills/selvage/SKILL.md`): when and how to write rules. An update of the package replaces the file if its text is newer, and the build says so;
put instructions of your own into a file of their own. `SelvageSkill=false` writes and replaces nothing.

A discount in whole cents, with tiers and a cap. The rule does not repeat the tiers:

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

`dotnet build` proves the rule for all admissible inputs or fails at the source line, in Debug as in Release, and so does `dotnet test`, which builds first. With `Capped` forgotten in the branch for members:

```text
Discounts.cs(25,13): error SEL2001: Method DiscountCents is refuted. Input (totalCents = 999999, isMember = true): the optimised form returns 149985. Violated: (long result) => result <= 10_000L in Discounts.cs(16,22).
```

A project with the package needs at least one `[Verify]` (`SEL4019`), so leave the package out of projects without rules, such as test projects, and do not put it into a `Directory.Build.props` for a whole repository. With `-v q` a proven build prints nothing.

A Debug build proves its optimised form, the same sources compiled with optimisation and without the symbol `DEBUG`, and says so. Only a DLL that was itself proven can be published or packed: `dotnet publish -c Debug` is refused.

Selvage has had no review by an outside party. What a proof claims and what it does not is in the
[documentation](https://github.com/simon-ai-labs/selvage).
