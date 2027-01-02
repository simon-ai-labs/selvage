using System.IO.Pipes;
using Selvage.Cli.Live;
using Selvage.Cli.Lsp;

namespace Selvage.Tests;

/// <summary>The local service over its real pipe, with a verification that the test controls (issue 375).</summary>
[TestClass]
public sealed class LiveServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationToken;

    private sealed class Service : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        public Service(string home, Func<LiveJob, Action<Func<string, LiveEvent>>, CancellationToken, Task<LiveEnd>>? verify = null, Func<CancellationToken, Task>? pause = null)
        {
            var (endpoint, problem) = LiveEndpoint.In(home, "test");
            Assert.IsNull(problem);
            Endpoint = endpoint!;
            Server = new LiveServer(Endpoint, verify ?? ((_, _, _) => Task.FromResult(new LiveEnd(LiveOutcome.Judged, null, 1))), Status, pause ?? (token => Task.Delay(Timeout.Infinite, token)));
            Running = Server.RunAsync(_stop.Token);
        }

        private static LiveStatus Status(LiveLoad load) => new()
        {
            Process = Environment.ProcessId, Clients = load.Clients, Waiting = load.Waiting, Running = load.Running, Started = load.Started, Judged = load.Judged, Cancelled = load.Cancelled, Superseded = load.Superseded,
            MemoryBytes = 0, Projects = 0, FreshProofs = 7, KeptProofs = 0, StoredProofs = 0, LeanStarts = 0, ProbeStarts = 0, ParsedFiles = 0,
        };

        public LiveEndpoint Endpoint { get; }
        public LiveServer Server { get; }
        public Task<bool> Running { get; }

        public async Task<LiveClient> ConnectAsync()
        {
            // The number is only the end of a test that has failed already; the service listens at once.
            var (client, problem) = await LiveClient.ConnectAsync(Endpoint, () => null, TimeSpan.FromMinutes(1), CancellationToken.None);
            Assert.IsNull(problem);
            return client!;
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await Running;
            _stop.Dispose();
        }
    }

    private static string Project(TempDirectory home, string? config = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(home.Path, "app")).FullName;
        if (config is not null)
        {
            File.WriteAllText(Path.Combine(directory, "selvage.config"), config);
        }

        return Path.Combine(directory, "A.csproj");
    }

    private static LiveRequest.Submit Submit(string id, string project, string text = "x", bool trusted = true)
        => new(id, project, new Dictionary<string, string> { [Path.ChangeExtension(project, ".cs")] = text }, trusted);

    private async Task<LiveEvent> AskAsync(LiveClient client, LiveRequest request)
    {
        await client.SendAsync(request, Ct);
        return (await client.ReceiveAsync(Ct))!;
    }

    [TestMethod]
    public async Task AClientIsAnsweredAndTheServiceEndsWhenItIsAsked()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using var client = await service.ConnectAsync();
        var done = await AskAsync(client, Submit("1", Project(home)));
        Assert.AreEqual(("1", LiveOutcome.Judged, 1), (done.Id, done.Outcome, done.Prepared!.Value));

        var status = Assert.IsInstanceOfType<LiveEvent.Status>(await AskAsync(client, new LiveRequest.Status("s"))).Now;
        Assert.AreEqual((Environment.ProcessId, 1, 1L, 1L, 7L), (status.Process, status.Clients, status.Started, status.Judged, status.FreshProofs));

        Assert.IsInstanceOfType<LiveEvent.Stopping>(await AskAsync(client, new LiveRequest.Shutdown("e")));
        Assert.IsNull(await client.ReceiveAsync(Ct));
        Assert.IsTrue(await service.Running);
        Assert.IsFalse(Directory.Exists(service.Endpoint.Work));
        Assert.IsNotNull((await LiveClient.ConnectAsync(service.Endpoint, null, TimeSpan.Zero, Ct)).Problem);
    }

    /// <summary>A service that runs can be reached at any moment, also right after a client that left at once: who does not wait would take it for one that does not run.</summary>
    // issue 582
    [TestMethod]
    public async Task ARunningServiceIsReachedRightAfterAnotherClientHasLeft()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await (await service.ConnectAsync()).DisposeAsync();
        for (var i = 0; i < 2000; i++)
        {
            await using (var hasty = new NamedPipeClientStream(".", service.Endpoint.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await hasty.ConnectAsync(TimeSpan.Zero, Ct);
            }

            var (client, problem) = await LiveClient.ConnectAsync(service.Endpoint, null, TimeSpan.Zero, Ct);
            Assert.IsNull(problem, $"Round {i}: {problem}");
            await client!.DisposeAsync();
        }
    }

    /// <summary>Issue 375: the end of the service must not cut what it still says to the one who asked for it. The long text is still being sent when the request to end arrives.</summary>
    [TestMethod]
    public async Task WhoAsksForTheEndHearsEverythingUpToTheAnswer()
    {
        using var home = new TempDirectory();
        var text = new string('x', 16 * 1024 * 1024);
        await using var service = new Service(home.Path, (_, say, _) =>
        {
            say(id => new LiveEvent.Progress(id, text));
            return Task.FromResult(new LiveEnd(LiveOutcome.Judged, null, 1));
        });
        await using var client = await service.ConnectAsync();
        await client.SendAsync(Submit("1", Project(home)), Ct);
        await client.SendAsync(new LiveRequest.Shutdown("e"), Ct);
        List<LiveEvent> heard = [];
        while (await client.ReceiveAsync(Ct) is { } said)
        {
            heard.Add(said);
        }

        Assert.AreEqual(new LiveEvent.Stopping("e"), heard[^1]);
        Assert.IsTrue(await service.Running);
    }

    /// <summary>One that asks for the end and leaves at once has its wish as well.</summary>
    [TestMethod]
    public async Task TheServiceEndsAlsoForAClientThatDoesNotWait()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using (var client = await service.ConnectAsync())
        {
            await client.SendAsync(new LiveRequest.Shutdown("e"), Ct);
        }

        Assert.IsTrue(await service.Running);
    }

    [TestMethod]
    public async Task OnlyOneServiceRunsAndASecondOneTouchesNothing()
    {
        using var home = new TempDirectory();
        await using var first = new Service(home.Path);
        await using var client = await first.ConnectAsync();
        File.WriteAllText(Path.Combine(first.Endpoint.Work, "mine"), "");
        await using var second = new Service(home.Path);
        Assert.IsFalse(await second.Running);
        Assert.IsTrue(File.Exists(Path.Combine(first.Endpoint.Work, "mine")));
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("1", Project(home)))).Outcome);
    }

    /// <summary>A service that was killed leaves its socket and its directory behind. The next one takes both away.</summary>
    [TestMethod]
    public async Task WhatAKilledServiceLeftIsNoObstacle()
    {
        using var home = new TempDirectory();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        File.WriteAllText(endpoint.Lock, "");
        Directory.CreateDirectory(endpoint.Work);
        File.WriteAllText(Path.Combine(endpoint.Work, "old"), "");
        if (!OperatingSystem.IsWindows())
        {
            File.WriteAllText(endpoint.Pipe, "");
        }

        await using var service = new Service(home.Path);
        await using var client = await service.ConnectAsync();
        Assert.IsFalse(File.Exists(Path.Combine(endpoint.Work, "old")));
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("1", Project(home)))).Outcome);
    }

    [TestMethod]
    public async Task AServiceNobodyNeedsEndsAndOneAtWorkDoesNot()
    {
        using var home = new TempDirectory();
        var pauses = System.Threading.Channels.Channel.CreateUnbounded<TaskCompletionSource>();
        var work = new TaskCompletionSource<LiveEnd>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = new Service(home.Path, (_, _, _) => work.Task, async token =>
        {
            var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await pauses.Writer.WriteAsync(over, CancellationToken.None);
            await over.Task.WaitAsync(token);
        });
        await using var client = await service.ConnectAsync();
        await client.SendAsync(Submit("1", Project(home)), Ct);
        await client.SendAsync(new LiveRequest.Status("s"), Ct);
        Assert.AreEqual(1, Assert.IsInstanceOfType<LiveEvent.Status>(await client.ReceiveAsync(Ct)).Now.Running);

        (await pauses.Reader.ReadAsync(Ct)).SetResult();
        var second = await pauses.Reader.ReadAsync(Ct);
        work.SetResult(new LiveEnd(LiveOutcome.Judged));
        Assert.AreEqual(LiveOutcome.Judged, (await client.ReceiveAsync(Ct))!.Outcome);
        second.SetResult();
        Assert.IsNull(await client.ReceiveAsync(Ct));
        Assert.IsTrue(await service.Running);
    }

    [TestMethod]
    public async Task ALostClientCancelsItsOwnWorkOnly()
    {
        using var home = new TempDirectory();
        var begun = System.Threading.Channels.Channel.CreateUnbounded<(LiveJob Job, CancellationToken Token, TaskCompletionSource<LiveEnd> End)>();
        await using var service = new Service(home.Path, async (job, _, token) =>
        {
            var end = new TaskCompletionSource<LiveEnd>(TaskCreationOptions.RunContinuationsAsynchronously);
            await begun.Writer.WriteAsync((job, token, end), CancellationToken.None);
            await using var stopped = token.Register(() => end.TrySetCanceled(token));
            return await end.Task;
        });
        var leaving = await service.ConnectAsync();
        await using var staying = await service.ConnectAsync();
        await leaving.SendAsync(Submit("1", Project(home), "mine"), Ct);
        var alone = await begun.Reader.ReadAsync(Ct);
        await staying.SendAsync(Submit("1", Project(home), "theirs"), Ct);
        await leaving.DisposeAsync();
        var next = await begun.Reader.ReadAsync(Ct);
        Assert.IsTrue(alone.Token.IsCancellationRequested);
        Assert.AreEqual("theirs", next.Job.Buffers.Values.Single());
        next.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        Assert.AreEqual(LiveOutcome.Judged, (await staying.ReceiveAsync(Ct))!.Outcome);
    }

    [TestMethod]
    [DataRow("""{"liveVerification":false}""", true, LiveOutcome.Off)]
    [DataRow("""{"liveVerification":false}""", false, LiveOutcome.Untrusted)]
    [DataRow("no JSON", false, LiveOutcome.Untrusted)]
    [DataRow("""{"liveVerification":1}""", true, LiveOutcome.Unavailable)]
    [DataRow("""{"liveVerification":true}""", false, LiveOutcome.Untrusted)]
    [DataRow(null, false, LiveOutcome.Untrusted)]
    [DataRow("{}", true, LiveOutcome.Judged)]
    public async Task TheSettingAndTheTrustDecideBeforeAnythingIsDone(string? config, bool trusted, LiveOutcome expected)
    {
        using var home = new TempDirectory();
        var asked = 0;
        await using var service = new Service(home.Path, (_, _, _) =>
        {
            Interlocked.Increment(ref asked);
            return Task.FromResult(new LiveEnd(LiveOutcome.Judged));
        });
        await using var client = await service.ConnectAsync();
        Assert.AreEqual(expected, (await AskAsync(client, Submit("1", Project(home, config), trusted: trusted))).Outcome);
        Assert.AreEqual(expected == LiveOutcome.Judged ? 1 : 0, asked);
    }

    /// <summary>The file is read for every request: one change of it takes effect without a new start, for its project alone.</summary>
    [TestMethod]
    public async Task ASettingThatChangesHoldsForTheNextRequestOfItsProject()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using var client = await service.ConnectAsync();
        var project = Project(home, "{}");
        var other = Path.Combine(Directory.CreateDirectory(Path.Combine(home.Path, "other")).FullName, "B.csproj");
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("1", project))).Outcome);
        Project(home, """{"liveVerification":false}""");
        Assert.AreEqual(LiveOutcome.Off, (await AskAsync(client, Submit("2", project))).Outcome);
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("3", other))).Outcome);
        Project(home, """{"liveVerification":true}""");
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("4", project))).Outcome);
    }

    [TestMethod]
    public async Task AWrongRequestIsNamedAndTheConnectionGoesOn()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using var client = await service.ConnectAsync();
        var project = Project(home);
        LiveRequest[] wrong =
        [
            Submit("2", "app/A.csproj"), Submit("3", Path.ChangeExtension(project, ".sln")), Submit("4", Path.Combine(home.Path, "x") + "/../A.csproj"),
            Submit("5", project) with { Buffers = new Dictionary<string, string> { ["A.cs"] = "" } }, new LiveRequest.Hello("6", LiveFrames.Version, VerifyPipeline.ToolVersion),
        ];
        foreach (var request in wrong)
        {
            var answer = await AskAsync(client, request);
            Assert.AreEqual(request is LiveRequest.Submit submit ? submit.Id : "6", Assert.IsInstanceOfType<LiveEvent.Error>(answer).Id);
        }

        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("7", project) with { Buffers = new Dictionary<string, string>() })).Outcome);
        await client.SendAsync(new LiveRequest.Cancel("none"), Ct);
        await client.SendAsync(new LiveRequest.Cancel(project), Ct);
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("8", project))).Outcome);
    }

    /// <summary>A request of another form is no request: the error names none, its connection ends, and the others go on.</summary>
    // issue 511
    [TestMethod]
    [DataRow("""{"type":"submit","id":"1"}""")]
    [DataRow("""{"type":"submit","id":"1","project":null,"buffers":{},"trusted":true}""")]
    [DataRow("""{"type":"cancel","id":"1"}""")]
    [DataRow("""{"type":"run","id":"1"}""")]
    [DataRow("""{"id":"1","type":"status"}""")]
    public async Task ARequestOfAnotherFormEndsItsConnection(string json)
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using var client = await service.ConnectAsync();
        await using var pipe = new NamedPipeClientStream(".", service.Endpoint.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(Ct);
        await LiveFrames.WriteAsync<LiveRequest>(pipe, new LiveRequest.Hello("h", LiveFrames.Version, VerifyPipeline.ToolVersion), Ct);
        Assert.AreEqual(new LiveEvent.Hello("h", LiveFrames.Version, VerifyPipeline.ToolVersion), await LiveFrames.ReadAsync<LiveEvent>(pipe, Ct));
        await pipe.WriteAsync(Frame(json), Ct);
        Assert.AreEqual("", Assert.IsInstanceOfType<LiveEvent.Error>(await LiveFrames.ReadAsync<LiveEvent>(pipe, Ct)).Id);
        Assert.IsNull(await LiveFrames.ReadAsync<LiveEvent>(pipe, Ct));
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("1", Project(home)))).Outcome);
    }

    private static byte[] Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        return [.. BitConverter.GetBytes(body.Length), .. body];
    }

    // issue 511
    [TestMethod]
    public async Task EveryKindIsWrittenAndReadBack()
    {
        LiveRequest[] requests = [new LiveRequest.Hello("1", 2, "3"), new LiveRequest.Submit("1", "/p/A.csproj", new Dictionary<string, string> { ["/p/A.cs"] = "ä" }, true), new LiveRequest.Cancel("/p/A.csproj"), new LiveRequest.Status("1"), new LiveRequest.Shutdown("1")];
        var place = new SourcePlace("/p/A.cs", 1, 2, "x");
        var status = new LiveStatus { Process = 1, Clients = 2, Waiting = 3, Running = 4, Started = 5, Judged = 6, Cancelled = 7, Superseded = 8, MemoryBytes = 9, Projects = 10, FreshProofs = 11, KeptProofs = 12, StoredProofs = 13, LeanStarts = 14, ProbeStarts = 15, ParsedFiles = 16 };
        LiveEvent[] events =
        [
            new LiveEvent.Hello("1", 2, "3"), new LiveEvent.Progress("1", "compile"), new LiveEvent.Verdict("1", [new LiveRule("M", place, ResultStatus.Refuted, false, [new RuleMessage(place, "c", "t"), new RuleMessage(null, "c", "t") { IsHint = true }])], [new LivePhase("compile", 3)]),
            new LiveEvent.Done("1", LiveOutcome.Judged), new LiveEvent.Done("1", LiveOutcome.Unavailable, "c", "t", 4), new LiveEvent.Error("1", "t"), new LiveEvent.Error("1", "t", 2, "3"), new LiveEvent.Status("1", status), new LiveEvent.Stopping("1"),
        ];
        await ReadBackAsync(requests);
        await ReadBackAsync(events);
        CollectionAssert.AreEquivalent(typeof(LiveRequest).GetNestedTypes(), requests.Select(r => r.GetType()).Distinct().ToArray());
        CollectionAssert.AreEquivalent(typeof(LiveEvent).GetNestedTypes(), events.Select(e => e.GetType()).Distinct().ToArray());

        async Task ReadBackAsync<T>(T[] messages) where T : class
        {
            foreach (var message in messages)
            {
                using var stream = new MemoryStream();
                await LiveFrames.WriteAsync(stream, message, Ct);
                stream.Position = 0;
                var read = await LiveFrames.ReadAsync<T>(stream, Ct);
                Assert.AreEqual(message.GetType(), read!.GetType());
                Assert.AreEqual(JsonSerializer.Serialize(message), JsonSerializer.Serialize(read));
            }
        }
    }

    // issue 511
    [TestMethod]
    [DataRow("""{"type":"submit","id":"1"}""")]
    [DataRow("""{"type":"submit","id":"1","project":"/p/A.csproj","trusted":true}""")]
    [DataRow("""{"type":"hello","id":"1","selvage":"1"}""")]
    [DataRow("""{"type":"cancel","project":"/p/A.csproj","buffers":{}}""")]
    [DataRow("""{"type":"run"}""")]
    [DataRow("""{"id":"1","type":"status"}""")]
    [DataRow("""{"id":"1"}""")]
    public async Task AMissingFieldOrAnUnknownKindIsNoMessage(string json)
    {
        using var stream = new MemoryStream(Frame(json));
        await Assert.ThrowsExactlyAsync<ProtocolException>(() => LiveFrames.ReadAsync<LiveRequest>(stream, Ct));
    }

    /// <summary>What another program could send: no greeting, another version, too much, or no message at all. Each ends its own connection.</summary>
    [TestMethod]
    public async Task AStrangerIsRefusedAndTheOthersGoOn()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using var client = await service.ConnectAsync();

        async Task<LiveEvent?> StrangerAsync(Func<Stream, Task> write)
        {
            await using var pipe = new NamedPipeClientStream(".", service.Endpoint.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(Ct);
            await write(pipe);
            var answer = await LiveFrames.ReadAsync<LiveEvent>(pipe, Ct);
            Assert.IsNull(await LiveFrames.ReadAsync<LiveEvent>(pipe, Ct), "The connection has to end.");
            return answer;
        }

        var hello = new LiveRequest.Hello("h", LiveFrames.Version, VerifyPipeline.ToolVersion);
        foreach (var refused in new LiveRequest[] { hello with { Version = LiveFrames.Version + 1 }, hello with { Version = 1 }, hello with { Selvage = "0" }, Submit("1", Project(home)) })
        {
            var answer = Assert.IsInstanceOfType<LiveEvent.Error>(await StrangerAsync(s => LiveFrames.WriteAsync(s, refused, Ct)));
            Assert.AreEqual((LiveFrames.Version, VerifyPipeline.ToolVersion), (answer.Version!.Value, answer.Selvage));
        }

        foreach (var bytes in new[] { BitConverter.GetBytes(LiveFrames.MaxBytes + 1), BitConverter.GetBytes(-1), BitConverter.GetBytes(0), [2, 0, 0, 0, (byte)'[', (byte)']'], [2, 0, 0, 0, (byte)'{', (byte)'}'], [4, 0, 0, 0, (byte)'n', (byte)'u', (byte)'l', (byte)'l'] })
        {
            Assert.IsInstanceOfType<LiveEvent.Error>(await StrangerAsync(s => s.WriteAsync(bytes, Ct).AsTask()));
        }

        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("1", Project(home)))).Outcome);
    }

    [TestMethod]
    public async Task AFrameThatEndsTooEarlyIsNoMessage()
    {
        using var whole = new MemoryStream();
        await LiveFrames.WriteAsync<LiveRequest>(whole, new LiveRequest.Status("ä"), Ct);
        whole.Position = 0;
        Assert.AreEqual(new LiveRequest.Status("ä"), await LiveFrames.ReadAsync<LiveRequest>(whole, Ct));
        Assert.IsNull(await LiveFrames.ReadAsync<LiveRequest>(whole, Ct));
        foreach (var length in new[] { 2, 4, (int)whole.Length - 1 })
        {
            using var cut = new MemoryStream(whole.ToArray()[..length]);
            await Assert.ThrowsExactlyAsync<ProtocolException>(() => LiveFrames.ReadAsync<LiveRequest>(cut, Ct));
        }
    }

    [TestMethod]
    public void TheEndpointBelongsToTheUserTheHomeAndTheVersion()
    {
        using var home = new TempDirectory();
        var one = LiveEndpoint.In(home.Path, "1").Endpoint!;
        Assert.AreEqual(one, LiveEndpoint.In(home.Path, "1").Endpoint);
        Assert.AreNotEqual(one.Pipe, LiveEndpoint.In(home.Path, "2").Endpoint!.Pipe);
        if (!OperatingSystem.IsWindows())
        {
            var directory = Path.GetDirectoryName(one.Pipe)!;
            File.SetUnixFileMode(directory, (UnixFileMode)0b111_111_111);
            Assert.IsNotNull(LiveEndpoint.In(home.Path, "1").Endpoint);
            Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
            StringAssert.Contains(LiveEndpoint.In(Path.Combine(home.Path, new string('x', 100)), "1").Problem, "too long for a socket");
        }

        File.WriteAllText(Path.Combine(home.Path, "file"), "");
        Assert.IsNull(LiveEndpoint.In(Path.Combine(home.Path, "file"), "1").Endpoint);
    }

    /// <summary>Such a request cannot be read, so its error names none and its connection ends, as for everything that is no message. The service and the other connections go on.</summary>
    // issue 477
    [TestMethod]
    public async Task ATextThatIsNullIsAnErrorAndTheNextRequestIsJudged()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        await using var other = await service.ConnectAsync();
        await using (var client = await service.ConnectAsync())
        {
            var answer = await AskAsync(client, Submit("1", Project(home), null!));
            Assert.AreEqual("", Assert.IsInstanceOfType<LiveEvent.Error>(answer).Id);
            Assert.IsNull(await client.ReceiveAsync(Ct));
        }

        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(other, Submit("2", Project(home)))).Outcome);
        await using var next = await service.ConnectAsync();
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(next, Submit("3", Project(home)))).Outcome);
    }

    /// <summary>A job that needs a while to end holds the lock, and a new service could not start. So nobody is told earlier that the service was stopped.</summary>
    // issue 477
    [TestMethod]
    public async Task TheEndOfTheConnectionIsTheEndOfTheService()
    {
        using var home = new TempDirectory();
        var (begun, stopping, released) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        await using var service = new Service(home.Path, async (_, _, token) =>
        {
            await using var told = token.Register(stopping.SetResult);
            begun.SetResult();
            await released.Task;
            return new LiveEnd(LiveOutcome.Cancelled);
        });
        await using var worker = await service.ConnectAsync();
        await worker.SendAsync(Submit("1", Project(home)), Ct);
        await begun.Task;
        await using var client = await service.ConnectAsync();
        Assert.IsInstanceOfType<LiveEvent.Stopping>(await AskAsync(client, new LiveRequest.Shutdown("e")));
        var ended = client.ReceiveAsync(Ct);
        await stopping.Task;
        Assert.IsFalse(ended.IsCompleted);
        released.SetResult();
        Assert.IsNull(await ended);
        await using (new FileStream(service.Endpoint.Lock, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        Assert.IsFalse(Directory.Exists(service.Endpoint.Work));
    }

    /// <summary>Only a lock that somebody holds means that another service runs.</summary>
    // issue 488
    [TestMethod]
    public async Task ALockThatCannotBeOpenedEndsTheServiceWithItsReason()
    {
        using var home = new TempDirectory();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        Directory.CreateDirectory(endpoint.Lock);
        LiveServer Server() => new(endpoint, (_, _, _) => Task.FromResult(new LiveEnd(LiveOutcome.Judged)), _ => throw new AssertFailedException("Nobody asks for the status."), token => Task.Delay(Timeout.Infinite, token));

        await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => Server().RunAsync(Ct));

        Directory.Delete(endpoint.Lock);
        using (ExclusiveFile.TryOpen(endpoint.Lock))
        {
            Assert.IsFalse(await Server().RunAsync(Ct), "Neighbour: somebody holds it.");
        }
    }

    // issue 477
    [TestMethod]
    public async Task AnUnforeseenExceptionWhileARequestIsAnsweredEndsTheService()
    {
        using var home = new TempDirectory();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        var running = new LiveServer(endpoint, (_, _, _) => Task.FromResult(new LiveEnd(LiveOutcome.Judged)), _ => throw new InvalidOperationException("unforeseen"), token => Task.Delay(Timeout.Infinite, token)).RunAsync(Ct);
        var (client, problem) = await LiveClient.ConnectAsync(endpoint, () => null, TimeSpan.FromMinutes(1), Ct);
        Assert.IsNull(problem);
        await using (client!)
        {
            await client!.SendAsync(new LiveRequest.Status("s"), Ct);
            Assert.AreEqual("unforeseen", (await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => running)).Message);
            Assert.IsNull(await client.ReceiveAsync(Ct));
        }
    }

    /// <summary>The first connection takes a while and fails. One attempt is enough for everything that came meanwhile, and only the newest text of each project counts.</summary>
    // issue 477
    [TestMethod]
    public async Task OneConnectionIsMadeForAllThatWaitAndItsFailureNamesTheNewest()
    {
        using var home = new TempDirectory();
        var attempts = 0;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = new TaskCompletionSource<(LiveClient?, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var losses = System.Threading.Channels.Channel.CreateUnbounded<(string[] Requests, string Why)>();
        using var stop = new CancellationTokenSource();
        var link = new LiveLink(_ =>
        {
            attempts++;
            asked.TrySetResult();
            return failed.Task;
        }, _ => Assert.Fail("Nobody answers."), (requests, why) => losses.Writer.TryWrite(([.. requests], why)));
        var running = link.RunAsync(stop.Token);
        var (project, other) = (Project(home), Path.Combine(home.Path, "B.csproj"));
        link.Send(Submit("1", project));
        await asked.Task;
        for (var i = 2; i <= 10; i++)
        {
            link.Send(new LiveRequest.Cancel(project));
            link.Send(Submit(i.ToString(CultureInfo.InvariantCulture), project, "text " + i));
        }

        link.Send(Submit("other", other));
        failed.SetResult((null, "no service"));
        var (requests, why) = await losses.Reader.ReadAsync(Ct);
        CollectionAssert.AreEquivalent(new[] { "10", "other" }, requests);
        Assert.AreEqual("no service", why);

        // Nothing of it is tried again. The next change is.
        link.Send(new LiveRequest.Cancel(project));
        link.Send(Submit("11", project));
        CollectionAssert.AreEqual(new[] { "11" }, (await losses.Reader.ReadAsync(Ct)).Requests);
        Assert.AreEqual(2, attempts);
        await stop.CancelAsync();
        await running;
        Assert.IsFalse(losses.Reader.TryRead(out _));
    }

    /// <summary>A request that comes while the connection ends was not sent over it: it is not lost, and the next service answers it.</summary>
    // issue 477
    [TestMethod]
    public async Task ALossNamesOnlyWhatWasSent()
    {
        using var home = new TempDirectory();
        using var later = new TempDirectory();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        await using var second = new Service(later.Path);
        var heard = System.Threading.Channels.Channel.CreateUnbounded<LiveEvent>();
        var connections = 0;
        List<string> losses = [];
        LiveLink link = null!;
        link = new LiveLink(token => connections++ == 0 ? LiveClient.ConnectAsync(endpoint, null, TimeSpan.FromMinutes(1), token) : LiveClient.ConnectAsync(second.Endpoint, null, TimeSpan.FromMinutes(1), token), said => heard.Writer.TryWrite(said), (requests, _) =>
        {
            losses.AddRange(requests);
            link.Send(Submit("2", Project(later)));
        });

        // A service that greets, takes the first request and ends without an answer.
        using var stop = new CancellationTokenSource();
        Task running;
        await using (var first = new NamedPipeServerStream(endpoint.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            running = link.RunAsync(stop.Token);
            link.Send(Submit("1", Path.Combine(home.Path, "B.csproj")));
            await first.WaitForConnectionAsync(Ct);
            Assert.IsInstanceOfType<LiveRequest.Hello>(await LiveFrames.ReadAsync<LiveRequest>(first, Ct));
            await LiveFrames.WriteAsync<LiveEvent>(first, new LiveEvent.Hello("hello", LiveFrames.Version, VerifyPipeline.ToolVersion), Ct);
            Assert.AreEqual("1", Assert.IsInstanceOfType<LiveRequest.Submit>(await LiveFrames.ReadAsync<LiveRequest>(first, Ct)).Id);
        }

        var said = await heard.Reader.ReadAsync(Ct);
        Assert.AreEqual(("2", LiveOutcome.Judged), (said.Id, said.Outcome));
        CollectionAssert.AreEqual(new[] { "1" }, losses);
        await stop.CancelAsync();
        await running;
    }

    // issue 477
    [TestMethod]
    public async Task AnUnforeseenExceptionWhileAnAnswerIsShownEndsTheLinkAndIsNoLoss()
    {
        using var home = new TempDirectory();
        await using var service = new Service(home.Path);
        List<string> losses = [];
        var link = new LiveLink(async _ => (await service.ConnectAsync(), null), _ => throw new IOException("unforeseen"), (requests, _) => losses.AddRange(requests));
        var running = link.RunAsync(Ct);
        link.Send(Submit("1", Project(home)));
        Assert.AreEqual("unforeseen", (await Assert.ThrowsExactlyAsync<IOException>(() => running)).Message);
        Assert.IsEmpty(losses);
    }

    [TestMethod]
    public async Task ACancelledCallerGetsNoConnection()
    {
        using var home = new TempDirectory();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        await Assert.ThrowsAsync<OperationCanceledException>(() => LiveClient.ConnectAsync(endpoint, () => null, TimeSpan.FromMinutes(1), new CancellationToken(true)));
        Assert.AreEqual("it does not start", (await LiveClient.ConnectAsync(endpoint, () => "it does not start", TimeSpan.FromMinutes(1), Ct)).Problem);
    }
}
