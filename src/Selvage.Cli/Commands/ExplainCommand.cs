using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Explains diagnostics, or lists them. It needs no project, no lock and no network.</summary>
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
            var list = Explanations.All.ToDictionary(e => e.Key, e => Explanations.FirstSentence(e.Value.Meaning), StringComparer.Ordinal);
            return AnswerWriter.Write(json, new ExplainAnswer { Tool = ExplainAnswer.ToolName, Scope = AnswerScope.None, Summary = $"{list.Count} diagnostics.", Diagnostics = list },
                answer => string.Join('\n', answer.Diagnostics!.Select(d => $"{d.Key}  {d.Value}")));
        }

        var found = named.ConvertAll(code => Explanations.All.GetValueOrDefault(code.ToUpperInvariant())
            ?? throw new UsageException($"explain knows no diagnostic '{code}'. Without an argument it lists all."));
        return AnswerWriter.Write(json, new ExplainAnswer { Tool = ExplainAnswer.ToolName, Scope = AnswerScope.None, Summary = $"What {string.Join(", ", found.Select(e => e.Diagnostic))} means.", Explanations = found },
            answer => string.Join("\n\n\n", answer.Explanations!.Select(Text)));
    }

    private static string Text(Explanation e)
        => string.Join("\n\n", new[] { e.Diagnostic + (e.Result is null ? "" : $" ({e.Result})"), e.Meaning, e.WhatToDo is null ? null : "What to do: " + e.WhatToDo, e.Link }.OfType<string>());
}
