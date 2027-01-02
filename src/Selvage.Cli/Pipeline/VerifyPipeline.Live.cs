namespace Selvage.Cli.Pipeline;

/// <summary>The tools of the verification of edits, resolved and checked once for a state of the proof directory (<see cref="VerifyPipeline.PrepareAsync"/>).</summary>
/// <param name="Lock">The toolchain lock.</param>
/// <param name="LockDigest">Its digest.</param>
/// <param name="ProofTree">The digest of the proof directory they were checked with. With another one they are prepared anew.</param>
/// <param name="Lean">The Lean toolchain that answered.</param>
/// <param name="Fast">Lean with prepared imports, for what the editor shows.</param>
/// <param name="Ordinary">Lean as every build calls it, for what a build may rely on.</param>
/// <param name="Context">What a stored proof is bound to.</param>
public sealed record LiveTools(ToolchainLock Lock, string LockDigest, string ProofTree, string Lean, LeanRunner Fast, LeanRunner Ordinary, ProofContext Context)
{
    /// <summary>What the search saw for proofs that selvage.proofs.json names, by the digest of the proof file.</summary>
    public ConcurrentDictionary<string, Observations> Seen { get; } = new(StringComparer.Ordinal);
}

/// <summary>What the verification of a snapshot found.</summary>
/// <param name="Result">The decision of the release evaluator, or null if the snapshot could not be judged.</param>
/// <param name="Rules">Every rule with its place and what is said about it.</param>
/// <param name="Problems">Why nothing, or not everything, could be judged.</param>
/// <param name="PrepareAsync">Has every proof of this run accepted by the ordinary call of Lean and stores it for the next build. Those of selvage.proofs.json are proven here once, so that they are complete. Gives the number of proofs that are stored now.</param>
public sealed record LiveVerdict(ResultDocument? Result, IReadOnlyList<LiveRule> Rules, IReadOnlyList<string> Problems, Func<CancellationToken, Task<int>> PrepareAsync);

/// <summary>A rule of a snapshot.</summary>
/// <param name="Method">The name for people.</param>
/// <param name="Declared">Where the method is.</param>
/// <param name="Status">The status of the release decision.</param>
/// <param name="Kept">Lean had accepted this proof before.</param>
/// <param name="Messages">What is said about it.</param>
public sealed record LiveRule(string Method, SourcePlace Declared, ResultStatus Status, bool Kept, IReadOnlyList<RuleMessage> Messages);

public static partial class VerifyPipeline
{
    /// <summary>The proofs of this user, if this run may use them. Without them every proof is made anew, so a store that cannot be opened is a warning.</summary>
    private static ProofStore? OpenStore(RunContext run)
    {
        var (o, inputs) = (run.Options, run.Inputs);
        if (!MayUseStore(o, inputs) || run.Lean is { Tool: null })
        {
            return null;
        }

        var root = ProofWorkspace.Brings(o.Library) ? o.Library : o.ProofRoot;
        if (!Directory.Exists(root))
        {
            // Every proof was kept, so no directory of proofs was needed.
            return null;
        }

        var (context, problem) = ProofContext.Of(o, inputs.Lock, inputs.LockDigest);
        var store = context is null ? null : Open(context, inputs.Lock, out problem);
        if (store is null)
        {
            WriteStoreWarning(o, $"The local proof store cannot be used. {problem}");
        }

        return store;
    }

    private static ProofStore? Open(ProofContext context, ToolchainLock toolLock, out string? problem)
    {
        (var store, problem) = ProofStore.Open(Toolchain.Home, context, toolLock.AllowedAxioms);
        return store;
    }

    /// <summary>The proof has to be about the optimised form of every DLL of the run: what is delivered never rests on the store.</summary>
    internal static bool MayUseStore(VerifyOptions o, Inputs inputs)
        => o.LocalProofs && !o.SecondKernel && inputs.Catalog.Rules.All(r => inputs.OptimisedForms.Contains(r.Target.Assembly));

    /// <summary>The stored proof of exactly this file. An entry that is refused is deleted and named once, and Lean checks the proof as if there were none.</summary>
    internal static StoredProof? Stored(RunContext run, ProofStore store, ExpectedProof expected)
    {
        var (outcome, entry, problem) = store.Find(expected);
        if (outcome is StoreOutcome.Rejected or StoreOutcome.Unavailable)
        {
            run.Refused.Add(problem!);
        }

        return entry;
    }

    private static void WriteStoreWarning(VerifyOptions o, string text) => o.Out.WriteLine($"Selvage: warning {Codes.StoreUnusable}: {text.ReplaceLineEndings(" ")}");

