namespace Selvage.Tests;

/// <summary>Every rejection of the catalog with its message (LS-13) and the respective valid neighbouring case.</summary>
[TestClass]
public sealed class CatalogValidationTests
{
    private static CatalogLoadResult Load(Func<CatalogRule, CatalogRule>? rule = null, Func<Catalog, Catalog>? catalog = null)
    {
        var document = EvaluatorTests.Catalog("I01");
        if (rule is not null)
        {
            document.Rules[0] = rule(document.Rules[0]);
        }

        return CatalogLoader.Load(EvidenceJson.Write(catalog is null ? document : catalog(document)));
    }

    private static void AssertRejected(CatalogLoadResult result, string message)
    {
        Assert.IsFalse(result.Ok);
        Assert.IsNull(result.Catalog, "A rejected catalog must not be passed on.");
        CollectionAssert.Contains(result.Errors.ToList(), message, string.Join(" | ", result.Errors));
    }

    private static CatalogStatement Named(string? module = "Spec.Filing", string? definition = "Spec.Filing.safe")
        => new() { Kind = "named", Module = module, Definition = definition };

    [TestMethod]
    public void WrittenCatalogLoadsUnchanged()
    {
        var result = Load(r => r with { Examples = [r.Examples[0] with { Note = "partial payment" }] });
        Assert.IsTrue(result.Ok, string.Join(" | ", result.Errors));
        Assert.AreEqual("Business", result.Catalog!.Rules[0].Owner);
        Assert.AreEqual("partial payment", result.Catalog.Rules[0].Examples[0].Note);
        Assert.AreEqual(EvidenceLevel.Cil, result.Catalog.Rules[0].Level);
        Assert.AreEqual(ProofKind.Manual, result.Catalog.Rules[0].Proof.Kind);
    }

    [TestMethod]
    public void NullDocumentIsAnEmptyCatalog()
    {
        var result = CatalogLoader.Load("null");
        Assert.IsFalse(result.Ok);
        CollectionAssert.AreEqual(new[] { "The catalog is empty." }, result.Errors.ToArray());
    }

    [TestMethod]
    public void MalformedDocumentNamesTheCause()
    {
        var result = CatalogLoader.Load("{ \"schema\": ");
        Assert.IsNull(result.Catalog);
        Assert.AreEqual(1, result.Errors.Count);
        StringAssert.StartsWith(result.Errors[0], "The catalog is not a valid document: ");
    }

    [TestMethod]
    public void UnknownSchemaStopsBeforeAnyOtherCheck()
    {
        var result = Load(catalog: c => c with { Schema = "selvage.catalog/2", CatalogVersion = "" });
        Assert.IsNull(result.Catalog);
        CollectionAssert.AreEqual(new[] { "Unknown catalog schema 'selvage.catalog/2', expected 'selvage.catalog/1'." }, result.Errors.ToArray());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("  ")]
    public void MissingCatalogVersionIsRejected(string version)
        => AssertRejected(Load(catalog: c => c with { CatalogVersion = version }), "catalogVersion is missing.");

    [TestMethod]
    public void CatalogWithoutProfilesIsRejected()
    {
        var result = Load(catalog: c => c with { Profiles = [] });
        AssertRejected(result, "The catalog defines no profile.");
        AssertRejected(result, "Rule I01: profile 'p' is not defined in the catalog.");
    }

    [TestMethod]
    public void CatalogWithOnlySupersededRulesHasNoActiveRule()
    {
        var result = Load(r => r with { SupersededBy = "I01" });
        AssertRejected(result, "An empty release list is not allowed: the catalog contains no active rule.");
        Assert.AreEqual(1, result.Errors.Count, "A superseded rule is not checked any further.");
    }

    [TestMethod]
    public void DuplicateRuleIdNamesTheCount()
        => AssertRejected(Load(catalog: c => c with { Rules = [c.Rules[0], c.Rules[0], c.Rules[0]] }), "Rule ID I01 is assigned 3 times.");

    [TestMethod]
    [DataRow("i01")]
    [DataRow("1A")]
    [DataRow("")]
    [DataRow("ABCDEFGHIJKLMNOPQ")]
    public void InvalidRuleIdIsNamed(string id)
        => AssertRejected(Load(r => r with { Id = id }), $"Rule {id}: invalid rule ID.");

