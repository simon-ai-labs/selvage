using Selvage.Cli.Live;

namespace Selvage.Tests;

/// <summary>Which snapshot is verified and who hears of it. Every step is let go by the test, so nothing here depends on time (issue 375).</summary>
[TestClass]
public sealed class LiveSchedulerTests
{
    /// <summary>The verification of a snapshot, as far as the test lets it go.</summary>
    private sealed class Work
    {
        public required LiveJob Job { get; init; }
        public required Action<Func<string, LiveEvent>> Publish { get; init; }
        public required CancellationToken Token { get; init; }
        public TaskCompletionSource<LiveEnd> End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Bench : IAsyncDisposable
    {
        private readonly System.Threading.Channels.Channel<Work> _begun = System.Threading.Channels.Channel.CreateUnbounded<Work>();

        public Bench(int workers = 1, int capacity = 8) => Scheduler = new LiveScheduler(async (job, publish, token) =>
        {
            var work = new Work { Job = job, Publish = publish, Token = token };
            await using var stopped = token.Register(() => work.End.TrySetCanceled(token));
            await _begun.Writer.WriteAsync(work, CancellationToken.None);
            return await work.End.Task;
        }, workers, capacity);

        public LiveScheduler Scheduler { get; }

        public ValueTask<Work> NextAsync() => _begun.Reader.ReadAsync();

        public bool NothingBegun => !_begun.Reader.TryPeek(out _);

        public ValueTask DisposeAsync() => Scheduler.DisposeAsync();
    }

    /// <summary>A client with everything it was told.</summary>
    private sealed class Client
    {
        private readonly List<(string Id, TaskCompletionSource<LiveEvent> End)> _asked = [];

        public List<LiveEvent> Heard { get; } = [];

        public Task<LiveEvent> Submit(Bench bench, string id, string text, string project = "/p/A.csproj")
        {
            var end = new TaskCompletionSource<LiveEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            _asked.Add((id, end));
            bench.Scheduler.Submit(this, id, LiveJob.For(project, new Dictionary<string, string> { ["/p/A.cs"] = text }, true), Tell);
            return end.Task;
        }

        private void Tell(LiveEvent said)
        {
            Heard.Add(said);
            if (said is LiveEvent.Done)
            {
                Assert.IsTrue(_asked.Single(a => a.Id == said.Id).End.TrySetResult(said), "A request ended twice.");
            }
        }
    }

    private static LiveEvent Verdict(string id) => new LiveEvent.Verdict(id, [], []);

    [TestMethod]
    public async Task ARequestHearsItsVerdictAndEndsOnce()
    {
        await using var bench = new Bench();
        var client = new Client();
        var end = client.Submit(bench, "1", "a");
        var work = await bench.NextAsync();
        Assert.AreEqual((0, 1), bench.Scheduler.Load);
        work.Publish(Verdict);
        work.End.SetResult(new LiveEnd(LiveOutcome.Judged, null, 3));

        Assert.AreEqual((LiveOutcome.Judged, 3), ((await end).Outcome, (await end).Prepared!.Value));
        CollectionAssert.AreEqual(new[] { typeof(LiveEvent.Verdict), typeof(LiveEvent.Done) }, client.Heard.Select(h => h.GetType()).ToArray());
        Assert.IsTrue(client.Heard.TrueForAll(h => h.Id == "1"));
    }

    [TestMethod]
    public async Task ANewerSnapshotStopsTheOlderOneAndItsVerdictIsNeverHeard()
    {
        await using var bench = new Bench();
        var client = new Client();
        var older = client.Submit(bench, "1", "a");
        var first = await bench.NextAsync();
        var newer = client.Submit(bench, "2", "b");

        Assert.AreEqual(LiveOutcome.Superseded, (await older).Outcome);
        Assert.IsTrue(first.Token.IsCancellationRequested);
        first.Publish(Verdict);
        var second = await bench.NextAsync();
        Assert.IsFalse(client.Heard.Exists(h => h is LiveEvent.Verdict), "The verdict about the older text was heard.");
        second.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        Assert.AreEqual(LiveOutcome.Judged, (await newer).Outcome);
        Assert.AreEqual((2L, 1L, 1L, 0L), (bench.Scheduler.Started, bench.Scheduler.Judged, bench.Scheduler.Superseded, bench.Scheduler.Cancelled));
    }

