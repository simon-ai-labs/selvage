namespace Selvage.Cli.Live;

/// <summary>
/// What the last build of a project left for the verification of edits (<c>obj/selvage.live.txt</c>, written by Selvage.Build.targets). The service reads it and never runs
/// MSBuild, a source generator or an analyzer itself: whatever these would change needs a build.
/// </summary>
public sealed record LiveProject
{
    /// <summary>
    /// How paths are compared. An editor on Windows can write a drive or a directory in another case than the build did. A buffer that was not found for this reason would be read from the
    /// disk, and the verdict would be about another text than the one on the screen.
    /// </summary>
    public static StringComparer Paths { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private const string Header = "selvage.live/1";

    public required string Path { get; init; }
    public required string Compilation { get; init; }
    public required string Lock { get; init; }
    /// <summary>The Lean package of the project, or null for the library of this machine (ADR-55).</summary>
    public string? Proofs { get; init; }
    public required string Profile { get; init; }

    /// <summary>The committed proofs, or null if the build does not reuse any.</summary>
    public string? Known { get; init; }

    /// <summary>The files that decide what the build compiles, with the digest each had then.</summary>
    public required IReadOnlyList<(string Path, string Sha256)> Inputs { get; init; }

    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    public static string FileOf(string project) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(project))!, "obj", System.IO.Path.GetFileNameWithoutExtension(project) + ".selvage.live.txt");

    /// <summary>The lines <c>key=value</c> of the file, whatever the project is: where the last build left its result stands there for every one. Each key of <c>once</c> is there.</summary>
    internal static (ILookup<string, string>? Lines, string? Problem) Lines(string project)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(FileOf(project));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, "The project has not been built with Selvage yet. Build it once.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }

        var pairs = lines.Skip(1).Where(l => l.Length > 0).Select(l => l.Split('=', 2)).ToList();
        var values = pairs.Where(p => p.Length == 2).ToLookup(p => p[0], p => p[1], StringComparer.Ordinal);
        string[] once = ["project", "compilation", "lock", "profile"];
        if (lines.FirstOrDefault() != Header || pairs.Exists(p => p.Length != 2) || once.Any(k => values[k].Count() != 1)
            || values["input"].Any(i => !i.Contains('|', StringComparison.Ordinal))
            || !string.Equals(System.IO.Path.GetFullPath(values["project"].First()), System.IO.Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase))
        {
            return (null, "What the last build left for the editor comes from another version of Selvage or from another project. Build the project again.");
        }

        return (values, null);
    }

    /// <summary>Reads the file for a project.</summary>
    public static (LiveProject? Project, string? Problem) Read(string project)
    {
        var (values, problem) = Lines(project);
        if (values is null)
        {
            return (null, problem);
        }

        if (values["contracts"].Any())
        {
            return (null, "The project takes rules of other projects (SelvageProject). They are verified in the build only.");
        }

        string One(string key) => System.IO.Path.GetFullPath(values[key].Single());
        return (new LiveProject
        {
            Path = System.IO.Path.GetFullPath(project), Compilation = One("compilation"), Lock = One("lock"), Proofs = values["proofs"].Select(System.IO.Path.GetFullPath).FirstOrDefault(), Profile = values["profile"].Single(),
            Known = values["known"].Select(System.IO.Path.GetFullPath).FirstOrDefault(),
            Inputs = [.. values["input"].Select(i => i.Split('|', 2)).Select(i => (i[1], i[0].ToLowerInvariant()))],
        }, null);
    }

    /// <summary>What was changed since the build so that nobody knows without another one what is compiled; null if nothing was.</summary>
    public string? Outdated()
    {
        foreach (var (file, digest) in Inputs)
        {
            try
            {
                if (Hashing.Sha256File(file) != digest)
                {
                    return $"'{file}' was changed after the last build. Build the project again.";
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"'{file}' cannot be read: {e.Message} Build the project again.";
            }
        }

        return null;
    }
}
