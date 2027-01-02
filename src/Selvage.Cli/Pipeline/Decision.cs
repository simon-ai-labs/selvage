namespace Selvage.Cli.Pipeline;

/// <summary>
/// The release decision. It reads the DLL and the evidence from disk and generates every proof file itself; a run hands it no result, image or plan.
/// </summary>
public static class Decision
{
    /// <summary>
    /// The release decision. Reads the evidence again, computes the digests of the delivery itself
    /// and passes everything to the pure <see cref="ReleaseEvaluator"/>. It proves nothing and never makes a receipt: it keeps the one of the
    /// run whose evidence it confirms, and every other end takes it away.
    /// </summary>
    public static async Task<int> DecideAsync(VerifyOptions o, CancellationToken ct)
    {
        if (VerifyPipeline.RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        var times = new Timings();
        EvidenceStore.DeleteOutput(o, EvidenceStore.Reported);
        var decided = false;
        try
        {
            // Proofs that were kept used no library of the project, and there may be none.
            var (evidence, _) = await EvidenceStore.ReadAsync(o.OutDir, EvidenceStore.ProfileDirectory(o), ct).ConfigureAwait(false);
            var library = !evidence.TrueForAll(b => b.Evidence.FreshProof == false) || evidence.Count == 0;
            var (inputs, errors, _) = await times.InAsync(PhaseName.Load, () => InputLoader.LoadAsync(o, mayBuild: false, needsProofs: true, library, ct)).ConfigureAwait(false);
            if (inputs is null)
            {
                BuildMessages.WriteLoadErrors(o, errors);

                return ExitCodes.TechnicalError;
            }

            var path = o.ProofFile ?? Path.Join(o.Projects.Count > 0 ? Path.GetDirectoryName(o.Projects[0]) : o.OutDir, ProofIndex.FileName);
            if (!o.SecondKernel && File.Exists(path))
            {
                inputs = InputLoader.WithIndex(o, inputs, path, true);
            }

            var exit = await times.InAsync(PhaseName.Decide, () => DecideAsync(o, inputs, ct)).ConfigureAwait(false);
            decided = true;
            await times.WriteAsync(o, ct).ConfigureAwait(false);
            return exit;
        }
        finally
        {
            if (!decided)
            {
                EvidenceStore.DeleteOutput(o, EvidenceStore.ReceiptFile);
            }
        }
    }

    /// <param name="ownRun">True if the evidence was just produced by this run; only then a receipt is written. Otherwise one is at most kept.</param>
    /// <param name="searches">What this run says about its searches: that they ran an image whose architecture was adapted.</param>
    /// <param name="reasons">Why the proofs of this run were run although proofs are kept where they can be (<see cref="Rerun"/>).</param>
    internal static async Task<int> DecideAsync(VerifyOptions o, Inputs inputs, CancellationToken ct, bool ownRun = false, IEnumerable<string>? searches = null, IReadOnlyCollection<string>? reasons = null)
    {
        var directory = EvidenceStore.ProfileDirectory(o);
        var (result, _, expected) = await EvaluateAsync(o, inputs, ct).ConfigureAwait(false);
        if (ownRun && inputs.Index is { } index && o.OnlyRules is null)
        {
            var decisions = new Dictionary<string, ProofDigests?>(StringComparer.Ordinal);
            var results = result.Results.ToDictionary(r => r.Rule, StringComparer.Ordinal);
            foreach (var (rule, _) in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile))
            {
                var current = results.GetValueOrDefault(rule.Id);
                decisions[rule.Target.Signature] = current is { Status: ResultStatus.Proven } or { Code: Codes.NotApproved } && current.Run == o.RunId
                    ? new ProofDigests(expected[rule.Id].ProofSha256, expected[rule.Id].PortableSha256) : null;
            }

            await index.UpdateAsync(decisions, ct).ConfigureAwait(false);
        }
        result = result with { Run = o.RunId };
        result.Notes.AddRange((searches ?? []).Order(StringComparer.Ordinal));
        if (result.Results.Count(r => r is { Status: ResultStatus.Proven, FreshProof: false, ProvenIn: ProofStore.Origin }) is > 0 and var prepared)
        {
            result.Notes.Add($"{prepared} of {result.Results.Count} proofs were accepted by Lean before this build (local proof store).");
        }

        if (result.Results.Count(r => r is { Status: ResultStatus.Proven, FreshProof: false, ProvenIn: ProofIndex.FileName }) is > 0 and var reused)
        {
            result.Notes.Add($"{reused} of {result.Results.Count} proofs were kept (selvage.proofs.json).");
        }

        if (reasons is not null && Rerun.Summary(reasons) is { } again)
        {
            result.Notes.Add(again);
        }

        if (!ProofWorkspace.Brings(o.Library))
        {
            result.Notes.Add(ProofWorkspace.NotCompared);
        }

        // A catalog names the required rules itself. From the source alone nobody can tell that one is gone.
        if (result.Released && o.Projects.Count > 0 && inputs.Approved is null)
        {
            result.Notes.Add("No approved rules are recorded (selvage.required.json), so a removed [Verify] or a rule changed together with the code is not noticed. Record them with 'selvage approve', see the quickstart.");
        }

        if (result.Released && inputs.Approved is { } approved && ApprovedContracts.NotYetApproved(approved, inputs.Catalog, result) is { Count: > 0 } open)
        {
            result.Notes.Add($"Not approved yet in {o.RequiredName}: {string.Join(", ", open)}. That such a rule is removed or changed together with the code is not noticed. Record it with 'selvage approve'.");
        }

        RunFiles.CreateDirectory(directory);

        // Only the receipt of the run whose evidence was just confirmed stays, and only if it says what that run proved. Any other one goes
        // before the decision is written, so that no refused release lies next to a receipt, wherever the tool is stopped. Which approved rules that run
        // compared stands in no evidence: it stays as the run wrote it, whatever this decision compared, and a delivery asks for the ones of its project.
        var receiptFile = Path.Join(directory, EvidenceStore.ReceiptFile);
        var run = ownRun ? o.RunId : result.Results.FirstOrDefault()?.Run;
        var receipt = Receipt(result, run);
        if (receipt is null || !File.Exists(receiptFile)
            || !(await RunFiles.UseAsync(receiptFile, file => File.ReadAllLinesAsync(file, ct)).ConfigureAwait(false)).Where(l => !l.StartsWith($"{run} {EvidenceStore.ApprovedMark} ", StringComparison.Ordinal)).SequenceEqual(receipt, StringComparer.Ordinal))
        {
            RunFiles.Delete(receiptFile);
        }

        await RunFiles.WriteAsync(Path.Combine(directory, "result.json"), EvidenceJson.Write(result), ct).ConfigureAwait(false);
        // The reports name the same place as the message of the build.
        var explained = result.Results.ToDictionary(r => r.Rule, r => BuildMessages.Explain(inputs, r), StringComparer.Ordinal);
        SourcePlace? Where(RuleResult r) => explained[r.Rule].Place is { } at ? new SourcePlace(at.File, at.Line, at.Column, "") : null;
        await RunFiles.WriteAsync(Path.Combine(directory, ExplainedRun.FileName), EvidenceJson.Write(new ExplainedRun
        {
            Run = o.RunId, Projects = [.. o.Projects, .. o.ContractsProject is { } contracts ? [Path.GetFullPath(contracts)] : Array.Empty<string>()],
            Rules = [.. result.Results.Select(r => explained[r.Rule])],
        }), ct).ConfigureAwait(false);
        await RunFiles.WriteAsync(Path.Combine(directory, "report.md"), Reports.Markdown(result, Where), ct).ConfigureAwait(false);
        await RunFiles.WriteAsync(Path.Combine(directory, "report.sarif"), Reports.Sarif(result, VerifyPipeline.ToolVersion, Explanations.Help, Where), ct).ConfigureAwait(false);
        // The build may accept open rules. Mark every DLL separately so even a partial write can never
        // supply a proof receipt. Only the bytes compared with the sources of this run are eligible.
        var warn = ownRun && o.WarningFile is not null && o.OwnReceipt is not null && o.Format == Formats.MsBuild
            && BuildPolicy.CanWarn(result, o.RunId)
            && result.Results.All(r => inputs.Compared.GetValueOrDefault(r.Subject!.AssemblyName) == r.Subject.AssemblySha256);
        if (warn)
        {
            receipt = [.. result.Results.Select(r => $"{run} !open! {result.Profile} {r.Subject!.AssemblyName} {r.Subject.AssemblySha256}").Distinct(StringComparer.Ordinal),
                .. result.Results.Where(r => r.Status != ResultStatus.Proven).Select(r => $"{run} !rule! {r.Title ?? r.Rule}")];
        }

        if (ownRun && receipt is not null)
        {
            string[] written = [.. inputs.ApprovedSha256.Select(s => $"{run} {EvidenceStore.ApprovedMark} {s}"), .. receipt];
            await RunFiles.WriteLinesAsync(receiptFile, written, ct).ConfigureAwait(false);
            if (o.OwnReceipt is not null)
            {
                await RunFiles.WriteLinesAsync(o.OwnReceipt, written, ct).ConfigureAwait(false);
            }
        }

        if (o.Format == Formats.MsBuild)
        {
            BuildMessages.WriteBuildDiagnostics(o, inputs, result, warn);
            if (warn)
            {
                o.Out.WriteLine($"Selvage: {result.Results.Count(r => r.Status != ResultStatus.Proven)} open rule(s). Warnings requested by {o.WarningFile}.");
                return 5;
            }
        }
        else
        {
            o.Out.Write(Reports.Console(result));
        }

        // A project with the package alone has no command 'selvage'.
        if (!result.Released && Reports.CodesOf(result).Where(c => Explanations.Of(c) is not null).ToList() is { Count: > 0 } codes)
        {
            o.Out.WriteLine(o.Format == Formats.MsBuild ? "Selvage: Explanations: " + string.Join(' ', codes.Select(SelDiagnostics.HelpLink)) : "Explanations: selvage explain " + string.Join(' ', codes));
        }

        return result.ExitCode;
    }