    [TestMethod]
    public async Task OfManyChangesOnlyTheLastOneIsVerifiedAfterTheRunningOne()
    {
        await using var bench = new Bench();
        var (busy, client) = (new Client(), new Client());
        _ = busy.Submit(bench, "0", "x", "/p/B.csproj");
        var running = await bench.NextAsync();
        var ends = Enumerable.Range(1, 20).Select(i => client.Submit(bench, i.ToString(CultureInfo.InvariantCulture), "text " + i)).ToList();

        Assert.AreEqual((1, 1), bench.Scheduler.Load);
        Assert.IsTrue(bench.NothingBegun);
        foreach (var end in ends.SkipLast(1))
        {
            Assert.AreEqual(LiveOutcome.Superseded, (await end).Outcome);
        }

        running.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        var last = await bench.NextAsync();
        Assert.AreEqual("text 20", last.Job.Buffers.Values.Single());
        last.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        await ends[^1];
        Assert.AreEqual(2, bench.Scheduler.Started);
    }

    [TestMethod]
    public async Task TwoClientsWithTheSameTextShareTheWorkAndOneCanLeave()
    {
        await using var bench = new Bench();
        var (one, two) = (new Client(), new Client());
        var first = one.Submit(bench, "1", "a");
        var work = await bench.NextAsync();
        work.Publish(Verdict);
        var second = two.Submit(bench, "9", "a");
        Assert.AreEqual("9", two.Heard.Single().Id, "What was said before is told to the later one as well.");

        bench.Scheduler.Cancel(one);
        Assert.AreEqual(LiveOutcome.Cancelled, (await first).Outcome);
        Assert.IsFalse(work.Token.IsCancellationRequested, "The other client still waits for it.");
        work.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        Assert.AreEqual(LiveOutcome.Judged, (await second).Outcome);
        Assert.AreEqual(1, bench.Scheduler.Started);
    }

    [TestMethod]
    public async Task ADifferentTextOfAnotherClientIsNotSuperseded()
    {
        await using var bench = new Bench();
        var (one, two) = (new Client(), new Client());
        var first = one.Submit(bench, "1", "a");
        var work = await bench.NextAsync();
        var second = two.Submit(bench, "1", "b");
        Assert.IsFalse(work.Token.IsCancellationRequested);
        Assert.AreEqual((1, 1), bench.Scheduler.Load, "A project is worked on once at a time.");
        work.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        (await bench.NextAsync()).End.SetResult(new LiveEnd(LiveOutcome.Incomplete, "why"));
        Assert.AreEqual((LiveOutcome.Judged, LiveOutcome.Incomplete), ((await first).Outcome, (await second).Outcome));
        Assert.AreEqual("why", Assert.IsInstanceOfType<LiveEvent.Done>(await second).Text);
    }

    [TestMethod]
    public async Task TwoProjectsRunBesideEachOtherWithinTheLimit()
    {
        await using var bench = new Bench(workers: 2);
        var client = new Client();
        var ends = new[] { "A", "B", "C" }.Select(p => client.Submit(bench, p, "x", $"/p/{p}.csproj")).ToList();
        var (first, second) = (await bench.NextAsync(), await bench.NextAsync());
        Assert.AreNotEqual(first.Job.Project, second.Job.Project);
        Assert.AreEqual((1, 2), bench.Scheduler.Load);
        first.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        (await bench.NextAsync()).End.SetResult(new LiveEnd(LiveOutcome.Judged));
        second.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        await Task.WhenAll(ends);
        Assert.IsTrue(client.Heard.TrueForAll(h => h.Outcome == LiveOutcome.Judged));
    }

    [TestMethod]
    public async Task AFullQueueRefusesAndTakesNothing()
    {
        await using var bench = new Bench(capacity: 1);
        var client = new Client();
        _ = client.Submit(bench, "1", "a", "/p/A.csproj");
        await bench.NextAsync();
        _ = client.Submit(bench, "2", "a", "/p/B.csproj");
        Assert.AreEqual(LiveOutcome.Busy, (await client.Submit(bench, "3", "a", "/p/C.csproj")).Outcome);
        Assert.AreEqual((1, 1), bench.Scheduler.Load);

        // A newer text of the waiting project takes the place of the older one, so there is room.
        _ = client.Submit(bench, "4", "b", "/p/B.csproj");
        Assert.IsFalse(client.Heard.Exists(h => h.Id == "4"));
    }

