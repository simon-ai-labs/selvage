namespace Selvage.Cli.Pipeline;

/// <summary>What a run writes to the console: the errors of loading, and in the format of MSBuild every message at its place in the source.</summary>
internal static class BuildMessages
{
    internal static void WriteLoadErrors(VerifyOptions o, IEnumerable<string> errors)
    {
        foreach (var error in errors)
        {
            var colon = error.IndexOf(": ", StringComparison.Ordinal);
            var coded = colon > 0 && error.StartsWith("SEL", StringComparison.Ordinal);

            // A diagnostic of the binder or of the compiler starts with its file and has a code; with another one before it the build would lose both.
            var located = Path.IsPathRooted(error) && error.Contains("): error ", StringComparison.Ordinal);
            o.Out.WriteLine(o.Format == Formats.MsBuild
                ? located ? error.ReplaceLineEndings(" ") : $"Selvage: error {(coded ? error[..colon] : Codes.ToolFailure)}: {(coded ? error[(colon + 2)..] : error).ReplaceLineEndings(" ")}"
                : "Error: " + error);
        }
    }

    /// <summary>
    /// Messages in MSBuild format, so that editor and build show them at the method. Proven
    /// rules produce no line except hints.
    /// </summary>
    internal static void WriteBuildDiagnostics(VerifyOptions o, Inputs inputs, ResultDocument result, bool warn)
    {
        foreach (var message in result.Results.SelectMany(r => MessagesOf(inputs, r)))
        {
            o.Out.WriteLine($"{message.Origin}: {(message.IsHint ? "message" : warn ? "warning" : "error")} {message.Code}: {message.Text}");
        }

        WriteLoadErrors(o, result.Problems);
        if (result.Released)
        {
            o.Out.WriteLine("Selvage: " + ApprovedContracts.Summary(result.Results.Count, inputs.Approved is { } approved ? ApprovedContracts.NotYetApproved(approved, inputs.Catalog, result).Count : null, o.RequiredName));
        }

        foreach (var note in result.Notes)
        {
            o.Out.WriteLine("Selvage: " + note.ReplaceLineEndings(" "));
        }
    }

    /// <summary>What the build and the editor say about one rule, at the line the user wrote.</summary>
    internal static IEnumerable<RuleMessage> MessagesOf(Inputs inputs, RuleResult r)
    {
        if (r.Status == ResultStatus.Proven)
        {
            return (r.Hints ?? []).Select(hint => new RuleMessage(new SourcePlace(hint.Place.File, hint.Place.Line, hint.Place.Column, ""), hint.Code, hint.Text) { IsHint = true });
        }

        var source = inputs.Sources.GetValueOrDefault(r.Rule);
        var explained = Explain(inputs, r);
        var place = explained.Place is { } at ? new SourcePlace(at.File, at.Line, at.Column, "") : null;
        var reason = explained.Message(Counterexample.Subject(r.OptimisedForm)) ?? r.Reason.ReplaceLineEndings(" ");

        // With [Verify] the identifier is internal; the developer knows the method.
        var subject = source is { IsContract: true, Examples.Count: 0, Title: not null } ? $"Method {source.Title}" : $"Rule {r.Rule}";
        return [new RuleMessage(place, r.Code, $"{subject} {Label(r.Status)}. {reason}{Reports.Behind(r)}")];
    }

    /// <summary>The outcome in terms of the source text. The answers about the last result are made from the same.</summary>
    internal static RuleExplanation Explain(Inputs inputs, RuleResult r)
        => RuleExplanation.Of(r, inputs.Sources.GetValueOrDefault(r.Rule), inputs.Contracts.Rules.TryGetValue(r.Rule, out var about) && !about.Target.IsScalar);

    private static string Label(ResultStatus status) => status switch
    {
        ResultStatus.Refuted => "is refuted",
        ResultStatus.Unknown => "is not proven",
        ResultStatus.Unsupported => "is not supported",
        ResultStatus.Error => "cannot be checked",
        _ => "is " + status,
    };
}
