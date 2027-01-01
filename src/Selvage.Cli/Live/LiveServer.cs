using System.IO.Pipes;
using System.Threading.Channels;

namespace Selvage.Cli.Live;

/// <summary>Where the service of a user is found: a name that only this user and this version of Selvage have.</summary>
/// <param name="Pipe">The name of the pipe. On Linux and macOS it is the path of a socket in a directory that only the user can enter.</param>
/// <param name="Lock">The file the running service holds.</param>
/// <param name="Work">The directory of its generations.</param>
/// <param name="Crash">What an unforeseen exception leaves.</param>
public sealed record LiveEndpoint(string Pipe, string Lock, string Work, string Crash)
{
    /// <summary>The longest path of a socket that every supported system takes (sun_path of macOS, with its closing zero).</summary>
    public const int MaxSocketPath = 103;

    public static (LiveEndpoint? Endpoint, string? Problem) In(string home, string version)
    {
        var directory = Path.Combine(Path.GetFullPath(home), "live");
        var name = Hashing.Sha256Hex($"{Path.GetFullPath(home)}\n{version}\n{LiveFrames.Version}")[..12];
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                const UnixFileMode Own = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Directory.CreateDirectory(directory, Own);

                // Fails for a directory of somebody else, and then nothing is put into it.
                File.SetUnixFileMode(directory, Own);
            }
            else
            {
                Directory.CreateDirectory(directory);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }

        var pipe = OperatingSystem.IsWindows() ? "selvage-live-" + name : Path.Combine(directory, name + ".sock");
        return !OperatingSystem.IsWindows() && Encoding.UTF8.GetByteCount(pipe) > MaxSocketPath
            ? (null, $"The path '{pipe}' is too long for a socket. Set {EnvironmentVariables.SelvageHome} to a shorter directory.")
            : (new LiveEndpoint(pipe, Path.Combine(directory, name + ".lock"), Path.Combine(directory, name + ".work"), Path.Combine(directory, name + ".crash.txt")), null);
    }
}

/// <summary>
/// The local service that verifies edits (ADR-49). It speaks only to processes of the same user, through a pipe and never through a network port, and ends itself when
/// nobody has needed it for a while.
/// </summary>
/// <param name="endpoint">Where it listens.</param>
/// <param name="verify">Verifies one snapshot.</param>
/// <param name="status">Fills in what the verifier counts.</param>
/// <param name="pause">Ends when nobody has asked for anything for so long that the service is no longer worth its memory.</param>
public sealed class LiveServer(LiveEndpoint endpoint, Func<LiveJob, Action<LiveEvent>, CancellationToken, Task<LiveEnd>> verify, Func<LiveStatus, LiveStatus> status, Func<CancellationToken, Task> pause)
{
    /// <summary>How many snapshots may wait.</summary>
    public const int Capacity = 64;

    /// <summary>How many projects are verified at the same time. Each of them uses half of the workers of a build.</summary>
    public const int Workers = 2;

    private readonly ConcurrentDictionary<Client, byte> _clients = new();
    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _activity;

    private sealed class Client(NamedPipeServerStream pipe)
    {
        public NamedPipeServerStream Pipe { get; } = pipe;

        /// <summary>What still has to be sent. A verdict never waits for a slow client, and one that does not read is dropped with its connection.</summary>
        public Channel<LiveEvent> Outbox { get; } = Channel.CreateBounded<LiveEvent>(new BoundedChannelOptions(1024) { SingleReader = true });
        public CancellationTokenSource Gone { get; } = new();

        /// <summary>The answer to a client that asked the service to end. The end comes after it, because it stops everything that is still being sent.</summary>
        public LiveEvent? Farewell { get; set; }

        public void Tell(LiveEvent said)
        {
            if (!Outbox.Writer.TryWrite(said))
            {
                Gone.Cancel();
            }
        }
    }

