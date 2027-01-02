namespace Selvage.Cli.Mcp;

/// <summary>The directory below which the server takes projects. It prevents mistakes; it is no sandbox.</summary>
public sealed class ProjectRoot(string directory)
{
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

        var found = ProjectTree.Projects(Directory).Take(21).ToList();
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
        var relative = Path.GetRelativePath(ProjectTree.Real(Directory), ProjectTree.Real(path));
        return !Path.IsPathRooted(relative) && relative.Split(Path.DirectorySeparatorChar)[0] is not (".." or ".");
    }

    private string Relative(string path) => Path.GetRelativePath(Directory, path).Replace('\\', '/');
}
