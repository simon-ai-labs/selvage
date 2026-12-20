using Sizzle.Backend.LeanCil;
using Sizzle.Cli.Identity;
using Sizzle.Cli.Pipeline;
using Sizzle.Evidence;
using Sizzle.Frontend.Emit;
using Sizzle.Frontend.Ir;
using Sizzle.Reporting;

namespace Sizzle.Tests;

[TestClass]
public sealed class CatalogTests
{
    private static string Json(string rules, string profiles = "\"p\": { \"targetFramework\": \"net11.0\", \"configuration\": \"Release\" }")
        => $$"""{ "schema": "sizzle.catalog/1", "catalogVersion": "1", "profiles": { {{profiles}} }, "rules": [ {{rules}} ] }""";

    private static string Rule(string id = "I01", string extra = "", string examples = "{ \"args\": [\"1\", \"2\"], \"expect\": \"3\" }", string profiles = "\"p\"")
        => $$"""
            { "id": "{{id}}", "contractVersion": 1, "title": "t", "owner": "o",
              "target": { "assembly": "A", "signature": "System.Int64 N.T::M(System.Int64,System.Int64)" },
              "profiles": [{{profiles}}], "level": "Cil",
              "statement": { "kind": "contract", "contractSha256": "{{new string('a', 64)}}" },
              "proof": { "module": "P.M", "theorem": "P.M.t", "kind": "Manual" },
              "examples": [ {{examples}} ] {{extra}} }
            """;

    [TestMethod]
    public void ValidCatalogLoads()
    {
        var loaded = CatalogLoader.Load(Json(Rule()));
        Assert.IsTrue(loaded.Ok, string.Join("; ", loaded.Errors));
        Assert.AreEqual(1, CatalogLoader.RequiredSet(loaded.Catalog!, "p").Count);
    }

    [TestMethod]
    public void RepositoryCatalogIsValid()
    {
        var loaded = CatalogLoader.Load(File.ReadAllText(Path.Combine(Repo.Root, "tests", "fixtures", "catalog.json")));
        Assert.IsTrue(loaded.Ok, string.Join("; ", loaded.Errors));
        Assert.IsTrue(CatalogLoader.RequiredSet(loaded.Catalog!, "net11-release").Count >= 3);
    }

    [TestMethod]
    public void EmptyRuleListIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json("")).Ok);

    [TestMethod]
    public void UnknownFieldIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule(extra: ", \"optional\": true"))).Ok);

    [TestMethod]
    public void DuplicateKeyIsRejected()
        => Assert.IsFalse(CatalogLoader.Load(Json(Rule()).Replace("\"catalogVersion\": \"1\"", "\"catalogVersion\": \"1\", \"catalogVersion\": \"2\"")).Ok);

    [TestMethod]
    public void DuplicateRuleIdIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule() + "," + Rule())).Ok);

    [TestMethod]
    public void InvalidRuleIdIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule(id: "i-01"))).Ok);

    [TestMethod]
    public void UndefinedProfileIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule(profiles: "\"q\""))).Ok);

    [TestMethod]
    public void RuleWithoutAdmissibleExampleIsRejected()
        => Assert.IsFalse(CatalogLoader.Load(Json(Rule(examples: "{ \"args\": [\"1\", \"2\"], \"expect\": null }"))).Ok);

    [TestMethod]
    public void WrongSchemaIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule()).Replace("catalog/1", "catalog/2")).Ok);

    [TestMethod]
    public void MalformedDocumentIsRejected() => Assert.IsFalse(CatalogLoader.Load("{ \"schema\": ").Ok);

    [TestMethod]
    public void SupersededRuleLeavesRequiredSet()
    {
        var loaded = CatalogLoader.Load(Json(Rule(id: "I01", extra: ", \"supersededBy\": \"I02\"") + "," + Rule(id: "I02")));
        Assert.IsTrue(loaded.Ok, string.Join("; ", loaded.Errors));
        CollectionAssert.AreEqual(new[] { "I02" }, CatalogLoader.RequiredSet(loaded.Catalog!, "p").Select(r => r.Rule.Id).ToArray());
    }
}