    [TestMethod]
    [DataRow("A", true)]
    [DataRow("A234567890123456", true, DisplayName = "sixteen characters")]
    [DataRow("A2345678901234567", false, DisplayName = "seventeen characters")]
    [DataRow("I01\n", false, DisplayName = "a line feed at the end")]
    [DataRow("1A", false)]
    [DataRow("i01", false)]
    [DataRow("I-1", false)]
    [DataRow("", false)]
    public void TheCatalogTakesTheRuleIdsThatTheFrontendTakes(string id, bool valid)
    {
        Assert.AreEqual(valid, Frontend.Ir.SelvageRuleId.IsValid(id));
        Assert.AreEqual(valid, !Load(r => r with { Id = id }).Errors.Any(e => e.Contains("invalid rule ID", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void LongestRuleIdIsAccepted()
        => Assert.IsTrue(Load(r => r with { Id = "ABCDEFGHIJKLMNOP" }).Ok);

    [TestMethod]
    public void ContractVersionStartsAtOne()
    {
        AssertRejected(Load(r => r with { ContractVersion = 0 }), "Rule I01: contractVersion must be at least 1.");
        Assert.IsTrue(Load(r => r with { ContractVersion = 1 }).Ok);
    }

    [TestMethod]
    public void SupersededByMustNameAKnownRule()
        => AssertRejected(Load(r => r with { SupersededBy = "X9" }), "Rule I01: supersededBy refers to the unknown rule X9.");

    [TestMethod]
    public void RuleWithoutProfileIsRejected()
        => AssertRejected(Load(r => r with { Profiles = [] }), "Rule I01: no required profile given.");

    [TestMethod]
    public void RepeatedProfileIsRejected()
        => AssertRejected(Load(r => r with { Profiles = ["p", "p"] }), "Rule I01: a profile is listed twice.");

    [TestMethod]
    public void RequiredLevelNoneIsRejected()
        => AssertRejected(Load(r => r with { Level = EvidenceLevel.None }), "Rule I01: the required evidence level must not be None.");

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("System.Int64 Outstanding(System.Int64,System.Int64)")]
    public void TargetSignatureMustBeCanonical(string signature)
        => AssertRejected(Load(r => r with { Target = r.Target with { Signature = signature } }), "Rule I01: the target signature is missing or not canonical.");

    [TestMethod]
    [DataRow(null)]
    [DataRow("ABCDEF")]
    [DataRow("B284200316CAEC88A74E0C0D0DC8F1F13018C11AF75249C7DE17170187DB2AA9")]
    public void ContractStatementNeedsALowercaseDigest(string? digest)
        => AssertRejected(Load(r => r with { Statement = r.Statement with { ContractSha256 = digest } }),
            "Rule I01: statement.contractSha256 is missing or not a lowercase SHA-256.");

    [TestMethod]
    [DataRow("Spec.Filing", null)]
    [DataRow(null, "Spec.Filing.safe")]
    public void ContractStatementMustNotNameALeanDefinition(string? module, string? definition)
        => AssertRejected(Load(r => r with { Statement = r.Statement with { Module = module, Definition = definition } }),
            "Rule I01: module and definition are only allowed with statement.kind = named.");

    [TestMethod]
    public void NamedStatementInTheProtectedTreeIsAccepted()
    {
        var result = Load(r => r with { Statement = Named(), Level = EvidenceLevel.CilRefinement });
        Assert.IsTrue(result.Ok, string.Join(" | ", result.Errors));
        Assert.AreEqual("Spec.Filing.safe", result.Catalog!.Rules[0].Statement.Definition);
    }

    [TestMethod]
    [DataRow(null, "Spec.Filing.safe")]
    [DataRow("Spec.Filing", null)]
    [DataRow("Spec..Filing", "Spec.Filing.safe")]
    [DataRow("Spec.Filing", "Spec.Filing.safe; axiom x")]
    public void NamedStatementNeedsValidLeanNames(string? module, string? definition)
        => AssertRejected(Load(r => r with { Statement = Named(module, definition) }),
            "Rule I01: statement.module and statement.definition must be valid Lean names.");

    [TestMethod]
    [DataRow("Invoice.Spec")]
    [DataRow("Spec")]
    [DataRow("Specs.Filing")]
    public void NamedStatementOutsideTheProtectedTreeIsRejected(string module)
        => AssertRejected(Load(r => r with { Statement = Named(module) }), "Rule I01: named required statements must live in the protected module tree Spec.*.");

    [TestMethod]
    public void NamedStatementMustNotCarryAContractDigest()
        => AssertRejected(Load(r => r with { Statement = Named() with { ContractSha256 = new string('a', 64) } }),
            "Rule I01: contractSha256 is only allowed with statement.kind = contract.");

    [TestMethod]
    public void UnknownStatementKindIsNamed()
        => AssertRejected(Load(r => r with { Statement = r.Statement with { Kind = "model" } }), "Rule I01: unknown statement.kind 'model'.");

    [TestMethod]
    [DataRow("Invoice Outstanding", "Invoice.Outstanding.obligation")]
    [DataRow("Invoice.Outstanding", "1obligation")]
    [DataRow("", "Invoice.Outstanding.obligation")]
    public void ProofNamesMustBeLeanNames(string module, string theorem)
        => AssertRejected(Load(r => r with { Proof = r.Proof with { Module = module, Theorem = theorem } }),
            "Rule I01: proof.module and proof.theorem must be valid Lean names.");

    [TestMethod]
    public void OnlyAutomatedProofsMayOmitExamples()
    {
        AssertRejected(Load(r => r with { Examples = [] }), "Rule I01: at least one admissible input with an expected value is required.");
        AssertRejected(Load(r => r with { Examples = [new CatalogExample { Args = ["-1", "5"], Expect = null }] }),
            "Rule I01: at least one admissible input with an expected value is required.");
        Assert.IsTrue(Load(r => r with { Examples = [], Proof = r.Proof with { Kind = ProofKind.Automated } }).Ok);
    }

    [TestMethod]
    public void EveryViolationOfARuleIsReportedTogether()
    {
        var result = Load(r => r with { ContractVersion = 0, Profiles = [], Level = EvidenceLevel.None });
        Assert.IsNull(result.Catalog);
        Assert.AreEqual(3, result.Errors.Count, string.Join(" | ", result.Errors));
    }

    [TestMethod]
    public void RequiredSetCoversEveryProfileUnlessOneIsNamed()
    {
        var catalog = EvaluatorTests.Catalog("I02", "I01");
        catalog.Profiles["q"] = new CatalogProfile { TargetFramework = "net10.0", Configuration = "Release" };
        catalog.Rules[1] = catalog.Rules[1] with { Profiles = ["q", "p"] };
        CollectionAssert.AreEqual(new[] { ("I01", "p"), ("I01", "q"), ("I02", "p") }, CatalogLoader.RequiredSet(catalog).Select(x => (x.Rule.Id, x.Profile)).ToArray());
        CollectionAssert.AreEqual(new[] { ("I01", "q") }, CatalogLoader.RequiredSet(catalog, "q").Select(x => (x.Rule.Id, x.Profile)).ToArray());
        Assert.AreEqual(0, CatalogLoader.RequiredSet(catalog, "r").Count);
    }

    [TestMethod]
    public void LoadResultWithErrorsIsNotOk()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        Assert.IsTrue(new CatalogLoadResult(catalog, []).Ok);
        Assert.IsFalse(new CatalogLoadResult(catalog, ["error"]).Ok);
        Assert.IsFalse(new CatalogLoadResult(null, []).Ok);
    }
}

/// <summary>Digests, keys, toolchain pinning and the strict serialization of the evidence.</summary>
[TestClass]
public sealed class IdentityAndSerializationTests
{
    [TestMethod]
    public void DigestsOfTextBytesAndFilesAgree()
    {
        const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        Assert.AreEqual(abc, Hashing.Sha256Hex("abc"));
        Assert.AreEqual(abc, Hashing.Sha256Hex("abc"u8));
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "abc");
            Assert.AreEqual(abc, Hashing.Sha256File(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public void CacheKeyRejectsARepeatedField()
    {
        var error = Assert.ThrowsExactly<ArgumentException>(() => Hashing.CacheKey([new("b", "1"), new("a", "2"), new("b", "3")]));
        StringAssert.StartsWith(error.Message, "Duplicate key field: b");
    }

    [TestMethod]
    public void CacheKeyOfNoFieldsIsStable()
    {
        Assert.AreEqual(Hashing.CacheKey([]), Hashing.CacheKey(new Dictionary<string, string>()));
        Assert.AreNotEqual(Hashing.CacheKey([]), Hashing.CacheKey([new("a", "")]));
        Assert.AreEqual(64, Hashing.CacheKey([]).Length);
    }

    [TestMethod]
    public void TreeDigestIgnoresExcludedFilesAndSeparators()
    {
        var root = Directory.CreateTempSubdirectory("selvage-tree").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "A"));
            File.WriteAllText(Path.Combine(root, "A", "X.lean"), "x");
            var onlyLean = Hashing.TreeSha256(root, p => p.EndsWith(".lean", StringComparison.Ordinal));
            Assert.AreEqual(Hashing.CacheKey([new("A/X.lean", Hashing.Sha256Hex("x"))]), onlyLean);
            File.WriteAllText(Path.Combine(root, "A", "notes.txt"), "y");
            Assert.AreEqual(onlyLean, Hashing.TreeSha256(root, p => p.EndsWith(".lean", StringComparison.Ordinal)));
            Assert.AreNotEqual(onlyLean, Hashing.TreeSha256(root, _ => true));
            Assert.AreEqual(Hashing.CacheKey([]), Hashing.TreeSha256(root, _ => false));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void DigestFileAcceptsTextAndBinaryMarkers()
    {
        var a = new string('a', 64);
        var b = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var parsed = Hashing.ParseDigestFile($"{a}  lib\\A.dll\r\n\r\n{b} *B.dll\n");
        Assert.AreEqual(2, parsed.Count);
        Assert.AreEqual(a, parsed["lib/A.dll"]);
        Assert.AreEqual(b, parsed["B.dll"]);
        Assert.AreEqual(0, Hashing.ParseDigestFile("").Count);
    }

    [TestMethod]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  ", "Not a sha256sum line", DisplayName = "no name")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-- a", "Not a sha256sum line", DisplayName = "no space after the digest")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa -a", "Not a sha256sum line", DisplayName = "unknown marker")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa a", "Not a sha256sum line", DisplayName = "digest too long")]
    [DataRow("gaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a", "not a lowercase SHA-256", DisplayName = "letter after f")]
    [DataRow("/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a", "not a lowercase SHA-256", DisplayName = "character before 0")]
    [DataRow(":aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a", "not a lowercase SHA-256", DisplayName = "character between 9 and a")]
    public void DigestFileRejectsEveryMalformedLine(string line, string expected)
        => StringAssert.Contains(Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile(line + "\n")).Message, expected);

    [TestMethod]
    public void RepositoryToolchainLockIsReadStrictly()
    {
        var text = File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json"));
        var toolLock = EvidenceJson.Read<ToolchainLock>(text);
        Assert.AreEqual(ToolchainLock.SchemaId, toolLock.Schema);
        Assert.AreEqual(Backend.Lean.LeanRunner.ReportSchema, toolLock.VerifyReportSchema);
        CollectionAssert.DoesNotContain(toolLock.AllowedAxioms, "sorryAx");
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<ToolchainLock>(text.Replace("\"leanToolchain\"", "\"leanToolchains\"")));
    }

    [TestMethod]
    public void ToolchainLockRoundTripsWithEveryOptionalField()
    {
        var full = EvaluatorTests.Lock();
        full = full with
        {
            Lake = "5.0.0",
            Notes = "Review needed",
            VerifierSdk = full.VerifierSdk with { ResolvedVersion = "11.0.101" },
            Platform = full.Platform with { Image = "mcr.example/sdk@sha256:" + new string('b', 64) },
        };
        var json = EvidenceJson.Write(full);
        var read = EvidenceJson.Read<ToolchainLock>(json);
        Assert.AreEqual(json, EvidenceJson.Write(read));
        Assert.AreEqual("11.0.101", read.VerifierSdk.ResolvedVersion);
        Assert.AreEqual(full.Platform.Image, read.Platform.Image);
        Assert.AreEqual("Review needed", read.Notes);
        Assert.IsFalse(EvidenceJson.Write(EvaluatorTests.Lock()).Contains("resolvedVersion", StringComparison.Ordinal), "Fields that are not set are not written.");
    }

    [TestMethod]
    public void EvidenceRoundTripsWithEveryOptionalField()
    {
        var evidence = EvaluatorTests.Bundle().Evidence;
        evidence = evidence with
        {
            StatementDefinition = "Spec.Filing.safe",
            CacheKey = new string('c', 64),
            DurationMs = 1234,
            StrategySha256 = new string('d', 64),
            Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "time") with { Message = "Time budget reached" },
            Observations = evidence.Observations! with
            {
                ProbeError = "Probe failed",
                Counterexample = new Counterexample { Args = ["1", "2"], Actual = "0", Source = "boundary-search" } with { Expected = "3" },
            },
        };
        var json = EvidenceJson.Write(evidence);
        var read = EvidenceJson.Read<JobEvidence>(json);
        Assert.AreEqual(json, EvidenceJson.Write(read));
        Assert.AreEqual("Spec.Filing.safe", read.StatementDefinition);
        Assert.AreEqual(evidence.CacheKey, read.CacheKey);
        Assert.AreEqual(1234, read.DurationMs);
        Assert.AreEqual("lean.raw.json", read.RawReport);
        Assert.AreEqual("Time budget reached", read.Failure!.Message);
        Assert.AreEqual("Probe failed", read.Observations!.ProbeError);
        Assert.AreEqual(10, read.Observations.CandidatesTried);
        Assert.AreEqual("3", read.Observations.Counterexample!.Expected);
        Assert.AreEqual(evidence.Verifier!.Statement, read.Verifier!.Statement);
        Assert.IsFalse(json.Contains('\r'));
        StringAssert.EndsWith(json, "}\n");
    }

    [TestMethod]
    public void EvidenceReaderRejectsEmptyUnknownAndIncompleteDocuments()
    {
        Assert.AreEqual("Empty document.", Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>("null")).Message);
        var json = EvidenceJson.Write(EvaluatorTests.Bundle().Evidence);
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>(json.Replace("\"proofModule\"", "\"proofModul\"")));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>("{ \"schema\": \"selvage.evidence/2\" }"));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>(json.Replace("\"rule\": \"I01\"", "\"rule\": \"I01\", \"rule\": \"I02\"")));
        // A null for the axioms would otherwise be found only where they are compared, and end the tool.
        var evidence = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        evidence["verifier"]!["axioms"] = null;
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>(evidence.ToJsonString()));
    }
}

