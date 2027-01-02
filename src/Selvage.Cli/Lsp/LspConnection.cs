namespace Selvage.Cli.Lsp;

/// <summary>The messages of the Language Server Protocol 3.17 on two streams: a header with the length, then one JSON object.</summary>
public sealed class LspConnection(Stream input, Stream output) : IDisposable
{
    private const int MaxHeader = 4096;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly byte[] _one = new byte[1];

    /// <summary>Why the input is no message, or null as long as it is one. Nobody knows then where the next message would begin.</summary>
    public string? Problem { get; private set; }

    /// <summary>The next message. Null if the editor has closed the stream between two messages, or if it sends something that is none: then <see cref="Problem"/> says why.</summary>
    public async Task<JsonObject?> ReadAsync(CancellationToken ct)
    {
        int? length = null;
        var begun = false;
        while (await LineAsync(ct).ConfigureAwait(false) is { } line)
        {
            begun = true;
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
                Problem = $"A header has no Content-Length from 1 to {Live.LiveFrames.MaxBytes}.";
                return null;
            }

            var body = new byte[length.Value];
            if (await input.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false) == body.Length)
            {
                return Parse(body);
            }

            Problem = "The input ends inside a message.";
            return null;
        }

        if (begun)
        {
            Problem ??= "The input ends inside a header.";
        }

        return null;
    }

    private JsonObject? Parse(byte[] body)
    {
        try
        {
            // With a name that stands twice nobody knows which value is meant.
            if (JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject message)
            {
                return message;
            }

            Problem = "The content is no JSON object.";
        }
        catch (JsonException e)
        {
            Problem = "The content cannot be read as JSON: " + e.Message;
        }

        return null;
    }

    /// <summary>A line of the header, or null if there is none: the stream has ended, or <see cref="Problem"/> says why.</summary>
    private async Task<string?> LineAsync(CancellationToken ct)
    {
        var line = new StringBuilder();
        while (await input.ReadAsync(_one, ct).ConfigureAwait(false) == 1)
        {
            if (_one[0] == '\n')
            {
                return line.ToString().TrimEnd('\r');
            }

            if (line.Length == MaxHeader)
            {
                Problem = $"A line of a header is longer than {MaxHeader} characters.";
                return null;
            }

            line.Append((char)_one[0]);
        }

        if (line.Length > 0)
        {
            Problem = "The input ends inside a header.";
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
