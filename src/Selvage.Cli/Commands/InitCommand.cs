namespace Selvage.Cli.Commands;

/// <summary>Creates the Lean package of a project and builds the Selvage library.</summary>
public static class InitCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        var proofs = Path.GetFullPath(a.RequiredPath(OptionNames.Proofs));
        var name = a.Single(OptionNames.Name) ?? "";
        var library = a.SinglePath(OptionNames.Library) ?? ProofWorkspace.DefaultLibrary;
        a.RejectUnused();

        var read = await ToolchainLockFile.ReadAsync(lockPath).ConfigureAwait(false);
        if (read.Lock is not { } toolLock)
        {
            Console.Error.WriteLine($"Error: {Codes.ToolchainMismatch}: {read.Message}");
            return ExitCodes.TechnicalError;
        }

        return await CreateAsync(proofs, name, toolLock, library).ConfigureAwait(false);
    }

    internal static async Task<int> CreateAsync(string proofs, string name, ToolchainLock toolLock, string library)
    {
        Toolchain.UseLean(toolLock.LeanToolchain);
        try
        {
            return await ProofWorkspace.InitAsync(proofs, name, toolLock, library, Console.Out, Toolchain.Home, Toolchain.Lake).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // For example a file where the directory should be, or a directory that cannot be written.
            Console.Error.WriteLine($"Error: {Codes.ToolFailure}: The Lean package '{proofs}' cannot be created: {e.Message}");
            return ExitCodes.TechnicalError;
        }
    }
}
