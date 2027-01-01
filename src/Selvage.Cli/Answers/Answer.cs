namespace Selvage.Cli.Answers;

/// <summary>What an answer is about.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<AnswerScope>))]
public enum AnswerScope
{
    None,
    Method,
    Project,
}

/// <summary>What to do next. The list is closed; that a rule is made weaker is not in it.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<NextKind>))]
public enum NextKind
{
    AddPackage,
    AskUser,
    ChangeProject,
    CorrectCode,
    CorrectContract,
    InstallLean,
    PersonApproves,
    RunBuild,
    SplitMethod,
    WriteRule,
}

/// <summary>One next step.</summary>
public sealed record NextStep(NextKind Kind, string Text);

/// <summary>
/// What every answer in JSON has (<c>selvage.answer/1</c>). An answer never decides a release, so <see cref="Release"/> has one value, and there is no field for success: an answer with a
/// verdict has a status, any other one has none.
/// </summary>
public abstract record Answer
{
    public const string SchemaName = "selvage.answer/1";

    [JsonPropertyOrder(-9)]
    public string Schema { get; init; } = SchemaName;

    /// <summary>The name of the tool that gives the answer to an assistant.</summary>
    [JsonPropertyOrder(-8)]
    public required string Tool { get; init; }

    [JsonPropertyOrder(-7)]
    public required AnswerScope Scope { get; init; }

    [JsonPropertyOrder(-5)]
    public int ExitCode { get; init; }

    [JsonPropertyOrder(-4)]
    public string Release { get; init; } = "notDecided";

    /// <summary>One sentence for a person. Of the code it names at most a method.</summary>
    [JsonPropertyOrder(-3)]
    public required string Summary { get; init; }

    [JsonPropertyOrder(8)]
    public NextStep? Next { get; init; }

    /// <summary>What only the user or the requirement can answer.</summary>
    [JsonPropertyOrder(9)]
    public IReadOnlyList<string> AskUser { get; init; } = [];
}

/// <summary>The question could not be answered.</summary>
public sealed record ProblemAnswer : Answer
{
    /// <summary>The diagnostic.</summary>
    public required string Code { get; init; }

    public required string Problem { get; init; }
}
