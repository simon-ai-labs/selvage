namespace Selvage.Cli.Pipeline;

/// <summary>
/// The verification chain (LS-18 to LS-28): load the catalog, bind the contracts, and for each
/// required rule identify the DLL, extract, generate the hull theorem, run the examples, have the
/// theorem checked and store the evidence. The release decision is then made separately in
/// <see cref="Decision.DecideAsync(VerifyOptions, CancellationToken)"/> and reads all evidence again from disk.
/// </summary>
public static partial class VerifyPipeline
{
    public static string ToolVersion { get; } =
        typeof(VerifyPipeline).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>A name that is one directory entry on every system and cannot lead out of its directory.</summary>
    public static bool IsSimpleName(string name)
        => name.Length is > 0 and <= 100 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            && char.IsAsciiLetterOrDigit(name[0]) && char.IsAsciiLetterOrDigit(name[^1]);

    /// <summary>
    /// The profile names a directory in which results of earlier runs are deleted. It is therefore checked
    /// before the first change to a file.
    /// </summary>
    internal static bool RejectProfile(VerifyOptions o)
    {
        var problem = !IsSimpleName(o.Profile)
            ? $"{Codes.CatalogInvalid}: The profile '{o.Profile}' is not a valid name; letters, digits, '.', '_' and '-' are allowed."
            : o.Projects.Count > 0 ? CodeCatalog.UnknownProfile(o.Profile) : null;
        if (problem is not null)
        {
            BuildMessages.WriteLoadErrors(o, [problem]);
        }

        return problem is not null;
    }

