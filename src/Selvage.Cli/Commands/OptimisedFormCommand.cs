namespace Selvage.Cli.Commands;

/// <summary>
/// Writes the response file with which a build compiles its optimised form (<see cref="OptimisedForm"/>). The build starts it itself, so failures are written as build errors.
/// </summary>
public static class OptimisedFormCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var compilation = a.RequiredPath(OptionNames.Compilation);
        var target = a.RequiredPath(OptionNames.Out);
        a.RejectUnused();

        var (inputs, problem) = CompilationInputs.Read(compilation);
        IReadOnlyList<string> lines = [];
        if (inputs is not null)
        {
            (lines, problem) = OptimisedForm.ResponseFile(inputs.Arguments);
        }

        if (problem is not null)
        {
            Console.Out.WriteLine($"Selvage: error {Codes.CatalogInvalid}: {problem.ReplaceLineEndings(" ")}");
            return ExitCodes.TechnicalError;
        }

        await RunFiles.WriteLinesAsync(target, lines, ct).ConfigureAwait(false);
        BuildDirectories.Clean(Path.GetDirectoryName(target)!);
        return 0;
    }
}
