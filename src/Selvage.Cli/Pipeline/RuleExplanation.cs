namespace Selvage.Cli.Pipeline;

/// <summary>An input by the name of the parameter. The value is a text: JSON readers lose digits of a long.</summary>
public sealed record NamedInput(string? Name, string Value);

/// <summary>The clause that an input violates.</summary>
/// <param name="Overflows">It does not hold because its own arithmetic overflows.</param>
public sealed record ViolatedClause(string Text, string File, int Line, int Column, bool Overflows);

/// <summary>
/// The outcome of one rule in terms of the source text: where, for which input, against which clause. The decision does not read it. The message of the build and the answer of
/// <c>selvage result</c> are both made from it, so that they say the same.
/// </summary>
public sealed record RuleExplanation
{
    public required string Rule { get; init; }

    /// <summary>The method as the developer knows it.</summary>
    public string? Title { get; init; }

    /// <summary>The return that the input reaches, otherwise the method. Null if the source text is not known.</summary>
    public ForecastPlace? Place { get; init; }

    public IReadOnlyList<NamedInput>? Input { get; init; }

    /// <summary>What the DLL does for it, as a verb with its object.</summary>
    public string? Actual { get; init; }

    public string? Expected { get; init; }

    public ViolatedClause? Violated { get; init; }

    /// <summary>For a workflow: the actions from the initial state to the input.</summary>
    public string? Sequence { get; init; }

    public static RuleExplanation Of(RuleResult result, CodeRule? source, bool isAboutObjects)
    {
        ArgumentNullException.ThrowIfNull(result);
        var explained = new RuleExplanation { Rule = result.Rule, Title = source?.Title ?? result.Title, Place = source is { File.Length: > 0 } ? new ForecastPlace(source.File, source.Line, source.Column) : null };
        if (result.Code is Codes.CallRefuted or Codes.CallOpen)
        {
            // The rule of the called method is not met, and the call is where that shows.
            var called = result.CallSite is { } at ? explained with { Place = new ForecastPlace(at.File, at.Line, at.Column) } : explained;
            return result.Counterexample is not { FailedPrecondition: { } failed } violation ? called : called with
            {
                Input = [.. violation.Args.Select((a, i) => source?.ParameterNames is { } given && i < given.Count ? new NamedInput(given[i], a) : Split(a))],
                Actual = $"violates the precondition of {failed}",
            };
        }

        if (result is not { Status: ResultStatus.Refuted, Counterexample: { } known } || (!isAboutObjects && source?.Trace is null))
        {
            return explained;
        }

        if (isAboutObjects)
        {
            return explained with
            {
                Input = [.. known.Args.Select(Split)],
                Actual = Counterexample.Does(known.Actual),
                Expected = known.Expected is { } wanted ? Counterexample.Wanted(wanted) : null,
                Violated = Clause(known),
                Place = known.Leaves is { } left ? new ForecastPlace(left.File, left.Line, left.Column) : explained.Place,
            };
        }

        // Explain at the source code: named inputs, the return reached, the violated postcondition.
        var trace = source!.Trace!;
        var names = trace.ParameterNames;
        var why = trace.Explain(known.Args, known.Actual);
        return explained with
        {
            Input = [.. known.Args.Select((a, i) => i < names.Count ? new NamedInput(names[i], trace.DisplayArgument(i, a)) : new NamedInput(null, a))],
            Actual = Counterexample.Does(trace.DisplayResult(known.Actual)),
            Expected = known.Violated is not null ? known.Expected is { } asked ? Counterexample.Wanted(asked) : null : why.Expected ?? known.Expected,
            Violated = known.Violated is not null ? Clause(known) : why.Clause is { } clause ? new ViolatedClause(clause.Text, clause.File, clause.Line, clause.Column, why.ClauseOverflows) : null,
            Sequence = why.Sequence,
            Place = why.Return is { } reached ? new ForecastPlace(reached.File, reached.Line, reached.Column) : explained.Place,
        };
    }

    /// <summary>The message of the build, or null if there is no input to speak about.</summary>
    /// <param name="subject">How the DLL is called.</param>
    public string? Message(string subject)
        => Input is null ? null : $"Input ({string.Join(", ", Input.Select(i => i.Name is null ? i.Value : i.Name + " = " + i.Value))}): {subject} {Actual}{(Expected is null ? "." : $", expected {Expected}.")}"
            + (Violated is not { } v ? "" : v.Overflows ? $" The clause {v.Text} in {v.File}({v.Line},{v.Column}) overflows for this input and therefore does not hold." : $" Violated: {v.Text} in {v.File}({v.Line},{v.Column}).")
            + (Sequence is null ? "" : $" Event sequence: {Sequence}.");

    private static ViolatedClause? Clause(Counterexample known) => known.Violated is { } v ? new ViolatedClause(v.Text, v.File, v.Line, v.Column, known.ClauseOverflows == true) : null;

    /// <summary>The input of a rule about objects is written <c>name = value</c>, and so are its fields.</summary>
    private static NamedInput Split(string argument)
        => argument.IndexOf(" = ", StringComparison.Ordinal) is > 0 and var at && argument.AsSpan(0, at).IndexOf('"') < 0 ? new NamedInput(argument[..at], argument[(at + 3)..]) : new NamedInput(null, argument);
}

/// <summary>What a run says about its rules in terms of the source text (explained.json). It belongs to the result with the same run and has no influence on a decision.</summary>
public sealed record ExplainedRun
{
    public const string FileName = "explained.json";
    public const string SchemaId = "selvage.explained/1";

    [JsonRequired] public string Schema { get; init; } = SchemaId;
    [JsonRequired] public string Run { get; init; } = "";

    /// <summary>The projects whose rules were verified, so that a result is not taken for that of another project in the same directory (issue 476). Null if an earlier version wrote it.</summary>
    public IReadOnlyList<string>? Projects { get; init; }

    [JsonRequired] public IReadOnlyList<RuleExplanation> Rules { get; init; } = [];
}
