namespace Selvage.Backend.Lean;

/// <summary>What the second kernel printed about a finished proof, unchanged. Whether it accepted it is decided from this alone.</summary>
/// <param name="Definitions">What the comparison with the challenge said. Null if there is none, or if the kernel already refused the proof.</param>
public sealed record KernelReport(string Name, string Version, string Exporter, int ExitCode, string Output, DefinitionsReport? Definitions = null);

/// <summary>What the comparison of the definitions printed, unchanged.</summary>
public sealed record DefinitionsReport(string Name, int ExitCode, string Output);

/// <summary>A proof that Lean accepted, as the second kernel needs it.</summary>
/// <param name="Rule">The directory of the compiled proof file. For Lean it is the first part of the name of that module, so that several can be read at once.</param>
/// <param name="Shown">The definitions the kernel is to print back, so that its answer names what it checked.</param>
/// <param name="Challenge">What the proof has to show, for a comparison with what it shows (ADR-56): the proof file with <c>sorry</c> in place of the proofs.</param>
public sealed record KernelProof(string Rule, IReadOnlyList<string> Shown, string Challenge);

/// <summary>
/// Has finished proofs checked once more by a kernel that shares no code with Lean's (ADR-11): <c>leanexport</c> writes the theorems
/// with everything they rest on, down to the first definition of Lean itself, as text, and <c>nanoda</c> checks that text from
/// scratch. The same text is then compared with what was to be proven (ADR-56): <c>con-leche</c> accepts the statements, compiled without a proof against the library of this version, only if every
/// definition behind it is the same in both. All of them are part of the pinned Lean and are started from its directory, never from the search path.
/// </summary>
/// <param name="lean">Names the Lean whose directory is meant.</param>
public sealed partial class SecondKernel(LeanRunner lean, TimeSpan timeout, IReadOnlyDictionary<string, string?>? environment = null)
{
    public const string Name = "nanoda";

    /// <summary>The compiled proof file, in the directory of its rule.</summary>
    public const string ProofModule = "hull.olean";

    /// <summary>The proofs as text, and what the kernel is told about them. Both lie next to the first compiled proof file while the kernel runs.</summary>
    public const string ExportFile = "kernel.export";
    public const string ConfigurationFile = "kernel.json";

    /// <summary>What was to be proven and its compiled form, next to each compiled proof file, and all of it as text, next to the first. They lie there as long.</summary>
    public const string ChallengeFile = "challenge.lean";
    public const string ChallengeModule = "challenge.olean";
    public const string ChallengeExport = "challenge.export";
    public const string Comparer = "con-leche";

    [GeneratedRegex(@"^nanoda_bin (\d+\.\d+\.\d+\S*)\s*$", RegexOptions.Multiline)]
    private static partial Regex VersionLine();

    /// <summary>The kernel checks deep terms by recursion; the default of 32 MB is too little for the larger proofs.</summary>
    private const long StackBytes = 1L << 30;

    /// <param name="directory">Holds a directory for each rule, with the compiled proof file in it.</param>
    /// <param name="library">The Lean package with the library of this version. What was to be proven is compiled against it and not against the library of the proofs. Null: nothing is compared.</param>
    public async Task<ToolCall<KernelReport>> CheckAsync(string proofRoot, string directory, IReadOnlyList<KernelProof> proofs, IReadOnlyList<string> axioms, string? library = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proofs);
        var root = Path.GetFullPath(directory);
        string Beside(KernelProof proof, string file) => Path.Combine(root, proof.Rule, file);
        var (export, config, expected) = (Beside(proofs[0], ExportFile), Beside(proofs[0], ConfigurationFile), Beside(proofs[0], ChallengeExport));
        static string Module(KernelProof proof, string file) => proof.Rule + "." + Path.GetFileNameWithoutExtension(file);
        string[] generated = [export, config, expected, .. proofs.SelectMany(p => new[] { Beside(p, ProofModule), $"'{Module(p, ProofModule)}'", Module(p, ProofModule), Beside(p, ChallengeFile), Beside(p, ChallengeModule) })];
        ToolCall<KernelReport> Failed(ProcessResult p, string what) => p.TimedOut
            ? new(ToolOutcome.TimedOut, null, $"Timeout after {p.Elapsed.TotalSeconds:F0} s in {what}; the process tree was terminated.", p)
            : new(p.Outcome, null, "The second kernel could not be run: "
                + (p.Started ? ToolText.Exited(what, p.ExitCode, p.StandardError, generated) : $"{what} was not found: {p.StandardError.Trim()}"), p);

        var asked = await lean.EnvironmentAsync(proofRoot, ct).ConfigureAwait(false);
        if (asked.Value is not { Prefix: { } prefix } package)
        {
            return new ToolCall<KernelReport>(asked.Value is null ? asked.Outcome : ToolOutcome.InvalidReport, null,
                "The second kernel could not be run: " + (asked.Value is null ? asked.Diagnostic : $"{LeanEnvironment.Command} names no directory of the toolchain."), asked.Process);
        }

        // The compiled proof files lie outside the package; everything they import is found where Lean found it.
        Dictionary<string, string?> Search(LeanEnvironment from) => new([.. environment ?? new Dictionary<string, string?>(), .. package.Variables])
        {
            [LeanEnvironment.SearchPathVariable] = from.SearchPath + Path.PathSeparator + root,
        };
        // A place for each process and not for all of them: the statements are compiled side by side.
        async Task<ProcessResult> Run(LeanEnvironment from, string tool, params string[] arguments)
        {
            using var place = lean.Gate is null ? null : await lean.Gate.EnterAsync(ct).ConfigureAwait(false);
            return await ProcessRunner.RunAsync(Path.Combine(prefix, "bin", tool + (OperatingSystem.IsWindows() ? ".exe" : "")), arguments, proofRoot, timeout, Search(from), ct).ConfigureAwait(false);
        }

