using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Says what a diagnostic means, with an example and what to do, or lists them. It needs no project, no toolchain lock and no network.</summary>
public static class ExplainCommand
{
    public static int Run(Arguments a)
    {
        var json = AnswerWriter.IsJson(a);
        var named = new List<string>();
        while (a.Positional(named.Count) is { } code)
        {
            named.Add(code);
        }

        a.RejectUnused();
        if (named.Count == 0)
        {
            var list = Explanations.All.ToDictionary(e => e.Code, e => e.Summary, StringComparer.Ordinal);
            return AnswerWriter.Write(json, new ExplainAnswer { Tool = ExplainAnswer.ToolName, Scope = AnswerScope.None, Summary = $"{list.Count} diagnostics.", Diagnostics = list },
                answer => string.Join('\n', answer.Diagnostics!.Select(d => $"{d.Key}  {d.Value}")));
        }

        // An unknown code next to a known one must not be overlooked, so nothing is printed before all are found.
        var found = named.ConvertAll(c => Explanations.Of(c) ?? throw new UsageException($"Unknown diagnostic '{c}'. 'selvage explain' lists all codes."));
        return AnswerWriter.Write(json, new ExplainAnswer { Tool = ExplainAnswer.ToolName, Scope = AnswerScope.None, Summary = $"What {string.Join(", ", found.Select(e => e.Code))} means.", Explanations = [.. found.Select(DiagnosticMeaning.Of)] },
            _ => string.Join("\n\n", found.Select(e => e.Text)));
    }
}
