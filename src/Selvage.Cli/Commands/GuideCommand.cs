using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Prints one topic of the instructions, or the list of topics.</summary>
public static class GuideCommand
{
    public static int Run(Arguments a)
    {
        var json = AnswerWriter.IsJson(a);
        var topic = a.Positional(0);
        a.RejectUnused();
        if (topic is null)
        {
            var topics = Guide.Topics.ToDictionary(t => t.Key, t => t.Value.When, StringComparer.Ordinal);
            return AnswerWriter.Write(json, new GuideAnswer { Tool = GuideAnswer.ToolName, Scope = AnswerScope.None, Summary = $"{topics.Count} topics.", Topics = topics },
                answer => string.Join('\n', answer.Topics!.Select(t => $"{t.Key,-20}  {t.Value}")));
        }

        return Guide.Topics.TryGetValue(topic, out var section)
            ? AnswerWriter.Write(json, new GuideAnswer { Tool = GuideAnswer.ToolName, Scope = AnswerScope.None, Summary = $"The topic {topic}.", Topic = topic, Text = Guide.Read(section) }, answer => answer.Text!)
            : throw new UsageException($"guide has no topic '{topic}'. The topics are {string.Join(", ", Guide.Topics.Keys)}.");
    }
}
