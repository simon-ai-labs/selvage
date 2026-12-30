namespace Selvage.Cli.Mcp;

/// <summary>The directory below which the server takes projects. It prevents mistakes; it is no sandbox.</summary>
public sealed class ProjectRoot(string directory)
{
    private static readonly string[] Skipped = ["bin", "obj", "node_modules"];

    public string Directory { get; } = Path.GetFullPath(directory);

    /// <summary>The path of the project an assistant named, or of the only one there is.</summary>
    /// <exception cref="UsageException">It is outside, or it is not clear which one is meant.</exception>
    public string Project(string? named)
    {
        if (named is not null)
        {
            if (Arguments.IsBlank(named) || named.Contains('\0', StringComparison.Ordinal))
            {
                throw new UsageException("project expects a path.");
            }

            var path = Path.GetFullPath(Path.Combine(Directory, named));
            return Contains(path) ? path : throw new UsageException($"The project '{named}' is not below the root of the server. The root is set with selvage mcp --root.");
        }

        var found = Projects().Take(21).ToList();
        return found.Count switch
        {
            1 => found[0],
            0 => throw new UsageException("There is no .csproj below the root of the server."),
            _ => throw new UsageException($"There are several projects. Name one: {string.Join(", ", found.Take(20).Select(Relative))}{(found.Count > 20 ? ", ..." : "")}."),
        };
    }

    /// <summary>Whether the path is below the root, after every link in both is followed.</summary>
    public bool Contains(string path)
    {
        var relative = Path.GetRelativePath(Real(Directory), Real(Path.GetFullPath(path)));
        return !Path.IsPathRooted(relative) && relative.Split(Path.DirectorySeparatorChar)[0] is not (".." or ".");
    }

    private string Relative(string path) => Path.GetRelativePath(Directory, path).Replace('\\', '/');

    private IEnumerable<string> Projects()
        => new System.IO.Enumeration.FileSystemEnumerable<string>(Directory, (ref System.IO.Enumeration.FileSystemEntry e) => e.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true })
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && e.FileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.Attributes.HasFlag(FileAttributes.ReparsePoint) && !e.FileName.StartsWith('.') && !Skipped.Contains(e.FileName.ToString(), StringComparer.OrdinalIgnoreCase),
        }.Order(StringComparer.Ordinal);

    /// <summary>The runtime follows a link only at the end of a path, so each part is followed by itself. What is not there has no link.</summary>
    private static string Real(string path)
    {
        var real = Path.GetPathRoot(path)!;
        foreach (var part in path[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(real, part);
            FileSystemInfo info = System.IO.Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            real = info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target ? Real(target.FullName) : next;
        }

        return real;
    }
}
