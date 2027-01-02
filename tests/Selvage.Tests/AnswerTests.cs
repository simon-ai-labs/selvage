using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Selvage.Cli.Answers;
using Selvage.Cli.Commands;
using Selvage.Cli.Live;

namespace Selvage.Tests;

/// <summary>The answers about a project, its rules and its last result (issue 411).</summary>
[TestClass]
public sealed class AnswerTests
{
    private const string Run = "00000000000000000000000000000001";
    private const string Code = "public static class T { public static int M(int a) { return a; } }";

    private string root = "";

    [TestInitialize]
    public void Create() => root = Directory.CreateTempSubdirectory("selvage-answer-").FullName;

    [TestCleanup]
    public void Delete() => Directory.Delete(root, recursive: true);

    private string Project => Path.Combine(root, "Shop.csproj");

    private string Source => Path.Combine(root, "Code.cs");

    private string Profile => Path.Combine(root, "obj", "selvage", "net11-release");

    /// <summary>What a build leaves behind: the DLL with its PDB, the compiler inputs, the result and, if everything is proven, the receipt.</summary>
    private ResultDocument Verified(ResultStatus status = ResultStatus.Proven, bool receipt = true, params ResultStatus[] others)
    {
        File.WriteAllText(Project, "<Project />");
        File.WriteAllText(Source, Code);
        var bin = Path.Combine(root, "obj", "Release");
        Directory.CreateDirectory(bin);
        Directory.CreateDirectory(Profile);
        var dll = Path.Combine(bin, "Shop.dll");
        using (var stream = File.OpenRead(Source))
        {
            var text = Microsoft.CodeAnalysis.Text.SourceText.From(stream, System.Text.Encoding.UTF8, Microsoft.CodeAnalysis.Text.SourceHashAlgorithm.Sha256);
            var compilation = CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText(text, path: Source)], TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
            using var image = File.Create(dll);
            using var pdb = File.Create(Path.ChangeExtension(dll, ".pdb"));
            var emitted = compilation.Emit(image, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: Path.ChangeExtension(dll, ".pdb")));
            Assert.IsTrue(emitted.Success, string.Join('\n', emitted.Diagnostics));
        }

        var generated = Path.Combine(root, "obj", "generated");
        File.WriteAllLines(Path.Combine(root, "obj", "selvage", "Shop.compilation.txt"),
        [
            $"project={Project}", "configuration=Release", "assemblyName=Shop", $"targetPath={dll}", "sdk=11.0.100", "compilerPath=csc.dll", $"output={dll}", $"generatedDirectory={generated}", "form=build", $"beside={bin}",
            $"argument=/generatedfilesout:{generated}", "argument=/debug:portable", "argument=/optimize+", $"argument=/out:{dll}", "argument=/target:library", "argument=Code.cs", "argument=/warnaserror+:CS8784,CS8785",
        ]);
        var hash = Hashing.Sha256File(dll);
        var results = others.Prepend(status).Select((s, i) => new RuleResult
        {
            Rule = "R" + i, Profile = "net11-release", Status = s, Level = EvidenceLevel.Cil, RequiredLevel = EvidenceLevel.Cil, Code = s == ResultStatus.Proven ? "SEL0000" : "SEL3001",
            Reason = $"Open in {Source}(1,2).", Title = "M" + i, Run = Run, Subject = Subject(hash),
        }).ToList();
        var document = new ResultDocument { Schema = ResultDocument.SchemaId, Run = Run, CatalogVersion = "1", Profile = "net11-release", ExitCode = 0, Released = results.TrueForAll(r => r.Status == ResultStatus.Proven), Results = results };
        File.WriteAllText(Path.Combine(Profile, "result.json"), EvidenceJson.Write(document));
        Explain(new ExplainedRun { Run = Run, Projects = [Project], Rules = [] });
        if (receipt)
        {
            File.WriteAllLines(Path.Combine(Profile, "verified.txt"), [$"{Run} net11-release Shop {hash}"]);
        }

        return document;
    }

    private static SubjectIdentity Subject(string hash)
        => new() { AssemblyName = "Shop", AssemblySha256 = hash, Mvid = "m", Signature = "System.Int32 T::M(System.Int32)", MethodToken = "0x06000001", TargetFramework = "net11.0", Configuration = "Release", References = [] };

    private void Explain(ExplainedRun run) => File.WriteAllText(Path.Combine(Profile, "explained.json"), EvidenceJson.Write(run));

    private ResultAnswer Ask()
    {
        var (last, problem) = LastResult.Find(Project);
        Assert.IsNull(problem);
        return ResultAnswer.Of(last!, root);
    }

    [TestMethod]
    [DataRow(ResultStatus.Proven, 0)]
    [DataRow(ResultStatus.Refuted, 2)]
    [DataRow(ResultStatus.Unknown, 3)]
    [DataRow(ResultStatus.Unsupported, 3)]
    [DataRow(ResultStatus.Error, 4)]
    public void TheVerdictIsThatOfTheRules(ResultStatus status, int exit)
    {
        // The exit code in the document is 0, as after a build that selvage.config lets pass.
        Verified(status);
        var answer = Ask();
        Assert.IsNull(answer.OutdatedReason, answer.OutdatedReason);
        Assert.AreEqual((status, exit, false), (answer.Status, answer.ExitCode, answer.Outdated));
        Assert.AreEqual("notDecided", answer.Release);
    }

    [TestMethod] // issue 482
    public void ResultWithANullInPlaceOfARuleCannotBeRead()
    {
        Verified();
        Assert.AreEqual(ExitCodes.Fulfilled, ProcessState.Run("result", "--project", Project).Exit, "Neighbouring case, the result of the build.");
        var file = Path.Combine(Profile, "result.json");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        document["results"] = new System.Text.Json.Nodes.JsonArray((System.Text.Json.Nodes.JsonNode?)null);
        File.WriteAllText(file, document.ToJsonString());

        var run = ProcessState.Run("result", "--project", Project);
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.Contains(run.Error, "SEL4007: The last result cannot be read: A list or a map has null as an entry.");
    }

    [TestMethod]
    [DataRow(ResultStatus.Unknown, ResultStatus.Refuted, ResultStatus.Refuted)]
    [DataRow(ResultStatus.Refuted, ResultStatus.Error, ResultStatus.Error)]
    [DataRow(ResultStatus.Proven, ResultStatus.Unknown, ResultStatus.Unknown)]
    [DataRow(ResultStatus.Unsupported, ResultStatus.Unknown, ResultStatus.Unknown)]
    public void TheWorstRuleDecides(ResultStatus one, ResultStatus other, ResultStatus expected)
    {
        Verified(one, receipt: true, other);
        Assert.AreEqual(expected, Ask().Status);
    }

    [TestMethod]
    public void WithoutTheReceiptNothingIsProven()
    {
        Verified(receipt: false);
        Assert.AreEqual(ResultStatus.Error, Ask().Status);
        var document = Verified();
        File.WriteAllLines(Path.Combine(Profile, "verified.txt"), [$"{Run} !open! net11-release Shop {document.Results[0].Subject!.AssemblySha256}"]);
        Assert.AreEqual(ResultStatus.Error, Ask().Status);
        Assert.AreEqual(ResultStatus.Error, LastResult.Verdict(document with { Problems = ["SEL4010: x"] }, [$"{Run} net11-release Shop {document.Results[0].Subject!.AssemblySha256}"]));
        Assert.AreEqual(ResultStatus.Error, LastResult.Verdict(document with { Results = [] }, []));
    }

    /// <summary>Each case is one thing that no longer fits, or that cannot be found out. None of them has a verdict.</summary>
    [TestMethod]
    [DataRow("source", "Code.cs was changed")]
    [DataRow("source with its old time", "Code.cs was changed")]
    [DataRow("new source", "New.cs is younger")]
    [DataRow("project", "Shop.csproj is younger")]
    [DataRow("approved", "selvage.required.json is younger")]
    [DataRow("source gone", "Code.cs")]
    [DataRow("dll", "another one")]
    [DataRow("dll gone", "gone")]
    [DataRow("pdb gone", "no PDB")]
    [DataRow("pdb cut", "the DLL or its PDB cannot be read")] // issue 476
    [DataRow("inputs gone", "not known which files")]
    public void AChangeMakesTheResultOutdated(string change, string reason)
    {
        Verified();
        Assert.IsNull(Ask().OutdatedReason, Ask().OutdatedReason);
        var before = File.GetLastWriteTimeUtc(Source);
        var after = DateTime.UtcNow.AddHours(1);
        void Touch(string file, string text)
        {
            File.WriteAllText(file, text);
            File.SetLastWriteTimeUtc(file, after);
        }

        var dll = Path.Combine(root, "obj", "Release", "Shop.dll");
        switch (change)
        {
            case "source": Touch(Source, Code + " "); break;
            case "source with its old time": File.WriteAllText(Source, Code + " "); File.SetLastWriteTimeUtc(Source, before); break;
            case "new source": Touch(Path.Combine(root, "New.cs"), ""); break;
            case "project": Touch(Project, "<Project> </Project>"); break;
            case "approved": Touch(Path.Combine(root, "selvage.required.json"), "{}"); break;
            case "source gone": File.Delete(Source); break;
            case "dll": File.AppendAllText(dll, "x"); break;
            case "dll gone": File.Delete(dll); break;
            case "pdb cut": File.WriteAllBytes(Path.ChangeExtension(dll, ".pdb"), File.ReadAllBytes(Path.ChangeExtension(dll, ".pdb"))[..^200]); break;
            case "pdb gone": File.Delete(Path.ChangeExtension(dll, ".pdb")); break;
            default: File.Delete(Path.Combine(root, "obj", "selvage", "Shop.compilation.txt")); break;
        }

        var answer = Ask();
        Assert.IsTrue(answer.Outdated);
        StringAssert.Contains(answer.OutdatedReason, reason);
        Assert.IsNull(answer.Status);
        Assert.AreEqual(ExitCodes.Open, answer.ExitCode);
        Assert.AreEqual(NextKind.RunBuild, answer.Next!.Kind);
        Assert.IsFalse(EvidenceJson.Write(answer).Contains(root, StringComparison.Ordinal), "No answer names the directory of the user.");
    }

    /// <summary>The build describes itself, then the verifier runs, then the result is written. A description that is younger than the result is that of a later build.</summary>
    // issue 476
    [TestMethod]
    [DataRow(1, 2, 3, true, "New.cs is younger")]
    [DataRow(2, 1, 3, true, null)]
    [DataRow(3, 2, 1, true, null)]
    [DataRow(3, 2, 1, false, "New.cs is younger")]
    [DataRow(2, 3, 1, true, "New.cs is younger")]
    public void AFileIsKnownUpToTheDescriptionOfTheBuild(int description, int source, int result, bool receipt, string? reason)
    {
        Verified(receipt: receipt);
        var start = DateTime.UtcNow.AddHours(1);
        foreach (var (file, hour) in new[] { (Path.Combine(root, "obj", "selvage", "Shop.compilation.txt"), description), (Path.Combine(root, "New.cs"), source), (Path.Combine(Profile, "result.json"), result) })
        {
            File.AppendAllText(file, "");
            File.SetLastWriteTimeUtc(file, start.AddHours(hour));
        }

        Assert.AreEqual(reason is null ? null : reason + " than the verification", Ask().OutdatedReason);
    }

    /// <summary>Two projects in one directory have one place for the result, and the last build wins.</summary>
    // issue 476
    [TestMethod]
    public void AResultOfAnotherProjectIsNone()
    {
        Verified();
        var other = Path.Combine(root, "Shop.Other.csproj");
        File.WriteAllText(other, "<Project />");
        var missing = ProcessState.Run("result", "--project", other);
        Assert.AreEqual(ExitCodes.TechnicalError, missing.Exit, missing.Out);
        StringAssert.Contains(missing.Error, Codes.MissingResult);

        // Afterwards the other one is verified too.
        var place = Path.Combine(root, "obj", "selvage");
        File.Copy(Path.Combine(place, "Shop.compilation.txt"), Path.Combine(place, "Shop.Other.compilation.txt"));
        Explain(new ExplainedRun { Run = Run, Projects = [other], Rules = [] });
        StringAssert.Contains(ProcessState.Run("result", "--project", Project).Error, Codes.MissingResult);
        Assert.AreEqual(ExitCodes.Fulfilled, ProcessState.Run("result", "--project", other).Exit);

        // A run over both belongs to both.
        Explain(new ExplainedRun { Run = Run, Projects = [other, Project], Rules = [] });
        Assert.AreEqual(ResultStatus.Proven, Ask().Status);
    }

    // issue 476
    [TestMethod]
    public void WithoutTheListOfProjectsTheResultIsOutdated()
    {
        Verified();
        foreach (var run in new[] { new ExplainedRun { Run = Run }, new ExplainedRun { Run = Run, Projects = [] }, new ExplainedRun { Run = "another", Projects = [Project] } })
        {
            Explain(run);
            Assert.AreEqual("it is not known which project was verified", Ask().OutdatedReason);
        }

        File.Delete(Path.Combine(Profile, "explained.json"));
        Assert.AreEqual("it is not known which project was verified", Ask().OutdatedReason);
    }

    /// <summary>The build writes down where its result is and which file has the approved rules. Both can be properties of the project.</summary>
    // issue 476
    [TestMethod]
    public void TheBuildNamesThePlaceOfItsResultAndTheApprovedRules()
    {
        Verified(ResultStatus.Refuted);
        Directory.Move(Path.Combine(root, "obj", "selvage"), Path.Combine(root, "evid"));
        Assert.AreEqual((null, null), LastResult.Find(Project));
        var approved = Path.Combine(root, "approved.json");
        File.WriteAllLines(LiveProject.FileOf(Project), ["selvage.live/1", $"project={Project}", "profile=net11-release", $"compilation={Path.Combine(root, "evid", "Shop.compilation.txt")}", "lock=x", $"required={approved}", "contracts=other.csproj"]);
        Assert.AreEqual(ResultStatus.Refuted, Ask().Status);

        // The one beside the project is not the one that this build compares.
        void Later(string file)
        {
            File.WriteAllText(file, "{}");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(1));
        }

        Later(Path.Combine(root, "selvage.required.json"));
        Assert.IsNull(Ask().OutdatedReason);
        Later(approved);
        Assert.AreEqual("approved.json is younger than the verification", Ask().OutdatedReason);
    }

    [TestMethod]
    public void OutputBesideTheProjectChangesNothing()
    {
        Verified();
        // issue 510: the SDK compiles what lies in sub/obj, so that is no output.
        foreach (var directory in new[] { "obj", "bin", Path.Combine(".claude", "worktrees", "x") })
        {
            Directory.CreateDirectory(Path.Combine(root, directory));
            var file = Path.Combine(root, directory, "Made.cs");
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(1));
        }

        Assert.IsFalse(Ask().Outdated);
    }

    /// <summary>The SDK leaves out the two directories of the project and no other with such a name.</summary>
    // issue 510
    [TestMethod]
    [DataRow("Storage/bin/New.cs")]
    [DataRow("sub/obj/New.cs")]
    [DataRow("node_modules/New.cs")]
    public void AFileThatTheSdkCompilesIsSeen(string file)
    {
        Verified();
        var added = Path.Combine(root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(added)!);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - a name given by the rows of the test, in its own directory
        File.WriteAllText(added, "");
        File.SetLastWriteTimeUtc(added, DateTime.UtcNow.AddHours(1));
        Assert.AreEqual(file + " is younger than the verification", Ask().OutdatedReason);
    }

    [TestMethod]
    public void TheNewestResultCounts()
    {
        Verified();
        var older = Directory.CreateDirectory(Path.Combine(root, "obj", "selvage-Debug", "net11-release")).FullName;
        File.WriteAllText(Path.Combine(older, "result.json"), "no JSON");
        File.SetLastWriteTimeUtc(Path.Combine(older, "result.json"), DateTime.UtcNow.AddHours(-1));
        Assert.AreEqual(ResultStatus.Proven, Ask().Status);
        File.SetLastWriteTimeUtc(Path.Combine(older, "result.json"), DateTime.UtcNow.AddHours(1));
        StringAssert.Contains(LastResult.Find(Project).Problem, "cannot be read");
        Assert.IsNotNull(LastResult.Find(Project, Path.Combine(root, "obj", "selvage")).Result, "A named directory is the only one.");
    }

    [TestMethod]
    public void AnotherSchemaIsNotRead()
    {
        var document = Verified();
        File.WriteAllText(Path.Combine(Profile, "result.json"), EvidenceJson.Write(document with { Schema = "selvage.result/1" }));
        StringAssert.Contains(LastResult.Find(Project).Problem, "selvage.result/1");
    }

    [TestMethod]
    public void AnExplanationBelongsToItsRun()
    {
        Verified(ResultStatus.Refuted);
        var explained = new ExplainedRun
        {
            Run = Run, Projects = [Project],
            Rules = [new RuleExplanation { Rule = "R0", Title = "M", Place = new(Source, 1, 5), Input = [new("total", "0"), new("paid", "1")], Actual = "returns -1", Violated = new("(long r) => r >= 0", Source, 1, 3, false) }],
        };
        var file = Path.Combine(Profile, "explained.json");
        File.WriteAllText(file, EvidenceJson.Write(explained));
        var rule = Ask().Rules.Single();
        Assert.AreEqual(new ForecastPlace("Code.cs", 1, 5), rule.Place);
        Assert.AreEqual(("Code.cs", "returns -1", "total"), (rule.Violated!.File, rule.Actual, rule.Input![0].Name));

        File.WriteAllText(file, EvidenceJson.Write(explained with { Run = "another" }));
        Assert.IsNull(Ask().Rules.Single().Input);
    }

    [TestMethod]
    public void RulesAreFilteredAndPaged()
    {
        Verified(ResultStatus.Proven, receipt: true, ResultStatus.Unknown, ResultStatus.Refuted);
        var last = LastResult.Find(Project).Result!;
        CollectionAssert.AreEqual(new[] { "R2", "R1", "R0" }, ResultAnswer.Of(last, root).Rules.Select(r => r.Rule).ToArray());
        Assert.AreEqual("R1", ResultAnswer.Of(last, root, status: ResultStatus.Unknown).Rules.Single().Rule);
        Assert.AreEqual("R2", ResultAnswer.Of(last, root, rule: "M2").Rules.Single().Rule);
        var first = ResultAnswer.Of(last, root, limit: 2);
        Assert.AreEqual((3, 2), (first.Matching, first.Rules.Count));
        Assert.AreEqual("R0", ResultAnswer.Of(last, root, limit: 2, cursor: first.Cursor).Rules.Single().Rule);
        Assert.IsNull(first.Rules[0].Reason!.Contains(root, StringComparison.Ordinal) ? "" : null);
    }

    [TestMethod]
    public void TheCommandSaysWhatIsMissing()
    {
        var none = ProcessState.Run("result", "--project", Project, "--format", "json");
        StringAssert.Contains(none.Out, Codes.CatalogInvalid);
        File.WriteAllText(Project, "<Project />");
        var missing = ProcessState.Run("result", "--project", Project);
        Assert.AreEqual(ExitCodes.TechnicalError, missing.Exit);
        StringAssert.Contains(missing.Error, Codes.MissingResult);
        Directory.CreateDirectory(Profile);
        File.WriteAllText(Path.Combine(Profile, "result.json"), "{}");
        StringAssert.Contains(ProcessState.Run("result", "--project", Project).Error, Codes.ReportInvalid);
        StringAssert.Contains(ProcessState.Run("result", "--project", Project, "--status", "Good").Error, "--status expects one of Proven, Refuted, Unknown, Unsupported, Error: 'Good'.");
        Verified(ResultStatus.Unknown);
        var text = ProcessState.Run("result", "--project", Project, "--limit", "1");
        Assert.AreEqual(ExitCodes.Open, text.Exit);
        StringAssert.Contains(text.Out, "Open in Code.cs(1,2).");
    }

    /// <summary>Every step has its place in the order, and only one is named.</summary>
    [TestMethod]
    [DataRow(null, "net8.0", null, null, false, NextKind.ChangeProject, false, 4)]
    [DataRow("11.0.100", "net8.0", null, null, false, NextKind.AskUser, false, 3)]
    [DataRow("11.0.100", "net8.0;net11.0", null, null, false, NextKind.AddPackage, true, 2)]
    [DataRow("11.0.100", "net11.0", "Selvage.Build", "1.0.0", false, NextKind.ChangeProject, true, 2)]
    [DataRow("11.0.100", "net11.0", "Selvage.Build", "1.4.0", false, NextKind.InstallLean, true, 1)]
    [DataRow("11.0.100", "net11.0", "Selvage.Sdk", null, true, NextKind.WriteRule, true, 0)]
    public void TheStatusNamesOneNextStep(string? sdk, string frameworks, string? package, string? version, bool lean, NextKind next, bool usable, int problems)
    {
        var answer = StatusAnswer.Of(new ProjectFacts { Sdk = sdk, Frameworks = frameworks.Split(';'), Package = package, PackageVersion = version, LeanInstalled = lean }, "1.4.0");
        Assert.AreEqual((next, usable, problems), (answer.Next!.Kind, answer.Usable, answer.Problems.Count));
        // issue 413: one point is no plural.
        Assert.AreEqual(problems == 1, answer.Summary.StartsWith("1 point is open ", StringComparison.Ordinal), answer.Summary);
    }

    [TestMethod]
    public void TheStatusFollowsTheLastResult()
    {
        var facts = new ProjectFacts { Sdk = "11.0.100", Frameworks = ["net11.0"], Package = "Selvage.Sdk", LeanInstalled = true };
        StatusAnswer Ask(int? approved = null) => StatusAnswer.Of(facts with { Last = LastResult.Find(Project).Result, ApprovedRules = approved }, "1.4.0");
        Verified();
        Assert.AreEqual(NextKind.PersonApproves, Ask().Next!.Kind);
        Assert.AreEqual(NextKind.WriteRule, Ask(approved: 1).Next!.Kind);
        Verified(ResultStatus.Refuted);
        Assert.AreEqual(NextKind.CorrectCode, Ask().Next!.Kind);
        File.Delete(Source);
        Assert.AreEqual((NextKind.RunBuild, null), (Ask().Next!.Kind, Ask().LastResult!.Status));
        Assert.HasCount(1, StatusAnswer.Of(facts with { Unreadable = ["x"] }, "1.4.0").Problems);
        Assert.AreEqual("refused", StatusAnswer.Of(facts with { SdkProblem = "refused" }, "1.4.0").Problems.Single());
    }

    [TestMethod]
    [DataRow("""{"Properties":{"TargetFramework":"net11.0","TargetFrameworks":"","SelvageHints":"false"},"Items":{"PackageReference":[{"Identity":"selvage.build","Version":"1.2.0"}],"PackageVersion":[],"SelvageProject":[]}}""", "net11.0", "Selvage.Build", "1.2.0")]
    [DataRow("""{"Properties":{"TargetFrameworks":"net8.0; net11.0"},"Items":{"PackageReference":[{"Identity":"Selvage.Build"}],"PackageVersion":[{"Identity":"Selvage.Build","Version":"1.3.0"}]}}""", "net8.0,net11.0", "Selvage.Build", "1.3.0")]
    [DataRow("""{"Properties":{"TargetFramework":"net11.0","UsingSelvageSdk":"true"},"Items":{"PackageReference":[],"PackageVersion":[]}}""", "net11.0", "Selvage.Sdk", null)]
    [DataRow("""{"Properties":{},"Items":{"PackageReference":[{"Identity":"Other","Version":"1"}],"PackageVersion":[{"Identity":"Selvage.Build","Version":"1.3.0"}]}}""", "", null, null)]
    public void TheProjectIsReadFromMsBuild(string output, string frameworks, string? package, string? version)
    {
        var (facts, problem) = StatusCommand.Read(output);
        Assert.IsNull(problem);
        Assert.AreEqual((frameworks, package, version), (string.Join(',', facts!.Frameworks), facts.Package, facts.PackageVersion));
        Assert.AreEqual(output.Contains("SelvageHints", StringComparison.Ordinal), facts.Settings.ContainsKey("SelvageHints"));
    }

    /// <summary>It is an item, so MSBuild does not answer it as a property.</summary>
    // issue 476
    [TestMethod]
    public void TheProjectsWithFurtherRulesAreShown()
    {
        var facts = StatusCommand.Read("""{"Properties":{"SelvageProfile":"own"},"Items":{"PackageReference":[],"PackageVersion":[],"SelvageProject":[{"Identity":"a/A.csproj","FullPath":"/x/a/A.csproj"},{"Identity":"B.csproj","FullPath":"/x/B.csproj"}]}}""").Facts!;
        Assert.AreEqual("a/A.csproj;B.csproj", facts.Settings["SelvageProject"]);
        CollectionAssert.AreEqual(new[] { "/x/a/A.csproj", "/x/B.csproj" }, facts.RuleProjects.ToArray());
        Assert.AreEqual("own", facts.Profile);
        Assert.IsFalse(facts.Settings.ContainsKey("SelvageProfile"), "Every project has one, so it says nothing.");
    }

    [TestMethod]
    [DataRow("no JSON")]
    [DataRow("{}")]
    [DataRow("""{"Properties":[],"Items":{}}""")]
    public void AnUnexpectedAnswerOfMsBuildIsAProblem(string output) => Assert.IsNotNull(StatusCommand.Read(output).Problem);

    /// <summary>The status takes over what a global.json says about the version, and no directory with an SDK (GHSA-6gx4-wm2w-j666).</summary>
    [TestMethod]
    [DataRow(null, """{"sdk":{}}""", false)]
    [DataRow("{}", """{"sdk":{}}""", false)]
    [DataRow("[]", """{"sdk":{}}""", false)]
    [DataRow("""{"sdk":"11.0.100"}""", """{"sdk":{}}""", false)]
    [DataRow("no JSON", "{}", false)]
    [DataRow("""{"sdk":{"version":"11.0.100","rollForward":"latestPatch","allowPrerelease":false}}""", """{"sdk":{"version":"11.0.100","rollForward":"latestPatch","allowPrerelease":false}}""", false)]
    [DataRow("""{ /* ours */ "sdk":{"version":"11.0.100","paths":["fake","$host$"],"errorMessage":"x","new":1,}, "msbuild-sdks":{"A":"1"}}""", """{"sdk":{"version":"11.0.100"}}""", true)]
    [DataRow("""{"sdk":{"version":11,"allowPrerelease":"true","p\u0061ths":[]}}""", """{"sdk":{}}""", true)]
    public void OnlyTheVersionOfAGlobalJsonIsTakenOver(string? file, string wish, bool namesSdks) => Assert.AreEqual((wish, namesSdks), StatusCommand.SdkWish(file));

    [TestMethod]
    public void EveryTopicComesFromADocument()
    {
        foreach (var (topic, section) in Guide.Topics)
        {
            var text = Guide.Read(section);
            Assert.IsNotNull(text, topic);
            Assert.IsGreaterThan(80, text.Length, topic);
            var document = File.ReadAllText(Path.Combine(Repo.Root, section.Document == "skill" ? "pack/skills/selvage/SKILL.md" : "docs/quickstart.md")).ReplaceLineEndings("\n");
            StringAssert.Contains(document, text, topic);
            Assert.ContainsSingle(l => l == section.Heading, text.Split('\n'), topic);
        }

        Assert.IsNull(Guide.Read(new Guide.Section("skill", "## Not there", "")));
    }

    [TestMethod]
    public void TheGuideAnswersWithOneTopicOrTheList()
    {
        foreach (var topic in Guide.Topics.Keys)
        {
            StringAssert.Contains(ProcessState.Run("guide").Out, topic);
        }

        Assert.AreEqual(Guide.Read(Guide.Topics["signing"]) + "\n", ProcessState.Run("guide", "signing").Out);
        StringAssert.Contains(ProcessState.Run("guide", "signing", "--format", "json").Out, "\"topic\": \"signing\"");
        var unknown = ProcessState.Run("guide", "cooking");
        Assert.AreEqual(ExitCodes.TechnicalError, unknown.Exit);
        StringAssert.Contains(unknown.Error, "guide has no topic 'cooking'. The topics are adopt-existing-code");
    }

    /// <summary>Every code of docs/diagnostics.md is explained with the text that stands there; the list has exactly these codes (issue 421).</summary>
    [TestMethod]
    public void EveryDiagnosticIsExplained()
    {
        var documentation = File.ReadAllText(Path.Combine(Repo.Root, "docs", "diagnostics.md"));
        var codes = System.Text.RegularExpressions.Regex.Matches(documentation, @"^### (SEL\d{4})\r?$", System.Text.RegularExpressions.RegexOptions.Multiline).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToList();
        Assert.IsGreaterThan(50, codes.Count);
        var list = Json(ProcessState.Run("explain", "--format", "json"));
        CollectionAssert.AreEqual(codes, list["diagnostics"]!.AsObject().Select(d => d.Key).ToList());

        var all = Json(ProcessState.Run(["explain", .. codes, "--format", "json"]))["explanations"]!.AsArray();
        CollectionAssert.AreEqual(codes, all.Select(e => (string)e!["diagnostic"]!).ToList());
        foreach (var explanation in all)
        {
            var (code, meaning) = ((string)explanation!["diagnostic"]!, (string)explanation["meaning"]!);
            Assert.IsGreaterThan(10, meaning.Length, code);
            Assert.IsFalse(meaning.Contains("<a name", StringComparison.Ordinal) || meaning.Contains("](adr", StringComparison.Ordinal) || meaning.Contains("](quick", StringComparison.Ordinal), code + ": " + meaning);
            StringAssert.EndsWith((string)explanation["link"]!, "/docs/diagnostics.md#" + code.ToLowerInvariant());
            StringAssert.StartsWith(meaning, ((string)list["diagnostics"]![code]!).TrimEnd('.'), code);
        }

        static JsonNode Json((int Exit, string Out, string Error) ended)
        {
            Assert.AreEqual(0, ended.Exit, ended.Error);
            return JsonNode.Parse(ended.Out)!;
        }
    }

    /// <summary>What to do is the advice that stands at the diagnostic, in the answer and in the text (issues 212 and 421).</summary>
    [TestMethod]
    [DataRow("SEL2001", "Refuted", "Follow the input through the code. Normally the code is wrong.")]
    [DataRow("SEL3001", "Unknown", "Follow the next step at the end of the message.")]
    [DataRow("sel1002", null, "Write the condition out in the clause")]
    [DataRow("SEL4001", null, "Install the .NET SDK 11")]
    [DataRow("SEL4018", null, "Verify all required rules in one run")]
    [DataRow("SEL1007", null, "Use a letter")]
    [DataRow("SEL5001", null, "Check whether the branch is dead code")]
    public void TheExplanationSaysWhatToDo(string code, string? result, string start)
    {
        var ended = ProcessState.Run("explain", code, "--format", "json");
        Assert.AreEqual(0, ended.Exit, ended.Error);
        var explanation = JsonNode.Parse(ended.Out)!["explanations"]!.AsArray().Single()!;
        Assert.AreEqual((code.ToUpperInvariant(), result), ((string)explanation["diagnostic"]!, (string?)explanation["result"]));
        StringAssert.StartsWith((string)explanation["whatToDo"]!, start);

        var text = ProcessState.Run("explain", code).Out;
        StringAssert.StartsWith(text, "### " + code.ToUpperInvariant());
        StringAssert.Contains(text, "**What to do.** " + start);
    }

    [TestMethod]
    [DataRow("SEL9999")]
    [DataRow("CS8784")]
    public void AnUnknownDiagnosticIsRefused(string code)
    {
        var unknown = ProcessState.Run("explain", "SEL2001", code);
        Assert.AreEqual((ExitCodes.TechnicalError, ""), (unknown.Exit, unknown.Out));
        StringAssert.Contains(unknown.Error, $"SEL4022: Unknown diagnostic '{code}'.");
        StringAssert.Contains(ProcessState.Run("explain").Out, "SEL2001  ");
    }

    /// <summary>docs/answers.md names every field an answer can have, in the section of its tool or in the one about every answer.</summary>
    [TestMethod]
    [DataRow(typeof(StatusAnswer), "selvage_status")]
    [DataRow(typeof(GuideAnswer), "selvage_guide")]
    [DataRow(typeof(ExplainAnswer), "selvage_explain")]
    [DataRow(typeof(DiagnosticMeaning), "selvage_explain")]
    [DataRow(typeof(CandidatesAnswer), "selvage_candidates")]
    [DataRow(typeof(MethodAnswer), "selvage_method")]
    [DataRow(typeof(CheckAnswer), "selvage_check")]
    [DataRow(typeof(ResultAnswer), "selvage_result")]
    [DataRow(typeof(ProblemAnswer), null)]
    [DataRow(typeof(RuleAnswer), "selvage_result")]
    [DataRow(typeof(CheckFinding), "selvage_check")]
    [DataRow(typeof(LastSummary), "selvage_status")]
    public void EveryFieldIsDocumented(Type answer, string? tool)
    {
        var sections = File.ReadAllText(Path.Combine(Repo.Root, "docs", "answers.md")).Split("\n## ");
        var text = string.Join('\n', sections.Where(s => s.StartsWith("Every answer", StringComparison.Ordinal) || (tool is not null && s.StartsWith($"`{tool}`", StringComparison.Ordinal))));
        foreach (var property in answer.GetProperties())
        {
            StringAssert.Contains(text, $"`{JsonNamingPolicy.CamelCase.ConvertName(property.Name)}`", answer.Name);
        }
    }

    [TestMethod]
    public void TheCheckNamesCodeAndPlace()
    {
        var contracts = new BoundContracts(new Dictionary<string, Selvage.Frontend.Ir.IrRule>(), new Dictionary<string, string>(), [$"{Source}(3,7): error SEL1001: not allowed", "SEL4019: no project", "something else"], "");
        var answer = CheckAnswer.Of(contracts, root);
        CollectionAssert.AreEqual(new CheckFinding[] { new("SEL1001", new("Code.cs", 3, 7), "not allowed"), new("SEL4019", null, "no project"), new(null, null, "something else") }, answer.Findings.ToArray());
        Assert.AreEqual((ExitCodes.TechnicalError, NextKind.CorrectContract), (answer.ExitCode, answer.Next!.Kind));
        Assert.AreEqual(NextKind.WriteRule, CheckAnswer.Of(contracts with { Errors = [] }, root).Next!.Kind);

        var bound = ContractProject.FromCompilation(ProjectForecastTests.Project("using Selvage; public static class T { [Verify] public static int M(int a) { Spec.Ensures((int r) => r == a); return a; } }"), CancellationToken.None);
        var good = CheckAnswer.Of(bound, root);
        Assert.AreEqual((ExitCodes.Fulfilled, NextKind.RunBuild, 1), (good.ExitCode, good.Next!.Kind, good.Rules.Count));
        Assert.IsFalse(EvidenceJson.Write(good).Contains("\"status\"", StringComparison.Ordinal));
    }

    /// <summary>The message of the build and the answer come from the same explanation.</summary>
    [TestMethod]
    public void AnExplanationSpeaksAboutParametersByName()
    {
        var bound = ContractProject.FromCompilation(ProjectForecastTests.Project("using Selvage; public static class T { [Verify] public static long M(long total, long paid) { Spec.Ensures((long r) => r >= 0L); return total - paid; } }"), CancellationToken.None);
        var source = bound.CodeRules.Single();
        var refuted = new RuleResult { Rule = source.Id, Status = ResultStatus.Refuted, Code = "SEL2001", Counterexample = new Counterexample { Args = ["0", "1"], Actual = "-1" } };
        var explained = RuleExplanation.Of(refuted, source, isAboutObjects: false);
        CollectionAssert.AreEqual(new NamedInput[] { new("total", "0"), new("paid", "1") }, explained.Input!.ToArray());
        StringAssert.Matches(explained.Message("the DLL"), new System.Text.RegularExpressions.Regex(@"^Input \(total = 0, paid = 1\): the DLL returns -1\. Violated: \(long r\) => r >= 0L in .*Code\.cs\(1,\d+\)\.$"));

        Assert.IsNull(RuleExplanation.Of(refuted with { Status = ResultStatus.Unknown }, source, false).Message("the DLL"));
        Assert.IsNull(RuleExplanation.Of(refuted, null, false).Message("the DLL"));
        var about = RuleExplanation.Of(refuted with
        {
            Counterexample = new Counterexample { Args = ["a._n = 1", "text \" = \""], Actual = "throw System.X", Expected = "2", Leaves = new SourcePlace("L.cs", 4, 5, ""), Violated = new SourcePlace("V.cs", 2, 3, "c"), ClauseOverflows = true },
        }, source, isAboutObjects: true);
        Assert.AreEqual("Input (a._n = 1, text \" = \"): the DLL throws System.X, expected 2. The clause c in V.cs(2,3) overflows for this input and therefore does not hold.", about.Message("the DLL"));
        Assert.AreEqual((new ForecastPlace("L.cs", 4, 5), "a._n", null), (about.Place, about.Input![0].Name, about.Input[1].Name));
    }
}
