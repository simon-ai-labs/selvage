using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Selvage.Frontend.Ir;

namespace Selvage.Tests;

/// <summary>The questions about the conditions of a loop, and what their answers say (issue 215). That Lean answers them is in <c>LoopRuleTests</c>.</summary>
[TestClass]
public sealed class LoopQuestionsTests
{
    private const string Source = "class C { void M() {\nwhile (a) { X(b); X(c); X(d); }\nwhile (e) { X(f); }\n} }";

    private static IReadOnlyList<IrLoop> Loops()
    {
        var loops = CSharpSyntaxTree.ParseText(Source, path: "Fees.cs").GetRoot().DescendantNodes().OfType<WhileStatementSyntax>();
        return loops.Select(l =>
        {
            var clauses = l.DescendantNodes().OfType<ArgumentSyntax>().Select(a => a.Expression.GetLocation()).ToList();
            return new IrLoop([], [], IrExpr.Bool(true), IrExpr.Bool(true)) { Place = l.GetFirstToken().GetLocation(), InvariantPlaces = clauses.SkipLast(1).ToList(), MeasurePlace = clauses[^1] };
        }).ToList();
    }

    private static string Show(OpenLoop open) => $"{open.Loop.Line} {open.Part} {open.Clause?.Text}";

    // issue 215
    [TestMethod]
    public void EveryLoopHasItsPartsInOrderAndOnlyTheFirstOneHasCodeBeforeIt()
    {
        CollectionAssert.AreEqual(new[] { "0 Before", "0 Start", "0 Body", "0 Kept", "0 Bound", "0 Falls", "1 Start", "1 Body", "1 Kept", "1 Bound", "1 Falls" },
            LoopQuestions.Of(2).Select(q => $"{q.Loop} {q.Part}").ToArray());
        Assert.IsEmpty(LoopQuestions.Of(0));
    }

    // issue 215
    [TestMethod]
    [DataRow(LoopPart.Before, "2 Before ")]
    [DataRow(LoopPart.Start, "2 Start b and c")]
    [DataRow(LoopPart.Body, "2 Body ")]
    [DataRow(LoopPart.Kept, "2 Kept b and c")]
    [DataRow(LoopPart.Bound, "2 Bound d")]
    [DataRow(LoopPart.Falls, "2 Falls d")]
    public void FirstOpenPartOfALoopIsNamedWithItsClause(LoopPart part, string expected)
    {
        var questions = LoopQuestions.Of(2);
        // This part and all later ones of the first loop are open, the second loop is shown.
        var open = LoopQuestions.Open(Loops(), questions, questions.Select(q => q.Loop == 1 || q.Part < part).ToList());
        Assert.AreEqual(expected, Show(open.Single()));
        Assert.AreEqual("Fees.cs", open[0].Loop.File);
    }

    // issue 215
    [TestMethod]
    public void EachLoopIsNamedOnceAndAShownOneNot()
    {
        var questions = LoopQuestions.Of(2);
        CollectionAssert.AreEqual(new[] { "2 Start b and c", "3 Start " }, LoopQuestions.Open(Loops(), questions, questions.Select(_ => false).Select((_, i) => i == 0).ToList()).Select(Show).ToArray());
        CollectionAssert.AreEqual(new[] { "3 Falls f" }, LoopQuestions.Open(Loops(), questions, questions.Select(q => q != questions[^1]).ToList()).Select(Show).ToArray());
        Assert.IsEmpty(LoopQuestions.Open(Loops(), questions, questions.Select(_ => true).ToList()));
    }

    // issue 215
    [TestMethod]
    public void QuestionsReplaceTheRequiredTheoremAndStateTheContractOfTheRule()
    {
        const string Hull = "import Selvage.Program\nnamespace SelvageGenerated.R1\ndef contract := 1\nset_option maxHeartbeats 1000000 in\ntheorem required : contract.Obligation Extracted.body := by\n  sel_outcomes 9 loops\nend SelvageGenerated.R1\n";
        var questions = LoopQuestions.Of(1);
        var text = LoopQuestions.Text(Hull, "R1", false, 9, questions);
        Assert.DoesNotContain("theorem required", text);
        Assert.AreEqual(questions.Count, text.Split(" := by sel_part\n").Length - 1);
        Assert.AreEqual(text.Split("maxHeartbeats").Length - 1, questions.Count);
        StringAssert.Contains(text, "theorem loop0_kept : Program.PartHolds SelvageGenerated.R1.contract [] SelvageGenerated.R1.loops SelvageGenerated.R1.Extracted.body 9 Program.Part.kept 0 := by sel_part\n");
        foreach (var question in questions)
        {
            StringAssert.Contains(text, LeanRunner.Asking(LoopQuestions.Theorem("R1", question), LoopQuestions.Statement("R1", false, 9, question)));
        }

        StringAssert.Contains(LoopQuestions.Statement("R1", true, 9, questions[0]), " SelvageGenerated.R1.asked ");
    }
}
