namespace Selvage.Cli.Lsp;

/// <summary>Text and positions of an editor. A position counts lines and UTF-16 units from zero, as strings of .NET do.</summary>
public static class LspText
{
    /// <summary>The full path of a document, or null if it is no file.</summary>
    public static string? PathOf(string uri)
        => Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile && parsed.Host.Length == 0 ? Path.GetFullPath(OperatingSystem.IsWindows() ? WindowsPath(parsed.LocalPath) : parsed.LocalPath) : null;

    /// <summary>VS Code writes <c>file:///c%3A/code</c>, others <c>file:///C:/code</c>. .NET takes only the second one for a path with a drive.</summary>
    public static string WindowsPath(string local)
    {
        var path = local.TrimStart('/', '\\');
        return path.Length > 1 && char.IsAsciiLetter(path[0]) && path[1] == ':' ? char.ToUpperInvariant(path[0]) + path[1..].Replace('/', '\\') : local;
    }

    public static string UriOf(string path) => new Uri(path).AbsoluteUri;

    /// <summary>The index of a position in a text. One behind the end of its line is the end of the line, one behind the last line the end of the text.</summary>
    public static int Offset(string text, int line, int character)
    {
        var start = 0;
        for (; line > 0; line--)
        {
            var end = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (end < 0)
            {
                return text.Length;
            }

            start += end + (text[start + end] == '\r' && start + end + 1 < text.Length && text[start + end + 1] == '\n' ? 2 : 1);
        }

        var rest = text.AsSpan(start).IndexOfAny('\r', '\n');
        return start + Math.Clamp(character, 0, rest < 0 ? text.Length - start : rest);
    }

    /// <summary>The text after a change as the editor describes it. Without a range the change is the whole text.</summary>
    public static string Apply(string text, JsonObject change)
    {
        var replacement = (string?)change["text"] ?? "";
        if (change["range"] is not JsonObject range)
        {
            return replacement;
        }

        var (from, to) = (Offset(text, range["start"]), Offset(text, range["end"]));
        return from <= to ? string.Concat(text.AsSpan(0, from), replacement, text.AsSpan(to)) : text;
    }

    private static int Offset(string text, JsonNode? position) => Offset(text, (int?)position?["line"] ?? 0, (int?)position?["character"] ?? 0);

    /// <summary>The range from a place of the compiler, which counts from one, to the end of the word there, or of the line if there is no word.</summary>
    public static JsonObject Range(string? text, int line, int column)
    {
        var (row, start) = (Math.Max(0, line - 1), Math.Max(0, column - 1));
        var end = start + 1;
        if (text is not null)
        {
            var from = Offset(text, row, start);
            var length = 0;
            while (from + length < text.Length && (char.IsLetterOrDigit(text[from + length]) || text[from + length] == '_'))
            {
                length++;
            }

            var rest = text.AsSpan(from).IndexOfAny('\r', '\n');
            end = start + Math.Max(1, length > 0 ? length : rest < 0 ? text.Length - from : rest);
        }

        JsonObject At(int character) => new() { ["line"] = row, ["character"] = character };
        return new JsonObject { ["start"] = At(start), ["end"] = At(end) };
    }
}
