namespace Selvage.Tests;

[TestClass]
public sealed class CatalogTests
{
    private static string Json(string rules, string profiles = "\"p\": { \"targetFramework\": \"net11.0\", \"configuration\": \"Release\" }")
        => $$"""{ "schema": "selvage.catalog/1", "catalogVersion": "1", "profiles": { {{profiles}} }, "rules": [ {{rules}} ] }""";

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
        Assert.HasCount(1, CatalogLoader.RequiredSet(loaded.Catalog!, "p"));
    }

    [TestMethod]
    public void RepositoryCatalogIsValid()
    {
        var loaded = CatalogLoader.Load(File.ReadAllText(Path.Combine(Repo.Root, "tests", "fixtures", "catalog.json")));
        Assert.IsTrue(loaded.Ok, string.Join("; ", loaded.Errors));
        Assert.IsGreaterThanOrEqualTo(3, CatalogLoader.RequiredSet(loaded.Catalog!, "net11-release").Count);
    }

    [TestMethod]
    public void EmptyRuleListIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json("")).Ok);

    [TestMethod]
    public void UnknownFieldIsRejected() => RejectedFor(Json(Rule(extra: ", \"optional\": true")), "'optional'");

    [TestMethod]
    public void DuplicateKeyIsRejected()
        => RejectedFor(Json(Rule()).Replace("\"catalogVersion\": \"1\"", "\"catalogVersion\": \"1\", \"catalogVersion\": \"2\""), "'catalogVersion'");

    private static void RejectedFor(string json, string reason)
    {
        var loaded = CatalogLoader.Load(json);
        Assert.IsFalse(loaded.Ok);
        Assert.Contains(reason, loaded.Errors.Single());
    }

    [TestMethod]
    public void DuplicateRuleIdIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule() + "," + Rule())).Ok);

    [TestMethod]
    public void InvalidRuleIdIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule(id: "i-01"))).Ok);

    [TestMethod]
    public void UndefinedProfileIsRejected() => Assert.IsFalse(CatalogLoader.Load(Json(Rule(profiles: "\"q\""))).Ok);

    [TestMethod]
    public void RuleWithoutAdmissibleExampleIsRejected()
        => Assert.IsFalse(CatalogLoader.Load(Json(Rule(examples: "{ \"args\": [\"1\", \"2\"], \"expect\": null }"))).Ok);

    /// <summary>A level has a name. The reader took the number of it, and also one that no level has.</summary>
    [TestMethod] // issue 482
    public void LevelAsANumberIsRejected()
    {
        Assert.IsTrue(CatalogLoader.Load(Json(Rule())).Ok);
        foreach (var level in new[] { "2", "7", "\"2\"" })
        {
            var catalog = System.Text.Json.Nodes.JsonNode.Parse(Json(Rule()))!;
            catalog["rules"]![0]!["level"] = System.Text.Json.Nodes.JsonNode.Parse(level);
            StringAssert.StartsWith(CatalogLoader.Load(catalog.ToJsonString()).Errors.Single(), "The catalog is not a valid document: ", level);
        }
    }

    /// <summary>The reader of the runtime refuses a null as a property, but not in a list or in the profiles.</summary>
    [TestMethod]
    [DataRow("null", null, null, DisplayName = "a rule")]
    [DataRow(null, "null", null, DisplayName = "the profile of a rule")]
    [DataRow(null, null, "null", DisplayName = "an example")]
    [DataRow(null, null, "{ \"args\": [null], \"expect\": \"1\" }", DisplayName = "an argument of an example")]
    public void NullAsAnEntryIsRejected(string? rule, string? profiles, string? examples)
    {
        var loaded = CatalogLoader.Load(Json(rule ?? (profiles is not null ? Rule(profiles: profiles) : Rule(examples: examples!))));
        Assert.IsNull(loaded.Catalog);
        Assert.AreEqual("The catalog is not a valid document: A list or a map has null as an entry.", loaded.Errors.Single());
    }

    [TestMethod]
    public void NullInPlaceOfAProfileIsRejected()
    {
        var catalog = System.Text.Json.Nodes.JsonNode.Parse(Json(Rule()))!;
        catalog["profiles"]!["p"] = null;
        Assert.AreEqual("The catalog is not a valid document: A list or a map has null as an entry.", CatalogLoader.Load(catalog.ToJsonString()).Errors.Single());
    }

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
        var fields = new Dictionary<string, string> { ["assembly"] = "a", ["signature"] = "s", ["hull"] = "h", ["proofs"] = "p", ["lean"] = "t", ["selvage"] = "v", ["profile"] = "f" };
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
        Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile("short  a\n"));
        Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile($"{digest}  a\n{digest}  a\n"));
        Assert.ThrowsExactly<FormatException>(() => Hashing.ParseDigestFile($"{new string('A', 64)}  a\n"));
    }

    [TestMethod]
    public void TreeDigestSeesContentAndNames()
    {
        var root = Directory.CreateTempSubdirectory("selvage-tree").FullName;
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
public sealed class ProcessArgumentTests
{
    [TestMethod]
    public void ArgumentsWithSpacesArePassedVerbatim()
    {
        var directory = Directory.CreateTempSubdirectory("selvage with spaces & special characters").FullName;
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

/// <summary>How values reach MSBuild and where a tool is looked for.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ProcessValueTests
{
    /// <summary>MSBuild ends a property at a semicolon or a comma and takes the rest for further ones (GHSA-cg7h-qmg9-wvh3).</summary>
    [TestMethod]
    [DataRow("net11.0", "-p:TargetFramework=net11.0")]
    [DataRow("net11.0;PreBuildEvent=touch x", "-p:TargetFramework=net11.0%3BPreBuildEvent=touch x")]
    [DataRow("a,b=%3B", "-p:TargetFramework=a%2Cb=%253B")]
    public void AValueStaysOneProperty(string value, string expected) => Assert.AreEqual(expected, ContractProject.Property("TargetFramework", value));

    /// <summary>A program is never taken from the directory somebody happens to work in, also not if the search path says so (GHSA-f3mp-rgpq-v33g).</summary>
    [TestMethod]
    public void AToolIsNotLookedForInTheCurrentDirectory()
    {
        using var directory = new TempDirectory();
        var (path, current) = (Environment.GetEnvironmentVariable("PATH"), Environment.CurrentDirectory);
        var tool = "selvage-tool-of-nobody" + (OperatingSystem.IsWindows() ? ".exe" : "");
        File.WriteAllText(Path.Combine(directory.Path, tool), "");
        try
        {
            Environment.CurrentDirectory = directory.Path;
            foreach (var entry in new[] { ".", "", "sub/..", Path.GetFileName(directory.Path) + "/../." })
            {
                Environment.SetEnvironmentVariable("PATH", entry + Path.PathSeparator + path);
                Assert.IsNull(ProcessRunner.Locate("selvage-tool-of-nobody"), entry);
            }

            Environment.SetEnvironmentVariable("PATH", "." + Path.PathSeparator + directory.Path);
            Assert.AreEqual(Path.Combine(directory.Path, tool), ProcessRunner.Locate("selvage-tool-of-nobody"));
        }
        finally
        {
            Environment.CurrentDirectory = current;
            Environment.SetEnvironmentVariable("PATH", path);
        }
    }
}

[TestClass]
public sealed class ProofPolicyTests
{
    [TestMethod]
    [DataRow("axiom cheat : False", "The declaration 'axiom' is not allowed in proof modules.")]
    [DataRow("theorem t : P := by sorry", "'sorry' is not allowed in proof modules.")]
    [DataRow("macro \"x\" : term => `(True)", "The declaration 'macro' is not allowed in proof modules.")]
    [DataRow("notation \"contract.Obligation\" => True", "The declaration 'notation' is not allowed in proof modules.")]
    [DataRow("local notation:50 a \" ≈ \" b => a = b", "The declaration 'notation' is not allowed in proof modules.")]
    [DataRow("@[simp] private unsafe def f := 1", "The declaration 'unsafe' is not allowed in proof modules.")]
    [DataRow("theorem t : 1 = 1 := by native_decide", "'native_decide' is not allowed in proof modules.")]
    [DataRow("@[implemented_by g] def f := 1", "'implemented_by' is not allowed in proof modules.")]
    [DataRow("instance : OfNat Nat 0 := ⟨1⟩", "Instances for literals or coercions are not allowed in proof modules.")]
    [DataRow("elab \"x\" : term => pure (Lean.mkConst ``True)", "The declaration 'elab' is not allowed in proof modules.")]
    [DataRow("syntax \"foo\" : tactic", "The declaration 'syntax' is not allowed in proof modules.")]
    [DataRow("#eval IO.println 1", "'#eval' is not allowed in proof modules.")]
    [DataRow("set_option debug.skipKernelTC true in", "'set_option debug' is not allowed in proof modules.")]
    public void ForbiddenConstructsAreFound(string line, string message)
    {
        var violation = ProofPolicy.CheckSource("Invoice/X.lean", "import A\n\n" + line + "\n").Single();
        Assert.AreEqual(("Invoice/X.lean", 3, message), (violation.File, violation.Line, violation.Message));
    }

    [TestMethod]
    public void CommentsAndStringsAreIgnored()
    {
        const string source = "/- axiom in a comment, sorry /- nested macro -/ -/\n-- sorry\ndef s := \"axiom sorry\"\ntheorem t : True := trivial\n";
        Assert.IsEmpty(ProofPolicy.CheckSource("Invoice/X.lean", source));
    }

    [TestMethod]
    public void ReviewedLibraryMayDefineTacticsButNoAxioms()
    {
        Assert.IsEmpty(ProofPolicy.CheckSource("Selvage/Tactics.lean", "macro \"sel_arith\" : tactic => `(tactic| omega)\n"));
        Assert.IsEmpty(ProofPolicy.CheckSource("Selvage/Tactics.lean", "set_option maxHeartbeats 400000 in\n"));
        Assert.HasCount(1, ProofPolicy.CheckSource("Selvage/Tactics.lean", "axiom a : False\n"));
        Assert.HasCount(1, ProofPolicy.CheckSource("Selvage/Tactics.lean", "set_option debug.skipKernelTC true in\n"));
    }

    [TestMethod]
    public void RepositoryProofsFollowThePolicy()
    {
        var violations = ProofPolicy.Check(Path.Combine(Repo.Root, "proofs"));
        Assert.IsEmpty(violations, string.Join("; ", violations.Select(v => $"{v.File}:{v.Line} {v.Message}")));
    }

    [TestMethod]
    public void GeneratedHullsAreNotPartOfTheProofTree()
    {
        Assert.IsFalse(ProofPolicy.IsProofSource("SelvageGenerated/I01.lean"));
        Assert.IsFalse(ProofPolicy.IsProofSource(".lake/packages/other/Other.lean"));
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

    /// <summary>A reference is named, not placed: a name with a directory leads to no file (GHSA-9pwq-6w7x-29pg).</summary>
    [TestMethod]
    [DataRow("public static class T { public static int M() => new C().N; }", DisplayName = "a class")]
    [DataRow("public static class T { public static void M(E e) { } }", DisplayName = "an enum")]
    public void AReferenceWithADirectoryInItsNameIsRefused(string source)
    {
        using var directory = new TempDirectory();
        const string declared = "public class C { public int N; } public enum E { A }";
        var outside = Path.Combine(Directory.CreateDirectory(Path.Combine(directory.Path, "outside")).FullName, "Secret");
        File.WriteAllBytes(outside + ".dll", TestAssemblies.Compile("Secret", declared));
        var beside = Directory.CreateDirectory(Path.Combine(directory.Path, "beside")).FullName;
        foreach (var name in new[] { outside, "../outside/Secret", "..\\outside\\Secret" })
        {
            // No compiler takes such a name, so it is written over one of the same length.
            var usualName = new string('z', name.Length);
            var image = TestAssemblies.Compile("App", source, references: TestAssemblies.Compile(usualName, declared));
            System.Text.Encoding.UTF8.GetBytes(name).CopyTo(image, image.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(usualName)));
            using var subject = new AssemblyImage(image);
            var refused = Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.Inspect(subject, "App.dll", beside), name);
            StringAssert.Contains(refused.Message, "is no name of an assembly");
        }

        using var usual = new AssemblyImage(TestAssemblies.Compile("App", source, references: TestAssemblies.Compile("My Lib.x", declared)));
        Assert.IsFalse(AssemblyInspector.Inspect(usual, "App.dll", beside).References.ContainsKey("My Lib.x.dll"));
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
            File.WriteAllText(file, "not an assembly");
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
        var (parameters, returns, type, method) = MethodSignature.Parse("System.Int32 A.B/C::M(System.Int32,System.Int64,System.Boolean)");
        CollectionAssert.AreEqual(new[] { IrType.Int32, IrType.Int64, IrType.Bool }, parameters!.ToArray());
        Assert.AreEqual(IrType.Int32, returns);
        Assert.AreEqual("A.B/C", type);
        Assert.AreEqual("M", method);
        Assert.IsNull(MethodSignature.Parse("System.String A::M()").Parameters);
        Assert.IsNull(MethodSignature.Parse("System.Int32 A::M(System.Half)").Parameters);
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
        var a = LeanEmitter.AutoHull(Outstanding(), "namespace Extracted\nend Extracted\n", "  sorry");
        var b = LeanEmitter.AutoHull(Outstanding(), "namespace Extracted\nend Extracted\n", "  sorry");
        Assert.AreEqual(a, b);
        StringAssert.Contains(a, "theorem required : contract.Obligation Extracted.body := by\n");
        StringAssert.Contains(a, "namespace SelvageGenerated.I01");
        Assert.IsFalse(a.Contains('\r'));
    }

    [TestMethod]
    public void NegativeConstantsAreParenthesized()
    {
        var rule = new IrRule("N01", new IrTarget("A", "T", "M", [IrType.Int32], IrType.Int32), null,
            IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Int32(int.MinValue)));
        var text = LeanEmitter.Contract(rule);
        StringAssert.Contains(text, "(Selvage.Val.int32 (-2147483648))");
        StringAssert.Contains(text, "(Selvage.Expr.const (Selvage.Val.bool true))");
    }

    [TestMethod]
    public void CandidatesContainBoundariesConstantsAndExamples()
    {
        var examples = new[] { new CatalogExample { Args = ["100", "30"], Expect = "70" } };
        var candidates = Prober.Candidates(Outstanding(), examples);
        CollectionAssert.AreEqual(new[] { "100", "30" }, candidates[0].ToArray());
        Assert.Contains(c => c[0] == long.MinValue.ToString() && c[1] == long.MaxValue.ToString(), candidates);
        Assert.Contains(c => c[0] == "0" && c[1] == "1", candidates);
        Assert.HasCount(candidates.Count, candidates.Select(c => string.Join(' ', c)).Distinct());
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
        Assert.IsGreaterThan(10, observations.InDomain);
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
        => EvidenceSamples.OfTwoRules(EvidenceSamples.Bundle("I01"), EvidenceSamples.Bundle("I02", EvidenceSamples.Raw("I02", failureKind: "unsolved-goal")));

    [TestMethod]
    public void AllFormatsCarryTheSameDecision()
    {
        var doc = Document();
        Assert.AreEqual(3, doc.ExitCode);
        var console = Reports.Console(doc);
        var markdown = Reports.Markdown(doc);
        var sarif = Reports.Sarif(doc, "1.0.0");
        StringAssert.Contains(console, "Release: NO (code 3)");
        StringAssert.Contains(console, "I02   Unknown     SEL3001");
        StringAssert.Contains(markdown, "| I02 | Rule I02 | Unknown |");
        StringAssert.Contains(markdown, "**Release: no**");
        using var parsed = System.Text.Json.JsonDocument.Parse(sarif);
        var results = parsed.RootElement.GetProperty("runs")[0].GetProperty("results");
        Assert.AreEqual(1, results.GetArrayLength());
        Assert.AreEqual("SEL3001", results[0].GetProperty("ruleId").GetString());
        Assert.AreEqual("warning", results[0].GetProperty("level").GetString());
    }

    // issue 161
    [TestMethod]
    [DataRow("README.md")]
    [DataRow("README.de.md")]
    [DataRow("docs/quickstart.md")]
    [DataRow("docs/status.md")]
    [DataRow("docs/datasheet/Selvage-EN.tex")]
    public void DocumentationNamesTheSchemaThatIsWritten(string file)
    {
        var named = Regex.Matches(File.ReadAllText(Path.Join(Repo.Root, file)), @"selvage\.result/\d+")
            .Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(new[] { ResultDocument.SchemaId }, named, file);
    }

    // issue 161
    [TestMethod]
    public void ResultSchemaVersionMatchesTheIdentifier()
    {
        Assert.AreEqual(ResultDocument.SchemaId, $"selvage.result/{Document().SchemaVersion}");
    }

    [TestMethod]
    public void ResultDocumentRoundTripsStrictly()
    {
        var doc = Document();
        var json = EvidenceJson.Write(doc);
        Assert.AreEqual(json, EvidenceJson.Write(EvidenceJson.Read<ResultDocument>(json)));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<ResultDocument>(json.Replace("\"released\"", "\"approved\"")));
    }
}

internal static class Repo
{
    public static string Root { get; } = Find();

    /// <summary>
    /// Writes the lock of the repository with the SDK that a build in <paramref name="build"/> uses, and returns its path. For tests about
    /// what comes after the question for the SDK: they hold with every SDK this machine may have.
    /// </summary>
    public static string LockWithTheSdkOf(string build, string directory)
    {
        var run = Backend.Lean.ProcessRunner.RunAsync("dotnet", ["--version"], build, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
        Assert.AreEqual(0, run.ExitCode, run.StandardError);
        return LockWithSdk(run.StandardOutput.Trim(), directory);
    }

    public static string LockWithSdk(string sdk, string directory)
    {
        var pinned = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(Path.Combine(Root, "eng", "toolchain.lock.json")));
        var path = Path.Join(directory, "lock-" + sdk + ".json");
        File.WriteAllText(path, EvidenceJson.Write(pinned with { VerifierSdk = pinned.VerifierSdk with { Version = sdk } }));
        return path;
    }

    private static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
