# Sizzle

C# projects whose rules are proven in `dotnet build` with Lean 4, against the compiled assembly.

- `Sizzle.Sdk`: MSBuild SDK with the contract attributes, the analyzer, the verifier CLI and the Lean library.
- `Sizzle.Templates`: `dotnet new sizzle -n MyProject` creates a project that uses it.

Lean and the .NET SDK 11 are not in the packages; `install.ps1` of the GitHub release sets them up on Windows.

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

This is a pilot. What a proof claims and what it does not is in the
[documentation](https://github.com/simon-ai-labs/sizzle).
