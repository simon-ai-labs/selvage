namespace Selvage.Evidence;

/// <summary>A piece of evidence with its original report, as read from the artifact directory.</summary>
public sealed record EvidenceBundle(JobEvidence Evidence, string? RawReportText, string? Location = null)
{
    /// <summary>What the second kernel printed. Null if the evidence names no answer, or if its file is missing.</summary>
    public string? KernelAnswer { get; init; }

    /// <summary>What the comparison of the definitions printed. Null as for the second kernel.</summary>
    public string? DefinitionsAnswer { get; init; }
}

/// <summary>The proof file a rule must have, derived anew from contract and delivered bytes: its theorem, the digest of the text, and the digest that it makes Lean print.</summary>
public sealed record ExpectedProof(string Theorem, string HullSha256, string ProofSha256)
{
    public bool Listed { get; init; }

    /// <summary>The digest of the part about the program without the tokens of the DLL (ADR-68), if the file has one.</summary>
    public string? PortableSha256 { get; init; }

    /// <summary>The file that carries a kept proof about this program over to the bytes of the DLL. It counts only if the digest of the part is listed.</summary>
    public ExpectedProof? Carried { get; init; }

    /// <summary>Whether the theorem says only: if the rule holds for the program without tokens, it holds for the bytes of the DLL.</summary>
    public bool Carries { get; init; }

    /// <summary>The DLLs next to the delivered one whose enums the statement speaks about: file name to SHA-256.</summary>
    public IReadOnlyDictionary<string, string> References { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether the statement is the one about exceptions.</summary>
    public bool Throws { get; init; }

    /// <summary>Whether the statement must include preconditions at calls.</summary>
    public bool Calls { get; init; }

    /// <summary>Whether the proof file also proves that the rule holds although other threads write (ADR-47).</summary>
    public bool Independent { get; init; }

    /// <summary>Whether the rule is about the model of a single method, which has no memory that another thread could change.</summary>
    public bool WithoutMemory { get; init; }

    /// <summary>The statement Lean has to print.</summary>
    public string Statement
    {
        get
        {
            var space = Theorem[..Theorem.LastIndexOf('.')];
            string Rule(string of) => $"{of}.contract.{(Throws ? "Throwing" : "Obligation")}{(Calls ? "WithCalls" : "")}{(Throws ? $" {of}.asked" : "")}{(Calls ? $" {of}.calls" : "")} {of}.Extracted.body";
            return $"{Theorem} : {(Carries ? Rule(space + ".Portable") + " → " : "")}{Rule(space)}";
        }
    }
}

/// <summary>Independently gathered expected values against which every piece of evidence is checked.</summary>
public sealed record ReleaseExpectations
{
    /// <summary>Digests of the DLLs actually to be delivered: assembly name without extension to SHA-256.</summary>
    public required IReadOnlyDictionary<string, string> DeliveredAssemblies { get; init; }

    /// <summary>
    /// The delivered assemblies that carry native code besides their IL. The runtime runs that code, and no proof speaks about it.
    /// </summary>
    public required IReadOnlySet<string> NativeCode { get; init; }

    /// <summary>Digests of the bound references (file name to SHA-256). Empty: references are not checked.</summary>
    public IReadOnlyDictionary<string, string> References { get; init; } = new Dictionary<string, string>();
    public required ToolchainLock Lock { get; init; }
    public string? SelvageVersion { get; init; }

    /// <summary>Digest per rule of the currently bound contract representation.</summary>
    public required IReadOnlyDictionary<string, string> ContractDigests { get; init; }

    /// <summary>
    /// Per rule the proof file that Selvage generates for the current contract and the delivered bytes.
    /// A rule without an entry cannot be proven.
    /// </summary>
    public required IReadOnlyDictionary<string, ExpectedProof> ExpectedProofs { get; init; }

    /// <summary>True: a proof counts only if a second kernel accepted it as well (ADR-11).</summary>
    public bool SecondKernel { get; init; }

    /// <summary>True: a proof counts only if the definitions behind its statement were compared with those of this version (ADR-56).</summary>
    public bool Definitions { get; init; }

    /// <summary>The signatures whose contract a person has approved, if every rule needs that; without any approval it is empty. Null: it is not demanded.</summary>
    public IReadOnlySet<string>? ApprovedSignatures { get; init; }

    /// <summary>Errors found while reading declared inputs, each starting with its code. They refuse the release.</summary>
    public IReadOnlyList<string> InputProblems { get; init; } = [];

    /// <summary>The assemblies whose DLL is the optimised form of a build without Optimize (ADR-41). The messages say so, because another DLL of that name lies in the output directory.</summary>
    public IReadOnlySet<string> OptimisedForms { get; init; } = new HashSet<string>();

    /// <summary>The rules that start from the rule of a class, each with those of the constructors and methods that have to keep it (ADR-66).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RestsOn { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Whether a proof of the local store may count (ADR-50): only for the optimised form of a build that is not delivered, and never beside a second kernel.</summary>
    public bool LocalProofs { get; init; }

