using Sizzle.Cli.Pipeline;
using Sizzle.Evidence;
using Sizzle.Reporting;

namespace Sizzle.Tests;

/// <summary>Jede Ablehnung des Katalogs mit ihrer Meldung (LS-13) und der jeweils gueltige Nachbarfall.</summary>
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
        Assert.IsNull(result.Catalog, "Ein abgelehnter Katalog darf nicht weitergegeben werden.");
        CollectionAssert.Contains(result.Errors.ToList(), message, string.Join(" | ", result.Errors));
    }

    private static CatalogStatement Named(string? module = "Spec.Filing", string? definition = "Spec.Filing.safe")
        => new() { Kind = "named", Module = module, Definition = definition };

    [TestMethod]
    public void WrittenCatalogLoadsUnchanged()
    {
        var result = Load(r => r with { Examples = [r.Examples[0] with { Note = "Teilzahlung" }] });
        Assert.IsTrue(result.Ok, string.Join(" | ", result.Errors));
        Assert.AreEqual("Fach", result.Catalog!.Rules[0].Owner);
        Assert.AreEqual("Teilzahlung", result.Catalog.Rules[0].Examples[0].Note);
        Assert.AreEqual(EvidenceLevel.Cil, result.Catalog.Rules[0].Level);
        Assert.AreEqual(ProofKind.Manual, result.Catalog.Rules[0].Proof.Kind);
    }

    [TestMethod]
    public void NullDocumentIsAnEmptyCatalog()
    {
        var result = CatalogLoader.Load("null");
        Assert.IsFalse(result.Ok);
        CollectionAssert.AreEqual(new[] { "Katalog ist leer." }, result.Errors.ToArray());
    }

    [TestMethod]
    public void MalformedDocumentNamesTheCause()
    {
        var result = CatalogLoader.Load("{ \"schema\": ");
        Assert.IsNull(result.Catalog);
        Assert.AreEqual(1, result.Errors.Count);
        StringAssert.StartsWith(result.Errors[0], "Katalog ist kein gueltiges Dokument: ");
    }

    [TestMethod]
    public void UnknownSchemaStopsBeforeAnyOtherCheck()
    {
        var result = Load(catalog: c => c with { Schema = "sizzle.catalog/2", CatalogVersion = "" });
        Assert.IsNull(result.Catalog);
        CollectionAssert.AreEqual(new[] { "Unbekanntes Katalogschema 'sizzle.catalog/2', erwartet 'sizzle.catalog/1'." }, result.Errors.ToArray());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("  ")]
    public void MissingCatalogVersionIsRejected(string version)
        => AssertRejected(Load(catalog: c => c with { CatalogVersion = version }), "catalogVersion fehlt.");

    [TestMethod]
    public void CatalogWithoutProfilesIsRejected()
    {
        var result = Load(catalog: c => c with { Profiles = [] });
        AssertRejected(result, "Der Katalog definiert kein Profil.");
        AssertRejected(result, "Regel I01: Profil 'p' ist im Katalog nicht definiert.");
    }

    [TestMethod]
    public void CatalogWithOnlySupersededRulesHasNoActiveRule()
    {
        var result = Load(r => r with { SupersededBy = "I01" });
        AssertRejected(result, "Eine leere Freigabeliste ist unzulaessig: der Katalog enthaelt keine aktive Regel.");
        Assert.AreEqual(1, result.Errors.Count, "Eine ersetzte Regel wird nicht weiter geprueft.");
    }

    [TestMethod]
    public void DuplicateRuleIdNamesTheCount()
        => AssertRejected(Load(catalog: c => c with { Rules = [c.Rules[0], c.Rules[0], c.Rules[0]] }), "Regel-ID I01 ist 3-mal vergeben.");

    [TestMethod]
    [DataRow("i01")]
    [DataRow("1A")]
    [DataRow("")]
    [DataRow("ABCDEFGHIJKLMNOPQ")]
    public void InvalidRuleIdIsNamed(string id)
        => AssertRejected(Load(r => r with { Id = id }), $"Regel {id}: ungueltige Regel-ID.");

    [TestMethod]
    public void LongestRuleIdIsAccepted()
        => Assert.IsTrue(Load(r => r with { Id = "ABCDEFGHIJKLMNOP" }).Ok);

    [TestMethod]
    public void ContractVersionStartsAtOne()
    {
        AssertRejected(Load(r => r with { ContractVersion = 0 }), "Regel I01: contractVersion muss mindestens 1 sein.");
        Assert.IsTrue(Load(r => r with { ContractVersion = 1 }).Ok);
    }

    [TestMethod]
    public void SupersededByMustNameAKnownRule()
        => AssertRejected(Load(r => r with { SupersededBy = "X9" }), "Regel I01: supersededBy verweist auf die unbekannte Regel X9.");

    [TestMethod]
    public void RuleWithoutProfileIsRejected()
        => AssertRejected(Load(r => r with { Profiles = [] }), "Regel I01: kein Pflichtprofil angegeben.");

    [TestMethod]
    public void RepeatedProfileIsRejected()
        => AssertRejected(Load(r => r with { Profiles = ["p", "p"] }), "Regel I01: ein Profil ist doppelt aufgefuehrt.");

    [TestMethod]
    public void RequiredLevelNoneIsRejected()
        => AssertRejected(Load(r => r with { Level = EvidenceLevel.None }), "Regel I01: die verlangte Nachweisebene darf nicht None sein.");

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("System.Int64 Outstanding(System.Int64,System.Int64)")]
    public void TargetSignatureMustBeCanonical(string signature)
        => AssertRejected(Load(r => r with { Target = r.Target with { Signature = signature } }), "Regel I01: die Zielsignatur fehlt oder ist nicht kanonisch.");

    [TestMethod]
    [DataRow(null)]
    [DataRow("ABCDEF")]
    [DataRow("B284200316CAEC88A74E0C0D0DC8F1F13018C11AF75249C7DE17170187DB2AA9")]
    public void ContractStatementNeedsALowercaseDigest(string? digest)
        => AssertRejected(Load(r => r with { Statement = r.Statement with { ContractSha256 = digest } }),
            "Regel I01: statement.contractSha256 fehlt oder ist kein SHA-256 in Kleinbuchstaben.");

    [TestMethod]
    [DataRow("Spec.Filing", null)]
    [DataRow(null, "Spec.Filing.safe")]
    public void ContractStatementMustNotNameALeanDefinition(string? module, string? definition)
        => AssertRejected(Load(r => r with { Statement = r.Statement with { Module = module, Definition = definition } }),
            "Regel I01: module und definition sind nur bei statement.kind = named erlaubt.");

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
            "Regel I01: statement.module und statement.definition muessen gueltige Lean-Namen sein.");

    [TestMethod]
    [DataRow("Invoice.Spec")]
    [DataRow("Spec")]
    [DataRow("Specs.Filing")]
    public void NamedStatementOutsideTheProtectedTreeIsRejected(string module)
        => AssertRejected(Load(r => r with { Statement = Named(module) }), "Regel I01: benannte Sollaussagen muessen im geschuetzten Modulbaum Spec.* liegen.");

    [TestMethod]
    public void NamedStatementMustNotCarryAContractDigest()
        => AssertRejected(Load(r => r with { Statement = Named() with { ContractSha256 = new string('a', 64) } }),
            "Regel I01: contractSha256 ist nur bei statement.kind = contract erlaubt.");

    [TestMethod]
    public void UnknownStatementKindIsNamed()
        => AssertRejected(Load(r => r with { Statement = r.Statement with { Kind = "model" } }), "Regel I01: unbekannte statement.kind 'model'.");

    [TestMethod]
    [DataRow("Invoice Outstanding", "Invoice.Outstanding.obligation")]
    [DataRow("Invoice.Outstanding", "1obligation")]
    [DataRow("", "Invoice.Outstanding.obligation")]
    public void ProofNamesMustBeLeanNames(string module, string theorem)
        => AssertRejected(Load(r => r with { Proof = r.Proof with { Module = module, Theorem = theorem } }),
            "Regel I01: proof.module und proof.theorem muessen gueltige Lean-Namen sein.");

    [TestMethod]
    public void OnlyAutomatedProofsMayOmitExamples()
    {
        AssertRejected(Load(r => r with { Examples = [] }), "Regel I01: mindestens ein zulaessiger Eingang mit Sollwert ist erforderlich.");
        AssertRejected(Load(r => r with { Examples = [new CatalogExample { Args = ["-1", "5"], Expect = null }] }),
            "Regel I01: mindestens ein zulaessiger Eingang mit Sollwert ist erforderlich.");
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
        Assert.IsFalse(new CatalogLoadResult(catalog, ["Fehler"]).Ok);
        Assert.IsFalse(new CatalogLoadResult(null, []).Ok);
    }
}

