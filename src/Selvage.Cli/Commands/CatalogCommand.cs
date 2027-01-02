namespace Selvage.Cli.Commands;

/// <summary>Writes the required set derived from the source code, for example for a review.</summary>
public static class CatalogCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var projects = a.Paths(OptionNames.Project).Select(Path.GetFullPath).ToList();
        if (projects.Count == 0)
        {
            throw new UsageException("The option --project is missing.");
        }

        var profile = a.Single(OptionNames.Profile) ?? Defaults.Profile;
        var output = a.SinglePath(OptionNames.Out);
        a.RejectUnused();
        var directory = output is null ? null : Path.GetDirectoryName(Path.GetFullPath(output)) ?? throw new UsageException($"--out expects a file: '{output}'.");

        var result = await CodeCatalog.BuildAsync(projects, profile, ct).ConfigureAwait(false);
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine("Error: " + error);
        }

        // Standard output is the catalog itself.
        foreach (var note in result.Notes)
        {
            Console.Error.WriteLine("Selvage: " + note);
        }

        if (result.Catalog is null)
        {
            return ExitCodes.TechnicalError;
        }

        var json = EvidenceJson.Write(result.Catalog);
        if (output is null)
        {
            Console.Out.Write(json);
        }
        else
        {
            Directory.CreateDirectory(directory!);
            await File.WriteAllTextAsync(output, json, ct).ConfigureAwait(false);
        }

        return 0;
    }
}
