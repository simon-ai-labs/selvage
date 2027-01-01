namespace Selvage.Backend.Lean;

/// <summary>
/// What a message repeats of the output of Lean, Lake or the second kernel. That output is foreign text: a message gets one line of
/// bounded length without the generated files and without the command lines and variables that Lake lists.
/// </summary>
internal static partial class ToolText
{
    private const int MaxLines = 4;
    private const int MaxLength = 400;
    internal const string ProofFile = "the generated proof file";

    [GeneratedRegex(@"[^\s'""`()<>]+")]
    private static partial Regex Word();

    /// <summary>That a tool ended with an error code, and why, as far as it says so.</summary>
    /// <param name="generated">The generated files the tool was given, as it may name them.</param>
    /// <param name="rest">What stands at the end if the output is longer than what is repeated.</param>
    public static string Exited(string what, int exitCode, string output, IReadOnlyList<string> generated, string rest = " ...")
        => $"{what} exited with code {exitCode.ToString(CultureInfo.InvariantCulture)}"
            + (Quote(output, generated, rest) is { Length: > 0 } said ? ": " + said : " without an error message.");

    /// <summary>The same about Lean with a proof file, and who ended it if it was not Lean itself.</summary>
    public static string Ended(int exitCode, string output, IReadOnlyList<string> generated, string rest)
        => !ToolRun.IsOutOfMemory(exitCode) ? Exited("Lean", exitCode, output, generated, rest)
            : $"Lean exited with code {exitCode.ToString(CultureInfo.InvariantCulture)}: the system or somebody else ended it, which happens when the memory of the machine is used up. {Quote(output, generated, rest)}".TrimEnd();

    /// <summary>The first lines of the output as one. Empty if there is nothing to read.</summary>
    public static string Quote(string output, IReadOnlyList<string> generated, string rest = " ...")
    {
        // Lake writes the command it ran, with its environment, in a line of its own.
        var lines = output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith("trace: ", StringComparison.Ordinal)).Take(MaxLines + 1).ToList();
        var text = generated.Aggregate(string.Join(" | ", lines.Take(MaxLines)), (t, path) => t.Replace(path, ProofFile, StringComparison.Ordinal));
        // Another way to write the path, for example from another directory or behind a link, ends in the same name.
        var names = generated.Select(path => Path.GetFileName(path)).ToList();
        text = Word().Replace(text, w => names.Exists(n => w.Value.Contains(n, StringComparison.Ordinal)) ? ProofFile : w.Value);
        text = string.Concat(text.EnumerateRunes().Select(r => Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format ? " " : r.ToString()));
        var shown = string.Concat(text.EnumerateRunes().Take(MaxLength));
        return lines.Count > MaxLines || shown.Length < text.Length ? shown + rest : shown;
    }
}