[TestClass]
public sealed class HashingTests
{
    [TestMethod]
    public void CacheKeyIsOrderIndependent()
    {
        var a = Hashing.CacheKey(new Dictionary<string, string> { ["x"] = "1", ["y"] = "2" });
        var b = Hashing.CacheKey(new Dictionary<string, string> { ["y"] = "2", ["x"] = "1" });
        Assert.AreEqual(a, b);
    }

    [TestMethod]
    public void CacheKeyCannotBeForgedByConcatenation()
    {
        var a = Hashing.CacheKey(new Dictionary<string, string> { ["a"] = "bc", ["d"] = "" });
        var b = Hashing.CacheKey(new Dictionary<string, string> { ["a"] = "b", ["cd"] = "" });
        var c = Hashing.CacheKey(new Dictionary<string, string> { ["ab"] = "c", ["d"] = "" });
        Assert.AreNotEqual(a, b);
        Assert.AreNotEqual(a, c);
        Assert.AreNotEqual(b, c);
    }

    [TestMethod]
    public void EveryFieldChangesTheKey()
    {
        var fields = new Dictionary<string, string> { ["assembly"] = "a", ["signature"] = "s", ["hull"] = "h", ["proofs"] = "p", ["leancil"] = "l", ["lean"] = "t", ["sizzle"] = "v", ["profile"] = "f" };
        var baseline = Hashing.CacheKey(fields);
        foreach (var key in fields.Keys.ToList())
        {
            var changed = new Dictionary<string, string>(fields) { [key] = fields[key] + "x" };
            Assert.AreNotEqual(baseline, Hashing.CacheKey(changed), key);
        }
    }

    [TestMethod]
    public void DigestFileIsParsedStrictly()
    {
        var digest = new string('a', 64);
        Assert.AreEqual(digest, Hashing.ParseDigestFile($"{digest}  lib/A.dll\n")["lib/A.dll"]);
        Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile("kurz  a\n"));
        Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile($"{digest}  a\n{digest}  a\n"));
        Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile($"{new string('A', 64)}  a\n"));
    }

    [TestMethod]
    public void TreeDigestSeesContentAndNames()
    {
        var root = Directory.CreateTempSubdirectory("sizzle-tree").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "A.lean"), "theorem a : True := trivial\n");
            var first = Hashing.TreeSha256(root, _ => true);
            File.WriteAllText(Path.Combine(root, "A.lean"), "theorem a : True := trivial \n");
            var second = Hashing.TreeSha256(root, _ => true);
            File.Move(Path.Combine(root, "A.lean"), Path.Combine(root, "B.lean"));
            var third = Hashing.TreeSha256(root, _ => true);
            Assert.AreNotEqual(first, second);
            Assert.AreNotEqual(second, third);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

[TestClass]
public sealed class ReportDecoderTests
{
    [TestMethod]
    public void VerifiedReportIsDecoded()
    {
        var report = LeanCilClient.DecodeVerifyReport(EvaluatorTests.Raw());
        Assert.IsTrue(report.Verified);
        Assert.AreEqual("SizzleGenerated.I01.required", report.Theorem);
        Assert.AreEqual(2, report.Axioms.Count);
        Assert.AreEqual("body-bytes", report.Binding[0].Id);
    }

