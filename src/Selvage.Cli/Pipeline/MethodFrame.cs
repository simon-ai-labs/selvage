namespace Selvage.Cli.Pipeline;

/// <summary>How a rule would probably be shown to hold. The rule itself can change it.</summary>
public sealed record LikelyStrategy(string Name, string Why);

/// <summary>The clauses that belong at the start of the body of a loop.</summary>
public sealed record LoopFrame(ForecastPlace Place, IReadOnlyList<string> Lines);

/// <summary>
/// The clauses of a rule with holes. A hole is written <c>&lt;&lt;condition: …&gt;&gt;</c> or <c>&lt;&lt;number: …&gt;&gt;</c>, which no C# compiler accepts, so that a hole nobody filled cannot be
/// taken for a rule. What belongs into it is never proposed: it comes from the requirement, and a condition taken from the body would repeat the defects of the code.
/// </summary>
/// <param name="Attribute">What stands before the method or the accessor.</param>
/// <param name="Lines">The first statements of the body.</param>
/// <param name="Note">What has to be rewritten before the lines fit, or null.</param>
public sealed record MethodFrame(string Attribute, IReadOnlyList<string> Lines, IReadOnlyList<LoopFrame> Loops, string? Note);
