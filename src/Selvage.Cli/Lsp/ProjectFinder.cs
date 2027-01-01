using Selvage.Cli.Live;

namespace Selvage.Cli.Lsp;

/// <summary>
/// Which projects compile a document. Only a project that was built with Selvage is known here, because only the build knows its files: a linked file belongs to each of its
/// projects, wherever it lies.
/// </summary>
/// <param name="roots">The directories the editor has opened.</param>
public sealed class ProjectFinder(IReadOnlyList<string> roots)
{
    private const string Pattern = "*.selvage.live.txt";
    private static readonly string[] Skipped = ["bin", "node_modules"];
    private readonly Dictionary<string, (DateTime Written, IReadOnlySet<string> Sources)> _sources = new(LiveProject.Paths);
    private List<string>? _known;

    private IReadOnlyList<string> Roots { get; } = roots;

    /// <summary>Looks for built projects again the next time.</summary>
    public void Forget() => _known = null;

    /// <summary>How many files of built projects were read so far.</summary>
    public long Reads { get; private set; }

    /// <summary>One look at the projects. It reads the file of each of them at most once, however many documents it is asked about, so it is made anew for each message.</summary>
    public Look Now() => new(this);

    public sealed class Look
    {
        private readonly ProjectFinder _finder;
        private readonly Dictionary<string, IReadOnlySet<string>> _sources = new(LiveProject.Paths);
        private readonly Dictionary<string, IReadOnlyList<string>> _answers = new(LiveProject.Paths);

        internal Look(ProjectFinder finder) => _finder = finder;

        /// <summary>The project files that compile this document, in the order of their paths.</summary>
        public IReadOnlyList<string> Of(string document) => _answers.TryGetValue(document, out var known) ? known : _answers[document] = Ask(document);

        private List<string> Ask(string document)
        {
            _finder._known ??= [.. _finder.Roots.SelectMany(Search).Distinct(LiveProject.Paths)];
            var above = new List<string>();
            for (var directory = Path.GetDirectoryName(document); directory is not null; directory = Path.GetDirectoryName(directory))
            {
                above.AddRange(Built(directory));
            }

            // A new file is compiled by the project of its directory, as long as nothing says otherwise. The service asks for a build then.
            var candidates = _finder._known.Union(above, LiveProject.Paths).ToList();
            var naming = candidates.Where(p => SourcesOf(p).Contains(document)).Order(StringComparer.Ordinal).ToList();
            return naming.Count > 0 ? naming : [.. above.Take(1)];
        }

        private IReadOnlySet<string> SourcesOf(string project) => _sources.TryGetValue(project, out var known) ? known : _sources[project] = _finder.SourcesOf(project);
    }

    private static List<string> Built(string directory)
    {
        var obj = Path.Combine(directory, "obj");
        try
        {
            return !Directory.Exists(obj) ? [] : [.. Directory.EnumerateFiles(obj, Pattern).Select(f => Path.Combine(directory, Path.GetFileName(f)[..^(Pattern.Length - 1)] + ".csproj")).Where(File.Exists)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> Search(string directory)
    {
        List<string> inside;
        try
        {
            inside = [.. new DirectoryInfo(directory).EnumerateDirectories()
                .Where(d => !d.Name.StartsWith('.') && !Skipped.Contains(d.Name, StringComparer.OrdinalIgnoreCase) && d.Name != "obj" && d.LinkTarget is null).Select(d => d.FullName)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return Built(directory).Concat(inside.SelectMany(Search));
    }

    private IReadOnlySet<string> SourcesOf(string project)
    {
        Reads++;
        if (LiveProject.Read(project).Project is not { } live)
        {
            return new HashSet<string>();
        }

        var written = File.GetLastWriteTimeUtc(live.Compilation);
        if (!_sources.TryGetValue(project, out var known) || known.Written != written)
        {
            if (CompilationInputs.Read(live.Compilation).Inputs is not { } inputs)
            {
                // Another program can hold the file for a moment. The next question reads it again.
                return known.Sources ?? new HashSet<string>();
            }

            _sources[project] = known = (written, inputs.Sources.ToHashSet(LiveProject.Paths));
        }

        return known.Sources;
    }
}
