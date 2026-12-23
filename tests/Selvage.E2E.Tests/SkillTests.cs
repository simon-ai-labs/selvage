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
        var fixture = Fixture.Create("Skill", "using System;\nusing Selvage;\n\nnamespace Skill;\n\n" + string.Join("\n", types));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        CollectionAssert.AreEquivalent(new[] { "MayPay", "Sum", "TryWithdraw", "Decide" }, results.Select(r => r.Title).ToArray());
        Assert.IsTrue(results.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }
}
