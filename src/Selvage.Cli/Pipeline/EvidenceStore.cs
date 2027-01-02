namespace Selvage.Cli.Pipeline;

/// <summary>The directory of the evidence: who may write to it, and what an earlier run left there.</summary>
public static class EvidenceStore
{
    /// <summary>Written by a run after which every rule is proven, with the evidence of this run: run, profile, and per assembly name and digest. The build target demands it, and so does a delivery.</summary>
    public const string ReceiptFile = "verified.txt";

    /// <summary>Held open by the run that writes to the directory.</summary>
    private const string LockFile = ".lock";

    /// <summary>Next to the directories of the rules: what the second kernel and the comparison of the definitions printed, each text in a file named after its digest. Rules that were checked together name the same one.</summary>
    public const string AnswerDirectory = "kernel";

    /// <summary>Stands in the receipt behind the run and before the digest of a file with approved rules that the run compared.</summary>
    public const string ApprovedMark = "approved";

    public static string ProfileDirectory(VerifyOptions o) => Path.Combine(o.OutDir, o.Profile);

    internal static Task<FileStream> EnterAsync(VerifyOptions o, CancellationToken ct)
    {
        RunFiles.CreateDirectory(o.OutDir);
        return RunFiles.UseAsync(Path.Join(o.OutDir, LockFile), file => DirectoryLock.EnterAsync(file, "Selvage: another run writes its evidence to the same directory; waiting for it ...", o.Out, ct));
    }

    /// <summary>The files in which a decision is reported, and how long it took. The receipt is not one of them: it permits a delivery.</summary>
    internal static readonly string[] Reported = [Timings.FileName, "result.json", "report.md", "report.sarif", ExplainedRun.FileName];

    /// <summary>A run that ends early must not leave the decision of an earlier run behind.</summary>
    internal static void DeleteDecision(VerifyOptions o) => DeleteOutput(o, [.. Reported, ReceiptFile]);

    internal static void DeleteOutput(VerifyOptions o, params string[] names)
    {
        if (Directory.Exists(ProfileDirectory(o)))
        {
            foreach (var name in names)
            {
                RunFiles.Delete(Path.Join(ProfileDirectory(o), name));
            }
        }
    }

    /// <summary>Clears away evidence of rules that no longer exist in the source code (renamed, removed).</summary>
    public static void DeleteStale(string directory, IEnumerable<string> rules)
    {
        var current = rules.ToHashSet(StringComparer.Ordinal);
        foreach (var stale in JobFile.Directories(directory).Where(d => !current.Contains(Path.GetFileName(d))))
        {
            JobFile.Delete(stale);
        }
    }

    /// <summary>Writes an answer unchanged.</summary>
    /// <returns>Its digest, which is the name of the file.</returns>
    internal static async Task<string> WriteAnswerAsync(string directory, string answer, CancellationToken ct)
    {
        var digest = Hashing.Sha256Hex(answer);
        await RunFiles.WriteAsync(AnswerFile(directory, digest), answer, ct).ConfigureAwait(false);
        return digest;
    }

    /// <summary>The answers of earlier runs. Only a run that replaces the evidence of every rule may take them away.</summary>
    internal static void DeleteAnswers(string directory)
    {
        var answers = Path.Join(directory, AnswerDirectory);
        foreach (var file in Directory.Exists(answers) ? RunFiles.Use(answers, from => Directory.GetFiles(from, "*.txt")) : [])
        {
            RunFiles.Delete(file);
        }
    }

    private static string AnswerFile(string directory, string digest) => Path.Join(RunFiles.CreateDirectory(Path.Join(directory, AnswerDirectory)), digest + ".txt");

    internal static async Task WriteAsync(string jobDirectory, JobEvidence evidence, CancellationToken ct)
    {
        await RunFiles.WriteAsync(Path.Combine(jobDirectory, JobFile.Evidence), EvidenceJson.Write(evidence), ct).ConfigureAwait(false);
        if (evidence.Subject is not null)
        {
            await RunFiles.WriteAsync(Path.Combine(jobDirectory, JobFile.Subject), EvidenceJson.Write(evidence.Subject), ct).ConfigureAwait(false);
        }
    }

    /// <summary>How long each of these rules took in an earlier run. Evidence that is missing or cannot be read says nothing.</summary>
    public static async Task<IReadOnlyDictionary<string, long>> DurationsAsync(string directory, IEnumerable<string> rules, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var known = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            var file = Path.Combine(directory, rule, JobFile.Evidence);
            try
            {
                if (File.Exists(file))
                {
                    // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the directory of a rule, whose id the catalog has checked
                    known[rule] = EvidenceJson.Read<JobEvidence>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)).DurationMs;
                }
            }
            catch (Exception e) when (e.IsFileFailure || e is JsonException)
            {
                // The order is no decision. Whatever is wrong with the file, the run replaces it.
            }
        }

        return known;
    }

    /// <summary>All evidence in the profile directory, and what is wrong with the rest.</summary>
    /// <param name="outDir">The directory the places in the result are relative to.</param>
    public static async Task<(List<EvidenceBundle> Bundles, List<string> Problems)> ReadAsync(string outDir, string directory, CancellationToken ct)
    {
        var bundles = new List<EvidenceBundle>();
        var problems = new List<string>();
        var answers = new Dictionary<string, string?>(StringComparer.Ordinal);
        async Task<string?> AnswerAsync(string? digest)
        {
            // The name comes from the evidence, so nothing but a digest becomes a path.
            if (digest is not { Length: 64 } || !digest.All(char.IsAsciiHexDigitLower))
            {
                return null;
            }

            if (!answers.TryGetValue(digest, out var answer))
            {
                var file = Path.Join(directory, AnswerDirectory, digest + ".txt");
                answers[digest] = answer = File.Exists(file) ? await File.ReadAllTextAsync(file, ct).ConfigureAwait(false) : null;
            }

            return answer;
        }

        foreach (var jobDirectory in Directory.Exists(directory) ? RunFiles.Use(directory, from => Directory.GetDirectories(from).Order(StringComparer.Ordinal)) : Enumerable.Empty<string>())
        {
            var file = Path.Combine(jobDirectory, JobFile.Evidence);
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                var evidence = EvidenceJson.Read<JobEvidence>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
                string? raw = null;
                if (evidence.RawReport is { } name && name == Path.GetFileName(name) && File.Exists(Path.Combine(jobDirectory, name)))
                {
                    raw = await File.ReadAllTextAsync(Path.Combine(jobDirectory, name), ct).ConfigureAwait(false);
                }

                bundles.Add(new EvidenceBundle(evidence, raw, Path.GetRelativePath(outDir, jobDirectory).Replace('\\', '/'))
                {
                    KernelAnswer = await AnswerAsync(evidence.SecondKernel?.AnswerSha256).ConfigureAwait(false),
                    DefinitionsAnswer = await AnswerAsync(evidence.Definitions?.AnswerSha256).ConfigureAwait(false),
                });
            }
            catch (Exception e) when (e.IsFileFailure)
            {
                problems.Add($"{Codes.ReportInvalid}: {Path.GetFileName(jobDirectory)}/{JobFile.Evidence} or what it names cannot be read: {e.Message}");
            }
            catch (JsonException e)
            {
                problems.Add($"{Codes.ReportInvalid}: {Path.GetFileName(jobDirectory)}/{JobFile.Evidence} is invalid: {e.Message}");
            }
        }

        return (bundles, problems);
    }
}
