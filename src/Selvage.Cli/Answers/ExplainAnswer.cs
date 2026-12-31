namespace Selvage.Cli.Answers;

/// <summary>What one diagnostic means in general. What it means in a certain case is in the message of the build.</summary>
/// <param name="Result">The status of a rule with this diagnostic; null for a diagnostic that is about no result.</param>
/// <param name="WhatToDo">Null if the documents say nothing about it.</param>
public sealed record Explanation(string Diagnostic, string? Result, string Meaning, string? WhatToDo, string Link);

/// <summary>The explanations of the named diagnostics, or the list of all.</summary>
public sealed record ExplainAnswer : Answer
{
    public const string ToolName = "selvage_explain";

    public IReadOnlyList<Explanation>? Explanations { get; init; }

    /// <summary>Every diagnostic with the first sentence of its meaning.</summary>
    public IReadOnlyDictionary<string, string>? Diagnostics { get; init; }
}

/// <summary>Reads the meaning out of docs/diagnostics.md and what to do out of the skill, so that no second text about the same thing can become wrong.</summary>
public static partial class Explanations
{
    private const string OtherSetup = "SEL40";

    public static IReadOnlyDictionary<string, Explanation> All { get; } = Read();

    /// <summary>The first sentence, for the list.</summary>
    public static string FirstSentence(string meaning) => SentenceEnd().Match(meaning) is { Success: true } end ? meaning[..(end.Index + 1)] : meaning;

    [GeneratedRegex("""<a name="sel\d{4}"></a>""")]
    private static partial Regex Anchor();

    [GeneratedRegex(@"^\| (SEL\d{4}) \| (?:(Refuted|Unknown) \| )?(.+) \|$")]
    private static partial Regex Row();

    [GeneratedRegex(@"`(SEL\d{4})`")]
    private static partial Regex Named();

    [GeneratedRegex(@"\]\((?!https?:)([^)]+)\)")]
    private static partial Regex RelativeLink();

    [GeneratedRegex(@"\.(?= [A-Z`])")]
    private static partial Regex SentenceEnd();

    private static SortedDictionary<string, Explanation> Read()
    {
        var (whatToDo, other) = WhatToDo();
        var all = new SortedDictionary<string, Explanation>(StringComparer.Ordinal);
        foreach (var line in Lines("diagnostics").Where(l => Anchor().IsMatch(l)))
        {
            var text = Anchor().Replace(line, "");
            var row = Row().Match(text);
            // The codes that sum up a build share one sentence and have no row.
            foreach (var code in row.Success ? [row.Groups[1].Value] : Named().Matches(text).Select(m => m.Groups[1].Value))
            {
                var link = SelDiagnostics.HelpLink(code);
                var documents = link[..(link.LastIndexOf('/') + 1)];
                var meaning = RelativeLink().Replace(Unescaped(row.Success ? row.Groups[3].Value : text), m => $"]({documents}{m.Groups[1].Value})").Trim();
                all.Add(code, new Explanation(code, row.Groups[2].Success ? row.Groups[2].Value : null, meaning,
                    whatToDo.GetValueOrDefault(code) ?? (row.Success && code.StartsWith(OtherSetup, StringComparison.Ordinal) ? other : null), link));
            }
        }

        return all;
    }

    /// <summary>The last column of the table in the skill for each code it names, and the one for the other codes of the setup.</summary>
    private static (Dictionary<string, string> Codes, string Other) WhatToDo()
    {
        var codes = new Dictionary<string, string>(StringComparer.Ordinal);
        var other = "";
        foreach (var cells in Lines("skill").Where(l => l.StartsWith("| ", StringComparison.Ordinal)).Select(l => l.Trim('|').Split(" | ", StringSplitOptions.TrimEntries)).Where(c => c.Length == 3))
        {
            foreach (var code in Named().Matches(cells[0]).Select(m => m.Groups[1].Value))
            {
                codes.Add(code, Unescaped(cells[2]));
            }

            other = cells[0] == $"other `{OtherSetup}xx`" ? cells[2] : other;
        }

        return (codes, other);
    }

    private static string Unescaped(string cell) => cell.Replace(@"\|", "|", StringComparison.Ordinal);

    private static List<string> Lines(string document)
    {
        using var reader = new StreamReader(typeof(Explanations).Assembly.GetManifestResourceStream(document)!, Encoding.UTF8);
        return [.. reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n')];
    }
}