    /// <summary>Reads the evidence in the output directory and judges it against the current inputs. Writes nothing.</summary>
    /// <param name="beforeRun">True if the proofs of this run are planned from the answer. The evidence can be about an older DLL then, so nothing for the proof files is taken from it.</param>
    internal static async Task<(ResultDocument Result, List<EvidenceBundle> Bundles, IReadOnlyDictionary<string, ExpectedProof> Expected)> EvaluateAsync(VerifyOptions o, Inputs inputs, CancellationToken ct, bool beforeRun = false)
    {
        var (bundles, unreadable) = await EvidenceStore.ReadAsync(o.OutDir, EvidenceStore.ProfileDirectory(o), ct).ConfigureAwait(false);
        List<string> problems = [.. inputs.ForeignAssemblies, .. unreadable];

        // Everything declared, in either list, must exist and belong to the required set: an input that is not
        // checked is an error. The names allowed come from the rules alone, never from the inputs.
        var assemblies = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Target.Assembly).ToHashSet(StringComparer.Ordinal);
        foreach (var (option, name) in inputs.DeclaredAssemblies.Keys.Select(n => ("--assembly", n)).Concat(o.Delivered.Keys.Select(n => ("--delivered", n))).Where(d => !assemblies.Contains(d.n)))
        {
            problems.Add($"{Codes.SubjectMismatch}: {option} names the assembly '{name}', which no required rule belongs to.");
        }