    /// <summary>Record the rules of the project as the approved required set (selvage.required.json).</summary>
    public static async Task<int> ApproveAsync(VerifyOptions o, CancellationToken ct)
    {
        var path = o.RequiredPath ?? throw new UsageException("approve needs --required <file>.");
        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        // Before the project is built, which can take a while.
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } place && !Directory.Exists(place))
        {
            throw new RunFileException(path, new DirectoryNotFoundException($"The directory '{place}' does not exist."));
        }

        var (inputs, errors, _) = await InputLoader.LoadAsync(o, mayBuild: true, needsProofs: false, library: true, ct).ConfigureAwait(false);
        if (inputs is null)
        {
            BuildMessages.WriteLoadErrors(o, errors);
            return ExitCodes.TechnicalError;
        }

        var rules = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule)
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .Select(r => new RequiredRule
            {
                Id = r.Id,
                Signature = r.Target.Signature,
                Title = r.Title,
                ContractSha256 = inputs.Contracts.Rules.TryGetValue(r.Id, out var rule) ? ApprovedContracts.Digest(rule) : null,
                Contract = rule is null ? null : JsonElement.Parse(ApprovedContracts.Text(rule)),
                Clauses = inputs.Sources.TryGetValue(r.Id, out var source) ? source.Clauses : [],
            }).ToList();
        if (File.Exists(path))
        {
            // Approving again is a decision about the change, so the change is shown.
            var (previous, problem) = ApprovedContracts.Read(await RunFiles.ReadAsync(path, ct).ConfigureAwait(false), path, o.Profile);
            foreach (var change in previous is null ? [] : await ApprovedContracts.ChangesAsync(previous, rules, (before, now) => InputLoader.VerdictAsync(o, inputs.Lock, before,
                inputs.Contracts.Rules[now.Id], inputs.Sources.GetValueOrDefault(now.Id), ct)).ConfigureAwait(false))
            {
                o.Out.WriteLine("Selvage: newly approved: " + change);
            }

            if (problem is not null)
            {
                o.Out.WriteLine("Selvage: what changed is not known, because the earlier approval cannot be used: " + problem);
            }
        }

        ct.ThrowIfCancellationRequested();
        RunFiles.Use(path, file => AtomicFile.Write(file, EvidenceJson.Write(new RequiredSet { Schema = RequiredSet.SchemaId, Profile = o.Profile, Rules = rules })));
        o.Out.WriteLine($"Selvage: {rules.Count} required rules recorded in {path}.");
        return 0;
    }

    /// <summary>
    /// Release run: two separate, fresh runs over all rules in their own working directories.
    /// Both must prove every rule and establish the same statement about the same DLL.
    /// </summary>
    public static async Task<int> AcceptAsync(VerifyOptions o, CancellationToken ct)
    {
        if (o.OnlyRules is not null)
        {
            throw new UsageException("accept checks every required rule; --rule is only allowed with verify.");
        }

        if (o.Reuse || o.LocalProofs || o.ProofFile is not null)
        {
            throw new UsageException("accept proves every rule from scratch; --reuse, --refresh and --local-proofs are only allowed with verify.");
        }

        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        // Nothing of an earlier release run may count for this one, not even if this one ends early.
        var runs = Enumerable.Range(1, 2).Select(i => o with
        {
            OutDir = Path.Combine(o.OutDir, "run-" + i),
            RunName = o.RunName + "-" + i,
            Reuse = false,
            SecondKernel = true,
            SharesProbes = false,
            Assemblies = new Dictionary<string, string>(o.Assemblies, StringComparer.Ordinal),
        }).ToList();
        RunFiles.Delete(Path.Combine(RunFiles.CreateDirectory(o.OutDir), "acceptance.json"));
        foreach (var run in runs)
        {
            EvidenceStore.DeleteDecision(run);
            foreach (var job in JobFile.Directories(EvidenceStore.ProfileDirectory(run)))
            {
                JobFile.Delete(job);
            }
        }

        if (await Preparation.ProvideAsync(o, ct).ConfigureAwait(false) is not 0 and var unprepared)
        {
            return unprepared;
        }

        var documents = new List<ResultDocument?>();
        var worst = 0;
        for (var i = 1; i <= 2; i++)
        {
            var run = runs[i - 1];
            o.Out.WriteLine($"Selvage: release run {i} of 2 ({run.RunId})");
            worst = Math.Max(worst, await RunAsync(run, ct).ConfigureAwait(false));
            var file = Path.Combine(EvidenceStore.ProfileDirectory(run), "result.json");
            documents.Add(File.Exists(file) ? EvidenceJson.Read<ResultDocument>(await RunFiles.ReadAsync(file, ct).ConfigureAwait(false)) : null);
        }

        var differences = Differences(documents[0], documents[1], [.. runs.Select(r => r.RunId)]);
        var code = RunDecisions.AcceptanceCode(worst, differences.Count);
        var accepted = code == ExitCodes.Fulfilled;
        var summary = new
        {
            schema = "selvage.acceptance/1",
            accepted,
            profile = o.Profile,
            runs = documents.Select((d, i) => new { run = runs[i].RunId, exitCode = d?.ExitCode, released = d?.Released, proven = d?.Results.Count(r => r.Status == ResultStatus.Proven), rules = d?.Results.Count }),
            differences,
        };
        await RunFiles.WriteAsync(Path.Combine(o.OutDir, "acceptance.json"), System.Text.Json.JsonSerializer.Serialize(summary, EvidenceJson.Options) + "\n", ct).ConfigureAwait(false);
        foreach (var difference in differences)
        {
            o.Out.WriteLine("Selvage: error " + Codes.ReportInvalid + ": " + difference);
        }

        o.Out.WriteLine(accepted
            ? $"Selvage: release yes. Two fresh runs, {documents[0]!.Results.Count} rules each proven automatically, same statements."
            : "Selvage: release no.");
        return code;
    }

    /// <summary>What keeps two runs from being one release: each rule must be proven freshly in both, with the same statement about the same DLL.</summary>
    private static List<string> Differences(ResultDocument? one, ResultDocument? two, string[] runs)
    {
        var differences = new List<string>();
        if (one is { } first && two is { } second)
        {
            var other = second.Results.ToDictionary(r => r.Rule, StringComparer.Ordinal);
            foreach (var r in first.Results)
            {
                if (!other.TryGetValue(r.Rule, out var twin))
                {
                    differences.Add($"{r.Rule}: missing in the second run");
                    continue;
                }

                if (r.Status != ResultStatus.Proven || twin.Status != ResultStatus.Proven)
                {
                    differences.Add($"{r.Rule}: {r.Status} and {twin.Status}");
                }
                else if (r.Statement != twin.Statement || r.ContractSha256 != twin.ContractSha256 || r.Subject?.AssemblySha256 != twin.Subject?.AssemblySha256)
                {
                    differences.Add($"{r.Rule}: the runs do not establish the same statement about the same DLL");
                }
                else if (r.Run != runs[0] || twin.Run != runs[1])
                {
                    differences.Add($"{r.Rule}: the evidence does not come from these two runs");
                }
                else if (!RunDecisions.IsFreshlyGenerated(r.ProofSource == "SelvageGenerated", r.FreshProof, r.ApplicationProofFiles)
                    || !RunDecisions.IsFreshlyGenerated(twin.ProofSource == "SelvageGenerated", twin.FreshProof, twin.ApplicationProofFiles))
                {
                    differences.Add($"{r.Rule}: no fresh, automatically generated proof in both runs");
                }
            }

            differences.AddRange(second.Results.Where(r => first.Results.All(x => x.Rule != r.Rule)).Select(r => $"{r.Rule}: missing in the first run"));
        }
        else
        {
            differences.Add("at least one run did not write a result");
        }

        return differences;
    }

    public static async Task<int> RunAsync(VerifyOptions o, CancellationToken ct)
    {
        var times = new Timings();
        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        // Two builds of one project can end up here at the same time. Each writes and reads the same files of evidence, so one waits for the other. Where there is no
        // directory yet, there is no decision to delete either, and none is made before the inputs are known to load.
        using var earlier = Directory.Exists(o.OutDir) ? await EvidenceStore.EnterAsync(o, ct).ConfigureAwait(false) : null;
        if (o.OwnReceipt is not null)
        {
            BuildDirectories.Clean(Path.GetDirectoryName(o.OwnReceipt)!);
        }

        EvidenceStore.DeleteDecision(o);
        var (inputs, errors, missing) = await times.InAsync(PhaseName.Load, () => InputLoader.LoadAsync(o, mayBuild: true, needsProofs: true, library: false, ct)).ConfigureAwait(false);
        if (missing is { } gap)
        {
            o.Out.WriteLine("Selvage: Lean is needed to say how a changed contract relates to the approved one.");
            return gap;
        }

        if (inputs is not null && o.OnlyRules is not null)
        {
            var known = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
            errors.AddRange(o.OnlyRules.Where(r => !known.Contains(r)).Select(r => $"{Codes.CatalogInvalid}: --rule {r} names no required rule."));
        }

        if (inputs is null || errors.Count > 0)
        {
            BuildMessages.WriteLoadErrors(o, errors);

            return ExitCodes.TechnicalError;
        }

        var directory = EvidenceStore.ProfileDirectory(o);
        RunFiles.CreateDirectory(directory);
        using var first = earlier is null ? await EvidenceStore.EnterAsync(o, ct).ConfigureAwait(false) : null;
        if (first is not null)
        {
            EvidenceStore.DeleteDecision(o);
        }

        await RunFiles.WriteAsync(Path.Combine(directory, "contract.ir.json"), inputs.Contracts.IrJson, ct).ConfigureAwait(false);
        if (o.Projects.Count > 0)
        {
            await RunFiles.WriteAsync(Path.Combine(directory, "catalog.generated.json"), EvidenceJson.Write(inputs.Catalog), ct).ConfigureAwait(false);
        }

        if (o.ProofFile is not null)
        {
            inputs = InputLoader.WithIndex(o, inputs, o.ProofFile, o.Reuse && !o.SecondKernel);
        }

        using var run = new RunContext(o, inputs, Identity(inputs.Lock), times);
        var keeps = inputs.Index is not null && o.Reuse && !o.SecondKernel;
        var (observed, expected) = keeps ? await times.InAsync(PhaseName.Reuse, () => Decision.ObservedAsync(o, inputs, run.Identity, ct)).ConfigureAwait(false) : ([], null);
        var toProve = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule).Where(r => (o.OnlyRules is null || o.OnlyRules.Contains(r.Id))
            && (expected is null || (expected.TryGetValue(r.Id, out var proof) && !proof.Listed))).Select(r => r.Title).ToList();
        if (toProve.Count > 0)
        {
            if (o.AsksForLean && Preparation.Missing(o, inputs.Lock) is { } lacking)
            {
                o.Out.WriteLine(Preparation.Reason(toProve));
                return lacking;
            }

            if (await PrepareAsync(run, ct).ConfigureAwait(false) is { Count: > 0 } problems)
            {
                BuildMessages.WriteLoadErrors(o, problems);
                return ExitCodes.TechnicalError;
            }
        }

        run.Store = OpenStore(run);
        if (o.Projects.Count > 0)
        {
            // Only when the required set is derived from the project: there a removal cannot hide a required rule that a protected catalog demands.
            EvidenceStore.DeleteStale(directory, CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Id));
        }

        await ProveAsync(run, directory, keeps ? observed : null, ct).ConfigureAwait(false);
        if (run.Refused.TryPeek(out var refused))
        {
            WriteStoreWarning(o, $"{run.Refused.Count} entries of the local proof store are not used, because one {refused.TrimEnd('.')}. Their proofs do not count. 'selvage live purge' empties the store.");
        }

        var exit = await times.InAsync(PhaseName.Decide, () => Decision.DecideAsync(o, run.Inputs, ct, ownRun: true, run.Adapted.Values, times.Reasons)).ConfigureAwait(false);
        await times.WriteAsync(o, ct).ConfigureAwait(false);
        return exit;
    }

    /// <summary>
    /// Proves one rule for whoever writes its contract, with the steps of <see cref="RunAsync"/> up to the decision. Nothing is decided about the project, and only the directory of the rule is written.
    /// </summary>
    /// <param name="method">The method as the user names it (<see cref="ProveCommand.Choose"/>).</param>
    internal static async Task<int> ProveOneAsync(VerifyOptions o, string method, CancellationToken ct)
    {
        using var alone = await EvidenceStore.EnterAsync(o, ct).ConfigureAwait(false);
        var times = new Timings();
        var (inputs, errors, _) = await InputLoader.LoadAsync(o, mayBuild: true, needsProofs: true, library: false, ct).ConfigureAwait(false);
        if (inputs is null)
        {
            BuildMessages.WriteLoadErrors(o, errors);
            return ExitCodes.TechnicalError;
        }

        var chosen = ProveCommand.Choose(method, CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule));
        if (chosen.Count != 1)
        {
            throw new UsageException(ProveCommand.Refusal(method, chosen, chosen.Count == 0 && o.Assemblies.Values.Any(path => ProveCommand.HasMethod(method, path))));
        }

        o = o with { OnlyRules = [chosen[0].Id] };
        var directory = EvidenceStore.ProfileDirectory(o);
        EvidenceStore.DeleteStale(directory, CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Id));
        using var run = new RunContext(o, inputs, Identity(inputs.Lock), times);
        if (await PrepareAsync(run, ct).ConfigureAwait(false) is { Count: > 0 } problems)
        {
            BuildMessages.WriteLoadErrors(o, problems);
            return ExitCodes.TechnicalError;
        }

        await ProveAsync(run, directory, null, ct).ConfigureAwait(false);
        var (result, _, _) = await Decision.EvaluateAsync(o, run.Inputs, ct).ConfigureAwait(false);
        var answer = result.Results.Single(r => r.Rule == chosen[0].Id);
        BuildMessages.WriteLoadErrors(o, result.Problems);
        foreach (var note in run.Adapted.Values)
        {
            o.Out.WriteLine("Note: " + note);
        }

        o.Out.Write(Reports.One(answer));
        return result.Problems.Count > 0 ? ExitCodes.TechnicalError : ExitCodes.From([answer.Status]);
    }

    private static ToolIdentity Identity(ToolchainLock toolLock) => new() { LeanToolchain = toolLock.LeanToolchain, SelvageVersion = ToolVersion };

    /// <summary>
    /// Compares the library, asks Lean for its version and builds the library once for all rules; without it no proof file can be checked. Only for a run that proves something:
    /// where every proof is kept, neither Lean nor the proof directory has to be there.
    /// </summary>
    /// <returns>Why no proof can rest on the library. That ends the run.</returns>
    private static async Task<List<string>> PrepareAsync(RunContext run, CancellationToken ct)
    {
        var (o, times) = (run.Options, run.Times);
        // A library of the project's own costs nothing to compare, so that comes before anything is compiled.
        var (before, problems) = o.Shares ? (null, []) : InputLoader.ReadLibrary(o, needsProofs: true, provided: true);
        if (problems.Count > 0)
        {
            return problems;
        }

        // A run with the second kernel compares what was proven with this library, also where the proofs are checked against another one (ADR-56).
        if (o.Shares || (o.SecondKernel && ProofWorkspace.Brings(o.Library)))
        {
            run.Library = o.Shares ? o.ProofRoot : ProofWorkspace.SharedRoot(o.Library, o.OutDir);
            Toolchain.UseLean(run.Inputs.Lock.LeanToolchain);
            if (await times.InAsync(PhaseName.Library, () => ProvideAsync(run, run.Library, ct)).ConfigureAwait(false) is { } problem)
            {
                return [problem];
            }
        }

        if (o.Shares)
        {
            (before, problems) = InputLoader.ReadLibrary(o, needsProofs: true, provided: true);
            if (problems.Count > 0)
            {
                return problems;
            }
        }

        var workers = Toolchain.Workers();
        var runner = new LeanRunner(o.Lake, o.Timeout, gate: new LeanGate(workers, new JobSlots(Path.Combine(Toolchain.Home, "slots"), workers, o.Out)));
        var version = await times.InAsync(PhaseName.Toolchain, () =>
        {
            Toolchain.UseLean(run.Inputs.Lock.LeanToolchain);
            return runner.ToolchainAsync(o.ProofRoot, ct);
        }).ConfigureAwait(false);
        var tool = version.Value is null ? null : new ToolIdentity { LeanToolchain = version.Value, SelvageVersion = ToolVersion };
        if (tool is not null && o.Shares)
        {
            if (await LoadsElsewhereAsync(runner, o.ProofRoot, ct).ConfigureAwait(false) is { } elsewhere)
            {
                version = new ToolCall<string>(ToolOutcome.Failed, null, elsewhere, null);
                tool = null;
            }
        }
        else if (tool is not null)
        {
            var library = await times.InAsync(PhaseName.Library, () => runner.BuildLibraryAsync(o.ProofRoot, ct)).ConfigureAwait(false);
            if (library.Value is not true)
            {
                version = new ToolCall<string>(library.Outcome, null, library.Diagnostic, library.Process);
                tool = null;
            }
        }

        // What was compared, compiled and named in the evidence is one library only if nothing changed in between.
        using var policy = times.Phase(PhaseName.Policy);
        var (proofTree, changed) = LookAgain(o, before);
        if (tool is not null && changed is not null)
        {
            version = new ToolCall<string>(ToolOutcome.Failed, null, changed, null);
            tool = null;
        }

        run.Lean = new LeanOfRun(runner, version, tool, proofTree ?? "");
        return [];
    }

    /// <summary>Looks at the proof directory once more after the library was compiled. What was compared before is not what Lean loads if a source is another one now.</summary>
    /// <param name="o">Names the directory.</param>
    /// <param name="before">The sources that were compared.</param>
    /// <returns>The digest of the directory, and null or what is wrong.</returns>
    private static (string? Tree, string? Problem) LookAgain(VerifyOptions o, string? before)
    {
        var ((tree, sources), unreadable) = ProofDirectory.AskProofs(o.ProofRoot, root => (ProofDirectory.ProofTreeDigest(root), ProofDirectory.LibrarySources(root)));
        return (tree, sources == before ? null : unreadable ?? $"The proof directory '{o.ProofRoot}' changed while the library was compiled. Verify again.");
    }

    /// <summary>Lean loads from the compared library and from nowhere else, or what was compared says nothing.</summary>
    /// <returns>Null, or where it loads from.</returns>
    private static async Task<string?> LoadsElsewhereAsync(LeanRunner runner, string proofRoot, CancellationToken ct)
    {
        var expected = Path.Combine(proofRoot, SharedLibrary.Loaded.Replace('/', Path.DirectorySeparatorChar));
        var first = (await runner.EnvironmentAsync(proofRoot, ct).ConfigureAwait(false)).Value?.SearchPath.Split(Path.PathSeparator)[0];
        return first is not null && SharedLibrary.IsSamePlace(first, expected) ? null : $"Lake lets Lean load the proof library from '{first}' and not from '{expected}'.";
    }

    /// <summary>The library of this machine is compared before every run that starts Lean, with the list of the release (<see cref="SharedLibrary"/>).</summary>
    private static async Task<string?> ProvideAsync(RunContext run, string directory, CancellationToken ct)
    {
        try
        {
            return await ProofWorkspace.ProvideAsync(directory, run.Options.Library, run.Inputs.Lock, run.Options.Out, run.Options.Lake, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e.IsFileFailure)
        {
            return $"{Codes.ToolFailure}: The compiled Lean library '{directory}' cannot be read or written: {e.Message}";
        }
    }

    /// <summary>Every rule has a directory and processes of its own and shares only what is read. An exception ends the run, as it would one by one (ADR-15).</summary>
    /// <param name="observed">The evidence of earlier runs that still holds, by rule. Null if this run keeps no proof.</param>
    private static async Task ProveAsync(RunContext run, string directory, Dictionary<string, JobEvidence>? observed, CancellationToken ct)
    {
        var (o, inputs) = (run.Options, run.Inputs);
        // Read before the first rule deletes its own.
        var required = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Where(r => o.OnlyRules is null || o.OnlyRules.Contains(r.Rule.Id)).ToDictionary(r => r.Rule.Id, StringComparer.Ordinal);
        var known = await EvidenceStore.DurationsAsync(directory, required.Keys, ct).ConfigureAwait(false);
        var order = RunDecisions.Order([.. required.Keys], known);
        if (o.OnlyRules is null)
        {
            EvidenceStore.DeleteAnswers(directory);
        }

        ConcurrentDictionary<string, (RuleJob Job, JobEvidence Evidence)> done = new(StringComparer.Ordinal);
        using (run.Times.Phase(PhaseName.Rules))
        await using (run.Proving.Report(run.Say))
        {
            await Parallel.ForEachAsync(Announced(), new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct }, async (next, token) =>
            {
                var (rule, profile) = next;
                var times = run.Times.Rule();
                var jobDirectory = Path.Combine(directory, rule.Id);
                var earlier = observed is not null ? await EarlierRun.ReadAsync(jobDirectory, token).ConfigureAwait(false) : null;
                JobFile.Delete(jobDirectory);
                RunFiles.CreateDirectory(jobDirectory);
                var job = new RuleJob(run, rule, profile, jobDirectory, observed?.GetValueOrDefault(rule.Id), times, earlier);
                var evidence = await job.RunAsync(token).ConfigureAwait(false);
                // A kept proof has the time of the run that proved it, not that of looking at it again.
                evidence = evidence with { DurationMs = evidence.FreshProof == false ? evidence.DurationMs : times.WorkMs };
                if (!job.AsksKernel)
                {
                    await EvidenceStore.WriteAsync(jobDirectory, evidence, token).ConfigureAwait(false);
                }

                run.Times.Add(times.End(rule.Id, rule.Title, evidence.FreshProof) with { Why = job.Why });
                done[rule.Id] = (job, evidence);
            }).ConfigureAwait(false);
        }

        await AskSecondKernelAsync(run, directory, required, done, [.. order.Where(id => done[id].Job.AsksKernel)], ct).ConfigureAwait(false);

        // A search that an earlier run left out is made up for, but nothing is installed, renewed or reported for it.
        var asks = o.Hints && done.Values.All(d => RunDecisions.IsClear(d.Evidence)) && done.Values.Any(d => d.Evidence.Searched == false);
        if (asks && run.Lean is null && Preparation.Missing(o, inputs.Lock) is null)
        {
            await PrepareAsync(run, ct).ConfigureAwait(false);
        }

        if (asks && run.Lean?.Tool is not null)
        {
            await SearchAsync(run, directory, [.. order.Where(id => done[id].Evidence.Searched == false).Select(id => (required[id].Rule, done[id].Job, done[id].Evidence))], done.Count, ct).ConfigureAwait(false);
        }

        // Each rule is named when it is handed out; only one worker at a time asks for the next. Where proofs are kept, the job names it, with the reason why its proof is run.
        IEnumerable<(CatalogRule Rule, string Profile)> Announced()
        {
            foreach (var (rule, profile) in order.Select(id => required[id]))
            {
                if (observed is null)
                {
                    run.Announce(rule);
                }

                yield return (rule, profile);
            }
        }
    }

    /// <summary>Has the second kernel check what Lean accepted, after all proofs, because it can check them together. Until then such a rule has no evidence.</summary>
    /// <param name="rules">Those that wait for it. Their entries in <paramref name="done"/> are replaced.</param>
    private static async Task AskSecondKernelAsync(RunContext run, string directory, Dictionary<string, (CatalogRule Rule, string Profile)> required, ConcurrentDictionary<string, (RuleJob Job, JobEvidence Evidence)> done,
        IReadOnlyList<string> rules, CancellationToken ct)
    {
        if (rules.Count == 0)
        {
            return;
        }

        using var phase = run.Times.Phase(PhaseName.SecondKernel);
        run.Say($"Selvage: checking {rules.Count} proof{(rules.Count == 1 ? "" : "s")} with the second kernel.");
        var kernel = new KernelRun(new SecondKernel(run.Runner, run.Options.Timeout), run.Options.ProofRoot, directory, run.Inputs.Lock.AllowedAxioms, run.Library, run.Say);
        var answers = await kernel.CheckAsync([.. rules.Select(id => done[id].Job.Kernel!)], TimedAsync, ct).ConfigureAwait(false);
        for (var i = 0; i < rules.Count; i++)
        {
            var (job, evidence) = done[rules[i]];
            evidence = await job.CheckedAsync(evidence, answers[i], directory, ct).ConfigureAwait(false);
            await EvidenceStore.WriteAsync(Path.Combine(directory, rules[i]), evidence, ct).ConfigureAwait(false);
            done[rules[i]] = (job, evidence);
        }

        async Task<ToolCall<KernelReport>> TimedAsync(IReadOnlyList<KernelQuestion> which, Func<Task<ToolCall<KernelReport>>> ask)
        {
            var times = run.Times.Rule();
            var answer = await times.InAsync(PhaseName.SecondKernel, ask).ConfigureAwait(false);
            for (var i = 0; i < which.Count; i++)
            {
                var rule = required[which[i].Proof.Rule].Rule;
                run.Times.Add(times.End(rule.Id, rule.Title, true).Part(i, which.Count));
            }

            return answer;
        }
    }

    /// <summary>
    /// Asks which branches of the proven methods are never taken, after all proofs and in a time of its own. Nothing depends on it.
    /// Until a rule has its answer, its evidence says that nobody asked, so a run that ends here is complete.
    /// </summary>
    private static async Task SearchAsync(RunContext run, string directory, IReadOnlyList<(CatalogRule Rule, RuleJob Job, JobEvidence Evidence)> rules, int all, CancellationToken ct)
    {
        if (rules.Count == 0)
        {
            return;
        }

        using var phase = run.Times.Phase(PhaseName.Search);
        var watch = Stopwatch.StartNew();
        var budget = new LeanBudget((long)run.Options.HintTime.TotalMilliseconds, clock: () => watch.ElapsedMilliseconds);
        var left = 0;
        var search = new BranchSearch(run.Runner, run.Options.ProofRoot, run.Inputs.Lock.AllowedAxioms, budget);
        await Parallel.ForEachAsync(BranchSearch.Groups(rules, Toolchain.Workers()), new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct }, async (group, token) =>
        {
            var times = run.Times.Rule();
            var file = Path.Combine(directory, group[0].Rule.Id, JobFile.Hints);
            var unreached = await times.InAsync(PhaseName.Hints, () => search.AskAsync([.. group.Select(r => r.Job.Unreached())], file, token)).ConfigureAwait(false);
            for (var i = 0; i < group.Count; i++)
            {
                var (rule, job, before) = group[i];
                var evidence = job.Searched(before, unreached[i]);
                await EvidenceStore.WriteAsync(Path.Combine(directory, rule.Id), evidence, token).ConfigureAwait(false);
                run.Times.Add(times.End(rule.Id, rule.Title, evidence.FreshProof).Part(i, group.Count));
                if (evidence.Searched == false)
                {
                    Interlocked.Increment(ref left);
                }
            }
        }).ConfigureAwait(false);
        if (left > 0)
        {
            run.Say($"Selvage: hints for {left} of {all} rules were left out (limit of {run.Options.HintTime.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)} s). SelvageHintSeconds or --hint-seconds sets it, SelvageHints=false or --no-hints switches the search off.");
        }
    }
}