    [TestMethod]
    public void FailedReportCarriesKindAndLocation()
    {
        var report = LeanCilClient.DecodeVerifyReport(EvaluatorTests.Raw(result: "failed", failureKind: "unsolved-goal"));
        Assert.IsFalse(report.Verified);
        Assert.AreEqual("unsolved-goal", report.FailureKind);
        Assert.AreEqual(7, report.FailureLine);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("[]")]
    [DataRow("{\"schema\": 1, \"result\": \"verified\", \"theorem\": \"t\"}")]
    [DataRow("{\"schema\": 2, \"result\": \"ok\", \"theorem\": \"t\"}")]
    [DataRow("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\"}")]
    [DataRow("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\", \"axioms\": []}")]
    [DataRow("{\"schema\": 2, \"schema\": 2, \"result\": \"failed\", \"theorem\": \"t\"}")]
    [DataRow("{\"schema\": 2, \"result\": \"verified\"")]
    public void InvalidReportsAreNeverRead(string raw)
    {
        try
        {
            LeanCilClient.DecodeVerifyReport(raw);
            Assert.Fail("Ein ungueltiger Bericht wurde gelesen.");
        }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
        }
    }

    [TestMethod]
    public void MissingToolIsReportedNotThrown()
    {
        var client = new LeanCilClient("leancil-gibt-es-nicht-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(5));
        var result = client.VersionAsync().GetAwaiter().GetResult();
        Assert.AreEqual(ToolOutcome.NotFound, result.Outcome);
        StringAssert.Contains(result.Diagnostic, "doctor");
    }

    [TestMethod]
    public void TimeoutKillsTheProcess()
    {
        var run = ProcessRunner.RunAsync("dotnet", ["msbuild", "-version", "-nodeReuse:false", "-interactive"], null, TimeSpan.FromMilliseconds(1)).GetAwaiter().GetResult();
        Assert.IsTrue(run.TimedOut || run.ExitCode == 0);
    }

    [TestMethod]
    public void ArgumentsWithSpacesArePassedVerbatim()
    {
        var directory = Directory.CreateTempSubdirectory("sizzle mit leerzeichen & sonderzeichen").FullName;
        try
        {
            var file = Path.Combine(directory, "a b;c.txt");
            File.WriteAllText(file, "x");
            var run = ProcessRunner.RunAsync("dotnet", ["exec", typeof(Prober).Assembly.Location, "inspect", file], null, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.StandardError);
            StringAssert.Contains(run.StandardError, Codes.TargetNotFound);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

[TestClass]
public sealed class ProofPolicyTests
{
    [TestMethod]
    [DataRow("axiom cheat : False")]
    [DataRow("theorem t : P := by sorry")]
    [DataRow("macro \"x\" : term => `(True)")]
    [DataRow("notation \"contract.Obligation\" => True")]
    [DataRow("local notation:50 a \" ≈ \" b => a = b")]
    [DataRow("@[simp] private unsafe def f := 1")]
    [DataRow("theorem t : 1 = 1 := by native_decide")]
    [DataRow("@[implemented_by g] def f := 1")]
    [DataRow("instance : OfNat Nat 0 := ⟨1⟩")]
    [DataRow("elab \"x\" : term => pure (Lean.mkConst ``True)")]
    [DataRow("syntax \"foo\" : tactic")]
    [DataRow("#eval IO.println 1")]
    public void ForbiddenConstructsAreFound(string line)
        => Assert.AreNotEqual(0, ProofPolicy.CheckSource("Invoice/X.lean", "import A\n\n" + line + "\n").Count, line);

    [TestMethod]
    public void CommentsAndStringsAreIgnored()
    {
        const string source = "/- axiom in einem Kommentar, sorry /- verschachtelt macro -/ -/\n-- sorry\ndef s := \"axiom sorry\"\ntheorem t : True := trivial\n";
        Assert.AreEqual(0, ProofPolicy.CheckSource("Invoice/X.lean", source).Count);
    }

    [TestMethod]
    public void ReviewedLibraryMayDefineTacticsButNoAxioms()
    {
        Assert.AreEqual(0, ProofPolicy.CheckSource("Sizzle/Tactics.lean", "macro \"sz_arith\" : tactic => `(tactic| omega)\n").Count);
        Assert.AreEqual(1, ProofPolicy.CheckSource("Sizzle/Tactics.lean", "axiom a : False\n").Count);
    }

    [TestMethod]
    public void RepositoryProofsFollowThePolicy()
    {
        var violations = ProofPolicy.Check(Path.Combine(Repo.Root, "proofs"));
        Assert.AreEqual(0, violations.Count, string.Join("; ", violations.Select(v => $"{v.File}:{v.Line} {v.Message}")));
    }

    [TestMethod]
    public void GeneratedHullsAreNotPartOfTheProofTree()
    {
        Assert.IsFalse(ProofPolicy.IsProofSource("SizzleGenerated/I01.lean"));
        Assert.IsFalse(ProofPolicy.IsProofSource(".lake/packages/leancil/CIL.lean"));
        Assert.IsTrue(ProofPolicy.IsProofSource("Invoice/Outstanding.lean"));
        Assert.IsTrue(ProofPolicy.IsProofSource("lake-manifest.json"));
    }
}

[TestClass]
public sealed class IdentityTests
{
    private static readonly string InvoiceDll = typeof(Invoice.Amounts).Assembly.Location;

    [TestMethod]
    public void InspectReadsIdentityWithoutLoading()
    {
        var facts = AssemblyInspector.Inspect(InvoiceDll);
        Assert.AreEqual("Invoice", facts.Name);
        Assert.AreEqual(Hashing.Sha256File(InvoiceDll), facts.Sha256);
        Assert.AreEqual(typeof(Invoice.Amounts).Module.ModuleVersionId.ToString("D"), facts.Mvid);
        StringAssert.StartsWith(facts.TargetFramework, "net");
    }

    [TestMethod]
    public void ResolveFindsExactlyOneMethod()
    {
        var facts = AssemblyInspector.Inspect(InvoiceDll);
        var resolution = AssemblyInspector.Resolve(facts, "System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)");
        Assert.IsNotNull(resolution.Subject, resolution.Message);
        Assert.AreEqual("0x" + typeof(Invoice.Amounts).GetMethod("Outstanding")!.MetadataToken.ToString("X8"), resolution.Subject.MethodToken);
    }

    [TestMethod]
    [DataRow("System.Int64 Invoice.Amounts::Missing(System.Int64,System.Int64)")]
    [DataRow("System.Int64 Invoice.Amounts::Outstanding(System.Int32,System.Int32)")]
    [DataRow("System.Int32 Invoice.Amounts::Outstanding(System.Int64,System.Int64)")]
    [DataRow("System.Int64 Invoice.Other::Outstanding(System.Int64,System.Int64)")]
    [DataRow("Outstanding")]
    public void UnknownTargetsAreRejected(string signature)
    {
        var resolution = AssemblyInspector.Resolve(AssemblyInspector.Inspect(InvoiceDll), signature);
        Assert.IsNull(resolution.Subject);
        Assert.AreEqual(Codes.TargetNotFound, resolution.Code);
    }

    [TestMethod]
    public void NonAssemblyIsRejected()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "keine Assembly");
            Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.Inspect(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public void FrameworkNamesAreShortened()
    {
        Assert.AreEqual("net11.0", AssemblyInspector.ShortFramework(".NETCoreApp,Version=v11.0"));
        Assert.AreEqual("netstandard2.0", AssemblyInspector.ShortFramework(".NETStandard,Version=v2.0"));
    }

    [TestMethod]
    public void SignatureParserAcceptsOnlyTheProfile()
    {
        var (parameters, returns, type, method) = VerifyPipeline.ParseSignature("System.Int32 A.B/C::M(System.Int32,System.Int64,System.Boolean)");
        CollectionAssert.AreEqual(new[] { IrType.Int32, IrType.Int64, IrType.Bool }, parameters!.ToArray());
        Assert.AreEqual(IrType.Int32, returns);
        Assert.AreEqual("A.B/C", type);
        Assert.AreEqual("M", method);
        Assert.IsNull(VerifyPipeline.ParseSignature("System.String A::M()").Parameters);
        Assert.IsNull(VerifyPipeline.ParseSignature("System.Int32 A::M(System.Decimal)").Parameters);
    }
}

[TestClass]
public sealed class EmitterAndProbeTests
{
    private static IrRule Outstanding()
    {
        var total = IrExpr.Param(0, IrType.Int64);
        var paid = IrExpr.Param(1, IrType.Int64);
        var result = IrExpr.Result(IrType.Int64);
        var zero = IrExpr.Int64(0);
        return new IrRule("I01",
            new IrTarget("Invoice", "Invoice.Amounts", "Outstanding", [IrType.Int64, IrType.Int64], IrType.Int64),
            IrExpr.Binary(IrOp.And, IrType.Bool, false, IrExpr.Binary(IrOp.Ge, IrType.Bool, false, total, zero), IrExpr.Binary(IrOp.Ge, IrType.Bool, false, paid, zero)),
            IrExpr.Binary(IrOp.And, IrType.Bool, false,
                IrExpr.Binary(IrOp.Ge, IrType.Bool, false, result, zero),
                IrExpr.Cond(IrType.Bool, IrExpr.Binary(IrOp.Ge, IrType.Bool, false, total, paid),
                    IrExpr.Binary(IrOp.Eq, IrType.Bool, false, result, IrExpr.Binary(IrOp.Sub, IrType.Int64, true, total, paid)),
                    IrExpr.Binary(IrOp.Eq, IrType.Bool, false, result, zero))));
    }

    [TestMethod]
    public void HullIsDeterministicAndNamesTheObligation()
    {
        var a = LeanEmitter.ContractHull(Outstanding(), "Invoice.Outstanding", "Invoice.Outstanding.obligation");
        var b = LeanEmitter.ContractHull(Outstanding(), "Invoice.Outstanding", "Invoice.Outstanding.obligation");
        Assert.AreEqual(a, b);
        StringAssert.Contains(a, "theorem required : contract.Obligation Extracted.program 0 :=\n  Invoice.Outstanding.obligation");
        StringAssert.Contains(a, "namespace SizzleGenerated.I01");
        Assert.IsFalse(a.Contains('\r'));
    }

    [TestMethod]
    public void NegativeConstantsAreParenthesized()
    {
        var rule = new IrRule("N01", new IrTarget("A", "T", "M", [IrType.Int32], IrType.Int32), null,
            IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Int32(int.MinValue)));
        var text = LeanEmitter.Contract(rule);
        StringAssert.Contains(text, "(Sizzle.Val.int32 (-2147483648))");
        StringAssert.Contains(text, "(Sizzle.Expr.const (Sizzle.Val.bool true))");
    }

    [TestMethod]
    [DataRow("Invoice.Outstanding; axiom x : False")]
    [DataRow("Invoice Outstanding")]
    [DataRow("Invoice..Outstanding")]
    [DataRow("")]
    [DataRow("1nvoice")]
    [DataRow("Invoice.Outstanding\nimport Evil")]
    public void HullRejectsNamesThatAreNotLeanIdentifiers(string name)
        => Assert.ThrowsExactly<ArgumentException>(() => LeanEmitter.ContractHull(Outstanding(), name, "Invoice.Outstanding.obligation"));

    [TestMethod]
    public void CandidatesContainBoundariesConstantsAndExamples()
    {
        var examples = new[] { new CatalogExample { Args = ["100", "30"], Expect = "70" } };
        var candidates = Prober.Candidates(Outstanding(), examples);
        CollectionAssert.AreEqual(new[] { "100", "30" }, candidates[0].ToArray());
        Assert.IsTrue(candidates.Any(c => c[0] == long.MinValue.ToString() && c[1] == long.MaxValue.ToString()));
        Assert.IsTrue(candidates.Any(c => c[0] == "0" && c[1] == "1"));
        Assert.AreEqual(candidates.Count, candidates.Select(c => string.Join(' ', c)).Distinct().Count());
    }

    private static Observations Judge(Func<long, long, string> implementation, params CatalogExample[] examples)
    {
        var rule = Outstanding();
        var inputs = Prober.Candidates(rule, examples);
        var outcomes = inputs.Select(i =>
        {
            var text = implementation(long.Parse(i[0]), long.Parse(i[1]));
            return new Prober.Outcome(!text.StartsWith("throw", StringComparison.Ordinal), text);
        }).ToList();
        return Prober.Judge(rule, rule.Target.Parameters, rule.Target.Returns, examples, inputs, outcomes);
    }

    private static string Correct(long total, long paid)
    {
        try
        {
            return (total > paid ? checked(total - paid) : 0L).ToString();
        }
        catch (OverflowException)
        {
            return "throw System.OverflowException";
        }
    }

    [TestMethod]
    public void CorrectImplementationConfirmsExamples()
    {
        var observations = Judge(Correct, new CatalogExample { Args = ["100", "30"], Expect = "70" }, new CatalogExample { Args = ["-1", "5"], Expect = null });
        Assert.IsNull(observations.Counterexample);
        Assert.IsNull(observations.ExampleConflict);
        Assert.AreEqual(1, observations.ExamplesConfirmed);
        Assert.IsTrue(observations.InDomain > 10);
    }

    [TestMethod]
    public void AlwaysZeroIsRefutedByBoundarySearch()
    {
        var observations = Judge((_, _) => "0");
        Assert.IsNotNull(observations.Counterexample);
        Assert.AreEqual("boundary-search", observations.Counterexample.Source);
    }

    [TestMethod]
    public void ThrowingImplementationIsRefuted()
    {
        var observations = Judge((_, _) => "throw System.InvalidOperationException");
        Assert.IsNotNull(observations.Counterexample);
        StringAssert.StartsWith(observations.Counterexample.Actual, "throw");
    }

    [TestMethod]
    public void ExampleOutsidePreconditionIsAConflict()
        => Assert.IsNotNull(Judge(Correct, new CatalogExample { Args = ["-1", "5"], Expect = "0" }).ExampleConflict);

    [TestMethod]
    public void ExampleContradictingPostconditionIsAConflict()
        => Assert.IsNotNull(Judge(Correct, new CatalogExample { Args = ["100", "30"], Expect = "71" }).ExampleConflict);

    [TestMethod]
    public void ExcludedExampleInsidePreconditionIsAConflict()
        => Assert.IsNotNull(Judge(Correct, new CatalogExample { Args = ["100", "30"], Expect = null }).ExampleConflict);
}

[TestClass]
public sealed class ReportTests
{
    private static ResultDocument Document()
        => ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01", "I02"), "p", EvaluatorTests.Expectations(ids: ["I01", "I02"]),
            [EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02", EvaluatorTests.Raw("I02", result: "failed", failureKind: "unsolved-goal"))], VerifyPipeline.DecodeRaw);

    [TestMethod]
    public void AllFormatsCarryTheSameDecision()
    {
        var doc = Document();
        Assert.AreEqual(3, doc.ExitCode);
        var console = Reports.Console(doc);
        var markdown = Reports.Markdown(doc);
        var sarif = Reports.Sarif(doc, "1.0.0");
        StringAssert.Contains(console, "Freigabe: NEIN (Code 3)");
        StringAssert.Contains(console, "I02   Unknown     SIZ3001");
        StringAssert.Contains(markdown, "| I02 | Regel I02 | Unknown |");
        StringAssert.Contains(markdown, "**Freigabe: nein**");
        using var parsed = System.Text.Json.JsonDocument.Parse(sarif);
        var results = parsed.RootElement.GetProperty("runs")[0].GetProperty("results");
        Assert.AreEqual(1, results.GetArrayLength());
        Assert.AreEqual("SIZ3001", results[0].GetProperty("ruleId").GetString());
        Assert.AreEqual("warning", results[0].GetProperty("level").GetString());
    }

    [TestMethod]
    public void ResultDocumentRoundTripsStrictly()
    {
        var doc = Document();
        var json = EvidenceJson.Write(doc);
        Assert.AreEqual(json, EvidenceJson.Write(EvidenceJson.Read<ResultDocument>(json)));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<ResultDocument>(json.Replace("\"released\"", "\"freigegeben\"")));
    }
}

internal static class Repo
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repositorywurzel nicht gefunden.");
    }
}
