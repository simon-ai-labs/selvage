using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Selvage.Backend.Lean;
using Selvage.Cli.Answers;
using Selvage.Cli.Commands;
using Selvage.Cli.Mcp;

namespace Selvage.Tests;

/// <summary>The server passes commands on, and nothing that is no answer of a command becomes one (issue 412).</summary>
[TestClass]
public sealed class McpTests
{
    private string root = "";

    [TestInitialize]
    public void Create()
    {
        root = Directory.CreateTempSubdirectory("selvage-mcp-").FullName;
        File.WriteAllText(Path.Combine(root, "Shop.csproj"), "<Project />");
    }

    [TestCleanup]
    public void Delete() => Directory.Delete(root, recursive: true);

    private static ToolDefinition Tool(string name) => ToolCatalog.All.Single(t => t.Name == name);

    private static Dictionary<string, JsonElement> Inputs(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static ProcessResult Ended(int exit, string output, string error = "") => new(exit, output, error, false, TimeSpan.Zero, "");

    private static string Answer(string tool = GuideAnswer.ToolName, int exit = 0, string more = "", string schema = "selvage.answer/1")
        => $$"""{"schema":"{{schema}}","tool":"{{tool}}","scope":"none","exitCode":{{exit}},"release":"notDecided","summary":"s","askUser":[]{{more}}}""";

    private async Task<(CallToolResult Result, IReadOnlyList<string>? Arguments)> Call(string tool, string inputs, ProcessResult? result = null, string? lockPath = null)
    {
        IReadOnlyList<string>? passed = null;
        using var calls = new ToolCalls(new ProjectRoot(root), lockPath, (arguments, _) =>
        {
            passed = arguments;
            return Task.FromResult(result ?? Ended(0, Answer(tool)));
        });
        return (await calls.CallAsync(Tool(tool), Inputs(inputs), CancellationToken.None), passed);
    }

    /// <summary>The skill names every tool of the server and none that does not exist (issue 369).</summary>
    [TestMethod]
    public void TheSkillNamesTheToolsThereAre()
    {
        var skill = File.ReadAllText(Path.Combine(Repo.Root, "pack", "skills", "selvage", "SKILL.md"));
        CollectionAssert.AreEquivalent(ToolCatalog.All.Select(t => t.Name).ToList(), System.Text.RegularExpressions.Regex.Matches(skill, "`(selvage_[a-z]+)`").Select(m => m.Groups[1].Value).Distinct().ToList());
    }

    private static readonly JsonSerializerOptions Indented = new(ModelContextProtocol.McpJsonUtilities.DefaultOptions) { WriteIndented = true, NewLine = "\n" };

    /// <summary>A changed name, input, schema or hint changes what every assistant sees. It is changed on purpose, and then the recorded list with it.</summary>
    [TestMethod]
    public void TheToolsAreTheRecordedOnes()
    {
        var now = JsonSerializer.Serialize(ToolCatalog.All.Select(ToolCatalog.Describe), Indented) + "\n";
        var recorded = File.ReadAllText(Path.Combine(Repo.Root, "tests", "Selvage.Tests", "mcp-tools.json")).ReplaceLineEndings("\n");
        Assert.AreEqual(recorded, now, "The tools now:\n" + now);
        var commands = ToolCatalog.All.Select(t => t.Command).ToList();
        foreach (var command in new[] { "approve", "accept", "check", "emit-lean", "inspect", "verify", "setup" })
        {
            CollectionAssert.DoesNotContain(commands, command);
        }

        CollectionAssert.AreEquivalent(new[] { "selvage_guide", "selvage_result", "selvage_explain" }, ToolCatalog.All.Where(t => ToolCatalog.Describe(t).Annotations!.ReadOnlyHint == true).Select(t => t.Name).ToArray());
    }

    [TestMethod]
    [DataRow("Shop.\"A\" b;c")]
    [DataRow("$(rm -rf x) && y")]
    [DataRow("A.B(int, string)")]
    public async Task AValueIsOneArgument(string method)
    {
        var (_, arguments) = await Call(MethodAnswer.ToolName, JsonSerializer.Serialize(new { method, framework = "--out" }));
        CollectionAssert.AreEqual(new[] { "method", method, "--project", Path.Combine(root, "Shop.csproj"), "--framework", "--out", "--format", "json" }, arguments!.ToArray());
        Assert.AreEqual(method, Arguments.Parse([.. arguments!.Skip(1)]).Positional(0));
    }

    [TestMethod]
    public async Task InputsBecomeTheOptionsOfTheCommand()
    {
        var project = Path.Combine(root, "Shop.csproj");
        var (_, result) = await Call(ResultAnswer.ToolName, """{"rule":"A.B","status":"Refuted","limit":5,"cursor":null}""");
        CollectionAssert.AreEqual(new[] { "result", "--project", project, "--rule", "A.B", "--status", "Refuted", "--limit", "5", "--format", "json" }, result!.ToArray());
        CollectionAssert.AreEqual(new[] { "bind", "--contracts", project, "--format", "json" }, (await Call(CheckAnswer.ToolName, "{}", lockPath: "l")).Arguments!.ToArray());
        CollectionAssert.AreEqual(new[] { "status", "--project", project, "--lock", "l", "--format", "json" }, (await Call(StatusAnswer.ToolName, "{}", lockPath: "l")).Arguments!.ToArray());
        CollectionAssert.AreEqual(new[] { "guide", "--format", "json" }, (await Call(GuideAnswer.ToolName, "{}")).Arguments!.ToArray());
    }

    [TestMethod]
    [DataRow(MethodAnswer.ToolName, "{}", "selvage_method needs the input 'method'.")]
    [DataRow(MethodAnswer.ToolName, """{"method":"--out"}""", "method cannot begin with '-': '--out'.")]
    [DataRow(MethodAnswer.ToolName, """{"method":3}""", "method expects a text.")]
    [DataRow(MethodAnswer.ToolName, """{"method":"a\u0000b"}""", "method expects a text.")]
    [DataRow(ResultAnswer.ToolName, """{"limit":"5"}""", "limit expects a whole number.")]
    [DataRow(ResultAnswer.ToolName, """{"limit":1.5}""", "limit expects a whole number.")]
    [DataRow(ResultAnswer.ToolName, """{"out":"x"}""", "selvage_result has no input 'out'.")]
    [DataRow(StatusAnswer.ToolName, """{"project":" "}""", "project expects a path.")]
    [DataRow(StatusAnswer.ToolName, """{"project":"../Other.csproj"}""", "The project '../Other.csproj' is not below the root of the server. The root is set with selvage mcp --root.")]
    [DataRow(StatusAnswer.ToolName, """{"project":"."}""", "The project '.' is not below the root of the server. The root is set with selvage mcp --root.")]
    public async Task AnUnusableInputStartsNothing(string tool, string inputs, string problem)
    {
        var (result, arguments) = await Call(tool, inputs);
        Assert.IsNull(arguments);
        Assert.IsTrue(result.IsError);
        Assert.AreEqual((Codes.InvalidArguments, problem), (result.StructuredContent!.Value.GetProperty("code").GetString(), result.StructuredContent.Value.GetProperty("problem").GetString()));
    }

    [TestMethod]
    public void ALinkDoesNotLeadOutOfTheRoot()
    {
        var outside = Directory.CreateTempSubdirectory("selvage-outside-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "Other.csproj"), "");
            Directory.CreateDirectory(Path.Combine(root, "real"));
            File.WriteAllText(Path.Combine(root, "real", "In.csproj"), "");
            Directory.CreateSymbolicLink(Path.Combine(root, "away"), outside);
            Directory.CreateSymbolicLink(Path.Combine(root, "near"), Path.Combine(root, "real"));
            File.CreateSymbolicLink(Path.Combine(root, "File.csproj"), Path.Combine(outside, "Other.csproj"));
            var projects = new ProjectRoot(root);
            Assert.IsFalse(projects.Contains(Path.Combine(root, "away", "Other.csproj")));
            Assert.IsFalse(projects.Contains(Path.Combine(root, "File.csproj")));
            Assert.IsFalse(projects.Contains(root + "-beside"));
            Assert.IsTrue(projects.Contains(Path.Combine(root, "near", "In.csproj")));
            Assert.IsTrue(projects.Contains(Path.Combine(root, "real", "NotThere.csproj")));
            Assert.IsTrue(projects.Contains(Path.Combine(root, "..in.csproj")));

            Directory.CreateSymbolicLink(Path.Combine(outside, "root"), root);
            Assert.IsTrue(new ProjectRoot(Path.Combine(outside, "root")).Contains(Path.Combine(root, "Shop.csproj")), "The root itself can be a link.");
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    /// <summary>Such a call ended the whole server with a stack overflow, and the assistant lost all its tools.</summary>
    // issue 510
    [TestMethod]
    public async Task LinksInACircleAreAnAnswerAndNotTheEndOfTheServer()
    {
        Directory.CreateSymbolicLink(Path.Combine(root, "inner"), Path.Combine("inner", "x"));
        using var calls = new ToolCalls(new ProjectRoot(root), null, (_, _) => throw new AssertFailedException("No command runs."));
        var given = new Dictionary<string, JsonElement> { [ToolCatalog.ProjectInput] = JsonSerializer.SerializeToElement("inner/A.csproj") };
        var answer = await calls.CallAsync(ToolCatalog.All.Single(t => t.Name == "selvage_result"), given, CancellationToken.None);
        Assert.IsTrue(answer.IsError);
        StringAssert.Contains(answer.StructuredContent!.Value.GetRawText(), "SEL4022");
        StringAssert.Contains(answer.StructuredContent!.Value.GetRawText(), "lead in a circle");
    }

    [TestMethod]
    public void TheOnlyProjectNeedsNoName()
    {
        foreach (var skipped in new[] { "obj", "bin", ".git", "node_modules" })
        {
            Directory.CreateDirectory(Path.Combine(root, skipped));
            File.WriteAllText(Path.Combine(root, skipped, "Copy.csproj"), "");
        }

        Directory.CreateDirectory(Path.Combine(root, "obj", "empty"));
        var projects = new ProjectRoot(root);
        Assert.AreEqual(Path.Combine(root, "Shop.csproj"), projects.Project(null));
        Directory.CreateDirectory(Path.Combine(root, "src"));
        File.WriteAllText(Path.Combine(root, "src", "Two.csproj"), "");
        Assert.AreEqual("There are several projects. Name one: Shop.csproj, src/Two.csproj.", Assert.ThrowsExactly<UsageException>(() => projects.Project(null)).Message);
        for (var i = 0; i < 20; i++)
        {
            File.WriteAllText(Path.Combine(root, $"P{i}.csproj"), "");
        }

        StringAssert.EndsWith(Assert.ThrowsExactly<UsageException>(() => projects.Project(null)).Message, ", ....");
        Assert.AreEqual("There is no .csproj below the root of the server.", Assert.ThrowsExactly<UsageException>(() => new ProjectRoot(Path.Combine(root, "obj", "empty")).Project(null)).Message);
    }

    [TestMethod]
    public async Task AnAnswerIsPassedOnAsItIs()
    {
        var text = Answer(exit: 2, more: ""","status":"Refuted","topic":"x" """);
        var (result, _) = await Call(GuideAnswer.ToolName, "{}", Ended(2, text));
        Assert.IsFalse(result.IsError, "Refuted is an answer.");
        Assert.AreEqual(text, ((TextContentBlock)result.Content.Single()).Text);
        Assert.IsTrue(JsonElement.DeepEquals(JsonElement.Parse(text), result.StructuredContent!.Value));
    }

    /// <summary>Each case is something that must not look like an answer.</summary>
    [TestMethod]
    [DataRow("crashed", "SEL4010")]
    [DataRow("no JSON", "SEL4010")]
    [DataRow("no object", "SEL4010")]
    [DataRow("no schema", "SEL4010")]
    [DataRow("other schema", "SEL4010")]
    [DataRow("other tool", "SEL4010")]
    [DataRow("other exit code", "SEL4010")]
    [DataRow("large exit code", "SEL4010")]
    [DataRow("not started", "SEL4010")]
    [DataRow("refused", "SEL4022")]
    [DataRow("problem", "SEL4018")]
    public async Task WhatIsNoAnswerIsAnError(string what, string code)
    {
        var (result, _) = await Call(GuideAnswer.ToolName, "{}", what switch
        {
            "crashed" => Ended(134, "", "Unhandled exception at /home/somebody/x"),
            "no JSON" => Ended(0, "All good."),
            "no object" => Ended(0, "[]"),
            "no schema" => Ended(0, "{}"),
            "other schema" => Ended(0, Answer(schema: "selvage.answer/2")),
            "other tool" => Ended(0, Answer(StatusAnswer.ToolName)),
            "other exit code" => Ended(1, Answer()),
            "large exit code" => Ended(1, Answer().Replace("\"exitCode\":0", "\"exitCode\":99999999999", StringComparison.Ordinal)),
            "not started" => Ended(-1, "") with { Started = false },
            "refused" => Ended(4, "", "Error: SEL4022: guide has no topic 'x'.\n"),
            _ => Ended(4, Answer(exit: 4, more: ""","code":"SEL4018","problem":"none" """)),
        });
        Assert.IsTrue(result.IsError);
        Assert.AreEqual(code, result.StructuredContent!.Value.GetProperty("code").GetString());
        Assert.IsFalse(((TextContentBlock)result.Content.Single()).Text.Contains("somebody", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task AResultWithAnErrorIsAnError()
        => Assert.IsTrue((await Call(GuideAnswer.ToolName, "{}", Ended(4, Answer(exit: 4, more: ""","status":"Error" """)))).Result.IsError);

    [TestMethod]
    public async Task ACancelledCallStartsNoProcess()
    {
        var started = false;
        using var calls = new ToolCalls(new ProjectRoot(root), null, (_, _) => { started = true; return Task.FromResult(Ended(0, "")); });
        await Assert.ThrowsAsync<OperationCanceledException>(() => calls.CallAsync(Tool(CheckAnswer.ToolName), null, new CancellationToken(canceled: true)));
        Assert.IsFalse(started);
    }

    /// <summary>A second build waits until the first one is over. A question that builds nothing does not wait.</summary>
    [TestMethod]
    public async Task OneBuildAtATime()
    {
        var first = new TaskCompletionSource<ProcessResult>();
        var started = new List<string>();
        using var calls = new ToolCalls(new ProjectRoot(root), null, (arguments, _) =>
        {
            started.Add(arguments[0]);
            return arguments[0] == "bind" ? first.Task : Task.FromResult(Ended(0, Answer(arguments[0] == "guide" ? GuideAnswer.ToolName : CandidatesAnswer.ToolName)));
        });
        var one = calls.CallAsync(Tool(CheckAnswer.ToolName), null, CancellationToken.None);
        var two = calls.CallAsync(Tool(CandidatesAnswer.ToolName), null, CancellationToken.None);
        await calls.CallAsync(Tool(GuideAnswer.ToolName), null, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { "bind", "guide" }, started);
        first.SetResult(Ended(0, Answer(CheckAnswer.ToolName)));
        await one;
        Assert.IsFalse((await two).IsError);
        CollectionAssert.AreEqual(new[] { "bind", "guide", "candidates" }, started);
    }

    /// <summary>The command never ends by itself here. Without the end of the call this test would not end either.</summary>
    [TestMethod]
    public async Task TheEndOfTheInputEndsTheCommands()
    {
        var (toServer, fromServer) = (new Pipe(), new Pipe());
        var started = new TaskCompletionSource();
        var ended = new TaskCompletionSource();
        var serving = McpCommand.ServeAsync(toServer.Reader.AsStream(), fromServer.Writer.AsStream(), new ProjectRoot(root), null, async (_, ct) =>
        {
            started.SetResult();
            var never = new TaskCompletionSource<ProcessResult>();
            using var registration = ct.Register(() => never.SetCanceled(ct));
            try
            {
                return await never.Task;
            }
            finally
            {
                ended.SetResult();
            }
        });
        var client = new StreamWriter(toServer.Writer.AsStream()) { AutoFlush = true, NewLine = "\n" };
        await client.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""");
        await client.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        await client.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"selvage_check","arguments":{}}}""");
        await started.Task;
        await client.DisposeAsync();
        await ended.Task;
        await serving;
    }

    /// <summary>issue 518: what goes wrong with the input is not lost. Without the end of the pipe this test would not end either.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false, DisplayName = "neighbour: an input that can no longer be read has ended")]
    public async Task AnInputThatFailsEndsTheServer(bool unexpected)
    {
        var input = new FailingStream(unexpected ? new ObjectDisposedException("input") : new IOException("input"));
        var serving = McpCommand.ServeAsync(input, Stream.Null, new ProjectRoot(root), null, (_, _) => throw new InvalidOperationException());
        if (unexpected)
        {
            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => serving);
        }
        else
        {
            await serving;
        }
    }

    private sealed class FailingStream(Exception failure) : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) => Task.FromException(failure);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromException<int>(failure);
    }

    [TestMethod]
    public async Task AToolThatDoesNotExistIsRefused()
    {
        var (toServer, fromServer) = (new Pipe(), new Pipe());
        var serving = McpCommand.ServeAsync(toServer.Reader.AsStream(), fromServer.Writer.AsStream(), new ProjectRoot(root), null, (_, _) => throw new InvalidOperationException());
        var client = new StreamWriter(toServer.Writer.AsStream()) { AutoFlush = true, NewLine = "\n" };
        using var answers = new StreamReader(fromServer.Reader.AsStream());
        await client.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""");
        StringAssert.Contains(await answers.ReadLineAsync(), "never weaken a rule");
        await client.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"selvage_approve","arguments":{}}}""");
        StringAssert.Contains(await answers.ReadLineAsync(), "There is no tool \\u0027selvage_approve\\u0027.");
        await client.DisposeAsync();
        await serving;
    }

    [TestMethod]
    public void ConfigureWritesTheEntry()
    {
        var file = Path.Combine(root, ".mcp.json");
        var (exit, text, _) = ProcessState.Run("mcp", "--configure", "--root", root);
        Assert.AreEqual(0, exit);
        StringAssert.Contains(text, "There is no tool manifest here.");
        var entry = JsonNode.Parse(File.ReadAllText(file))!["mcpServers"]!["selvage"]!;
        Assert.AreEqual("""{"type":"stdio","command":"dotnet","args":["tool","run","selvage","mcp"]}""", entry.ToJsonString());

        var before = File.ReadAllText(file);
        StringAssert.Contains(ProcessState.Run("mcp", "--configure", "--root", root).Out, "was not changed");
        Assert.AreEqual(before, File.ReadAllText(file));

        File.Delete(file);
        Directory.CreateDirectory(Path.Combine(root, ".config"));
        File.WriteAllText(Path.Combine(root, ".config", "dotnet-tools.json"), "{}");
        Assert.IsFalse(ProcessState.Run("mcp", "--configure", "--root", root).Out.Contains("no tool manifest", StringComparison.Ordinal));
    }

    /// <summary>An editor that watches the file never sees half of it, and after a failure the old one is there.</summary>
    [TestMethod] // issue 489
    public void WhoeverReadsTheConfigurationGetsTheWholeOldText()
    {
        var file = Path.Combine(root, ".mcp.json");
        const string before = """{"mcpServers":{"other":{"command":"a"}}}""";
        File.WriteAllText(file, before);
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

        Assert.AreEqual(0, ProcessState.Run("mcp", "--configure", "--root", root).Exit);

        Assert.AreEqual(before, reader.ReadToEnd());
        StringAssert.Contains(File.ReadAllText(file), "selvage");
        Assert.IsEmpty(Directory.GetFiles(root, "*.tmp"));
    }

    [TestMethod]
    public void ConfigureKeepsWhatIsThere()
    {
        var text = McpConfiguration.Complete("""{"other":1,"mcpServers":{"ü":{"command":"a<b"}}}""")!;
        Assert.AreEqual("""{"other":1,"mcpServers":{"ü":{"command":"a<b"},"selvage":{"type":"stdio","command":"dotnet","args":["tool","run","selvage","mcp"]}}}""", JsonNode.Parse(text)!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.IsNull(McpConfiguration.Complete("""{"mcpServers":{"selvage":{"command":"mine"}}}"""));
    }

    [TestMethod]
    [DataRow("{ // a comment\n}")]
    [DataRow("{")]
    [DataRow("")]
    [DataRow("[]")]
    [DataRow("null")]
    [DataRow("""{"mcpServers":[]}""")]
    [DataRow("""{"a":1,"a":2}""")]
    public void ConfigureDoesNotTouchWhatItCannotRead(string content)
    {
        var file = Path.Combine(root, ".mcp.json");
        File.WriteAllText(file, content);
        var (exit, _, error) = ProcessState.Run("mcp", "--configure", "--root", root);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.Contains(error, "SEL4022: .mcp.json was not changed: ");
        Assert.AreEqual(content, File.ReadAllText(file));
    }

    /// <summary>The argument is right then. Only a file that is no JSON stays SEL4022.</summary>
    [TestMethod] // issue 490
    public void ConfigureNamesAFileThatCannotBeUsed()
    {
        var file = Path.Combine(root, ".mcp.json");
        Directory.CreateDirectory(file);
        var (exit, text, error) = ProcessState.Run("mcp", "--configure", "--root", root);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.AreEqual("", text);
        StringAssert.StartsWith(error, $"Error: {Codes.ToolFailure}: '{file}' cannot be used: ");
    }

    [TestMethod]
    public void TheRootMustExist() => StringAssert.Contains(ProcessState.Run("mcp", "--root", Path.Combine(root, "none")).Error, "SEL4022");
}