/// <summary>Digests, Schluessel, Werkzeugfestlegung und die strenge Serialisierung der Nachweise.</summary>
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
        StringAssert.StartsWith(error.Message, "Doppeltes Schluesselfeld: b");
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
        var root = Directory.CreateTempSubdirectory("sizzle-tree").FullName;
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
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  ", "Keine sha256sum-Zeile", DisplayName = "kein Name")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-- a", "Keine sha256sum-Zeile", DisplayName = "kein Leerzeichen nach dem Digest")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa -a", "Keine sha256sum-Zeile", DisplayName = "unbekannter Marker")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa a", "Keine sha256sum-Zeile", DisplayName = "Digest zu lang")]
    [DataRow("gaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a", "kein SHA-256", DisplayName = "Buchstabe hinter f")]
    [DataRow("/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a", "kein SHA-256", DisplayName = "Zeichen vor 0")]
    [DataRow(":aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a", "kein SHA-256", DisplayName = "Zeichen zwischen 9 und a")]
    public void DigestFileRejectsEveryMalformedLine(string line, string expected)
        => StringAssert.Contains(Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile(line + "\n")).Message, expected);

    [TestMethod]
    public void RepositoryToolchainLockIsReadStrictly()
    {
        var text = File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json"));
        var toolLock = EvidenceJson.Read<ToolchainLock>(text);
        Assert.AreEqual(ToolchainLock.SchemaId, toolLock.Schema);
        Assert.AreEqual(40, toolLock.LeanCil.Revision.Length);
        Assert.AreEqual(Backend.LeanCil.LeanCilClient.SupportedReportSchema, toolLock.VerifyReportSchema);
        CollectionAssert.Contains(toolLock.ManifestSchemas, "3");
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
            Notes = "Review noetig",
            LeanCil = full.LeanCil with { PackageId = "Nethermind.LeanCIL", PackageVersion = "0.1.0-dev.1", PackageSha256 = new string('a', 64) },
            VerifierSdk = full.VerifierSdk with { ResolvedVersion = "11.0.101" },
            Platform = full.Platform with { Image = "mcr.example/sdk@sha256:" + new string('b', 64) },
        };
        var json = EvidenceJson.Write(full);
        var read = EvidenceJson.Read<ToolchainLock>(json);
        Assert.AreEqual(json, EvidenceJson.Write(read));
        Assert.AreEqual("0.1.0-dev.1", read.LeanCil.PackageVersion);
        Assert.AreEqual("11.0.101", read.VerifierSdk.ResolvedVersion);
        Assert.AreEqual(full.Platform.Image, read.Platform.Image);
        Assert.AreEqual("Review noetig", read.Notes);
        Assert.IsFalse(EvidenceJson.Write(EvaluatorTests.Lock()).Contains("packageVersion", StringComparison.Ordinal), "Nicht gesetzte Felder werden nicht geschrieben.");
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
            Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "time") with { Message = "Zeitbudget erreicht" },
            Verifier = evidence.Verifier! with { Binding = [new BindingFact("body-bytes", "trusted") with { Status = "verified" }] },
            Observations = evidence.Observations! with
            {
                ProbeError = "Probe scheiterte",
                Counterexample = new Counterexample { Args = ["1", "2"], Actual = "0", Source = "boundary-search" } with { Expected = "3" },
            },
        };
        var json = EvidenceJson.Write(evidence);
        var read = EvidenceJson.Read<JobEvidence>(json);
        Assert.AreEqual(json, EvidenceJson.Write(read));
        Assert.AreEqual("Spec.Filing.safe", read.StatementDefinition);
        Assert.AreEqual(evidence.CacheKey, read.CacheKey);
        Assert.AreEqual(1234, read.DurationMs);
        Assert.AreEqual("verify.raw.json", read.RawReport);
        Assert.AreEqual("Zeitbudget erreicht", read.Failure!.Message);
        Assert.AreEqual(new BindingFact("body-bytes", "verified"), read.Verifier!.Binding[0]);
        Assert.AreEqual("Probe scheiterte", read.Observations!.ProbeError);
        Assert.AreEqual(10, read.Observations.CandidatesTried);
        Assert.AreEqual("3", read.Observations.Counterexample!.Expected);
        Assert.AreEqual(evidence.Verifier!.Entry, read.Verifier.Entry);
        Assert.IsFalse(json.Contains('\r'));
        StringAssert.EndsWith(json, "}\n");
    }

    [TestMethod]
    public void EvidenceReaderRejectsEmptyUnknownAndIncompleteDocuments()
    {
        Assert.AreEqual("Leeres Dokument.", Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>("null")).Message);
        var json = EvidenceJson.Write(EvaluatorTests.Bundle().Evidence);
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>(json.Replace("\"proofModule\"", "\"proofModul\"")));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>("{ \"schema\": \"sizzle.evidence/1\" }"));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<JobEvidence>(json.Replace("\"rule\": \"I01\"", "\"rule\": \"I01\", \"rule\": \"I02\"")));
    }
}

