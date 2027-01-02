using System.Runtime.InteropServices;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// The job of one rule: read the DLL, plan the proof, observe the method, have the proof checked and explain the result. Each step
/// returns the evidence if the job ends with it, otherwise null, and leaves what it found out to the next one.
/// </summary>
/// <param name="kept">Evidence of an earlier run whose observations may still hold.</param>
/// <param name="times">Where the job notes what takes how long.</param>
/// <param name="earlier">What an earlier run left, if proofs are kept where they can be. The rule is named only when it is known why its proof is run.</param>
internal sealed class RuleJob(RunContext run, CatalogRule rule, string profile, string directory, JobEvidence? kept, RuleTimings times, EarlierRun? earlier = null)
{
    private static readonly string[] This = ["this"];

    private readonly VerifyOptions _o = run.Options;
    private readonly Inputs _inputs = run.Inputs;
    private JobEvidence _evidence = new() { Schema = JobEvidence.SchemaId };

    // Read from the DLL.
    private IrRule? _bound;
    private string _assemblyPath = "";
    private string _beside = "";
    private AssemblyImage _image = null!;
    private AssemblyFacts _facts = null!;
    private SubjectIdentity _subject = null!;

    // Planned from the contract and the DLL.
    private CodeRule? _source;
    private ProofPlan _plan = null!;
    private string _uncovered = "";
    private bool _listed;

    // The proof about the program without tokens is kept, and Lean checks only what carries it over to this DLL.
    private bool _carried;
    // The proof of the local store for exactly this file, and what its search saw if that counts here (ADR-50).
    private StoredProof? _stored;
    private Observations? _seen;

    // The evidence when Lean had accepted the proof, if the second kernel is to check it as well.
    private JobEvidence? _accepted;

    // The admitted inputs the method was run with.
    private IReadOnlyList<ObjectProber.Input> _admitted = [];

    // The same with what the DLL answered, if a call of the method has a precondition.
    private List<(ObjectProber.Input Input, List<string> Args, string Actual)> _starts = [];

    private int Token => MethodSignature.Token(_subject);
    private string Called => Counterexample.Subject(_inputs.OptimisedForms.Contains(rule.Target.Assembly));
    private PlannedRule Planned => new(_bound!, _source!, _plan, _image, Token, directory) { AssemblyPath = _assemblyPath, Beside = _beside, Enums = _facts.Enums };

    private JobEvidence Fail(ResultStatus status, string code, string message) => _evidence with { Failure = new PipelineFailure(status, code, message) };

    /// <summary>Why the proof was run (<see cref="Rerun"/>). Null if it was kept, or if nothing is kept in this run.</summary>
    public string? Why { get; private set; }

    public async Task<JobEvidence> RunAsync(CancellationToken ct)
    {
        await using var early = new EarlyCheck(ct);
        var failed = await times.InAsync(PhaseName.Extract, async () => Read() ?? await PlanAsync(ct).ConfigureAwait(false)).ConfigureAwait(false);
        if (earlier is not null)
        {
            Why = failed is null && !_listed && !_carried && _stored is null && _plan.Hull is { } hull ? Rerun.Reason(earlier, _inputs.Index!.Names(rule.Target.Signature), _evidence, hull) : null;
            if (kept is null || Why is not null)
            {
                run.Announce(rule, Why);
            }
        }

        if (failed is null && _stored is not null && _seen is not null && !_listed)
        {
            // The proof file holds the instructions of the method and of all it calls. The same ones ran with the same inputs on this runtime.
            _evidence = _evidence with { Observations = _seen };
            return await KeepAsync(_stored, ct).ConfigureAwait(false);
        }

        if (failed is null && run.Seen is not null && _plan.Hull is not null && !_listed && _stored is null)
        {
            early.Start(token => CheckAsync(null, token));
        }

        return failed ?? await ProvenAsync(early, ct).ConfigureAwait(false);
    }

    private async Task<JobEvidence> ProvenAsync(EarlyCheck early, CancellationToken ct)
        => await ObserveAsync(ct).ConfigureAwait(false)
            ?? WithoutProver()
            ?? (_stored is { } stored ? await KeepAsync(stored, ct).ConfigureAwait(false) : await ProveAsync(early, ct).ConfigureAwait(false));

