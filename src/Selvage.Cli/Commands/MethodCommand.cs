using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Says about one method what somebody has to know who writes its first rule. Like <see cref="CandidatesCommand"/> it builds the project and proves nothing.</summary>
public static class MethodCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var json = AnswerWriter.IsJson(a);
        var name = a.Positional(0) is { } given && !Arguments.IsBlank(given) ? given : throw new UsageException("method expects the name of a method.");
        var project = Path.GetFullPath(a.RequiredPath(OptionNames.Project));
        var configuration = a.Single(OptionNames.Configuration) ?? Defaults.Configuration;
        var framework = a.Single(OptionNames.Framework);
        a.RejectUnused();

        var (compilation, methods, problem) = await CandidatesCommand.ReadAsync(project, configuration, framework, ct).ConfigureAwait(false);
        if (problem is not null)
        {
            return AnswerWriter.Fail(json, MethodAnswer.ToolName, AnswerScope.Method, Codes.CatalogInvalid, problem);
        }

        var found = MethodBriefing.Find(methods, name);
        return found.Method is null ? AnswerWriter.Fail(json, MethodAnswer.ToolName, AnswerScope.Method, found.Code!, found.Problem!)
            : AnswerWriter.Write(json, MethodBriefing.Of(compilation!, found.Method, Path.GetDirectoryName(project)!), Text);
    }

    public static string Text(MethodAnswer answer)
    {
        var text = new StringBuilder(answer.Summary).Append('\n').Append(CultureInfo.InvariantCulture, $"{answer.Place.File}({answer.Place.Line},{answer.Place.Column})\n");
        if (answer.Reason is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"{answer.ReasonPlace!.File}({answer.ReasonPlace.Line},{answer.ReasonPlace.Column}): {answer.Reason}\n");
        }

        if (answer.Change is not null)
        {
            text.Append("Change: ").Append(answer.Change).Append('\n');
        }

        if (answer.Frame is { } frame)
        {
            Section(text, "Questions", answer.AskUser);
            Section(text, "Frame, with holes to be filled from the answers", [.. frame.Note is null ? [] : new[] { frame.Note }, frame.Attribute, .. frame.Lines]);
            foreach (var loop in frame.Loops)
            {
                Section(text, $"First in the loop at {loop.Place.File}({loop.Place.Line},{loop.Place.Column})", loop.Lines);
            }

            Section(text, "A clause may name", answer.MayName.Select(n => $"{n.Text} ({n.Type})"));
            Section(text, "Assumed and not checked", answer.Assumed);
            text.Append(CultureInfo.InvariantCulture, $"\nLikely strategy: {answer.Strategy!.Name}. {answer.Strategy.Why}\n");
        }

        return text.Append('\n').Append(answer.Next!.Text).ToString();
    }

    private static void Section(StringBuilder text, string title, IEnumerable<string> lines)
        => text.Append('\n').Append(title).Append(":\n").AppendJoin("", lines.Select(l => "  " + l + "\n"));
}
