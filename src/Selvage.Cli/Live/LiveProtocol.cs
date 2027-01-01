using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace Selvage.Cli.Live;

/// <summary>What a client asks of the service (ADR-49). Each kind has the fields it needs, and a reader that forgets a kind does not compile.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Submit), "submit")]
[JsonDerivedType(typeof(Cancel), "cancel")]
[JsonDerivedType(typeof(Status), "status")]
[JsonDerivedType(typeof(Shutdown), "shutdown")]
public closed record LiveRequest
{
    /// <summary>The first request of a connection.</summary>
    /// <param name="Id">The name of the request in every answer to it. The client chooses it.</param>
    /// <param name="Version">The version of the protocol (<see cref="LiveFrames.Version"/>).</param>
    /// <param name="Selvage">The version of Selvage of the client.</param>
    public sealed record Hello(string Id, int Version, string Selvage) : LiveRequest;

    /// <param name="Id">The name of the request.</param>
    /// <param name="Project">The full path of the project file.</param>
    /// <param name="Buffers">The text of the open documents by full path.</param>
    /// <param name="Trusted">The user has said that the code of this workspace may run. The verification executes the assembly.</param>
    public sealed record Submit(string Id, string Project, IReadOnlyDictionary<string, string> Buffers, bool Trusted) : LiveRequest;

    /// <summary>What this client still waits for in the project is not wanted any more. There is no answer of its own.</summary>
    public sealed record Cancel(string Project) : LiveRequest;

    public sealed record Status(string Id) : LiveRequest;

    public sealed record Shutdown(string Id) : LiveRequest;
}

/// <summary>What the service answers.</summary>
/// <param name="Id">The name of the request; empty if it could not be read.</param>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Progress), "progress")]
[JsonDerivedType(typeof(Verdict), "verdict")]
[JsonDerivedType(typeof(Done), "done")]
[JsonDerivedType(typeof(Error), "error")]
[JsonDerivedType(typeof(Status), "status")]
[JsonDerivedType(typeof(Stopping), "stopping")]
public closed record LiveEvent(string Id)
{
    public sealed record Hello(string Id, int Version, string Selvage) : LiveEvent(Id);

    /// <param name="Id">The name of the request.</param>
    /// <param name="Phase">What begins now.</param>
    public sealed record Progress(string Id, string Phase) : LiveEvent(Id);

    /// <param name="Id">The name of the request.</param>
    /// <param name="Rules">Every rule of the snapshot.</param>
    /// <param name="Phases">When each phase began, in milliseconds since the service accepted the request.</param>
    public sealed record Verdict(string Id, IReadOnlyList<LiveRule> Rules, IReadOnlyList<LivePhase> Phases) : LiveEvent(Id);

    /// <summary>How a snapshot ended. Each one ends exactly once.</summary>
    /// <param name="Id">The name of the request.</param>
    /// <param name="Outcome">How it ended.</param>
    /// <param name="Code">The diagnostic that the text belongs to, if it is not about the verification itself.</param>
    /// <param name="Text">Why, for the user.</param>
    /// <param name="Prepared">How many proofs the next build finds.</param>
    public sealed record Done(string Id, LiveOutcome Outcome, string? Code = null, string? Text = null, int? Prepared = null) : LiveEvent(Id);

    /// <summary>A request that is none. A refused greeting names what this service speaks.</summary>
    public sealed record Error(string Id, string Text, int? Version = null, string? Selvage = null) : LiveEvent(Id);

    public sealed record Status(string Id, LiveStatus Now) : LiveEvent(Id);

    /// <summary>The service ends. The end of the connection says that it has ended.</summary>
    public sealed record Stopping(string Id) : LiveEvent(Id);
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

/// <summary>What the service itself knows about its work. The rest of the status belongs to the verifier.</summary>
public sealed record LiveLoad(int Clients, int Waiting, int Running, long Started, long Judged, long Cancelled, long Superseded);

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
    public const int Version = 2;

    /// <summary>The largest frame. The open documents of one project stay far below it.</summary>
    public const int MaxBytes = 64 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new(EvidenceJson.Options)
    {
        // A field without a value is written as well, so that one that is not there is always a mistake.
        WriteIndented = false, RespectRequiredConstructorParameters = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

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
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            throw new ProtocolException("A frame is no message of this protocol: " + e.Message);
        }
    }

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes<T>(message, Options);
        var frame = new byte[body.Length + 4];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
