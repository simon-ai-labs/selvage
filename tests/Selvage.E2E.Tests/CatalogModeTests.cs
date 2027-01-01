using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Selvage.E2E.Tests;

/// <summary>
/// verify and check with a protected catalog file instead of [Verify] in the project: the catalog
/// names assembly and method, the contract comes from a contract project, the DLL from --assembly.
/// </summary>
[TestClass]
public sealed class CatalogModeTests
{
    private const string Twice = "System.Int64 Legacy.Calc::Twice(System.Int64)";

    private static string Catalog(params string[] rules) => $$"""
        { "schema": "selvage.catalog/1", "catalogVersion": "e2e-1",
          "profiles": { "net11-release": { "targetFramework": "net11.0", "configuration": "Release" } },
          "rules": [ {{string.Join(",\n", rules)}} ] }
        """;

    private static string Rule(string id, string signature, string statement) => $$"""
        { "id": "{{id}}", "contractVersion": 1, "title": "Rule {{id}}", "owner": "e2e",
          "target": { "assembly": "Legacy", "signature": "{{signature}}" },
          "profiles": ["net11-release"], "level": "Cil",
          "statement": {{statement}},
          "proof": { "module": "Legacy.P{{id}}", "theorem": "Legacy.P{{id}}.obligation", "kind": "Manual" },
          "examples": [ { "args": ["1"], "expect": "2" } ] }
        """;

    private static string Named(string id, string signature)
        => Rule(id, signature, $$"""{ "kind": "named", "module": "Spec.Legacy", "definition": "Spec.Legacy.{{id}}" }""");

    private static string Contract(string id, string signature, string digest)
        => Rule(id, signature, $$"""{ "kind": "contract", "contractSha256": "{{digest}}" }""");

    private static string Write(string content)
    {
        var path = Path.Combine(E2E.NewDirectory("catalog"), "catalog.json");
        File.WriteAllText(path, content);
        return path;
    }

