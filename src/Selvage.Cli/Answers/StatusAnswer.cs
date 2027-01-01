namespace Selvage.Cli.Answers;

/// <summary>What is known about a project without building it.</summary>
public sealed record ProjectFacts
{
    public IReadOnlyList<string> Frameworks { get; init; } = [];

    /// <summary>The package that verifies the project, and its version if the project names one.</summary>
    public string? Package { get; init; }

    public string? PackageVersion { get; init; }

    /// <summary>The settings of Selvage that the project makes.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The profile of the build, if the project has one.</summary>
    public string? Profile { get; init; }

    /// <summary>The project files in <c>SelvageProject</c>, whose rules are verified as well.</summary>
    public IReadOnlyList<string> RuleProjects { get; init; } = [];

    /// <summary>The SDK that a build in the directory of the project uses; null if there is none.</summary>
    public string? Sdk { get; init; }

    /// <summary>Why that SDK is refused.</summary>
    public string? SdkProblem { get; init; }

    public bool LeanInstalled { get; init; }

    /// <summary>The rules that a person approved; null if none are recorded.</summary>
    public int? ApprovedRules { get; init; }

    public LastResult? Last { get; init; }

    /// <summary>Why the last result or the approved rules cannot be read.</summary>
    public IReadOnlyList<string> Unreadable { get; init; } = [];
}

/// <summary>What is known about the last verification.</summary>
public sealed record LastSummary(ResultStatus? Status, bool Outdated, int Rules, string? Configuration);

/// <summary>Whether Selvage can be used in a project, what is set up, and one next step.</summary>
public sealed record StatusAnswer : Answer
{
    public const string ToolName = "selvage_status";

    /// <summary>The only framework that is verified.</summary>
    public const string Framework = "net11.0";

    public required bool Usable { get; init; }

    /// <summary>What prevents it.</summary>
    public required IReadOnlyList<string> Problems { get; init; }

    public required IReadOnlyList<string> Frameworks { get; init; }

    public string? Sdk { get; init; }

    public string? Package { get; init; }

    public string? PackageVersion { get; init; }

    public required string ToolVersion { get; init; }

    public required bool LeanInstalled { get; init; }

    public required IReadOnlyDictionary<string, string> Settings { get; init; }

    public int? ApprovedRules { get; init; }

    public LastSummary? LastResult { get; init; }

    public static StatusAnswer Of(ProjectFacts facts, string toolVersion)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var steps = Missing(facts, toolVersion).ToList();
        var last = facts.Last is { } l ? new LastSummary(l.Outdated is null ? l.Status : null, l.Outdated is not null, l.Document.Results.Count, l.Configuration) : null;
        var problems = steps.Select(s => s.Problem).Concat(facts.Unreadable).ToList();
        return new StatusAnswer
        {
            Tool = ToolName, Scope = AnswerScope.Project, Usable = steps.TrueForAll(s => !s.Prevents), Problems = problems, Frameworks = facts.Frameworks, Sdk = facts.Sdk, Package = facts.Package,
            PackageVersion = facts.PackageVersion, ToolVersion = toolVersion, LeanInstalled = facts.LeanInstalled, Settings = facts.Settings, ApprovedRules = facts.ApprovedRules, LastResult = last,
            Summary = problems.Count > 0 ? $"{(problems.Count == 1 ? "1 point is" : $"{problems.Count} points are")} open before the rules can be proven." : last is null ? "Selvage is set up. There is no result yet." : "Selvage is set up.",
            Next = steps.Count > 0 ? steps[0].Next : NextOf(facts, last),
        };
    }

    /// <summary>What is missing, in the order in which it has to be repaired.</summary>
    private static IEnumerable<(string Problem, bool Prevents, NextStep Next)> Missing(ProjectFacts facts, string toolVersion)
    {
        if (facts.Sdk is null || facts.SdkProblem is not null)
        {
            yield return (facts.SdkProblem ?? "No .NET SDK was found.", true, new NextStep(NextKind.ChangeProject, "Tell the user which .NET SDK is needed. Install it, or select it with a global.json."));
        }

        if (!facts.Frameworks.Contains(Framework, StringComparer.OrdinalIgnoreCase))
        {
            yield return ($"The project builds {(facts.Frameworks.Count == 0 ? "no named framework" : string.Join(", ", facts.Frameworks))}. Only {Framework} can be verified.", true,
                new NextStep(NextKind.AskUser, $"Ask the user whether the project may build {Framework}. Do not change the framework without their consent."));
        }

        if (facts.Package is null)
        {
            yield return ("The project does not reference Selvage.Build.", false, new NextStep(NextKind.AddPackage, "Run dotnet add package Selvage.Build in the directory of the project."));
        }
        else if (facts.PackageVersion is { } version && version != toolVersion)
        {
            yield return ($"The project uses {facts.Package} {version}, this tool is {toolVersion}.", false, new NextStep(NextKind.ChangeProject, $"Bring both to one version, for example with dotnet tool update selvage --version {version}."));
        }

        if (!facts.LeanInstalled)
        {
            yield return ("Lean is not installed yet.", false, new NextStep(NextKind.InstallLean, "Run selvage setup, or let the first build do it. It downloads about 1 GB."));
        }
    }

    private static NextStep NextOf(ProjectFacts facts, LastSummary? last) => last switch
    {
        null => new NextStep(NextKind.WriteRule, "Ask selvage candidates where a rule can stand, write one and run dotnet build. If there are rules already, run dotnet build."),
        { Outdated: true } => new NextStep(NextKind.RunBuild, "The last result is not about the current files. Run dotnet build."),
        { Status: ResultStatus.Proven } when facts.ApprovedRules is null => new NextStep(NextKind.PersonApproves, "All rules are proven, and none is recorded as approved. A person reads them and runs selvage approve."),
        { Status: ResultStatus.Proven } => new NextStep(NextKind.WriteRule, "All rules are proven. Ask selvage candidates where another one can stand."),
        _ => new NextStep(NextKind.CorrectCode, "Ask selvage result which rules are not proven, and why."),
    };
}