        // Read here again and never taken from the run: a DLL that was replaced while its rules were proven is noticed.
        using var delivered = new DeliveredImages();
        foreach (var (name, path) in (o.Delivered.Count > 0 ? o.Delivered : o.Assemblies).Where(d => assemblies.Contains(d.Key)))
        {
            if (File.Exists(path))
            {
                delivered[name] = new DeliveredDll(path, inputs.Beside(path), new AssemblyImage(await RunFiles.UseAsync(path, file => File.ReadAllBytesAsync(file, ct)).ConfigureAwait(false)));
            }
            else
            {
                problems.Add($"{Codes.SubjectMismatch}: The delivery DLL '{path}' was not found.");
            }
        }

        // With a separate delivery the DLLs named with --assembly are compared as well: both sides must be the same bytes.
        foreach (var (name, path) in inputs.DeclaredAssemblies.Where(d => o.Delivered.Count > 0 && assemblies.Contains(d.Key)))
        {
            if (!File.Exists(path))
            {
                problems.Add($"{Codes.SubjectMismatch}: The DLL '{path}' named with --assembly was not found.");
            }
            else if (delivered.TryGetValue(name, out var shipped) && RunFiles.Use(path, Hashing.Sha256File) != shipped.Image.Sha256)
            {
                problems.Add($"{Codes.SubjectMismatch}: The DLL '{path}' named with --assembly and the delivered DLL '{shipped.Path}' are not the same.");
            }
        }