    /// <summary>Digest of the proof tree that is to be released, compared for every rule with a report of Lean. Null: not checked.</summary>
    public string? ProofTreeSha256 { get; init; }
}

/// <summary>
/// The required-versus-actual comparison (LS-18, section 25). It demands every rule of the required set and binds the
/// verdict to method signature, target profile, proof theorem, toolchain state and delivered bytes.
/// Pure function: no files, no processes, no network.
/// </summary>
public static class ReleaseEvaluator
{
    /// <param name="decodeRaw">Decodes an original report afresh. Null or an exception means invalid format.</param>
    public static ResultDocument Evaluate(
        Catalog catalog,
        string profile,
        ReleaseExpectations expectations,
        IReadOnlyList<EvidenceBundle> bundles,
        Func<string, VerifierFacts?> decodeRaw)
    {
        var problems = new List<string>(expectations.InputProblems);
        var notes = new List<string>();
        var results = new List<RuleResult>();
        if (!catalog.Profiles.TryGetValue(profile, out var catalogProfile))
        {
            problems.Add($"{Codes.CatalogInvalid}: Profile '{profile}' is not defined in the catalog.");
        }

        var required = CatalogLoader.RequiredSet(catalog, profile);
        if (required.Count == 0)
        {
            problems.Add($"{Codes.CatalogInvalid}: The required set for profile '{profile}' is empty. An empty check is not a release.");
        }

        var requiredIds = required.Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var stray in bundles.Where(b => b.Evidence.Profile == profile && !requiredIds.Contains(b.Evidence.Rule)))
        {
            notes.Add($"Evidence for {stray.Evidence.Rule} does not belong to the required set and is ignored.");
        }

        foreach (var (rule, _) in required)
        {
            var matching = bundles.Where(b => b.Evidence.Rule == rule.Id && b.Evidence.Profile == profile).ToList();
            results.Add(matching.Count switch
            {
                0 => ResultOf(rule, profile, ResultStatus.Error, Codes.MissingResult, "There is no result for this required rule."),
                1 => EvaluateRule(new Case(catalog, rule, profile, catalogProfile, expectations, matching[0]), decodeRaw),
                _ => ResultOf(rule, profile, ResultStatus.Error, Codes.MissingResult, $"There are {matching.Count} results for this required rule; the assignment is ambiguous."),
            } with
            { OptimisedForm = expectations.OptimisedForms.Contains(rule.Target.Assembly) });
        }

        // A fact that one method breaks is no fact for any other. What was proven from it stays open.
        var broken = required.Select(r => r.Rule).Zip(results).Where(r => r.Second.Status != ResultStatus.Proven).ToDictionary(r => r.First.Id, r => r.First.Target.Signature, StringComparer.Ordinal);
        var proven = results.Where(r => r.Status == ResultStatus.Proven).Select(r => r.Rule).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < required.Count; i++)
        {
            if (proven.Contains(results[i].Rule) && expectations.RestsOn.TryGetValue(results[i].Rule, out var keepers) && keepers.FirstOrDefault(k => !proven.Contains(k)) is { } open)
            {
                results[i] = results[i] with
                {
                    Status = ResultStatus.Unknown,
                    Level = EvidenceLevel.None,
                    Code = Codes.ClassRuleOpen,
                    Reason = "The proof starts from Spec.Always of the class, and " + (broken.TryGetValue(open, out var method) ? $"'{method}' is not proven to keep it." : "a method that has to keep it has no result."),
                };
            }
        }

        var exit = problems.Count > 0 ? ExitCodes.TechnicalError : ExitCodes.From(results.Select(r => r.Status));

