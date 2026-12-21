using Sizzle.Cli.Pipeline;
using Sizzle.Evidence;

namespace Sizzle.Tests;

/// <summary>
/// Decision matrix of the required-versus-actual comparison (LS-18, LS-23, LS-27, tests/EvidenceIntegrity).
/// Every test changes exactly one field of otherwise valid evidence and expects
/// that the rule no longer appears as Proven.
/// </summary>
[TestClass]
public sealed class EvaluatorTests
{
    private const string Sha = "b284200316caec88a74e0c0d0dc8f1f13018c11af75249c7de17170187db2aa9";
    private const string OtherSha = "c5e3c93dfea4d18b11a984a3bac7c4acd27cee9299b731cf92abb325404de122";
    private const string ContractSha = "813550dadeb5bd62851c9a147aae5aadf409a7fba41178b96dd727010ebeea22";
    private const string Signature = "System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)";
    private const string Revision = "c0e6d185186cccf398ba25e630d18fcc25e82624";

    internal static Catalog Catalog(params string[] ids) => new()
    {
        Schema = Sizzle.Evidence.Catalog.SchemaId,
        CatalogVersion = "1",
        Profiles = new() { ["p"] = new CatalogProfile { TargetFramework = "net11.0", Configuration = "Release" } },
        Rules = ids.Select(id => new CatalogRule
        {
            Id = id,
            ContractVersion = 1,
            Title = "Rule " + id,
            Owner = "Business",
            Target = new CatalogTarget { Assembly = "Invoice", Signature = Signature },
            Profiles = ["p"],
            Level = EvidenceLevel.Cil,
            Statement = new CatalogStatement { Kind = "contract", ContractSha256 = ContractSha },
            Proof = new CatalogProof { Module = "Invoice.Outstanding", Theorem = "Invoice.Outstanding.obligation", Kind = ProofKind.Manual },
            Examples = [new CatalogExample { Args = ["100", "30"], Expect = "70" }],
        }).ToList(),
    };

    internal static ToolchainLock Lock() => new()
    {
        Schema = ToolchainLock.SchemaId,
        LeanCil = new LockedLeanCil { Repository = "r", Revision = Revision, License = "Apache-2.0" },
        LeanToolchain = "leanprover/lean4:v4.35.0",
        VerifierSdk = new LockedSdk { Version = "11.0.100", RollForward = "patch" },
        Platform = new LockedPlatform { Os = "linux", Architecture = "x64" },
        AllowedAxioms = ["propext", "Quot.sound", "Classical.choice"],
        VerifyReportSchema = 2,
        ManifestSchemas = ["3"],
    };

    internal static string Raw(string id = "I01", string result = "verified", string sha = Sha, string axioms = "\"propext\", \"Quot.sound\"", string? failureKind = null)
    {
        var failures = failureKind is null ? "[]" : $"[{{\"kind\": \"{failureKind}\", \"message\": \"unsolved goals\", \"source\": {{\"file\": \"/x/Proof.lean\", \"line\": 7}}}}]";
        var verified = result == "verified";
        return $$"""
            {
              "schema": 2,
              "result": "{{result}}",
              "stage": {{(verified ? "null" : "\"proof checking\"")}},
              "theorem": "SizzleGenerated.{{id}}.required",
              "method": { "entry": "{{Signature}}", "assembly": "Invoice", "assemblySha256": "{{sha}}" },
              "axioms": {{(verified ? "[" + axioms + "]" : "null")}},
              "statement": {{(verified ? "\"SizzleGenerated." + id + ".required : contract.Obligation Extracted.program 0\"" : "null")}},
              "binding": {{(verified ? "[{\"id\": \"body-bytes\", \"status\": \"trusted\"}]" : "null")}},
              "failures": {{failures}}
            }
            """;
    }

