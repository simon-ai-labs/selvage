namespace Selvage.Cli.Mcp;

/// <summary>Enters the server in <c>.mcp.json</c>. Only the command does it and never a build: the entry starts a program.</summary>
public static class McpConfiguration
{
    public const string FileName = ".mcp.json";
    private const string Servers = "mcpServers";
    private const string Name = "selvage";

    private static readonly JsonSerializerOptions Written = new() { WriteIndented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The new content of the file, or null if it has an entry already. That one is left as it is.</summary>
    /// <param name="current">What is in the file; null if there is none.</param>
    /// <exception cref="JsonException">The file cannot be completed without losing something.</exception>
    public static string? Complete(string? current)
    {
        var parsed = current is null ? new JsonObject() : JsonNode.Parse(current, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (parsed is not JsonObject file)
        {
            throw new JsonException("it is no JSON object");
        }

        if (!file.TryGetPropertyValue(Servers, out var known))
        {
            file[Servers] = known = new JsonObject();
        }

        if (known is not JsonObject servers)
        {
            throw new JsonException($"'{Servers}' is no JSON object");
        }

        if (servers.ContainsKey(Name))
        {
            return null;
        }

        servers[Name] = new JsonObject { ["type"] = "stdio", ["command"] = "dotnet", ["args"] = new JsonArray("tool", "run", "selvage", "mcp") };
        return file.ToJsonString(Written) + "\n";
    }
}