        return new ResultDocument
        {
            Schema = ResultDocument.SchemaId,
            CatalogVersion = catalog.CatalogVersion,
            Profile = profile,
            ExitCode = exit,
            Released = ReleaseDecisions.Releases(exit, results.Count, results.Count(r => r.Status == ResultStatus.Proven)),
            Results = results,
            Problems = problems,
            Notes = notes,
        };
    }

    /// <summary>Where the evidence says that the proof comes from. Each of them has checks of its own.</summary>
    private enum ClaimedOrigin { Fresh, Listed, Carried, Stored }

    /// <summary>Null means that the fields contradict each other. That is refused where the claim is judged, so the earlier checks keep their say.</summary>
    private static ClaimedOrigin? OriginOf(JobEvidence e) => (e.ProvenIn, e.CarriedSha256) switch
    {
        (null, null) => ClaimedOrigin.Fresh,
        ("selvage.proofs.json", null) => ClaimedOrigin.Listed,
        ("selvage.proofs.json", not null) => ClaimedOrigin.Carried,
        (JobEvidence.LocalStore, null) => ClaimedOrigin.Stored,
        _ => null,
    };

    /// <summary>One required rule with its evidence, and what it is compared with.</summary>
    private sealed record Case(Catalog Catalog, CatalogRule Rule, string Profile, CatalogProfile? CatalogProfile, ReleaseExpectations Expectations, EvidenceBundle Bundle)
    {
        public JobEvidence Evidence => Bundle.Evidence;

        public RuleResult Result(ResultStatus status, string code, string reason) => ResultOf(Rule, Profile, status, code, reason, Evidence, Bundle.Location);

        public RuleResult Error(string code, string reason) => Result(ResultStatus.Error, code, reason);
    }

    /// <summary>The order of the checks. The first one that refuses decides the code and the message.</summary>
    private static RuleResult EvaluateRule(Case c, Func<string, VerifierFacts?> decodeRaw)
    {
        if ((Record(c) ?? Statement(c) ?? WithoutVerifier(c) ?? Subject(c) ?? References(c) ?? Toolchain(c) ?? Observed(c) ?? Kept(c)) is { } refused)
        {
            return refused;
        }

        var (facts, unread) = Report(c, decodeRaw);
        if (unread is not null)
        {
            return unread;
        }

        if (c.Evidence.Failure is not null)
        {
            return c.Error(Codes.EvidenceTampered, "The evidence names a failure and a successful check at the same time.");
        }

        // The expected proof file comes from the contract and the delivered bytes, never from the evidence.
        if (!c.Expectations.ExpectedProofs.TryGetValue(c.Rule.Id, out var expected))
        {
            return c.Error(Codes.StatementMismatch, "Selvage generates no proof for this rule and the delivered method; the evidence cannot belong to it.");
        }

        return KeptFile(c, expected) ?? ProofFile(c, facts, expected) ?? Origin(c) ?? Axioms(c, facts) ?? SecondKernel(c, expected)
            ?? Definitions(c, expected) ?? Domain(c, facts) ?? Level(c) ?? Approval(c) ?? Proven(c, facts, expected);
    }

    /// <summary>Whether the evidence can be read as what it says it is: its schema, the state of the catalog and a failure that names a verdict of its own.</summary>
    private static RuleResult? Record(Case c)
    {
        var e = c.Evidence;
        if (e.Schema != JobEvidence.SchemaId)
        {
            return c.Error(Codes.ReportInvalid, $"Unknown evidence schema '{e.Schema}'.");
        }

        if (e.CatalogVersion != c.Catalog.CatalogVersion || e.ContractVersion != c.Rule.ContractVersion)
        {
            return c.Error(Codes.EvidenceTampered, "The evidence was produced against a different catalog state or contract version and is stale.");
        }

        // A failure names one of the three states without a verdict. Anything else, above all "proven", is no failure.
        if (e.Failure is { } stated && (!ReleaseDecisions.IsWithoutVerdict(stated.Status)
            || string.IsNullOrWhiteSpace(stated.Code) || string.IsNullOrWhiteSpace(stated.Message)))
        {
            return c.Error(Codes.ReportInvalid, "The failure record of the evidence is incomplete or contradictory.");
        }

        return null;
    }

    /// <summary>The evidence must concern the statement approved in the catalog.</summary>
    private static RuleResult? Statement(Case c)
    {
        var e = c.Evidence;
        if (e.StatementKind != c.Rule.Statement.Kind)
        {
            return c.Error(Codes.StatementMismatch, "The kind of the required statement differs from the catalog.");
        }

        if (c.Rule.Statement.Kind == "contract")
        {
            if (!c.Expectations.ContractDigests.TryGetValue(c.Rule.Id, out var current))
            {
                return c.Error(Codes.ContractMissing, "The contract project does not contain this rule. Deleting a rule is an error of its own.");
            }

            if (current != c.Rule.Statement.ContractSha256)
            {
                return c.Error(Codes.ContractMismatch, "The contract in the contract project differs from the approved version in the catalog. Every change to the statement needs a new business approval.");
            }

            if (e.ContractSha256 != c.Rule.Statement.ContractSha256)
            {
                return c.Error(Codes.StatementMismatch, "The evidence was produced for a different version of the contract.");
            }
        }
        else if (e.StatementDefinition != c.Rule.Statement.Definition)
        {
            return c.Error(Codes.StatementMismatch, "The evidence concerns a different named required statement.");
        }

        if (e.ProofModule != c.Rule.Proof.Module || e.ProofTheorem != c.Rule.Proof.Theorem)
        {
            return c.Error(Codes.StatementMismatch, "The evidence uses a different proof lemma than the one assigned in the catalog.");
        }

        return null;
    }

    /// <summary>Failures before the verifier (resolution, extraction, policy).</summary>
    private static RuleResult? WithoutVerifier(Case c)
    {
        var e = c.Evidence;
        if (e.Failure is { Status: ResultStatus.Error or ResultStatus.Unsupported } failure)
        {
            return c.Result(failure.Status, failure.Code, failure.Message);
        }

        return null;
    }

    /// <summary>Binding to the delivered bytes.</summary>
    private static RuleResult? Subject(Case c)
    {
        var e = c.Evidence;
        if (e.Subject is not { } subject)
        {
            return c.Error(Codes.SubjectMismatch, "The evidence names no identity of the checked artifact.");
        }

        if (subject.Signature != c.Rule.Target.Signature || subject.AssemblyName != c.Rule.Target.Assembly)
        {
            return c.Error(Codes.SubjectMismatch, "The evidence concerns a different method than the one fixed in the catalog.");
        }

        if (!c.Expectations.DeliveredAssemblies.TryGetValue(subject.AssemblyName, out var delivered))
        {
            return c.Error(Codes.SubjectMismatch, $"There is no delivery digest for the assembly {subject.AssemblyName}.");
        }

        if (c.Expectations.NativeCode.Contains(subject.AssemblyName))
        {
            return c.Error(Codes.NativeCode, "The delivered DLL contains native code (ReadyToRun or mixed mode). The runtime runs that code; the proof is about the IL.");
        }

        if (!string.Equals(delivered, subject.AssemblySha256, StringComparison.Ordinal))
        {
            return c.Error(Codes.SubjectMismatch, "The identity of the delivered DLL differs: the evidence holds for different bytes.");
        }

        if (c.CatalogProfile is not null && (subject.TargetFramework != c.CatalogProfile.TargetFramework
            || !string.Equals(subject.Configuration, c.CatalogProfile.Configuration, StringComparison.OrdinalIgnoreCase)))
        {
            return c.Error(Codes.ProfileMismatch, $"The artifact is {subject.TargetFramework}/{subject.Configuration}, the profile requires {c.CatalogProfile.TargetFramework}/{c.CatalogProfile.Configuration}. Debug stands for every DLL that was compiled without Optimize, whatever the configuration is called.");
        }

        return null;
    }

    /// <summary>Binding to the DLLs beside it. The subject is there, or nothing gets here.</summary>
    private static RuleResult? References(Case c)
    {
        var e = c.Evidence;
        foreach (var reference in c.Expectations.References)
        {
            if (!e.Subject!.References.TryGetValue(reference.Key, out var bound))
            {
                return c.Error(Codes.SubjectMismatch, $"The digest of the bound reference {reference.Key} is missing from the evidence.");
            }

            if (bound != reference.Value)
            {
                return c.Error(Codes.SubjectMismatch, $"The bound reference {reference.Key} was swapped.");
            }
        }

        return null;
    }

    /// <summary>The state of the tools, and that Selvage wrote the proof itself.</summary>
    private static RuleResult? Toolchain(Case c)
    {
        var e = c.Evidence;
        if (e.Tool is not { } tool)
        {
            return c.Error(Codes.ToolchainMismatch, "The evidence names no toolchain state.");
        }

        if (tool.LeanToolchain != c.Expectations.Lock.LeanToolchain)
        {
            return c.Error(Codes.ToolchainMismatch, "The evidence was produced with a toolchain state other than the pinned one.");
        }

        if (!c.Expectations.Lock.VerifierSdk.Accepts(tool.SdkVersion))
        {
            return c.Error(Codes.ToolchainMismatch, $"The evidence was produced with .NET SDK {tool.SdkVersion ?? "(not recorded)"}; the toolchain lock pins {c.Expectations.Lock.VerifierSdk.Version} (rollForward {c.Expectations.Lock.VerifierSdk.RollForward}).");
        }

        if (c.Expectations.ProofTreeSha256 is { } tree && (e.Verifier is not null || c.Bundle.RawReportText is not null) && tree != e.ProofTreeSha256)
        {
            return c.Error(Codes.EvidenceTampered, "The proof tree of the evidence does not match the state to be released.");
        }

        // Application-specific proof files are not an admissible way to obtain evidence.
        if (e.ApplicationProofFiles is > 0)
        {
            return c.Error(Codes.ProofPolicy, $"The proof directory contains {e.ApplicationProofFiles} application-specific Lean files. Selvage generates every proof itself; handwritten proofs are not allowed.");
        }

        return null;
    }

    /// <summary>Observations on the DLL: a confirmed deviation refutes the rule.</summary>
    private static RuleResult? Observed(Case c)
    {
        var e = c.Evidence;
        if (e.Observations?.ExampleConflict is { } conflict)
        {
            return c.Error(Codes.WitnessMissing, "Business case and contract contradict each other: " + conflict);
        }

        if (e.Observations?.Counterexample is { } counterexample)
        {
            if (counterexample is { Source: "call-precondition", FailedPrecondition: { } failed })
            {
                return c.Result(ResultStatus.Refuted, Codes.CallRefuted,
                    $"Input ({string.Join(", ", counterexample.Args)}) violates the precondition of {failed}.") with
                { Counterexample = counterexample };
            }

            var code = counterexample.Source == "catalog-example" ? Codes.ExampleViolated : Codes.Refuted;
            var expected = counterexample.Expected is not { } wanted ? counterexample.Violated is null ? "the postcondition" : "what " + counterexample.Violated.Text + " says"
                : wanted.StartsWith(Counterexample.Throw, StringComparison.Ordinal) ? Counterexample.Wanted(wanted) : "value " + wanted;
            return c.Result(ResultStatus.Refuted, code,
                $"Input ({string.Join(", ", counterexample.Args)}): expected {expected}, {Counterexample.Subject(c.Expectations.OptimisedForms.Contains(c.Rule.Target.Assembly))} {Counterexample.Does(counterexample.Actual)}.") with
            { Counterexample = counterexample };
        }

        return null;
    }

    /// <summary>What a proof that Lean did not check in this run may claim at all.</summary>
    private static RuleResult? Kept(Case c)
    {
        var e = c.Evidence;
        // This one asks for the name alone, so that a proof of the store that also claims to be carried over is refused here as well.
        if (e.ProvenIn == JobEvidence.LocalStore && (!c.Expectations.LocalProofs || e.SecondKernel is not null || e.Tool!.SelvageVersion != c.Expectations.SelvageVersion))
        {
            return c.Error(Codes.EvidenceTampered, "A proof of the local proof store does not count here. Only a build without Optimize may use one, for the same version of Selvage and without a second kernel.");
        }

        if (OriginOf(e) is ClaimedOrigin.Listed
            && (e.FreshProof != false || e.ProvenFor is not null || e.RawReport is not null || e.RawReportSha256 is not null
                || c.Bundle.RawReportText is not null || e.Verifier is not null || e.SecondKernel is not null || e.Definitions is not null || e.ProofTreeSha256 is not null))
        {
            return c.Error(Codes.EvidenceTampered, "A kept proof cannot claim a verifier report, a proof directory or a previous DLL.");
        }

        return null;
    }

    /// <summary>The original report: present, unchanged, decodable and consistent with the normalized fields. A proof kept by the file has none, and then both are null.</summary>
    private static (VerifierFacts? Facts, RuleResult? Refused) Report(Case c, Func<string, VerifierFacts?> decodeRaw)
    {
        var e = c.Evidence;
        if (OriginOf(e) is ClaimedOrigin.Listed)
        {
            return (null, null);
        }

        if (e.Verifier is not { } normalized || c.Bundle.RawReportText is null || e.RawReportSha256 is null)
        {
            return (null, e.Failure is { } open
                ? AtClause(c.Result(open.Status, open.Code, open.Message + Undecided(e)), e) with
                {
                    // With a proof file its time was used up, without one the method is not covered. A rule that names a statement has no proof file either, and nothing about the method helps there.
                    Cause = open.Status != ResultStatus.Unknown || open.Code == Codes.ClassRuleOpen ? null : e.HullSha256 is not null ? OpenCause.Budget : e.StatementKind == "contract" ? OpenCause.Uncovered : null,
                }
                : c.Error(Codes.MissingResult, "The verifier's original report is missing."));
        }

        if (Hashing.Sha256Hex(c.Bundle.RawReportText) != e.RawReportSha256)
        {
            return (null, c.Error(Codes.EvidenceTampered, "The original report was changed after the check."));
        }

        VerifierFacts? decoded;
        try
        {
            decoded = decodeRaw(c.Bundle.RawReportText);
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return (null, c.Error(Codes.ReportInvalid, "Invalid report format: " + ex.Message));
        }

        if (decoded is null)
        {
            return (null, c.Error(Codes.ReportInvalid, "Invalid report format from the verifier."));
        }

        if (decoded.Verified != normalized.Verified || decoded.Theorem != normalized.Theorem
            || !decoded.Axioms.SequenceEqual(normalized.Axioms) || decoded.ProofSha256 != normalized.ProofSha256 || decoded.Satisfiable != normalized.Satisfiable || decoded.Independent != normalized.Independent)
        {
            return (null, c.Error(Codes.EvidenceTampered, "Normalized fields and original report do not match."));
        }

        return decoded.Verified ? (decoded, null) : (null, NotVerified(c, decoded));
    }

    /// <summary>Lean did not accept the proof. That leaves the rule open, unless the tool failed.</summary>
    private static RuleResult NotVerified(Case c, VerifierFacts decoded)
    {
        var e = c.Evidence;
        return decoded.FailureKind switch
        {
            "unsolved-goal" or "elaboration-error" when e.Failure is { Code: Codes.CallOpen } call => Open(Codes.CallOpen, call.Message, null),
            "unsolved-goal" or "elaboration-error" => Open(Codes.ProofOpen, StillOpen(e), e.Open is { } open && (open.Return || open.Clauses.Count > 0) ? Shown(!open.Return, open.Loops && open.OpenLoops?.FirstOrDefault()?.Part != LoopPart.Before) : null),
            "resource-limit" => Open(Codes.ProofResourceLimit, "The proof became too large for the prover. A larger time budget does not help; fewer branches in the method or simpler clauses do.", OpenCause.Size),
            "memory-limit" => Open(Codes.ProofResourceLimit, "The proof needs more memory than the prover may use. A larger time budget does not help; fewer branches in the method or simpler clauses do.", OpenCause.Size),
            _ => c.Error(Codes.ToolFailure, $"Verifier reports {decoded.FailureKind ?? "an error"} in stage {decoded.Stage}: " + FirstLine(decoded.FailureMessage)),
        };

        RuleResult Open(string code, string reason, OpenCause? cause) => AtClause(c.Result(ResultStatus.Unknown, code, reason), e) with { Cause = cause };
    }

    /// <summary>The file selvage.proofs.json has the proof that this version generates anew, or the part of it that holds for all tokens.</summary>
    private static RuleResult? KeptFile(Case c, ExpectedProof expected)
    {
        var e = c.Evidence;
        if (OriginOf(e) is ClaimedOrigin.Listed && (!expected.Listed || e.Tool!.SelvageVersion != c.Expectations.SelvageVersion))
        {
            return c.Error(Codes.StatementMismatch, "The regenerated proof does not match selvage.proofs.json.");
        }

        if (e.CarriedSha256 is null)
        {
            return null;
        }

        if (OriginOf(e) is not ClaimedOrigin.Carried || e.FreshProof != false || e.SecondKernel is not null || e.Definitions is not null)
        {
            return c.Error(Codes.EvidenceTampered, "A proof carried over to other tokens names the file that keeps it and claims neither to be fresh nor a second kernel.");
        }

        if (expected.Carried is not { Listed: true } carried || e.Tool!.SelvageVersion != c.Expectations.SelvageVersion || e.PortableSha256 != expected.PortableSha256)
        {
            return c.Error(Codes.StatementMismatch, "The regenerated proof about the program without tokens does not match selvage.proofs.json.");
        }

        if (e.CarriedSha256 != carried.HullSha256)
        {
            return c.Error(Codes.StatementMismatch, "The file that carries the kept proof over is not the one that this Selvage version generates for the current contract and the delivered method.");
        }

        return null;
    }

    /// <summary>The required theorem and statement in the required proof file, both in what the evidence says and in what Lean read.</summary>
    private static RuleResult? ProofFile(Case c, VerifierFacts? facts, ExpectedProof expected)
    {
        var e = c.Evidence;
        // The file Lean read: the whole proof, or what carries a kept one over.
        var read = OriginOf(e) is ClaimedOrigin.Carried ? expected.Carried! : expected;
        if (facts is not null && facts.Theorem != read.Theorem)
        {
            return c.Error(Codes.StatementMismatch, $"The theorem checked is {facts.Theorem}, required is {read.Theorem}.");
        }

        if (e.HullTheorem != expected.Theorem)
        {
            return c.Error(Codes.StatementMismatch, $"The evidence names the theorem {e.HullTheorem ?? "(not recorded)"}, required is {expected.Theorem}.");
        }

        if (facts is not null && string.Join(' ', (facts.Statement ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) != read.Statement)
        {
            return c.Error(Codes.StatementMismatch, $"The statement checked is not the required one: {read.Statement}.");
        }

        if (facts is not null && facts.Independent != expected.Independent)
        {
            return c.Error(Codes.StatementMismatch, "The report of the verifier does not agree with the required proof file on whether the rule holds although other threads write.");
        }

        if (e.HullSha256 != expected.HullSha256)
        {
            return c.Error(Codes.StatementMismatch, "The proof file checked is not the one that this Selvage version generates for the current contract and the delivered method.");
        }

        // What the evidence says about the file is one thing, which file Lean read another: that digest comes from its report.
        if (facts is not null && facts.ProofSha256 != read.ProofSha256)
        {
            return c.Error(Codes.StatementMismatch, "The report of the verifier is about another proof file than the one for the current contract and the delivered method.");
        }

        if (expected.References.FirstOrDefault(r => !e.Subject!.References.TryGetValue(r.Key, out var recorded) || recorded != r.Value) is { Key: { } swapped })
        {
            return c.Error(Codes.SubjectMismatch, $"The rule speaks about an enum of {swapped}; the evidence holds for other bytes of this file than the ones delivered.");
        }

        return null;
    }

    /// <summary>Who wrote the proof, in which run, and where it comes from. Evidence whose fields contradict each other is refused here at the latest.</summary>
    private static RuleResult? Origin(Case c)
    {
        var e = c.Evidence;
        if (e.ProofSource != "SelvageGenerated" || string.IsNullOrEmpty(e.Strategy) || e.ApplicationProofFiles is null || e.FreshProof is not { } fresh
            || OriginOf(e) is not { } origin || !ReleaseDecisions.IsOriginStated(fresh, origin != ClaimedOrigin.Fresh) || (origin == ClaimedOrigin.Stored) != (e.ProvenFor is not null)
            || string.IsNullOrEmpty(e.Run)
            || e.StrategySha256 != Hashing.Sha256Hex(e.Strategy + "\n" + e.Tool!.SelvageVersion))
        {
            return c.Error(Codes.EvidenceTampered, "The evidence does not state completely how the proof was produced (source, strategy, application proof files, run).");
        }

        return null;
    }

    /// <summary>Only the axioms of the toolchain lock.</summary>
    private static RuleResult? Axioms(Case c, VerifierFacts? facts)
    {
        var forbidden = (facts?.Axioms ?? []).Where(a => !c.Expectations.Lock.AllowedAxioms.Contains(a, StringComparer.Ordinal)).ToList();
        if (forbidden.Count > 0)
        {
            return c.Error(Codes.AxiomNotAllowed, "Axioms not allowed: " + string.Join(", ", forbidden));
        }

        return null;
    }

    /// <summary>An answer of the second kernel counts whenever there is one, also where nobody demanded it.</summary>
    private static RuleResult? SecondKernel(Case c, ExpectedProof expected)
    {
        var e = c.Evidence;
        if (e.SecondKernel is null && c.Expectations.SecondKernel)
        {
            return c.Error(Codes.SecondKernel, "The proof was not checked by the second kernel, and this decision requires it.");
        }

        if (Unusable(c, e.SecondKernel?.AnswerSha256, c.Bundle.KernelAnswer, "second kernel") is { } lost)
        {
            return lost;
        }

        // It may have been asked about all proofs of the run at once. Then the answer names the theorems of other rules as well, but none that this decision does not know.
        if (e.SecondKernel?.Problem(c.Bundle.KernelAnswer!, expected, c.Expectations.Lock.AllowedAxioms, [.. c.Expectations.ExpectedProofs.Values.Select(p => p.Theorem)]) is { } refusal)
        {
            return c.Error(Codes.SecondKernel, $"Lean accepted the proof, the second kernel ({e.SecondKernel.Name} {e.SecondKernel.Version}) did not: {refusal}");
        }

        return null;
    }

    /// <summary>A correct proof of a statement that means something else in the library it was compiled with.</summary>
    private static RuleResult? Definitions(Case c, ExpectedProof expected)
    {
        var e = c.Evidence;
        if (e.Definitions is null && c.Expectations.Definitions)
        {
            return c.Error(Codes.DefinitionsDiffer, "The definitions behind the proven statement were not compared with those of this version of Selvage, and this decision requires it.");
        }

        if (Unusable(c, e.Definitions?.AnswerSha256, c.Bundle.DefinitionsAnswer, "comparison of the definitions") is { } gone)
        {
            return gone;
        }

        if (e.Definitions?.Problem(c.Bundle.DefinitionsAnswer!, expected) is { } difference)
        {
            return c.Error(Codes.DefinitionsDiffer, difference);
        }

        return null;
    }

    /// <summary>Like the original report of Lean, an answer is read only if it is there and unchanged.</summary>
    private static RuleResult? Unusable(Case c, string? digest, string? answer, string whose) => digest is null ? null
        : answer is null ? c.Error(Codes.MissingResult, $"The original answer of the {whose} is missing.")
        : Hashing.Sha256Hex(answer) != digest ? c.Error(Codes.EvidenceTampered, $"The original answer of the {whose} was changed after the check.") : null;

    /// <summary>Vacuous contracts: at least one admissible business case must be confirmed on the DLL.</summary>
    private static RuleResult? Domain(Case c, VerifierFacts? facts)
    {
        var e = c.Evidence;
        var automated = c.Rule.Proof.Kind == ProofKind.Automated;
        if (!ReleaseDecisions.IsInhabited(automated, c.Rule.Examples.Count, e.Observations?.InDomain ?? 0, e.Observations?.ExamplesConfirmed ?? 0))
        {
            return c.Error(Codes.EmptyDomain, automated && c.Rule.Examples.Count == 0
                ? "None of the checked inputs satisfies the precondition. If the Spec.Requires conditions contradict each other, the rule would be vacuously true."
                : "No admissible input was confirmed. An unsatisfiable precondition does not pass acceptance.");
        }

        if (facts is { Satisfiable: false })
        {
            return c.Error(Codes.EmptyDomain, "It is not proven that any input satisfies the precondition. If the Spec.Requires conditions contradict each other, the rule would be vacuously true.");
        }

        return null;
    }

    /// <summary>A contract theorem about the extracted entry point is Cil; named statements carry the level protected in the catalog, because their definition includes the refinement theorem.</summary>
    private static EvidenceLevel LevelOf(CatalogRule rule) => rule.Statement.Kind == "contract" ? EvidenceLevel.Cil : rule.Level;

    /// <summary>The level that the catalog requires.</summary>
    private static RuleResult? Level(Case c)
    {
        var level = LevelOf(c.Rule);
        if (!ReleaseDecisions.Reaches(level, c.Rule.Level))
        {
            return c.Error(Codes.LevelInsufficient, $"The proven level is {level}, the required level is {c.Rule.Level}.");
        }

        return null;
    }

    /// <summary>Only a rule that holds is worth a look: a refuted or open one has to change before anybody approves it.</summary>
    private static RuleResult? Approval(Case c)
    {
        if (c.Expectations.ApprovedSignatures is { } approved && !approved.Contains(c.Rule.Target.Signature))
        {
            return c.Error(Codes.NotApproved, "The proof is accepted, but this contract is not in the approved set, and this decision requires that. Read it and record it with 'selvage approve'.");
        }

        return null;
    }

    /// <summary>Every check passed: the theorem, and what was checked beside it.</summary>
    private static RuleResult Proven(Case c, VerifierFacts? facts, ExpectedProof expected)
    {
        var e = c.Evidence;
        // The report about a proof that was carried over names the theorem that carries it, and not the required one.
        var carried = OriginOf(e) is ClaimedOrigin.Carried;
        return c.Result(ResultStatus.Proven, "SEL0000", "The required theorem is checked for the named artifact.") with
        {
            Level = LevelOf(c.Rule),
            Theorem = expected.Theorem,
            Statement = carried ? expected.Statement : facts?.Statement ?? expected.Statement,
            Axioms = carried ? null : facts?.Axioms,
            OpenGoals = 0,
            KernelChecked = true,
            GoalMatched = true,
            SecondKernel = e.SecondKernel is { } second ? $"{second.Name} {second.Version}" : null,
            NeedsA14 = !expected.Independent && !expected.WithoutMemory,
            Hints = e.Hints,
        };
    }

    /// <summary>What a proof that was not found leaves open. That the method returns comes first, as in the message.</summary>
    [Verify]
    internal static OpenCause Shown(bool returns, bool loops)
    {
        Spec.Ensures((OpenCause r) => (r == OpenCause.Clause) == returns && (r == OpenCause.Loop) == (!returns && loops) && (r == OpenCause.Return) == (!returns && !loops));

        return returns ? OpenCause.Clause : loops ? OpenCause.Loop : OpenCause.Return;
    }

    /// <summary>Where the message points, if not at the method.</summary>
    private static SourcePlace? First(OpenParts? open)
        => open?.OpenLoops?.FirstOrDefault() is { } loop ? loop.Clause ?? loop.Loop : open?.Clauses.FirstOrDefault()?.Place;

    /// <summary>The condition of a loop that is not shown, for the message.</summary>
    private static string Of(OpenLoop open, bool exceptions)
    {
        var loop = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the loop in line {open.Loop.Line}");
        var clause = open.Clause is { } c ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{c.Text} in {c.File}({c.Line},{c.Column})") : "its clause";
        var ends = exceptions ? "without an overflow or another exception that Spec.Throws does not name" : "without an overflow or another exception";
        return open.Part switch
        {
            LoopPart.Before => $"that the code before {loop} ends {ends}",
            LoopPart.Start when open.Clause is null => $"that the Spec.Decreases of {loop} is not negative before the first pass",
            LoopPart.Start => $"that {clause} holds before the first pass of {loop}, and that its Spec.Decreases is not negative there",
            LoopPart.Body => $"that a pass of {loop} and the code after it end {ends}; the proof knows about the variables only what Spec.Invariant says",
            LoopPart.Kept => $"that a pass of {loop} keeps {clause}",
            LoopPart.Bound => $"that {clause} is never negative after a pass of {loop}",
            _ => $"that {clause} is smaller after each pass of {loop}",
        };
    }

    private static RuleResult AtClause(RuleResult result, JobEvidence e) => result with
    {
        SourceFile = First(e.Open) is { } place ? Path.GetFileName(place.File) : null,
        SourceLine = First(e.Open)?.Line,
    };

    /// <summary>What is not shown either in the time for questions, after a proof that found no end. A clause that ran out of time is not decided, and never wrong.</summary>
    private static string Undecided(JobEvidence e)
        => NotShown(e) is { Count: > 0 } parts ? $" Not decided in the time left: {string.Join("; ", parts)}." : "";

    private static List<string> NotShown(JobEvidence e)
    {
        var behind = e.Open is { Loops: true } ? " from what Spec.Invariant says where the loop ends" : "";
        return e.Open is null ? [] : [.. e.Open.OpenLoops is { Count: > 0 } loops ? loops.Select(l => Of(l, e.Open.Exceptions)) : e.Open.Return ? [(e.Open.Exceptions ? "that the method throws exactly the exceptions that Spec.Throws names and returns for every other admitted input" : "that the method returns for every admitted input, without an overflow or another exception") + (e.Open.Loops ? ", and that every loop keeps its Spec.Invariant and lowers its Spec.Decreases" : "") + Along(e.Open.Path)] : Array.Empty<string>(),
            .. e.Open.Clauses.Select(c => $"{c.Place.Text} in {c.Place.File}({c.Place.Line},{c.Place.Column}){Along(c.Path)}{behind}")];
    }

    /// <summary>What is not shown, in terms of the source. The output of the prover stays in the evidence.</summary>
    private static string StillOpen(JobEvidence e)
    {
        var parts = NotShown(e);
        var beyond = e.Open?.Undescribed is { Count: > 0 } calls ? $" The model does not describe {(calls.Count == 1 ? calls[0] : string.Join(", ", calls.SkipLast(1)) + " and " + calls[^1])}: an input for which the code comes to {(calls.Count == 1 ? "it" : "one of them")} leaves the rule open." : "";
        var tried = e.Observations is { InDomain: > 0 and var count, Counterexample: null }
            ? $" None of the {count.ToString(System.Globalization.CultureInfo.InvariantCulture)} inputs tried violates the rule, which proves nothing." : "";
        return $"Proof open: not shown is {(parts.Count == 0 ? "that all clauses hold for every admitted input" : string.Join("; ", parts))}.{beyond}{tried}";
    }

    /// <summary>The path of an open part. It lies in the method the diagnostic is about, so a line is enough.</summary>
    private static string Along(OpenPath? path)
        => path is null ? "" : " on the path where " + string.Join(" and ", path.Steps.Select(s => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{s.Place.Text} {s.Outcome} (line {s.Place.Line})")))
            + (path.End is { } end ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $", up to line {end}") : "");

    /// <summary>The one place that fills a result from the rule and the evidence. A proven one adds what its proof says.</summary>
    private static RuleResult ResultOf(CatalogRule rule, string profile, ResultStatus status, string code, string reason, JobEvidence? e = null, string? location = null)
        => new()
        {
            Rule = rule.Id,
            Profile = profile,
            Title = rule.Title,
            Status = status,
            Level = EvidenceLevel.None,
            RequiredLevel = rule.Level,
            Code = code,
            Reason = reason,
            CallSite = code switch
            {
                Codes.CallRefuted => e?.Observations?.Counterexample?.Leaves,
                Codes.CallOpen => e?.Failure?.CallSite,
                _ => null,
            },
            ProofKind = rule.Proof.Kind.ToString(),
            Subject = e?.Subject,
            Tool = e?.Tool,
            Evidence = location,
            DurationMs = e?.DurationMs ?? 0,
            Run = e?.Run,
            ContractSha256 = e?.ContractSha256,
            ProofSource = e?.ProofSource,
            Strategy = e?.Strategy,
            StrategySha256 = e?.StrategySha256,
            ApplicationProofFiles = e?.ApplicationProofFiles,
            OpenGoals = status == ResultStatus.Unknown ? 1 : null,
            FreshProof = e?.FreshProof,
            ProvenIn = e?.ProvenIn,
            ProvenFor = e?.ProvenFor,
        };

    private static string FirstLine(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "no message";
        }

        var line = message.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 240 ? line[..240] + "..." : line;
    }
}
