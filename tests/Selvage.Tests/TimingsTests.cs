namespace Selvage.Tests;

// issue 191
[TestClass]
public sealed class TimingsTests
{
    private static RuleTiming Rule(string title, string proof, params PhaseTiming[] phases)
        => new(title.ToUpperInvariant(), title, proof, 0, phases.Sum(p => p.Ms), phases);

    private static TimingDocument Document(params RuleTiming[] rules) => new()
    {
        Run = "r", Profile = "p", SelvageVersion = "1", Workers = 3, TotalMs = 142_040, Rules = rules,
        Phases = [new(PhaseName.Load, 0, 2_100, 0), new(PhaseName.Rules, 2_100, 138_500, 9)],
    };

    // issue 168
    [TestMethod]
    public void WorkAfterTheProofsIsAddedToTheRule()
    {
        var proven = Rule("R", RuleTimings.Fresh, new PhaseTiming(PhaseName.Lean, 0, 40, 1), new PhaseTiming(PhaseName.Wait, 0, 5, 0)) with { StartMs = 0, Ms = 50, Why = "new" };
        var both = proven.Then(Rule("R", RuleTimings.Fresh, new PhaseTiming(PhaseName.Hints, 100, 7, 1), new PhaseTiming(PhaseName.Wait, 100, 3, 0)) with { StartMs = 100, Ms = 10 });
        Assert.AreEqual((0L, 60L, "new"), (both.StartMs, both.Ms, both.Why));
        CollectionAssert.AreEqual(new[] { new PhaseTiming(PhaseName.Lean, 0, 40, 1), new PhaseTiming(PhaseName.Wait, 0, 8, 0), new PhaseTiming(PhaseName.Hints, 100, 7, 1) }, both.Phases.ToArray());
    }

    // issue 461
    [TestMethod]
    public void RulesWithOneProcessShareItsTimeAndItIsCountedOnce()
    {
        var together = Rule("R", RuleTimings.Kept, new PhaseTiming(PhaseName.Hints, 100, 90, 2), new PhaseTiming(PhaseName.Wait, 100, 30, 0)) with { StartMs = 100, Ms = 120 };
        var parts = Enumerable.Range(0, 3).Select(i => together.Part(i, 3)).ToList();
        foreach (var (part, processes) in parts.Zip([2, 0, 0]))
        {
            Assert.AreEqual((100L, 40L), (part.StartMs, part.Ms));
            CollectionAssert.AreEqual(new[] { new PhaseTiming(PhaseName.Hints, 100, 30, processes), new PhaseTiming(PhaseName.Wait, 100, 10, 0) }, part.Phases.ToArray());
        }
    }

    [TestMethod]
    public void SummaryNamesTheSlowestRulesFirstAndTheirPhasesBySize()
    {
        var lines = Timings.Summary(Document(
            Rule("A.Short", RuleTimings.None, new PhaseTiming(PhaseName.Probe, 0, 200, 1)),
            Rule("B.Kept", RuleTimings.Kept),
            Rule("C.LongName", RuleTimings.Fresh, new PhaseTiming(PhaseName.Lean, 0, 17_600, 1), new PhaseTiming(PhaseName.Hints, 0, 54_200, 1))), "obj/timings.json");

        string[] expected =
        [
            "Time: 142.0 s with 3 workers, 3 rules, 1 proven again, 1 kept",
            "  load 2.1 s, rules 138.5 s",
            "  The slowest rules:",
            "    C.LongName    71.8 s   hints 54.2 s, lean 17.6 s",
            "    A.Short        0.2 s   probe 0.2 s",
            "  Details: obj/timings.json",
        ];
        CollectionAssert.AreEqual(expected, lines.ToList(), string.Join('\n', lines));
    }

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(10, 10)]
    [DataRow(11, 10)]
    public void SummaryNamesAtMostTenRules(int rules, int named)
    {
        var document = Document([.. Enumerable.Range(0, rules).Select(i => Rule($"R{i:D2}", RuleTimings.Fresh, new PhaseTiming(PhaseName.Lean, 0, 1_000, 1)))]);
        var lines = Timings.Summary(document, "f");
        Assert.AreEqual(named, lines.Count(l => l.StartsWith("    R", StringComparison.Ordinal)));
        Assert.AreEqual(named > 0, lines.Contains("  The slowest rules:"));
        Assert.DoesNotContain("R10", string.Join('\n', lines), "Of equal ones the first by their ID.");
    }

    [TestMethod]
    public void PhasesOfAKeptProofAreOnlyThoseOfANewDll()
    {
        var timings = new Timings();
        var same = timings.Rule();
        same.Phase(PhaseName.Extract).Dispose();
        Assert.IsEmpty(same.End("A", "a", fresh: false).Phases);

        var other = timings.Rule();
        other.Phase(PhaseName.Extract).Dispose();
        other.Phase(PhaseName.Probe).Dispose();
        var kept = other.End("A", "a", fresh: false);
        CollectionAssert.AreEqual(new[] { PhaseName.Extract, PhaseName.Probe }, kept.Phases.Select(p => p.Name).ToArray());
        Assert.AreEqual(RuleTimings.Kept, kept.Proof);

        var open = timings.Rule();
        open.Phase(PhaseName.Extract).Dispose();
        Assert.HasCount(1, open.End("A", "a", fresh: null).Phases);
        Assert.AreEqual(RuleTimings.None, open.End("A", "a", null).Proof);
        Assert.AreEqual(RuleTimings.Fresh, open.End("A", "a", true).Proof);
    }

    [TestMethod]
    public async Task ProcessesCountForThePhaseThatStartedThemAndThoseAroundIt()
    {
        using var tool = new FakeTool();
        async Task Start() => await ProcessRunner.RunAsync(tool.Executable, [], tool.Home, TimeSpan.FromMinutes(1), FakeTool.ExitCode(0));

        using var run = ProcessCount.Begin();
        await Start();
        int one, two;
        using (var inner = ProcessCount.Begin())
        {
            await Task.WhenAll(Start(), Start());
            two = inner.Count;
        }

        using (var inner = ProcessCount.Begin())
        {
            await Start();
            await ProcessRunner.RunAsync(Path.Combine(tool.Home, "nothing"), [], tool.Home, TimeSpan.FromMinutes(1));
            one = inner.Count;
        }

        await Start();
        Assert.AreEqual((2, 1, 5), (two, one, run.Count), "A program that is not there is no process.");
    }
}
