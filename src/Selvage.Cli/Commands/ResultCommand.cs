using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Reads the last result and says whether it is still about the current files. It decides nothing.</summary>
public static class ResultCommand
{
    public static int Run(Arguments a)
    {
        var json = AnswerWriter.IsJson(a);
        var project = Path.GetFullPath(a.RequiredPath(OptionNames.Project));
        var output = a.SinglePath(OptionNames.Out);
        var rule = a.Single(OptionNames.Rule);
        var status = a.Single(OptionNames.Status) switch
        {
            null => (ResultStatus?)null,
            var name when Enum.GetNames<ResultStatus>().Contains(name, StringComparer.Ordinal) => Enum.Parse<ResultStatus>(name),
            var other => throw new UsageException($"--status expects one of {string.Join(", ", Enum.GetNames<ResultStatus>())}: '{other}'."),
        };
        var (limit, cursor) = (Pages.Limit(a), a.Single(OptionNames.Cursor));
        a.RejectUnused();

        if (!File.Exists(project))
        {
            return AnswerWriter.Fail(json, ResultAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, $"The project '{Path.GetFileName(project)}' was not found.");
        }

        var directory = Path.GetDirectoryName(project)!;
        var (last, problem) = LastResult.Find(directory, output);
        return last is null
            ? AnswerWriter.Fail(json, ResultAnswer.ToolName, AnswerScope.Project, problem is null ? Codes.MissingResult : Codes.ReportInvalid, problem ?? "There is no result yet. Run dotnet build; it proves the rules and writes one.")
            : AnswerWriter.Write(json, ResultAnswer.Of(last, directory, rule, status, limit, cursor), Text);
    }

    private static string Text(ResultAnswer answer)
    {
        var text = new StringBuilder(answer.Summary).Append('\n').Append(string.Join(", ", answer.Totals.Select(t => $"{t.Key} {t.Value}"))).Append('\n');
        if (answer.OutdatedReason is not null)
        {
            text.Append("Outdated: ").Append(answer.OutdatedReason).Append('\n');
        }

        foreach (var rule in answer.Rules)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{rule.Status,-11}  {rule.Method}");
            text.Append(rule.Place is { } place ? $"  {place.File}({place.Line},{place.Column})" : "").Append('\n');
            text.Append(rule.Input is { } input ? $"             {string.Join(", ", input.Select(i => i.Name is null ? i.Value : $"{i.Name} = {i.Value}"))}: {rule.Actual}\n" : rule.Reason is { } reason ? $"             {reason}\n" : "");
            text.Append(rule.Violated is { } clause ? $"             violated: {clause.Text}  {clause.File}({clause.Line},{clause.Column})\n" : "");
        }

        foreach (var problem in answer.Problems.Concat(answer.Notes))
        {
            text.Append('\n').Append(problem).Append('\n');
        }

        return text.Append(answer.Cursor is null ? "" : $"\nMore with --cursor {answer.Cursor}\n").Append('\n').Append(answer.Next!.Text).ToString();
    }
}