    private static string[] Args(string command, string? catalog, string outDir, params string[] extra)
        => [command, .. catalog is null ? Array.Empty<string>() : ["--catalog", catalog], "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot, "--out", outDir, .. extra];

    private static RuleResult Result(string outDir, string id) => E2E.ReadResult(outDir).Results.Single(r => r.Rule == id);

    private static void AssertRule(string outDir, string id, ResultStatus status, string code)
    {
        var rule = Result(outDir, id);
        Assert.AreEqual(status, rule.Status, $"{id}: {rule.Reason}");
        Assert.AreEqual(code, rule.Code, $"{id}: {rule.Reason}");
    }

    [TestMethod]
    public async Task EachCatalogRuleGetsItsOwnVerdict()
    {
        var legacy = await Shared.LegacyAsync();
        var catalog = Write(Catalog(
            Contract("L01", Twice, legacy.Digest),
            Contract("L02", "System.Int64 Legacy.Calc::Other(System.Int64)", legacy.Digest),
            Named("N01", "System.Int64 Legacy.Calc::Instance(System.Int64)"),
            Named("N02", "System.String Legacy.Calc::Greet(System.String)"),
            Named("N03", "System.Double Legacy.Calc::Half(System.Double)"),
            Named("N04", Twice),
            Named("N05", "System.Int64 Legacy.Calc::Absent(System.Int64)")));
        var outDir = legacy.Fixture.NewOut("catalog");
        string[] subject = ["--contracts", legacy.Fixture.ProjectPath, "--framework", "net11.0", "--assembly", "Legacy=" + legacy.Fixture.AssemblyPath];

        var run = await Cli.RunAsync(Args("verify", catalog, outDir, subject));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        AssertRule(outDir, "L01", ResultStatus.Unknown, Codes.ProofOpen);
        AssertRule(outDir, "L02", ResultStatus.Error, Codes.ContractMissing);
        AssertRule(outDir, "N01", ResultStatus.Unsupported, Codes.UnsupportedExtraction);
        AssertRule(outDir, "N02", ResultStatus.Unsupported, Codes.UnsupportedExtraction);
        AssertRule(outDir, "N03", ResultStatus.Unsupported, Codes.UnsupportedExtraction);
        AssertRule(outDir, "N04", ResultStatus.Unknown, Codes.ProofOpen);
        AssertRule(outDir, "N05", ResultStatus.Error, Codes.TargetNotFound);
        StringAssert.Contains(Result(outDir, "N02").Reason, "uses System.String::Trim, which is not part of the assembly");
        StringAssert.Contains(Result(outDir, "N03").Reason, "opcode 0x23");

        // What is missing is the rule at the method or a contract, not a strategy of the automation.
        StringAssert.Contains(Result(outDir, "L01").Reason, "[Verify]");
        StringAssert.Contains(Result(outDir, "N04").Reason, "Spec.Legacy.N04");
        Assert.IsNull(Result(outDir, "N05").Subject);
        Assert.AreEqual(Hashing.Sha256File(legacy.Fixture.AssemblyPath), Result(outDir, "L01").Subject!.AssemblySha256);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "catalog.generated.json")), "A catalog file is not regenerated.");
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "N05", "subject.json")));
        StringAssert.Contains(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), "contract.ir.json")), "L01");

        // In the build format a rule from a catalog has no source location and is named by its id.
        var build = await Cli.RunAsync(Args("check", catalog, outDir, [.. subject, "--format", "msbuild"]));
        Assert.AreEqual(ExitCodes.TechnicalError, build.ExitCode, build.ToString());
        var lines = build.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.HasCount(9, lines, build.Out);
        Assert.AreEqual("Selvage: " + ProofWorkspace.NotCompared, lines[^2].TrimEnd(), "One line for each rule, and what the tool of a checkout cannot compare.");
        Assert.StartsWith("Selvage: Explanations: ", lines[^1]); // issue 212
        foreach (var (id, code) in new[] { ("L01", Codes.ProofOpen), ("N01", Codes.UnsupportedExtraction), ("N05", Codes.TargetNotFound) })
        {
            Assert.IsTrue(lines.Any(l => l.StartsWith($"Selvage: error {code}:", StringComparison.Ordinal) && l.Contains(id, StringComparison.Ordinal)), build.Out);
        }
    }

    /// <summary>The catalog that <c>selvage catalog</c> writes for the project.</summary>
    private static async Task<string> DerivedAsync(Fixture fixture)
    {
        var path = Path.Combine(E2E.NewDirectory("derived"), "catalog.json");
        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath, "--out", path);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        return path;
    }

    private static string[] Subject(Fixture fixture, params string[] extra)
        => ["--contracts", fixture.ProjectPath, "--assembly", fixture.Name + "=" + fixture.AssemblyPath, .. extra];

    private static async Task AssertRejectedAsync(string catalog, string message, params string[] subject)
    {
        foreach (var command in new[] { "verify", "check" })
        {
            var run = await Cli.RunAsync(Args(command, catalog, Path.Combine(E2E.NewDirectory("rejected"), "out"), subject));
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, message, command);
        }
    }

    [TestMethod]
    public async Task ProtectedCatalogKeepsAProofForAnotherDllButNotForAnotherVersion()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut("protected");
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut("build"))).ExitCode);
        var catalog = await DerivedAsync(fixture);
        var before = Hashing.Sha256File(fixture.AssemblyPath);
        async Task<RuleResult> Verify()
        {
            var run = await Cli.RunAsync(Args("verify", catalog, outDir, Subject(fixture, "--reuse")));
            Assert.AreEqual(0, run.ExitCode, run.ToString());
            return E2E.ReadResult(outDir).Results.Single();
        }

        Assert.AreEqual(true, (await Verify()).FreshProof);

        // Another DLL with the same method.
        fixture.WriteSource(Sources.Ledger() + "\n// end\n");
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut("build"))).ExitCode);
        Assert.AreNotEqual(before, Hashing.Sha256File(fixture.AssemblyPath));
        var kept = await Verify();
        Assert.AreEqual(false, kept.FreshProof);
        Assert.IsNull(kept.ProvenFor);
        Assert.AreEqual(ProofIndex.FileName, kept.ProvenIn);

        // Somebody gave the catalog another version: evidence for the earlier one does not count.
        var content = E2E.ReadJson(catalog);
        content["catalogVersion"] = "approved-2";
        File.WriteAllText(catalog, content.ToJsonString());
        Assert.AreEqual(true, (await Verify()).FreshProof);
    }

    [TestMethod]
    public async Task DerivedCatalogWithItsProjectIsProvenByTheSameProofAsTheProject()
    {
        var sample = await Shared.SampleAsync();
        var catalog = await DerivedAsync(sample.Fixture);
        var outDir = sample.Fixture.NewOut("derived");

        var run = await Cli.RunAsync(Args("verify", catalog, outDir, Subject(sample.Fixture)));

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.IsTrue(result.Released);
        var direct = E2E.ReadResult(sample.OutDir);
        Assert.HasCount(direct.Results.Count, result.Results);
        foreach (var expected in direct.Results)
        {
            var actual = Result(outDir, expected.Rule);
            Assert.AreEqual(ResultStatus.Proven, actual.Status, actual.Reason);
            Assert.AreEqual(expected.Statement, actual.Statement);
            Assert.AreEqual(expected.ContractSha256, actual.ContractSha256);
            Assert.AreEqual(expected.StrategySha256, actual.StrategySha256);
            Assert.AreEqual(expected.Subject!.AssemblySha256, actual.Subject!.AssemblySha256);
            Assert.AreEqual(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(sample.OutDir), expected.Rule, "hull.lean")),
                File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), expected.Rule, "hull.lean")));
        }

        // check decides the same about the same evidence, and not about another contract project.
        var check = await Cli.RunAsync(Args("check", catalog, outDir, Subject(sample.Fixture)));
        Assert.AreEqual(0, check.ExitCode, check.ToString());
        var changed = Fixture.Create("Sample", Sources.Sample.Replace("first ? r == a : r == b", "first ? r == a : true", StringComparison.Ordinal));
        var stale = await Cli.RunAsync(Args("check", catalog, outDir, "--contracts", changed.ProjectPath, "--assembly", "Sample=" + sample.Fixture.AssemblyPath));
        Assert.AreEqual(ExitCodes.TechnicalError, stale.ExitCode, stale.ToString());
        StringAssert.Contains(stale.Out, Codes.ContractMismatch);
    }

    [TestMethod]
    public async Task BrokenAndUncoveredMethodsOfADerivedCatalogAreNeverProven()
    {
        var broken = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var open = Fixture.Create("Open", Sources.Open);

        var refuted = await Cli.RunAsync(Args("verify", await DerivedAsync(broken), broken.NewOut(), Subject(broken, "--format", "msbuild")));
        var uncovered = await Cli.RunAsync(Args("verify", await DerivedAsync(open), open.NewOut(), Subject(open, "--format", "msbuild")));

        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.Out, broken.SourcePath + "(14,");
        StringAssert.Contains(refuted.Out, Codes.Refuted + ": Method Outstanding is refuted. Input (total = ");
        Assert.AreEqual(ExitCodes.Open, uncovered.ExitCode, uncovered.ToString());
        StringAssert.Contains(uncovered.Out, open.SourcePath + "(8,24)");
        StringAssert.Contains(uncovered.Out, "SumTo contains a loop");
    }

    [TestMethod]
    public async Task CatalogThatDoesNotMatchItsContractProjectIsRejected()
    {
        var sample = (await Shared.SampleAsync()).Fixture;
        var catalog = await DerivedAsync(sample);
        var text = File.ReadAllText(catalog);
        var rules = EvidenceJson.Read<Catalog>(text).Rules;
        var (first, second) = (rules[0], rules[1]);

        // Another digest than the contract in the source: the method stays unreleased although its proof succeeds.
        var digest = Write(text.Replace(first.Statement.ContractSha256!, new string('0', 64), StringComparison.Ordinal));
        var outDir = sample.NewOut("digest");
        var run = await Cli.RunAsync(Args("verify", digest, outDir, Subject(sample)));
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        AssertRule(outDir, first.Id, ResultStatus.Error, Codes.ContractMismatch);
        AssertRule(outDir, second.Id, ResultStatus.Proven, "SEL0000");

        // Another method under the same rule.
        var method = Write(text.Replace(first.Target.Signature, second.Target.Signature, StringComparison.Ordinal));
        outDir = sample.NewOut("method");
        run = await Cli.RunAsync(Args("verify", method, outDir, Subject(sample)));
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        AssertRule(outDir, first.Id, ResultStatus.Error, Codes.TargetNotFound);
        AssertRule(outDir, second.Id, ResultStatus.Proven, "SEL0000");

        // A marked method without a rule in the catalog, and a profile that is not the known one.
        var fewer = Write(EvidenceJson.Write(EvidenceJson.Read<Catalog>(text) with { Rules = [first] }));
        await AssertRejectedAsync(fewer, $"{Codes.CatalogInvalid}: The method '{second.Target.Signature}' carries [Verify]", Subject(sample));
        await AssertRejectedAsync(Write(text.Replace("\"net11.0\"", "\"net10.0\"", StringComparison.Ordinal)), $"{Codes.CatalogInvalid}: The catalog describes the profile", Subject(sample));
    }

    /// <summary>The refuted rule leaves the required set by hand: another profile, or a rule that is said to supersede it (issue 331). The run says so and leaves no receipt.</summary>
    [TestMethod]
    [DataRow(false, DisplayName = "another profile")]
    [DataRow(true, DisplayName = "superseded")]
    public async Task RefutedRuleThatTheCatalogTakesOutOfTheProfileIsNotReleased(bool superseded)
    {
        var fixture = Fixture.Create("Prices", """
            using Selvage;

            public static class Prices
            {
                [Verify]
                public static int Value(int x)
                {
                    Spec.Ensures((int r) => r == x);

                    return x;
                }

                [Verify]
                public static int Other(int x)
                {
                    Spec.Ensures((int r) => r == x);

                    return x == 7 ? 8 : x;
                }
            }
            """);
        var catalog = E2E.ReadJson(await DerivedAsync(fixture));
        catalog["profiles"]!["later"] = catalog["profiles"]![E2E.Profile]!.DeepClone();
        var whole = Write(catalog.ToJsonString());
        var (value, other) = (catalog["rules"]!.AsArray().Single(r => (string?)r!["title"] == "Value")!, catalog["rules"]!.AsArray().Single(r => (string?)r!["title"] == "Other")!);
        if (superseded)
        {
            other["supersededBy"] = (string?)value["id"];
        }
        else
        {
            other["profiles"] = new JsonArray("later");
        }

        var outDir = fixture.NewOut("taken-out");
        var receipt = Path.Combine(E2E.ProfileDirectory(outDir), EvidenceStore.ReceiptFile);
        var changed = Write(catalog.ToJsonString());
        foreach (var command in new[] { "verify", "check" })
        {
            var run = await Cli.RunAsync(Args(command, changed, outDir, Subject(fixture)));
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, $"{Codes.CatalogInvalid}: The method 'System.Int32 Prices::Other(System.Int32)' carries [Verify], but the catalog requires no rule {(string?)other["id"]} for it in the profile '{E2E.Profile}'.");
            Assert.DoesNotContain("Prices::Value", run.Out);
            Assert.IsFalse(File.Exists(receipt), command);
        }

        // The neighbour: a second profile alone changes nothing, and the run gets as far as the refutation.
        var full = await Cli.RunAsync(Args("verify", whole, outDir, Subject(fixture)));
        Assert.AreEqual(ExitCodes.Refuted, full.ExitCode, full.ToString());
        AssertRule(outDir, (string)value["id"]!, ResultStatus.Proven, "SEL0000");
        AssertRule(outDir, (string)other["id"]!, ResultStatus.Refuted, Codes.Refuted);
        Assert.IsFalse(File.Exists(receipt));
    }

    [TestMethod]
    public async Task RuleOfTheContractProjectThatTheCatalogDoesNotNameIsRejected()
    {
        // With L01 in the catalog the same project is read and the rule stays open (EachCatalogRuleGetsItsOwnVerdict).
        var legacy = await Shared.LegacyAsync();

        await AssertRejectedAsync(Write(Catalog(Named("N04", Twice))), $"{Codes.CatalogInvalid}: The contract project declares the rule L01 with Verify.For, but the catalog does not require it in the profile '{E2E.Profile}'.", Subject(legacy.Fixture));
    }

    [TestMethod]
    public async Task InputsOfACatalogRunAreBoundLikeThoseOfAProject()
    {
        var sample = (await Shared.SampleAsync()).Fixture;
        var catalog = await DerivedAsync(sample);

        // Compiler inputs that cannot be used are not passed over.
        await AssertRejectedAsync(catalog, $"{Codes.CatalogInvalid}: The compiler inputs", Subject(sample, "--compilation", Path.Combine(sample.Directory, "none.txt")));

        // A DLL with a method that the sources do not declare.
        var more = Fixture.Create("Sample", Sources.Sample.Replace("[Verify]\n    public static long Pick", "public static long Extra(long a) => a;\n\n    [Verify]\n    public static long Pick", StringComparison.Ordinal));
        await DerivedAsync(more);
        await AssertRejectedAsync(catalog, "Extra(System.Int64)", "--contracts", sample.ProjectPath, "--assembly", "Sample=" + more.AssemblyPath);

        // An approval binds the contracts here as well; a catalog written anew does not replace it.
        var ledger = Fixture.Create("Ledger", Sources.Ledger());
        var required = Path.Combine(ledger.Directory, "selvage.required.json");
        var approve = await ledger.RunAsync("approve", ledger.NewOut(), "--required", required);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());
        var kept = await Cli.RunAsync(Args("verify", await DerivedAsync(ledger), ledger.NewOut("kept"), Subject(ledger, "--required", required)));
        Assert.AreEqual(0, kept.ExitCode, kept.ToString());
        ledger.WriteSource(Sources.Ledger().Replace("total >= 0L && paid >= 0L", "total >= 0L && paid == 0L", StringComparison.Ordinal));
        await AssertRejectedAsync(await DerivedAsync(ledger), Codes.ContractMismatch + ": The contract of Outstanding", Subject(ledger, "--required", required));

        // Nor is the approval passed over if it is not named: it lies next to the contract project.
        await AssertRejectedAsync(await DerivedAsync(ledger), Codes.ContractMismatch + ": The contract of Outstanding", Subject(ledger));
    }

    [TestMethod]
    [DataRow("checked(a * 2L)", "2", ExitCodes.Open, ResultStatus.Unknown, Codes.ProofOpen, DisplayName = "correct")]
    [DataRow("a == 1L ? 2L : 0L", "2", ExitCodes.Refuted, ResultStatus.Refuted, Codes.Refuted, DisplayName = "wrong")]
    [DataRow("checked(a * 2L)", "two", ExitCodes.TechnicalError, ResultStatus.Error, Codes.WitnessMissing, DisplayName = "unreadable example")]
    public async Task ContractRuleOfACatalogIsSearchedForACounterexample(string body, string expect, int exit, ResultStatus status, string code)
    {
        var legacy = await Shared.LegacyAsync();
        var fixture = Fixture.Create("Legacy", Sources.Legacy.Replace("checked(a * 2L)", body, StringComparison.Ordinal));
        Assert.AreEqual(0, (await Cli.RunAsync("bind", "--contracts", fixture.ProjectPath)).ExitCode);
        var catalog = Write(Catalog(Contract("L01", Twice, legacy.Digest)).Replace("\"expect\": \"2\"", $"\"expect\": \"{expect}\"", StringComparison.Ordinal));
        var outDir = fixture.NewOut("search");

        var run = await Cli.RunAsync(Args("verify", catalog, outDir, "--contracts", fixture.ProjectPath, "--framework", "net11.0", "--assembly", "Legacy=" + fixture.AssemblyPath));

        Assert.AreEqual(exit, run.ExitCode, run.ToString());
        AssertRule(outDir, "L01", status, code);
    }

    [TestMethod]
    public async Task CheckWithAContractProjectBuildsNothing()
    {
        var legacy = await Shared.LegacyAsync();
        var delivery = Path.Combine(E2E.NewDirectory("shipped"), "Legacy.dll");
        File.Copy(legacy.Fixture.AssemblyPath, delivery);
        var digest = Hashing.Sha256File(delivery);
        var unbuilt = Fixture.Create("Legacy", Sources.Legacy);
        var catalog = Write(Catalog(Contract("L01", Twice, legacy.Digest)));
        var outDir = unbuilt.NewOut("check");

        var run = await Cli.RunAsync(Args("check", catalog, outDir, "--contracts", unbuilt.ProjectPath, "--framework", "net11.0", "--assembly", "Legacy=" + delivery));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var bin = Path.Combine(unbuilt.Directory, "bin");
        Assert.IsTrue(!Directory.Exists(bin) || Directory.GetFiles(bin, "*", SearchOption.AllDirectories).Length == 0, "check decides about what exists; it builds nothing.");
        Assert.IsFalse(File.Exists(unbuilt.AssemblyPath));
        Assert.AreEqual(digest, Hashing.Sha256File(delivery));
        AssertRule(outDir, "L01", ResultStatus.Error, Codes.MissingResult);
    }

    [TestMethod]
    public async Task ContractForAnotherMethodThanTheCatalogNamesIsRejected()
    {
        var legacy = await Shared.LegacyAsync();
        var catalog = Write(Catalog(Contract("L01", "System.Int64 Legacy.Calc::Other(System.Int64)", legacy.Digest)));
        var outDir = legacy.Fixture.NewOut("other-target");

        var run = await Cli.RunAsync(Args("verify", catalog, outDir, "--contracts", legacy.Fixture.ProjectPath, "--assembly", "Legacy=" + legacy.Fixture.AssemblyPath));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        AssertRule(outDir, "L01", ResultStatus.Error, Codes.TargetNotFound);
        StringAssert.Contains(Result(outDir, "L01").Reason, Twice);
    }

    /// <summary>A name that lies outside the heap is found only by the checks of the whole DLL. That is an error, and not SEL1101, which a project can turn into a warning.</summary>
    // issue 497
    [TestMethod]
    public async Task DamageThatOnlyTheChecksOfTheWholeDllFindIsAnError()
    {
        var legacy = await Shared.LegacyAsync();
        var bytes = File.ReadAllBytes(legacy.Fixture.AssemblyPath);
        using (var pe = new PEReader(new MemoryStream(bytes.ToArray())))
        {
            var md = pe.GetMetadataReader();
            Assert.IsGreaterThan(0, md.MemberReferences.Count);
            // ECMA-335 II.22.25: the class, which takes two bytes here, then the name.
            BitConverter.GetBytes((ushort)0xFFF0).CopyTo(bytes, pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MemberRef) + 2);
        }

        var damaged = Path.Combine(E2E.NewDirectory("damaged"), "Legacy.dll");
        File.WriteAllBytes(damaged, bytes);
        var outDir = legacy.Fixture.NewOut("damaged");

        var run = await Cli.RunAsync(Args("verify", Write(Catalog(Contract("L01", Twice, legacy.Digest), Named("N04", Twice))), outDir, "--contracts", legacy.Fixture.ProjectPath, "--framework", "net11.0", "--assembly", "Legacy=" + damaged));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        foreach (var id in new[] { "L01", "N04" })
        {
            AssertRule(outDir, id, ResultStatus.Error, Codes.TargetNotFound);
            StringAssert.StartsWith(Result(outDir, id).Reason, $"The body of '{Twice}' cannot be read: ");
        }
    }

    [TestMethod]
    public async Task AssemblyThatIsMissingUnreadableOrAnotherOneIsRejected()
    {
        var legacy = await Shared.LegacyAsync();
        var catalog = Write(Catalog(Named("N04", Twice)));
        var noDll = Path.Combine(E2E.NewDirectory("not-a-dll"), "Legacy.dll");
        File.WriteAllText(noDll, "not an assembly");
        var none = legacy.Fixture.NewOut("none");
        var absent = legacy.Fixture.NewOut("absent");
        var unreadable = legacy.Fixture.NewOut("unreadable");
        var other = legacy.Fixture.NewOut("other");

        var runs = new[]
        {
            await Cli.RunAsync(Args("verify", catalog, none)),
            await Cli.RunAsync(Args("verify", catalog, absent, "--assembly", "Legacy=" + noDll + ".missing")),
            await Cli.RunAsync(Args("verify", catalog, unreadable, "--assembly", "Legacy=" + noDll)),
            await Cli.RunAsync(Args("verify", catalog, other, "--assembly", "Legacy=" + E2E.ContractsDll)),
        };

        Assert.IsTrue(runs.All(r => r.ExitCode == ExitCodes.TechnicalError), string.Join("\n", runs.Select(r => r.ToString())));
        AssertRule(none, "N04", ResultStatus.Error, Codes.TargetNotFound);
        AssertRule(absent, "N04", ResultStatus.Error, Codes.TargetNotFound);
        AssertRule(unreadable, "N04", ResultStatus.Error, Codes.TargetNotFound);
        AssertRule(other, "N04", ResultStatus.Error, Codes.SubjectMismatch);
        StringAssert.Contains(Result(unreadable, "N04").Reason, noDll);
        StringAssert.Contains(Result(other, "N04").Reason, "Selvage.Contracts");
    }

    [TestMethod]
    public async Task UnusableCatalogStopsTheRunBeforeAnyJob()
    {
        var legacy = await Shared.LegacyAsync();
        var outDir = Path.Combine(E2E.NewDirectory("bad-catalog"), "out");
        var absent = Path.Combine(E2E.NewDirectory("catalog"), "none.json");
        var invalid = Write("{ \"schema\": \"selvage.catalog/0\", \"catalogVersion\": \"1\", \"profiles\": {}, \"rules\": [] }");
        var contracts = Write(Catalog(Contract("L01", Twice, legacy.Digest)));

        var notFound = await Cli.RunAsync(Args("verify", absent, outDir));
        var wrongSchema = await Cli.RunAsync(Args("check", invalid, outDir, "--format", "msbuild"));
        var noContracts = await Cli.RunAsync(Args("verify", contracts, outDir, "--assembly", "Legacy=" + legacy.Fixture.AssemblyPath));
        var brokenContracts = await Cli.RunAsync(Args("verify", contracts, outDir, "--contracts", Path.Combine(E2E.WorkRoot, "none", "None.csproj")));

        foreach (var run in new[] { notFound, wrongSchema, noContracts, brokenContracts })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        }

        StringAssert.Contains(notFound.Out, Codes.CatalogInvalid);
        StringAssert.Contains(notFound.Out, absent);
        StringAssert.StartsWith(wrongSchema.Out, "Selvage: error " + Codes.CatalogInvalid + ":");
        StringAssert.Contains(wrongSchema.Out, "selvage.catalog/0");
        StringAssert.Contains(noContracts.Out, Codes.CatalogInvalid);
        StringAssert.Contains(noContracts.Out, "--contracts");
        StringAssert.Contains(brokenContracts.Out, "None.csproj");
        Assert.IsFalse(Directory.Exists(outDir));
    }
}
