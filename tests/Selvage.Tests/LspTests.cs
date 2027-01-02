using System.IO.Pipelines;
using Selvage.Cli.Live;
using Selvage.Cli.Lsp;

namespace Selvage.Tests;

/// <summary>Positions, changes and messages of the Language Server Protocol (issue 379).</summary>
[TestClass]
public sealed class LspTextTests
{
    [TestMethod]
    [DataRow("ab\ncd", 0, 0, 0)]
    [DataRow("ab\ncd", 1, 1, 4)]
    [DataRow("ab\r\ncd", 1, 1, 5)]
    [DataRow("ab\rcd", 1, 0, 3)]
    [DataRow("ab\r\ncd", 0, 99, 2)]
    [DataRow("ab\ncd", 1, 99, 5)]
    [DataRow("ab\ncd", 9, 0, 5)]
    [DataRow("ab\n", 1, 0, 3)]
    [DataRow("", 0, 0, 0)]
    [DataRow("a😀b", 0, 3, 3)]
    [DataRow("ab", 0, -1, 0)]
    public void APositionCountsLinesAndUtf16Units(string text, int line, int character, int offset) => Assert.AreEqual(offset, LspText.Offset(text, line, character));

    private static DocumentChange Change(string text, int fromLine, int from, int toLine, int to) => new(text, new TextRange(new TextPosition(fromLine, from), new TextPosition(toLine, to)));

    [TestMethod]
    public void AChangeReplacesItsRange()
    {
        Assert.AreEqual("aXd", LspText.Apply("ab\r\ncd", Change("X", 0, 1, 1, 1)));
        Assert.AreEqual("ä😀!b", LspText.Apply("ä😀b", Change("!", 0, 3, 0, 3)));
        Assert.AreEqual("ab", LspText.Apply("ab", Change("X", 0, 2, 0, 1)), "A range that runs backwards changes nothing.");
        Assert.AreEqual("new", LspText.Apply("old", new DocumentChange("new")));
        Assert.AreEqual("", LspText.Apply("old", new DocumentChange("")));
    }

    [TestMethod]
    [DataRow("  return total;", 1, 3, 2, 8)]
    [DataRow("  => x;", 1, 3, 2, 7)]
    [DataRow("x", 1, 2, 1, 2)]
    [DataRow(null, 4, 5, 4, 5)]
    public void ARangeReachesToTheEndOfTheWordOrTheLine(string? text, int line, int column, int start, int end)
    {
        var range = LspText.Range(text, line, column);
        Assert.AreEqual((line - 1, start, end), ((int)range["start"]!["line"]!, (int)range["start"]!["character"]!, (int)range["end"]!["character"]!));
    }

    // issue 379
    [TestMethod]
    [DataRow("/c:/code/a b.cs", "C:\\code\\a b.cs")]
    [DataRow("\\c:\\code\\a.cs", "C:\\code\\a.cs")]
    [DataRow("D:\\code\\a.cs", "D:\\code\\a.cs")]
    [DataRow("/code/a.cs", "/code/a.cs")]
    [DataRow("/", "/")]
    [DataRow("/1:/a.cs", "/1:/a.cs")]
    public void ADriveIsReadInEveryWayAnEditorWritesIt(string local, string path) => Assert.AreEqual(path, LspText.WindowsPath(local));

    // issue 379
    [TestMethod]
    public void AnEditorOnWindowsMayWriteTheDriveInItsOwnWay()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.AreEqual(@"C:\code\a.cs", LspText.PathOf("file:///c%3A/code/a.cs"));
            Assert.AreEqual(@"C:\code\a.cs", LspText.PathOf("file:///c:/code/a.cs"));
        }

        Assert.AreEqual(OperatingSystem.IsWindows(), LiveProject.Paths.Equals(@"c:\Code", @"C:\code"));
    }

    [TestMethod]
    public void OnlyALocalFileHasAPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "a b", "ä#.cs");
        Assert.AreEqual(path, LspText.PathOf(LspText.UriOf(path)));
        foreach (var none in new[] { "", "untitled:1", "https://example.com/a.cs", "file://server/a.cs", "a.cs", "file:///a%00b.cs" })
        {
            Assert.IsNull(LspText.PathOf(none), none);
        }
    }

    [TestMethod]
    public async Task AMessageHasAHeaderWithItsLength()
    {
        using var stream = new MemoryStream();
        using (var writer = new LspConnection(Stream.Null, stream))
        {
            await writer.WriteAsync(new JsonObject { ["method"] = "ä" }, CancellationToken.None);
        }

        stream.Position = 0;
        using var reader = new LspConnection(stream, Stream.Null);
        Assert.AreEqual("ä", (string?)(await reader.ReadAsync(CancellationToken.None))!["method"]);
        Assert.IsNull(await reader.ReadAsync(CancellationToken.None));
        Assert.IsNull(reader.Problem, "The editor has closed the stream between two messages.");
    }

    [TestMethod]
    [DataRow("Content-Length: 2\r\n\r\n{")]
    [DataRow("Content-Length: x\r\n\r\n{}")]
    [DataRow("Content-Length: 0\r\n\r\n")]
    [DataRow("Content-Length: 999999999\r\n\r\n{}")]
    [DataRow("Other: 1\r\n\r\n{}")]
    [DataRow("Content-Length: 2\r\n\r\n[]")]
    [DataRow("Content-Length: 2\r\n\r\n{]")]
    [DataRow("Content-Length: 2")]
    [DataRow("Content-Length: 2\r\n")]
    [DataRow("Content-Length: 15\r\n\r\n{\"id\":1,\"id\":2}")]
    public async Task WhatIsNoMessageEndsTheConnection(string text)
    {
        using var connection = new LspConnection(new MemoryStream(Encoding.ASCII.GetBytes(text)), Stream.Null);
        Assert.IsNull(await connection.ReadAsync(CancellationToken.None));

        // issue 511
        Assert.IsNotNull(connection.Problem);
    }

    // issue 511
    [TestMethod]
    public async Task AHeaderWithoutAnEndIsNoMessage()
    {
        using var connection = new LspConnection(new MemoryStream(Encoding.ASCII.GetBytes(new string('x', 5000))), Stream.Null);
        Assert.IsNull(await connection.ReadAsync(CancellationToken.None));
        StringAssert.Contains(connection.Problem, "4096");
    }
}

