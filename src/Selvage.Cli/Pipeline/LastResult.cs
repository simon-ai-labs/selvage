using Selvage.Cli.Live;

namespace Selvage.Cli.Pipeline;

/// <summary>The result that the last verification left behind, and whether it is still about the files that are there.</summary>
public sealed record LastResult
{
    public required ResultDocument Document { get; init; }

    /// <summary>The verdict, from the results and the receipt. The exit code of a build says less: with <c>selvage.config</c> a build can succeed although a rule is open.</summary>
    public required ResultStatus Status { get; init; }

    /// <summary>Why it is not known to be about the current files; null if it is.</summary>
    public required string? Outdated { get; init; }

    public required IReadOnlyDictionary<string, RuleExplanation> Explanations { get; init; }

    /// <summary>The configuration of the build, if it is known.</summary>
    public required string? Configuration { get; init; }

    private const string ResultFile = "result.json";

    /// <summary>
    /// The result of the last build of a project. The build names its directory in the file for the verification of edits; without that file the newest one counts where a build writes it, or below
    /// <paramref name="output"/>. A result belongs to the projects that its run names, because two projects in one directory have one place for it.
    /// </summary>
    /// <returns>Neither a result nor a problem if there was no verification yet.</returns>
    public static (LastResult? Result, string? Problem) Find(string project, string? output = null)
    {
        try
        {
            var build = LiveProject.Lines(project).Lines;
            var files = output is not null ? Below([output])
                : build is not null ? [Path.Combine(Path.GetDirectoryName(build["compilation"].Single())!, build["profile"].Single(), ResultFile)]
                : Path.Combine(Path.GetDirectoryName(project)!, "obj") is var obj && Directory.Exists(obj) ? Below(Directory.GetDirectories(obj, "selvage*")) : [];
            return (files.Where(File.Exists).Select(f => Read(f, project, build?["required"].FirstOrDefault())).FirstOrDefault(r => r is not null), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, $"The last result cannot be read: {e.Message}");
        }
    }

