namespace Selvage.Tests;

/// <summary>What is said about branches and checks of a proven method: which places are asked about and which of the answers are reported.</summary>
[TestClass]
public sealed class HintsTests
{
    private static ProgramInstruction Core(int offset, CilOp op, long operand = 0) => new(offset, ProgramOp.Core, op, operand, [], offset + 1);
    private static ProgramInstruction Other(int offset, ProgramOp op, params int[] targets) => new(offset, op, default, 0, targets, offset + 1);
    private static ProgramMethod Method(params ProgramInstruction[] code) => new(1, 1, true, false, [ProgramKind.Int32], ProgramKind.Int32, 0, [], [], new ProgramCode(8, code), "M");

    /// <summary>if (a) { if (b) return; return; } throw; the nested branch is at 4.</summary>
    private static readonly ProgramMethod Nested = Method(
        Core(0, CilOp.Ldarg), Core(1, CilOp.Brfalse, 8), Core(2, CilOp.Ldarg), Core(3, CilOp.Brtrue, 6),
        Core(4, CilOp.Ldarg), Core(5, CilOp.Ret), Core(6, CilOp.Ldarg), Core(7, CilOp.Ret), Other(8, ProgramOp.Ldnull), Other(9, ProgramOp.Throw));

    private static Hints.Block Place(int offset, bool whole = true, int? line = null) => new(offset, new SourcePlace("a.cs", line ?? offset, 1, ""), whole);

    [TestMethod]
    public void OnlyBranchesThatReturnAreAskedAbout()
    {
        CollectionAssert.AreEqual(new[] { 2, 4, 6 }, Hints.Branches(Nested).ToList(), "A guard that throws is unreachable in every proven method.");
        var chosen = Method(Core(0, CilOp.Ldarg), Other(1, ProgramOp.Switch, 4, 4), Core(2, CilOp.Ldarg), Core(3, CilOp.Ret), Core(4, CilOp.Ldarg), Core(5, CilOp.Ret));
        CollectionAssert.AreEqual(new[] { 2, 4 }, Hints.Branches(chosen).ToList());
        Assert.IsEmpty(Hints.Branches(Method(Core(0, CilOp.Ldarg), Core(1, CilOp.Br, 2), Core(2, CilOp.Ret))));
    }

    [TestMethod]
    public void WhatFollowsFromAnUnreachedBranchIsNotRepeated()
    {
        CollectionAssert.AreEqual(new[] { 2 }, Hints.Outermost(Nested, [2, 4, 6]).ToList());
        CollectionAssert.AreEqual(new[] { 6 }, Hints.Outermost(Nested, [6]).ToList());
    }

    [TestMethod]
    public void MessageNamesThePlaceAndTheReason()
    {
        var hints = Hints.Of(Nested, [6], o => Place(o, whole: false), restricted: true);
        Assert.AreEqual(new Hint("SEL5001", new SourcePlace("a.cs", 6, 1, ""), "One branch of this statement is never taken under Spec.Requires."), hints.Single());
        Assert.AreEqual("This statement is never reached for any input.", Hints.Of(Nested, [6], o => Place(o), restricted: false).Single().Text);
        Assert.IsEmpty(Hints.Of(Nested, [6], _ => null, restricted: true), "Without a place there is nothing to point at.");
        Assert.IsEmpty(Hints.Of(Nested, [], o => Place(o), restricted: true));
    }

    [TestMethod]
    public void CheckedOperationsAreNamedOnceForTheMethod()
    {
        var method = Method(Core(0, CilOp.Ldarg), Core(1, CilOp.AddOvf), Core(2, CilOp.Add), Core(3, CilOp.MulOvf), Other(4, ProgramOp.ConvOvf), Core(5, CilOp.Ret));
        CollectionAssert.AreEqual(new[] { 1, 3, 4 }, Hints.Checked(method).ToList());
        var hint = Hints.Of(method, [], o => Place(o, line: o == 4 ? 9 : 7), restricted: true).Single();
        Assert.AreEqual("SEL5002", hint.Code);
        Assert.AreEqual(7, hint.Place.Line);
        StringAssert.EndsWith(hint.Text, "Lines: 7, 9.");
    }

    [TestMethod]
    public void HintIsShownWithoutInfluenceOnTheRelease()
    {
        var rule = new RuleResult { Rule = "R", Status = ResultStatus.Proven, Code = "SEL0000", Reason = "r", Hints = [new Hint("SEL5001", new SourcePlace("a.cs", 3, 1, ""), "Never.")] };
        var text = Reports.Console(new ResultDocument { Schema = ResultDocument.SchemaId, CatalogVersion = "c", Profile = "p", Released = true, Results = [rule] });
        StringAssert.Contains(text, "Hint SEL5001: a.cs:3: Never.");
        StringAssert.Contains(text, "Release: yes.");
    }

    [TestMethod]
    public void WithoutAReadableDllThereAreNoPlaces() => Assert.IsNull(Hints.Places(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), 0x06000001)(0));

    private const string Hull = "import Selvage.Program\nnamespace SelvageGenerated.R\nset_option maxHeartbeats 1000000 in\ntheorem required : x := by\n  sel_program 9\n";

    [TestMethod]
    public void QuestionsNameTheInputsAndEveryBlock()
    {
        var text = Hints.Questions(Hull, "R", 7, [2, 5], 9, cases: false, [["1", "true"], ["-3", "false"]]);
        StringAssert.Contains(text, "\nsel_never 7 9 \"1 true;-3 false\" [2, 5]\nend SelvageGenerated.R\n");
        StringAssert.Contains(text, "#print axioms SelvageGenerated.R.unreached5\n");
        Assert.IsFalse(text.Contains("theorem required", StringComparison.Ordinal), "The proof of the rule is not made again.");
        Assert.IsFalse(text.Contains("set_option", StringComparison.Ordinal), "The limit belongs to the proof.");
        StringAssert.Contains(Hints.Questions(Hull, "R", 7, [2], 9, cases: true, []), "\nsel_never 7 9 \"\" cases [2]\n");
    }

    [TestMethod]
    [DataRow(256, "0;1;2;", "254;255\"", DisplayName = "as many as are run")]
    [DataRow(512, "0;2;4;", "508;510\"", DisplayName = "twice as many: every second one")]
    public void ManyInputsAreTakenEvenly(int count, string first, string last)
    {
        var text = Hints.Questions(Hull, "R", 7, [2], 9, cases: false, Enumerable.Range(0, count).Select(i => (IReadOnlyList<string>)[i.ToString(System.Globalization.CultureInfo.InvariantCulture)]).ToList());
        StringAssert.Contains(text, "\"" + first);
        StringAssert.Contains(text, last);
        Assert.AreEqual(255, text.Count(c => c == ';'));
    }
}
