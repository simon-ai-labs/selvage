namespace Selvage.Cli.Commands;

/// <summary>Compiles the proof library of this machine, or creates a Lean package of its own where <c>--proofs</c> names one, as a checkout of Selvage has it.</summary>
public static class InitCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        var proofs = a.SinglePath(OptionNames.Proofs) is { } named ? Path.GetFullPath(named) : null;
        var output = a.SinglePath(OptionNames.Out) is { } other ? Path.GetFullPath(other) : null;
        var name = a.Single(OptionNames.Name) ?? "";
        var library = a.SinglePath(OptionNames.Library) ?? ProofWorkspace.DefaultLibrary;
        a.RejectUnused();

        var read = await ToolchainLockFile.ReadAsync(lockPath, ct).ConfigureAwait(false);
        if (read.Lock is not { } toolLock)
        {
            Console.Error.WriteLine($"Error: {Codes.ToolchainMismatch}: {read.Message}");
            return ExitCodes.TechnicalError;
        }

        return await CreateAsync(proofs, name, toolLock, library, output, ct).ConfigureAwait(false);
    }

    internal static async Task<int> CreateAsync(string? proofs, string name, ToolchainLock toolLock, string library, string? output, CancellationToken ct)
    {
        Toolchain.UseLean(toolLock.LeanToolchain);
        var directory = proofs ?? "";
        try
        {
            if (proofs is null)
            {
                directory = ProofWorkspace.Brings(library) ? ProofWorkspace.SharedRoot(library, output) : throw new UsageException($"Lean library Selvage not found under '{library}' (--library).");
                if (!directory.StartsWith(Toolchain.Home, StringComparison.Ordinal))
                {
                    Console.Out.WriteLine($"Selvage: the compiled Lean library cannot be kept in '{Toolchain.Home}'; it goes to {directory}, and other projects do not find it there.");
                }

                if (await ProofWorkspace.ProvideAsync(directory, library, toolLock, Console.Out, Toolchain.Lake, ct).ConfigureAwait(false) is { } problem)
                {
                    Console.Error.WriteLine("Error: " + problem);
                    return ExitCodes.TechnicalError;
                }

                Console.Out.WriteLine($"Selvage: the Lean library is ready in {directory}.");
                return 0;
            }

            return await ProofWorkspace.InitAsync(proofs, name, toolLock, library, Console.Out, Toolchain.Home, Toolchain.Lake, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // For example a file where the directory should be, or a directory that cannot be written.
            Console.Error.WriteLine($"Error: {Codes.ToolFailure}: The Lean package '{directory}' cannot be created: {e.Message}");
            return ExitCodes.TechnicalError;
        }
    }
}
