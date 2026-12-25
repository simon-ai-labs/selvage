namespace Selvage.Cli.Commands;

/// <summary>
/// Installs the pinned Lean unless it is there. The build calls this before every verification, so
/// failures are written as build errors, and a lock or an SDK that would be refused in the end is refused here,
/// before Lean is fetched. With SELVAGE_LAKE the caller brings Lean; nothing is installed.
/// </summary>
public static class SetupCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        var archive = a.SinglePath(OptionNames.Archive);
        var sdk = a.Single(OptionNames.Sdk);
        a.RejectUnused();

        static int Fail(string code, string message)
        {
            Console.Out.WriteLine($"Selvage: error {code}: {message.ReplaceLineEndings(" ")}");
            return ExitCodes.TechnicalError;
        }

        var read = await ToolchainLockFile.ReadAsync(lockPath).ConfigureAwait(false);
        if (read.Lock is not { } toolLock)
        {
            return Fail(Codes.ToolchainMismatch, read.Message);
        }

        // The build with such a lock or SDK would be refused in the end, also with a Lean of the caller.
        if ((VerifyPipeline.LockProblem(toolLock) ?? (sdk is null ? null : VerifyPipeline.SdkProblem(toolLock, sdk))) is { } refused)
        {
            return Fail(Codes.ToolchainMismatch, refused);
        }

        if (Environment.GetEnvironmentVariable(EnvironmentVariables.SelvageLake) is { Length: > 0 } || Toolchain.FindLean(toolLock.LeanToolchain) is not null)
        {
            return 0;
        }

        if (Toolchain.LeanDirectory(toolLock.LeanToolchain) is not { } target)
        {
            return Fail(Codes.ToolchainMismatch, $"The toolchain lock names no release of Lean: '{toolLock.LeanToolchain}'.");
        }

        var platform = Toolchain.Platform;
        if (toolLock.LeanArchives?.GetValueOrDefault(platform) is not { } pinned)
        {
            return Fail(Codes.MissingComponent, $"Lean ({toolLock.LeanToolchain}) is not installed, and the toolchain lock names no archive for {platform}. Install it with elan.");
        }

        if (!Uri.TryCreate(pinned.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            return Fail(Codes.ToolchainMismatch, $"The toolchain lock names no https address for Lean: '{pinned.Url}'.");
        }

        var result = await new LeanInstaller().InstallAsync(target, url, pinned.Sha256, archive, Console.Out).ConfigureAwait(false);
        return result.Ready ? 0 : Fail(
            result.Outcome == LeanInstallOutcome.WrongArchive ? Codes.ToolchainMismatch : Codes.MissingComponent,
            result.Diagnostic + (archive is null && result.Outcome == LeanInstallOutcome.Unavailable
                ? $" Without network access, fetch {url} elsewhere and set the property SelvageLeanArchive to the file."
                : ""));
    }
}
