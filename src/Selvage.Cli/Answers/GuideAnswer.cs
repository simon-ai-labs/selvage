namespace Selvage.Cli.Answers;

/// <summary>One topic of the instructions, or the list of them.</summary>
public sealed record GuideAnswer : Answer
{
    public const string ToolName = "selvage_guide";

    public string? Topic { get; init; }

    /// <summary>The text in Markdown, as it stands in the document.</summary>
    public string? Text { get; init; }

    public IReadOnlyDictionary<string, string>? Topics { get; init; }
}

/// <summary>Cuts the topics out of the documents that are there anyway, so that no second text about the same thing can become wrong.</summary>
public static class Guide
{
    /// <summary>A topic: the document, the heading in it, and when it is of use.</summary>
    public sealed record Section(string Document, string Heading, string When);

    public static IReadOnlyDictionary<string, Section> Topics { get; } = new SortedDictionary<string, Section>(StringComparer.Ordinal)
    {
        ["adopt-existing-code"] = new("skill", "## Bring it into existing code", "Selvage is to be used in code that is already there."),
        ["building"] = new("skill", "## Check it", "A build is to prove the rules, or it reported a diagnostic."),
        ["first-run"] = new("quickstart", "## First run", "The first build takes long or has no network."),
        ["getting-started"] = new("quickstart", "## 1. Add the package", "The package is not in the project yet."),
        ["never-weaken-a-rule"] = new("skill", "## The rule that comes first", "A build is red and changing the rule would make it green."),
        ["proof-reuse"] = new("quickstart", "### Reusing proofs", "selvage.proofs.json appears or changes."),
        ["release"] = new("quickstart", "## 5. Release", "A person wants to approve rules or accept a release."),
        ["reporting"] = new("skill", "## When you are done", "The work is done and the user is to be told what is proven."),
        ["settings"] = new("quickstart", "### selvage.config", "Open rules are to be warnings."),
        ["signing"] = new("quickstart", "### Signing or rewriting the DLL", "The DLL is signed or changed after it was compiled."),
        ["what-can-be-proven"] = new("skill", "## What can be proven", "It is to be known which types, calls and statements a method with a rule may have."),
        ["when-to-use"] = new("skill", "## When to use it", "It is to be decided whether a method gets a rule."),
        ["writing-rules"] = new("skill", "## How to write a rule", "A rule is to be written."),
    };

    /// <summary>The section under the heading, up to the next one of the same or a higher level. Null if the document has no such heading.</summary>
    public static string? Read(Section section)
    {
        ArgumentNullException.ThrowIfNull(section);
        using var reader = new StreamReader(typeof(Guide).Assembly.GetManifestResourceStream(section.Document)!, Encoding.UTF8);
        var level = section.Heading.IndexOf(' ', StringComparison.Ordinal);
        var lines = new List<string>();
        var isCode = false;
        while (reader.ReadLine() is { } line)
        {
            isCode ^= line.StartsWith("```", StringComparison.Ordinal);
            if (lines.Count > 0 && !isCode && line.StartsWith('#') && line.IndexOf(' ', StringComparison.Ordinal) is > 0 and var depth && depth <= level)
            {
                break;
            }

            if (lines.Count > 0 || line == section.Heading)
            {
                lines.Add(line);
            }
        }

        return lines.Count == 0 ? null : string.Join('\n', lines).TrimEnd();
    }
}
