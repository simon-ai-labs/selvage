namespace Selvage.Cli.Pipeline;

/// <summary>What the build still has to provide before it can prove. Both take minutes on a new machine, so the build gives each a step of its own with a name (ADR-06).</summary>
public static class Preparation
{
    /// <summary>
    /// The exit codes of <c>build-verify --if-prepared</c> when nothing was verified. They are told apart from those of a verification, and only the build knows them.
    /// </summary>
    public const int LeanMissing = 6;
    public const int LibraryMissing = 7;

    /// <summary>The lock the proofs are made with, or why it or the .NET SDK is refused. That is said before Lean is fetched: the build would be refused in the end, also with a Lean of the caller.</summary>
    public static async Task<(ToolchainLock? Lock, string Refused)> LockAsync(string lockPath, string? sdk)
    {
        var read = await ToolchainLockFile.ReadAsync(lockPath).ConfigureAwait(false);
        return read.Lock is not { } toolLock ? (null, read.Message)
            : (InputLoader.LockProblem(toolLock) ?? (sdk is null ? null : InputLoader.SdkProblem(toolLock, sdk))) is { } refused ? (null, refused)
            : (toolLock, "");
    }

    /// <summary>With SELVAGE_LAKE the caller brings Lean; nothing is installed.</summary>
    public static bool HasLean(ToolchainLock toolLock) => Toolchain.OwnLake is not null || Toolchain.FindLean(toolLock.LeanToolchain) is not null;

    /// <summary>
    /// Asked by the build at the start of its one call. Nothing is changed here. If something is missing, the rules are looked at first: a project without any ends with
    /// SEL4019 before one of the steps that take minutes. Only this one error comes earlier; whatever else is wrong, the verification says.
    /// </summary>
    /// <returns>Null if the verification can begin, otherwise the exit code.</returns>
    public static async Task<int?> MissingAsync(VerifyOptions o, string? sdk, CancellationToken ct = default)
    {
        var (toolLock, refused) = await LockAsync(o.LockPath, sdk).ConfigureAwait(false);
        if (toolLock is null)
        {
            BuildMessages.WriteLoadErrors(o, [$"{Codes.ToolchainMismatch}: {refused}"]);
            return ExitCodes.TechnicalError;
        }

        int? missing = !HasLean(toolLock) ? LeanMissing
            : !File.Exists(Path.Combine(o.ProofRoot, "lakefile.toml")) || !ProofWorkspace.HasLibrary(o.ProofRoot, o.Library) ? LibraryMissing
            : null;
        return missing is null || await AnyRuleAsync(o, ct).ConfigureAwait(false) ? missing : ExitCodes.TechnicalError;
    }

    /// <summary>Reads the rules as the verification does.</summary>
    private static async Task<bool> AnyRuleAsync(VerifyOptions o, CancellationToken ct)
    {
        if (o.Projects.Count == 0)
        {
            return true;
        }

        var code = await CodeCatalog.BuildAsync(o.Projects, o.Profile, o.Configuration, new ProjectAccess(true, o.Assemblies, o.Compilations), ct).ConfigureAwait(false);
        if (code.NoRule)
        {
            BuildMessages.WriteLoadErrors(o, code.Errors);
        }

        return !code.NoRule;
    }
}
