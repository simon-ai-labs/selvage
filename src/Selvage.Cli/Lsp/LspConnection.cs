namespace Selvage.Cli.Lsp;

/// <summary>The messages of the Language Server Protocol 3.17 on two streams: a header with the length, then one JSON object.</summary>
public sealed class LspConnection(Stream input, Stream output) : IDisposable
{
    private const int MaxHeader = 4096;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly byte[] _one = new byte[1];

    /// <summary>The next message, or null if the editor has closed the stream or sends something that is none.</summary>
    public async Task<JsonObject?> ReadAsync(CancellationToken ct)
    {
        int? length = null;
        while (await LineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (line.Length > 0)
            {
                if (line.Split(':', 2) is [var name, var value] && name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    length = int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var given) ? given : null;
                }

                continue;
            }

            if (length is not (> 0 and <= Live.LiveFrames.MaxBytes))
            {
                return null;
            }

            var body = new byte[length.Value];
            if (await input.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false) != body.Length)
            {
                return null;
            }

            try
            {
                return JsonNode.Parse(body) as JsonObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return null;
    }

    private async Task<string?> LineAsync(CancellationToken ct)
    {
        var line = new StringBuilder();
        while (line.Length < MaxHeader && await input.ReadAsync(_one, ct).ConfigureAwait(false) == 1)
        {
            if (_one[0] == '\n')
            {
                return line.ToString().TrimEnd('\r');
            }

            line.Append((char)_one[0]);
        }

        return null;
    }

    public async Task WriteAsync(JsonObject message, CancellationToken ct)
    {
        message["jsonrpc"] = "2.0";
        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        var head = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _writing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await output.WriteAsync(head, ct).ConfigureAwait(false);
            await output.WriteAsync(body, ct).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }

    public void Dispose() => _writing.Dispose();
}