/// <summary>
/// Further rows of the decision matrix (LS-18): every binding of the evidence broken individually,
/// plus the valid neighbouring case where the check has an option.
/// </summary>
[TestClass]
public sealed class ReleaseDecisionTests
{
    private static ResultDocument Evaluate(EvidenceBundle bundle, ReleaseExpectations? expectations = null, Catalog? catalog = null, Func<string, VerifierFacts?>? decode = null)
        => ReleaseEvaluator.Evaluate(catalog ?? EvaluatorTests.Catalog("I01"), "p", expectations ?? EvaluatorTests.Expectations(), [bundle], decode ?? Decision.DecodeRaw);

    private static EvidenceBundle Change(Func<JobEvidence, JobEvidence> change, string? raw = null) => EvaluatorTests.Bundle(raw: raw, change: change);

    private static RuleResult AssertRejected(ResultDocument doc, ResultStatus status, string code, string reason)
    {
        Assert.AreEqual(1, doc.Results.Count);
        var result = doc.Results[0];
        Assert.AreEqual(status, result.Status, result.Reason);
        Assert.AreEqual(code, result.Code, result.Reason);
        StringAssert.Contains(result.Reason, reason);
        Assert.AreEqual(EvidenceLevel.None, result.Level);
        Assert.AreEqual(ExitCodes.From([status]), doc.ExitCode);
        Assert.IsFalse(doc.Released);
        Assert.IsNull(result.KernelChecked);
        Assert.IsNull(result.GoalMatched);
        return result;
    }

