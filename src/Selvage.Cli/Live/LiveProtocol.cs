using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace Selvage.Cli.Live;

/// <summary>What a client asks of the service (ADR-46).</summary>
public sealed record LiveRequest
{
    public const string Hello = "hello";
    public const string Submit = "submit";
    public const string Cancel = "cancel";
    public const string Status = "status";
    public const string Shutdown = "shutdown";

    [JsonRequired] public string Type { get; init; } = "";

    /// <summary>The name of the request in every answer to it. The client chooses it.</summary>
    [JsonRequired] public string Id { get; init; } = "";

    /// <summary>With <see cref="Hello"/>: the version of the protocol.</summary>
    public int? Version { get; init; }

    /// <summary>With <see cref="Hello"/>: the version of Selvage of the client.</summary>
    public string? Selvage { get; init; }

    /// <summary>With <see cref="Submit"/>: the full path of the project file.</summary>
    public string? Project { get; init; }

    /// <summary>With <see cref="Submit"/>: the text of the open documents by full path.</summary>
    public IReadOnlyDictionary<string, string>? Buffers { get; init; }

    /// <summary>With <see cref="Submit"/>: the user has said that the code of this workspace may run. The verification executes the assembly.</summary>
    public bool? Trusted { get; init; }
}

/// <summary>What the service answers.</summary>
public sealed record LiveEvent
{
    public const string Hello = "hello";
    public const string Progress = "progress";
    public const string Verdict = "verdict";
    public const string Done = "done";
    public const string Error = "error";

    [JsonRequired] public string Type { get; init; } = "";
    [JsonRequired] public string Id { get; init; } = "";

    /// <summary>With <see cref="Hello"/>: the version of the protocol.</summary>
    public int? Version { get; init; }
    public string? Selvage { get; init; }

    /// <summary>With <see cref="Progress"/>: what begins now.</summary>
    public string? Phase { get; init; }

    /// <summary>With <see cref="Verdict"/>: every rule of the snapshot.</summary>
    public IReadOnlyList<LiveRule>? Rules { get; init; }

    /// <summary>With <see cref="Verdict"/>: when each phase began, in milliseconds since the service accepted the request.</summary>
    public IReadOnlyList<LivePhase>? Phases { get; init; }

    /// <summary>With <see cref="Done"/>: how the request ended. Each one ends exactly once.</summary>
    public LiveOutcome? Outcome { get; init; }

    /// <summary>With <see cref="Done"/> and <see cref="Error"/>: why, for the user.</summary>
    public string? Text { get; init; }

    /// <summary>With <see cref="Done"/>: how many proofs the next build finds.</summary>
    public int? Prepared { get; init; }

    /// <summary>The answer to a question for the status.</summary>
    public LiveStatus? Status { get; init; }
}

public sealed record LivePhase(string Name, long AtMs);

/// <summary>How a request ended. Only <see cref="Judged"/> says anything about a rule.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LiveOutcome>))]
public enum LiveOutcome
{
    /// <summary>The verdict before is about exactly this snapshot.</summary>
    Judged,

    /// <summary>A newer snapshot took its place.</summary>
    Superseded,

    /// <summary>The client did not want it any more.</summary>
    Cancelled,

    /// <summary>Nobody can say what this text means: it does not compile, or the project has to be built first.</summary>
    Incomplete,

    /// <summary>A tool is missing or failed.</summary>
    Unavailable,

    /// <summary>The project is configured not to be verified while it is edited.</summary>
    Off,

    /// <summary>The user has not said that this code may run.</summary>
    Untrusted,

    /// <summary>Too much is waiting already.</summary>
    Busy,
}

/// <summary>What the service has done since its start, for <c>selvage live status</c> and for the measurements.</summary>
public sealed record LiveStatus
{
    public required int Process { get; init; }
    public required int Clients { get; init; }
    public required int Waiting { get; init; }
    public required int Running { get; init; }
    public required int Projects { get; init; }
    public required long Started { get; init; }
    public required long Judged { get; init; }
    public required long Cancelled { get; init; }
    public required long Superseded { get; init; }
    public required long FreshProofs { get; init; }
    public required long KeptProofs { get; init; }
    public required long StoredProofs { get; init; }
    public required long LeanStarts { get; init; }
    public required long ProbeStarts { get; init; }
    public required long ParsedFiles { get; init; }
    public required long MemoryBytes { get; init; }
}

/// <summary>A frame that is not one of this protocol. The connection ends with it.</summary>
public sealed class ProtocolException(string message) : Exception(message);

/// <summary>Frames of a connection: four bytes with the length, lowest first, then one JSON document in UTF-8.</summary>
public static class LiveFrames
{
    /// <summary>Goes up when an older client or service would misunderstand a frame.</summary>
    public const int Version = 1;

    /// <summary>The largest frame. The open documents of one project stay far below it.</summary>
    public const int MaxBytes = 64 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new(EvidenceJson.Options) { WriteIndented = false };

    /// <summary>Reads one frame, or null if the other side has closed the connection between two frames.</summary>
    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken ct) where T : class
    {
        var head = new byte[4];
        var got = await stream.ReadAtLeastAsync(head, 4, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got == 0)
        {
            return null;
        }

        var length = got == 4 ? BinaryPrimitives.ReadInt32LittleEndian(head) : throw new ProtocolException("The connection ended inside a frame.");
        if (length is <= 0 or > MaxBytes)
        {
            throw new ProtocolException($"A frame of {length} bytes is not allowed; at most {MaxBytes} are.");
        }

        var body = new byte[length];
        if (await stream.ReadAtLeastAsync(body, length, throwOnEndOfStream: false, ct).ConfigureAwait(false) != length)
        {
            throw new ProtocolException("The connection ended inside a frame.");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(body, Options) ?? throw new ProtocolException("A frame is empty.");
        }
        catch (JsonException e)
        {
            throw new ProtocolException("A frame is no message of this protocol: " + e.Message);
        }
    }

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        var frame = new byte[body.Length + 4];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
