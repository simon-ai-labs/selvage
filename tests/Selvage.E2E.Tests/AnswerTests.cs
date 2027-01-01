using System.Diagnostics;
using Selvage.Cli.Answers;
using Selvage.Cli.Mcp;

namespace Selvage.E2E.Tests;

/// <summary>The answers for assistants about real projects and real builds, on the command line and through the server.</summary>
[TestClass]
public sealed class AnswerTests
{
    private const string Two = """
        using Selvage;

        public static class Amounts
        {
            [Verify]
            public static long Outstanding(long total, long paid)
            {
                Spec.Requires(total >= 0L && paid >= 0L);
                Spec.Ensures((long r) => r >= 0L);
                return BODY;
            }
        }
        """;

    private static JsonObject Json(CliResult result) => JsonNode.Parse(result.Out)!.AsObject();

    /// <summary>What a build proved is what the answer says, with the input by name, until a file changes (issue 411).</summary>
    [TestMethod]
    public async Task TheLastResultIsThatOfTheBuildUntilAFileChanges()
    {
        var fixture = BuildTests.Create(Two.Replace("BODY", "total - paid", StringComparison.Ordinal));
        Assert.AreNotEqual(0, (await BuildTests.BuildAsync(fixture, "-c", "Release")).ExitCode);
        var refuted = Json(await Cli.RunAsync("result", "--project", fixture.ProjectPath, "--format", "json"));
        Assert.AreEqual(("Refuted", 2, false), ((string?)refuted["status"], (int)refuted["exitCode"]!, (bool)refuted["outdated"]!), refuted.ToJsonString());
        var rule = refuted["rules"]!.AsArray().Single()!;
        Assert.AreEqual("total,paid", string.Join(',', rule["input"]!.AsArray().Select(i => (string?)i!["name"])));
        Assert.AreEqual(("Code.cs", 9), ((string?)rule["violated"]!["file"], (int)rule["violated"]!["line"]!));

        fixture.WriteSource(Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        var between = Json(await Cli.RunAsync("result", "--project", fixture.ProjectPath, "--format", "json"));
        Assert.AreEqual((null, true), ((string?)between["status"], (bool)between["outdated"]!), between.ToJsonString());

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var proven = Json(await Cli.RunAsync("result", "--project", fixture.ProjectPath, "--format", "json"));
        Assert.AreEqual(("Proven", 0, false), ((string?)proven["status"], (int)proven["exitCode"]!, (bool)proven["outdated"]!), proven.ToJsonString());

        var status = Json(await Cli.RunAsync("status", "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--format", "json"));
        Assert.AreEqual((true, "Selvage.Sdk", "personApproves"), ((bool)status["usable"]!, (string?)status["package"], (string?)status["next"]!["kind"]), status.ToJsonString());
    }

    /// <summary>A code scanning page shows the error at the code only if the report names the whole place.</summary>
    // issue 475
    [TestMethod]
    public async Task TheReportForCodeScanningNamesThePlacesOfTheMessages()
    {
        var fixture = BuildTests.Create("""
            using Selvage;

            public static class Kinds
            {
                [Verify]
                public static int Wrong(int a) { Spec.Ensures((int r) => r == a); return 0; }
                [Verify]
                public static int Open(int a, int b, int c) { Spec.Ensures((int r) => r == (a & (b & c))); return (a & b) & c; }
            }
            """);
        Assert.AreNotEqual(0, (await BuildTests.BuildAsync(fixture, "-c", "Release")).ExitCode);
        JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(Directory.EnumerateFiles(Path.Combine(fixture.Directory, "obj"), name, SearchOption.AllDirectories).Single()))!;
        var explained = Read("explained.json")["rules"]!.AsArray().ToDictionary(r => (string)r!["rule"]!, r => r!["place"]!, StringComparer.Ordinal);
        var results = Read("report.sarif")["runs"]![0]!["results"]!.AsArray();
        CollectionAssert.AreEquivalent(new[] { "Refuted", "Unknown" }, results.Select(r => (string?)r!["properties"]!["status"]).ToArray());
        foreach (var result in results)
        {
            var place = explained[(string)result!["properties"]!["rule"]!];
            var located = result["locations"]![0]!["physicalLocation"]!;
            Assert.AreEqual(Path.Combine(fixture.Directory, "Code.cs"), new Uri((string)located["artifactLocation"]!["uri"]!).LocalPath);
            Assert.AreEqual(((string?)place["file"], (int)place["line"]!, (int)place["column"]!),
                (new Uri((string)located["artifactLocation"]!["uri"]!).LocalPath, (int)located["region"]!["startLine"]!, (int)located["region"]!["startColumn"]!));
        }
    }

