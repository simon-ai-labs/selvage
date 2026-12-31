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

        var place = inputs.Sources.TryGetValue(r.Rule, out var source) && source.File.Length > 0 ? new SourcePlace(source.File, source.Line, source.Column, "") : null;
        var reason = r.Reason.ReplaceLineEndings(" ");
        if (r.Code is Codes.CallRefuted or Codes.CallOpen)
        {
            if (r.Counterexample is { FailedPrecondition: { } failed } violation)
            {
                var names = source?.ParameterNames;
                var arguments = violation.Args.Select((a, i) => names is not null && i < names.Count ? names[i] + " = " + a : a);
                reason = $"Input ({string.Join(", ", arguments)}): {Counterexample.Subject(r.OptimisedForm)} violates the precondition of {failed}.";
            }

            if (r.CallSite is { } at)
            {
                place = new SourcePlace(at.File, at.Line, at.Column, "");
            }
        }
        else if (r.Status == ResultStatus.Refuted && r.Counterexample is { } known && inputs.Contracts.Rules.TryGetValue(r.Rule, out var about) && !about.Target.IsScalar)
        {
            reason = $"Input ({string.Join(", ", known.Args)}): {Counterexample.Subject(r.OptimisedForm)} {Counterexample.Does(known.Actual)}" + (known.Expected is { } wanted ? $", expected {Counterexample.Wanted(wanted)}." : ".");
            if (known.Violated is { } clause)
            {
                reason += Violated(clause.Text, $"{clause.File}({clause.Line},{clause.Column})", known.ClauseOverflows == true);
            }

            if (known.Leaves is { } left)
            {
                place = new SourcePlace(left.File, left.Line, left.Column, "");
            }
        }
        else if (r.Status == ResultStatus.Refuted && r.Counterexample is { } counter && source?.Trace is { } trace)
        {
            // Explain at the source code: named inputs, the return reached, the violated postcondition.
            var names = trace.ParameterNames;
            var inputs2 = string.Join(", ", counter.Args.Select((a, i) => i < names.Count ? names[i] + " = " + trace.DisplayArgument(i, a) : a));
            var why = trace.Explain(counter.Args, counter.Actual);
            var expected = counter.Violated is not null ? counter.Expected is { } wanted ? Counterexample.Wanted(wanted) : null : why.Expected ?? counter.Expected;
            reason = $"Input ({inputs2}): {Counterexample.Subject(r.OptimisedForm)} {Counterexample.Does(trace.DisplayResult(counter.Actual))}" + (expected is null ? "." : $", expected {expected}.");
            if (counter.Violated is { } asked)
            {
                reason += Violated(asked.Text, $"{asked.File}({asked.Line},{asked.Column})", counter.ClauseOverflows == true);
            }
            else if (why.Clause is { } clause)
            {
                reason += Violated(clause.Text, $"{clause.File}({clause.Line},{clause.Column})", why.ClauseOverflows);
            }

            if (why.Sequence is { } sequence)
            {
                reason += $" Event sequence: {sequence}.";
            }

            if (why.Return is { } reached)
            {
                place = new SourcePlace(reached.File, reached.Line, reached.Column, "");
            }
        }

        // With [Verify] the identifier is internal; the developer knows the method.
        var subject = source is { IsContract: true, Examples.Count: 0, Title: not null } ? $"Method {source.Title}" : $"Rule {r.Rule}";
        return [new RuleMessage(place, r.Code, $"{subject} {Label(r.Status)}. {reason}{Reports.Behind(r)}")];
    }

    private static string Violated(string clause, string place, bool overflows)
        => overflows ? $" The clause {clause} in {place} overflows for this input and therefore does not hold." : $" Violated: {clause} in {place}.";

    private static string Label(ResultStatus status) => status switch
    {
        ResultStatus.Refuted => "is refuted",
        ResultStatus.Unknown => "is not proven",
        ResultStatus.Unsupported => "is not supported",
        ResultStatus.Error => "cannot be checked",
        _ => "is " + status,
    };
}
