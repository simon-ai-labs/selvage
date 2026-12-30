using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Lists the methods of a project with what is known about each before it has a rule. It builds the project, starts no Lean and runs none of its code.</summary>
public static class CandidatesCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var json = AnswerWriter.IsJson(a);
        var project = Path.GetFullPath(a.RequiredPath(OptionNames.Project));
        var configuration = a.Single(OptionNames.Configuration) ?? Defaults.Configuration;
        var framework = a.Single(OptionNames.Framework);
        var query = Query(a);
        a.RejectUnused();

        var (_, methods, problem) = await ReadAsync(project, configuration, framework).ConfigureAwait(false);
        return problem is not null ? AnswerWriter.Fail(json, CandidatesAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, problem)
            : AnswerWriter.Write(json, query.Answer(methods), Text);
    }

    /// <summary>The methods of a project, or why they are not known. A contract with an error does not matter here: it belongs to a method that has a rule.</summary>
    internal static async Task<(Compilation? Compilation, IReadOnlyList<MethodForecast> Methods, string? Problem)> ReadAsync(string project, string configuration, string? framework)
    {
        var bound = await ContractProject.BindAsync(project, configuration, framework).ConfigureAwait(false);
        if (bound.Compilation is not { } compilation)
        {
            return (null, [], string.Join('\n', bound.Errors));
        }

        var (methods, problem) = ProjectForecast.Of(compilation, bound.Beside, Path.GetDirectoryName(project)!);
        return (compilation, methods, problem);
    }

    private static CandidatesQuery Query(Arguments a)
    {
        var verdict = a.Single(OptionNames.Verdict);
        var known = Enum.GetValues<CandidateVerdict>().ToDictionary(v => JsonNamingPolicy.CamelCase.ConvertName(v.ToString()), StringComparer.Ordinal);
        if (verdict is not null && !known.ContainsKey(verdict))
        {
            throw new UsageException($"--verdict expects one of {string.Join(", ", known.Keys)}: '{verdict}'.");
        }

        var limit = CandidatesQuery.DefaultLimit;
        if (a.Single(OptionNames.Limit) is { } text && (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > CandidatesQuery.MaxLimit))
        {
            throw new UsageException($"--limit expects a number from 1 to {CandidatesQuery.MaxLimit}: '{text}'.");
        }

        return new CandidatesQuery { Path = a.SinglePath(OptionNames.Path), Type = a.Single(OptionNames.Type), Verdict = verdict is null ? null : known[verdict], Cursor = a.Single(OptionNames.Cursor), Limit = limit };
    }

    private static string Text(CandidatesAnswer answer)
    {
        var text = new StringBuilder(answer.Summary).Append('\n').Append(string.Join(", ", answer.Totals.Select(t => $"{t.Key} {t.Value}"))).Append("\n\n");
        foreach (var method in answer.Methods)
        {
            text.Append(CultureInfo.InvariantCulture, $"{JsonNamingPolicy.CamelCase.ConvertName(method.Verdict.ToString()),-11}  {method.Method}\n             {method.Place.File}({method.Place.Line},{method.Place.Column})  {method.Signals.Branches} branches, {method.Signals.Callers} callers\n");
            if (method.Reason is not null)
            {
                text.Append(CultureInfo.InvariantCulture, $"             {method.ReasonPlace!.File}({method.ReasonPlace.Line},{method.ReasonPlace.Column}): {method.Reason}\n");
            }

            if (method.Change is not null)
            {
                text.Append("             Change: ").Append(method.Change).Append('\n');
            }
        }

        return text.Append(answer.Cursor is null ? "" : $"\nMore with --cursor {answer.Cursor}\n").Append('\n').Append(answer.Next!.Text).ToString();
    }
}
