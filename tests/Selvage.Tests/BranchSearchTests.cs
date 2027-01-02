using Selvage.Backend.Lean;
using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>The search for branches that are never taken, with several rules in one process (issue 461). Lean is a stand-in that prints the file it gets, so each question holds its answer.</summary>
[TestClass]
public sealed class BranchSearchTests
{
    /// <summary>The report of Lean about one block. If it is reached, the file has no theorem about it.</summary>
    private static string Said(string rule, int block, bool never)
    {
        var name = $"{rule}.unreached{block}";
        string[] messages = never
            ? [EvidenceSamples.Message("information", 1, $"{name} : S {name}"), EvidenceSamples.Message("information", 2, $"'{name}' does not depend on any axioms"), EvidenceSamples.Message("information", 3, $"The kernel holds {name}")]
            : [EvidenceSamples.Message("error", 1, $"Unknown identifier `{name}`"), EvidenceSamples.Message("error", 2, $"Unknown constant `{name}`")];
        return string.Join('\n', messages) + "\n";
    }

    private static BranchQuestion Question(string rule, string answers, params int[] blocks)
        => new(blocks, answers, [.. blocks.Select(b => ($"{rule}.unreached{b}", $"S {rule}.unreached{b}"))]);

    private static async Task<string> AskAsync(FakeTool tool, LeanBudget budget, params BranchQuestion[] questions)
    {
        var file = Path.Combine(tool.Home, "hints.lean");
        var answers = await new BranchSearch(tool.Runner(), tool.Home, [], budget).AskAsync(questions, file, default);
        Assert.IsFalse(File.Exists(file));
        return string.Join(' ', answers.Select(a => a is null ? "none" : $"[{string.Join(',', a)}]"));
    }

    // issue 461
    [TestMethod]
    public async Task EveryRuleGetsItsOwnBlocksFromTheSharedAnswer()
    {
        using var tool = new FakeTool().Echoes();
        var first = Said("A", 2, never: true) + Said("A", 5, never: false) + Said("A", 7, never: true);
        var second = Said("B", 2, never: false);

        Assert.AreEqual("[2,7] [] [9]", await AskAsync(tool, new LeanBudget(60_000), Question("A", first, 2, 5, 7), Question("B", second, 2), Question("C", Said("C", 9, never: true), 9)));
        Assert.AreEqual(first + "\n" + second + "\n" + Said("C", 9, never: true), tool.Questions, "One process.");
    }

    // issue 461
    [TestMethod]
    public async Task QuestionsWithoutAnAnswerAreAskedAloneAndTheFirstOfThemLast()
    {
        using var tool = new FakeTool().Echoes();
        const string slow = "{\"severity\": \"information\", \"data\": \"slow\"}\n", lost = "{\"severity\": \"information\", \"data\": \"lost\"}\n";
        var good = Said("A", 2, never: true);
        // The second has an answer to one of its two blocks only.
        var half = Said("B", 3, never: true) + slow;

        Assert.AreEqual("[2] [3] []", await AskAsync(tool, new LeanBudget(60_000), Question("A", good, 2), Question("B", half, 3, 4), Question("C", lost, 5)));
        Assert.AreEqual(good + "\n" + half + "\n" + lost + lost + half, tool.Questions);
    }

    // issue 461: the evidence of such a rule says that nobody asked, and the next build makes up for it
    [TestMethod]
    public async Task WithoutTimeOnlyTheUnansweredOnesAreLeftOut()
    {
        using (var tool = new FakeTool().Echoes())
        {
            var budget = new LeanBudget(60_000, clock: () => tool.WasAsked ? 60_000 : 0);
            Assert.AreEqual("[2] none []", await AskAsync(tool, budget, Question("A", Said("A", 2, never: true), 2), Question("B", "", 3), Question("C", Said("C", 4, never: false), 4)));
            Assert.AreEqual(Said("A", 2, never: true) + "\n\n" + Said("C", 4, never: false), tool.Questions, "Without time no process is started.");
        }

        using var never = new FakeTool().Echoes();
        Assert.AreEqual("none", await AskAsync(never, new LeanBudget(0), Question("A", Said("A", 2, never: true), 2)));
        Assert.IsFalse(never.WasAsked);
    }

    // issue 461
    [TestMethod]
    public async Task RuleWithoutABranchNeedsNoProcess()
    {
        using var tool = new FakeTool().Echoes();
        Assert.AreEqual("[]", await AskAsync(tool, new LeanBudget(60_000), Question("A", "not asked")));
        Assert.IsFalse(tool.WasAsked);
        Assert.AreEqual("[] [2]", await AskAsync(tool, new LeanBudget(60_000), Question("A", "not asked"), Question("B", Said("B", 2, never: true), 2)));
        Assert.AreEqual(Said("B", 2, never: true), tool.Questions);
    }

    // issue 461
    [TestMethod]
    [DataRow(5, 2, "0,2,4 1,3")]
    [DataRow(3, 4, "0 1 2")]
    [DataRow(4, 1, "0,1,2,3")]
    [DataRow(0, 4, "")]
    public void ThereIsAGroupForEachPlaceAndNoneIsEmpty(int rules, int places, string expected)
        => Assert.AreEqual(expected, string.Join(' ', BranchSearch.Groups([.. Enumerable.Range(0, rules)], places).Select(g => string.Join(',', g))));
}
