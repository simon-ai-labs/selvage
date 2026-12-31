namespace Selvage.Cli.Answers;

/// <summary>Something that is wrong with how a rule is written, or with the code around it.</summary>
public sealed record CheckFinding(string? Code, ForecastPlace? Place, string Message);

/// <summary>A rule that could be read.</summary>
public sealed record CheckedRule(string Rule, string Signature);

/// <summary>Whether the rules of a project are written correctly. It says nothing about whether they hold.</summary>
public sealed partial record CheckAnswer : Answer
{
    public const string ToolName = "selvage_check";

    public required IReadOnlyList<CheckFinding> Findings { get; init; }

    public required IReadOnlyList<CheckedRule> Rules { get; init; }

    public static CheckAnswer Of(BoundContracts contracts, string directory)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        var findings = contracts.Errors.Select(e => Read(e, directory)).ToList();
        var rules = contracts.Rules.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new CheckedRule(r.Key, r.Value.Target.Signature)).ToList();
        return new CheckAnswer
        {
            Tool = ToolName, Scope = AnswerScope.Project, ExitCode = findings.Count == 0 ? ExitCodes.Fulfilled : ExitCodes.TechnicalError, Findings = findings, Rules = rules,
            Summary = findings.Count > 0 ? $"{findings.Count} errors." : rules.Count == 0 ? "The project has no rule." : $"{rules.Count} rules are written correctly. Whether they hold is not said.",
            Next = findings.Count > 0 ? new NextStep(NextKind.CorrectContract, "Correct what the findings name. The meaning of the rule stays.")
                : rules.Count == 0 ? new NextStep(NextKind.WriteRule, "Ask selvage candidates where a rule can stand.") : new NextStep(NextKind.RunBuild, "Run dotnet build; it proves the rules."),
        };
    }

    /// <summary>The compiler writes <c>file(line,column): error CODE: message</c>. An error about the project has neither place nor always a code.</summary>
    private static CheckFinding Read(string error, string directory)
    {
        var match = Located().Match(error);
        if (match.Success)
        {
            return new CheckFinding(match.Groups[4].Value, new ForecastPlace(ForecastPlace.Relative(directory, match.Groups[1].Value), Number(2), Number(3)), match.Groups[5].Value);
        }

        var coded = Coded().Match(error);
        return coded.Success ? new CheckFinding(coded.Groups[1].Value, null, coded.Groups[2].Value) : new CheckFinding(null, null, error);

        int Number(int group) => int.Parse(match.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^(.+?)\(([0-9]+),([0-9]+)\): error ([A-Z]+[0-9]+): (.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Located();

    [GeneratedRegex(@"^(?:error )?([A-Z]+[0-9]+): (.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Coded();
}
