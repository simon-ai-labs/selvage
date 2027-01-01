namespace Selvage.Tests;

/// <summary>
/// The receipt permits a delivery without a build. Which one a decision may leave behind is decided here without Lean; that a check keeps
/// the one of a proven build is shown by the end-to-end tests.
/// </summary>
[TestClass]
public sealed class ReceiptTests
{
    private const string ProfileName = "net11-release";

    private TempDirectory _directory = null!;

    [TestInitialize]
    public void WriteProject()
    {
        _directory = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(_directory.Path, "proofs"));
        File.WriteAllText(Path.Combine(_directory.Path, "proofs", "lakefile.toml"), ProofWorkspace.Lakefile("Rules"));
        Directory.CreateDirectory(Path.Combine(_directory.Path, "out", ProfileName));
        File.WriteAllText(Path.Combine(_directory.Path, "Rules.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup>
                <Reference Include="Selvage.Contracts">
                  <HintPath>{System.Security.SecurityElement.Escape(typeof(Selvage.VerifyAttribute).Assembly.Location)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_directory.Path, "Rules.cs"), """
            using Selvage;

            public static class Target
            {
                [Verify]
                public static int Same(int value)
                {
                    Spec.Ensures((int result) => result == value);
                    return value;
                }
            }
            """);
        File.WriteAllText(Receipt, "r0 net11-release Rules " + new string('0', 64) + "\n");
        File.WriteAllText(DecisionFile, "{}");
    }

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private string Receipt => Path.Combine(_directory.Path, "out", ProfileName, EvidenceStore.ReceiptFile);

    private string DecisionFile => Path.Combine(_directory.Path, "out", ProfileName, "result.json");

    private async Task<int> CheckAsync(string? lockFile = null, string profile = ProfileName, CancellationToken ct = default)
    {
        using var state = new ProcessState();
        return await Decision.DecideAsync(new VerifyOptions
        {
            Projects = [Path.Combine(_directory.Path, "Rules.csproj")],
            LockPath = lockFile ?? Path.Combine(Repo.Root, "eng", "toolchain.lock.json"),
            Profile = profile,
            ProofRoot = Path.Combine(_directory.Path, "proofs"),
            Library = Path.Combine(_directory.Path, "none"),
            OutDir = Path.Combine(_directory.Path, "out"),
            RunName = "later",
            Out = TextWriter.Null,
        }, ct);
    }