    /// <summary>The newest first.</summary>
    private static IEnumerable<string> Below(IEnumerable<string> roots)
        => roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, ResultFile, SearchOption.AllDirectories)).OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(f => f, StringComparer.Ordinal);

    /// <returns>Null if the run was about other projects only.</returns>
    private static LastResult? Read(string file, string project, string? required)
    {
        var directory = Path.GetDirectoryName(file)!;
        var document = EvidenceJson.Read<ResultDocument>(File.ReadAllText(file));
        if (document.Schema != ResultDocument.SchemaId)
        {
            throw new JsonException($"it has the schema '{document.Schema}', this version reads {ResultDocument.SchemaId}. Build the project anew.");
        }

        var explained = Path.Combine(directory, ExplainedRun.FileName);
        var run = File.Exists(explained) && EvidenceJson.Read<ExplainedRun>(File.ReadAllText(explained)) is var read && read.Run == document.Run ? read : null;
        if (run?.Projects is { Count: > 0 } named && !named.Any(p => SharedLibrary.IsSamePlace(p, project)))
        {
            return null;
        }

        var receipt = Path.Combine(directory, EvidenceStore.ReceiptFile);
        var status = Verdict(document, File.Exists(receipt) ? File.ReadAllLines(receipt) : []);
        var capture = Path.Combine(Path.GetDirectoryName(directory)!, Path.GetFileNameWithoutExtension(project) + ".compilation.txt");
        var (inputs, problem) = run?.Projects is not { Count: > 0 } ? (null, "it is not known which project was verified")
            : File.Exists(capture) ? CompilationInputs.Read(capture) : (null, "it is not known which files were verified");
        return new LastResult
        {
            Document = document,
            Status = status,
            Outdated = inputs is null ? problem : Difference(document, inputs, Seen(file, capture, status), project, required),
            Explanations = run is not null ? run.Rules.ToDictionary(r => r.Rule, StringComparer.Ordinal) : new Dictionary<string, RuleExplanation>(),
            Configuration = inputs?.Configuration,
        };
    }

    /// <summary>
    /// The time up to which the files are known to the run. The build describes itself before the verifier starts, so a file saved while it runs is younger. A description that is younger than the result
    /// is that of a later build. It counts only with the receipt: such a build gives it back only if the digest of every file was the same (ADR-54), and a build that was stopped leaves none.
    /// </summary>
    private static DateTime Seen(string result, string capture, ResultStatus status)
    {
        var (written, described) = (File.GetLastWriteTimeUtc(result), File.GetLastWriteTimeUtc(capture));
        return described < written || status == ResultStatus.Proven ? described : written;
    }

    /// <summary>Nothing becomes "proven" here that the receipt does not say so about: it is written only by the run that proved exactly this DLL.</summary>
    public static ResultStatus Verdict(ResultDocument document, IReadOnlyCollection<string> receipt)
    {
        if (document.Problems.Count > 0 || document.Results.Count == 0)
        {
            return ResultStatus.Error;
        }

        foreach (var status in new[] { ResultStatus.Error, ResultStatus.Refuted, ResultStatus.Unknown, ResultStatus.Unsupported })
        {
            if (document.Results.Exists(r => r.Status == status))
            {
                return status;
            }
        }

        return document.Released && document.Results.TrueForAll(r => r.Subject is { } s && receipt.Contains($"{r.Run} {document.Profile} {s.AssemblyName} {s.AssemblySha256}", StringComparer.Ordinal)) ? ResultStatus.Proven : ResultStatus.Error;
    }

    /// <summary>
    /// The first sign that something else is there than what was verified. The DLL must have the digest of the result, its PDB the checksums of the source files, and nothing the
    /// compiler read may be younger than the run. A file that was not there yet stands in none of them, so the source files beside the project are looked at as well.
    /// </summary>
    private static string? Difference(ResultDocument document, CompilationInputs inputs, DateTime verified, string project, string? required)
    {
        var projectDirectory = Path.GetDirectoryName(project)!;
        if (!File.Exists(inputs.Output))
        {
            return "the verified DLL is gone";
        }

        var image = File.ReadAllBytes(inputs.Output);
        if (document.Results.Exists(r => r.Subject is { } s && s.AssemblySha256 != Hashing.Sha256Hex(image)))
        {
            return "the DLL is another one than the verified one";
        }

        try
        {
            using var pe = new PEReader(new MemoryStream(image, writable: false));
            if (!pe.TryOpenAssociatedPortablePdb(inputs.Output, p => File.Exists(p) ? new MemoryStream(File.ReadAllBytes(p)) : null, out var provider, out _) || provider is null)
            {
                return "the DLL has no PDB that names its source files";
            }

            using (provider)
            {
                var reader = provider.GetMetadataReader();
                var known = reader.Documents.Select(reader.GetDocument).Select(d => Path.GetFileName(reader.GetString(d.Name).Replace('\\', '/')) + ":" + Convert.ToHexString(reader.GetBlobBytes(d.Hash))).ToHashSet(StringComparer.Ordinal);
                var names = known.Select(k => k[..k.LastIndexOf(':')]).ToHashSet(StringComparer.Ordinal);
                if (inputs.Sources.FirstOrDefault(s => names.Contains(Path.GetFileName(s)) && !known.Contains(Path.GetFileName(s) + ":" + Checksum(s, inputs.Compiler.ChecksumAlgorithm))) is { } changed)
                {
                    return ForecastPlace.Relative(projectDirectory, changed) + " was changed after the verification";
                }
            }
        }
        catch (BadImageFormatException e)
        {
            return $"the DLL or its PDB cannot be read: {e.Message}";
        }

        var beside = Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetRelativePath(projectDirectory, f).Split(Path.DirectorySeparatorChar).All(d => d is not ("obj" or "bin")));
        string[] settings = [inputs.Project, .. ApprovedContracts.Files(required, [project])];
        return inputs.Files.Concat(beside).Concat(settings).FirstOrDefault(f => File.Exists(f) && File.GetLastWriteTimeUtc(f) > verified) is { } younger
            ? ForecastPlace.Relative(projectDirectory, younger) + " is younger than the verification" : null;
    }

    private static string Checksum(string file, Microsoft.CodeAnalysis.Text.SourceHashAlgorithm algorithm)
    {
        var bytes = File.ReadAllBytes(file);
#pragma warning disable CA5350 // The compiler of the project chooses the algorithm; nothing is protected with it here.
        return Convert.ToHexString(algorithm == Microsoft.CodeAnalysis.Text.SourceHashAlgorithm.Sha1 ? SHA1.HashData(bytes) : SHA256.HashData(bytes));
#pragma warning restore CA5350
    }
}
