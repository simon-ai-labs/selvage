using Selvage.Cli.Pipeline;
using Selvage.Evidence;
using static Selvage.Cli.Constants;

namespace Selvage.Cli.Commands;

/// <summary>Creates the Lean package of a project and builds the Selvage library.</summary>
public static class InitCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        var proofs = Path.GetFullPath(a.Required(OptionNames.Proofs));
        var name = a.Required(OptionNames.Name);
        var library = a.Single(OptionNames.Library) ?? ProofWorkspace.DefaultLibrary;
        a.RejectUnused();

        var read = await ToolchainLockFile.ReadAsync(lockPath).ConfigureAwait(false);
        if (read.Lock is not { } toolLock)
        {
            Console.Error.WriteLine($"Error: {Codes.ToolchainMismatch}: {read.Message}");
            return ExitCodes.TechnicalError;
        }

        Toolchain.UseLean(toolLock.LeanToolchain);
        return await ProofWorkspace.InitAsync(proofs, name, toolLock, library, Console.Out).ConfigureAwait(false);
    }
}