    /// <summary>Whether another service of this version already runs is known from its lock, which ends with the process however it ends.</summary>
    /// <returns>False if another one runs. Then this one has done nothing.</returns>
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        try
        {
            return await ServeAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            // Whoever still listens takes the end of the connection for the end of the service (live stop), so it comes after the jobs, the working directory and the lock.
            // Who has asked for the end goes last: with the last connection .NET deletes the socket, and the service started next has to find its own.
            foreach (var client in _clients.Keys.OrderBy(c => c.Farewell is not null))
            {
                await CloseAsync(client).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> ServeAsync(CancellationToken ct)
    {
        FileStream held;
        try
        {
            held = new FileStream(endpoint.Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        await using (held.ConfigureAwait(false))
        {
            // What a service that was killed left. Nobody else uses it, because this process holds the lock.
            if (Directory.Exists(endpoint.Work))
            {
                LiveVerifier.Remove(endpoint.Work);
            }

            Directory.CreateDirectory(endpoint.Work);
            if (!OperatingSystem.IsWindows())
            {
                File.Delete(endpoint.Pipe);
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var scheduler = new LiveScheduler(verify, Workers, Capacity);
            await using (scheduler.ConfigureAwait(false))
            {
                var listening = ListenAsync(scheduler, stop.Token);
                var ended = await Task.WhenAny(listening, _stop.Task, scheduler.Fault, IdleAsync(scheduler, stop.Token)).ConfigureAwait(false);
                await stop.CancelAsync().ConfigureAwait(false);
                await listening.ConfigureAwait(false);
                await ended.ConfigureAwait(false);
            }

            LiveVerifier.Remove(endpoint.Work, attempts: 20);
            return true;
        }
    }

    private async Task IdleAsync(LiveScheduler scheduler, CancellationToken ct)
    {
        long before;
        do
        {
            before = Interlocked.Read(ref _activity);
            try
            {
                await pause(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }
        while (!scheduler.Idle || before != Interlocked.Read(ref _activity));
    }

    private async Task ListenAsync(LiveScheduler scheduler, CancellationToken ct)
    {
        NamedPipeServerStream Open() => new(endpoint.Pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        List<Task> talks = [];
        var pipe = Open();
        while (!ct.IsCancellationRequested)
        {
            var heard = true;
            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Somebody else's process, or one that left at once. It has heard nothing.
                heard = false;
            }

            // The next place is open before this one can close. With the last one .NET deletes the socket, and whoever asks in that moment would be told that the service does not run.
            var connected = pipe;
            pipe = Open();
            if (!heard)
            {
                await connected.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            talks.RemoveAll(t => t.IsCompletedSuccessfully);
            var talk = TalkAsync(scheduler, new Client(connected), ct);
            talks.Add(talk);
            Watch(talk);
        }

        await pipe.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(talks).ConfigureAwait(false);
    }

    /// <summary>An exception that nobody foresaw ends the service (ADR-49), and not only when somebody waits for the work.</summary>
    private void Watch(Task work) => _ = work.ContinueWith(t => _stop.TrySetException(t.Exception!.InnerExceptions), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    private async Task TalkAsync(LiveScheduler scheduler, Client client, CancellationToken stop)
    {
        _clients[client] = 0;
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, client.Gone.Token);
        var sending = SendAsync(client, both.Token);
        Watch(sending);
        try
        {
            var greeted = false;
            while (await LiveFrames.ReadAsync<LiveRequest>(client.Pipe, both.Token).ConfigureAwait(false) is { } request)
            {
                Interlocked.Increment(ref _activity);
                if (!greeted)
                {
                    greeted = request.Type == LiveRequest.Hello && request.Version == LiveFrames.Version && request.Selvage == VerifyPipeline.ToolVersion;
                    client.Tell(greeted ? new LiveEvent { Type = LiveEvent.Hello, Id = request.Id, Version = LiveFrames.Version, Selvage = VerifyPipeline.ToolVersion }
                        : new LiveEvent
                        {
                            Type = LiveEvent.Error, Id = request.Id, Version = LiveFrames.Version, Selvage = VerifyPipeline.ToolVersion,
                            Text = $"This service speaks version {LiveFrames.Version} of the protocol and is part of Selvage {VerifyPipeline.ToolVersion}."
                        });
                    if (!greeted)
                    {
                        break;
                    }
                }
                else if (Answer(scheduler, client, request) is { } wrong)
                {
                    client.Tell(new LiveEvent { Type = LiveEvent.Error, Id = request.Id, Text = wrong });
                }
            }
        }
        catch (ProtocolException e)
        {
            client.Tell(new LiveEvent { Type = LiveEvent.Error, Id = "", Text = e.Message });
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // The client has gone, or the service ends.
        }
        finally
        {
            // Work that only this client waited for ends with it.
            scheduler.Cancel(client);
            client.Outbox.Writer.TryComplete();
            await sending.ConfigureAwait(false);
            if (client.Farewell is not null)
            {
                // It has left without waiting for the answer.
                _stop.TrySetResult();
            }

            // At the end of the service the connection stays open until everything else has ended (RunAsync).
            if (!stop.IsCancellationRequested)
            {
                await CloseAsync(client).ConfigureAwait(false);
            }
        }
    }

    private async Task CloseAsync(Client client)
    {
        _clients.TryRemove(client, out _);
        await client.Pipe.DisposeAsync().ConfigureAwait(false);
        client.Gone.Dispose();
    }

    private async Task SendAsync(Client client, CancellationToken ct)
    {
        try
        {
            await foreach (var said in client.Outbox.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await LiveFrames.WriteAsync(client.Pipe, said, ct).ConfigureAwait(false);
                if (said == client.Farewell)
                {
                    _stop.TrySetResult();
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // Nobody listens any more.
        }
    }

    /// <summary>Does what is asked. Null, or what is wrong with the request.</summary>
    private string? Answer(LiveScheduler scheduler, Client client, LiveRequest request)
    {
        switch (request.Type)
        {
            case LiveRequest.Submit:
                if (request.Project is not { } project || !IsPath(project, ".csproj") || (request.Buffers ?? new Dictionary<string, string>()).Any(b => !IsPath(b.Key, null) || b.Value is null))
                {
                    return "A request names its project and its documents by full paths without '..', and gives the text of each document.";
                }

                var job = LiveJob.For(project, request.Buffers ?? new Dictionary<string, string>(), request.Trusted == true);

                // Asked here as well, so that a project that is switched off never takes a place in the queue, and what still ran for it stops.
                if (LiveVerifier.Admit(project, job.Trusted) is { } refused)
                {
                    scheduler.Cancel(client, project: project);
                    client.Tell(new LiveEvent { Type = LiveEvent.Done, Id = request.Id, Outcome = refused.Outcome, Text = refused.Text });
                    return null;
                }

                scheduler.Submit(client, request.Id, job, client.Tell);
                return null;
            case LiveRequest.Cancel:
                scheduler.Cancel(client, project: request.Project, id: request.Project is null ? request.Id : null);
                return null;
            case LiveRequest.Status:
                var (waiting, running) = scheduler.Load;
                client.Tell(new LiveEvent
                {
                    Type = LiveEvent.Done, Id = request.Id,
                    Status = status(new LiveStatus
                    {
                        Process = Environment.ProcessId, Clients = _clients.Count, Waiting = waiting, Running = running, Started = scheduler.Started, Judged = scheduler.Judged,
                        Cancelled = scheduler.Cancelled, Superseded = scheduler.Superseded, MemoryBytes = Environment.WorkingSet,
                        Projects = 0, FreshProofs = 0, KeptProofs = 0, StoredProofs = 0, LeanStarts = 0, ProbeStarts = 0, ParsedFiles = 0,
                    }),
                });
                return null;
            case LiveRequest.Shutdown:
                client.Farewell = new LiveEvent { Type = LiveEvent.Done, Id = request.Id };
                client.Tell(client.Farewell);
                return null;
            default:
                return $"Unknown request '{request.Type}'.";
        }
    }

    private static bool IsPath(string path, string? extension)
        => Path.IsPathFullyQualified(path) && !path.Contains('\0', StringComparison.Ordinal) && !path.Split('/', '\\').Contains("..")
            && (extension is null || path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