    [TestMethod]
    public async Task CheckThatRefusesTakesTheReceiptAway()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync());

        var result = EvidenceJson.Read<ResultDocument>(File.ReadAllText(DecisionFile));
        Assert.IsFalse(result.Released);
        Assert.AreEqual(Codes.MissingResult, result.Results.Single().Code, "It was decided: there is no evidence.");
        Assert.AreEqual("later", result.Run, "The result names the check that decided, also where no rule has a run.");
        Assert.IsNull(result.Results.Single().Run);
        Assert.IsFalse(File.Exists(Receipt));
    }

    /// <summary>Evidence that was damaged or changed by hand. The check ended with an exception, or with a message about a place that is not there.</summary>
    [TestMethod] // issue 482
    [DataRow("open", """{ "return": true, "clauses": [null] }""")]
    [DataRow("open", """{ "return": true, "clauses": [], "openLoops": [null] }""")]
    [DataRow("open", """{ "return": true, "clauses": [{ "place": {} }] }""")]
    [DataRow("hints", "[{}]")]
    [DataRow("failure", """{ "status": 7, "code": "SEL3001", "message": "m" }""")]
    public async Task DamagedEvidenceIsNamedAndTakesTheReceiptAway(string field, string value)
    {
        await CheckAsync();
        var rule = EvidenceJson.Read<ResultDocument>(File.ReadAllText(DecisionFile)).Results.Single().Rule;
        var evidence = JsonNode.Parse(EvidenceJson.Write(EvaluatorTests.Bundle().Evidence with { Rule = rule }))!;
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(_directory.Path, "out", ProfileName, rule)).FullName, JobFile.Evidence);
        async Task<List<string>> ProblemsAsync()
        {
            File.WriteAllText(file, evidence.ToJsonString());
            File.WriteAllText(Receipt, "r0 net11-release Rules " + new string('0', 64) + "\n");
            Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync());
            Assert.IsFalse(File.Exists(Receipt));
            return [.. EvidenceJson.Read<ResultDocument>(File.ReadAllText(DecisionFile)).Problems.Where(p => p.StartsWith(Codes.ReportInvalid, StringComparison.Ordinal))];
        }

        Assert.IsEmpty(await ProblemsAsync(), "Neighbouring case: the unchanged evidence can be read, and is refused only because there is no DLL.");
        evidence[field] = JsonNode.Parse(value);
        StringAssert.StartsWith((await ProblemsAsync()).Single(), $"{Codes.ReportInvalid}: {rule}/{JobFile.Evidence} is invalid: ");
    }

    [TestMethod]
    public async Task CheckThatCannotDecideTakesTheReceiptAway()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync(lockFile: Path.Combine(_directory.Path, "gone.json")));

        Assert.IsFalse(File.Exists(DecisionFile));
        Assert.IsFalse(File.Exists(Receipt));
    }

    [TestMethod]
    public async Task CancelledCheckTakesTheReceiptAway()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() => CheckAsync(ct: new CancellationToken(canceled: true)));

        Assert.IsFalse(File.Exists(DecisionFile));
        Assert.IsFalse(File.Exists(Receipt));
    }

    /// <summary>A set with one rule that is gone, with the lines that name it.</summary>
    private static (string Json, string Line) Gone(string method)
        => ($$"""{ "schema": "selvage.required/1", "profile": "{{ProfileName}}", "rules": [ { "id": "GONE", "signature": "System.Int32 Target::{{method}}(System.Int32)", "title": "{{method}}" } ] }""",
            $"Selvage: error {Codes.RequiredMissing}: The required rule {method} (System.Int32 Target::{method}(System.Int32)) from ");

    /// <summary>
    /// The approved rules next to a project are found without being named, by every command that decides, as the build finds them. A named set takes the
    /// place of all of them, and approve compares with none: it is what records them.
    /// </summary>
    [TestMethod]
    [DataRow("verify")]
    [DataRow("accept")]
    [DataRow("check")]
    [DataRow("approve")]
    public async Task ApprovedRulesNextToEachProjectAreCompared(string command)
    {
        var second = Directory.CreateDirectory(Path.Combine(_directory.Path, "second")).FullName;
        File.WriteAllText(Path.Combine(second, "Second.csproj"), File.ReadAllText(Path.Combine(_directory.Path, "Rules.csproj")));
        File.WriteAllText(Path.Combine(_directory.Path, "Rules.csproj"), File.ReadAllText(Path.Combine(_directory.Path, "Rules.csproj"))
            .Replace("<ItemGroup>", "<ItemGroup><Compile Remove=\"second/**\" />", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(_directory.Path, ApprovedContracts.FileName), Gone("First").Json);
        File.WriteAllText(Path.Combine(second, ApprovedContracts.FileName), Gone("Second").Json);
        var named = Path.Combine(_directory.Path, "named.json");
        File.WriteAllText(named, Gone("Named").Json);

        async Task<List<string>> RunAsync(string? required)
        {
            using var state = new ProcessState();
            var output = new StringWriter { NewLine = "\n" };
            var options = new VerifyOptions
            {
                Projects = [Path.Combine(_directory.Path, "Rules.csproj"), Path.Combine(second, "Second.csproj")],
                LockPath = Path.Combine(Repo.Root, "eng", "toolchain.lock.json"),
                Profile = ProfileName,
                ProofRoot = Path.Combine(_directory.Path, "proofs"),
                Library = Path.Combine(_directory.Path, "none"),
                OutDir = Path.Combine(_directory.Path, "out"),
                RequiredPath = required,
                Format = "msbuild",
                Out = output,
            };
            var exit = await (command switch
            {
                "verify" => VerifyPipeline.RunAsync(options, CancellationToken.None),
                "accept" => VerifyPipeline.AcceptAsync(options, CancellationToken.None),
                "check" => Decision.DecideAsync(options, CancellationToken.None),
                _ => VerifyPipeline.ApproveAsync(options, CancellationToken.None),
            });
            Assert.AreEqual(command == "approve" ? ExitCodes.Fulfilled : ExitCodes.TechnicalError, exit, output.ToString());
            return [.. output.ToString().Split('\n').Where(l => l.Contains(Codes.RequiredMissing, StringComparison.Ordinal)).Distinct()];
        }

        if (command == "approve")
        {
            Assert.IsEmpty(await RunAsync(named));
            return;
        }

        var found = await RunAsync(null);
        Assert.HasCount(2, found);
        StringAssert.StartsWith(found[0], Gone("First").Line + "selvage.required.json is no longer marked in the project.");
        StringAssert.StartsWith(found[1], Gone("Second").Line + "selvage.required.json is no longer marked in the project.");
        Assert.IsFalse(File.Exists(command == "check" ? Receipt : Path.Combine(_directory.Path, "out", "run-1", ProfileName, EvidenceStore.ReceiptFile)));

        StringAssert.StartsWith((await RunAsync(named)).Single(), Gone("Named").Line + "named.json is no longer marked in the project.");
    }

    [TestMethod]
    public void ApprovedRulesAreLookedForNextToTheProjectsUnlessTheyAreNamed()
    {
        var first = Path.Combine(_directory.Path, "Rules.csproj");
        var other = Path.Combine(_directory.Path, "other", "Other.csproj");
        Assert.IsEmpty(ApprovedContracts.Files(null, [first, other]), "Without a file there is nothing to compare, and that is no error.");

        var file = Path.Combine(_directory.Path, "selvage.required.json");
        File.WriteAllText(file, "{}");
        CollectionAssert.AreEqual(new[] { file }, ApprovedContracts.Files(null, [first, other, Path.Combine(_directory.Path, "Beside.csproj")]).ToList(), "One file for two projects in a directory is one set.");
        Assert.IsEmpty(ApprovedContracts.Files(null, []));

        var gone = Path.Combine(_directory.Path, "gone.json");
        CollectionAssert.AreEqual(new[] { gone }, ApprovedContracts.Files(gone, [first]).ToList(), "A set that is named and not there is an error later.");
    }

    /// <summary>The neighbouring case: a profile that is refused names no directory, so nothing is touched.</summary>
    [TestMethod]
    public async Task CheckOfAnUnknownProfileChangesNothing()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync(profile: "net9-debug"));

        Assert.IsTrue(File.Exists(DecisionFile));
        Assert.IsTrue(File.Exists(Receipt));
    }

    [TestMethod]
    public void ReceiptNamesTheRunTheProfileAndEveryDllOnce()
    {
        var result = Evaluate([EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02")]);

        Assert.IsTrue(result.Released);
        CollectionAssert.AreEqual(new[] { $"r0 p Invoice {result.Results[0].Subject!.AssemblySha256}" }, Decision.Receipt(result, "r0"));
    }

    /// <summary>
    /// Without a mark the run read Release. Every other name has one that no value of <c>--run</c> can have, and it depends on the name alone. The last
    /// two hold a letter whose upper case MSBuild and this tool do not agree on.
    /// </summary>
    [TestMethod]
    [DataRow(null, "r")]
    [DataRow("RELEASE", "r")]
    [DataRow("Production", "r@ba3fbef94da9c681face49a7d0b2386487643d862b9e515bd0acfc71f5007a73")]
    [DataRow("production", "r@ba3fbef94da9c681face49a7d0b2386487643d862b9e515bd0acfc71f5007a73")]
    [DataRow("Gr\u00F6\u00DFe", "r@a9d34595fec511e55e0b434af0ad1edc42ea81a01cb19106c4e12f47d8954e24")]
    [DataRow("Relea\u017Fe", "r@d1797373d9219410deeffcc5a1554239dcd0dfa54eea43af640cab7054c6c646")]
    [DataRow("\uA7DBb", "r@6913dbfb878963c24578c1050d0a01ccdacbeb841f7ee25d7652c803eb97bb39")]
    public void RunNamesTheConfigurationItRead(string? configuration, string expected)
    {
        string[] common = ["--lock", "l.json", "--proofs", "p", "--out", "o", "--run", "r"];

        var options = Selvage.Cli.Commands.PipelineOptions.Read(Arguments.Parse([.. common, .. configuration is null ? Array.Empty<string>() : ["--configuration", configuration]]));

        Assert.AreEqual(expected, options.RunId);
        Assert.IsFalse(VerifyPipeline.IsSimpleName("r@0"));
    }

    [TestMethod]
    public void NoReceiptForAnotherRunForProofsOfTwoRunsOrForARefusal()
    {
        var proven = Evaluate([EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02")]);
        var mixed = Evaluate([EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02", change: e => e with { Run = "r1" })]);
        var refused = Evaluate([EvaluatorTests.Bundle("I01")]);

        Assert.IsTrue(proven.Released && mixed.Released);
        Assert.IsNull(Decision.Receipt(proven, "r1"));
        Assert.IsNull(Decision.Receipt(mixed, "r0"));
        Assert.IsNull(Decision.Receipt(mixed, "r1"));
        Assert.IsFalse(refused.Released);
        Assert.IsNull(Decision.Receipt(refused, "r0"));
    }

    private static ResultDocument Evaluate(IReadOnlyList<EvidenceBundle> bundles)
        => ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01", "I02"), "p", EvaluatorTests.Expectations(ids: ["I01", "I02"]), bundles, Decision.DecodeRaw);
}