    [TestMethod]
    public async Task CancellingOneRequestOrOneProjectLeavesTheOthers()
    {
        await using var bench = new Bench(workers: 3);
        var client = new Client();
        var (a, b, c) = (client.Submit(bench, "a", "x", "/p/A.csproj"), client.Submit(bench, "b", "x", "/p/B.csproj"), client.Submit(bench, "c", "x", "/p/C.csproj"));
        var works = new[] { await bench.NextAsync(), await bench.NextAsync(), await bench.NextAsync() }.ToDictionary(w => w.Job.Project);
        bench.Scheduler.Cancel(client, id: "a");
        bench.Scheduler.Cancel(client, project: "/p/B.csproj");
        bench.Scheduler.Cancel(new object());
        Assert.AreEqual((LiveOutcome.Cancelled, LiveOutcome.Cancelled), ((await a).Outcome, (await b).Outcome));
        Assert.IsFalse(works["/p/C.csproj"].Token.IsCancellationRequested);
        works["/p/C.csproj"].End.SetResult(new LiveEnd(LiveOutcome.Judged));
        Assert.AreEqual(LiveOutcome.Judged, (await c).Outcome);
        Assert.AreEqual(2, bench.Scheduler.Cancelled);
    }

    [TestMethod]
    public async Task TheSameTextAgainIsHeardWithTheNewerName()
    {
        await using var bench = new Bench();
        var client = new Client();
        var older = client.Submit(bench, "1", "a");
        var work = await bench.NextAsync();
        var newer = client.Submit(bench, "2", "a");
        Assert.AreEqual(LiveOutcome.Superseded, (await older).Outcome);
        Assert.IsFalse(work.Token.IsCancellationRequested);
        work.End.SetResult(new LiveEnd(LiveOutcome.Judged));
        Assert.AreEqual("2", (await newer).Id);
    }

    [TestMethod]
    public async Task TheEndCancelsEverythingAndTakesNothingMore()
    {
        var bench = new Bench();
        var client = new Client();
        var (running, waiting) = (client.Submit(bench, "1", "a", "/p/A.csproj"), client.Submit(bench, "2", "a", "/p/B.csproj"));
        await bench.NextAsync();
        await bench.DisposeAsync();
        Assert.AreEqual((LiveOutcome.Cancelled, LiveOutcome.Cancelled), ((await running).Outcome, (await waiting).Outcome));
        Assert.IsTrue(bench.Scheduler.Idle);
        Assert.AreEqual(LiveOutcome.Busy, (await client.Submit(bench, "3", "a")).Outcome);
    }

    [TestMethod]
    public async Task AnUnforeseenExceptionIsNoVerdictAndEndsTheService()
    {
        var bench = new Bench();
        var client = new Client();
        _ = client.Submit(bench, "1", "a");
        (await bench.NextAsync()).End.SetException(new InvalidOperationException("a bug"));
        Assert.AreEqual("a bug", (await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => bench.Scheduler.Fault)).Message);
        Assert.IsEmpty(client.Heard);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await bench.DisposeAsync());
    }

    [TestMethod]
    public void TheDigestOfASnapshotDependsOnEveryPartOfIt()
    {
        static string Of(bool trusted, params (string Path, string Text)[] files) => LiveJob.For("/p/A.csproj", files.ToDictionary(f => f.Path, f => f.Text), trusted).Snapshot;
        var same = Of(true, ("a", "1"), ("b", "2"));
        Assert.AreEqual(same, Of(true, ("b", "2"), ("a", "1")));
        string[] others = [Of(false, ("a", "1"), ("b", "2")), Of(true, ("a", "2"), ("b", "1")), Of(true, ("a", "1")), Of(true, ("a", "1b2")), Of(true)];
        Assert.HasCount(6, others.Append(same).Distinct());
    }
}
