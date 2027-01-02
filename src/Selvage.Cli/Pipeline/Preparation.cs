using Selvage.Cli.Commands;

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
    public static async Task<(ToolchainLock? Lock, string Refused)> LockAsync(string lockPath, string? sdk, CancellationToken ct)
    {
        var read = await ToolchainLockFile.ReadAsync(lockPath, ct).ConfigureAwait(false);
        return read.Lock is not { } toolLock ? (null, read.Message)
            : (InputLoader.LockProblem(toolLock) ?? (sdk is null ? null : InputLoader.SdkProblem(toolLock, sdk))) is { } refused ? (null, refused)
            : (toolLock, "");
    }

    /// <summary>With SELVAGE_LAKE the caller brings Lean; nothing is installed.</summary>
    public static bool HasLean(ToolchainLock toolLock) => Toolchain.OwnLake is not null || Toolchain.FindLean(toolLock.LeanToolchain) is not null;

    /// <summary>What is missing on this machine. Asked by the build, and only when a proof has to be run. Nothing is changed here.</summary>
    /// <returns>Null if Lean and the library of this version are there, otherwise the exit code.</returns>
    public static int? Missing(VerifyOptions o, ToolchainLock toolLock)
        => !HasLean(toolLock) ? LeanMissing
            : o.Shares ? (Directory.Exists(o.ProofRoot) ? null : LibraryMissing)
            : !File.Exists(Path.Combine(o.ProofRoot, "lakefile.toml")) || !ProofWorkspace.HasLibrary(o.ProofRoot, o.Library) ? LibraryMissing
            : null;

    /// <summary>Why Lean is needed now, in a build that has to provide it first.</summary>
    public static string Reason(IReadOnlyList<string> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return $"Selvage: Lean is needed to prove {rules[0]}{(rules.Count == 1 ? "" : $" and {rules.Count - 1} more")}.";
    }

    /// <summary>
    /// A release run proves everything, and the build before it may have needed neither Lean nor the package. A package that is there stays as it is: whether its library is the one
    /// of this version, the run says.
    /// </summary>
    /// <returns>0, or the exit code after the reason was written.</returns>
    public static async Task<int> ProvideAsync(VerifyOptions o, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(o);
        var (toolLock, _) = await LockAsync(o.LockPath, null, ct).ConfigureAwait(false);
        if (toolLock is null || (o.Projects.FirstOrDefault() ?? o.ContractsProject) is not { } project || !ProofWorkspace.Brings(o.Library))
        {
            return 0; // The run names what is wrong with its inputs.
        }

        if (!HasLean(toolLock) && await SetupCommand.InstallAsync(toolLock, null, ct).ConfigureAwait(false) is not 0 and var failed)
        {
            return failed;
        }

        if (o.Shares)
        {
            // Compared, and compiled if need be, by the run (VerifyPipeline.PrepareAsync).
            return 0;
        }

        return File.Exists(Path.Combine(o.ProofRoot, "lakefile.toml")) || File.Exists(Path.Combine(o.ProofRoot, "lakefile.lean")) || File.Exists(o.ProofRoot) ? 0
            : await InitCommand.CreateAsync(o.ProofRoot, Path.GetFileNameWithoutExtension(project), toolLock, o.Library, null, ct).ConfigureAwait(false);
    }
}
