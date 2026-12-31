using System.IO.Pipes;

namespace Selvage.Cli.Live;

/// <summary>
/// The connection of an editor or a command to the service. The first one that needs the service starts it. Several can do so together: only one of the started processes gets the lock,
/// the others end at once, and all clients reach that one.
/// </summary>
public sealed class LiveClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _writing = new(1, 1);

    private LiveClient(NamedPipeClientStream pipe) => _pipe = pipe;

    /// <param name="endpoint">Where the service listens.</param>
    /// <param name="start">Starts the service, or null if one that does not run is not wanted.</param>
    /// <param name="patience">How long a started service may take until it listens.</param>
    public static async Task<(LiveClient? Client, string? Problem)> ConnectAsync(LiveEndpoint endpoint, Func<string?>? start, TimeSpan patience, CancellationToken ct)
    {
        var (client, problem) = await TryAsync(endpoint, TimeSpan.Zero, ct).ConfigureAwait(false);
        if (client is not null || start is null)
        {
            return (client, problem);
        }

        return start() is { } failed ? (null, failed) : await TryAsync(endpoint, patience, ct).ConfigureAwait(false);
    }

    private static async Task<(LiveClient? Client, string? Problem)> TryAsync(LiveEndpoint endpoint, TimeSpan patience, CancellationToken ct)
    {
        // CurrentUserOnly: the other end has to belong to this user, or nothing is sent.
        var pipe = new NamedPipeClientStream(".", endpoint.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var client = new LiveClient(pipe);
        try
        {
            await pipe.ConnectAsync(patience, ct).ConfigureAwait(false);
            await client.SendAsync(new LiveRequest { Type = LiveRequest.Hello, Id = "hello", Version = LiveFrames.Version, Selvage = VerifyPipeline.ToolVersion }, ct).ConfigureAwait(false);
            var answer = await client.ReceiveAsync(ct).ConfigureAwait(false);
            if (answer is { Type: LiveEvent.Hello })
            {
                return (client, null);
            }

            await client.DisposeAsync().ConfigureAwait(false);
            return (null, answer?.Text ?? "The service closed the connection.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or ProtocolException)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            return (null, e is TimeoutException ? "The service for the verification of edits does not run." : e.Message);
        }
    }

    public async Task SendAsync(LiveRequest request, CancellationToken ct)
    {
        await _writing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await LiveFrames.WriteAsync(_pipe, request, ct).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <summary>The next answer, or null when the service has ended the connection.</summary>
    public Task<LiveEvent?> ReceiveAsync(CancellationToken ct) => LiveFrames.ReadAsync<LiveEvent>(_pipe, ct);

    public ValueTask DisposeAsync()
    {
        _writing.Dispose();
        return _pipe.DisposeAsync();
    }
}
