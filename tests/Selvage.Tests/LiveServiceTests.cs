using System.IO.Pipes;
using Selvage.Cli.Live;

namespace Selvage.Tests;

/// <summary>The local service over its real pipe, with a verification that the test controls (issue 375).</summary>
[TestClass]
public sealed class LiveServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    private CancellationToken Ct => TestContext.CancellationTokenSource.Token;

    private sealed class Service : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        public Service(string home, Func<LiveJob, Action<LiveEvent>, CancellationToken, Task<LiveEnd>>? verify = null, Func<CancellationToken, Task>? pause = null)
        {
            var (endpoint, problem) = LiveEndpoint.In(home, "test");
            Assert.IsNull(problem);
            Endpoint = endpoint!;
            Server = new LiveServer(Endpoint, verify ?? ((_, _, _) => Task.FromResult(new LiveEnd(LiveOutcome.Judged, null, 1))), s => s with { FreshProofs = 7 }, pause ?? (token => Task.Delay(Timeout.Infinite, token)));
            Running = Server.RunAsync(_stop.Token);
        }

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

    private static LiveRequest Submit(string id, string project, string text = "x", bool trusted = true)
        => new() { Type = LiveRequest.Submit, Id = id, Project = project, Trusted = trusted, Buffers = new Dictionary<string, string> { [Path.ChangeExtension(project, ".cs")] = text } };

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
        Assert.AreEqual((LiveEvent.Done, "1", LiveOutcome.Judged, 1), (done.Type, done.Id, done.Outcome!.Value, done.Prepared!.Value));

        var status = (await AskAsync(client, new LiveRequest { Type = LiveRequest.Status, Id = "s" })).Status!;
        Assert.AreEqual((Environment.ProcessId, 1, 1L, 1L, 7L), (status.Process, status.Clients, status.Started, status.Judged, status.FreshProofs));

        Assert.AreEqual(LiveEvent.Done, (await AskAsync(client, new LiveRequest { Type = LiveRequest.Shutdown, Id = "e" })).Type);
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
            say(new LiveEvent { Type = LiveEvent.Verdict, Id = "1", Text = text });
            return Task.FromResult(new LiveEnd(LiveOutcome.Judged, null, 1));
        });
        await using var client = await service.ConnectAsync();
        await client.SendAsync(Submit("1", Project(home)), Ct);
        await client.SendAsync(new LiveRequest { Type = LiveRequest.Shutdown, Id = "e" }, Ct);
        List<LiveEvent> heard = [];
        while (await client.ReceiveAsync(Ct) is { } said)
        {
            heard.Add(said);
        }

        Assert.AreEqual((LiveEvent.Done, "e"), (heard[^1].Type, heard[^1].Id));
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
            await client.SendAsync(new LiveRequest { Type = LiveRequest.Shutdown, Id = "e" }, Ct);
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
        await client.SendAsync(new LiveRequest { Type = LiveRequest.Status, Id = "s" }, Ct);
        Assert.AreEqual(1, (await client.ReceiveAsync(Ct))!.Status!.Running);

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
            new() { Type = LiveRequest.Submit, Id = "1" }, Submit("2", "app/A.csproj"), Submit("3", Path.ChangeExtension(project, ".sln")), Submit("4", Path.Combine(home.Path, "x") + "/../A.csproj"),
            Submit("5", project) with { Buffers = new Dictionary<string, string> { ["A.cs"] = "" } }, new() { Type = "run", Id = "6" },
        ];
        foreach (var request in wrong)
        {
            var answer = await AskAsync(client, request);
            Assert.AreEqual((LiveEvent.Error, request.Id), (answer.Type, answer.Id));
        }

        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("7", project) with { Buffers = null })).Outcome);
        await client.SendAsync(new LiveRequest { Type = LiveRequest.Cancel, Id = "none" }, Ct);
        await client.SendAsync(new LiveRequest { Type = LiveRequest.Cancel, Id = "", Project = project }, Ct);
        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("8", project))).Outcome);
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

        LiveRequest hello = new() { Type = LiveRequest.Hello, Id = "h", Version = LiveFrames.Version, Selvage = VerifyPipeline.ToolVersion };
        foreach (var refused in new[] { hello with { Version = 2 }, hello with { Version = null }, hello with { Selvage = "0" }, Submit("1", Project(home)) })
        {
            var answer = await StrangerAsync(s => LiveFrames.WriteAsync(s, refused, Ct));
            Assert.AreEqual((LiveEvent.Error, LiveFrames.Version, VerifyPipeline.ToolVersion), (answer!.Type, answer.Version!.Value, answer.Selvage));
        }

        foreach (var bytes in new[] { BitConverter.GetBytes(LiveFrames.MaxBytes + 1), BitConverter.GetBytes(-1), BitConverter.GetBytes(0), [2, 0, 0, 0, (byte)'[', (byte)']'], [2, 0, 0, 0, (byte)'{', (byte)'}'], [4, 0, 0, 0, (byte)'n', (byte)'u', (byte)'l', (byte)'l'] })
        {
            Assert.AreEqual(LiveEvent.Error, (await StrangerAsync(s => s.WriteAsync(bytes, Ct).AsTask()))!.Type);
        }

        Assert.AreEqual(LiveOutcome.Judged, (await AskAsync(client, Submit("1", Project(home)))).Outcome);
    }

    [TestMethod]
    public async Task AFrameThatEndsTooEarlyIsNoMessage()
    {
        using var whole = new MemoryStream();
        await LiveFrames.WriteAsync(whole, new LiveRequest { Type = "t", Id = "ä" }, Ct);
        whole.Position = 0;
        Assert.AreEqual("ä", (await LiveFrames.ReadAsync<LiveRequest>(whole, Ct))!.Id);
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

    [TestMethod]
    public async Task ACancelledCallerGetsNoConnection()
    {
        using var home = new TempDirectory();
        var endpoint = LiveEndpoint.In(home.Path, "test").Endpoint!;
        await Assert.ThrowsAsync<OperationCanceledException>(() => LiveClient.ConnectAsync(endpoint, () => null, TimeSpan.FromMinutes(1), new CancellationToken(true)));
        Assert.AreEqual("it does not start", (await LiveClient.ConnectAsync(endpoint, () => "it does not start", TimeSpan.FromMinutes(1), Ct)).Problem);
    }
}