    internal static EvidenceBundle Bundle(string id = "I01", string? raw = null, Func<JobEvidence, JobEvidence>? change = null)
    {
        raw ??= Raw(id);
        var evidence = new JobEvidence
        {
            Schema = JobEvidence.SchemaId,
            Rule = id,
            Profile = "p",
            ContractVersion = 1,
            CatalogVersion = "1",
            Subject = new SubjectIdentity
            {
                AssemblyName = "Invoice",
                AssemblySha256 = Sha,
                Mvid = "35b9bf06-60b6-4bd5-afa0-097c9032789a",
                Signature = Signature,
                MethodToken = "0x06000001",
                TargetFramework = "net11.0",
                Configuration = "Release",
            },
            StatementKind = "contract",
            ContractSha256 = ContractSha,
            HullTheorem = $"SizzleGenerated.{id}.required",
            HullSha256 = new string('a', 64),
            ProofModule = "Invoice.Outstanding",
            ProofTheorem = "Invoice.Outstanding.obligation",
            ProofTreeSha256 = new string('b', 64),
            Tool = new ToolIdentity { LeanCilVersion = "0.1.0-dev", LeanCilRevision = Revision, LeanToolchain = "leanprover/lean4:v4.35.0", SizzleVersion = "0.1.0" },
            Verifier = VerifyPipeline.DecodeRaw(raw),
            RawReport = "verify.raw.json",
            RawReportSha256 = Hashing.Sha256Hex(raw),
            Observations = new Observations { CandidatesTried = 10, InDomain = 4, ExamplesConfirmed = 1 },
        };
        return new EvidenceBundle(change is null ? evidence : change(evidence), raw, "p/" + id);
    }

    internal static ReleaseExpectations Expectations(string delivered = Sha, string contract = ContractSha, params string[] ids) => new()
    {
        DeliveredAssemblies = new Dictionary<string, string> { ["Invoice"] = delivered },
        Lock = Lock(),
        ContractDigests = (ids.Length == 0 ? ["I01"] : ids).ToDictionary(i => i, _ => contract),
        ProofTreeSha256 = new string('b', 64),
    };

    private static ResultDocument Evaluate(EvidenceBundle bundle, ReleaseExpectations? expectations = null, Catalog? catalog = null)
        => ReleaseEvaluator.Evaluate(catalog ?? Catalog("I01"), "p", expectations ?? Expectations(), [bundle], VerifyPipeline.DecodeRaw);

