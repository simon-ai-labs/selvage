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
    public static async Task<int> DecideAsync(VerifyOptions o, CancellationToken ct = default)
    {
        if (VerifyPipeline.RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        EvidenceStore.DeleteOutput(o, EvidenceStore.Reported);
        var decided = false;
        try
        {
            var (inputs, errors) = await InputLoader.LoadAsync(o, mayBuild: false, needsProofs: true, ct).ConfigureAwait(false);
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

            var exit = await DecideAsync(o, inputs, ct).ConfigureAwait(false);
            decided = true;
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
    internal static async Task<int> DecideAsync(VerifyOptions o, Inputs inputs, CancellationToken ct, bool ownRun = false, IEnumerable<string>? searches = null)
    {
        var directory = EvidenceStore.ProfileDirectory(o);
        var (result, _, expected) = await EvaluateAsync(o, inputs, ct).ConfigureAwait(false);
        if (ownRun && inputs.Index is { } index && o.OnlyRules is null)
        {
            var decisions = new Dictionary<string, string?>(StringComparer.Ordinal);
            var results = result.Results.ToDictionary(r => r.Rule, StringComparer.Ordinal);
            foreach (var (rule, _) in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile))
            {
                var current = results.GetValueOrDefault(rule.Id);
                decisions[rule.Target.Signature] = current?.Status == ResultStatus.Proven && current.Run == o.RunId
                    ? expected[rule.Id].ProofSha256 : null;
            }

            await index.UpdateAsync(decisions, ct).ConfigureAwait(false);
        }
        result = result with { Run = o.RunId };
        result.Notes.AddRange((searches ?? []).Order(StringComparer.Ordinal));
        if (result.Results.Count(r => r is { Status: ResultStatus.Proven, FreshProof: false }) is > 0 and var reused)
        {
            result.Notes.Add($"{reused} of {result.Results.Count} proofs were kept (selvage.proofs.json).");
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

        Directory.CreateDirectory(directory);

        // Only the receipt of the run whose evidence was just confirmed stays, and only if it says what that run proved. Any other one goes
        // before the decision is written, so that no refused release lies next to a receipt, wherever the tool is stopped. Which approved rules that run
        // compared stands in no evidence: it stays as the run wrote it, whatever this decision compared, and a delivery asks for the ones of its project.
        var receiptFile = Path.Join(directory, EvidenceStore.ReceiptFile);
        var run = ownRun ? o.RunId : result.Results.FirstOrDefault()?.Run;
        var receipt = Receipt(result, run);
        if (receipt is null || !File.Exists(receiptFile)
            || !(await File.ReadAllLinesAsync(receiptFile, ct).ConfigureAwait(false)).Where(l => !l.StartsWith($"{run} {EvidenceStore.ApprovedMark} ", StringComparison.Ordinal)).SequenceEqual(receipt, StringComparer.Ordinal))
        {
            File.Delete(receiptFile);
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), EvidenceJson.Write(result), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "report.md"), Reports.Markdown(result), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "report.sarif"), Reports.Sarif(result, VerifyPipeline.ToolVersion), ct).ConfigureAwait(false);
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
            await File.WriteAllLinesAsync(receiptFile, written, ct).ConfigureAwait(false);
            if (o.OwnReceipt is not null)
            {
                await File.WriteAllLinesAsync(o.OwnReceipt, written, ct).ConfigureAwait(false);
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

        return result.ExitCode;
    }

    /// <summary>Reads the evidence in the output directory and judges it against the current inputs. Writes nothing.</summary>
    private static async Task<(ResultDocument Result, List<EvidenceBundle> Bundles, IReadOnlyDictionary<string, ExpectedProof> Expected)> EvaluateAsync(VerifyOptions o, Inputs inputs, CancellationToken ct)
    {
        var directory = EvidenceStore.ProfileDirectory(o);
        var bundles = new List<EvidenceBundle>();
        var problems = new List<string>(inputs.ForeignAssemblies);
        if (Directory.Exists(directory))
        {
            foreach (var jobDirectory in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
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

                    bundles.Add(new EvidenceBundle(evidence, raw, Path.GetRelativePath(o.OutDir, jobDirectory).Replace('\\', '/')));
                }
                catch (System.Text.Json.JsonException e)
                {
                    problems.Add($"{Codes.ReportInvalid}: {Path.GetFileName(jobDirectory)}/{JobFile.Evidence} is invalid: {e.Message}");
                }
            }
        }

        // Everything declared, in either list, must exist and belong to the required set: an input that is not
        // checked is an error. The names allowed come from the rules alone, never from the inputs.
        var assemblies = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Target.Assembly).ToHashSet(StringComparer.Ordinal);
        foreach (var (option, name) in inputs.DeclaredAssemblies.Keys.Select(n => ("--assembly", n)).Concat(o.Delivered.Keys.Select(n => ("--delivered", n))).Where(d => !assemblies.Contains(d.n)))
        {
            problems.Add($"{Codes.SubjectMismatch}: {option} names the assembly '{name}', which no required rule belongs to.");
        }

        var delivered = new Dictionary<string, (string Path, byte[] Image)>(StringComparer.Ordinal);
        foreach (var (name, path) in (o.Delivered.Count > 0 ? o.Delivered : o.Assemblies).Where(d => assemblies.Contains(d.Key)))
        {
            if (File.Exists(path))
            {
                delivered[name] = (path, await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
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
            else if (delivered.TryGetValue(name, out var shipped) && Hashing.Sha256File(path) != Hashing.Sha256Hex(shipped.Image))
            {
                problems.Add($"{Codes.SubjectMismatch}: The DLL '{path}' named with --assembly and the delivered DLL '{shipped.Path}' are not the same.");
            }
        }

        // The evidence binds the proof to a DLL, and only this binds the DLL to the sources the rules were read from. Between the comparison and the proof
        // the build of another project or another process can have written it again. Without a rule from a source file nothing was read and nothing is proven.
        var digests = delivered.ToDictionary(d => d.Key, d => Hashing.Sha256Hex(d.Value.Image), StringComparer.Ordinal);
        foreach (var name in inputs.Sources.Values.Select(s => s.Assembly).Distinct(StringComparer.Ordinal).Where(n => digests.TryGetValue(n, out var digest) && inputs.Compared.GetValueOrDefault(n) != digest))
        {
            problems.Add($"{Codes.SubjectMismatch}: The DLL '{delivered[name].Path}' is not the one that was compared with the sources of its project; it was written again after that, or was not there yet. "
                + "The build of another project of the run does so if it compiles this project with other options, for example because of a condition on TargetFramework, which not every build names. "
                + "Give the project the same options in every build. If another process writes the file, let it end first.");
        }

        // Without a digest nothing would be compared, so an unreadable directory gets one that no evidence has.
        var (proofTree, unreadable) = ProofDirectory.AskProofs(o.ProofRoot, ProofDirectory.ProofTreeDigest);
        if (unreadable is not null)
        {
            problems.Add($"{Codes.ToolFailure}: {unreadable}");
        }

        var expectations = new ReleaseExpectations
        {
            DeliveredAssemblies = digests,
            NativeCode = delivered.Where(d => HasNativeCode(d.Value.Image)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal),
            SelvageVersion = VerifyPipeline.ToolVersion,
            ExpectedProofs = ExpectedProofs(o, inputs, delivered, bundles),
            InputProblems = problems,
            OptimisedForms = inputs.OptimisedForms,
            SecondKernel = o.SecondKernel,
            Lock = inputs.Lock,
            ContractDigests = inputs.Contracts.Digests,
            ProofTreeSha256 = proofTree ?? "",
        };
        return (ReleaseEvaluator.Evaluate(inputs.Catalog, o.Profile, expectations, bundles, DecodeRaw), bundles, expectations.ExpectedProofs);
    }

    /// <summary>
    /// The proof file each rule must have for the current contract and the delivered bytes, generated
    /// anew and independently of the evidence. Rules without one are missing from the result.
    /// </summary>
    private static Dictionary<string, ExpectedProof> ExpectedProofs(VerifyOptions o, Inputs inputs, Dictionary<string, (string Path, byte[] Image)> delivered, List<EvidenceBundle> bundles)
    {
        var expected = new Dictionary<string, ExpectedProof>(StringComparer.Ordinal);
        var inspected = new Dictionary<string, AssemblyFacts>(StringComparer.Ordinal);

        // Where a loop is, the evidence may say: nothing rests on it, and the DLL that is delivered need not come with its PDB.
        var recorded = bundles.Where(b => b.Evidence.Loops is not null).GroupBy(b => b.Evidence.Rule, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlyList<LoopPlace>)g.First().Evidence.Loops!, StringComparer.Ordinal);
        foreach (var rule in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule))
        {
            if (!inputs.Contracts.Rules.TryGetValue(rule.Id, out var bound) || !inputs.Sources.TryGetValue(rule.Id, out var source)
                || !delivered.TryGetValue(rule.Target.Assembly, out var dll))
            {
                continue;
            }

            if (!inspected.TryGetValue(dll.Path, out var facts))
            {
                try
                {
                    inspected[dll.Path] = facts = AssemblyInspector.Inspect(dll.Path, inputs.Beside(dll.Path));
                }
                catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
                {
                    continue; // The evaluator reports the rule: its digest does not match, or no proof is expected.
                }
            }

            if (AssemblyInspector.Resolve(facts, rule.Target.Signature, bound.Target.IsInstance).Subject is { } subject
                && facts.Sha256 == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(dll.Image))
                && ProofPlan.For(bound, source, dll.Image, MethodSignature.Token(subject), facts.Enums, inputs.Beside(dll.Path), rule.Examples, _ => (recorded.GetValueOrDefault(rule.Id), null)) is { Hull: { } hull } plan)
            {
                expected[rule.Id] = new ExpectedProof(LeanEmitter.HullTheorem(rule.Id), Hashing.Sha256Hex(hull), LeanEmitter.ProofDigest(hull))
                {
                    Listed = inputs.Index?.Matches(rule.Target.Signature, LeanEmitter.ProofDigest(hull)) == true,
                    Throws = LeanEmitter.Asks(bound),
                    References = plan.References.ToDictionary(f => f, f => facts.References[f], StringComparer.Ordinal),
                };
            }
        }

        return expected;
    }

    private static bool HasNativeCode(byte[] delivered)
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
        FailureMessage = report.FailureMessage,
        FailureFile = report.FailureFile,
        FailureLine = report.FailureLine,
    };

    public static VerifierFacts? DecodeRaw(string raw) => ToFacts(LeanRunner.Decode(raw));

    // Only the observations and hints can come from obj. Even a valid report never substitutes for the line.
    internal static async Task<Dictionary<string, JobEvidence>> ObservedAsync(VerifyOptions o, Inputs inputs, ToolIdentity tool, CancellationToken ct)
    {
        var (result, bundles, _) = await EvaluateAsync(o, inputs, ct).ConfigureAwait(false);
        var proven = result.Results.Where(r => r.Status == ResultStatus.Proven).Select(r => r.Rule).ToHashSet(StringComparer.Ordinal);
        return bundles.Select(b => b.Evidence).Where(e => e.Profile == o.Profile && proven.Contains(e.Rule)
            && e.Tool == tool with { SdkVersion = InputLoader.Sdk(inputs.Sdks, inputs.Contracts, e.Subject!.AssemblyName) })
            .ToDictionary(e => e.Rule, StringComparer.Ordinal);
    }
}
