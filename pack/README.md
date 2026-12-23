# Selvage

C# projects whose rules are proven in `dotnet build` with Lean 4, against the compiled assembly.

```powershell
dotnet add package Selvage.Build
```

- `Selvage.Build`: the package for any `net11.0` project, with the contract attributes, the analyzer, the verifier CLI and the Lean library.
- `Selvage.Sdk`: the same as an MSBuild SDK.
- `Selvage`: the command `selvage` for the setup check and the release (`dotnet tool install selvage`), and the project template
  (`dotnet new install selvage`, then `dotnet new selvage -n MyProject`). A project cannot reference it; that is `Selvage.Build`.
- `Selvage.Templates`: the same template on its own. Install only one of the two.

The .NET SDK 11 must be installed. The first Release build on a machine fetches the pinned version of Lean
(about 860 MB, 3.3 GB unpacked) and checks its SHA-256.

The first build also puts a skill for AI assistants into the repository (`.claude/skills/selvage/SKILL.md` and
`.agents/skills/selvage/SKILL.md`): when and how to write rules. An existing file is never touched; `SelvageSkill=false` leaves it out.

```csharp
[Verify]
public static long Outstanding(long total, long paid)
{
    Spec.Requires(total >= 0L && paid >= 0L);
    Spec.Ensures((long result) => result >= 0L);
    return total > paid ? checked(total - paid) : 0L;
}
```

`dotnet build -c Release` proves the rule for all admissible inputs or fails at the source line.

Selvage has had no review by an outside party. What a proof claims and what it does not is in the
[documentation](https://github.com/simon-ai-labs/selvage).