    private static void AssertRejected(ResultDocument doc, ResultStatus status, string code, int exit)
    {
        Assert.AreEqual(1, doc.Results.Count);
        Assert.AreEqual(status, doc.Results[0].Status, doc.Results[0].Reason);
        Assert.AreEqual(code, doc.Results[0].Code, doc.Results[0].Reason);
        Assert.AreEqual(EvidenceLevel.None, doc.Results[0].Level);
        Assert.AreEqual(exit, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void ValidEvidenceIsProven()
    {
        var doc = Evaluate(Bundle());
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status, doc.Results[0].Reason);
        Assert.AreEqual(EvidenceLevel.Cil, doc.Results[0].Level);
        Assert.AreEqual(0, doc.ExitCode);
        Assert.IsTrue(doc.Released);
        CollectionAssert.AreEqual(new[] { "propext", "Quot.sound" }, doc.Results[0].Axioms);
    }

    [TestMethod]
    public void MissingResultIsAnError()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01", "I02"), "p", Expectations(ids: ["I01", "I02"]), [Bundle()], VerifyPipeline.DecodeRaw);
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status);
        Assert.AreEqual(Codes.MissingResult, doc.Results[1].Code);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void DuplicateResultIsAmbiguous()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01"), "p", Expectations(), [Bundle(), Bundle()], VerifyPipeline.DecodeRaw);
        AssertRejected(doc, ResultStatus.Error, Codes.MissingResult, 4);
    }

    [TestMethod]
    public void EmptyRequiredSetIsNeverARelease()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01"), "other", Expectations(), [Bundle()], VerifyPipeline.DecodeRaw);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        Assert.AreEqual(0, doc.Results.Count);
    }

    [TestMethod]
    public void OtherDeliveredBytesAreRejected()
        => AssertRejected(Evaluate(Bundle(), Expectations(delivered: OtherSha)), ResultStatus.Error, Codes.SubjectMismatch, 4);

    [TestMethod]
    public void VerifierCheckedOtherBytes()
        => AssertRejected(Evaluate(Bundle(raw: Raw(sha: OtherSha))), ResultStatus.Error, Codes.SubjectMismatch, 4);

    [TestMethod]
    public void OtherMethodIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { Signature = "System.Int64 Invoice.Amounts::Gross(System.Int64,System.Int64)" } })),
            ResultStatus.Error, Codes.SubjectMismatch, 4);

    [TestMethod]
    public void WrongProfileIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { TargetFramework = "net10.0" } })), ResultStatus.Error, Codes.ProfileMismatch, 4);

    [TestMethod]
    public void DebugBuildIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { Configuration = "Debug" } })), ResultStatus.Error, Codes.ProfileMismatch, 4);

    [TestMethod]
    public void ChangedContractNeedsNewApproval()
        => AssertRejected(Evaluate(Bundle(), Expectations(contract: new string('c', 64))), ResultStatus.Error, Codes.ContractMismatch, 4);

    [TestMethod]
    public void DeletedContractIsItsOwnError()
    {
        var expectations = Expectations() with { ContractDigests = new Dictionary<string, string>() };
        AssertRejected(Evaluate(Bundle(), expectations), ResultStatus.Error, Codes.ContractMissing, 4);
    }

    [TestMethod]
    public void EvidenceForOtherContractVersionIsStale()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ContractSha256 = new string('d', 64) })), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void OtherProofLemmaIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ProofTheorem = "Adversarial.Statement.trueProof" })), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void OtherTheoremThanHullIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { HullTheorem = "Invoice.Outstanding.returns" })), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void TamperedRawReportIsRejected()
    {
        var bundle = Bundle();
        AssertRejected(Evaluate(bundle with { RawReportText = bundle.RawReportText + " " }), ResultStatus.Error, Codes.EvidenceTampered, 4);
    }

    [TestMethod]
    public void NormalizedFieldsMustMatchRawReport()
    {
        var failed = Raw(result: "failed", failureKind: "unsolved-goal");
        var forged = Bundle(raw: failed, change: e => e with { Verifier = VerifyPipeline.DecodeRaw(Raw()) });
        AssertRejected(Evaluate(forged), ResultStatus.Error, Codes.EvidenceTampered, 4);
    }

    [TestMethod]
    public void MissingRawReportIsRejected()
    {
        var bundle = Bundle();
        AssertRejected(Evaluate(bundle with { RawReportText = null }), ResultStatus.Error, Codes.MissingResult, 4);
    }

    [TestMethod]
    public void UnknownReportSchemaIsRejected()
    {
        const string raw = "{\"schema\": 3, \"result\": \"verified\"}";
        AssertRejected(Evaluate(Bundle(raw: Raw(), change: e => e with { RawReportSha256 = Hashing.Sha256Hex(raw) }) with { RawReportText = raw }),
            ResultStatus.Error, Codes.ReportInvalid, 4);
    }

    [TestMethod]
    public void ForbiddenAxiomIsRejected()
        => AssertRejected(Evaluate(Bundle(raw: Raw(axioms: "\"propext\", \"sorryAx\""))), ResultStatus.Error, Codes.AxiomNotAllowed, 4);

    [TestMethod]
    public void OtherToolRevisionIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Tool = e.Tool! with { LeanCilRevision = new string('0', 40) } })), ResultStatus.Error, Codes.ToolchainMismatch, 4);

    [TestMethod]
    public void OtherLeanToolchainIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Tool = e.Tool! with { LeanToolchain = "leanprover/lean4:v4.36.0" } })), ResultStatus.Error, Codes.ToolchainMismatch, 4);

    [TestMethod]
    public void OtherProofTreeIsStale()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ProofTreeSha256 = new string('e', 64) })), ResultStatus.Error, Codes.EvidenceTampered, 4);

    [TestMethod]
    public void OpenProofIsUnknown()
    {
        var doc = Evaluate(Bundle(raw: Raw(result: "failed", failureKind: "unsolved-goal")));
        AssertRejected(doc, ResultStatus.Unknown, Codes.ProofOpen, 3);
        Assert.AreEqual("Proof.lean", doc.Results[0].SourceFile);
        Assert.AreEqual(7, doc.Results[0].SourceLine);
    }

    [TestMethod]
    public void ResourceLimitIsUnknown()
        => AssertRejected(Evaluate(Bundle(raw: Raw(result: "failed", failureKind: "resource-limit"))), ResultStatus.Unknown, Codes.ProofResourceLimit, 3);

    [TestMethod]
    public void UnsupportedExtractionIsUnsupported()
        => AssertRejected(Evaluate(Bundle(raw: Raw(result: "failed", failureKind: "unsupported-extraction"))), ResultStatus.Unsupported, Codes.UnsupportedExtraction, 3);

    [TestMethod]
    public void ToolCrashIsAnError()
        => AssertRejected(Evaluate(Bundle(raw: Raw(result: "failed", failureKind: "internal-error"))), ResultStatus.Error, Codes.ToolFailure, 4);

    [TestMethod]
    public void CounterexampleRefutesEvenWithVerifiedReport()
    {
        var doc = Evaluate(Bundle(change: e => e with
        {
            Observations = new Observations { Counterexample = new Counterexample { Args = ["30", "100"], Expected = "0", Actual = "-70", Source = "catalog-example" } },
        }));
        AssertRejected(doc, ResultStatus.Refuted, Codes.ExampleViolated, 2);
        Assert.IsNotNull(doc.Results[0].Counterexample);
    }

    [TestMethod]
    public void ObservationsAloneNeverProve()
    {
        var doc = Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null }) with { RawReportText = null });
        AssertRejected(doc, ResultStatus.Error, Codes.MissingResult, 4);
    }

    [TestMethod]
    public void UnsatisfiablePreconditionFailsAcceptance()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Observations = new Observations { CandidatesTried = 100, InDomain = 0, ExamplesConfirmed = 0 } })),
            ResultStatus.Error, Codes.EmptyDomain, 4);

    [TestMethod]
    public void HandwrittenProofFilesBlockTheRelease()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ApplicationProofFiles = 1 })), ResultStatus.Error, Codes.ProofPolicy, 4);

    [TestMethod]
    public void ProvenResultCarriesTheSchemaTwoFacts()
    {
        var doc = Evaluate(Bundle(change: e => e with { ProofSource = "SizzleGenerated", Strategy = "paths", ApplicationProofFiles = 0, FreshProof = true, Run = "r1" }));
        var rule = doc.Results.Single(r => r.Status == ResultStatus.Proven);
        Assert.AreEqual(ResultDocument.SchemaId, doc.Schema);
        Assert.AreEqual("SizzleGenerated", rule.ProofSource);
        Assert.AreEqual("paths", rule.Strategy);
        Assert.AreEqual(0, rule.OpenGoals);
        Assert.IsTrue(rule.KernelReplayed == true && rule.GoalMatched == true && rule.FreshProof == true);
    }

    [TestMethod]
    public void ExampleConflictIsAnError()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Observations = new Observations { ExampleConflict = "Business case contradicts the precondition." } })),
            ResultStatus.Error, Codes.WitnessMissing, 4);

    [TestMethod]
    public void PipelineTimeoutIsUnknown()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "time") }) with { RawReportText = null }),
            ResultStatus.Unknown, Codes.Timeout, 3);

    [TestMethod]
    public void RequiredLevelAboveProvenLevelIsRejected()
    {
        var catalog = Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Level = EvidenceLevel.CilRefinement };
        AssertRejected(Evaluate(Bundle(), catalog: catalog), ResultStatus.Error, Codes.LevelInsufficient, 4);
    }

    [TestMethod]
    public void ExitCodePriorityIsFourThenTwoThenThree()
    {
        Assert.AreEqual(0, ExitCodes.From([ResultStatus.Proven, ResultStatus.Proven]));
        Assert.AreEqual(3, ExitCodes.From([ResultStatus.Proven, ResultStatus.Unknown]));
        Assert.AreEqual(3, ExitCodes.From([ResultStatus.Unsupported]));
        Assert.AreEqual(2, ExitCodes.From([ResultStatus.Unknown, ResultStatus.Refuted, ResultStatus.Unsupported]));
        Assert.AreEqual(4, ExitCodes.From([ResultStatus.Refuted, ResultStatus.Error, ResultStatus.Unknown]));
        Assert.AreEqual(0, ExitCodes.From([]));
    }
}
