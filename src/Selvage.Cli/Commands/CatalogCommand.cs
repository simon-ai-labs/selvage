namespace Selvage.Cli.Commands;

/// <summary>Writes the required set derived from the source code, for example for a review.</summary>
public static class CatalogCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var projects = a.Many(OptionNames.Project).Select(Path.GetFullPath).ToList();
        if (projects.Count == 0)
        {
            throw new ArgumentException("The option --project is missing.");
        }

        var profile = a.Single(OptionNames.Profile) ?? Defaults.Profile;
        var output = a.Single(OptionNames.Out);
        a.RejectUnused();

        var result = await CodeCatalog.BuildAsync(projects, profile).ConfigureAwait(false);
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
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            await File.WriteAllTextAsync(output, json).ConfigureAwait(false);
        }

        return 0;
    }
}