        var version = await Run(package, "nanoda_bin", "--help").ConfigureAwait(false);
        if (version.Outcome != ToolOutcome.Ok)
        {
            return Failed(version, "nanoda_bin --help");
        }

        string[] shown = [.. proofs.SelectMany(p => p.Shown)];
        try
        {
            var written = await Run(package, "leanexport", [.. proofs.Select(p => Module(p, ProofModule)), "--", .. shown]).ConfigureAwait(false);
            if (written.Outcome != ToolOutcome.Ok)
            {
                return Failed(written, "leanexport");
            }

            await File.WriteAllTextAsync(export, written.StandardOutput, ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(config, Configuration(export, shown, axioms), ct).ConfigureAwait(false);
            var p = await Run(package, "nanoda_bin", config).ConfigureAwait(false);
            if (p.TimedOut || !p.Started)
            {
                return Failed(p, "nanoda_bin");
            }

            DefinitionsReport? definitions = null;
            if (p.ExitCode == 0 && library is not null)
            {
                // From here on nothing of the package of the proofs is on the search path.
                var brought = await lean.EnvironmentAsync(library, ct).ConfigureAwait(false);
                if (brought.Value is not { } own)
                {
                    return new ToolCall<KernelReport>(brought.Outcome, null, "The definitions behind the statement could not be compared: " + brought.Diagnostic, brought.Process);
                }

                var compiled = new ProcessResult[proofs.Count];
                await Parallel.ForAsync(0, proofs.Count, new ParallelOptions { MaxDegreeOfParallelism = lean.Gate?.Places ?? 1, CancellationToken = ct }, async (i, _) =>
                {
                    await File.WriteAllTextAsync(Beside(proofs[i], ChallengeFile), proofs[i].Challenge, ct).ConfigureAwait(false);
                    compiled[i] = await Run(own, "lean", "-o", Beside(proofs[i], ChallengeModule), Beside(proofs[i], ChallengeFile), "--root=" + root).ConfigureAwait(false);
                }).ConfigureAwait(false);
                if (Array.Find(compiled, c => c.Outcome != ToolOutcome.Ok) is { } failed)
                {
                    return Failed(failed with { StandardError = failed.StandardError + failed.StandardOutput }, "lean with the statement alone");
                }

                var stated = await Run(own, "leanexport", [.. proofs.Select(p => Module(p, ChallengeModule)), "--", .. shown]).ConfigureAwait(false);
                if (stated.Outcome != ToolOutcome.Ok)
                {
                    return Failed(stated, "leanexport with the statement alone");
                }

                await File.WriteAllTextAsync(expected, stated.StandardOutput, ct).ConfigureAwait(false);
                var compared = await Run(own, Comparer, "--compare", expected, export).ConfigureAwait(false);
                if (compared.TimedOut || !compared.Started)
                {
                    return Failed(compared, Comparer);
                }

                definitions = new DefinitionsReport(Comparer, compared.ExitCode, compared.ExitCode == 0 ? compared.StandardOutput.Replace(export, ToolText.ProofFile, StringComparison.Ordinal)
                    : ToolText.Quote(string.Join('\n', compared.StandardError.Split('\n').Where(l => !l.StartsWith(Comparer + ": stats:", StringComparison.Ordinal))), generated));
            }

            return new ToolCall<KernelReport>(ToolOutcome.Ok, new KernelReport(Name, VersionLine().Match(version.StandardOutput) is { Success: true } v ? v.Groups[1].Value : "unknown",
                Exporter(written.StandardOutput), p.ExitCode, p.ExitCode == 0 ? p.StandardOutput : ToolText.Quote(p.StandardError, generated), definitions), "", p);
        }
        finally
        {
            // Some ten megabytes for every call, and derived from the proof files. These stay: whoever asked may have to ask again.
            foreach (var file in new[] { export, config, expected }.Concat(proofs.SelectMany(p => new[] { Beside(p, ChallengeFile), Beside(p, ChallengeModule) })))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>An axiom outside the list ends the check, whether the proof uses it or not.</summary>
    private static string Configuration(string export, IReadOnlyList<string> shown, IReadOnlyList<string> axioms) => new JsonObject
    {
        ["export_file_path"] = export,
        ["permitted_axioms"] = new JsonArray([.. axioms.Select(a => (JsonNode)a)]),
        ["unpermitted_axiom_hard_error"] = true,
        ["nat_extension"] = true,
        ["string_extension"] = true,
        ["num_threads"] = ToolRun.Threads(Environment.ProcessorCount),
        ["stack_size_bytes"] = StackBytes,
        ["pp_declars"] = new JsonArray([.. shown.Select(s => (JsonNode)s)]),
        ["pp_to_stdout"] = true,
    }.ToJsonString();

    /// <summary>The first line of the export names the program that wrote it.</summary>
    public static string Exporter(string export)
    {
        try
        {
            return JsonNode.Parse(export.Split('\n', 2)[0]) is JsonObject first && first["meta"] is JsonObject meta && meta["exporter"] is JsonObject exporter
                ? $"{exporter["name"]} {exporter["version"]}" : "unknown";
        }
        catch (System.Text.Json.JsonException)
        {
            return "unknown";
        }
    }
}
