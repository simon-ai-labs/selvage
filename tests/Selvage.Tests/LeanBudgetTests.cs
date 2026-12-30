using Selvage.Backend.Lean;

namespace Selvage.Tests;

// issue 203
/// <summary>The time the questions about an open rule share. The values are given; nothing here waits.</summary>
[TestClass]
public sealed class LeanBudgetTests
{
    // issue 168
    [TestMethod]
    public void ProcessesSideBySideShareTheTimeThatPasses()
    {
        var passed = 0L;
        var whole = new LeanBudget(100, clock: () => passed);
        var part = new LeanBudget(whole.Left / 2, whole);
        part.Spend(TimeSpan.FromMilliseconds(30));
        Assert.AreEqual((100L, 20L), (whole.Left, part.Left), "What a process took is not added to the time of the others.");
        passed = 90;
        Assert.AreEqual((10L, 10L), (whole.Left, part.Left), "Never more than there is altogether.");
        passed = 101;
        Assert.AreEqual((0L, 0L), (whole.Left, part.Left));
    }

    [TestMethod]
    [DataRow(225_000L, 0L, 225_000L, DisplayName = "nothing spent")]
    [DataRow(225_000L, 25_000L, 200_000L, DisplayName = "a part")]
    [DataRow(225_000L, 224_999L, 1L, DisplayName = "all but one")]
    [DataRow(225_000L, 225_000L, 0L, DisplayName = "all")]
    [DataRow(225_000L, long.MaxValue, 0L, DisplayName = "more than all")]
    [DataRow(0L, 0L, 0L, DisplayName = "nothing to spend")]
    public void WhatIsLeftIsNeverNegative(long budget, long spent, long expected) => Assert.AreEqual(expected, LeanBudget.Limit(budget, spent));

    [TestMethod]
    [DataRow(900, 225)]
    [DataRow(244, 61)]
    [DataRow(240, 60)]
    [DataRow(61, 60)]
    [DataRow(60, 60)]
    [DataRow(1, 1)]
    [DataRow(86_400, 21_600)]
    public void QuestionsHaveAQuarterAndAtLeastAMinuteButNoMoreThanTheProof(int timeout, int expected) => Assert.AreEqual(expected, LeanBudget.ForQuestions(timeout));

    [TestMethod]
    public void SharesOfTheRestAreEqualAndSpendTheWhole()
    {
        var budget = new LeanBudget(90_000);
        var first = budget.Share(3);
        Assert.AreEqual(30_000, first.Left);
        first.Spend(TimeSpan.FromSeconds(10));
        Assert.AreEqual(20_000, first.Left);
        Assert.AreEqual(80_000, budget.Left);
        Assert.AreEqual(40_000, budget.Share(2).Left);
        first.Spend(TimeSpan.FromSeconds(100));
        Assert.AreEqual(0, budget.Left);
        Assert.AreEqual(0, budget.Share(1).Left);
    }

    [TestMethod]
    public async Task WithoutTimeLeanIsNotStarted()
    {
        using var tool = new FakeTool().Prints("");
        var file = Path.Combine(tool.Home, "part.lean");
        var none = new LeanBudget(0);
        var answers = await tool.Runner().EachProvenAsync(tool.Home, file, 2, which => ("", [.. which.Select(i => ($"T{i}", "S"))]), [], budget: none);
        CollectionAssert.AreEqual(new[] { false, false }, answers.ToArray());
        Assert.IsEmpty(await tool.Runner().AskAsync(tool.Home, file, budget: none));
        Assert.IsFalse(tool.WasAsked);

        await tool.Runner().AskAsync(tool.Home, file, budget: new LeanBudget(60_000));
        Assert.IsTrue(tool.WasAsked, "With time it is.");
    }

    [TestMethod]
    public void RulesAtWorkAreNamedInOneLine()
    {
        var work = new RulesAtWork();
        Assert.IsNull(work.Line(30));
        using (work.Enter("Rules.Distance"))
        {
            using (work.Enter("Rules.Area"))
            {
                Assert.AreEqual("Selvage: still proving after 60 s: Rules.Area, Rules.Distance.", work.Line(60));
            }

            Assert.AreEqual("Selvage: still proving after 90 s: Rules.Distance.", work.Line(90));
        }

        Assert.IsNull(work.Line(120));
    }
}