    private static void AssertProven(ResultDocument doc, EvidenceLevel level = EvidenceLevel.Cil)
    {
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status, doc.Results[0].Reason);
        Assert.AreEqual("SEL0000", doc.Results[0].Code);
        Assert.AreEqual(level, doc.Results[0].Level);
        Assert.AreEqual(0, doc.ExitCode);
        Assert.IsTrue(doc.Released);
    }

    private static string FailedRaw(string message) => EvaluatorTests.Report("SelvageGenerated.I01.required", 1, EvaluatorTests.Message("error", 7, message));

    private static Catalog NamedCatalog(EvidenceLevel level)
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Level = level, Statement = new CatalogStatement { Kind = "named", Module = "Spec.Filing", Definition = "Spec.Filing.safe" } };
        return catalog;
    }

    private static EvidenceBundle NamedBundle(string definition = "Spec.Filing.safe")
        => Change(e => e with { StatementKind = "named", ContractSha256 = null, StatementDefinition = definition });

    [TestMethod]
    public void EvidenceOutsideTheRequiredSetIsIgnoredWithAHint()
    {
        var doc = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "p", EvaluatorTests.Expectations(),
            [EvaluatorTests.Bundle(), EvaluatorTests.Bundle("X9"), Change(e => e with { Rule = "Y1", Profile = "other" })], Decision.DecodeRaw);
        CollectionAssert.AreEqual(new[] { "Evidence for X9 does not belong to the required set and is ignored." }, doc.Notes);
        Assert.IsEmpty(doc.Problems);
        StringAssert.Contains(Reports.Markdown(doc), "\nNote: Evidence for X9");
        Assert.AreEqual(1, doc.Results.Count);
        AssertProven(doc);
    }

    [TestMethod]
    public void UnknownProfileIsATechnicalErrorWithoutResults()
    {
        var doc = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "q", EvaluatorTests.Expectations(), [EvaluatorTests.Bundle()], Decision.DecodeRaw);
        CollectionAssert.AreEqual(new[]
        {
            "SEL4019: Profile 'q' is not defined in the catalog.",
            "SEL4019: The required set for profile 'q' is empty. An empty check is not a release.",
        }, doc.Problems);
        Assert.AreEqual(0, doc.Results.Count);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        Assert.AreEqual("q", doc.Profile);
    }

    [TestMethod]
    public void DefinedProfileWithoutRulesIsNotARelease()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Profiles["q"] = new CatalogProfile { TargetFramework = "net11.0", Configuration = "Release" };
        var doc = ReleaseEvaluator.Evaluate(catalog, "q", EvaluatorTests.Expectations(), [], Decision.DecodeRaw);
        Assert.AreEqual(1, doc.Problems.Count);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void RuleInAnUndefinedProfileIsNeverReleased()
    {
        var catalog = EvaluatorTests.Catalog("I01") with { Profiles = [] };
        var doc = Evaluate(EvaluatorTests.Bundle(), catalog: catalog);
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status, "The rule itself is proven.");
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        CollectionAssert.AreEqual(new[] { "SEL4019: Profile 'p' is not defined in the catalog." }, doc.Problems);
    }

    [TestMethod]
    public void ProfileComparesFrameworkExactlyAndConfigurationWithoutCase()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Profiles["p"] = catalog.Profiles["p"] with { Configuration = "release" };
        AssertProven(Evaluate(EvaluatorTests.Bundle(), catalog: catalog));

        catalog.Profiles["p"] = catalog.Profiles["p"] with { TargetFramework = "NET11.0" };
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), catalog: catalog), ResultStatus.Error, Codes.ProfileMismatch, "net11.0/Release");
    }

    [TestMethod]
    public void UnknownEvidenceSchemaIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Schema = "selvage.evidence/1" })), ResultStatus.Error, Codes.ReportInvalid, "Unknown evidence schema 'selvage.evidence/1'.");

    [TestMethod]
    public void EvidenceForAnotherCatalogVersionIsStale()
        => AssertRejected(Evaluate(Change(e => e with { CatalogVersion = "2" })), ResultStatus.Error, Codes.EvidenceTampered, "a different catalog state");

    [TestMethod]
    public void EvidenceForAnotherContractVersionIsStale()
        => AssertRejected(Evaluate(Change(e => e with { ContractVersion = 2 })), ResultStatus.Error, Codes.EvidenceTampered, "contract version and is stale");

    [TestMethod]
    public void OtherStatementKindIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { StatementKind = "named" })), ResultStatus.Error, Codes.StatementMismatch, "The kind of the required statement differs from the catalog.");

    [TestMethod]
    [DataRow(EvidenceLevel.CilRefinement)]
    [DataRow(EvidenceLevel.Model)]
    public void NamedStatementCarriesTheProtectedLevel(EvidenceLevel level)
    {
        var doc = Evaluate(NamedBundle(), EvaluatorTests.Expectations() with { ContractDigests = new Dictionary<string, string>() }, NamedCatalog(level));
        AssertProven(doc, level);
        Assert.AreEqual(level, doc.Results[0].RequiredLevel);
    }

    [TestMethod]
    public void OtherNamedStatementIsRejected()
        => AssertRejected(Evaluate(NamedBundle("Spec.Filing.other"), catalog: NamedCatalog(EvidenceLevel.CilRefinement)),
            ResultStatus.Error, Codes.StatementMismatch, "The evidence concerns a different named required statement.");

    [TestMethod]
    public void OtherProofModuleIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { ProofModule = "Invoice.Other" })), ResultStatus.Error, Codes.StatementMismatch, "a different proof lemma");

    [TestMethod]
    public void PipelineErrorKeepsItsOwnCodeAndMessage()
    {
        var result = AssertRejected(Evaluate(Change(e => e with { Failure = new PipelineFailure(ResultStatus.Error, Codes.TargetNotFound, "The method does not exist.") })),
            ResultStatus.Error, Codes.TargetNotFound, "The method does not exist.");
        Assert.AreEqual("p/I01", result.Evidence);
        Assert.IsNull(result.OpenGoals);
    }

    [TestMethod]
    public void PipelineUnsupportedIsNotAnError()
        => AssertRejected(Evaluate(Change(e => e with { Failure = new PipelineFailure(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Instanzmethode.") })),
            ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Instanzmethode.");

    [TestMethod]
    public void EvidenceWithoutSubjectIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Subject = null })), ResultStatus.Error, Codes.SubjectMismatch, "names no identity of the checked artifact");

    [TestMethod]
    public void OtherAssemblyNameIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Subject = e.Subject! with { AssemblyName = "Invoice.Copy" } })),
            ResultStatus.Error, Codes.SubjectMismatch, "a different method than the one fixed in the catalog");

    [TestMethod]
    public void MissingDeliveryDigestIsRejected()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(), EvaluatorTests.Expectations() with { DeliveredAssemblies = new Dictionary<string, string>() }),
            ResultStatus.Error, Codes.SubjectMismatch, "There is no delivery digest for the assembly Invoice.");

    [TestMethod]
    public void BoundReferencesMustBePresentAndUnchanged()
    {
        var digest = new string('f', 64);
        var expectations = EvaluatorTests.Expectations() with { References = new Dictionary<string, string> { ["Selvage.Contracts.dll"] = digest } };
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), expectations), ResultStatus.Error, Codes.SubjectMismatch, "The digest of the bound reference Selvage.Contracts.dll is missing from the evidence.");

        EvidenceBundle With(string bound) => Change(e => e with
        {
            Subject = e.Subject! with { References = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["Selvage.Contracts.dll"] = bound } },
        });
        AssertRejected(Evaluate(With(new string('0', 64)), expectations), ResultStatus.Error, Codes.SubjectMismatch, "The bound reference Selvage.Contracts.dll was swapped.");
        AssertProven(Evaluate(With(digest), expectations));
    }

    [TestMethod]
    public void EvidenceWithoutToolIdentityIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Tool = null })), ResultStatus.Error, Codes.ToolchainMismatch, "The evidence names no toolchain state.");

    [TestMethod]
    public void ProofTreeIsOnlyComparedWhenExpected()
        => AssertProven(Evaluate(Change(e => e with { ProofTreeSha256 = new string('e', 64) }), EvaluatorTests.Expectations() with { ProofTreeSha256 = null }));

    [TestMethod]
    public void HandwrittenProofFilesAreCounted()
        => AssertRejected(Evaluate(Change(e => e with { ApplicationProofFiles = 3 })), ResultStatus.Error, Codes.ProofPolicy, "The proof directory contains 3 application-specific Lean files.");

    [TestMethod]
    public void BoundarySearchCounterexampleRefutesWithoutExpectedValue()
    {
        var counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" };
        var doc = Evaluate(Change(e => e with { Observations = e.Observations! with { Counterexample = counterexample } }));
        var result = AssertRejected(doc, ResultStatus.Refuted, Codes.Refuted, "Input (0, 1): expected the postcondition, the DLL returns -1.");
        Assert.AreSame(counterexample, result.Counterexample);
        Assert.AreEqual(ExitCodes.Refuted, doc.ExitCode);
    }

    [TestMethod]
    public void CatalogExampleCounterexampleNamesTheExpectedValue()
        => AssertRejected(Evaluate(Change(e => e with
        {
            Observations = new Observations { Counterexample = new Counterexample { Args = ["100", "30"], Expected = "70", Actual = "throw System.OverflowException", Source = "catalog-example" } },
        })), ResultStatus.Refuted, Codes.ExampleViolated, "Input (100, 30): expected value 70, the DLL throws System.OverflowException.");

    [TestMethod]
    public void MissingReportDigestIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { RawReportSha256 = null })), ResultStatus.Error, Codes.MissingResult, "The verifier's original report is missing.");

    [TestMethod]
    public void DecoderWithoutResultIsAnInvalidReport()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => null), ResultStatus.Error, Codes.ReportInvalid, "Invalid report format from the verifier.");

    [TestMethod]
    public void DecoderFailureIsAnInvalidReportWithItsCause()
    {
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new KeyNotFoundException("theorem")), ResultStatus.Error, Codes.ReportInvalid, "Invalid report format: theorem");
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new InvalidOperationException("not text")), ResultStatus.Error, Codes.ReportInvalid, "Invalid report format: not text");
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new System.Text.Json.JsonException("not JSON")), ResultStatus.Error, Codes.ReportInvalid, "Invalid report format: not JSON");
    }

    [TestMethod]
    public void UnexpectedDecoderExceptionPropagates()
        => Assert.ThrowsExactly<NotSupportedException>(() => Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new NotSupportedException()));

    [TestMethod]
    public void EachNormalizedFieldMustMatchTheRawReport()
    {
        const string reason = "Normalized fields and original report do not match.";
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { Theorem = "SelvageGenerated.I02.required" } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { Axioms = ["propext"] } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { ProofSha256 = new string('0', 64) } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { Verified = false } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
    }

    [TestMethod]
    public void OpenProofNamesTheClausesThatAreNotShown()
    {
        var place = new SourcePlace(Path.Combine("src", "Prices.cs"), 12, 9, "(long r) => r >= 0L");
        RuleResult Open(OpenParts parts, int inDomain) => AssertRejected(Evaluate(Change(e => e with { Open = parts, Observations = e.Observations! with { InDomain = inDomain } },
            EvaluatorTests.Raw(failureKind: "elaboration-error"))), ResultStatus.Unknown, Codes.ProofOpen, "Proof open: not shown is ");

        var clause = Open(new OpenParts(false, [new OpenClause(place, null)]), 4);
        Assert.AreEqual($"Proof open: not shown is (long r) => r >= 0L in {place.File}(12,9). None of the 4 inputs tried violates the rule, which proves nothing.", clause.Reason);
        Assert.AreEqual("Prices.cs", clause.SourceFile);
        Assert.AreEqual(12, clause.SourceLine);
        Assert.AreEqual(1, clause.OpenGoals);

        var returns = Open(new OpenParts(true, []), 0);
        Assert.AreEqual("Proof open: not shown is that the method returns for every admitted input, without an overflow or another exception.", returns.Reason);
        Assert.IsNull(returns.SourceFile);

        Assert.AreEqual("Proof open: not shown is that all clauses hold for every admitted input.", Open(new OpenParts(false, []), 0).Reason, "Each part holds on its own.");

        // With the path, in the order of its decisions; the end only where the path was followed so far.
        OpenStep Step(int line, string text, string outcome) => new(new SourcePlace(place.File, line, 13, text), outcome);
        Assert.AreEqual($"Proof open: not shown is (long r) => r >= 0L in {place.File}(12,9) on the path where a > 0 is false (line 14) and case 2: is matched (line 17), up to line 18.",
            Open(new OpenParts(false, [new OpenClause(place, new OpenPath([Step(14, "a > 0", "is false"), Step(17, "case 2:", "is matched")], 18))]), 0).Reason);
        Assert.AreEqual("Proof open: not shown is that the method returns for every admitted input, without an overflow or another exception on the path where a > 0 is true (line 14).",
            Open(new OpenParts(true, []) { Path = new OpenPath([Step(14, "a > 0", "is true")], null) }, 0).Reason);

        // What the model does not describe is named as a possible reason: the open path need not come to it.
        const string Throws = "Proof open: not shown is that the method throws exactly the exceptions that Spec.Throws names and returns for every other admitted input.";
        Assert.AreEqual(Throws + " The model does not describe System.String::Concat, System.Int32::ToString and a caught exception that the code uses: an input for which the code comes to one of them leaves the rule open. None of the 3 inputs tried violates the rule, which proves nothing.",
            Open(new OpenParts(true, []) { Exceptions = true, Undescribed = ["System.String::Concat", "System.Int32::ToString", "a caught exception that the code uses"] }, 3).Reason);
        Assert.AreEqual(Throws + " The model does not describe System.String::Concat: an input for which the code comes to it leaves the rule open.",
            Open(new OpenParts(true, []) { Exceptions = true, Undescribed = ["System.String::Concat"] }, 0).Reason);
        Assert.AreEqual(Throws, Open(new OpenParts(true, []) { Exceptions = true, Undescribed = [] }, 0).Reason);
    }

    // issue 215
    [TestMethod]
    [DataRow(LoopPart.Before, false, "that the code before the loop in line 22 ends without an overflow or another exception")]
    [DataRow(LoopPart.Start, true, "that i >= 1 in Fees.cs(24,30) holds before the first pass of the loop in line 22, and that its Spec.Decreases is not negative there")]
    [DataRow(LoopPart.Start, false, "that the Spec.Decreases of the loop in line 22 is not negative before the first pass")]
    [DataRow(LoopPart.Body, false, "that a pass of the loop in line 22 and the code after it end without an overflow or another exception; the proof knows about the variables only what Spec.Invariant says")]
    [DataRow(LoopPart.Kept, true, "that a pass of the loop in line 22 keeps i >= 1 in Fees.cs(24,30)")]
    [DataRow(LoopPart.Bound, true, "that i >= 1 in Fees.cs(24,30) is never negative after a pass of the loop in line 22")]
    [DataRow(LoopPart.Falls, true, "that i >= 1 in Fees.cs(24,30) is smaller after each pass of the loop in line 22")]
    public void OpenLoopNamesItsFirstOpenConditionAndTheClause(LoopPart part, bool clause, string text)
    {
        var open = new OpenLoop(new SourcePlace("Fees.cs", 22, 9, "while (i < n)"), part, clause ? new SourcePlace("Fees.cs", 24, 30, "i >= 1") : null);
        RuleResult Open(OpenParts parts) => AssertRejected(Evaluate(Change(e => e with { Open = parts, Observations = null }, EvaluatorTests.Raw(failureKind: "elaboration-error"))), ResultStatus.Unknown, Codes.ProofOpen, "Proof open: not shown is ");

        var one = Open(new OpenParts(true, []) { Loops = true, OpenLoops = [open] });
        Assert.AreEqual($"Proof open: not shown is {text}.", one.Reason);
        Assert.AreEqual("Fees.cs", one.SourceFile);
        Assert.AreEqual(clause ? 24 : 22, one.SourceLine);

        var two = Open(new OpenParts(true, []) { Loops = true, Exceptions = true, OpenLoops = [open, open with { Loop = open.Loop with { Line = 30 }, Part = LoopPart.Body, Clause = null }] });
        StringAssert.EndsWith(two.Reason, "; that a pass of the loop in line 30 and the code after it end without an overflow or another exception that Spec.Throws does not name; the proof knows about the variables only what Spec.Invariant says.");
        // Evidence that knows only that there are loops says what it did before.
        Assert.AreEqual("Proof open: not shown is that the method returns for every admitted input, without an overflow or another exception, and that every loop keeps its Spec.Invariant and lowers its Spec.Decreases.",
            Open(new OpenParts(true, []) { Loops = true }).Reason);
    }

    // issue 215
    [TestMethod]
    public void ClauseThatDoesNotFollowFromALoopSaysWhatTheProofKnowsThere()
    {
        var clause = new OpenClause(new SourcePlace("Fees.cs", 12, 9, "(int r) => r == n"), null);
        RuleResult Open(bool loops) => AssertRejected(Evaluate(Change(e => e with { Open = new OpenParts(false, [clause]) { Loops = loops }, Observations = null }, EvaluatorTests.Raw(failureKind: "elaboration-error"))),
            ResultStatus.Unknown, Codes.ProofOpen, "Proof open: not shown is ");
        Assert.AreEqual("Proof open: not shown is (int r) => r == n in Fees.cs(12,9) from what Spec.Invariant says where the loop ends.", Open(true).Reason);
        Assert.AreEqual("Proof open: not shown is (int r) => r == n in Fees.cs(12,9).", Open(false).Reason);
    }

    // issue 215
    [TestMethod]
    public void EvidenceOfThePreviousSchemaIsNotRead()
        => AssertRejected(Evaluate(Change(e => e with { Schema = "selvage.evidence/7" })), ResultStatus.Error, Codes.ReportInvalid, "Unknown evidence schema");

    // issue 203
    [TestMethod]
    public void ProofWithoutAnEndNamesTheClausesThatWereNotDecidedEither()
    {
        var place = new SourcePlace("/src/Rules.cs", 14, 9, "(int r) => r >= 0");
        RuleResult Late(OpenParts? parts) => AssertRejected(Evaluate(EvaluatorTests.Bundle(change: e => e with
        {
            Verifier = null,
            RawReport = null,
            RawReportSha256 = null,
            Open = parts,
            Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "The proof did not end within 50 s."),
        }) with
        { RawReportText = null }), ResultStatus.Unknown, Codes.Timeout, "The proof did not end within 50 s.");

        var clause = Late(new OpenParts(false, [new OpenClause(place, null)]));
        Assert.AreEqual("The proof did not end within 50 s. Not decided in the time left: (int r) => r >= 0 in /src/Rules.cs(14,9).", clause.Reason);
        Assert.AreEqual("Rules.cs", clause.SourceFile);
        Assert.AreEqual(14, clause.SourceLine);

        Assert.AreEqual("The proof did not end within 50 s. Not decided in the time left: that the method returns for every admitted input, without an overflow or another exception.", Late(new OpenParts(true, [])).Reason);
        foreach (var nothing in new[] { null, new OpenParts(false, []) })
        {
            var today = Late(nothing);
            Assert.AreEqual("The proof did not end within 50 s.", today.Reason);
            Assert.IsNull(today.SourceLine);
        }
    }

    [TestMethod]
    public void OutputOfTheProverIsNotPartOfTheMessageAboutAnOpenProof()
    {
        var result = AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: FailedRaw("omega could not prove the goal"))), ResultStatus.Unknown, Codes.ProofOpen, "Proof open: ");
        Assert.DoesNotContain("omega", result.Reason);
    }

    [TestMethod]
    [DataRow("throw System.OverflowException", "throws System.OverflowException")]
    [DataRow("12", "returns 12")]
    public void CounterexampleSaysWhatTheDllDoes(string actual, string expected) => Assert.AreEqual(expected, Counterexample.Does(actual));

    [TestMethod]
    public void OnlyTheFirstLineOfALongToolMessageIsQuoted()
    {
        RuleResult Failed(string message)
        {
            var facts = new VerifierFacts { Verified = false, Stage = "lean", Theorem = "SelvageGenerated.I01.required", FailureKind = "tool-error", FailureMessage = message };
            return AssertRejected(Evaluate(Change(e => e with { Verifier = facts }), decode: _ => facts), ResultStatus.Error, Codes.ToolFailure, "Verifier reports tool-error");
        }

        StringAssert.EndsWith(Failed("\n  " + new string('x', 300) + "\nsecond line").Reason, ": " + new string('x', 240) + "...");
        StringAssert.EndsWith(Failed(new string('y', 240)).Reason, ": " + new string('y', 240));
    }

    [TestMethod]
    public void ErrorCodeWithoutAMessageOfLeanIsAToolFailure()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(failureKind: "tool-error"))),
            ResultStatus.Error, Codes.ToolFailure, "Verifier reports tool-error in stage lean: Lean exited with code 1 without an error message.");

    /// <summary>What the run writes when Lean ended without a verdict: the report is there, its decoding is not.</summary>
    [TestMethod]
    public void FailureOfLeanIsRepeatedFromTheEvidence()
    {
        const string message = "Lean exited with code 134: deep recursion was detected";
        var bundle = EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(failureKind: "tool-error"),
            change: e => e with { Verifier = null, Failure = new PipelineFailure(ResultStatus.Error, Codes.ToolFailure, message) });
        Assert.IsNotNull(bundle.RawReportText);
        Assert.IsNotNull(bundle.Evidence.RawReportSha256);
        Assert.AreEqual(message, AssertRejected(Evaluate(bundle), ResultStatus.Error, Codes.ToolFailure, message).Reason);
    }

    [TestMethod]
    public void FailureWithoutKindIsAToolFailureNamingTheStage()
    {
        // The decoder always names a kind; a report without one is still never read as anything but a failure.
        var facts = new VerifierFacts { Verified = false, Stage = "lean", Theorem = "SelvageGenerated.I01.required" };
        AssertRejected(Evaluate(Change(e => e with { Verifier = facts }), decode: _ => facts), ResultStatus.Error, Codes.ToolFailure, "Verifier reports an error in stage lean: no message");
    }

    [TestMethod]
    public void EvidenceWithoutHullDigestIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { HullSha256 = null })), ResultStatus.Error, Codes.StatementMismatch, "The proof file checked is not the one");

    [TestMethod]
    public void ReportAboutAnotherProofFileIsRejected()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(sha: new string('c', 64)))),
            ResultStatus.Error, Codes.StatementMismatch, "The report of the verifier is about another proof file");

    [TestMethod]
    public void ForbiddenAxiomsAreListed()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(axioms: "sorryAx, propext, Lean.ofReduceBool"))),
            ResultStatus.Error, Codes.AxiomNotAllowed, "Axioms not allowed: Lean.ofReduceBool, sorryAx");

    [TestMethod]
    public void AutomatedRuleWithoutExamplesNeedsAnInputInsideThePrecondition()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Examples = [], Proof = catalog.Rules[0].Proof with { Kind = ProofKind.Automated } };
        var proven = Evaluate(Change(e => e with { Observations = new Observations { CandidatesTried = 50, InDomain = 1 } }), catalog: catalog);
        AssertProven(proven);
        Assert.AreEqual("Automated", proven.Results[0].ProofKind);
        AssertRejected(Evaluate(Change(e => e with { Observations = new Observations { CandidatesTried = 50, InDomain = 0, ExamplesConfirmed = 1 } }), catalog: catalog),
            ResultStatus.Error, Codes.EmptyDomain, "satisfies the precondition");
        AssertRejected(Evaluate(Change(e => e with { Observations = null }), catalog: catalog), ResultStatus.Error, Codes.EmptyDomain, "satisfies the precondition");
    }

    [TestMethod]
    public void AutomatedRuleWithExamplesNeedsAConfirmedExample()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Proof = catalog.Rules[0].Proof with { Kind = ProofKind.Automated } };
        AssertRejected(Evaluate(Change(e => e with { Observations = new Observations { CandidatesTried = 50, InDomain = 9 } }), catalog: catalog),
            ResultStatus.Error, Codes.EmptyDomain, "No admissible input was confirmed.");
        AssertProven(Evaluate(EvaluatorTests.Bundle(), catalog: catalog));
    }

    [TestMethod]
    public void ManualRuleWithoutObservationsIsNotProven()
        => AssertRejected(Evaluate(Change(e => e with { Observations = null })), ResultStatus.Error, Codes.EmptyDomain, "No admissible input was confirmed.");

    [TestMethod]
    public void RejectedResultKeepsIdentityOfTheEvidence()
    {
        var result = AssertRejected(Evaluate(Change(e => e with { ApplicationProofFiles = 1, Run = "r7", DurationMs = 42, Strategy = "program", StrategySha256 = "s", ProofSource = "SelvageGenerated", FreshProof = true })),
            ResultStatus.Error, Codes.ProofPolicy, "handwritten proofs are not allowed");
        Assert.AreEqual("Rule I01", result.Title);
        Assert.AreEqual("Manual", result.ProofKind);
        Assert.AreEqual(EvidenceLevel.Cil, result.RequiredLevel);
        Assert.AreEqual("Invoice", result.Subject!.AssemblyName);
        Assert.AreEqual("0.1.0", result.Tool!.SelvageVersion);
        Assert.AreEqual("r7", result.Run);
        Assert.AreEqual(42, result.DurationMs);
        Assert.AreEqual("program", result.Strategy);
        Assert.AreEqual("s", result.StrategySha256);
        Assert.AreEqual(1, result.ApplicationProofFiles);
        Assert.IsTrue(result.FreshProof);
    }

    [TestMethod]
    public void MissingResultCarriesNoEvidenceFields()
    {
        var doc = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "p", EvaluatorTests.Expectations(), [], Decision.DecodeRaw);
        var result = AssertRejected(doc, ResultStatus.Error, Codes.MissingResult, "There is no result for this required rule.");
        Assert.IsNull(result.Subject);
        Assert.IsNull(result.Tool);
        Assert.IsNull(result.Evidence);
        Assert.AreEqual(0, result.DurationMs);
    }
}

