using Selvage.Frontend.Emit;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// The conditions of the loops of an open rule, asked about one by one (<c>Selvage.Program.PartHolds</c>), so that the message names the one to look at (issue 215).
/// The rule is open before the first question and stays open whatever the answers are.
/// </summary>
public static class LoopQuestions
{
    /// <param name="Loop">Its position in the source text, from 0.</param>
    public sealed record Question(int Loop, LoopPart Part);

    /// <summary>
    /// For every loop the parts in the order in which a person checks them. What lies between two loops belongs to the pass of the first one, so only the first
    /// has a <see cref="LoopPart.Before"/>.
    /// </summary>
    public static IReadOnlyList<Question> Of(int loops)
        => (from loop in Enumerable.Range(0, loops) from part in Enum.GetValues<LoopPart>() where loop == 0 || part != LoopPart.Before select new Question(loop, part)).ToList();

    /// <summary>The proof file of the rule with one theorem for each question in place of the required one.</summary>
    /// <param name="asks">Whether the rule names exceptions.</param>
    public static string Text(string hull, string rule, bool asks, int fuel, IReadOnlyList<Question> questions)
    {
        ArgumentNullException.ThrowIfNull(hull);
        ArgumentNullException.ThrowIfNull(questions);
        var sb = new StringBuilder(LeanEmitter.BeforeTheorem(hull));
        foreach (var question in questions)
        {
            // As much as for the proof: what is given up here would be named as open.
            sb.Append("set_option maxHeartbeats 1000000 in\n").Append("theorem ").Append(Name(question)).Append(" : ").Append(Statement(rule, asks, fuel, question)).Append(" := by sel_part\n");
        }

        sb.Append("end ").Append(Space(rule)).Append("\n\n");
        foreach (var question in questions)
        {
            sb.Append(LeanRunner.Asking(Theorem(rule, question), Statement(rule, asks, fuel, question)));
        }

        return sb.ToString();
    }

    public static string Theorem(string rule, Question question) => Space(rule) + "." + Name(question);

    /// <summary>As Lean prints it where the namespace <c>Selvage</c> is open.</summary>
    public static string Statement(string rule, bool asks, int fuel, Question question)
        => string.Create(CultureInfo.InvariantCulture, $"Program.PartHolds {Space(rule)}.contract {(asks ? Space(rule) + ".asked" : "[]")} {Space(rule)}.loops {Space(rule)}.Extracted.body {fuel} Program.Part.{Lower(question.Part)} {question.Loop}");

    /// <summary>The first open part of each loop, with the clause it is about.</summary>
    public static List<OpenLoop> Open(IReadOnlyList<IrLoop> loops, IReadOnlyList<Question> questions, IReadOnlyList<bool> shown)
    {
        ArgumentNullException.ThrowIfNull(loops);
        return questions.Where((_, i) => !shown[i]).GroupBy(q => q.Loop).Select(g => g.First()).Select(q => new OpenLoop(Place(loops[q.Loop].Place!), q.Part, Clause(loops[q.Loop], q.Part))).ToList();
    }

    private static SourcePlace? Clause(IrLoop loop, LoopPart part)
    {
        if (part is LoopPart.Bound or LoopPart.Falls)
        {
            return loop.MeasurePlace is { } measure ? Place(measure) : null;
        }

        // Several clauses are one condition for the proof.
        return part is LoopPart.Start or LoopPart.Kept && loop.InvariantPlaces.Count > 0
            ? Place(loop.InvariantPlaces[0]) with { Text = string.Join(" and ", loop.InvariantPlaces.Select(p => SourceTrace.At(p).Text)) } : null;
    }

    private static SourcePlace Place(Location location)
    {
        var at = SourceTrace.At(location);
        return new SourcePlace(at.File, at.Line, at.Column, at.Text);
    }

    [Verify]
    private static string Space(string rule)
    {
        Spec.Ensures((string r) => r == "SelvageGenerated." + rule);

        return LeanEmitter.GeneratedNamespace + "." + rule;
    }

    private static string Name(Question question) => string.Create(CultureInfo.InvariantCulture, $"loop{question.Loop}_{Lower(question.Part)}");

    private static string Lower(LoopPart part) => part.ToString().ToLowerInvariant();
}
