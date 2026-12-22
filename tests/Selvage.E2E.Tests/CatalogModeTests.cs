using Selvage.Evidence;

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
        StringAssert.Contains(Result(outDir, "N02").Reason, "opcode 0x72");
        StringAssert.Contains(Result(outDir, "N03").Reason, "opcode 0x23");
        Assert.IsNull(Result(outDir, "N05").Subject);
        Assert.AreEqual(Hashing.Sha256File(legacy.Fixture.AssemblyPath), Result(outDir, "L01").Subject!.AssemblySha256);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "catalog.generated.json")), "A catalog file is not regenerated.");
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "N05", "subject.json")));
        StringAssert.Contains(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), "contract.ir.json")), "L01");

        // In the build format a rule from a catalog has no source location and is named by its id.
        var build = await Cli.RunAsync(Args("check", catalog, outDir, [.. subject, "--format", "msbuild"]));
        Assert.AreEqual(ExitCodes.TechnicalError, build.ExitCode, build.ToString());
        var lines = build.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.HasCount(7, lines, build.Out);
        foreach (var (id, code) in new[] { ("L01", Codes.ProofOpen), ("N01", Codes.UnsupportedExtraction), ("N05", Codes.TargetNotFound) })
        {
            Assert.IsTrue(lines.Any(l => l.StartsWith($"Selvage: error {code}:", StringComparison.Ordinal) && l.Contains(id, StringComparison.Ordinal)), build.Out);
        }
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
        StringAssert.Contains(noContracts.Out, "--contracts");
        StringAssert.Contains(brokenContracts.Out, "None.csproj");
        Assert.IsFalse(Directory.Exists(outDir));
    }
}