/// <summary>
/// What the editor is told, for every order in which changes, answers and settings can come (issue 379). The pause after typing is let go by the test, and the service is a
/// list of the requests that were sent to it.
/// </summary>
[TestClass]
public sealed class LspServerTests
{
    private sealed class Bench : ILiveLink, IDisposable
    {
        private readonly List<TaskCompletionSource> _pauses = [];
        private int _version;

        public Bench(bool trusted = true, bool watches = false, params (string Name, string Text)[] files)
        {
            Built = new BuiltProject(files);
            Server = new LspServer(this, Sent.Add, (after, token) =>
            {
                After.Add(after);
                var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _pauses.Add(over);
                return over.Task.WaitAsync(token);
            }, trusted: false);
            Capabilities = (JsonObject)Ask("initialize", new JsonObject
            {
                ["rootUri"] = LspText.UriOf(Built.Home), ["initializationOptions"] = new JsonObject { ["trusted"] = trusted },
                ["capabilities"] = new JsonObject { ["workspace"] = new JsonObject { ["codeLens"] = new JsonObject { ["refreshSupport"] = watches }, ["didChangeWatchedFiles"] = new JsonObject { ["dynamicRegistration"] = watches } } },
            })!["capabilities"]!;
            Tell("initialized", []);
        }

        public BuiltProject Built { get; }
        public LspServer Server { get; }
        public JsonObject Capabilities { get; }
        public List<JsonObject> Sent { get; } = [];
        public List<LiveRequest> Asked { get; } = [];
        public List<TimeSpan> After { get; } = [];

        public Exception? Fails { get; set; }

        public void Send(LiveRequest request)
        {
            if (Fails is not null)
            {
                throw Fails;
            }

            Asked.Add(request);
        }

        public JsonNode? Ask(string method, JsonObject about)
        {
            Assert.IsTrue(Server.Handle(new JsonObject { ["id"] = 1, ["method"] = method, ["params"] = about }));
            return Sent[^1]["result"];
        }

        public void Tell(string method, JsonObject about) => Assert.IsTrue(Server.Handle(new JsonObject { ["method"] = method, ["params"] = about }));

        public JsonObject Document(string? path = null) => new() { ["uri"] = LspText.UriOf(path ?? Built.Source), ["version"] = ++_version };

