namespace Selvage.Cli.Answers;

/// <summary>One rule of the last result.</summary>
public sealed record RuleAnswer
{
    public required string Rule { get; init; }
    public required string Method { get; init; }
    public required ResultStatus Status { get; init; }

    /// <summary>The diagnostic; absent for a rule that is proven.</summary>
    public string? Code { get; init; }

    public ForecastPlace? Place { get; init; }
    public IReadOnlyList<NamedInput>? Input { get; init; }
    public string? Actual { get; init; }
    public string? Expected { get; init; }
    public ViolatedClause? Violated { get; init; }

    /// <summary>What the build says about it.</summary>
    public string? Reason { get; init; }
}

/// <summary>What the last verification said.</summary>
public sealed record ResultAnswer : Answer
{
    public const string ToolName = "selvage_result";

    /// <summary>The verdict about the project. Absent if the result is outdated: then there is none about the current files.</summary>
    [JsonPropertyOrder(-6)]
    public ResultStatus? Status { get; init; }

    public required bool Outdated { get; init; }

    public string? OutdatedReason { get; init; }

    public string? Configuration { get; init; }

    /// <summary>The number of rules with each status, before any filter.</summary>
    public required IReadOnlyDictionary<string, int> Totals { get; init; }

    public required int Matching { get; init; }

    public required IReadOnlyList<RuleAnswer> Rules { get; init; }

    public string? Cursor { get; init; }

    /// <summary>Errors outside a single rule.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <param name="directory">The directory of the project. Places and texts name files below it.</param>
    public static ResultAnswer Of(LastResult last, string directory, string? rule = null, ResultStatus? status = null, int limit = Pages.DefaultLimit, string? cursor = null)
    {
        ArgumentNullException.ThrowIfNull(last);
        var all = last.Document.Results.Select(r => Rule(r, last.Explanations.GetValueOrDefault(r.Rule), directory))
            .OrderByDescending(r => ReleaseDecisions.ExitCode(r.Status) == ExitCodes.TechnicalError).ThenByDescending(r => r.Status == ResultStatus.Refuted).ThenBy(r => r.Status == ResultStatus.Proven)
            .ThenBy(r => r.Place?.File, StringComparer.Ordinal).ThenBy(r => r.Place?.Line).ThenBy(r => r.Rule, StringComparer.Ordinal).ToList();
        var matching = all.Where(r => (rule is null || r.Rule == rule || r.Method == rule) && (status is null || r.Status == status)).ToList();
        var (_, page, next) = Pages.Cut(matching, cursor, limit);
        var isOutdated = last.Outdated is not null;
        return new ResultAnswer
        {
            Tool = ToolName, Scope = AnswerScope.Project, Status = isOutdated ? null : last.Status, Outdated = isOutdated, OutdatedReason = last.Outdated is null ? null : Local(last.Outdated, directory),
            ExitCode = isOutdated ? ReleaseDecisions.Worse(ExitCodes.Open, ReleaseDecisions.ExitCode(last.Status)) : ReleaseDecisions.ExitCode(last.Status), Configuration = last.Configuration,
            Totals = Enum.GetValues<ResultStatus>().ToDictionary(s => s.ToString(), s => all.Count(r => r.Status == s), StringComparer.Ordinal), Matching = matching.Count, Rules = page, Cursor = next,
            Problems = [.. last.Document.Problems.Select(p => Local(p, directory))], Notes = [.. last.Document.Notes.Select(n => Local(n, directory))],
            Summary = isOutdated ? "The last result is not about the current files. Build again." : Summarise(last),
            Next = isOutdated ? new NextStep(NextKind.RunBuild, "Run dotnet build; only it says what holds now.") : NextFor(last.Status),
        };
    }

    private static string Summarise(LastResult last)
    {
        var count = last.Document.Results.Count;
        return last.Status switch
        {
            ResultStatus.Proven => $"All {count} rules are proven for the build {last.Configuration}.",
            ResultStatus.Error => "The rules could not be checked.",
            _ => $"{last.Document.Results.Count(r => r.Status != ResultStatus.Proven)} of {count} rules are not proven.",
        };
    }

    private static NextStep NextFor(ResultStatus status) => status switch
    {
        ResultStatus.Proven => new NextStep(NextKind.PersonApproves, "A person reads the rules and records them with selvage approve. That they say what the business means is not proven."),
        ResultStatus.Refuted => new NextStep(NextKind.CorrectCode, "Follow the input through the code. Normally the code is wrong and not the rule."),
        ResultStatus.Unknown => new NextStep(NextKind.SplitMethod, "Read which clause and path are open. Move the hard part into a method of its own and prove the decision that remains."),
        ResultStatus.Unsupported => new NextStep(NextKind.SplitMethod, "Move the call or type that is outside out of the method and pass its result in."),
        _ => new NextStep(NextKind.AskUser, "This is about the setup or the evidence and not about the code. Report the message."),
    };

    private static RuleAnswer Rule(RuleResult result, RuleExplanation? explained, string directory) => new()
    {
        Rule = result.Rule,
        Method = explained?.Title ?? result.Title ?? result.Rule,
        Status = result.Status,
        Code = result.Status == ResultStatus.Proven ? null : result.Code,
        Place = explained?.Place is { } place ? place with { File = ForecastPlace.Relative(directory, place.File) } : null,
        Input = explained?.Input,
        Actual = explained?.Actual,
        Expected = explained?.Expected,
        Violated = explained?.Violated is { } clause ? clause with { File = ForecastPlace.Relative(directory, clause.File) } : null,
        Reason = result.Status == ResultStatus.Proven ? null : Local(result.Reason, directory),
    };

    /// <summary>A message without the directory of the project, which can hold the name of the user.</summary>
    private static string Local(string text, string directory) => text.Replace(Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar, "", StringComparison.Ordinal);
}
