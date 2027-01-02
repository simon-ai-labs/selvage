namespace Selvage.E2E.Tests;

/// <summary>The skill for AI assistants tells them how to write rules, so what it shows has to be proven by the current toolchain.</summary>
[TestClass]
public sealed partial class SkillTests
{
    [GeneratedRegex("```csharp\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Example();

    [TestMethod]
    public async Task EveryRuleTheSkillShowsIsProven()
    {
        var text = File.ReadAllText(Path.Combine(E2E.RepoRoot, "pack", "skills", "selvage", "SKILL.md")).ReplaceLineEndings("\n");
        var examples = Example().Matches(text).Select(m => m.Groups[1].Value.Replace("using Selvage;\n", "", StringComparison.Ordinal))
            .Where(e => e.Contains("[Verify", StringComparison.Ordinal)).ToList();
        var types = examples.Select((e, i) => e.Contains("class ", StringComparison.Ordinal) ? e : $"public static class Example{i}\n{{\n{e}}}\n");
        var fixture = Fixture.Create("Skill", "using System;\nusing System.Collections.Generic;\nusing System.Linq;\nusing Selvage;\n\nnamespace Skill;\n\n" + string.Join("\n", types));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        CollectionAssert.AreEquivalent(new[] { "MayPay", "Sum", "Collect", "First", "FirstAbove", "TryWithdraw", "Wallet (constructor)", "Available", "Decide" }, results.Select(r => r.Title).ToArray());
        Assert.IsTrue(results.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    // issue 221
    [TestMethod]
    public void EveryEntryOfTheTableHasACase()
    {
        var lines = File.ReadAllLines(Path.Combine(E2E.RepoRoot, "pack", "skills", "selvage", "SKILL.md"));
        var start = Array.IndexOf(lines, "| | Works | Does not work |");
        Assert.IsGreaterThan(0, start);
        var rows = lines.Skip(start + 2).TakeWhile(line => line.StartsWith('|'))
            .Select(line => line[2..^2].Split(" | ", StringSplitOptions.None)).ToDictionary(c => c[0], StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(rows.Keys.ToList(), SkillTable.Cases.Select(c => c.Row).Distinct().ToList());
        foreach (var (row, cells) in rows)
        {
            Assert.HasCount(3, cells, row);
            foreach (var works in new[] { true, false })
            {
                var cell = cells[works ? 1 : 2];
                var cases = SkillTable.Cases.Where(c => c.Row == row && c.Works == works);
                foreach (var entry in cases.Select(c => c.Entry).Distinct().OrderByDescending(e => e.Length))
                {
                    var index = cell.IndexOf(entry, StringComparison.Ordinal);
                    Assert.IsGreaterThanOrEqualTo(0, index, $"{row} / {(works ? "Works" : "Does not work")} lacks {entry}");
                    cell = cell.Remove(index, entry.Length);
                }

                var remaining = cell.Trim(' ', ',', ';', '.');
                Assert.AreEqual("", remaining, $"{row} / {(works ? "Works" : "Does not work")} has no case for {remaining}");
            }
        }
    }

    // issue 221
    [TestMethod]
    public Task EveryEntryThatWorksIsProven() => VerifyEntries(true);

    // issue 221
    [TestMethod]
    public async Task NoEntryThatDoesNotWorkIsProven()
    {
        await VerifyRejected([.. SkillTable.Cases.Where(c => !c.Works && c.Rejected && !c.Alone)]);
        await VerifyEntries(false);
        foreach (var alone in SkillTable.Cases.Where(c => c.Alone))
        {
            await (alone.Rejected ? VerifyRejected([alone]) : VerifyEntries(false, alone));
        }
    }

    private static async Task VerifyRejected(List<SkillCase> rejected)
    {
        var fixture = Project(rejected);
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreNotEqual(0, run.ExitCode, run.All);
        Assert.DoesNotContain("error CS", run.All);
        foreach (var (i, entry) in rejected.Index())
        {
            Assert.Contains(line => line.Contains($"Code.cs({i + 2},", StringComparison.Ordinal)
                && line.Contains("error SEL10", StringComparison.Ordinal), run.All.Split('\n'), $"{entry} expected a binding diagnostic on line {i + 2}.\n{run.All}");
        }
    }

    // One source line per case. A separate namespace keeps all helper types local to the example.
    private static Fixture Project(List<SkillCase> cases)
    {
        Assert.IsNotEmpty(cases);
        const string imports = "using System; using System.Collections.Generic; using System.Collections.Immutable; using System.Globalization; using System.Linq; using System.Numerics; using Selvage;\n";
        return Fixture.Create("SkillCases", imports + string.Join('\n', cases.Select((c, i) =>
            $"namespace Case{i} {{ public class C {{ {c.Member.ReplaceLineEndings(" ")} }} }}")));
    }

    private static async Task VerifyEntries(bool works, SkillCase? alone = null)
    {
        var cases = alone is not null ? [alone] : SkillTable.Cases.Where(c => c.Works == works && !c.Rejected && !c.Alone).ToList();
        var fixture = Project(cases);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output, "--format", "msbuild");
        var bound = await ContractProject.BindAsync(fixture.ProjectPath, "Release", CancellationToken.None);
        Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
        var results = E2E.ReadResult(output).Results.ToDictionary(r => r.Rule, StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var (i, entry) in cases.Index())
        {
            var rule = bound.CodeRules.SingleOrDefault(r => r.Line == i + 2);
            Assert.IsNotNull(rule, entry.ToString());
            Assert.IsTrue(results.TryGetValue(rule.Id, out var result), entry.ToString());
            if (works ? result.Status != ResultStatus.Proven : result.Status is not (ResultStatus.Unsupported or ResultStatus.Unknown))
            {
                failures.Add($"{entry} was {result.Status}: {result.Code} {result.Reason}");
            }
        }

        Assert.IsEmpty(failures, string.Join("\n", failures));
        Assert.HasCount(cases.Count, results);
        Assert.AreEqual(works ? ExitCodes.Fulfilled : ExitCodes.Open, run.ExitCode, run.All);
    }
}
