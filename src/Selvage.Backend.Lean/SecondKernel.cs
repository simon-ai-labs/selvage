namespace Selvage.Backend.Lean;

/// <summary>What the second kernel printed about a finished proof, unchanged. Whether it accepted it is decided from this alone.</summary>
/// <param name="Definitions">What the comparison with the challenge said. Null if there is none, or if the kernel already refused the proof.</param>
public sealed record KernelReport(string Name, string Version, string Exporter, int ExitCode, string Output, DefinitionsReport? Definitions = null);

/// <summary>What the comparison of the definitions printed, unchanged.</summary>
public sealed record DefinitionsReport(string Name, int ExitCode, string Output);

/// <summary>What was to be proven, for a comparison with what was proven (ADR-53).</summary>
/// <param name="Text">The proof file with <c>sorry</c> in place of the proofs.</param>
/// <param name="Library">The Lean package with the library of this version. The text is compiled against it and not against the library of the proof.</param>
public sealed record Challenge(string Text, string Library);

/// <summary>
/// Has a finished proof checked once more by a kernel that shares no code with Lean's (ADR-11): <c>leanexport</c> writes the theorem
/// with everything it rests on, down to the first definition of Lean itself, as text, and <c>nanoda</c> checks that text from
/// scratch. The same text is then compared with what was to be proven (ADR-53): <c>con-leche</c> accepts the statement, compiled without a proof against the library of this version, only if every
/// definition behind it is the same in both. All of them are part of the pinned Lean and are started from its directory, never from the search path.
/// </summary>
/// <param name="lean">Names the Lean whose directory is meant.</param>
public sealed partial class SecondKernel(LeanRunner lean, TimeSpan timeout, IReadOnlyDictionary<string, string?>? environment = null)
{
    public const string Name = "nanoda";

    /// <summary>The proof as text, and what the kernel is told about it. Both lie next to the compiled proof file while the kernel runs.</summary>
    public const string ExportFile = "kernel.export";
    public const string ConfigurationFile = "kernel.json";

    /// <summary>What was to be proven, its compiled form and that as text. They lie there as long.</summary>
    public const string ChallengeFile = "challenge.lean";
    public const string ChallengeModule = "challenge.olean";
    public const string ChallengeExport = "challenge.export";
    public const string Comparer = "con-leche";

    [GeneratedRegex(@"^nanoda_bin (\d+\.\d+\.\d+\S*)\s*$", RegexOptions.Multiline)]
    private static partial Regex VersionLine();

    /// <summary>The kernel checks deep terms by recursion; the default of 32 MB is too little for the larger proofs.</summary>
    private const long StackBytes = 1L << 30;

    /// <param name="module">The compiled proof file (.olean).</param>
    /// <param name="challenge">What the proof has to show. Null: it is not compared.</param>
    /// <param name="shown">The definitions the kernel is to print back, so that its answer names what it checked.</param>
    public async Task<ToolCall<KernelReport>> CheckAsync(string proofRoot, string module, IReadOnlyList<string> shown, IReadOnlyList<string> axioms, Challenge? challenge = null, CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(module))!;
        var export = Path.Combine(directory, ExportFile);
        var config = Path.Combine(directory, ConfigurationFile);
        var (text, compiledText, expected) = (Path.Combine(directory, ChallengeFile), Path.Combine(directory, ChallengeModule), Path.Combine(directory, ChallengeExport));
        // Lean names the module after its file.
        string[] generated = [Path.GetFullPath(module), $"'{Path.GetFileNameWithoutExtension(module)}'", export, config, text, compiledText, expected];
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

        // The compiled proof file lies outside the package; everything it imports is found where Lean found it.
        var search = new Dictionary<string, string?>([.. environment ?? new Dictionary<string, string?>(), .. package.Variables])
        {
            [LeanEnvironment.SearchPathVariable] = package.SearchPath + Path.PathSeparator + directory,
        };
        Task<ProcessResult> Run(string tool, params string[] arguments) => ProcessRunner.RunAsync(tool, arguments, proofRoot, timeout, search, ct);

        using var place = lean.Gate is null ? null : await lean.Gate.EnterAsync(ct).ConfigureAwait(false);
        string Tool(string name) => Path.Combine(prefix, "bin", name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var version = await Run(Tool("nanoda_bin"), "--help").ConfigureAwait(false);
        if (version.Outcome != ToolOutcome.Ok)
        {
            return Failed(version, "nanoda_bin --help");
        }

        try
        {
            var written = await Run(Tool("leanexport"), [Path.GetFileNameWithoutExtension(module), "--", .. shown]).ConfigureAwait(false);
            if (written.Outcome != ToolOutcome.Ok)
            {
                return Failed(written, "leanexport");
            }

            await File.WriteAllTextAsync(export, written.StandardOutput, ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(config, Configuration(export, shown, axioms), ct).ConfigureAwait(false);
            var p = await Run(Tool("nanoda_bin"), config).ConfigureAwait(false);
            if (p.TimedOut || !p.Started)
            {
                return Failed(p, "nanoda_bin");
            }

            DefinitionsReport? definitions = null;
            if (p.ExitCode == 0 && challenge is not null)
            {
                var library = await lean.EnvironmentAsync(challenge.Library, ct).ConfigureAwait(false);
                if (library.Value is null)
                {
                    return new ToolCall<KernelReport>(library.Outcome, null, "The definitions behind the statement could not be compared: " + library.Diagnostic, library.Process);
                }

                // From here on nothing of the package of the proof is on the search path.
                search[LeanEnvironment.SearchPathVariable] = library.Value.SearchPath + Path.PathSeparator + directory;
                await File.WriteAllTextAsync(text, challenge.Text, ct).ConfigureAwait(false);
                var compiled = await Run(Tool("lean"), "-o", compiledText, text, "--root=" + directory).ConfigureAwait(false);
                if (compiled.Outcome != ToolOutcome.Ok)
                {
                    return Failed(compiled with { StandardError = compiled.StandardError + compiled.StandardOutput }, "lean with the statement alone");
                }

                var stated = await Run(Tool("leanexport"), [Path.GetFileNameWithoutExtension(ChallengeModule), "--", .. shown]).ConfigureAwait(false);
                if (stated.Outcome != ToolOutcome.Ok)
                {
                    return Failed(stated, "leanexport with the statement alone");
                }

                await File.WriteAllTextAsync(expected, stated.StandardOutput, ct).ConfigureAwait(false);
                var compared = await Run(Tool(Comparer), "--compare", expected, export).ConfigureAwait(false);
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
            // Some ten megabytes for every rule, and derived from the proof file.
            File.Delete(export);
            File.Delete(config);
            File.Delete(module);
            File.Delete(text);
            File.Delete(compiledText);
            File.Delete(expected);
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
