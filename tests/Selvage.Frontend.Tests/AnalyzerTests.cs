extern alias analyzers;


namespace Selvage.Frontend.Tests;

/// <summary>LS-15: the analyzer reports the same codes at the same location as the CLI.</summary>
[TestClass]
public sealed class AnalyzerTests
{
    private static ImmutableArray<Diagnostic> Analyze(string rule)
    {
        var compilation = TestCompilation.Create(TestCompilation.Wrap(rule));
        var withAnalyzers = compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]);
        return withAnalyzers.GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
    }

    [TestMethod]
    public void ValidRuleProducesNoDiagnostic()
        => Assert.IsEmpty(Analyze("""
            Verify.For<long, long, long>(Calc.Diff).Rule("R01")
                .Requires((a, b) => a >= b && b >= 0L)
                .Ensures((a, b, r) => r == checked(a - b))
            """));

    [TestMethod]
    public void MethodCallInContractIsReportedInTheEditor()
    {
        var diagnostics = Analyze("""
            Verify.For<long, long, long>(Calc.Diff).Rule("R01")
                .Ensures((a, b, r) => r == System.Math.Abs(a))
            """);
        Assert.IsTrue(diagnostics.Any(d => d.Id == "SEL1002"), string.Join(", ", diagnostics.Select(d => d.Id)));
        Assert.IsTrue(diagnostics.All(d => d.Location.IsInSource && d.Severity == DiagnosticSeverity.Error));
    }

    [TestMethod]
    public void AnalyzerAndBinderAgree()
    {
        const string rule = """
            Verify.For<long, long, long>(Calc.Diff).Rule("r-01")
                .Ensures((a, b, r) => r == a)
            """;
        var fromAnalyzer = Analyze(rule).Select(d => (d.Id, d.Location.GetLineSpan().StartLinePosition)).OrderBy(x => x).ToArray();
        var fromBinder = Selvage.Frontend.Binding.ContractBinder.Bind(TestCompilation.Create(TestCompilation.Wrap(rule))).Diagnostics
            .Select(d => (d.Id, d.Location.GetLineSpan().StartLinePosition)).OrderBy(x => x).ToArray();
        CollectionAssert.AreEqual(fromBinder, fromAnalyzer);
        Assert.AreNotEqual(0, fromBinder.Length);
    }

    /// <summary>The analyzer has the sources of the frontend in a DLL of its own; its links are the same.</summary>
    [TestMethod]
    public void AnalyzerLinksToTheSamePageAsTheBinder()
    {
        var supported = new analyzers::Selvage.Analyzers.ContractAnalyzer().SupportedDiagnostics;
        Assert.IsNotEmpty(supported);
        foreach (var descriptor in supported)
        {
            Assert.AreEqual(Selvage.Frontend.Binding.SelDiagnostics.HelpLink(descriptor.Id), descriptor.HelpLinkUri);
        }
    }
}
