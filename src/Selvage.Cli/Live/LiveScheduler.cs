namespace Selvage.Cli.Live;

/// <summary>One snapshot of one project to verify.</summary>
/// <param name="Project">The full path of the project file.</param>
/// <param name="Snapshot">The digest of everything the client sent. Two clients with the same one share the work.</param>
/// <param name="Buffers">The text of the open documents.</param>
/// <param name="Trusted">Whether the code may run.</param>
public sealed record LiveJob(string Project, string Snapshot, IReadOnlyDictionary<string, string> Buffers, bool Trusted)
{
    public static LiveJob For(string project, IReadOnlyDictionary<string, string> buffers, bool trusted)
    {
        // The digests stand between the names, so no text can pass for another list of files.
        var parts = buffers.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => Hashing.Sha256Hex(b.Key) + Hashing.Sha256Hex(b.Value));
        return new LiveJob(project, Hashing.Sha256Hex($"{trusted}\n{string.Concat(parts)}"), buffers, trusted);
    }
}

/// <summary>How the work on a snapshot ended.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Text">Why, for the user.</param>
/// <param name="Prepared">How many proofs the next build finds.</param>
/// <param name="Code">The diagnostic that the text belongs to, if it is not about the verification itself.</param>
public sealed record LiveEnd(LiveOutcome Outcome, string? Text = null, int? Prepared = null, string? Code = null)
{
    public LiveEvent.Done For(string id) => new(id, Outcome, Code, Text, Prepared);
}

/// <summary>
/// Decides which snapshot is verified when, and who hears of it. Of one client and one project only the newest snapshot counts: an older one ends as superseded, and its
/// work stops as soon as no other client waits for it. A project is worked on once at a time. Every request ends exactly once.
/// </summary>
/// <param name="work">Verifies a snapshot. It gets a way to publish what is known meanwhile, as an answer for the name of whoever waits, and gives the end.</param>
/// <param name="workers">How many projects are worked on at the same time.</param>
/// <param name="capacity">How many snapshots may wait.</param>
public sealed class LiveScheduler(Func<LiveJob, Action<Func<string, LiveEvent>>, CancellationToken, Task<LiveEnd>> work, int workers, int capacity) : IAsyncDisposable
{
    private sealed record Waiter(object Client, string Id, Action<LiveEvent> Tell);

