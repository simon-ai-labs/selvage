using System.Text.RegularExpressions;

namespace Selvage.E2E.Tests;

/// <summary>The examples in docs/diagnostics.md whose code only a verification gives, with the real prover (issue 212). The others are bound in <c>DiagnosticExampleTests</c>.</summary>
[TestClass]
public sealed partial class ExplainTests
{
    [GeneratedRegex(@"^```csharp (fails|works)\r?\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Block();

    // issue 212
    [TestMethod]
    [DataRow(Codes.EmptyDomain)]
    [DataRow(Codes.UnsupportedExtraction)]
    [DataRow(Codes.Refuted)]
    [DataRow(Codes.ProofOpen)]
    public async Task ExampleGivesTheCodeOfItsSectionAndTheCorrectedOneIsProven(string code)
    {
        var blocks = Block().Matches(Explanations.Of(code)!.Text).Select(m => (Kind: m.Groups[1].Value, Text: m.Groups[2].Value)).ToList();
        CollectionAssert.AreEqual(new[] { "fails", "works" }, blocks.Select(b => b.Kind).ToArray());
        foreach (var (kind, text) in blocks)
        {
            var fixture = Fixture.Create("Example", $"using System;\nusing Selvage;\npublic static class Example\n{{\n{text}}}\n");
            var outDir = fixture.NewOut();
            var run = await fixture.RunAsync("verify", outDir, "--format", kind == "fails" ? "msbuild" : "text");
            var result = E2E.ReadResult(outDir).Results.Single();
            Assert.AreEqual(kind == "fails" ? code : "SEL0000", result.Code, kind + run);
            Assert.AreEqual(kind == "fails", run.Out.Contains("Selvage: Explanations: " + Frontend.Binding.SelDiagnostics.HelpLink(code), StringComparison.Ordinal), run.ToString());
        }
    }

    // issue 212
    [TestMethod]
    public async Task OutputForAReaderNamesTheCommandAndNotTheLink()
    {
        var fixture = Fixture.Create("Example", Sources.Open);
        var run = await fixture.RunAsync("verify", fixture.NewOut());
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual("Explanations: selvage explain SEL3001", run.Out.TrimEnd().Split('\n')[^1].TrimEnd());
    }
}