    /// <summary>The project chooses the directory of the evidence and the file with the approved rules. Both commands and the server find them.</summary>
    // issue 476
    [TestMethod]
    public async Task ResultAndStatusGoWhereTheBuildWent()
    {
        var fixture = BuildTests.Create(Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        var approved = Path.Combine(fixture.Directory, "approved.json");
        Assert.AreEqual(0, (await fixture.RunAsync("approve", fixture.NewOut("approve"), "--required", approved)).ExitCode);
        BuildTests.AddProperties(fixture, "<SelvageOutput>evid</SelvageOutput><SelvageRequired>approved.json</SelvageRequired>");
        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);

        Task<CliResult> Ask(string command) => Cli.RunAsync([command, "--project", fixture.ProjectPath, .. command == "status" ? ["--lock", E2E.LockPath] : Array.Empty<string>(), "--format", "json"]);
        var status = Json(await Ask("status"));
        Assert.AreEqual((1, "Proven", false), ((int)status["approvedRules"]!, (string?)status["lastResult"]!["status"], (bool)status["lastResult"]!["outdated"]!), status.ToJsonString());
        var result = Json(await Ask("result"));
        Assert.AreEqual(("Proven", false), ((string?)result["status"], (bool)result["outdated"]!), result.ToJsonString());
        using var calls = new ToolCalls(new ProjectRoot(fixture.Directory), null, async (arguments, _) =>
        {
            var ended = await Cli.RunAsync([.. arguments]);
            return new ProcessResult(ended.ExitCode, ended.Out, ended.Error, TimedOut: false, TimeSpan.Zero, "selvage");
        });
        var called = await calls.CallAsync(ToolCatalog.All.Single(t => t.Name == ResultAnswer.ToolName), null, CancellationToken.None);
        Assert.IsTrue(JsonNode.DeepEquals(result, JsonNode.Parse(called.StructuredContent!.Value.GetRawText())), called.StructuredContent.ToString());

        // A file that every build refuses is no approval, and the answer does not hide it.
        var text = File.ReadAllText(approved);
        File.WriteAllText(approved, text.Replace(RequiredSet.SchemaId, "selvage.required/99", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(approved, DateTime.UtcNow.AddHours(1));
        var refused = Json(await Ask("status"));
        Assert.IsNull(refused["approvedRules"]);
        StringAssert.Contains(refused["problems"]!.AsArray().Single()!.ToString(), "'approved.json' has the unknown schema 'selvage.required/99'");
        Assert.AreEqual("approved.json is younger than the verification", (string?)Json(await Ask("result"))["outdatedReason"]);
        File.Delete(approved);
        StringAssert.Contains(Json(await Ask("status"))["problems"]!.AsArray().Single()!.ToString(), "'approved.json' were not found");
        File.WriteAllText(approved, text);
        File.SetLastWriteTimeUtc(approved, DateTime.UtcNow.AddHours(-1));

        var pdb = Path.ChangeExtension(Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "Delivery.dll"), ".pdb");
        File.WriteAllBytes(pdb, File.ReadAllBytes(pdb)[..^200]);
        Assert.IsTrue((bool)Json(await Ask("result"))["outdated"]!);
        Assert.IsTrue((bool)Json(await Ask("status"))["lastResult"]!["outdated"]!);

        // The rules of another project are an item.
        BuildTests.AddProperties(fixture, "", """<SelvageProject Include="Other.csproj" />""");
        StringAssert.Contains((await Cli.RunAsync("status", "--project", fixture.ProjectPath, "--lock", E2E.LockPath)).Out, "SelvageProject = Other.csproj");
    }

    /// <summary>A target framework is a value and no list of properties: some of them run a command (GHSA-cg7h-qmg9-wvh3).</summary>
    [TestMethod]
    [DataRow("candidates", "--project")]
    [DataRow("bind", "--contracts")]
    public async Task ATargetFrameworkCannotBringFurtherProperties(string command, string option)
    {
        var fixture = BuildTests.Create(Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        var mark = Path.Combine(fixture.Directory, "mark.txt");
        foreach (var separator in new[] { ";", ",", "%3B" })
        {
            var answer = await Cli.RunAsync(command, option, fixture.ProjectPath, "--framework", $"net11.0{separator}PreBuildEvent=echo x> \"{mark}\"", "--format", "json");
            Assert.AreNotEqual(0, answer.ExitCode, answer.ToString());
            Assert.IsFalse(File.Exists(mark), separator);
        }

        var usual = await Cli.RunAsync(command, option, fixture.ProjectPath, "--framework", "net11.0", "--format", "json");
        Assert.AreEqual(0, usual.ExitCode, usual.ToString());
    }

    /// <summary>The status takes no options from a file of the repository, which could name a target to run (GHSA-6gx4-wm2w-j666).</summary>
    [TestMethod]
    public async Task TheStatusRunsNoTargetThatAResponseFileNames()
    {
        var fixture = BuildTests.Create(Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        var mark = Path.Combine(fixture.Directory, "mark.txt");
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", $"<Target Name=\"Mark\"><WriteLinesToFile File=\"{mark}\" Lines=\"x\" /></Target></Project>", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.rsp"), "-t:Mark");
        var status = Json(await Cli.RunAsync("status", "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--format", "json"));
        Assert.IsFalse(File.Exists(mark), status.ToJsonString());
        Assert.IsTrue((bool)status["usable"]!, status.ToJsonString());
    }

    /// <summary>A global.json can name directories with SDKs (sdk.paths). Whatever lies there is not started, neither to ask for its version nor to read the project (GHSA-6gx4-wm2w-j666).</summary>
    [TestMethod]
    public async Task TheStatusStartsNoSdkOfTheRepository()
    {
        var fixture = BuildTests.Create(Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        async Task<JsonNode> StatusAsync() => Json(await Cli.RunAsync("status", "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--format", "json"));
        var version = (string)(await StatusAsync())["sdk"]!;

        // The host takes a directory with a dotnet.dll for an SDK. This one cannot run, so an answer shows that it was not asked.
        var foreign = Directory.CreateDirectory(Path.Combine(fixture.Directory, "fake", "sdk", version)).FullName;
        File.WriteAllText(Path.Combine(foreign, "dotnet.dll"), "no program");
        var json = Path.Combine(fixture.Directory, "global.json");
        File.WriteAllText(json, """{"sdk":{"version":"VERSION","paths":["fake"]}}""".Replace("VERSION", version, StringComparison.Ordinal));
        var asked = await StatusAsync();
        Assert.AreEqual((version, true), ((string?)asked["sdk"], (bool)asked["usable"]!), asked.ToJsonString());

        // What the file says about the version still counts.
        File.WriteAllText(json, """{"sdk":{"version":"99.0.100","rollForward":"disable","paths":["fake"]}}""");
        var missing = await StatusAsync();
        Assert.IsFalse((bool)missing["usable"]!, missing.ToJsonString());
        StringAssert.Contains(missing["problems"]!.ToJsonString(), "sdk.paths");

        using var held = new FileStream(json, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var unread = await StatusAsync();
        Assert.AreEqual(Codes.CatalogInvalid, (string?)unread["code"], unread.ToJsonString());
        StringAssert.Contains((string)unread["problem"]!, "global.json cannot be read");
    }

    /// <summary>One build with a rule of each kind: each has its status, its diagnostic and its line. A proven build without its receipt is an error and never proven (issue 411).</summary>
    [TestMethod]
    public async Task EachStatusHasItsDiagnosticAndItsPlace()
    {
        var fixture = BuildTests.Create("""
            using Selvage;

            public static class Kinds
            {
                [Verify]
                public static int Same(int a) { Spec.Ensures((int r) => r == a); return a; }
                [Verify]
                public static int Wrong(int a) { Spec.Ensures((int r) => r == a); return 0; }
                [Verify]
                public static int Open(int a, int b, int c) { Spec.Ensures((int r) => r == (a & (b & c))); return (a & b) & c; }
                [Verify]
                public static int Outside(int a) { Spec.Ensures((int r) => r == a); return int.Parse(a.ToString()); }
            }
            """);
        var status = Json(await Cli.RunAsync("status", "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--format", "json"));
        Assert.IsNull(status["lastResult"]);
        Assert.IsFalse(Directory.Exists(Path.Combine(fixture.Directory, "obj")) || Directory.Exists(Path.Combine(fixture.Directory, "bin")), "The status builds nothing.");

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        var answer = Json(await Cli.RunAsync("result", "--project", fixture.ProjectPath, "--format", "json"));
        Assert.AreEqual(("Refuted", 2), ((string?)answer["status"], (int)answer["exitCode"]!), build.StandardOutput);
        var rules = answer["rules"]!.AsArray().ToDictionary(r => ((string?)r!["method"])!, r => ((string?)r!["status"], ((string?)r["code"])?[..4], (int)r["place"]!["line"]!), StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(new Dictionary<string, (string?, string?, int)>
        {
            ["Same"] = ("Proven", null, 6), ["Wrong"] = ("Refuted", "SEL2", 8), ["Open"] = ("Unknown", "SEL3", 10), ["Outside"] = ("Unsupported", "SEL1", 12),
        }, rules, answer.ToJsonString());
        var refuted = answer["rules"]!.AsArray().Single(r => (string?)r!["status"] == "Refuted")!;
        Assert.AreEqual("a", (string?)refuted["input"]!.AsArray().Single()!["name"], "The input has the name of the parameter (issue 369).");

        fixture.WriteSource(Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        Assert.AreEqual(0, (await BuildTests.BuildAsync(fixture, "-c", "Release")).ExitCode);
        File.Delete(Path.Combine(E2E.ProfileDirectory(BuildTests.OutDir(fixture)), "verified.txt"));
        var error = Json(await Cli.RunAsync("result", "--project", fixture.ProjectPath, "--format", "json"));
        Assert.AreEqual(("Error", 4, false), ((string?)error["status"], (int)error["exitCode"]!, (bool)error["outdated"]!), error.ToJsonString());
    }

    /// <summary>
    /// Every rule a person approved in this repository is on a method that the search finds (issue 409). The search does not read a method with a rule again, so this says that none is missed and
    /// nothing about the verdict it would have without one.
    /// </summary>
    [TestMethod]
    [DataRow("Selvage.Evidence")]
    [DataRow("Selvage.Frontend")]
    [DataRow("Selvage.Backend.Lean")]
    [DataRow("Selvage.Cli")]
    public async Task EveryApprovedRuleIsFound(string project)
    {
        var directory = Path.Combine(E2E.RepoRoot, "src", project);
        var answer = Json(await Cli.RunAsync("candidates", "--project", Path.Combine(directory, project + ".csproj"), "--verdict", "hasRule", "--limit", "500", "--format", "json"));
        var found = answer["methods"]!.AsArray().Select(m => (string?)m!["method"]!).Select(m => m!.Split('(')[0]).ToHashSet(StringComparer.Ordinal);
        var approved = E2E.ReadJson(Path.Combine(directory, "selvage.required.json"))["rules"]!.AsArray().Select(r => (string)r!["signature"]!).ToList();
        Assert.AreNotEqual(0, approved.Count);
        foreach (var signature in approved)
        {
            var name = signature[(signature.IndexOf(' ', StringComparison.Ordinal) + 1)..signature.IndexOf('(', StringComparison.Ordinal)].Replace("::", ".", StringComparison.Ordinal).Replace('/', '.');
            if (name.Contains(".get_", StringComparison.Ordinal))
            {
                // The search calls an accessor by its property.
                name = name.Replace(".get_", ".", StringComparison.Ordinal) + ".get";
            }

            Assert.Contains(name, found, signature);
        }
    }

    /// <summary>
    /// The server as an assistant starts it, once with the handshake of the older revisions and once without (issue 412). Every line on standard output is a message, also of a call that builds,
    /// and each answer is that of the command line.
    /// </summary>
    [TestMethod]
    [DataRow("2025-06-18")]
    [DataRow("2026-07-28")]
    public async Task BothRevisionsGetTheAnswersOfTheCommandLine(string revision)
    {
        var fixture = Fixture.Create("Shop", Two.Replace("BODY", "total > paid ? total - paid : 0L", StringComparison.Ordinal));
        var start = new ProcessStartInfo("dotnet", ["exec", "--roll-forward", "LatestMajor", Path.Combine(AppContext.BaseDirectory, "selvage.dll"), "mcp", "--root", fixture.Directory, "--lock", E2E.LockPath])
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = E2E.WorkRoot,
        };
        using var server = Process.Start(start)!;
        var isOld = revision == "2025-06-18";
        var id = 0;
        async Task<JsonObject> AskAsync(string method, JsonObject parameters)
        {
            if (!isOld)
            {
                parameters["_meta"] = new JsonObject
                {
                    ["io.modelcontextprotocol/protocolVersion"] = revision,
                    ["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
                    ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                };
            }

            await server.StandardInput.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = method, ["params"] = parameters }.ToJsonString());
            await server.StandardInput.FlushAsync();
            var line = JsonNode.Parse((await server.StandardOutput.ReadLineAsync())!)!.AsObject();
            Assert.AreEqual(("2.0", id), ((string?)line["jsonrpc"], (int)line["id"]!), line.ToJsonString());
            return line["result"]!.AsObject();
        }

        if (isOld)
        {
            var hello = await AskAsync("initialize", new JsonObject { ["protocolVersion"] = revision, ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } });
            Assert.AreEqual(revision, (string?)hello["protocolVersion"]);
            await server.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        }

        Assert.HasCount(7, (await AskAsync("tools/list", [])).GetValue("tools"));
        foreach (var (tool, inputs, command) in new (string, JsonObject, string[])[]
        {
            (StatusAnswer.ToolName, [], ["status", "--project", fixture.ProjectPath, "--lock", E2E.LockPath]),
            (GuideAnswer.ToolName, new() { ["topic"] = "writing-rules" }, ["guide", "writing-rules"]),
            (ExplainAnswer.ToolName, new() { ["diagnostic"] = "SEL3001" }, ["explain", "SEL3001"]),
            (CandidatesAnswer.ToolName, new() { ["project"] = "Shop.csproj", ["limit"] = 5 }, ["candidates", "--project", fixture.ProjectPath, "--limit", "5"]),
            (MethodAnswer.ToolName, new() { ["method"] = "Amounts.Outstanding" }, ["method", "Amounts.Outstanding", "--project", fixture.ProjectPath]),
            (CheckAnswer.ToolName, [], ["bind", "--contracts", fixture.ProjectPath]),
            (ResultAnswer.ToolName, [], ["result", "--project", fixture.ProjectPath]),
        })
        {
            var answer = await AskAsync("tools/call", new() { ["name"] = tool, ["arguments"] = inputs });
            var direct = Json(await Cli.RunAsync([.. command, "--format", "json"]));
            Assert.IsTrue(JsonNode.DeepEquals(direct, answer["structuredContent"]), $"{tool}\n{direct}\n{answer}");
            Assert.AreEqual(tool == ResultAnswer.ToolName, (bool?)answer["isError"] ?? false, "Only the result is missing: nothing was built.");
        }

        server.StandardInput.Close();
        Assert.AreEqual("", await server.StandardOutput.ReadToEndAsync());
        await server.WaitForExitAsync();
        Assert.AreEqual(0, server.ExitCode);
        Assert.IsFalse(File.Exists(Path.Combine(fixture.Directory, ".mcp.json")), "Only --configure writes it.");
    }
}

file static class Nodes
{
    public static JsonArray GetValue(this JsonObject node, string name) => node[name]!.AsArray();
}