        // The evidence binds the proof to a DLL, and only this binds the DLL to the sources the rules were read from. Between the comparison and the proof
        // the build of another project or another process can have written it again. Without a rule from a source file nothing was read and nothing is proven.
        var digests = delivered.ToDictionary(d => d.Key, d => d.Value.Image.Sha256, StringComparer.Ordinal);
        foreach (var name in inputs.Sources.Values.Select(s => s.Assembly).Distinct(StringComparer.Ordinal).Where(n => digests.TryGetValue(n, out var digest) && inputs.Compared.GetValueOrDefault(n) != digest))
        {
            problems.Add($"{Codes.SubjectMismatch}: The DLL '{delivered[name].Path}' is not the one that was compared with the sources of its project; it was written again after that, or was not there yet. "
                + "The build of another project of the run does so if it compiles this project with other options, for example because of a condition on TargetFramework, which not every build names. "
                + "Give the project the same options in every build. If another process writes the file, let it end first.");
        }

        // Without a digest nothing would be compared, so an unreadable directory gets one that no evidence has.
        // Only a report of Lean rests on the directory. Where every proof was kept there may be none.
        // A machine that only checks need not have compiled the library: its sources are those that the tool brings.
        var asks = bundles.Exists(b => b.Evidence.Verifier is not null || b.RawReportText is not null);
        var (proofTree, unread) = asks && o.Shares ? (await SharedLibrary.SourcesDigestAsync(o.Library, ProofWorkspace.LeanToolchain(o.Library), ct).ConfigureAwait(false), null)
            : asks ? ProofDirectory.AskProofs(o.ProofRoot, ProofDirectory.ProofTreeDigest) : ("", null);
        if (unread is not null)
        {
            problems.Add($"{Codes.ToolFailure}: {unread}");
        }