        public void Open(string? path = null, string text = BuiltProject.Rule)
        {
            var document = Document(path);
            document["text"] = text;
            Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = document });
        }

        public void Type(string text, string? path = null) => Tell("textDocument/didChange", new JsonObject { ["textDocument"] = Document(path), ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text }) });

        /// <summary>The pause after the last change is over.</summary>
        public async Task<LiveRequest.Submit> PausedAsync()
        {
            _pauses[^1].TrySetResult();
            await Server.Scheduled;
            return Asked.OfType<LiveRequest.Submit>().LastOrDefault() ?? new LiveRequest.Submit("", "", new Dictionary<string, string>(), false);
        }

        public async Task WatchedAsync(string path)
        {
            Tell("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = new JsonArray(new JsonObject { ["uri"] = LspText.UriOf(path), ["type"] = 2 }) });
            await PausedAsync();
        }

        public JsonObject State => (JsonObject)Sent.Last(m => (string?)m["method"] == "selvage/status")["params"]!;

        public string StateName => (string)State["state"]!;

        public JsonArray Diagnostics(string? path = null)
            => Sent.LastOrDefault(m => (string?)m["method"] == "textDocument/publishDiagnostics" && (string?)m["params"]!["uri"] == LspText.UriOf(path ?? Built.Source))?["params"]!["diagnostics"] as JsonArray ?? [];

        public string[] Lenses(string? path = null)
            => [.. ((JsonArray)Ask("textDocument/codeLens", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspText.UriOf(path ?? Built.Source) } })!).Select(l => (string)l!["command"]!["title"]!)];

        public void Verdict(LiveRequest request, params LiveRule[] rules) => Server.Heard(new LiveEvent.Verdict(Assert.IsInstanceOfType<LiveRequest.Submit>(request).Id, rules, []));

        public void Done(LiveRequest request, LiveOutcome outcome, string? text = null, int? prepared = null)
            => Server.Heard(new LiveEvent.Done(Assert.IsInstanceOfType<LiveRequest.Submit>(request).Id, outcome, null, text, prepared));

        public LiveRule Rule(ResultStatus status, params RuleMessage[] messages) => new("N.T.Outstanding", new SourcePlace(Built.Source, 6, 24, ""), status, false, messages);

        public RuleMessage Refutation => new(new SourcePlace(Built.Source, 10, 9, ""), Codes.Refuted, "Method T.Outstanding is refuted. Input (total = 0, paid = 1): the DLL returns -1.");

        public void Dispose() => Built.Dispose();
    }

    [TestMethod]
    public async Task ATextIsPendingThenCheckingThenJudged()
    {
        using var bench = new Bench();
        Assert.AreEqual("utf-16", (string?)bench.Capabilities["positionEncoding"]);
        bench.Open();
        Assert.AreEqual("Pending", bench.StateName);
        Assert.AreEqual(LspServer.Debounce, bench.After.Single());
        Assert.IsEmpty(bench.Asked);

        var request = await bench.PausedAsync();
        Assert.AreEqual("Checking", bench.StateName);
        Assert.AreEqual((bench.Built.Project, true, BuiltProject.Rule), (request.Project, request.Trusted, request.Buffers[bench.Built.Source]));
        Assert.IsEmpty(bench.Lenses());

        bench.Verdict(request, bench.Rule(ResultStatus.Proven));
        Assert.AreEqual(("Judged", 1, 1), (bench.StateName, (int)bench.State["rules"]!, (int)bench.State["proven"]!));
        Assert.IsNull(bench.State["prepared"]);
        CollectionAssert.AreEqual(new[] { "Selvage: proven for this text, only a build confirms it" }, bench.Lenses());
        bench.Done(request, LiveOutcome.Judged, prepared: 1);
        Assert.AreEqual(1, (int)bench.State["prepared"]!);
    }

    // issue 374
    [TestMethod]
    public async Task TheStatusOfAVerdictNamesItsPhasesAndThatOfANewTextDoesNot()
    {
        using var bench = new Bench();
        bench.Open();
        var request = await bench.PausedAsync();
        Assert.AreEqual("[]", bench.State["phases"]!.ToJsonString());
        bench.Server.Heard(new LiveEvent.Verdict(request.Id, [bench.Rule(ResultStatus.Proven)], [new("compile", 3), new("verdict", 40)]));
        Assert.AreEqual("""[{"name":"compile","atMs":3},{"name":"verdict","atMs":40}]""", bench.State["phases"]!.ToJsonString());
        bench.Type(BuiltProject.Rule + "\n");
        Assert.AreEqual(("Pending", "[]"), (bench.StateName, bench.State["phases"]!.ToJsonString()));
    }

    /// <summary>The example of the issue: a payment above the total gives a negative rest, and the repair takes the message away with the first key.</summary>
    [TestMethod]
    public async Task ARefutationIsShownAtTheReturnAndTakenBackWithTheNextChange()
    {
        using var bench = new Bench();
        var broken = BuiltProject.Rule.Replace("total > paid ? checked(total - paid) : 0L", "checked(total - paid)", StringComparison.Ordinal);
        bench.Open(text: broken);
        var request = await bench.PausedAsync();
        bench.Verdict(request, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        var shown = (JsonObject)bench.Diagnostics().Single()!;
        Assert.AreEqual((Codes.Refuted, 1, "Selvage"), ((string?)shown["code"], (int)shown["severity"]!, (string?)shown["source"]));
        StringAssert.Contains((string?)shown["message"], "total = 0, paid = 1");
        Assert.AreEqual((9, 8, 14), ((int)shown["range"]!["start"]!["line"]!, (int)shown["range"]!["start"]!["character"]!, (int)shown["range"]!["end"]!["character"]!));
        CollectionAssert.AreEqual(new[] { "Selvage: refuted for this text" }, bench.Lenses());

        bench.Type(BuiltProject.Rule);
        Assert.IsEmpty(bench.Diagnostics());
        Assert.IsEmpty(bench.Lenses());
        Assert.AreEqual("Pending", bench.StateName);
        bench.Verdict(await bench.PausedAsync(), bench.Rule(ResultStatus.Proven));
        Assert.IsEmpty(bench.Diagnostics());
        Assert.HasCount(1, bench.Lenses());
    }

    // issue 379: Rider can lose a message that arrives together with the change it is about, and a mark would stay on text that is proven.
    [TestMethod]
    [DataRow(true, DisplayName = "judged")]
    [DataRow(false, DisplayName = "left to the build")]
    public async Task TheEndOfAVerificationSaysAgainThatNothingIsMarked(bool judged)
    {
        using var bench = new Bench();
        bench.Open();
        bench.Verdict(await bench.PausedAsync(), bench.Rule(ResultStatus.Refuted, bench.Refutation));
        bench.Type(BuiltProject.Rule + "\n");
        var request = await bench.PausedAsync();
        bench.Sent.Clear();
        if (judged)
        {
            bench.Verdict(request, bench.Rule(ResultStatus.Proven));
        }
        else
        {
            bench.Done(request, LiveOutcome.Incomplete, "Build it.");
        }

        var said = bench.Sent.Single(m => (string?)m["method"] == "textDocument/publishDiagnostics")["params"]!;
        Assert.AreEqual((LspText.UriOf(bench.Built.Source), 2, 0), ((string?)said["uri"], (int)said["version"]!, ((JsonArray)said["diagnostics"]!).Count));
    }

    [TestMethod]
    public async Task AnAnswerAboutAnOlderTextIsNeverShown()
    {
        using var bench = new Bench();
        bench.Open();
        var older = await bench.PausedAsync();
        bench.Type(BuiltProject.Rule + "\n");
        Assert.AreEqual(new LiveRequest.Cancel(bench.Built.Project), bench.Asked[^1]);
        bench.Verdict(older, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        bench.Done(older, LiveOutcome.Judged, prepared: 1);
        Assert.AreEqual("Pending", bench.StateName);
        Assert.IsEmpty(bench.Diagnostics());

        var newer = await bench.PausedAsync();
        bench.Verdict(older, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        bench.Server.Heard(new LiveEvent.Progress(newer.Id, "jobs"));
        Assert.AreEqual("Checking", bench.StateName);
        bench.Verdict(newer, bench.Rule(ResultStatus.Proven));
        Assert.AreEqual("Judged", bench.StateName);
        Assert.IsEmpty(bench.Diagnostics());
    }

    // issue 379: a document that is closed and opened again is another one, even if the editor counts its versions from the start.
    [TestMethod]
    public async Task AnAnswerToADocumentThatWasClosedSaysNothingAboutItsSuccessor()
    {
        using var bench = new Bench();
        bench.Open();
        var first = await bench.PausedAsync();
        bench.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = bench.Document() });
        bench.Open(text: BuiltProject.Rule + "\n");
        bench.Verdict(first, bench.Rule(ResultStatus.Proven));
        bench.Done(first, LiveOutcome.Judged, prepared: 1);
        Assert.AreEqual("Pending", bench.StateName);
        Assert.IsEmpty(bench.Lenses());

        var second = await bench.PausedAsync();
        Assert.AreNotEqual(first.Id, second.Id);
        bench.Verdict(first, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        Assert.IsEmpty(bench.Diagnostics());
        bench.Verdict(second, bench.Rule(ResultStatus.Proven));
        Assert.AreEqual("Judged", bench.StateName);
    }

    // issue 379: a file under another name is a file the last build has not seen. What was shown under the old name goes.
    [TestMethod]
    public async Task ARenamedFileTakesNothingAlong()
    {
        using var bench = new Bench(files: [("T.cs", BuiltProject.Rule), ("U.cs", "class U;")]);
        bench.Open(Path.Combine(bench.Built.Home, "U.cs"), "class U;");
        bench.Open();
        var request = await bench.PausedAsync();
        bench.Verdict(request, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        Assert.HasCount(1, bench.Diagnostics());

        var renamed = Path.Combine(bench.Built.Home, "Renamed.cs");
        File.Move(bench.Built.Source, renamed);
        bench.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = bench.Document() });
        bench.Open(renamed);
        Assert.IsEmpty(bench.Diagnostics());
        bench.Verdict(request, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        Assert.IsEmpty(bench.Diagnostics());
        Assert.IsEmpty(bench.Diagnostics(renamed));
        Assert.IsEmpty(bench.Lenses(renamed));
        Assert.AreEqual("Pending", bench.StateName);
    }

    // issue 379: a new build writes the live file anew, for example after a package was changed.
    [TestMethod]
    public async Task ANewBuildTakesTheVerdictBackAndAsksAgain()
    {
        using var bench = new Bench();
        bench.Open();
        var older = await bench.PausedAsync();
        bench.Verdict(older, bench.Rule(ResultStatus.Proven));
        bench.Tell("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = new JsonArray(new JsonObject { ["uri"] = LspText.UriOf(bench.Built.LiveFile), ["type"] = 2 }) });
        Assert.AreEqual("Pending", bench.StateName);
        Assert.IsEmpty(bench.Lenses());
        bench.Verdict(older, bench.Rule(ResultStatus.Proven));
        Assert.IsEmpty(bench.Lenses());
        Assert.AreNotEqual(older.Id, (await bench.PausedAsync()).Id);
    }

    // issue 379: the answer of the service before belongs to nothing after its end.
    [TestMethod]
    public async Task AfterANewStartOfTheServiceOnlyTheNewRequestCounts()
    {
        using var bench = new Bench();
        bench.Open();
        var before = await bench.PausedAsync();
        bench.Server.Lost([before.Id], "gone");
        bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = LspServer.Recheck });
        var after = await bench.PausedAsync();
        bench.Verdict(before, bench.Rule(ResultStatus.Proven));
        Assert.AreEqual("Checking", bench.StateName);
        bench.Verdict(after, bench.Rule(ResultStatus.Refuted, bench.Refutation));
        Assert.AreEqual("Judged", bench.StateName);
        Assert.HasCount(1, bench.Diagnostics());
    }

    // issue 379: neither the pause nor a manual recheck gets around the project that says no.
    [TestMethod]
    [DataRow(LspServer.Recheck)]
    [DataRow(LspServer.Resume)]
    public async Task NoCommandGetsAroundASettingThatIsOff(string command)
    {
        using var bench = new Bench();
        var config = bench.Built.Write("selvage.config", """{"liveVerification":false}""");
        bench.Open();
        bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = LspServer.Pause });
        bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = LspServer.Resume });
        bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = command });
        await bench.PausedAsync();
        Assert.AreEqual("Off", bench.StateName);
        Assert.IsEmpty(bench.Asked);

        // The text that was typed meanwhile is the one that is verified.
        bench.Type(BuiltProject.Rule + "\n");
        await bench.PausedAsync();
        Assert.IsEmpty(bench.Asked);
        File.Delete(config);
        await bench.WatchedAsync(config);
        Assert.AreEqual(BuiltProject.Rule + "\n", Assert.IsInstanceOfType<LiveRequest.Submit>(bench.Asked.Single()).Buffers.Values.Single());
    }

    [TestMethod]
    public async Task OnlyTheTextAfterTheLastChangeIsSent()
    {
        using var bench = new Bench();
        bench.Open();
        for (var i = 0; i < 20; i++)
        {
            bench.Type(BuiltProject.Rule + new string('\n', i));
        }

        var request = await bench.PausedAsync();
        Assert.AreEqual(BuiltProject.Rule + new string('\n', 19), request.Buffers.Values.Single());
        Assert.HasCount(1, bench.Asked);
    }

    [TestMethod]
    [DataRow(LiveOutcome.Incomplete, "Incomplete")]
    [DataRow(LiveOutcome.Unavailable, "Unavailable")]
    [DataRow(LiveOutcome.Busy, "Unavailable")]
    [DataRow(LiveOutcome.Superseded, "Unavailable")]
    [DataRow(LiveOutcome.Off, "Off")]
    [DataRow(LiveOutcome.Untrusted, "Untrusted")]
    public async Task ARequestWithoutAVerdictSaysWhyAndShowsNoRule(LiveOutcome outcome, string state)
    {
        using var bench = new Bench();
        bench.Open();
        bench.Done(await bench.PausedAsync(), outcome, "because");
        Assert.AreEqual((state, "because"), (bench.StateName, (string?)bench.State["text"]));
        Assert.IsEmpty(bench.Lenses());
        Assert.IsEmpty(bench.Diagnostics());
    }

    [TestMethod]
    public async Task AServiceThatEndsLeavesNoVerdictOpen()
    {
        using var bench = new Bench();
        bench.Open();
        var request = await bench.PausedAsync();
        bench.Server.Lost([request.Id], "gone");
        Assert.AreEqual("Unavailable", bench.StateName);
        StringAssert.StartsWith((string?)bench.State["text"], Codes.LiveUnavailable);
        bench.Verdict(request, bench.Rule(ResultStatus.Proven));
        Assert.AreEqual("Unavailable", bench.StateName);

        // A verdict that was heard before stays right; only its proofs were not prepared.
        bench.Type(BuiltProject.Rule);
        request = await bench.PausedAsync();
        bench.Verdict(request, bench.Rule(ResultStatus.Proven));
        bench.Server.Lost([request.Id], "gone");
        Assert.AreEqual("Judged", bench.StateName);

        bench.Type(BuiltProject.Rule);
        bench.Server.Heard(new LiveEvent.Error((await bench.PausedAsync()).Id, "wrong"));
        Assert.AreEqual(("Unavailable", "wrong"), (bench.StateName, (string?)bench.State["text"]));
    }

    /// <summary>A newer request can wait for the next connection while the one before ends.</summary>
    // issue 477
    [TestMethod]
    public async Task TheEndOfAConnectionLeavesOtherRequestsAlone()
    {
        using var bench = new Bench();
        bench.Open();
        var request = await bench.PausedAsync();
        bench.Server.Lost(["another"], "gone");
        Assert.AreEqual("Checking", bench.StateName);
        bench.Verdict(request, bench.Rule(ResultStatus.Proven));
        Assert.AreEqual("Judged", bench.StateName);
    }

    /// <summary>Another program can hold the file with the compiler inputs for a moment. The linked source is known from nowhere else.</summary>
    // issue 477
    [TestMethod]
    public async Task InputsThatCannotBeReadAreReadAgainWithTheNextChange()
    {
        using var bench = new Bench(files: [("../linked/T.cs", BuiltProject.Rule)]);
        using (new FileStream(bench.Built.Compilation, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            bench.Open();
            Assert.IsEmpty(bench.After, "Nothing is known about the document yet.");
        }

        bench.Type(BuiltProject.Rule + "\n");
        Assert.AreEqual(BuiltProject.Rule + "\n", (await bench.PausedAsync()).Buffers.Values.Single());

        // The sources that were known stay known.
        File.SetLastWriteTimeUtc(bench.Built.Compilation, DateTime.UtcNow.AddHours(1));
        using (new FileStream(bench.Built.Compilation, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            bench.Type(BuiltProject.Rule + "\n\n");
            Assert.AreEqual(BuiltProject.Rule + "\n\n", (await bench.PausedAsync()).Buffers.Values.Single());
        }
    }

    // issue 477
    [TestMethod]
    public async Task AnUnforeseenExceptionAfterThePauseIsTheFaultOfTheServer()
    {
        using var bench = new Bench();
        bench.Open();
        bench.Fails = new InvalidOperationException("unforeseen");
        Assert.AreSame(bench.Fails, await Assert.ThrowsExactlyAsync<InvalidOperationException>(bench.PausedAsync));
        Assert.AreSame(bench.Fails, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => bench.Server.Fault));
    }

    /// <summary>The editor stays connected and says nothing more, and the process ends nevertheless.</summary>
    // issue 477
    [TestMethod]
    public async Task AnUnforeseenExceptionOfTheLinkEndsTheServer()
    {
        using var built = new BuiltProject();
        var (input, output) = (new Pipe(), new Pipe());
        var serving = LspServer.RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), TextWriter.Null, trusted: true, _ => throw new InvalidOperationException("unforeseen"), CancellationToken.None);
        using var editor = new LspConnection(Stream.Null, input.Writer.AsStream());
        await editor.WriteAsync(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["rootUri"] = LspText.UriOf(built.Home) } }, CancellationToken.None);
        await editor.WriteAsync(new JsonObject { ["method"] = "textDocument/didOpen", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspText.UriOf(built.Source), ["text"] = BuiltProject.Rule } } }, CancellationToken.None);
        Assert.AreEqual("unforeseen", (await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => serving)).Message);
    }

    [TestMethod]
    public async Task ASettingThatIsOffSendsNothingAndTakesEffectWithoutANewStart()
    {
        using var bench = new Bench();
        var config = bench.Built.Write("selvage.config", """{"liveVerification":false}""");
        bench.Open();
        await bench.PausedAsync();
        Assert.AreEqual("Off", bench.StateName);
        Assert.IsEmpty(bench.Asked);

        File.WriteAllText(config, "{}");
        await bench.WatchedAsync(config);
        Assert.AreEqual("Checking", bench.StateName);
        bench.Verdict(bench.Asked[^1], bench.Rule(ResultStatus.Refuted, bench.Refutation));
        Assert.HasCount(1, bench.Diagnostics());

        File.WriteAllText(config, """{"liveVerification":false}""");
        await bench.WatchedAsync(config);
        Assert.AreEqual("Off", bench.StateName);
        Assert.IsEmpty(bench.Diagnostics());
        Assert.IsEmpty(bench.Lenses());
    }

    [TestMethod]
    public async Task AWrongSettingIsShownInItsFile()
    {
        using var bench = new Bench();
        var config = bench.Built.Write("selvage.config", """{"liveVerification":"no"}""");
        bench.Open();
        await bench.PausedAsync();
        Assert.AreEqual("Unavailable", bench.StateName);
        Assert.AreEqual(Codes.BuildConfiguration, (string?)bench.Diagnostics(config).Single()!["code"]);
        Assert.IsEmpty(bench.Asked);
        File.Delete(config);
        await bench.WatchedAsync(config);
        Assert.IsEmpty(bench.Diagnostics(config));
        Assert.AreEqual("Checking", bench.StateName);
    }

    [TestMethod]
    public async Task AWorkspaceNobodyTrustsIsNotVerified()
    {
        using var bench = new Bench(trusted: false);
        bench.Open();
        await bench.PausedAsync();
        Assert.AreEqual("Untrusted", bench.StateName);
        Assert.IsEmpty(bench.Asked);
    }

    /// <summary>Until somebody trusts the workspace, no file is opened that the repository names, and none of its own (GHSA-9pwq-6w7x-29pg).</summary>
    [TestMethod]
    public async Task WithoutTrustNoFileOfTheWorkspaceIsRead()
    {
        using var bench = new Bench(trusted: false);

        // Each of these would be seen: the setting switches the verification off, and a file that names no project has no sources.
        File.WriteAllText(Path.Combine(bench.Built.Home, "selvage.config"), """{"liveVerification":false}""");
        File.WriteAllText(bench.Built.LiveFile, "x");
        using var live = new FileStream(bench.Built.LiveFile, FileMode.Open, FileAccess.Read, FileShare.None);
        using var compilation = new FileStream(bench.Built.Compilation, FileMode.Open, FileAccess.Read, FileShare.None);
        bench.Open();
        await bench.PausedAsync();
        Assert.AreEqual("Untrusted", bench.StateName);
        Assert.IsEmpty(bench.Asked);
    }

    [TestMethod]
    public async Task TheUserCanPauseGoOnAndCheckAgain()
    {
        using var bench = new Bench();
        bench.Open();
        bench.Verdict(await bench.PausedAsync(), bench.Rule(ResultStatus.Proven));
        JsonArray Run(string command) => (JsonArray)bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = command })!;

        Assert.AreEqual("Judged", (string?)Run(LspServer.Status).Single()!["state"]);
        Assert.AreEqual("Paused", (string?)Run(LspServer.Pause).Single()!["state"]);
        bench.Type(BuiltProject.Rule + "\n");
        Assert.AreEqual("Paused", bench.StateName);
        Assert.IsEmpty(bench.Lenses());
        Assert.AreEqual("Pending", (string?)Run(LspServer.Resume).Single()!["state"]);
        Assert.AreEqual(BuiltProject.Rule + "\n", (await bench.PausedAsync()).Buffers.Values.Single());

        var before = bench.Asked.Count;
        Run(LspServer.Recheck);
        Assert.AreEqual(TimeSpan.Zero, bench.After[^1]);
        await bench.PausedAsync();
        Assert.HasCount(before + 2, bench.Asked, "The running request is cancelled and a new one sent.");
    }

    [TestMethod]
    public async Task ClosingADocumentVerifiesTheFileAndClosingTheLastOneEndsTheWork()
    {
        using var bench = new Bench(files: [("T.cs", BuiltProject.Rule), ("U.cs", "class U;")]);
        var second = Path.Combine(bench.Built.Home, "U.cs");
        bench.Open();
        bench.Open(second, "class U2;");
        Assert.HasCount(2, (await bench.PausedAsync()).Buffers);
        bench.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = bench.Document(second) });
        CollectionAssert.AreEqual(new[] { bench.Built.Source }, (await bench.PausedAsync()).Buffers.Keys.ToArray());

        bench.Verdict(bench.Asked[^1], bench.Rule(ResultStatus.Refuted, bench.Refutation));
        bench.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = bench.Document() });
        Assert.IsEmpty(bench.Diagnostics());
        Assert.IsEmpty((JsonArray)bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = LspServer.Status })!);
        Assert.IsInstanceOfType<LiveRequest.Cancel>(bench.Asked[^1]);
    }

    [TestMethod]
    public async Task AFileThatAnotherProgramWritesIsVerifiedUnlessItIsOpen()
    {
        using var bench = new Bench(files: [("T.cs", BuiltProject.Rule), ("U.cs", "class U;")]);
        bench.Open();
        bench.Verdict(await bench.PausedAsync(), bench.Rule(ResultStatus.Proven));
        bench.Done(bench.Asked[^1], LiveOutcome.Judged);
        await bench.WatchedAsync(bench.Built.Source);
        Assert.AreEqual("Judged", bench.StateName, "The text in the editor counts, not the file.");
        await bench.WatchedAsync(Path.Combine(bench.Built.Home, "U.cs"));
        Assert.AreEqual("Checking", bench.StateName);
        await bench.WatchedAsync(Path.Combine(Path.GetDirectoryName(bench.Built.Home)!, "Other.cs"));
        Assert.HasCount(2, bench.Asked);
    }

    /// <summary>A linked file of two projects: both are asked, both are shown, and one that is repaired leaves the message of the other.</summary>
    [TestMethod]
    public async Task ALinkedFileBelongsToEveryProjectThatCompilesIt()
    {
        using var bench = new Bench(files: [("T.cs", BuiltProject.Rule)]);
        var other = Path.Combine(Directory.CreateDirectory(Path.Combine(bench.Built.Home, "second", "obj")).Parent!.FullName, "B.csproj");
        File.WriteAllText(other, "<Project />");
        File.WriteAllText(LiveProject.FileOf(other), File.ReadAllText(bench.Built.LiveFile).Replace("project=" + bench.Built.Project, "project=" + other, StringComparison.Ordinal));
        bench.Open();
        await bench.WatchedAsync(LiveProject.FileOf(other));
        await Task.WhenAll(bench.Server.Scheduled);
        bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = LspServer.Status });
        CollectionAssert.AreEquivalent(new[] { bench.Built.Project, other }, ((JsonArray)bench.Sent[^1]["result"]!).Select(p => (string?)p!["project"]).ToArray());
    }

    [TestMethod]
    public void TheEditorIsAskedToWatchTheFilesAndToRefresh()
    {
        using var bench = new Bench(watches: true);
        var registration = bench.Sent.Single(m => (string?)m["method"] == "client/registerCapability");
        StringAssert.Contains(registration.ToJsonString(), "selvage.config");
        Assert.IsTrue(bench.Server.Handle(new JsonObject { ["id"] = registration["id"]!.DeepClone(), ["result"] = null }));
        using var plain = new Bench();
        Assert.IsFalse(plain.Sent.Exists(m => (string?)m["method"] == "client/registerCapability"));
    }

    /// <summary>Issue 379: a build that VS Code starts on Windows writes c:\\ where the server reads C:\\. Elsewhere another case is another file.</summary>
    [TestMethod]
    public async Task TheTitleIsShownHoweverTheBuildWroteThePath()
    {
        using var bench = new Bench();
        bench.Open();
        var request = await bench.PausedAsync();
        var rule = bench.Rule(ResultStatus.Proven);
        bench.Verdict(request, rule with { Declared = rule.Declared with { File = bench.Built.Source.ToUpperInvariant() } });
        CollectionAssert.AreEqual(OperatingSystem.IsWindows() ? new[] { "Selvage: proven for this text, only a build confirms it" } : [], bench.Lenses());
        bench.Verdict(request, rule);
        Assert.HasCount(1, bench.Lenses());
    }

    [TestMethod]
    public async Task EveryStatusHasATitleAndAHintIsNoError()
    {
        using var bench = new Bench(watches: true);
        bench.Open();
        var request = await bench.PausedAsync();
        foreach (var (statuses, title) in new[]
        {
            (new[] { ResultStatus.Unknown }, "open"), ([ResultStatus.Unsupported], "not supported"), ([ResultStatus.Error], "not judged"), ([ResultStatus.Proven, ResultStatus.Refuted], "refuted for this text"),
            ([ResultStatus.Proven, ResultStatus.Unknown], "open"),
        })
        {
            bench.Verdict(request, [.. statuses.Select(s => bench.Rule(s))]);
            CollectionAssert.AreEqual(new[] { "Selvage: " + title }, bench.Lenses());
        }

        bench.Verdict(request, bench.Rule(ResultStatus.Proven, new RuleMessage(new SourcePlace(bench.Built.Source, 10, 9, ""), Codes.NeverReached, "never") { IsHint = true }), bench.Rule(ResultStatus.Error, new RuleMessage(null, Codes.ToolFailure, "failed")));
        CollectionAssert.AreEquivalent(new[] { 3, 1 }, bench.Diagnostics().Select(d => (int)d!["severity"]!).ToArray());
        Assert.IsTrue(bench.Sent.Exists(m => (string?)m["method"] == "workspace/codeLens/refresh"));
    }

    /// <summary>A change that cannot be read: nobody knows what the editor shows now, so nothing stays on it, and nothing is asked until the text is known again.</summary>
    // issue 511
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AChangeThatCannotBeReadTakesTheVerdictBack(bool named)
    {
        using var bench = new Bench();
        var other = bench.Built.Write("src/U.cs", "class U;");
        bench.Open();
        bench.Open(other, "class U;");
        bench.Verdict(await bench.PausedAsync(), bench.Rule(ResultStatus.Refuted, bench.Refutation));
        bench.Done(bench.Asked[^1], LiveOutcome.Judged);
        Assert.HasCount(1, bench.Diagnostics());
        var asked = bench.Asked.Count;

        var document = bench.Document();
        document["version"] = 2.5;
        if (!named)
        {
            document["uri"] = 5;
        }

        bench.Tell("textDocument/didChange", new JsonObject { ["textDocument"] = document, ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = "other" }) });
        Assert.IsEmpty(bench.Diagnostics());
        Assert.IsEmpty(bench.Lenses());
        Assert.AreEqual("Unavailable", bench.StateName);
        StringAssert.Contains((string?)bench.State["text"], Codes.LiveUnavailable);
        StringAssert.Contains((string?)bench.State["text"], named ? "T.cs" : ".cs");

        bench.Type("class U; ", other);
        bench.Type(BuiltProject.Rule + "\n");
        await bench.Server.Scheduled;
        Assert.AreEqual(("Unavailable", asked), (bench.StateName, bench.Asked.Count));

        bench.Open(text: BuiltProject.Rule + "\n\n");
        if (!named)
        {
            Assert.AreEqual("Unavailable", bench.StateName, "The text of the other file is not known either.");
            bench.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = bench.Document(other) });
        }

        Assert.AreEqual(BuiltProject.Rule + "\n\n", (await bench.PausedAsync()).Buffers[bench.Built.Source]);
        Assert.HasCount(asked + 1, bench.Asked);
    }

    /// <summary>A list of a message can have null as an entry. That is a message that cannot be read, and not the end of the server.</summary>
    // issue 511
    [TestMethod]
    public async Task AnEmptyEntryOfAListIsAMessageThatCannotBeRead()
    {
        using var bench = new Bench();
        bench.Open();
        await bench.PausedAsync();
        bench.Tell("textDocument/didChange", new JsonObject { ["textDocument"] = bench.Document(), ["contentChanges"] = new JsonArray((JsonNode?)null) });
        Assert.AreEqual("Unavailable", bench.StateName);

        bench.Open();
        var asked = (await bench.PausedAsync()).Id;
        bench.Tell("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = new JsonArray((JsonNode?)null) });
        Assert.AreNotEqual(asked, (await bench.PausedAsync()).Id);

        bench.Ask("initialize", new JsonObject { ["workspaceFolders"] = new JsonArray((JsonNode?)null) });
        Assert.AreEqual(-32602, (int)bench.Sent[^1]["error"]!["code"]!);
    }

    // issue 511
    [TestMethod]
    public void AnUnforeseenExceptionOfTheWorkLeavesTheServer()
    {
        using var bench = new Bench();
        bench.Open();
        var server = new LspServer(bench, _ => throw new InvalidOperationException("unforeseen"), (_, _) => Task.CompletedTask, trusted: true);
        Assert.AreEqual("unforeseen", Assert.ThrowsExactly<InvalidOperationException>(() => server.Handle(new JsonObject { ["id"] = 1, ["method"] = "textDocument/codeLens", ["params"] = new JsonObject { ["textDocument"] = bench.Document() } })).Message);
    }

    /// <summary>However many documents are open, each message reads the file of a project at most once.</summary>
    // issue 511
    [TestMethod]
    public async Task AMessageReadsEachProjectOnce()
    {
        long[] reads = [await ReadsAsync(1), await ReadsAsync(6)];
        Assert.AreEqual(reads[0], reads[1]);
        Assert.AreEqual(1, reads[0]);

        static async Task<long> ReadsAsync(int documents)
        {
            using var bench = new Bench();
            bench.Open();
            foreach (var i in Enumerable.Range(1, documents - 1))
            {
                bench.Open(Path.Combine(bench.Built.Home, $"N{i}.cs"), "");
            }

            await bench.PausedAsync();
            var before = bench.Server.Finder.Reads;
            bench.Type(BuiltProject.Rule + "\n");
            return bench.Server.Finder.Reads - before;
        }
    }

    /// <summary>The input is no message any more: the process ends with a reason.</summary>
    // issue 511
    [TestMethod]
    [DataRow("no json")]
    [DataRow("""{"id":1,"id":2}""")]
    public async Task WhatIsNoMessageEndsTheServerWithAReason(string content)
    {
        using var errors = new StringWriter();
        var bytes = Encoding.UTF8.GetBytes($"Content-Length: {content.Length}\r\n\r\n{content}");
        Assert.AreEqual(ExitCodes.TechnicalError, await LspServer.RunAsync(new MemoryStream(bytes), Stream.Null, errors, trusted: true, _ => Task.FromResult<(LiveClient?, string?)>((null, "no service")), CancellationToken.None));
        StringAssert.Contains(errors.ToString(), $"Error: {Codes.LiveUnavailable}: The editor sent something that is no message");
    }

    [TestMethod]
    public void AWrongOrUnknownMessageIsAnsweredAndNothingEnds()
    {
        using var bench = new Bench();
        bench.Ask("textDocument/hover", []);
        Assert.AreEqual(-32601, (int)bench.Sent[^1]["error"]!["code"]!);
        bench.Ask("workspace/executeCommand", new JsonObject { ["command"] = 5 });
        Assert.AreEqual(-32602, (int)bench.Sent[^1]["error"]!["code"]!);
        var count = bench.Sent.Count;
        bench.Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspText.UriOf(bench.Built.Source), ["version"] = "x" } });
        bench.Tell("$/setTrace", []);
        bench.Type("not open");
        bench.Open(Path.Combine(bench.Built.Home, "notes.txt"));
        bench.Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = "untitled:1", ["text"] = "" } });
        Assert.IsTrue(bench.Server.Handle([]));
        Assert.HasCount(count, bench.Sent);
        Assert.IsEmpty(bench.After);
    }

    [TestMethod]
    public async Task ShutdownTakesEverythingBackAndExitEnds()
    {
        using var bench = new Bench();
        bench.Open();
        bench.Verdict(await bench.PausedAsync(), bench.Rule(ResultStatus.Refuted, bench.Refutation));
        Assert.IsFalse(bench.Server.Stopped);
        bench.Ask("shutdown", []);
        Assert.IsTrue(bench.Server.Stopped);
        Assert.IsEmpty(bench.Diagnostics());
        bench.Open();
        Assert.IsFalse(bench.Server.Handle(new JsonObject { ["method"] = "exit" }));
        await bench.Server.Scheduled;
        Assert.HasCount(2, bench.Asked, "Nothing is sent after the end.");
    }

    /// <summary>The whole way over real streams and the real pipe: an editor, the language server and a service.</summary>
    [TestMethod]
    public async Task AnEditorIsServedOverStreams()
    {
        using var home = new TempDirectory();
        using var built = new BuiltProject();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        using var stop = new CancellationTokenSource();
        var service = new LiveServer(endpoint, (job, publish, _) =>
        {
            publish(id => new LiveEvent.Verdict(id, [new LiveRule("M", new SourcePlace(built.Source, 6, 24, ""), ResultStatus.Proven, false, [])], []));
            return Task.FromResult(new LiveEnd(LiveOutcome.Judged, null, job.Buffers.Count));
        }, _ => throw new InvalidOperationException("Nobody asks for the status."), token => Task.Delay(Timeout.Infinite, token)).RunAsync(stop.Token);
        var (input, output) = (new Pipe(), new Pipe());
        var serving = LspServer.RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), TextWriter.Null, trusted: true, token => LiveClient.ConnectAsync(endpoint, () => null, TimeSpan.FromMinutes(1), token), CancellationToken.None);
        using var editor = new LspConnection(output.Reader.AsStream(), input.Writer.AsStream());
        await editor.WriteAsync(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["rootUri"] = LspText.UriOf(built.Home) } }, CancellationToken.None);
        await editor.WriteAsync(new JsonObject { ["method"] = "textDocument/didOpen", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspText.UriOf(built.Source), ["version"] = 1, ["text"] = BuiltProject.Rule } } }, CancellationToken.None);
        List<string> states = [];
        while (states.LastOrDefault() != "Judged 1")
        {
            var message = (await editor.ReadAsync(CancellationToken.None))!;
            if ((string?)message["method"] == "selvage/status")
            {
                states.Add($"{message["params"]!["state"]} {message["params"]!["prepared"]}");
            }
        }

        CollectionAssert.AreEqual(new[] { "Pending ", "Checking ", "Judged ", "Judged 1" }, states);
        await editor.WriteAsync(new JsonObject { ["id"] = 2, ["method"] = "shutdown" }, CancellationToken.None);
        await editor.WriteAsync(new JsonObject { ["method"] = "exit" }, CancellationToken.None);
        Assert.AreEqual(0, await serving);
        await stop.CancelAsync();
        Assert.IsTrue(await service);
    }

    [TestMethod]
    public async Task AnEditorThatVanishesOrAServiceThatCannotStartIsNoCrash()
    {
        using var built = new BuiltProject();
        var (input, output) = (new Pipe(), new Pipe());
        var serving = LspServer.RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), TextWriter.Null, trusted: true, _ => Task.FromResult<(LiveClient?, string?)>((null, "no service")), CancellationToken.None);
        using var editor = new LspConnection(output.Reader.AsStream(), input.Writer.AsStream());
        await editor.WriteAsync(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["workspaceFolders"] = new JsonArray(new JsonObject { ["uri"] = LspText.UriOf(built.Home) }) } }, CancellationToken.None);
        await editor.WriteAsync(new JsonObject { ["method"] = "textDocument/didOpen", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspText.UriOf(built.Source), ["text"] = BuiltProject.Rule } } }, CancellationToken.None);
        JsonObject? state = null;
        while ((string?)state?["state"] != "Unavailable")
        {
            state = (await editor.ReadAsync(CancellationToken.None))!["params"] as JsonObject;
        }

        StringAssert.Contains((string?)state["text"], "no service");
        await input.Writer.CompleteAsync();
        Assert.AreEqual(ExitCodes.TechnicalError, await serving);
    }

    [TestMethod]
    public void AProjectIsFoundFromBelowAndThroughItsSources()
    {
        using var built = new BuiltProject(("src/T.cs", BuiltProject.Rule), ("../linked/U.cs", "class U;"));
        var linked = Path.GetFullPath(Path.Combine(built.Home, "..", "linked", "U.cs"));
        string[] expected = [built.Project];
        CollectionAssert.AreEqual(expected, new ProjectFinder([], isTrusted: true).Now().Of(built.Source).ToArray(), "Without a workspace the directories above the file are searched.");
        CollectionAssert.AreEqual(expected, new ProjectFinder([built.Home], isTrusted: true).Now().Of(linked).ToArray());
        Assert.IsEmpty(new ProjectFinder([], isTrusted: true).Now().Of(linked));
        CollectionAssert.AreEqual(expected, new ProjectFinder([built.Home], isTrusted: true).Now().Of(Path.Combine(built.Home, "New.cs")).ToArray(), "A new file belongs to the project of its directory.");

        // Without trust only the names of files count: what the build wrote about its sources is not opened.
        Assert.IsEmpty(new ProjectFinder([built.Home], isTrusted: false).Now().Of(linked));
        CollectionAssert.AreEqual(expected, new ProjectFinder([built.Home], isTrusted: false).Now().Of(built.Source).ToArray());

        // One that is no project any more, and one that appears.
        var finder = new ProjectFinder([built.Home, Path.Combine(built.Home, "none")], isTrusted: true);
        File.WriteAllText(built.LiveFile, "x");
        CollectionAssert.AreEqual(expected, finder.Now().Of(built.Source).ToArray());
        File.Delete(built.LiveFile);
        finder.Forget();
        Assert.IsEmpty(finder.Now().Of(built.Source));
    }

    /// <summary>A link can lead to another computer, so without trust nobody follows it (GHSA-9pwq-6w7x-29pg).</summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void WithoutTrustNoLinkIsFollowed()
    {
        using var built = new BuiltProject(("src/T.cs", BuiltProject.Rule));
        var obj = Path.Combine(built.Home, "obj");
        Directory.Move(obj, Path.Combine(built.Home, "elsewhere"));
        Directory.CreateSymbolicLink(obj, Path.Combine(built.Home, "elsewhere"));
        Assert.IsEmpty(new ProjectFinder([built.Home], isTrusted: false).Now().Of(built.Source));
        CollectionAssert.AreEqual(new[] { built.Project }, new ProjectFinder([built.Home], isTrusted: true).Now().Of(built.Source).ToArray());
    }
}