/// <summary>Every line of the three report formats from hand-built results (LS-46).</summary>
[TestClass]
public sealed class ReportFormatTests
{
    private static RuleResult Result(string id, ResultStatus status, string code, EvidenceLevel level = EvidenceLevel.None) => new()
    {
        Rule = id,
        Profile = "p",
        Status = status,
        Level = level,
        RequiredLevel = EvidenceLevel.Cil,
        Code = code,
        Reason = "Reason " + id,
    };

    private static ResultDocument Document(params RuleResult[] results)
    {
        var exit = ExitCodes.From(results.Select(r => r.Status));
        return new ResultDocument { Schema = ResultDocument.SchemaId, CatalogVersion = "7", Profile = "p", ExitCode = exit, Released = exit == 0, Results = [.. results] };
    }

    [TestMethod]
    public void LabelsCoverEveryStatusAndLevel()
    {
        CollectionAssert.AreEqual(new[] { "Proven", "Refuted", "Unknown", "Unsupported", "Error" }, Enum.GetValues<ResultStatus>().Select(Reports.StatusLabel).ToArray());
        CollectionAssert.AreEqual(new[] { "none", "Model", "CIL", "CIL with refinement theorem" }, Enum.GetValues<EvidenceLevel>().Select(Reports.LevelLabel).ToArray());
    }

