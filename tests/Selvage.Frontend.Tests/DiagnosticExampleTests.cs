namespace Selvage.Frontend.Tests;

/// <summary>
/// The examples of docs/diagnostics.md, which <c>selvage explain</c> prints (issue 212). A block marked <c>fails</c> gives exactly the code of its section, one marked <c>works</c> nothing.
/// The codes of the proof need Lean: their examples run in <c>ExplainTests</c> of the end-to-end tests.
/// </summary>
[TestClass]
public sealed partial class DiagnosticExampleTests
{
    /// <summary>Codes of the binder that have no example. The list may only get shorter.</summary>
    private static readonly string[] WithoutExample = ["SEL1007", "SEL1008", "SEL1017"];

    /// <summary>The binder does not find these: the first needs an input, the others the DLL.</summary>
    private static readonly string[] OfTheProof = ["SEL1003", "SEL1101", "SEL2001", "SEL3001"];

    [GeneratedRegex(@"^### (SEL\d{4})\r?\n(.*?)(?=^##|\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Section();

    [GeneratedRegex(@"^```csharp (fails|works)\r?\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Block();

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Selvage.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        return root;
    }

    private static IEnumerable<object[]> Examples()
        => from Match section in Section().Matches(File.ReadAllText(Path.Combine(Root(), "docs", "diagnostics.md")))
           from Match block in Block().Matches(section.Groups[2].Value)
           select new object[] { section.Groups[1].Value, block.Groups[1].Value, block.Groups[2].Value };

    public static IEnumerable<object[]> OfTheBinder() => Examples().Where(e => !OfTheProof.Contains((string)e[0]));

    // issue 212
    [TestMethod]
    [DynamicData(nameof(OfTheBinder))]
    public void ExampleGivesTheCodeOfItsSectionAndTheCorrectedOneNothing(string code, string kind, string text)
    {
        var compilation = TestSources.Compile($"using System;\nusing Selvage;\npublic static class Example\n{{\n{text}}}\n");
        var result = ContractBinder.Bind(compilation);
        CollectionAssert.AreEqual(kind == "fails" ? new[] { code } : [], result.Diagnostics.Select(d => d.Id).ToArray(), TestSources.Show(result.Diagnostics));
        Assert.IsTrue(kind == "fails" || result.Rules.Count() == 1, "The corrected example has one rule.");
        TestSources.AssertEditorAgrees(compilation, result); // issue 471
    }

    // issue 212
    [TestMethod]
    public void EveryCodeOfTheBinderHasBothExamplesOrStandsOnTheList()
    {
        var kinds = Examples().ToLookup(e => (string)e[0], e => (string)e[1]);
        var codes = typeof(SelDiagnostics).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.GetValue(null)).OfType<DiagnosticDescriptor>().Select(d => d.Id).Concat(OfTheProof).Distinct().ToList();
        Assert.IsGreaterThan(15, codes.Count);
        foreach (var code in codes)
        {
            CollectionAssert.AreEqual(WithoutExample.Contains(code) ? [] : new[] { "fails", "works" }, kinds[code].ToArray(), code);
        }
    }
}