/// <summary>
/// Weitere Zeilen der Entscheidungsmatrix (LS-18): jede Bindung des Nachweises einzeln gebrochen,
/// dazu der gueltige Nachbarfall, wo die Pruefung eine Option hat.
/// </summary>
[TestClass]
public sealed class ReleaseDecisionTests
{
    private static ResultDocument Evaluate(EvidenceBundle bundle, ReleaseExpectations? expectations = null, Catalog? catalog = null, Func<string, VerifierFacts?>? decode = null)
        => ReleaseEvaluator.Evaluate(catalog ?? EvaluatorTests.Catalog("I01"), "p", expectations ?? EvaluatorTests.Expectations(), [bundle], decode ?? VerifyPipeline.DecodeRaw);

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
        Assert.IsNull(result.KernelReplayed);
        Assert.IsNull(result.GoalMatched);
        return result;
    }

    private static void AssertProven(ResultDocument doc, EvidenceLevel level = EvidenceLevel.Cil)
    {
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status, doc.Results[0].Reason);
        Assert.AreEqual("SIZ0000", doc.Results[0].Code);
        Assert.AreEqual(level, doc.Results[0].Level);
        Assert.AreEqual(0, doc.ExitCode);
        Assert.IsTrue(doc.Released);
    }

    private static string FailedRaw(string failures, string? stage = "proof checking")
        => $$"""
            { "schema": 2, "result": "failed", "stage": {{(stage is null ? "null" : "\"" + stage + "\"")}}, "theorem": "SizzleGenerated.I01.required",
              "axioms": null, "statement": null, "binding": null, "failures": {{failures}} }
            """;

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
            [EvaluatorTests.Bundle(), EvaluatorTests.Bundle("X9"), Change(e => e with { Rule = "Y1", Profile = "anderes" })], VerifyPipeline.DecodeRaw);
        CollectionAssert.AreEqual(new[] { "Nachweis fuer X9 gehoert nicht zur Sollmenge und wird ignoriert." }, doc.Problems);
        Assert.AreEqual(1, doc.Results.Count);
        AssertProven(doc);
    }

    [TestMethod]
    public void UnknownProfileIsATechnicalErrorWithoutResults()
    {
        var doc = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "q", EvaluatorTests.Expectations(), [EvaluatorTests.Bundle()], VerifyPipeline.DecodeRaw);
        CollectionAssert.AreEqual(new[]
        {
            "Profil 'q' ist im Katalog nicht definiert.",
            "Die Sollmenge fuer Profil 'q' ist leer. Eine leere Pruefung ist keine Freigabe.",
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
        var doc = ReleaseEvaluator.Evaluate(catalog, "q", EvaluatorTests.Expectations(), [], VerifyPipeline.DecodeRaw);
        Assert.AreEqual(1, doc.Problems.Count);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void RuleInAnUndefinedProfileIsNeverReleased()
    {
        var catalog = EvaluatorTests.Catalog("I01") with { Profiles = [] };
        var doc = Evaluate(EvaluatorTests.Bundle(), catalog: catalog);
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status, "Die Regel selbst ist nachgewiesen.");
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        CollectionAssert.AreEqual(new[] { "Profil 'p' ist im Katalog nicht definiert." }, doc.Problems);
    }

    [TestMethod]
    public void UnknownEvidenceSchemaIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Schema = "sizzle.evidence/2" })), ResultStatus.Error, Codes.ReportInvalid, "Unbekanntes Nachweisschema 'sizzle.evidence/2'.");

    [TestMethod]
    public void EvidenceForAnotherCatalogVersionIsStale()
        => AssertRejected(Evaluate(Change(e => e with { CatalogVersion = "2" })), ResultStatus.Error, Codes.EvidenceTampered, "anderen Katalogstand");

    [TestMethod]
    public void EvidenceForAnotherContractVersionIsStale()
        => AssertRejected(Evaluate(Change(e => e with { ContractVersion = 2 })), ResultStatus.Error, Codes.EvidenceTampered, "andere Vertragsversion");

    [TestMethod]
    public void OtherStatementKindIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { StatementKind = "named" })), ResultStatus.Error, Codes.StatementMismatch, "Die Art der Sollaussage weicht vom Katalog ab.");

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
            ResultStatus.Error, Codes.StatementMismatch, "Der Nachweis betrifft eine andere benannte Sollaussage.");

    [TestMethod]
    public void OtherProofModuleIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { ProofModule = "Invoice.Other" })), ResultStatus.Error, Codes.StatementMismatch, "anderes Beweislemma");

    [TestMethod]
    public void PipelineErrorKeepsItsOwnCodeAndMessage()
    {
        var result = AssertRejected(Evaluate(Change(e => e with { Failure = new PipelineFailure(ResultStatus.Error, Codes.TargetNotFound, "Die Methode existiert nicht.") })),
            ResultStatus.Error, Codes.TargetNotFound, "Die Methode existiert nicht.");
        Assert.AreEqual("p/I01", result.Evidence);
        Assert.IsNull(result.OpenGoals);
    }

    [TestMethod]
    public void PipelineUnsupportedIsNotAnError()
        => AssertRejected(Evaluate(Change(e => e with { Failure = new PipelineFailure(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Instanzmethode.") })),
            ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Instanzmethode.");

    [TestMethod]
    public void EvidenceWithoutSubjectIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Subject = null })), ResultStatus.Error, Codes.SubjectMismatch, "nennt keine Identitaet des geprueften Artefakts");

    [TestMethod]
    public void OtherAssemblyNameIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Subject = e.Subject! with { AssemblyName = "Invoice.Copy" } })),
            ResultStatus.Error, Codes.SubjectMismatch, "andere Methode als im Katalog festgelegt");

    [TestMethod]
    public void MissingDeliveryDigestIsRejected()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(), EvaluatorTests.Expectations() with { DeliveredAssemblies = new Dictionary<string, string>() }),
            ResultStatus.Error, Codes.SubjectMismatch, "Fuer die Assembly Invoice liegt kein Digest der Auslieferung vor.");

    [TestMethod]
    public void BoundReferencesMustBePresentAndUnchanged()
    {
        var digest = new string('f', 64);
        var expectations = EvaluatorTests.Expectations() with { References = new Dictionary<string, string> { ["Sizzle.Contracts.dll"] = digest } };
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), expectations), ResultStatus.Error, Codes.SubjectMismatch, "Der Digest der gebundenen Referenz Sizzle.Contracts.dll fehlt im Nachweis.");

        EvidenceBundle With(string bound) => Change(e => e with
        {
            Subject = e.Subject! with { References = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["Sizzle.Contracts.dll"] = bound } },
        });
        AssertRejected(Evaluate(With(new string('0', 64)), expectations), ResultStatus.Error, Codes.SubjectMismatch, "Die gebundene Referenz Sizzle.Contracts.dll wurde vertauscht.");
        AssertProven(Evaluate(With(digest), expectations));
    }

    [TestMethod]
    public void EvidenceWithoutToolIdentityIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { Tool = null })), ResultStatus.Error, Codes.ToolchainMismatch, "Der Nachweis nennt keinen Werkzeugstand.");

    [TestMethod]
    public void PinnedPackageVersionMustMatch()
    {
        ReleaseExpectations Pinned(string version)
        {
            var expectations = EvaluatorTests.Expectations();
            return expectations with { Lock = expectations.Lock with { LeanCil = expectations.Lock.LeanCil with { PackageVersion = version } } };
        }

        AssertProven(Evaluate(EvaluatorTests.Bundle(), Pinned("0.1.0-dev")));
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), Pinned("0.1.0")), ResultStatus.Error, Codes.ToolchainMismatch, "anderen als dem festgelegten Werkzeugstand");
    }

    [TestMethod]
    public void ProofTreeIsOnlyComparedWhenExpected()
        => AssertProven(Evaluate(Change(e => e with { ProofTreeSha256 = new string('e', 64) }), EvaluatorTests.Expectations() with { ProofTreeSha256 = null }));

    [TestMethod]
    public void HandwrittenProofFilesAreCounted()
        => AssertRejected(Evaluate(Change(e => e with { ApplicationProofFiles = 3 })), ResultStatus.Error, Codes.ProofPolicy, "liegen 3 anwendungsspezifische Lean-Dateien");

    [TestMethod]
    public void BoundarySearchCounterexampleRefutesWithoutExpectedValue()
    {
        var counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" };
        var doc = Evaluate(Change(e => e with { Observations = e.Observations! with { Counterexample = counterexample } }));
        var result = AssertRejected(doc, ResultStatus.Refuted, Codes.Refuted, "Eingabe (0, 1): erwartet die Nachbedingung, die DLL liefert -1.");
        Assert.AreSame(counterexample, result.Counterexample);
        Assert.AreEqual(ExitCodes.Refuted, doc.ExitCode);
    }

    [TestMethod]
    public void CatalogExampleCounterexampleNamesTheExpectedValue()
        => AssertRejected(Evaluate(Change(e => e with
        {
            Observations = new Observations { Counterexample = new Counterexample { Args = ["100", "30"], Expected = "70", Actual = "throw System.OverflowException", Source = "catalog-example" } },
        })), ResultStatus.Refuted, Codes.ExampleViolated, "Eingabe (100, 30): erwartet Sollwert 70, die DLL liefert throw System.OverflowException.");

    [TestMethod]
    public void MissingReportDigestIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { RawReportSha256 = null })), ResultStatus.Error, Codes.MissingResult, "Der Originalbericht des Pruefwerkzeugs fehlt.");

    [TestMethod]
    public void DecoderWithoutResultIsAnInvalidReport()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => null), ResultStatus.Error, Codes.ReportInvalid, "Ungueltiges Berichtsformat des Pruefwerkzeugs.");

    [TestMethod]
    public void DecoderFailureIsAnInvalidReportWithItsCause()
    {
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new KeyNotFoundException("theorem")), ResultStatus.Error, Codes.ReportInvalid, "Ungueltiges Berichtsformat: theorem");
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new InvalidOperationException("kein Text")), ResultStatus.Error, Codes.ReportInvalid, "Ungueltiges Berichtsformat: kein Text");
        AssertRejected(Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new System.Text.Json.JsonException("kein JSON")), ResultStatus.Error, Codes.ReportInvalid, "Ungueltiges Berichtsformat: kein JSON");
    }

    [TestMethod]
    public void UnexpectedDecoderExceptionPropagates()
        => Assert.ThrowsExactly<NotSupportedException>(() => Evaluate(EvaluatorTests.Bundle(), decode: _ => throw new NotSupportedException()));

    [TestMethod]
    public void EachNormalizedFieldMustMatchTheRawReport()
    {
        const string reason = "Normalisierte Felder und Originalbericht stimmen nicht ueberein.";
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { Theorem = "SizzleGenerated.I02.required" } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { Axioms = ["propext"] } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { AssemblySha256 = new string('0', 64) } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
        AssertRejected(Evaluate(Change(e => e with { Verifier = e.Verifier! with { Verified = false } })), ResultStatus.Error, Codes.EvidenceTampered, reason);
    }

    [TestMethod]
    public void ElaborationErrorIsAnOpenProofAtItsLine()
    {
        var result = AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(result: "failed", failureKind: "elaboration-error"))),
            ResultStatus.Unknown, Codes.ProofOpen, "Beweis offen: unsolved goals");
        Assert.AreEqual("Proof.lean", result.SourceFile);
        Assert.AreEqual(7, result.SourceLine);
        Assert.AreEqual(1, result.OpenGoals);
    }

    [TestMethod]
    public void OpenProofWithoutLocationOrMessageSaysSo()
    {
        var result = AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: FailedRaw("[{\"kind\": \"unsolved-goal\", \"message\": \"  \\n \"}]"))),
            ResultStatus.Unknown, Codes.ProofOpen, "Beweis offen: keine Meldung");
        Assert.IsNull(result.SourceFile);
        Assert.IsNull(result.SourceLine);
    }

    [TestMethod]
    public void OnlyTheFirstLineOfALongMessageIsQuoted()
    {
        var longLine = new string('x', 300);
        var result = AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: FailedRaw("[{\"kind\": \"unsolved-goal\", \"message\": \"\\n  " + longLine + "\\nzweite Zeile\"}]"))),
            ResultStatus.Unknown, Codes.ProofOpen, "Beweis offen: ");
        Assert.AreEqual("Beweis offen: " + new string('x', 240) + "...", result.Reason);

        var exact = AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: FailedRaw("[{\"kind\": \"unsolved-goal\", \"message\": \"" + new string('y', 240) + "\"}]"))),
            ResultStatus.Unknown, Codes.ProofOpen, "Beweis offen: ");
        Assert.AreEqual("Beweis offen: " + new string('y', 240), exact.Reason);
    }

    [TestMethod]
    public void StaleInputIsASubjectMismatch()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(result: "failed", failureKind: "stale-input"))),
            ResultStatus.Error, Codes.SubjectMismatch, "Die Eingaben haben sich waehrend der Pruefung geaendert.");

    [TestMethod]
    public void UnsupportedExtractionQuotesTheToolMessage()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(result: "failed", failureKind: "unsupported-extraction"))),
            ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Die Methode liegt ausserhalb des CIL-Modells: unsolved goals");

    [TestMethod]
    public void FailureWithoutKindIsAToolFailureNamingTheStage()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: FailedRaw("[]", stage: "kernel replay"))),
            ResultStatus.Error, Codes.ToolFailure, "Pruefwerkzeug meldet einen Fehler in Stufe kernel replay: keine Meldung");

    [TestMethod]
    public void UnknownFailureKindIsAToolFailureNamingTheKind()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(result: "failed", failureKind: "internal-error"))),
            ResultStatus.Error, Codes.ToolFailure, "Pruefwerkzeug meldet internal-error in Stufe proof checking: unsolved goals");

    [TestMethod]
    public void EvidenceWithoutHullDigestIsRejected()
        => AssertRejected(Evaluate(Change(e => e with { HullSha256 = null })), ResultStatus.Error, Codes.StatementMismatch, "Geprueft wurde nicht der von der Pipeline erzeugte Huellsatz.");

    [TestMethod]
    public void ReportAboutOtherBytesThanTheSubjectIsRejected()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(sha: new string('c', 64)))),
            ResultStatus.Error, Codes.SubjectMismatch, "Das Pruefwerkzeug hat andere Bytes geprueft als im Auftrag genannt.");

    [TestMethod]
    public void ForbiddenAxiomsAreListed()
        => AssertRejected(Evaluate(EvaluatorTests.Bundle(raw: EvaluatorTests.Raw(axioms: "\"sorryAx\", \"propext\", \"Lean.ofReduceBool\""))),
            ResultStatus.Error, Codes.AxiomNotAllowed, "Nicht zugelassene Axiome: sorryAx, Lean.ofReduceBool");

    [TestMethod]
    public void AutomatedRuleWithoutExamplesNeedsAnInputInsideThePrecondition()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Examples = [], Proof = catalog.Rules[0].Proof with { Kind = ProofKind.Automated } };
        var proven = Evaluate(Change(e => e with { Observations = new Observations { CandidatesTried = 50, InDomain = 1 } }), catalog: catalog);
        AssertProven(proven);
        Assert.AreEqual("Automated", proven.Results[0].ProofKind);
        AssertRejected(Evaluate(Change(e => e with { Observations = new Observations { CandidatesTried = 50, InDomain = 0, ExamplesConfirmed = 1 } }), catalog: catalog),
            ResultStatus.Error, Codes.EmptyDomain, "erfuellt keine die Vorbedingung");
        AssertRejected(Evaluate(Change(e => e with { Observations = null }), catalog: catalog), ResultStatus.Error, Codes.EmptyDomain, "erfuellt keine die Vorbedingung");
    }

    [TestMethod]
    public void AutomatedRuleWithExamplesNeedsAConfirmedExample()
    {
        var catalog = EvaluatorTests.Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Proof = catalog.Rules[0].Proof with { Kind = ProofKind.Automated } };
        AssertRejected(Evaluate(Change(e => e with { Observations = new Observations { CandidatesTried = 50, InDomain = 9 } }), catalog: catalog),
            ResultStatus.Error, Codes.EmptyDomain, "Kein zulaessiger Eingang wurde bestaetigt.");
        AssertProven(Evaluate(EvaluatorTests.Bundle(), catalog: catalog));
    }

    [TestMethod]
    public void ManualRuleWithoutObservationsIsNotProven()
        => AssertRejected(Evaluate(Change(e => e with { Observations = null })), ResultStatus.Error, Codes.EmptyDomain, "Kein zulaessiger Eingang wurde bestaetigt.");

    [TestMethod]
    public void RejectedResultKeepsIdentityOfTheEvidence()
    {
        var result = AssertRejected(Evaluate(Change(e => e with { ApplicationProofFiles = 1, Run = "r7", DurationMs = 42, Strategy = "paths", StrategySha256 = "s", ProofSource = "SizzleGenerated", FreshProof = true })),
            ResultStatus.Error, Codes.ProofPolicy, "handgeschriebene Beweise sind nicht zugelassen");
        Assert.AreEqual("Regel I01", result.Title);
        Assert.AreEqual("Manual", result.ProofKind);
        Assert.AreEqual(EvidenceLevel.Cil, result.RequiredLevel);
        Assert.AreEqual("Invoice", result.Subject!.AssemblyName);
        Assert.AreEqual("0.1.0", result.Tool!.SizzleVersion);
        Assert.AreEqual("r7", result.Run);
        Assert.AreEqual(42, result.DurationMs);
        Assert.AreEqual("paths", result.Strategy);
        Assert.AreEqual("s", result.StrategySha256);
        Assert.AreEqual(1, result.ApplicationProofFiles);
        Assert.IsTrue(result.FreshProof);
    }

    [TestMethod]
    public void MissingResultCarriesNoEvidenceFields()
    {
        var doc = ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01"), "p", EvaluatorTests.Expectations(), [], VerifyPipeline.DecodeRaw);
        var result = AssertRejected(doc, ResultStatus.Error, Codes.MissingResult, "Fuer diese Pflichtregel liegt kein Ergebnis vor.");
        Assert.IsNull(result.Subject);
        Assert.IsNull(result.Tool);
        Assert.IsNull(result.Evidence);
        Assert.AreEqual(0, result.DurationMs);
    }
}