        var generated = await ExpectedProofs.GenerateAsync(SourceRules(o, inputs, beforeRun ? [] : bundles), delivered, ct).ConfigureAwait(false);
        var signatures = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).ToDictionary(r => r.Rule.Id, r => r.Rule.Target.Signature, StringComparer.Ordinal);
        var expectations = new ReleaseExpectations
        {
            DeliveredAssemblies = digests,
            NativeCode = delivered.Where(d => HasNativeCode(d.Value.Image)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal),
            SelvageVersion = VerifyPipeline.ToolVersion,
            ExpectedProofs = generated.ToDictionary(p => p.Key, p => p.Value with
            {
                Listed = inputs.Index?.Matches(signatures[p.Key], p.Value.ProofSha256) == true,
                Carried = p.Value.Carried is { } carried ? carried with { Listed = inputs.Index?.Carries(signatures[p.Key], p.Value.PortableSha256) == true } : null,
            }, StringComparer.Ordinal),
            InputProblems = problems,
            OptimisedForms = inputs.OptimisedForms,
            RestsOn = inputs.Sources.Where(s => s.Value.Class is not null).ToDictionary(s => s.Key, s => (IReadOnlyList<string>)s.Value.Class!.Keepers.Select(k => k.Rule).ToList(), StringComparer.Ordinal),
            SecondKernel = o.SecondKernel,
            LocalProofs = VerifyPipeline.MayUseStore(o, inputs),
            Definitions = o.SecondKernel && ProofWorkspace.Brings(o.Library),
            ApprovedSignatures = o.RequireApproval ? ApprovedContracts.Signatures(inputs.Approved) : null,
            Lock = inputs.Lock,
            ContractDigests = inputs.Contracts.Digests,
            ProofTreeSha256 = proofTree ?? "",
        };
        return (ReleaseEvaluator.Evaluate(inputs.Catalog, o.Profile, expectations, bundles, DecodeRaw), bundles, expectations.ExpectedProofs);
    }

    /// <summary>The rules whose proof file is generated here, with the places of their loops from the evidence.</summary>
    private static List<SourceRule> SourceRules(VerifyOptions o, Inputs inputs, List<EvidenceBundle> bundles)
    {
        var recorded = bundles.Where(b => b.Evidence.Loops is not null).GroupBy(b => b.Evidence.Rule, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlyList<LoopPlace>)g.First().Evidence.Loops!, StringComparer.Ordinal);
        var rules = new List<SourceRule>();
        foreach (var (rule, _) in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile))
        {
            if (inputs.Contracts.Rules.TryGetValue(rule.Id, out var bound) && inputs.Sources.TryGetValue(rule.Id, out var source))
            {
                rules.Add(new SourceRule(rule, bound, source, recorded.GetValueOrDefault(rule.Id)));
            }
        }

        return rules;
    }

    /// <summary>The DLLs a decision is about, by assembly name, each read once for it.</summary>
    private sealed class DeliveredImages() : Dictionary<string, DeliveredDll>(StringComparer.Ordinal), IDisposable
    {
        public void Dispose()
        {
            foreach (var dll in Values)
            {
                dll.Image.Dispose();
            }
        }
    }

    private static bool HasNativeCode(AssemblyImage delivered)
    {
        try
        {
            return AssemblyInspector.HasNativeCode(delivered);
        }
        catch (BadImageFormatException)
        {
            return false; // No assembly at all: no proof is expected for it, so the evaluator refuses its rules.
        }
    }

    /// <summary>What the receipt of this run says about the DLLs after this decision. Null if the release is refused or a proof carries the identifier of another run.</summary>
    public static List<string>? Receipt(ResultDocument result, string? run)
        => result.Released && result.Results.All(r => r.Run == run)
            ? [.. result.Results.Select(r => $"{run} {result.Profile} {r.Subject!.AssemblyName} {r.Subject.AssemblySha256}").Distinct(StringComparer.Ordinal)]
            : null;

    public static VerifierFacts ToFacts(VerifyReport report) => new()
    {
        Verified = report.Verified,
        Stage = report.Stage,
        Theorem = report.Theorem,
        Statement = report.Statement,
        Axioms = report.Axioms.ToList(),
        ProofSha256 = report.ProofSha256,
        FailureKind = report.FailureKind,
        Satisfiable = report.Satisfiable,
        Independent = report.Independent,
        FailureMessage = report.FailureMessage,
        FailureFile = report.FailureFile,
        FailureLine = report.FailureLine,
    };

    public static VerifierFacts? DecodeRaw(string raw) => ToFacts(LeanRunner.Decode(raw));

    // Only the observations and hints can come from obj. Even a valid report never substitutes for the line.
    /// <returns>With them the proof file each rule must have now. A rule without one is missing.</returns>
    internal static async Task<(Dictionary<string, JobEvidence> Observed, IReadOnlyDictionary<string, ExpectedProof> Expected)> ObservedAsync(VerifyOptions o, Inputs inputs, ToolIdentity tool, CancellationToken ct)
    {
        var (result, bundles, expected) = await EvaluateAsync(o, inputs, ct, beforeRun: true).ConfigureAwait(false);
        var proven = result.Results.Where(r => r.Status == ResultStatus.Proven).Select(r => r.Rule).ToHashSet(StringComparer.Ordinal);
        return (bundles.Select(b => b.Evidence).Where(e => e.Profile == o.Profile && proven.Contains(e.Rule)
            && e.Tool == tool with { SdkVersion = InputLoader.Sdk(inputs.Sdks, inputs.Contracts, e.Subject!.AssemblyName) })
            .ToDictionary(e => e.Rule, StringComparer.Ordinal), expected);
    }
}