    private sealed class Item(LiveJob job)
    {
        public LiveJob Job { get; } = job;
        public List<Waiter> Waiters { get; } = [];
        public List<Func<string, LiveEvent>> Said { get; } = [];
        public CancellationTokenSource Stop { get; } = new();
        public Task? Running { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly List<Item> _items = [];
    private readonly TaskCompletionSource _fault = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closed;

    public long Started { get; private set; }
    public long Judged { get; private set; }
    public long Cancelled { get; private set; }
    public long Superseded { get; private set; }

    public (int Waiting, int Running) Load
    {
        get
        {
            lock (_lock)
            {
                return (_items.Count(i => i.Running is null), _items.Count(i => i.Running is not null));
            }
        }
    }

    /// <summary>Whether nothing waits and nothing runs.</summary>
    public bool Idle => Load is (0, 0);

    /// <summary>Takes a snapshot. What is said about it goes to <paramref name="tell"/>, which must not block and must not call back into the scheduler.</summary>
    public void Submit(object client, string id, LiveJob job, Action<LiveEvent> tell)
    {
        lock (_lock)
        {
            var same = _items.Find(i => i.Job.Project == job.Project && i.Job.Snapshot == job.Snapshot && !i.Stop.IsCancellationRequested);
            Leave(w => w.Client == client, i => i.Job.Project == job.Project && i != same, LiveOutcome.Superseded);
            if (_closed || (same is null && _items.Count(i => i.Running is null) >= capacity))
            {
                tell(new LiveEnd(LiveOutcome.Busy, "The service has too much to do. It verifies the next change.").For(id));
                return;
            }

            if (same is null)
            {
                _items.Add(same = new Item(job));
            }

            // Who asks twice for the same text hears it with the newer name.
            foreach (var before in same.Waiters.Where(w => w.Client == client).ToList())
            {
                End(same, before, new LiveEnd(LiveOutcome.Superseded));
            }

            same.Waiters.Add(new Waiter(client, id, tell));
            foreach (var said in same.Said)
            {
                tell(said(id));
            }

            Fill();
        }
    }

    /// <summary>Ends the requests of a client: one, those of a project, or all of them because it has gone. Work that another client waits for goes on.</summary>
    public void Cancel(object client, string? id = null, string? project = null)
    {
        lock (_lock)
        {
            Leave(w => w.Client == client && (id is null || w.Id == id), i => project is null || i.Job.Project == project, LiveOutcome.Cancelled);
            Fill();
        }
    }

    private void Leave(Func<Waiter, bool> who, Func<Item, bool> where, LiveOutcome outcome)
    {
        foreach (var item in _items.Where(where).ToList())
        {
            foreach (var waiter in item.Waiters.Where(who).ToList())
            {
                End(item, waiter, new LiveEnd(outcome));
            }

            if (item.Waiters.Count > 0 || item.Stop.IsCancellationRequested)
            {
                continue;
            }

            // The item of a running one stays until its processes are gone: the next snapshot of the project uses the same compiler.
            item.Stop.Cancel();
            if (item.Running is null)
            {
                _items.Remove(item);
                item.Stop.Dispose();
            }
        }
    }

    private void End(Item item, Waiter waiter, LiveEnd end)
    {
        item.Waiters.Remove(waiter);
        Judged += end.Outcome == LiveOutcome.Judged ? 1 : 0;
        Cancelled += end.Outcome == LiveOutcome.Cancelled ? 1 : 0;
        Superseded += end.Outcome == LiveOutcome.Superseded ? 1 : 0;
        waiter.Tell(end.For(waiter.Id));
    }

    private void Fill()
    {
        while (!_closed && _items.Count(i => i.Running is not null) < workers
            && _items.Find(i => i.Running is null && !_items.Exists(r => r.Running is not null && r.Job.Project == i.Job.Project)) is { } next)
        {
            Started++;
            // Off this thread: it holds the lock, and the work publishes from the first moment.
            next.Running = Task.Run(() => RunAsync(next));
            _ = next.Running.ContinueWith(t => _fault.TrySetException(t.Exception!.InnerExceptions), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    private async Task RunAsync(Item item)
    {
        LiveEnd end;
        try
        {
            end = await work(item.Job, said => Say(item, said), item.Stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (item.Stop.IsCancellationRequested)
        {
            end = new LiveEnd(LiveOutcome.Cancelled);
        }

        lock (_lock)
        {
            foreach (var waiter in item.Waiters.ToList())
            {
                End(item, waiter, end);
            }

            _items.Remove(item);
            item.Stop.Dispose();
            Fill();
        }
    }

    private void Say(Item item, Func<string, LiveEvent> said)
    {
        lock (_lock)
        {
            // A verdict that nobody waits for any more is never heard, however close it came.
            if (item.Stop.IsCancellationRequested)
            {
                return;
            }

            item.Said.Add(said);
            foreach (var waiter in item.Waiters)
            {
                waiter.Tell(said(waiter.Id));
            }
        }
    }

    /// <summary>Faults with the exception of a job that failed in a way nobody foresaw. The service ends with it instead of saying anything about the snapshot.</summary>
    public Task Fault => _fault.Task;

    /// <summary>Takes nothing more, ends every request and waits until no process of a job is left.</summary>
    public async ValueTask DisposeAsync()
    {
        Task rest;
        lock (_lock)
        {
            _closed = true;
            Leave(_ => true, _ => true, LiveOutcome.Cancelled);
            rest = Task.WhenAll(_items.Select(i => i.Running).OfType<Task>());
        }

        await rest.ConfigureAwait(false);
    }
}
