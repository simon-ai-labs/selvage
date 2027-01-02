namespace Selvage.Reporting;

/// <summary>Text that comes from the code or from a DLL. It must not change how the output around it reads.</summary>
public static class ForeignText
{
    /// <summary>On one line. Line ends, control and format characters become a space.</summary>
    public static string OneLine(string text)
        => string.Concat(text.ReplaceLineEndings(" ").EnumerateRunes().Select(r => Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format ? " " : r.ToString()));

    /// <summary>A code span. Its fence is longer than every run of backticks in the text (CommonMark, 6.1).</summary>
    internal static string Code(string text)
    {
        var (line, fence) = (OneLine(text), "`");
        while (line.Contains(fence, StringComparison.Ordinal))
        {
            fence += "`";
        }

        // One space on both sides belongs to the span and not to the text. An empty span does not exist.
        return fence.Length == 1 && line is not ("" or [' ', .., ' ']) ? $"`{line}`" : $"{fence} {line} {fence}";
    }

    /// <summary>Running text in which nothing is markup.</summary>
    internal static string Plain(string text) => string.Concat(OneLine(text).Select(c => @"\`*_[]<>|&~".Contains(c) ? $@"\{c}" : $"{c}"));

    /// <summary>The URI of a file. <see cref="Uri"/> would leave a %20 in the name of a file as it is.</summary>
    internal static string UriOf(string path)
    {
        var drive = path is [var letter, ':', '\\' or '/', ..] && char.IsAsciiLetter(letter);
        var shared = path.StartsWith(@"\\", StringComparison.Ordinal);
        string[] parts = drive || shared ? path.Split('\\', '/') : path.Split('/');
        var escaped = string.Join('/', parts.Select((p, i) => drive && i == 0 ? p : Uri.EscapeDataString(p)));
        return drive ? "file:///" + escaped : shared ? "file:" + escaped : path.StartsWith('/') ? "file://" + escaped : escaped;
    }
}
