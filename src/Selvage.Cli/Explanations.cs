namespace Selvage.Cli;

/// <summary>What docs/diagnostics.md says about one code.</summary>
/// <param name="Code">The code, for example <c>SEL1013</c>.</param>
/// <param name="Summary">The first sentence of the section.</param>
/// <param name="Meaning">The text up to the first example or the advice.</param>
/// <param name="WhatToDo">The advice, with the corrected example if there is one.</param>
/// <param name="Text">The whole section with its heading, as it stands in the file.</param>
public sealed record Explanation(string Code, string Summary, string Meaning, string WhatToDo, string Text);

/// <summary>The sections of docs/diagnostics.md. The file is compiled into the tool, so that an explanation needs no network and fits the version (issue 212).</summary>
public static partial class Explanations
{
    private const string Resource = "diagnostics";

    [GeneratedRegex(@"^### (SEL\d{4})$\n\n(.*?)(?=^##|\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Section();

    [GeneratedRegex(@"^(?:```|\*\*What to do\.\*\*)", RegexOptions.Multiline)]
    private static partial Regex Advice();

    /// <summary>All of them, in the order of the codes.</summary>
    public static IReadOnlyList<Explanation> All { get; } = Read();

    public static Explanation? Of(string code) => All.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the report for code scanning says about a code, or null for one that is not a diagnostic.</summary>
    public static RuleHelp? Help(string code)
        => Of(code) is { } known ? new RuleHelp(SelDiagnostics.HelpLink(known.Code), known.Summary, known.Meaning) : null;

    private static List<Explanation> Read()
    {
        using var stream = typeof(Explanations).Assembly.GetManifestResourceStream(Resource) ?? throw new InvalidOperationException("The tool was built without its explanations.");
        using var reader = new StreamReader(stream);
        return [.. Section().Matches(reader.ReadToEnd().ReplaceLineEndings("\n")).Select(Parse).OrderBy(e => e.Code, StringComparer.Ordinal)];
    }

    private static Explanation Parse(Match section)
    {
        var body = section.Groups[2].Value;
        var meaning = Advice().Match(body) is { Success: true } advice ? body[..advice.Index] : body;
        const string todo = "**What to do.** ";
        var start = body.IndexOf(todo, StringComparison.Ordinal);
        return new Explanation(section.Groups[1].Value, body.Split('\n')[0], meaning.TrimEnd(), start < 0 ? "" : body[(start + todo.Length)..].TrimEnd(), section.Value.TrimEnd());
    }
}
