namespace Selvage.Cli.Commands;

/// <summary>
/// Installs the pinned Lean unless it is there. The build calls this when a verification finds no Lean, so
/// failures are written as build errors, and a lock or an SDK that would be refused in the end is refused here,
/// before Lean is fetched. With SELVAGE_LAKE the caller brings Lean; nothing is installed.
/// With --check it only answers whether Lean still has to be installed, for a script that wants to know it beforehand.
/// </summary>
public static class SetupCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        var check = a.Flag(OptionNames.Check);
        var archive = check ? null : a.SinglePath(OptionNames.Archive);
        var sdk = a.Single(OptionNames.Sdk);
        a.RejectUnused();

        var (toolLock, refused) = await Preparation.LockAsync(lockPath, sdk, ct).ConfigureAwait(false);
        if (toolLock is null)
        {
            return Fail(Codes.ToolchainMismatch, refused);
        }

        if (Preparation.HasLean(toolLock))
        {
            return 0;
        }

        if (check)
        {
            Console.Out.WriteLine($"Selvage: Lean ({toolLock.LeanToolchain}) is not installed yet; 'selvage setup' installs it.");
            return ExitCodes.Open;
        }

        return await InstallAsync(toolLock, archive, ct).ConfigureAwait(false);
    }

    private static int Fail(string code, string message)
    {
        Console.Out.WriteLine($"Selvage: error {code}: {message.ReplaceLineEndings(" ")}");
        return ExitCodes.TechnicalError;
    }

    /// <summary>Installs the Lean of the lock.</summary>
    /// <param name="archive">A file to take it from, or null for the address in the lock.</param>
    internal static async Task<int> InstallAsync(ToolchainLock toolLock, string? archive, CancellationToken ct)
    {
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

        var result = await new LeanInstaller().InstallAsync(target, url, pinned.Sha256, archive, Console.Out, ct).ConfigureAwait(false);
        return result.Ready ? 0 : Fail(result.Outcome == LeanInstallOutcome.WrongArchive ? Codes.ToolchainMismatch : Codes.MissingComponent, result.Diagnostic);
    }
}
