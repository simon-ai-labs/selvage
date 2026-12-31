namespace Selvage.Cli.Answers;

/// <summary>What one diagnostic means in general, out of docs/diagnostics.md. What it means in a certain case is in the message of the build.</summary>
/// <param name="Result">The status of a rule with this diagnostic; null for a diagnostic that is about no result.</param>
/// <param name="Link">The page as it was at the release of this version.</param>
public sealed partial record DiagnosticMeaning(string Diagnostic, string? Result, string Meaning, string WhatToDo, string Link)
{
    [GeneratedRegex(@"\]\((?!https?:)([^)]+)\)")]
    private static partial Regex RelativeLink();

    /// <summary>The links of the page are relative to it; an answer is read elsewhere.</summary>
    public static DiagnosticMeaning Of(Explanation known)
    {
        ArgumentNullException.ThrowIfNull(known);
        var link = SelDiagnostics.HelpLink(known.Code);
        var documents = link[..(link.LastIndexOf('/') + 1)];
        string Absolute(string text) => RelativeLink().Replace(text, m => $"]({documents}{m.Groups[1].Value})");
        // The codes that end in 000 sum up a build and are about no single rule.
        var result = known.Code.EndsWith("000", StringComparison.Ordinal) ? null
            : known.Code.StartsWith("SEL2", StringComparison.Ordinal) ? nameof(ResultStatus.Refuted)
            : known.Code.StartsWith("SEL3", StringComparison.Ordinal) ? nameof(ResultStatus.Unknown) : null;
        return new DiagnosticMeaning(known.Code, result, Absolute(known.Meaning), Absolute(known.WhatToDo), link);
    }
}

/// <summary>The explanations of the named diagnostics, or the list of all.</summary>
public sealed record ExplainAnswer : Answer
{
    public const string ToolName = "selvage_explain";

    public IReadOnlyList<DiagnosticMeaning>? Explanations { get; init; }

    /// <summary>Every diagnostic with the first sentence about it.</summary>
    public IReadOnlyDictionary<string, string>? Diagnostics { get; init; }
}
