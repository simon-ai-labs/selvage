namespace Selvage.Cli.Answers;

/// <summary>What is known about one method before it has a rule.</summary>
public sealed record MethodAnswer : Answer
{
    public const string ToolName = "selvage_method";

    public required string Method { get; init; }

    public required CandidateVerdict Verdict { get; init; }

    public required ForecastPlace Place { get; init; }

    /// <summary>Why no rule can stand here yet, in words of C#.</summary>
    public string? Reason { get; init; }

    public ForecastPlace? ReasonPlace { get; init; }

    /// <summary>What to change so that a rule can stand here.</summary>
    public string? Change { get; init; }

    public required MethodSignals Signals { get; init; }

    /// <summary>How the rule would probably be shown to hold; absent where none can stand.</summary>
    public LikelyStrategy? Strategy { get; init; }

    /// <summary>What a clause may name.</summary>
    public IReadOnlyList<ClauseName> MayName { get; init; } = [];

    /// <summary>The clauses with holes where the conditions belong; absent where no rule can stand or one stands already.</summary>
    public MethodFrame? Frame { get; init; }

    /// <summary>What is taken for granted and not checked.</summary>
    public IReadOnlyList<string> Assumed { get; init; } = [];
}