    [TestMethod]
    [DataRow(ResultStatus.Proven, "SEL0000", "")]
    [DataRow(ResultStatus.Refuted, Codes.Refuted, "Correct the implementation or the contract; the counterexample is reproducible on the DLL.")]
    [DataRow(ResultStatus.Unknown, Codes.ProofOpen, "", DisplayName = "open for a reason nothing is known about")]
    [DataRow(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Take what the message names out of the method and pass its result in.")]
    [DataRow(ResultStatus.Error, Codes.MissingResult, "Run the check for this rule; a missing result is an error.")]
    [DataRow(ResultStatus.Error, Codes.SubjectMismatch, "Check the same DLL that is delivered and regenerate the evidence.")]
    [DataRow(ResultStatus.Error, Codes.NativeCode, "Check and deliver the DLL as the compiler wrote it, without ReadyToRun; the runtime then compiles the IL that was proven.")]
    [DataRow(ResultStatus.Error, Codes.ContractMismatch, "Get business approval for the change to the statement and update the catalog, or revert the contract.")]
    [DataRow(ResultStatus.Error, Codes.StatementMismatch, "Get business approval for the change to the statement and update the catalog, or revert the contract.")]
    [DataRow(ResultStatus.Error, Codes.ToolchainMismatch, "Run 'selvage doctor' and restore the pinned toolchain state.")]
    [DataRow(ResultStatus.Error, Codes.AxiomNotAllowed, "Produce the proof without additional axioms.")]
    [DataRow(ResultStatus.Error, Codes.WitnessMissing, "Add an admissible business case to the catalog or correct the precondition.")]
    [DataRow(ResultStatus.Error, Codes.ToolFailure, "Fix the cause and repeat the check.")]
    public void NextStepFollowsStatusAndCode(ResultStatus status, string code, string expected)
        => Assert.AreEqual(expected, Reports.NextStep(Result("I01", status, code)));

    // issue 214
    [TestMethod]
    [DataRow(OpenCause.Loop, "Say in Spec.Invariant what is true each time the loop decides whether to go on, and name in Spec.Decreases a number that falls. Both only help the proof; they do not change the rule.")]
    [DataRow(OpenCause.Return, "Follow the path named: can the code overflow or throw there? If so, correct the code, or name an intended exception in Spec.Throws. Add a condition to Spec.Requires only if the callers guarantee it; the rule then says nothing about the other inputs.")]
    [DataRow(OpenCause.Clause, "Check this clause for the path named by hand. If it is wrong, correct the code or the clause. If it holds, take the calculation out of the method and prove the decision that remains. Products, quotients and remainders of two values that are not constant are covered only in part. Add a condition to Spec.Requires only if the callers guarantee it; the rule then says nothing about the other inputs.")]
    [DataRow(OpenCause.Budget, "Split the method or the rule: fewer branches and fewer clauses in one method. A larger SelvageTimeoutSeconds helps only if the proof was nearly finished.")]
    [DataRow(OpenCause.Size, "Split the method or the rule: fewer branches and fewer clauses in one method.")]
    [DataRow(OpenCause.Uncovered, "Take what the message names out of the method and pass its result in.")]
    public void NextStepOfAnOpenRuleFollowsItsCause(OpenCause cause, string expected)
        => Assert.AreEqual(expected, Reports.NextStep(Result("I01", ResultStatus.Unknown, Codes.ProofOpen) with { Cause = cause }));

    // issue 214
    [TestMethod]
    public void EveryCauseHasANextStepAndNoneStartsWithSpecRequires()
    {
        foreach (var cause in Enum.GetValues<OpenCause>())
        {
            var next = Reports.NextStep(Result("I01", ResultStatus.Unknown, Codes.ProofOpen) with { Cause = cause });
            Assert.AreNotEqual("", next, cause.ToString());
            Assert.IsFalse(next.Split('.')[0].Contains("Requires", StringComparison.Ordinal), next);
        }
    }

    // issue 214
    [TestMethod]
    public void SarifOfAnOpenRuleEndsWithTheNextStepAndTheResultFileDoesNotNameTheCause()
    {
        var document = Document(Result("I01", ResultStatus.Unknown, Codes.ProofOpen) with { Cause = OpenCause.Size }, Result("I02", ResultStatus.Refuted, Codes.Refuted), Result("I03", ResultStatus.Error, Codes.ToolFailure));
        var texts = System.Text.Json.Nodes.JsonNode.Parse(Reports.Sarif(document, "0"))!["runs"]![0]!["results"]!.AsArray().Select(r => r!["message"]!["text"]!.GetValue<string>()).ToList();
        CollectionAssert.AreEqual(new[]
        {
            "I01: Unknown. Reason I01 Next step: Split the method or the rule: fewer branches and fewer clauses in one method.",
            "I02: Refuted. Reason I02",
            "I03: Error. Reason I03",
        }, texts);
        Assert.IsFalse(EvidenceJson.Write(document).Contains("cause", StringComparison.OrdinalIgnoreCase));
    }

    // issue 212
    [TestMethod]
    public void SarifDescribesEveryRuleInItAndLinksToItsSection()
    {
        var document = Document(Result("I01", ResultStatus.Unknown, Codes.ProofOpen), Result("I02", ResultStatus.Refuted, Codes.Refuted), Result("I03", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil));
        static System.Text.Json.Nodes.JsonArray Rules(string sarif) => System.Text.Json.Nodes.JsonNode.Parse(sarif)!["runs"]![0]!["tool"]!["driver"]!["rules"]!.AsArray();
        var rules = Rules(Reports.Sarif(document, "0", Selvage.Cli.Explanations.Help));

        CollectionAssert.AreEqual(new[] { Codes.Refuted, Codes.ProofOpen }, rules.Select(r => r!["id"]!.GetValue<string>()).ToArray());
        foreach (var rule in rules)
        {
            var code = rule!["id"]!.GetValue<string>();
            Assert.AreEqual(Selvage.Frontend.Binding.SelDiagnostics.HelpLink(code), rule["helpUri"]!.GetValue<string>());
            var summary = rule["shortDescription"]!["text"]!.GetValue<string>();
            Assert.IsGreaterThan(20, summary.Length);
            StringAssert.StartsWith(rule["fullDescription"]!["text"]!.GetValue<string>(), summary);
            Assert.DoesNotContain("What to do", rule["fullDescription"]!["text"]!.GetValue<string>());
        }

        Assert.IsEmpty(Rules(Reports.Sarif(Document(Result("I03", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil)), "0", Selvage.Cli.Explanations.Help)));
        Assert.AreEqual(Reports.Sarif(document, "0"), Reports.Sarif(document, "0", _ => null), "Nothing is said about a code nobody knows.");
        Assert.IsNull(Selvage.Cli.Explanations.Help("SEL0000"));
    }

    [TestMethod]
    public void ConsoleOfAReleasedDocumentNamesLevelAndCount()
    {
        var text = Reports.Console(Document(Result("I01", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil), Result("I02", ResultStatus.Proven, "SEL0000", EvidenceLevel.CilRefinement)));
        Assert.AreEqual(
            "Selvage · profile p · catalog 7\n" +
            "  I01   Proven      CIL  Reason I01\n" +
            "  I02   Proven      CIL with refinement theorem  Reason I02\n" +
            "Release: yes. 2 of 2 required rules proven.\n", text);
    }

    [TestMethod]
    public void ConsoleShowsCounterexampleLocationNextStepAndHints()
    {
        var refuted = Result("I01", ResultStatus.Refuted, Codes.ExampleViolated) with
        {
            Counterexample = new Counterexample { Args = ["100", "30"], Expected = "70", Actual = "71", Source = "catalog-example" },
            SourceFile = "Amounts.cs",
            SourceLine = 16,
        };
        var searched = Result("I02", ResultStatus.Refuted, Codes.Refuted) with
        {
            Counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" },
            SourceFile = "Amounts.cs",
        };
        var doc = Document(refuted, searched, Result("I03", ResultStatus.Proven, "SEL0000", EvidenceLevel.Model)) with { Notes = ["Evidence for X9 is ignored."] };
        Assert.AreEqual(
            "Selvage · profile p · catalog 7\n" +
            "  I01   Refuted     SEL2002  Reason I01\n" +
            "        Counterexample: (100, 30) -> 71, expected 70\n" +
            "        Location: Amounts.cs:16\n" +
            "        Next step: Correct the implementation or the contract; the counterexample is reproducible on the DLL.\n" +
            "  I02   Refuted     SEL2001  Reason I02\n" +
            "        Counterexample: (0, 1) -> -1\n" +
            "        Location: Amounts.cs\n" +
            "        Next step: Correct the implementation or the contract; the counterexample is reproducible on the DLL.\n" +
            "  I03   Proven      Model  Reason I03\n" +
            "  Note: Evidence for X9 is ignored.\n" +
            "Release: NO (code 2). 1 of 3 required rules proven.\n", Reports.Console(doc));
    }

    [TestMethod]
    public void ConsoleColumnsFollowTheLongestRuleIdAndStatus()
    {
        var refuted = Result("PICK28665E08", ResultStatus.Refuted, Codes.Refuted) with
        {
            Counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" },
            SourceFile = "Amounts.cs",
            SourceLine = 16,
        };
        Assert.AreEqual(
            "Selvage · profile p · catalog 7\n" +
            "  PICK28665E08  Refuted      SEL2001  Reason PICK28665E08\n" +
            "                Counterexample: (0, 1) -> -1\n" +
            "                Location: Amounts.cs:16\n" +
            "                Next step: Correct the implementation or the contract; the counterexample is reproducible on the DLL.\n" +
            "  I02           Proven       CIL  Reason I02\n" +
            "  I03           Unsupported  SEL1101  Reason I03\n" +
            "                Next step: Take what the message names out of the method and pass its result in.\n" +
            "Release: NO (code 2). 1 of 3 required rules proven.\n",
            Reports.Console(Document(refuted, Result("I02", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil), Result("I03", ResultStatus.Unsupported, Codes.UnsupportedExtraction))));
    }

    [TestMethod]
    [DataRow("ABCD", "  ABCD  Proven      CIL  Reason ABCD\n")]
    [DataRow("ABCDE", "  ABCDE  Proven      CIL  Reason ABCDE\n")]
    public void ConsoleKeepsTwoSpacesAfterTheRuleId(string rule, string line)
        => StringAssert.Contains(Reports.Console(Document(Result(rule, ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil))), line);

    [TestMethod]
    public void ConsoleOfAnEmptyDocumentIsNotARelease()
    {
        var doc = Document() with { ExitCode = ExitCodes.TechnicalError, Released = false, Problems = ["SEL4019: The required set is empty."] };
        Assert.AreEqual("Selvage · profile p · catalog 7\n  Error: SEL4019: The required set is empty.\nRelease: NO (code 4). 0 of 0 required rules proven.\n", Reports.Console(doc));
    }

    [TestMethod]
    public void MarkdownOfAProvenRuleListsSubjectTheoremAxiomsAndTools()
    {
        var bundle = EvaluatorTests.Bundle().Evidence;
        var proven = Result("I01", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil) with
        {
            Title = "Out|standing\nsecond line",
            Reason = "theorem | checked",
            Subject = bundle.Subject,
            Theorem = "SelvageGenerated.I01.required",
            Axioms = ["propext", "Quot.sound"],
            Tool = bundle.Tool,
            Evidence = "p/I01",
        };
        var text = Reports.Markdown(Document(proven));
        StringAssert.StartsWith(text, "# Selvage evidence report\n\nProfile `p`, catalog `7`. **Release: yes.**\n\n");
        StringAssert.Contains(text, "| I01 | Out\\|standing second line | Proven | CIL | SEL0000 | theorem \\| checked |\n");
        StringAssert.Contains(text, "\n## I01 · Proven\n\n");
        StringAssert.Contains(text, "- Method: `System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)`\n");
        StringAssert.Contains(text, $"- Assembly: `Invoice`, SHA-256 `{bundle.Subject!.AssemblySha256}`, net11.0/Release\n");
        StringAssert.Contains(text, "- Theorem: `SelvageGenerated.I01.required`\n");
        StringAssert.Contains(text, "- Axioms: `propext`, `Quot.sound`\n");
        StringAssert.Contains(text, "- Tools: `leanprover/lean4:v4.35.0`, Selvage 0.1.0\n");
        StringAssert.EndsWith(text, "- Evidence artifact: `p/I01`\n");
        Assert.IsFalse(text.Contains("Next step", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("Counterexample", StringComparison.Ordinal));
    }

    /// <summary>issue 364: in a build without Optimize another DLL of the same name lies in bin, so refutation, next step and report name the optimised form.</summary>
    [TestMethod]
    [DataRow(false, "the DLL", "on the DLL.", "net11.0/Release")]
    [DataRow(true, "the optimised form", "on the optimised form.", "net11.0/Release, the optimised form of the build and not the DLL in its output directory")]
    public void MessagesNameTheOptimisedForm(bool optimised, string subject, string where, string assembly)
    {
        var expectations = EvaluatorTests.Expectations() with { OptimisedForms = optimised ? new HashSet<string> { "Invoice" } : new HashSet<string> { "Other" } };
        var proven = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "p", expectations, [EvaluatorTests.Bundle()], Decision.DecodeRaw);
        var bundle = EvaluatorTests.Bundle();
        var refuted = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "p", expectations,
            [bundle with { Evidence = bundle.Evidence with { Observations = new Observations { Counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" } } } }], Decision.DecodeRaw);

        Assert.AreEqual(ResultStatus.Proven, proven.Results.Single().Status, proven.Results.Single().Reason);
        StringAssert.Contains(Reports.Markdown(proven), $", {assembly}\n");
        var rule = refuted.Results.Single();
        Assert.AreEqual($"Input (0, 1): expected the postcondition, {subject} returns -1.", rule.Reason);
        StringAssert.EndsWith(Reports.NextStep(rule), where);
        StringAssert.Contains(Reports.Markdown(refuted), $"- Counterexample: input `(0, 1)`, {subject} returns `-1` (source: boundary-search)\n");
        StringAssert.Contains(Reports.Markdown(refuted), $", {assembly}\n");
        StringAssert.Contains(Reports.Console(refuted), where);
        StringAssert.Contains(Reports.Sarif(refuted, "1"), $"{subject} returns -1.");
        Assert.DoesNotContain("optimisedForm", EvidenceJson.Write(refuted));
    }

    [TestMethod]
    public void MarkdownOfRejectedRulesShowsCounterexampleAndNextStepOnly()
    {
        var refuted = Result("I01", ResultStatus.Refuted, Codes.ExampleViolated) with
        {
            Counterexample = new Counterexample { Args = ["100", "30"], Expected = "70", Actual = "71", Source = "catalog-example" },
        };
        var searched = Result("I02", ResultStatus.Refuted, Codes.Refuted) with { Counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" } };
        var missing = Result("I03", ResultStatus.Error, Codes.MissingResult);
        var text = Reports.Markdown(Document(refuted, searched, missing));
        StringAssert.Contains(text, "**Release: no** (exit code 4).\n\n");
        StringAssert.Contains(text, "| I03 |  | Error | none | SEL4018 | Reason I03 |\n");
        StringAssert.Contains(text, "- Counterexample: input `(100, 30)`, the DLL returns `71`, expected `70` (source: catalog-example)\n");
        StringAssert.Contains(text, "- Counterexample: input `(0, 1)`, the DLL returns `-1` (source: boundary-search)\n");
        StringAssert.EndsWith(text, "\n## I03 · Error\n\n- Next step: Run the check for this rule; a missing result is an error.\n");
        Assert.IsFalse(text.Contains("- Method:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Theorem:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Axioms:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Tools:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Evidence artifact:", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SarifListsOnlyUnprovenRulesWithLevelAndLocation()
    {
        var doc = Document(
            Result("I01", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil),
            Result("I02", ResultStatus.Refuted, Codes.Refuted),
            Result("I03", ResultStatus.Unsupported, Codes.UnsupportedExtraction),
            Result("I04", ResultStatus.Error, Codes.MissingResult),
            Result("I05", ResultStatus.Refuted, Codes.Refuted),
            Result("I06", ResultStatus.Unknown, Codes.ProofOpen));
        var sarif = Reports.Sarif(doc, "9.9.9", where: r => r.Rule == "I02" ? new SourcePlace("Amounts.cs", 16, 9, "") : null);
        Assert.IsFalse(sarif.Contains('\r'));
        using var parsed = System.Text.Json.JsonDocument.Parse(sarif);
        Assert.AreEqual("2.1.0", parsed.RootElement.GetProperty("version").GetString());
        var run = parsed.RootElement.GetProperty("runs")[0];
        var driver = run.GetProperty("tool").GetProperty("driver");
        Assert.AreEqual("Selvage", driver.GetProperty("name").GetString());
        Assert.AreEqual("9.9.9", driver.GetProperty("version").GetString());
        CollectionAssert.AreEqual(new[] { "SEL1101", "SEL2001", "SEL3001", "SEL4018" }, driver.GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToArray());

        var results = run.GetProperty("results").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "I02", "I03", "I04", "I05", "I06" }, results.Select(r => r.GetProperty("properties").GetProperty("rule").GetString()).ToArray());
        CollectionAssert.AreEqual(new[] { "error", "warning", "error", "error", "warning" }, results.Select(r => r.GetProperty("level").GetString()).ToArray());
        Assert.AreEqual("I02: Refuted. Reason I02", results[0].GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual("p", results[0].GetProperty("properties").GetProperty("profile").GetString());
        Assert.AreEqual("Unsupported", results[1].GetProperty("properties").GetProperty("status").GetString());

        var located = results[0].GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.AreEqual("Amounts.cs", located.GetProperty("artifactLocation").GetProperty("uri").GetString());
        Assert.AreEqual(16, located.GetProperty("region").GetProperty("startLine").GetInt32());
        Assert.AreEqual(9, located.GetProperty("region").GetProperty("startColumn").GetInt32());
        Assert.IsFalse(results[1].TryGetProperty("locations", out _), "Nobody knows the place.");
    }

    /// <summary>The evaluator gives a refuted rule no place, and an open one only the name of the file. Both reports name the place that the message of the build has (issue 475).</summary>
    // issue 475
    [TestMethod]
    [DataRow("/home/a/Price List/C#/100%/%20/My Prices.cs", "file:///home/a/Price%20List/C%23/100%25/%2520/My%20Prices.cs")]
    [DataRow(@"C:\Price List\C#\100%\My Prices.cs", "file:///C:/Price%20List/C%23/100%25/My%20Prices.cs")]
    [DataRow(@"\\server\Price List\A.cs", "file://server/Price%20List/A.cs")]
    [DataRow("Price List/A:B.cs", "Price%20List/A%3AB.cs")]
    public void ReportsNameThePlaceOfARefutedAndOfAnOpenRule(string file, string uri)
    {
        var refuted = EvaluatorTests.Bundle("I01");
        var document = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01", "I02", "I03"), "p", EvaluatorTests.Expectations(ids: ["I01", "I02", "I03"]),
            [refuted with { Evidence = refuted.Evidence with { Observations = new Observations { Counterexample = new Counterexample { Args = ["0"], Actual = "-1", Source = "boundary-search" } } } },
                EvaluatorTests.Bundle("I02", EvaluatorTests.Raw("I02", failureKind: "unsolved-goal")), EvaluatorTests.Bundle("I03")], Decision.DecodeRaw);
        CollectionAssert.AreEqual(new[] { ResultStatus.Refuted, ResultStatus.Unknown, ResultStatus.Proven }, document.Results.Select(r => r.Status).ToArray());
        SourcePlace? Where(RuleResult r) => new(file, r.Rule == "I01" ? 1234 : 7, 3, "");

        var places = System.Text.Json.Nodes.JsonNode.Parse(Reports.Sarif(document, "1", null, Where))!["runs"]![0]!["results"]!.AsArray().Select(r => r!["locations"]!.AsArray().Single()!["physicalLocation"]!).ToList();
        CollectionAssert.AreEqual(new[] { (uri, 1234, 3), (uri, 7, 3) },
            places.Select(p => ((string)p["artifactLocation"]!["uri"]!, (int)p["region"]!["startLine"]!, (int)p["region"]!["startColumn"]!)).ToArray());
        Assert.IsTrue(Uri.IsWellFormedUriString(uri, UriKind.RelativeOrAbsolute));

        var markdown = Reports.Markdown(document, Where);
        StringAssert.Contains(markdown, $"- Location: `{file}:1234:3`\n");
        Assert.AreEqual(2, markdown.Split("- Location: ").Length - 1, "A proven rule needs none.");
    }

    /// <summary>A name, a value, a cause and a note come from the code. Each code span holds the whole text, and nothing else is markup (issue 475).</summary>
    // issue 475
    [TestMethod]
    public void TextFromTheCodeIsNoMarkupInTheReport()
    {
        const string signature = "System.Int32 Amounts::OrZero(System.Nullable`1<System.Int32>)";
        var rule = Result("I_1", ResultStatus.Refuted, Codes.Refuted) with
        {
            Title = "Of<Foo>(a|b)\u001b[2J",
            Reason = "Cause <b>*x*</b>\r\n# y ``z`` \\|",
            Subject = EvaluatorTests.Bundle().Evidence!.Subject! with { Signature = signature },
            Counterexample = new Counterexample { Args = ["\"a`b``c\"", "\"x\ny\""], Actual = "\"hello world\"", Expected = "", Source = "boundary-search" },
        };
        var other = Result("I02", ResultStatus.Refuted, Codes.Refuted) with { Counterexample = new Counterexample { Args = ["1"], Actual = "10, afterwards this._total = 1", Expected = " a ", Source = "s" } };
        var document = Document(rule, other);
        document.Notes.Add("See <Foo> and [x](y)\nz");
        document.Problems.Add("SEL4002: ~~a~~ &amp; `b`");
        var text = Reports.Markdown(document);

        StringAssert.Contains(text, @"| I\_1 | Of\<Foo\>(a\|b) \[2J | Refuted | none | SEL2001 | Cause \<b\>\*x\*\</b\> # y \`\`z\`\` \\\| |" + "\n");
        StringAssert.Contains(text, @"Note: See \<Foo\> and \[x\](y) z" + "\n");
        StringAssert.Contains(text, @"**Error:** SEL4002: \~\~a\~\~ \&amp; \`b\`" + "\n");
        StringAssert.Contains(text, $"- Method: `` {signature} ``\n");
        StringAssert.Contains(text, "- Counterexample: input ``` (\"a`b``c\", \"x y\") ```, the DLL returns `\"hello world\"`, expected `  ` (source: boundary-search)\n");
        StringAssert.Contains(text, "- Counterexample: input `(1)`, the DLL returns `10, afterwards this._total = 1`, expected `  a  ` (source: s)\n");
        Assert.DoesNotContain("\u001b", text);
    }

    // issue 475
    [TestMethod]
    public void HintCounterexampleAndNextStepAreInTheConsoleInTheAnswerAndInTheReport()
    {
        var rule = Result("I01", ResultStatus.Refuted, Codes.Refuted) with
        {
            Hints = [new Hint("SEL2002", new SourcePlace("Amounts.cs", 1234, 5, "a == b"), "a is never negative")],
            Counterexample = new Counterexample { Args = ["100", "30"], Expected = "70", Actual = "throw System.OverflowException", Source = "catalog-example" },
        };
        foreach (var text in new[] { Reports.Console(Document(rule)), Reports.One(rule), Reports.Markdown(Document(rule)) })
        {
            StringAssert.Contains(text, "Hint SEL2002: Amounts.cs:1234: a is never negative\n");
            StringAssert.Contains(text, "(100, 30)");
            StringAssert.Contains(text, "System.OverflowException");
            StringAssert.Contains(text, "Next step: Correct the implementation or the contract;");
        }
    }

    [TestMethod]
    public void SarifOfAReleasedDocumentHasNoResults()
    {
        using var parsed = System.Text.Json.JsonDocument.Parse(Reports.Sarif(Document(Result("I01", ResultStatus.Proven, "SEL0000", EvidenceLevel.Cil)), "1.0.0"));
        var run = parsed.RootElement.GetProperty("runs")[0];
        Assert.AreEqual(0, run.GetProperty("results").GetArrayLength());
        Assert.AreEqual(0, run.GetProperty("tool").GetProperty("driver").GetProperty("rules").GetArrayLength());
    }

    [TestMethod]
    public void ResultDocumentKeepsRunAndSchemaVersionWhenWritten()
    {
        var doc = Document(Result("I01", ResultStatus.Unknown, Codes.ProofOpen)) with { Run = "r1" };
        var read = EvidenceJson.Read<ResultDocument>(EvidenceJson.Write(doc));
        Assert.AreEqual("r1", read.Run);
        Assert.AreEqual(7, read.SchemaVersion);
        Assert.AreEqual(ResultStatus.Unknown, read.Results[0].Status);
        Assert.IsFalse(read.Released);
    }

    /// <summary>The format has the run of a rule, but no command that repeats its check. No version ever wrote one (issue 162).</summary>
    [TestMethod]
    [DataRow("run", true)]
    [DataRow("rerun", false)]
    public void ResultOfARuleHasARunAndNoRerun(string member, bool known)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(EvidenceJson.Write(Document(Result("I01", ResultStatus.Proven, "SEL0000"))))!;
        json["results"]![0]![member] = "r1";

        if (known)
        {
            Assert.AreEqual("r1", EvidenceJson.Read<ResultDocument>(json.ToJsonString()).Results.Single().Run);
        }
        else
        {
            StringAssert.Contains(Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<ResultDocument>(json.ToJsonString())).Message, "'rerun'");
        }
    }
}
