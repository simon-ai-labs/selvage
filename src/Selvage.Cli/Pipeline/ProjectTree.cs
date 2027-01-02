using System.IO.Enumeration;
using Selvage.Cli.Live;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// What lies below a directory. There are two questions: which projects somebody can mean, which may leave out a lot, and which C# files a build may take that the last one did not see,
/// which has to leave out exactly what the SDK leaves out (Microsoft.NET.Sdk.DefaultItems.targets).
/// </summary>
public static class ProjectTree
{
    private const int MostLinks = 40;
    private static readonly string[] NoProjects = ["bin", "obj", "node_modules"];

    /// <summary>The projects somebody can mean, each once. Links, output, packages and directories with a dot in front are not entered.</summary>
    public static IEnumerable<string> Projects(string root)
        => new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true })
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && e.FileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref FileSystemEntry e) => !e.Attributes.HasFlag(FileAttributes.ReparsePoint) && !e.FileName.StartsWith('.') && !NoProjects.Contains(e.FileName.ToString(), StringComparer.OrdinalIgnoreCase),
        }.Order(StringComparer.Ordinal);

    /// <summary>
    /// The C# files that the SDK compiles if the project names none itself, each once. A link is followed where the walk does not get to its target anyway, and never to a directory that contains
    /// the project: MSBuild lists nothing behind such a one either.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">A directory cannot be read: then it is not known what is there.</exception>
    public static IEnumerable<string> Sources(string directory, CancellationToken ct)
    {
        directory = Path.GetFullPath(directory);
        var home = Real(directory);
        var seen = new HashSet<string>(LiveProject.Paths);
        var links = new Queue<string>();
        foreach (var file in Walk(directory, home))
        {
            yield return file;
        }

        // After everything that has a path without a link: that is the one the compiler inputs name.
        while (links.TryDequeue(out var link))
        {
            var target = Real(link);
            if (!IsBelow(target, home))
            {
                foreach (var file in Walk(link, target))
                {
                    yield return file;
                }
            }
        }

        IEnumerable<string> Walk(string from, string real)
        {
            var open = new Stack<(string Path, string Real)>([(from, real)]);
            while (open.TryPop(out var at))
            {
                if (!seen.Add(at.Real))
                {
                    continue;
                }

                // Unlike the defaults of .NET: a hidden file is compiled, and a directory that cannot be read is no empty one.
                foreach (var (path, isDirectory, isLink) in new FileSystemEnumerable<(string, bool, bool)>(at.Path, (ref FileSystemEntry e) => (e.ToFullPath(), e.IsDirectory, e.Attributes.HasFlag(FileAttributes.ReparsePoint)),
                    new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(path);
                    if (!isDirectory)
                    {
                        if (IsCSharp(name))
                        {
                            yield return path;
                        }
                    }
                    else if (IsEntered(name, LiveProject.Paths.Equals(at.Path, directory)))
                    {
                        // Files On-Demand marks a directory on Windows in the same way, and that is no link.
                        if (isLink && new DirectoryInfo(path).LinkTarget is not null)
                        {
                            links.Enqueue(path);
                        }
                        else
                        {
                            open.Push((path, Path.Combine(at.Real, name)));
                        }
                    }
                }
            }
        }
    }

    /// <summary>The same rule for one path, for a text in an editor that is on no disk yet.</summary>
    public static bool IsSource(string directory, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var inside = Path.GetRelativePath(directory, path);
        return IsCSharp(path) && !Path.IsPathRooted(inside) && !inside.Split('/', '\\').SkipLast(1).Where((p, i) => !IsEntered(p, i == 0)).Any();
    }

    private static bool IsCSharp(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private static bool IsEntered(string name, bool inTheProject) => !name.StartsWith('.') && !(inTheProject && (LiveProject.Paths.Equals(name, "bin") || LiveProject.Paths.Equals(name, "obj")));

    /// <summary>Whether the second directory is the first one or lies in it.</summary>
    private static bool IsBelow(string directory, string other)
        => Path.GetRelativePath(directory, other) is var inside && !Path.IsPathRooted(inside) && inside.Split(Path.DirectorySeparatorChar)[0] != "..";

    /// <summary>The path with every link in it followed, at most 40. The runtime follows a link only at the end of a path, so each part is followed by itself. What is not there has no link.</summary>
    /// <exception cref="IOException">The links lead in a circle.</exception>
    public static string Real(string path)
    {
        var (full, followed) = (Path.GetFullPath(path), 0);
        return Follow(Path.GetPathRoot(full)!, full);

        string Follow(string real, string rest)
        {
            if (Path.IsPathRooted(rest))
            {
                real = Path.GetPathRoot(rest)!;
                rest = rest[real.Length..];
            }

            foreach (var part in rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                if (part is "." or "..")
                {
                    real = part == "." ? real : Path.GetDirectoryName(real) ?? real;
                    continue;
                }

                var next = Path.Combine(real, part);
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                if (info.LinkTarget is not { } target)
                {
                    real = next;
                }
                else if (++followed > MostLinks)
                {
                    throw new IOException($"The links in '{path}' lead in a circle.");
                }
                else
                {
                    real = Follow(real, target);
                }
            }

            return real;
        }
    }
}