/// <summary>Jede Zeile der drei Berichtsformate aus von Hand gebauten Ergebnissen (LS-46).</summary>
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
        Reason = "Grund " + id,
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
        CollectionAssert.AreEqual(new[] { "keine", "Modell", "CIL", "CIL with refinement theorem" }, Enum.GetValues<EvidenceLevel>().Select(Reports.LevelLabel).ToArray());
    }

    [TestMethod]
    [DataRow(ResultStatus.Proven, "SIZ0000", "")]
    [DataRow(ResultStatus.Refuted, Codes.Refuted, "Correct the implementation or the contract; the counterexample is reproducible on the DLL.")]
    [DataRow(ResultStatus.Unknown, Codes.ProofOpen, "Complete the proof or check the time budget; no release without evidence.")]
    [DataRow(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Bring the core method into the approved profile or split off a pure core method.")]
    [DataRow(ResultStatus.Error, Codes.MissingResult, "Run the check for this rule; a missing result is an error.")]
    [DataRow(ResultStatus.Error, Codes.SubjectMismatch, "Check the same DLL that is delivered and regenerate the evidence.")]
    [DataRow(ResultStatus.Error, Codes.ContractMismatch, "Get business approval for the change to the statement and update the catalog, or revert the contract.")]
    [DataRow(ResultStatus.Error, Codes.StatementMismatch, "Get business approval for the change to the statement and update the catalog, or revert the contract.")]
    [DataRow(ResultStatus.Error, Codes.ToolchainMismatch, "Run 'sizzle doctor' and restore the pinned toolchain state.")]
    [DataRow(ResultStatus.Error, Codes.AxiomNotAllowed, "Produce the proof without additional axioms.")]
    [DataRow(ResultStatus.Error, Codes.WitnessMissing, "Add an admissible business case to the catalog or correct the precondition.")]
    [DataRow(ResultStatus.Error, Codes.ToolFailure, "Fix the cause and repeat the check.")]
    public void NextStepFollowsStatusAndCode(ResultStatus status, string code, string expected)
        => Assert.AreEqual(expected, Reports.NextStep(Result("I01", status, code)));

    [TestMethod]
    public void ConsoleOfAReleasedDocumentNamesLevelAndCount()
    {
        var text = Reports.Console(Document(Result("I01", ResultStatus.Proven, "SIZ0000", EvidenceLevel.Cil), Result("I02", ResultStatus.Proven, "SIZ0000", EvidenceLevel.CilRefinement)));
        Assert.AreEqual(
            "Sizzle · Profil p · Katalog 7\n" +
            "  I01   Proven      CIL  Grund I01\n" +
            "  I02   Proven      CIL mit Uebergangssatz  Grund I02\n" +
            "Freigabe: ja. 2 von 2 Pflichtregeln nachgewiesen.\n", text);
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
        var doc = Document(refuted, searched, Result("I03", ResultStatus.Proven, "SIZ0000", EvidenceLevel.Model)) with { Problems = ["Nachweis fuer X9 wird ignoriert."] };
        Assert.AreEqual(
            "Sizzle · Profil p · Katalog 7\n" +
            "  I01   Refuted     SIZ2002  Grund I01\n" +
            "        Gegenfall: (100, 30) -> 71, erwartet 70\n" +
            "        Stelle: Amounts.cs:16\n" +
            "        Naechster Schritt: Correct the implementation or the contract; the counterexample is reproducible on the DLL.\n" +
            "  I02   Refuted     SIZ2001  Grund I02\n" +
            "        Gegenfall: (0, 1) -> -1\n" +
            "        Stelle: Amounts.cs\n" +
            "        Naechster Schritt: Correct the implementation or the contract; the counterexample is reproducible on the DLL.\n" +
            "  I03   Proven      Modell  Grund I03\n" +
            "  Hinweis: Nachweis fuer X9 wird ignoriert.\n" +
            "Freigabe: NEIN (Code 2). 1 von 3 Pflichtregeln nachgewiesen.\n", Reports.Console(doc));
    }

    [TestMethod]
    public void ConsoleOfAnEmptyDocumentIsNotARelease()
    {
        var doc = Document() with { ExitCode = ExitCodes.TechnicalError, Released = false, Problems = ["Die Sollmenge ist leer."] };
        Assert.AreEqual("Sizzle · Profil p · Katalog 7\n  Hinweis: Die Sollmenge ist leer.\nFreigabe: NEIN (Code 4). 0 von 0 Pflichtregeln nachgewiesen.\n", Reports.Console(doc));
    }

    [TestMethod]
    public void MarkdownOfAProvenRuleListsSubjectTheoremAxiomsBindingAndTools()
    {
        var bundle = EvaluatorTests.Bundle().Evidence;
        var proven = Result("I01", ResultStatus.Proven, "SIZ0000", EvidenceLevel.Cil) with
        {
            Title = "Rest|betrag\nzweite Zeile",
            Reason = "Satz | geprueft",
            Subject = bundle.Subject,
            Theorem = "SizzleGenerated.I01.required",
            Axioms = ["propext", "Quot.sound"],
            Binding = [new BindingFact("body-bytes", "trusted"), new BindingFact("tokens", "verified"), new BindingFact("locals", "trusted")],
            Tool = bundle.Tool,
            Evidence = "p/I01",
        };
        var text = Reports.Markdown(Document(proven));
        StringAssert.StartsWith(text, "# Sizzle-Nachweisbericht\n\nProfil `p`, Katalog `7`. **Freigabe: ja.**\n\n");
        StringAssert.Contains(text, "| I01 | Rest\\|betrag zweite Zeile | Proven | CIL | SIZ0000 | Satz \\| geprueft |\n");
        StringAssert.Contains(text, "\n## I01 · Proven\n\n");
        StringAssert.Contains(text, "- Methode: `System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)`\n");
        StringAssert.Contains(text, $"- Assembly: `Invoice`, SHA-256 `{bundle.Subject!.AssemblySha256}`, net11.0/Release\n");
        StringAssert.Contains(text, "- Satz: `SizzleGenerated.I01.required`\n");
        StringAssert.Contains(text, "- Axiome: `propext`, `Quot.sound`\n");
        StringAssert.Contains(text, "- Bindungstatsachen des Pruefwerkzeugs: 3, davon nicht maschinell vertieft geprueft: body-bytes, locals\n");
        StringAssert.Contains(text, $"- Werkzeuge: LeanCIL `{bundle.Tool!.LeanCilRevision}`, `leanprover/lean4:v4.35.0`, Sizzle 0.1.0\n");
        StringAssert.EndsWith(text, "- Nachweisartefakt: `p/I01`\n");
        Assert.IsFalse(text.Contains("Naechster Schritt", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("Gegenfall", StringComparison.Ordinal));
    }

    [TestMethod]
    public void MarkdownOfRejectedRulesShowsCounterexampleAndNextStepOnly()
    {
        var refuted = Result("I01", ResultStatus.Refuted, Codes.ExampleViolated) with
        {
            Counterexample = new Counterexample { Args = ["100", "30"], Expected = "70", Actual = "71", Source = "catalog-example" },
            Binding = [new BindingFact("body-bytes", "verified")],
        };
        var searched = Result("I02", ResultStatus.Refuted, Codes.Refuted) with { Counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1", Source = "boundary-search" } };
        var missing = Result("I03", ResultStatus.Error, Codes.MissingResult);
        var text = Reports.Markdown(Document(refuted, searched, missing));
        StringAssert.Contains(text, "**Freigabe: nein** (Rueckgabecode 4).\n\n");
        StringAssert.Contains(text, "| I03 |  | Error | keine | SIZ4018 | Grund I03 |\n");
        StringAssert.Contains(text, "- Bindungstatsachen des Pruefwerkzeugs: 1, davon nicht maschinell vertieft geprueft: keine\n");
        StringAssert.Contains(text, "- Gegenfall: Eingabe `(100, 30)`, DLL liefert `71`, erwartet `70` (Quelle: catalog-example)\n");
        StringAssert.Contains(text, "- Gegenfall: Eingabe `(0, 1)`, DLL liefert `-1` (Quelle: boundary-search)\n");
        StringAssert.EndsWith(text, "\n## I03 · Error\n\n- Naechster Schritt: Run the check for this rule; a missing result is an error.\n");
        Assert.IsFalse(text.Contains("- Methode:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Satz:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Axiome:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Werkzeuge:", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("- Nachweisartefakt:", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SarifListsOnlyUnprovenRulesWithLevelAndLocation()
    {
        var doc = Document(
            Result("I01", ResultStatus.Proven, "SIZ0000", EvidenceLevel.Cil),
            Result("I02", ResultStatus.Refuted, Codes.Refuted) with { SourceFile = "Amounts.cs", SourceLine = 16 },
            Result("I03", ResultStatus.Unsupported, Codes.UnsupportedExtraction) with { SourceFile = "Amounts.cs" },
            Result("I04", ResultStatus.Error, Codes.MissingResult),
            Result("I05", ResultStatus.Refuted, Codes.Refuted),
            Result("I06", ResultStatus.Unknown, Codes.ProofOpen));
        var sarif = Reports.Sarif(doc, "9.9.9");
        Assert.IsFalse(sarif.Contains('\r'));
        using var parsed = System.Text.Json.JsonDocument.Parse(sarif);
        Assert.AreEqual("2.1.0", parsed.RootElement.GetProperty("version").GetString());
        var run = parsed.RootElement.GetProperty("runs")[0];
        var driver = run.GetProperty("tool").GetProperty("driver");
        Assert.AreEqual("Sizzle", driver.GetProperty("name").GetString());
        Assert.AreEqual("9.9.9", driver.GetProperty("version").GetString());
        CollectionAssert.AreEqual(new[] { "SIZ1101", "SIZ2001", "SIZ3001", "SIZ4018" }, driver.GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToArray());

        var results = run.GetProperty("results").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "I02", "I03", "I04", "I05", "I06" }, results.Select(r => r.GetProperty("properties").GetProperty("rule").GetString()).ToArray());
        CollectionAssert.AreEqual(new[] { "error", "warning", "error", "error", "warning" }, results.Select(r => r.GetProperty("level").GetString()).ToArray());
        Assert.AreEqual("I02: Refuted. Grund I02", results[0].GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual("p", results[0].GetProperty("properties").GetProperty("profile").GetString());
        Assert.AreEqual("Unsupported", results[1].GetProperty("properties").GetProperty("status").GetString());

        var located = results[0].GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.AreEqual("Amounts.cs", located.GetProperty("artifactLocation").GetProperty("uri").GetString());
        Assert.AreEqual(16, located.GetProperty("region").GetProperty("startLine").GetInt32());
        Assert.AreEqual(1, results[1].GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32(),
            "Ohne Zeile zeigt das Ergebnis auf den Dateianfang.");
        Assert.IsFalse(results[2].TryGetProperty("locations", out _));
    }

    [TestMethod]
    public void SarifOfAReleasedDocumentHasNoResults()
    {
        using var parsed = System.Text.Json.JsonDocument.Parse(Reports.Sarif(Document(Result("I01", ResultStatus.Proven, "SIZ0000", EvidenceLevel.Cil)), "1.0.0"));
        var run = parsed.RootElement.GetProperty("runs")[0];
        Assert.AreEqual(0, run.GetProperty("results").GetArrayLength());
        Assert.AreEqual(0, run.GetProperty("tool").GetProperty("driver").GetProperty("rules").GetArrayLength());
    }

    [TestMethod]
    public void ResultDocumentKeepsRunAndSchemaVersionWhenWritten()
    {
        var doc = Document(Result("I01", ResultStatus.Unknown, Codes.ProofOpen) with { Rerun = "sizzle verify --rule I01" }) with { Run = "r1" };
        var read = EvidenceJson.Read<ResultDocument>(EvidenceJson.Write(doc));
        Assert.AreEqual("r1", read.Run);
        Assert.AreEqual(2, read.SchemaVersion);
        Assert.AreEqual("sizzle verify --rule I01", read.Results[0].Rerun);
        Assert.AreEqual(ResultStatus.Unknown, read.Results[0].Status);
        Assert.IsFalse(read.Released);
    }
}
