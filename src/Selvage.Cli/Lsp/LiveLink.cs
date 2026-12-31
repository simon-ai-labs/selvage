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
/// The connection of an editor to the service. The service is started with the first request and not before, and again after it has ended.
/// </summary>
/// <param name="connect">Connects, and starts the service if it does not run.</param>
/// <param name="heard">Gets every answer.</param>
/// <param name="lost">Hears that requests that were sent have no answer any more, and why.</param>
public sealed class LiveLink(Func<CancellationToken, Task<(LiveClient? Client, string? Problem)>> connect, Action<LiveEvent> heard, Action<string> lost) : ILiveLink
{
    private readonly Channel<LiveRequest> _requests = Channel.CreateUnbounded<LiveRequest>(new UnboundedChannelOptions { SingleReader = true });

    public void Send(LiveRequest request) => _requests.Writer.TryWrite(request);

    public async Task RunAsync(CancellationToken ct)
    {
        LiveClient? client = null;
        var listening = Task.CompletedTask;
        try
        {
            await foreach (var request in _requests.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (client is not null && listening.IsCompleted)
                {
                    await client.DisposeAsync().ConfigureAwait(false);
                    client = null;
                }

                if (client is null)
                {
                    if (request.Type == LiveRequest.Cancel)
                    {
                        // Nothing runs that could be cancelled, and nobody starts a service for that.
                        continue;
                    }

                    (client, var problem) = await connect(ct).ConfigureAwait(false);
                    if (client is null)
                    {
                        lost(problem ?? "The service cannot be reached.");
                        continue;
                    }

                    listening = ListenAsync(client, ct);
                }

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
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The editor leaves.
        }
        finally
        {
            await listening.ConfigureAwait(false);
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ListenAsync(LiveClient client, CancellationToken ct)
    {
        try
        {
            while (await client.ReceiveAsync(ct).ConfigureAwait(false) is { } said)
            {
                heard(said);
            }

            lost("The service has ended. The next change starts it again.");
        }
        catch (Exception e) when (e is IOException or ProtocolException)
        {
            lost(e.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The editor leaves.
        }
    }
}