    /// <summary>
    /// Resolves and checks what every verification of an edit needs: the lock, the library with its lakefile, the pinned Lean and the compiled library. Nothing is installed.
    /// The environment of this process stays as it is, because it works for projects with different tools.
    /// </summary>
    /// <param name="o">Lock, proof directory, Lake and time budget are used.</param>
    /// <param name="directory">A directory of this process alone.</param>
    /// <param name="gate">Where every Lean process of the service waits for its place.</param>
    public static async Task<(LiveTools? Tools, string? Problem)> PrepareAsync(VerifyOptions o, string directory, LeanGate gate, CancellationToken ct)
    {
        var read = await ToolchainLockFile.ReadAsync(o.LockPath, ct).ConfigureAwait(false);
        if ((read.Lock is null ? read.Message : InputLoader.LockProblem(read.Lock)) is { } unusable)
        {
            return (null, $"{Codes.ToolchainMismatch}: {unusable}");
        }

        if (!Directory.Exists(o.ProofRoot))
        {
            return (null, $"{Codes.ToolFailure}: The proof directory '{o.ProofRoot}' was not found. Build the project once.");
        }

        var toolLock = read.Lock!;
        var (before, problems) = InputLoader.ReadLibrary(o, needsProofs: true, provided: true);
        if (problems.Count > 0)
        {
            return (null, problems[0]);
        }

        var lean = Toolchain.FindLean(toolLock.LeanToolchain);
        var environment = lean is not null
            ? new Dictionary<string, string?> { [EnvironmentVariables.Path] = Path.Combine(lean, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable(EnvironmentVariables.Path) }
            : null;
        var lake = lean is not null && o.Lake == Tools.Lake ? Path.Combine(lean, "bin", OperatingSystem.IsWindows() ? "lake.exe" : "lake") : o.Lake;
        var ordinary = new LeanRunner(lake, o.Timeout, environment, gate);
        var version = await ordinary.ToolchainAsync(o.ProofRoot, ct).ConfigureAwait(false);
        if (version.Value != toolLock.LeanToolchain)
        {
            return (null, version.Value is null ? $"{(version.Outcome == ToolOutcome.NotFound ? Codes.MissingComponent : Codes.ToolFailure)}: {version.Diagnostic}"
                : $"{Codes.ToolchainMismatch}: The proof directory uses {version.Value}, the toolchain lock pins {toolLock.LeanToolchain}.");
        }

        if (o.Shares)
        {
            if ((SharedLibraryProblem(o) ?? await LoadsElsewhereAsync(ordinary, o.ProofRoot, ct).ConfigureAwait(false)) is { } wrong)
            {
                return (null, $"{Codes.ToolFailure}: {wrong}");
            }
        }
        else if (await ordinary.BuildLibraryAsync(o.ProofRoot, ct).ConfigureAwait(false) is { Value: not true } library)
        {
            return (null, $"{Codes.ToolFailure}: {library.Diagnostic}");
        }

        // As in a build: what was compared and compiled is one library only if nothing changed in between.
        var ((tree, sources), unreadable) = ProofDirectory.AskProofs(o.ProofRoot, root => (ProofDirectory.ProofTreeDigest(root), ProofDirectory.LibrarySources(root)));
        if (sources != before)
        {
            return (null, $"{Codes.ToolFailure}: {unreadable ?? ChangedMeanwhile(o)}");
        }

        var (context, unknown) = ProofContext.Of(o, toolLock, read.Digest);
        if (context is null)
        {
            return (null, $"{Codes.ToolFailure}: {unknown}");
        }

        // Without it Lean imports the modules itself, as in a build. That is slower and says the same.
        var prepared = (await ordinary.EnvironmentAsync(o.ProofRoot, ct).ConfigureAwait(false)).Value is { } known ? new PreparedLean(known, environment, directory) : null;
        return (new LiveTools(toolLock, read.Digest, tree!, version.Value, new LeanRunner(lake, o.Timeout, environment, gate, prepared), ordinary, context), null);
    }

    /// <summary>What is wrong with the compiled library of this machine (ADR-55). An edit never compiles it.</summary>
    private static string? SharedLibraryProblem(VerifyOptions o)
        => SharedLibrary.Difference(o.ProofRoot, o.Library) is { } file ? $"'{file}' in the compiled Lean library {o.ProofRoot} is not the file that belongs there. 'selvage init' compiles it again." : null;

    /// <summary>Whether tools that were checked before are still those of the lock and the proof directory. Every other state is checked anew.</summary>
    public static bool StillFit(LiveTools tools, VerifyOptions o)
    {
        try
        {
            return ToolchainLockFile.DigestOf(File.ReadAllText(o.LockPath)) == tools.LockDigest && ProofDirectory.ProofTreeDigest(o.ProofRoot) == tools.ProofTree;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Half of the workers of a build, rounded up: the editor and the build beside it go on.</summary>
    private static int LiveWorkers() => (Toolchain.Workers() + 1) / 2;

    /// <summary>
    /// Verifies the snapshot of an editor with the jobs and the decision of a build, in a directory of its own. The proof file of every rule is generated anew from the
    /// bytes at hand; only a rule whose file Lean has not accepted yet is searched and proven. No receipt is written, so nothing can be built on the result.
    /// </summary>
    public static async Task<LiveVerdict> LiveAsync(VerifyOptions o, LiveTools tools, BoundContracts snapshot, Action<string> phase, CancellationToken ct)
    {
        LiveVerdict Nothing(IEnumerable<string> problems) => new(null, [], [.. problems], _ => Task.FromResult(0));
        phase("rules");
        var code = await CodeCatalog.BuildAsync(o.Projects, o.Profile, o.Configuration, new ProjectAccess(false, new Dictionary<string, string>(), []) { Snapshot = snapshot }, ct).ConfigureAwait(false);
        if (code.Catalog is not { } catalog)
        {
            return Nothing(code.NoRule ? [] : code.Errors);
        }

        if (code.Sdks.Values.Select(s => InputLoader.SdkProblem(tools.Lock, s)).FirstOrDefault(p => p is not null) is { } sdk)
        {
            return Nothing([$"{Codes.ToolchainMismatch}: {sdk}"]);
        }

        o = o with { Hints = false, LocalProofs = true, SecondKernel = false, Assemblies = new Dictionary<string, string>(code.Assemblies, StringComparer.Ordinal) };
        var inputs = new Inputs(catalog, tools.Lock, code.Contracts)
        {
            Sources = code.Sources, Sdks = code.Sdks, Compared = code.Compared, Besides = code.Besides, OptimisedForms = code.OptimisedForms, LockDigest = tools.LockDigest,
        };
        if (o.ProofFile is { } proofs)
        {
            // The committed proofs count here as they do in a build of Debug.
            inputs = InputLoader.WithIndex(o, inputs, proofs, reuse: true);
        }

        var directory = Directory.CreateDirectory(EvidenceStore.ProfileDirectory(o)).FullName;
        var tool = new ToolIdentity { LeanToolchain = tools.Lean, SelvageVersion = ToolVersion };
        var store = Open(tools.Context, tools.Lock, out _);
        using var run = new RunContext(o, inputs, tool, new Timings())
        {
            Seen = tools.Seen, Store = store, Lean = new LeanOfRun(tools.Fast, new ToolCall<string>(ToolOutcome.Ok, tools.Lean, "", null), tool, tools.ProofTree),
        };
        phase("jobs");
        await Parallel.ForEachAsync(CatalogLoader.RequiredSet(catalog, o.Profile), new ParallelOptions { MaxDegreeOfParallelism = LiveWorkers(), CancellationToken = ct }, async (required, token) =>
        {
            var watch = Stopwatch.StartNew();
            var job = Directory.CreateDirectory(Path.Combine(directory, required.Rule.Id)).FullName;
            var evidence = await new RuleJob(run, required.Rule, required.Profile, job, null, run.Times.Rule()).RunAsync(token).ConfigureAwait(false);
            evidence = evidence with { DurationMs = evidence.FreshProof == false ? evidence.DurationMs : watch.ElapsedMilliseconds };
            await File.WriteAllTextAsync(Path.Combine(job, JobFile.Evidence), EvidenceJson.Write(evidence), token).ConfigureAwait(false);
        }).ConfigureAwait(false);

        phase("decision");
        var (result, bundles, expected) = await Decision.EvaluateAsync(o, inputs, ct).ConfigureAwait(false);
        var rules = result.Results.Select(r => (Result: r, Source: inputs.Sources[r.Rule])).Select(r => new LiveRule(r.Source.Title ?? r.Result.Title ?? r.Result.Rule,
            new SourcePlace(r.Source.File, r.Source.Line, r.Source.Column, ""), r.Result.Status, r.Result.FreshProof == false, [.. BuildMessages.MessagesOf(inputs, r.Result)])).ToList();
        return new LiveVerdict(result, rules, result.Problems, StoreAsync);

        async Task<int> StoreAsync(CancellationToken token)
        {
            // A build relies on what is stored, so the library is compared again as before every build that proves.
            if (o.Shares && SharedLibraryProblem(o) is not null)
            {
                return 0;
            }

            var count = 0;
            await Parallel.ForEachAsync(result.Results.Where(r => r.Status == ResultStatus.Proven), new ParallelOptions { MaxDegreeOfParallelism = LiveWorkers(), CancellationToken = token }, async (rule, stop) =>
            {
                var evidence = bundles.Single(b => b.Evidence.Rule == rule.Rule).Evidence;
                if (evidence.ProvenIn != ProofStore.Origin && store is not null)
                {
                    // What the prepared Lean says is for the editor. A build takes only what the call it would make itself has said.
                    var proof = Path.Combine(directory, rule.Rule, JobFile.Hull);
                    if ((await tools.Ordinary.CheckAsync(o.ProofRoot, proof, expected[rule.Rule].Theorem, stop).ConfigureAwait(false)).Value is not { } check
                        || store.Put(expected[rule.Rule], check.Raw, o.RunId, evidence.Subject!.AssemblySha256, evidence.DurationMs, evidence.Observations) is not null)
                    {
                        return;
                    }
                }

                Interlocked.Increment(ref count);
            }).ConfigureAwait(false);

            return count;
        }
    }
}