    /// <summary>Identifies the method in the DLL. The bytes are read once for all rules of a DLL, and everything after it is generated from these bytes.</summary>
    private JobEvidence? Read()
    {
        var isContract = rule.Statement.Kind == "contract";
        _inputs.Contracts.Rules.TryGetValue(rule.Id, out _bound);
        _evidence = new JobEvidence
        {
            Schema = JobEvidence.SchemaId,
            Run = _o.RunId,
            Rule = rule.Id,
            Profile = profile,
            ContractVersion = rule.ContractVersion,
            CatalogVersion = _inputs.Catalog.CatalogVersion,
            StatementKind = rule.Statement.Kind,
            ContractSha256 = isContract && _bound is not null ? _inputs.Contracts.Digests[rule.Id] : null,
            StatementDefinition = isContract ? null : rule.Statement.Definition,
            ProofModule = rule.Proof.Module,
            ProofTheorem = rule.Proof.Theorem,
            Tool = run.Identity with { SdkVersion = InputLoader.Sdk(_inputs.Sdks, _inputs.Contracts, rule.Target.Assembly) },
        };

        if (isContract && _bound is null)
        {
            return Fail(ResultStatus.Error, Codes.ContractMissing, "The contract project does not contain this rule.");
        }

        if (isContract && _bound!.Target.Signature != rule.Target.Signature)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"The contract targets '{_bound.Target.Signature}', the catalog requires '{rule.Target.Signature}'.");
        }

        if (!_o.Assemblies.TryGetValue(rule.Target.Assembly, out var assemblyPath) || !File.Exists(assemblyPath))
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"No built DLL was given or found for the assembly '{rule.Target.Assembly}'.");
        }

        _assemblyPath = assemblyPath;
        try
        {
            _image = run.Image(assemblyPath);
            _facts = run.Inspect(assemblyPath);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"'{assemblyPath}' is not a readable .NET assembly: {e.Message}");
        }

        if (_facts.Name != rule.Target.Assembly)
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, $"The file '{assemblyPath}' is the assembly '{_facts.Name}', required is '{rule.Target.Assembly}'.");
        }

        if (_facts.HasNativeCode)
        {
            return Fail(ResultStatus.Error, Codes.NativeCode, $"The DLL '{assemblyPath}' contains native code (ReadyToRun or mixed mode). The runtime runs that code; a proof would only be about the IL.");
        }

        var resolution = AssemblyInspector.Resolve(_facts, rule.Target.Signature, _bound?.Target.IsInstance ?? false);
        if (resolution.Subject is null)
        {
            return Fail(resolution.Code == Codes.UnsupportedExtraction ? ResultStatus.Unsupported : ResultStatus.Error, resolution.Code!, resolution.Message!);
        }

        _subject = resolution.Subject;
        _evidence = _evidence with { Subject = _subject };
        return Extract();
    }

    private JobEvidence Unreadable(string reason) => Fail(ResultStatus.Error, Codes.TargetNotFound, $"The body of '{rule.Target.Signature}' cannot be read: {reason}");

    /// <summary>Whether the method has a body in exactly these bytes, and the types the contract speaks about. The plan reads it (ADR-04).</summary>
    private JobEvidence? Extract()
    {
        if (CilExtractor.WhyNoBody(_image, Token) is { } missing)
        {
            return Unreadable(missing);
        }

        // The contract was read from the source; the types it speaks about must be those of the DLL.
        // For a rule about objects the plan compares them with the tables of the program.
        var values = _bound is { Target.IsScalar: true };
        var (parameters, returns, _, _) = MethodSignature.Parse(rule.Target.Signature, _facts.Enums);
        if (values && parameters is null)
        {
            return Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The signature contains types outside the released profile (bool, the integer types, decimal, BigInteger, and enums that the DLL or one next to it declares).");
        }

        if (values && (returns != _bound!.Target.Returns || !parameters!.SequenceEqual(_bound.Target.Parameters)))
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, "The DLL declares other parameter or return types than the contract.");
        }

        _beside = _inputs.Beside(_assemblyPath);
        return null;
    }

    /// <summary>
    /// The hull theorem: the required type is derived from the bound contract, Selvage generates the proof itself.
    /// There is no handwritten proof as a fallback.
    /// </summary>
    private async Task<JobEvidence?> PlanAsync(CancellationToken ct)
    {
        _inputs.Sources.TryGetValue(rule.Id, out _source);
        if (rule.Statement.Kind != "contract")
        {
            if (CilExtractor.Extract(_image, Token).Reason is { } damage)
            {
                return Unreadable(damage);
            }

            if (ProgramExtractor.Extract(_image, Token, [], texts: IrText.Number, beside: _beside).Unsupported is { } beyond)
            {
                return Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The method lies outside the CIL model: " + beyond);
            }

            return Fail(ResultStatus.Unknown, Codes.ProofOpen, $"Proof open: the rule names the statement {rule.Statement.Definition}; a proof is generated only from a contract.");
        }

        // A method outside the model or the automation gets no proof file, but the search may still refute it.
        _plan = ProofPlan.For(_bound!, _source, _image, Token, _facts.Enums, _beside, rule.Examples, m => LoopPlaces.Find(_image, _assemblyPath, m, _source!.Loops, Called));
        if (_plan.Unreadable is { } unreadable)
        {
            return Unreadable(unreadable);
        }

        if (_plan.ClassProblem is { } foreign)
        {
            return Fail(ResultStatus.Unknown, Codes.ClassRuleOpen, "Spec.Always of the class cannot be relied on: " + foreign);
        }

        _uncovered = _plan.Unsupported is { } outside ? "The method lies outside the CIL model: " + outside
            : _source is null ? $"Proof open: {_plan.Uncovered}." : $"Proof open: the automation does not cover this method yet ({_plan.Uncovered}).";
        if (_plan.Hull is not { } hull)
        {
            return null;
        }

        // Lean checks the file in the output of this run. A place shared through the proof package could be
        // overwritten by another run between writing and checking.
        await File.WriteAllTextAsync(Path.Combine(directory, JobFile.Hull), hull, ct).ConfigureAwait(false);
        _evidence = _evidence with
        {
            ProofSource = "SelvageGenerated",
            Strategy = _plan.Strategy,
            StrategySha256 = Hashing.Sha256Hex(_plan.Strategy + "\n" + VerifyPipeline.ToolVersion),
            Loops = _plan.Loops?.ToList(),
            HullTheorem = LeanEmitter.HullTheorem(rule.Id),
            HullSha256 = Hashing.Sha256Hex(hull),
            PortableSha256 = _plan.Carried is null ? null : LeanEmitter.PortableDigest(hull),
        };
        _stored = run.Store is { } store ? VerifyPipeline.Stored(run, store, Expected) : null;
        _seen = _o.Probe && _stored?.Runtime == ProofStore.CurrentRuntime && rule.Examples.Count == 0 ? _stored.Observations : null;
        // The line of the project file keeps the proof, as without the store. The store only saves the search then. An editor takes whatever is complete.
        _listed = _inputs.Index?.Matches(rule.Target.Signature, LeanEmitter.ProofDigest(hull)) == true && (run.Seen is null || _seen is null);
        if (!_listed)
        {
            if (_stored is null && _inputs.Index?.Carries(rule.Target.Signature, _evidence.PortableSha256) == true)
            {
                _carried = true;
                await File.WriteAllTextAsync(Path.Combine(directory, JobFile.Carried), _plan.Carried, ct).ConfigureAwait(false);
            }

            return WithLean();
        }

        // No file of the project takes part: the proof directory was not read.
        _evidence = _evidence with { ApplicationProofFiles = 0 };
        return null;
    }

    /// <summary>What a report has to show before it is kept or taken from the local store: the same as in the release decision.</summary>
    private ExpectedProof Expected => new(LeanEmitter.HullTheorem(rule.Id), _evidence.HullSha256!, LeanEmitter.ProofDigest(_plan.Hull!))
    {
        Throws = LeanEmitter.Asks(_bound!), Calls = _plan.Calls.Count > 0, Independent = _plan.Threads?.Order is not null, WithoutMemory = _plan.Threads is null,
    };

    /// <summary>The report goes beside the evidence like that of a fresh proof, and the decision reads it like one.</summary>
    private async Task<JobEvidence> KeepAsync(StoredProof proof, CancellationToken ct)
    {
        await File.WriteAllTextAsync(Path.Combine(directory, JobFile.RawReport), proof.RawReport, ct).ConfigureAwait(false);
        return Known() with
        {
            RawReport = JobFile.RawReport,
            RawReportSha256 = Hashing.Sha256Hex(proof.RawReport),
            Verifier = Decision.ToFacts(LeanRunner.Decode(proof.RawReport)),
            FreshProof = false,
            ProvenIn = ProofStore.Origin,
            ProvenFor = proof.AssemblySha256,
            DurationMs = proof.DurationMs,
            CacheKey = CacheKey(),
        };
    }

    /// <summary>The evidence of a kept proof with what an earlier run found out about its branches.</summary>
    private JobEvidence Known()
    {
        var known = EarlierRun.Searched(earlier?.Evidence, _evidence);
        return _evidence with
        {
            Unreached = known?.Unreached,
            Searched = known?.Searched,
            Hints = _o.Hints && _plan.Program is { } program ? OpenQuestions.HintsOf(program, _plan.Threads?.Second, known?.Unreached ?? [], _image, _assemblyPath, _bound!) : null,
        };
    }

    /// <summary>A rule whose proof is run names the Lean that answered and the directory it reads.</summary>
    private JobEvidence? WithLean()
    {
        if (run.Lean is not { } lean)
        {
            // What has to be proven was decided before, from the same sources and bytes.
            return Fail(ResultStatus.Error, Codes.ToolFailure, $"The DLL '{_assemblyPath}' or '{ProofIndex.FileName}' changed during the verification. Verify again.");
        }

        if (lean.Tool is not { } tool)
        {
            _evidence = _evidence with { Tool = null };
            return Fail(ResultStatus.Error, lean.Version.Outcome == ToolOutcome.NotFound ? Codes.MissingComponent : Codes.ToolFailure, lean.Version.Diagnostic);
        }

        _evidence = _evidence with
        {
            Tool = tool with { SdkVersion = _evidence.Tool!.SdkVersion },
            ProofTreeSha256 = lean.ProofTree,
            ApplicationProofFiles = ProofDirectory.ApplicationProofFiles(_o.ProofRoot),
        };
        return null;
    }

    /// <summary>Examples and boundary values on the DLL.</summary>
    private async Task<JobEvidence?> ObserveAsync(CancellationToken ct)
    {
        if (_listed && kept?.Subject is { } previous && kept.HullSha256 == _evidence.HullSha256
            && previous.AssemblySha256 == _subject.AssemblySha256 && previous.References.SequenceEqual(_subject.References)
            && kept.Observations is not null && _o.Probe)
        {
            _evidence = _evidence with { Observations = kept.Observations, DurationMs = kept.DurationMs };
            return null;
        }

        if (!_o.Probe)
        {
            return null;
        }

        if (_listed && (_seen ?? run.Seen?.GetValueOrDefault(_evidence.HullSha256!)) is { } seen)
        {
            _evidence = _evidence with { Observations = seen };
            return null;
        }

        Task<Search> Observe(ProbeChildren? children) => _bound!.Target.IsScalar ? ObserveValuesAsync(children, ct) : ObserveObjectsAsync(children, ct);
        var (observations, divergence, end) = await (run.Probes is { } shared
            ? shared.ObserveAsync(Observe, s => s is { End: null, Divergence: null, Observations: { Counterexample: null, ExampleConflict: null } }) : Observe(null)).ConfigureAwait(false);
        if (observations is null)
        {
            return end;
        }

        _evidence = _evidence with { Observations = observations };
        if (ProbeImage.Note(Path.GetFileName(_assemblyPath), ImmutableCollectionsMarshal.AsArray(_image.Bytes)!, RuntimeInformation.ProcessArchitecture) is { } note)
        {
            run.Adapted.TryAdd(_assemblyPath, note);
        }

        if (divergence is not null)
        {
            return Fail(ResultStatus.Error, Codes.RuntimeDiverges, divergence);
        }

        if (observations.ExampleConflict is null && await CallViolationAsync(ct).ConfigureAwait(false) is { } violated)
        {
            return _evidence with { Observations = observations with { Counterexample = violated } };
        }

        // A refuted rule needs no proof attempt.
        return observations.Counterexample is not null || observations.ExampleConflict is not null ? _evidence : null;
    }

    /// <summary>
    /// An input tried with which a call violates its precondition (ADR-46). The prover finds and confirms it. A listed proof says that there is none, and such a rule starts no Lean.
    /// </summary>
    private async Task<Counterexample?> CallViolationAsync(CancellationToken ct)
    {
        if (_listed || _carried || _starts.Count == 0 || _plan.Asked is not { } hull)
        {
            return null;
        }

        using var asked = times.Phase(PhaseName.Question);
        var labels = new TokenLabels(_plan.Program!);
        var candidates = _starts.Take(SmallRanges.MaxCases).Select(s => Witness.Start(_bound!, _plan.Program!, s.Input, labels)).ToList();
        var bad = await run.Runner.FindCallAsync(_o.ProofRoot, Path.Combine(directory, JobFile.Call), LeanEmitter.BeforeTheorem(hull), _bound!.Id, _plan.Fuel, candidates, ct).ConfigureAwait(false);
        if (bad is null || _plan.Calls.FirstOrDefault(c => labels.Of(c.Token) == bad.Target).Rule is not { } called)
        {
            return null;
        }

        var input = _starts[bad.Index];
        var caller = _plan.Program!.Methods.First(m => labels.Of(m.Token) == bad.Caller).Token;
        var place = Hints.Places(_image, _assemblyPath, caller)(bad.Offset)?.Place;
        if (place is not null && caller == Token)
        {
            place = _source!.Invocations.FirstOrDefault(at => at.Line == place.Line && at.Column >= place.Column &&
                (at.Text == called.Target.Method || at.Text.EndsWith("." + called.Target.Method, StringComparison.Ordinal))) ?? place;
        }

        return new Counterexample { Args = input.Args, Actual = input.Actual, Source = "call-precondition", Leaves = place, FailedPrecondition = DescribeCall(called) };
    }

    private string DescribeCall(IrRule called)
    {
        var clauses = _inputs.Sources.TryGetValue(called.Id, out var source)
            ? source.Clauses.Where(s => s.Contains("Requires(", StringComparison.Ordinal) || s.Contains("State(", StringComparison.Ordinal))
            : [];
        return $"{called.Target.Method} ({string.Join(" and ", clauses)})";
    }

    private PipelineFailure OpenCalls(string detail = "")
    {
        var methods = _plan.Calls.Select(c => c.Rule.Target.Method).ToHashSet(StringComparer.Ordinal);
        var sites = _source!.Invocations.Where(at => methods.Contains(at.Text.Split('.').Last())).Take(2).ToList();
        var message = "Preconditions at calls remain open for " + string.Join(", ", _plan.Calls.Select(c => DescribeCall(c.Rule))) + "." + detail;
        // Do not attribute an unresolved path to a particular invocation when several could be reached.
        return new PipelineFailure(ResultStatus.Unknown, Codes.CallOpen, message) { CallSite = sites.Count == 1 ? sites[0] : null };
    }

    /// <summary>What the search saw, or the evidence with which the job ends without it.</summary>
    private readonly record struct Search(Observations? Observations, string? Divergence, JobEvidence? End);

    private Search Broken(string probeError)
    {
        // Also without a proof an error: a search that failed is not a search without a counterexample.
        var message = _plan.Hull is not null ? probeError : $"{probeError} No proof either: {_uncovered}";
        return new(null, null, _evidence with { Observations = new Observations { ProbeError = probeError }, Failure = new PipelineFailure(ResultStatus.Error, Codes.ToolFailure, message) });
    }

    /// <summary>
    /// The process ended at one input. The inputs before it can violate the rule, so they run again. That child marks its answer:
    /// a line that the method writes itself is not taken for a result.
    /// </summary>
    /// <param name="judge">Runs inputs in the given child and judges them; null if the answer is not complete.</param>
    private async Task<Search> EndedEarlyAsync<T>(IReadOnlyList<T> candidates, string probeError, int? endedAt, Func<T, string> shown, Func<IReadOnlyList<T>, ProbeChildren, Task<Observations?>> judge)
    {
        if (endedAt is not { } at)
        {
            return Broken(probeError);
        }

        if (at > 0)
        {
            using var own = new ProbeChildren(() => { });
            var observations = await judge([.. candidates.Take(at)], own).ConfigureAwait(false);
            if (observations is null)
            {
                return Broken(probeError);
            }

            if (observations.Counterexample is not null)
            {
                return new(observations, null, null);
            }
        }

        return Broken($"{probeError.TrimEnd('.', ' ')}. It was running the input ({shown(candidates[at])}).");
    }

    private Search Conflict(string conflict) => new(null, null, _evidence with { Observations = new Observations { ExampleConflict = conflict } });

    private List<string> TypeNames()
        => Prober.TypeNames(rule.Target.Signature).Select(n => _facts.Enums.ContainsKey(n) ? n : n == "System.Boolean" ? "Bool" : n["System.".Length..]).ToList();

    private Task<(IReadOnlyList<Prober.Outcome>? Outcomes, string? Error, int? EndedAt)> ExecuteAsync(IReadOnlyList<IReadOnlyList<string>> candidates, IReadOnlyDictionary<string, string?>? settings, ProbeChildren? children, CancellationToken ct)
    {
        var (_, _, declaringType, method) = MethodSignature.Parse(rule.Target.Signature, _facts.Enums);
        return Prober.ExecuteAsync(_assemblyPath, declaringType, method, TypeNames(), candidates, directory, _o.ProbeTimeout, ct, settings, _beside, children);
    }

    private async Task<Search> ObserveValuesAsync(ProbeChildren? children, CancellationToken ct)
    {
        if (Prober.UnreadableExample(_bound!.Target, rule.Examples) is { } unreadableExample)
        {
            return Conflict(unreadableExample);
        }

        // A rule without a contract ended above, so the types are known here.
        // The rule says nothing about other inputs, and a loop may never end for them.
        var candidates = Prober.Candidates(_bound, rule.Examples, members: Prober.Members(rule.Target.Signature, _facts.Enums), code: CodeConstants.Of(_image, Token, IrText.Written)).Where(c => Prober.InDomain(_bound, c)).ToList();
        _admitted = candidates.Select(c => new ObjectProber.Input([], [.. c])).ToList();
        var (outcomes, probeError, endedAt) = await times.InAsync(PhaseName.Probe, () => ExecuteAsync(candidates, null, children, ct)).ConfigureAwait(false);
        if (outcomes is null)
        {
            return await EndedEarlyAsync(candidates, probeError!, endedAt, c => string.Join(", ", c), async (before, own) =>
            {
                var (earlier, _, _) = await ExecuteAsync(before, null, own, ct).ConfigureAwait(false);
                return earlier is null ? null : Prober.Judge(_bound, _bound.Target.Parameters, _bound.Target.Returns, [], before, earlier, _source?.Throws);
            }).ConfigureAwait(false);
        }

        var observations = Prober.Judge(_bound, _bound.Target.Parameters, _bound.Target.Returns, rule.Examples, candidates, outcomes, _source?.Throws);
        _starts = _plan.Calls.Count == 0 ? [] : [.. candidates.Zip(outcomes, (args, outcome) => (new ObjectProber.Input([], [.. args]), args.ToList(), outcome.Text))];
        if (_plan.Hull is null || observations is not { Counterexample: null, ExampleConflict: null })
        {
            return new(observations, null, null);
        }

        var (optimised, optimisedError, _) = await times.InAsync(PhaseName.ProbeOptimised, () => ExecuteAsync(candidates, Prober.Optimised, children, ct)).ConfigureAwait(false);
        return optimised is null ? Broken(optimisedError!)
            : new(observations, Prober.Divergence(candidates.Select(c => string.Join(", ", c)), outcomes.Select(r => r.Text), optimised.Select(r => r.Text), Called), null);
    }

    private async Task<Search> ObserveObjectsAsync(ProbeChildren? children, CancellationToken ct)
    {
        if (rule.Examples.Count > 0)
        {
            return Conflict("An example cannot name objects; examples are possible only for methods on bool, integers and enums.");
        }

        if (_plan.Program is not { } program)
        {
            // Outside the model nobody knows which fields the method reads, so no input could be named.
            return new(null, null, Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, _uncovered));
        }

        var names = (_bound!.Target.IsInstance ? This : []).Concat(_source!.ParameterNames ?? _bound.Target.Declared.Select((_, i) => $"argument {i + 1}")).ToList();
        var candidates = ObjectProber.Candidates(_bound, program, names, code: CodeConstants.Of(_image, Token, IrText.Written));
        _admitted = candidates.Select(c => c.Input).ToList();
        var (outputs, probeError, endedAt) = await times.InAsync(PhaseName.Probe, () => ObjectProber.ExecuteAsync(_assemblyPath, Token, program, candidates, directory, _o.ProbeTimeout, ct, beside: _beside, children: children)).ConfigureAwait(false);
        if (outputs is null)
        {
            return await EndedEarlyAsync(candidates, probeError!, endedAt, ObjectProber.Shown, async (before, own) =>
            {
                var (earlier, _, _) = await ObjectProber.ExecuteAsync(_assemblyPath, Token, program, before, directory, _o.ProbeTimeout, ct, beside: _beside, children: own).ConfigureAwait(false);
                return earlier is null ? null : ObjectProber.Judge(_bound, names, _source.Postconditions, _source.Trace, before, earlier, _source.Throws);
            }).ConfigureAwait(false);
        }

        var observations = ObjectProber.Judge(_bound, names, _source.Postconditions, _source.Trace, candidates, outputs, _source.Throws);
        _starts = _plan.Calls.Count == 0 ? [] : [.. candidates.Zip(outputs).Where(pair => pair.Second.Built)
            .Select(pair => (pair.First.Input, new List<string> { ObjectProber.Shown(pair.First) }, ObjectProber.Shown(pair.Second)))];
        if (_plan.Hull is null || observations.Counterexample is not null)
        {
            return new(observations, null, null);
        }

        var (optimised, optimisedError, _) = await times.InAsync(PhaseName.ProbeOptimised, () => ObjectProber.ExecuteAsync(_assemblyPath, Token, program, candidates, directory, _o.ProbeTimeout, ct, Prober.Optimised, _beside, children)).ConfigureAwait(false);
        return optimised is null ? Broken(optimisedError!)
            : new(observations, Prober.Divergence(candidates.Select(ObjectProber.Shown), outputs.Select(ObjectProber.Shown), optimised.Select(ObjectProber.Shown), Called), null);
    }

    /// <summary>The end of a rule for which there is no proof file, and of one whose proof is recorded.</summary>
    private JobEvidence? WithoutProver()
    {
        if (_plan.Hull is null)
        {
            // Where the method only calls itself, nothing but the missing proof of the method stands in the way.
            if (_plan.Unsupported is null && _plan.Calls.Any(c => c.Rule.Id != rule.Id))
            {
                return _evidence with { Failure = OpenCalls(" " + _uncovered) };
            }

            return _plan.Unsupported is null ? Fail(ResultStatus.Unknown, Codes.ProofOpen, _uncovered) : Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, _uncovered);
        }

        if (!_listed)
        {
            return null;
        }

        if (_evidence.Observations is { } observed)
        {
            run.Seen?.TryAdd(_evidence.HullSha256!, observed);
        }

        return Known() with { FreshProof = false, ProvenIn = ProofIndex.FileName, CacheKey = CacheKey() };
    }

    /// <summary>Has Lean read the whole proof, or only what carries a kept one over to the tokens of this DLL.</summary>
    private Task<ToolCall<LeanCheck>> CheckAsync(string? module, CancellationToken ct) => _carried
        ? run.Runner.CheckAsync(_o.ProofRoot, Path.Combine(directory, JobFile.Carried), LeanEmitter.CarriedTheorem(rule.Id), ct, module)
        : run.Runner.CheckAsync(_o.ProofRoot, Path.Combine(directory, JobFile.Hull), LeanEmitter.HullTheorem(rule.Id), ct, module);

    private async Task<JobEvidence> ProveAsync(EarlyCheck early, CancellationToken ct)
    {
        var module = _o.SecondKernel ? Path.Combine(directory, JobFile.Module) : null;
        using var named = run.Proving.Enter(rule.Title);
        var verified = await times.InAsync(PhaseName.Lean, () => early.Result ?? CheckAsync(module, ct)).ConfigureAwait(false);
        if (verified.Value is { } check)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, JobFile.RawReport), check.Raw, ct).ConfigureAwait(false);
            _evidence = _evidence with { RawReport = JobFile.RawReport, RawReportSha256 = Hashing.Sha256Hex(check.Raw) };
        }

        if (verified.Process is { Started: true, StandardError.Length: > 0 } process)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, JobFile.StandardError), process.StandardError, ct).ConfigureAwait(false);
        }

        // The time limit is for the proof. All questions about what it left open share another one.
        var budget = new LeanBudget(1000L * LeanBudget.ForQuestions((int)_o.Timeout.TotalSeconds));
        if (verified.Value is null)
        {
            var code = verified.Outcome switch
            {
                ToolOutcome.TimedOut => Codes.Timeout,
                ToolOutcome.InvalidReport => Codes.ReportInvalid,
                _ => Codes.ToolFailure,
            };
            if (verified.Outcome != ToolOutcome.TimedOut)
            {
                return Fail(RunDecisions.WithoutAnswer(verified.Outcome), code, verified.Diagnostic);
            }

            SayOpen();
            _evidence = _evidence with { Open = await times.InAsync(PhaseName.OpenParts, () => new OpenQuestions(run, Planned).UndecidedAsync(budget, ct)).ConfigureAwait(false) };
            return Fail(ResultStatus.Unknown, code, $"The proof did not end within {_o.Timeout.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)} s.");
        }

        var report = verified.Value.Report;
        if (_carried && report.Verified)
        {
            // The store holds reports about whole proofs only, so nothing is put there.
            return Known() with { FreshProof = false, ProvenIn = ProofIndex.FileName, CacheKey = CacheKey(), Verifier = Decision.ToFacts(report), CarriedSha256 = Hashing.Sha256Hex(_plan.Carried!) };
        }

        if (!report.Verified && await SuggestedAsync(budget, ct).ConfigureAwait(false) is { } refuted)
        {
            return refuted;
        }

        // Lean ended without a verdict. Only after the question: an input that refutes the rule on the DLL counts, whatever became of the proof.
        if (verified.Outcome != ToolOutcome.Ok)
        {
            return Fail(RunDecisions.WithoutAnswer(verified.Outcome), Codes.ToolFailure, verified.Diagnostic);
        }

        if (report.Verified && run.Seen is null)
        {
            // The next edit and the next build of this user find it. A store that takes nothing costs time and is no matter of this build.
            _ = run.Store?.Put(Expected, verified.Value.Raw, _o.RunId, _facts.Sha256, (long)verified.Process!.Elapsed.TotalMilliseconds, _evidence.Observations);
        }

        if (report.Verified && module is not null)
        {
            (_accepted, AsksKernel) = (_evidence, true);
        }

        await ExplainAsync(report, budget, ct).ConfigureAwait(false);
        return _evidence with
        {
            Verifier = Decision.ToFacts(report),
            // This is the proof that Lean accepted in this run. A proof kept from an earlier one never gets here.
            FreshProof = report.Verified ? true : null,
            CacheKey = CacheKey(),
        };
    }

    /// <summary>
    /// The search found nothing and neither did the prover. A solver may know an input that ties the parameters together; the DLL decides whether it counts.
    /// </summary>
    private async Task<JobEvidence?> SuggestedAsync(LeanBudget budget, CancellationToken ct)
    {
        if (!_o.Probe || _plan.Strategy != ProofPlan.ProgramStrategy || !_bound!.Target.IsScalar || LeanEmitter.Asks(_bound) || _plan.Loops is not null)
        {
            return null;
        }

        using var asked = times.Phase(PhaseName.Question);
        var question = Path.Combine(directory, JobFile.Question);
        try
        {
            await File.WriteAllTextAsync(question, LeanEmitter.Question(_plan.Asked!), ct).ConfigureAwait(false);
            var answer = Prober.Suggested(await run.Runner.AskAsync(_o.ProofRoot, question, ct, budget).ConfigureAwait(false), _bound.Target.Declared);
            if (answer is null || !Prober.InDomain(_bound, answer))
            {
                return null;
            }

            var (outcomes, _, _) = await ExecuteAsync([answer], null, null, ct).ConfigureAwait(false);
            return outcomes is not null && Prober.Judge(_bound, _bound.Target.Parameters, _bound.Target.Returns, [], [answer], outcomes).Counterexample is { } found
                ? _evidence with { Observations = _evidence.Observations! with { CandidatesTried = _evidence.Observations.CandidatesTried + 1, InDomain = _evidence.Observations.InDomain + 1, Counterexample = found with { Source = "sat-solver" } } }
                : null;
        }
        finally
        {
            File.Delete(question);
        }
    }

    /// <summary>Whether the second kernel is to check this proof as well.</summary>
    public bool AsksKernel { get; private set; }

    /// <summary>What the second kernel is asked about this rule after all proofs. Null if this run does not ask it, or if Lean did not accept the proof.</summary>
    public KernelQuestion? Kernel => !AsksKernel ? null
        : new(new KernelProof(rule.Id, SecondKernelCheck.Shown(LeanEmitter.HullTheorem(rule.Id), _plan.Threads?.Order is not null), LeanEmitter.Challenge(_plan.Asked!)), Expected);

    /// <summary>The evidence with the answer to <see cref="Kernel"/>.</summary>
    /// <param name="evidence">What <see cref="RunAsync"/> returned.</param>
    /// <param name="profileDirectory">Where the answers are written.</param>
    public async Task<JobEvidence> CheckedAsync(JobEvidence evidence, ToolCall<KernelReport> second, string profileDirectory, CancellationToken ct)
    {
        if (second.Value is not { } answer)
        {
            // Without an answer there is no result, and nothing is said about the code.
            return _accepted! with { DurationMs = evidence.DurationMs, Failure = new PipelineFailure(RunDecisions.WithoutAnswer(second.Outcome), second.Outcome == ToolOutcome.TimedOut ? Codes.Timeout : Codes.ToolFailure, second.Diagnostic) };
        }

        return evidence with
        {
            SecondKernel = new SecondKernelCheck { Name = answer.Name, Version = answer.Version, Exporter = answer.Exporter, ExitCode = answer.ExitCode, AnswerSha256 = await EvidenceStore.WriteAnswerAsync(profileDirectory, answer.Output, ct).ConfigureAwait(false) },
            Definitions = answer.Definitions is { } compared
                ? new DefinitionsCheck { Name = compared.Name, ExitCode = compared.ExitCode, AnswerSha256 = await EvidenceStore.WriteAnswerAsync(profileDirectory, compared.Output, ct).ConfigureAwait(false) } : null,
        };
    }

    /// <summary>What there is to say besides the verdict: which part of an open rule is open, and what a finished proof tells about the code.</summary>
    private async Task ExplainAsync(VerifyReport report, LeanBudget budget, CancellationToken ct)
    {
        if (report is { Verified: false, FailureKind: "unsolved-goal" or "elaboration-error" })
        {
            if (_plan.Calls.Count > 0 && report.FailureMessage?.Contains("CallsHold", StringComparison.Ordinal) == true)
            {
                _evidence = _evidence with { Failure = OpenCalls() };
            }

            SayOpen();
            _evidence = _evidence with { Open = await times.InAsync(PhaseName.OpenParts, () => new OpenQuestions(run, Planned).OpenPartsAsync(budget, ct)).ConfigureAwait(false) };
        }

        if (report.Verified && _plan.Program is { } program)
        {
            _evidence = _evidence with
            {
                Searched = OpenQuestions.Explains(_bound!) ? new OpenQuestions(run, Planned).Branches().Count == 0 : null,
                Hints = _o.Hints ? OpenQuestions.HintsOf(program, _plan.Threads?.Second, [], _image, _assemblyPath, _bound!) : null,
            };
        }
    }

    /// <summary>What to ask after all proofs: which branches of this proven method are never taken.</summary>
    public BranchQuestion Unreached() => new OpenQuestions(run, Planned).Unreached(_bound!, _admitted);

    /// <summary>The evidence with the answer to <see cref="Unreached"/>.</summary>
    /// <param name="evidence">What <see cref="RunAsync"/> returned, with <c>Searched</c> false.</param>
    /// <param name="unreached">Null: there was no time for an answer, and the evidence stays as it is.</param>
    public JobEvidence Searched(JobEvidence evidence, IReadOnlyList<int>? unreached)
        => unreached is null ? evidence : evidence with
        {
            Searched = true,
            Unreached = unreached.Count > 0 ? [.. unreached] : null,
            Hints = OpenQuestions.HintsOf(_plan.Program!, _plan.Threads?.Second, unreached, _image, _assemblyPath, _bound!),
        };

    /// <summary>The questions take time, and the diagnostic comes at the end of the run.</summary>
    private void SayOpen() => run.Say($"Selvage: {rule.Title} is not proven; asking which part is open.");

    private string CacheKey() => Hashing.CacheKey(new Dictionary<string, string>
    {
        ["assembly"] = _facts.Sha256,
        ["signature"] = rule.Target.Signature,
        ["hull"] = _evidence.HullSha256!,
        ["proofs"] = _evidence.ProofTreeSha256 ?? "",
        ["lean"] = _evidence.Tool!.LeanToolchain,
        ["sdk"] = _evidence.Tool!.SdkVersion ?? "",
        ["selvage"] = _evidence.Tool.SelvageVersion,
        ["profile"] = profile,
    });
}
