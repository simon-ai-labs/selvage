using System.Threading.Channels;
using Selvage.Cli.Live;

namespace Selvage.Cli.Lsp;

/// <summary>Where the editor's side sends its requests.</summary>
public interface ILiveLink
{
    /// <summary>Sends a request. It never blocks and never throws; what becomes of it is told by the events, or by the loss of the connection.</summary>
    void Send(LiveRequest request);
}

/// <summary>
/// The connection of an editor to the service. The service is started with the first request and not before, and again after it has ended. Of each project only the newest request waits:
/// one connection is made for all that wait, and if it cannot be made, all of them are lost and none is sent later.
/// </summary>
/// <param name="connect">Connects, and starts the service if it does not run.</param>
/// <param name="heard">Gets every answer. An exception of it ends <see cref="RunAsync"/>.</param>
/// <param name="lost">Hears which requests have no answer any more, and why.</param>
public sealed class LiveLink(Func<CancellationToken, Task<(LiveClient? Client, string? Problem)>> connect, Action<LiveEvent> heard, Action<IReadOnlyCollection<string>, string> lost) : ILiveLink
{
    private readonly Lock _lock = new();
    private readonly OrderedDictionary<string, LiveRequest> _waiting = new(LiveProject.Paths);

    /// <summary>Says that something waits. How much it is stands in the list.</summary>
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    /// <summary>The requests that were sent over the connection and have no end yet; null without a connection.</summary>
    private HashSet<string>? _sent;

    public void Send(LiveRequest request)
    {
        lock (_lock)
        {
            _waiting[ProjectOf(request)] = request;
        }

        _signal.Writer.TryWrite(true);
    }

    /// <summary>What is not about a project waits under no name.</summary>
    private static string ProjectOf(LiveRequest request) => request switch
    {
        LiveRequest.Submit submit => submit.Project,
        LiveRequest.Cancel cancel => cancel.Project,
        LiveRequest.Hello or LiveRequest.Status or LiveRequest.Shutdown => "",
    };

    public async Task RunAsync(CancellationToken ct)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
        LiveClient? client = null;
        var listening = Task.CompletedTask;
        try
        {
            await foreach (var _ in _signal.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                while (SomethingWaits(out var connected))
                {
                    if (!connected && client is not null)
                    {
                        // The listener has told the loss. What waits was not sent over that connection and goes over the next one.
                        await listening.ConfigureAwait(false);
                        await client.DisposeAsync().ConfigureAwait(false);
                        client = null;
                    }

                    if (client is null)
                    {
                        (client, var problem) = await connect(ct).ConfigureAwait(false);
                        if (client is null)
                        {
                            lost(GiveUp(), problem ?? "The service cannot be reached.");
                            continue;
                        }

                        lock (_lock)
                        {
                            _sent = [];
                        }

                        listening = ListenAsync(client, end.Token);
                        EndWith(listening);
                    }

                    while (Next() is { } request)
                    {
                        try
                        {
                            await client.SendAsync(request, ct).ConfigureAwait(false);
                        }
                        catch (IOException)
                        {
                            // The listener notices the same and says so.
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The editor leaves.
        }
        finally
        {
            await end.CancelAsync().ConfigureAwait(false);
            try
            {
                await listening.ConfigureAwait(false);
            }
            finally
            {
                if (client is not null)
                {
                    await client.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>An exception nobody foresaw ends <see cref="RunAsync"/> as well, also while it waits for the next request.</summary>
    private void EndWith(Task listening)
        => _ = listening.ContinueWith(t => _signal.Writer.TryComplete(t.Exception!.InnerException), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <param name="connected">Whether there is a connection that has not ended.</param>
    private bool SomethingWaits(out bool connected)
    {
        lock (_lock)
        {
            connected = _sent is not null;
            if (!connected)
            {
                // Nothing runs that could be cancelled, and nobody starts a service for that.
                foreach (var project in _waiting.Where(w => w.Value is LiveRequest.Cancel).Select(w => w.Key).ToList())
                {
                    _waiting.Remove(project);
                }
            }

            return _waiting.Count > 0;
        }
    }

    /// <summary>Takes the next request out of the list, as one that the connection has to answer; null if nothing waits or the connection has ended meanwhile.</summary>
    private LiveRequest? Next()
    {
        lock (_lock)
        {
            if (_sent is null || _waiting.Count == 0)
            {
                return null;
            }

            var request = _waiting.GetAt(0).Value;
            _waiting.RemoveAt(0);
            if (request is LiveRequest.Submit submit)
            {
                _sent.Add(submit.Id);
            }

            return request;
        }
    }

    /// <summary>The names of the requests that wait. None of them waits any more.</summary>
    private List<string> GiveUp()
    {
        lock (_lock)
        {
            List<string> names = [.. _waiting.Values.OfType<LiveRequest.Submit>().Select(r => r.Id)];
            _waiting.Clear();
            return names;
        }
    }

    /// <summary>The names of the requests that were sent and have no end. From now on there is no connection.</summary>
    private HashSet<string> Disconnected()
    {
        lock (_lock)
        {
            var open = _sent!;
            _sent = null;
            return open;
        }
    }

    private async Task ListenAsync(LiveClient client, CancellationToken ct)
    {
        while (true)
        {
            LiveEvent? said;
            var why = "The service has ended. The next change starts it again.";
            try
            {
                said = await client.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ProtocolException)
            {
                (said, why) = (null, e.Message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The editor leaves.
                return;
            }

            if (said is null)
            {
                lost(Disconnected(), why);
                return;
            }

            if (said is LiveEvent.Done or LiveEvent.Error)
            {
                lock (_lock)
                {
                    _sent!.Remove(said.Id);
                }
            }

            heard(said);
        }
    }
}
