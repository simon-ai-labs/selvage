namespace Selvage.Cli.Lsp;

/// <summary>A position as an editor writes it: both count from zero.</summary>
public sealed record TextPosition(int Line, int Character);

public sealed record TextRange(TextPosition Start, TextPosition End);

/// <summary>A change of a text. Without a range <paramref name="Text"/> is the whole new one.</summary>
public sealed record DocumentChange(string Text, TextRange? Range = null);

/// <summary>
/// What the editor sends with the seven methods this server reads, as far as it is used. What else stands in a message is no mistake: every editor knows more than this server.
/// </summary>
internal static class LspMessages
{
    /// <summary>Strict as for every document of Selvage, except that a field nobody knows here is no mistake.</summary>
    private static readonly JsonSerializerOptions Options = new(EvidenceJson.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };

    /// <summary>The only place that reads the parameters of a message.</summary>
    /// <returns>The parameters, or why they cannot be read.</returns>
    public static (T? About, string? Problem) Read<T>(JsonNode? parameters) where T : class
    {
        try
        {
            return ((parameters ?? new JsonObject()).Deserialize<T>(Options), null);
        }
        catch (JsonException e)
        {
            return (null, e.Message);
        }
    }

    /// <summary>The document a message is about that cannot be read otherwise, or null if it does not say so either.</summary>
    public static string? UriIn(JsonNode? parameters)
        => parameters is JsonObject about && about["textDocument"] is JsonObject document && document["uri"] is JsonValue named && named.TryGetValue(out string? uri) ? uri : null;

    public sealed record Named(string Uri);

    public sealed record Versioned(string Uri, int? Version = null);

    public sealed record Opened(string Uri, string Text, int? Version = null);

    /// <summary><c>textDocument/didOpen</c></summary>
    public sealed record Open(Opened TextDocument);

    /// <summary><c>textDocument/didChange</c></summary>
    public sealed record Change(Versioned TextDocument, IReadOnlyList<DocumentChange> ContentChanges);

    /// <summary><c>textDocument/didClose</c> and <c>textDocument/codeLens</c></summary>
    public sealed record About(Named TextDocument);

    /// <summary><c>workspace/didChangeWatchedFiles</c></summary>
    public sealed record Watched(IReadOnlyList<Named> Changes);

    /// <summary><c>workspace/executeCommand</c></summary>
    public sealed record Execute(string Command);

    /// <summary><c>initialize</c></summary>
    public sealed record Initialize(IReadOnlyList<Named>? WorkspaceFolders = null, string? RootUri = null, Settings? InitializationOptions = null, Client? Capabilities = null);

    /// <param name="Trusted">Only the value true gives trust, and no other one is a mistake.</param>
    public sealed record Settings(JsonElement? Trusted = null);

    public sealed record Client(Workspace? Workspace = null);

    public sealed record Workspace(Lenses? CodeLens = null, Watching? DidChangeWatchedFiles = null);

    public sealed record Lenses(bool? RefreshSupport = null);

    public sealed record Watching(bool? DynamicRegistration = null);
}
