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

    // issue 471
    /// <summary>The analyzer drops what it does not announce. The descriptors are found by reflection, so a new one is asked for without a change here.</summary>
    [TestMethod]
    public void AnalyzerAnnouncesEveryDiagnosticOfTheBinder()
    {
        var made = typeof(Selvage.Frontend.Binding.SelDiagnostics).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Select(f => f.GetValue(null)).OfType<DiagnosticDescriptor>().Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();
        Assert.IsGreaterThan(15, made.Length);
        CollectionAssert.AreEqual(made, new analyzers::Selvage.Analyzers.ContractAnalyzer().SupportedDiagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray());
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

    private const string OldLanguage = """
        using System;
        using Selvage;
        public sealed class Account
        {
            private long balance;
            [Verify] public void Deposit(long amount)
            {
                Spec.Requires(amount > 0L && amount <= 9L && balance >= 0L && balance <= 9L);
                Spec.Ensures(() => balance == checked(Spec.Old(balance) + amount));
                balance += amount;
            }
            [Verify] public static bool Same(Account a, string b, int? c)
            {
                Spec.Throws<ArgumentNullException>(a == null);
                Spec.Ensures((bool r) => r == (b == "x" && c == 1));
                if (a == null) throw new ArgumentNullException(nameof(a));
                return b == "x" && c == 1;
            }
            [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1)] public static int Next(int state, int action)
            {
                Spec.Step(state == 0 ? 1 : state);
                return state == 0 ? 1 : state;
            }
        }
        """;

    /// <summary>C# 7.3 is the default for netstandard2.0. A library for it and for net11.0 has its rules in one source, and the analyzer runs in both builds.</summary>
    [TestMethod]
    [DataRow(LanguageVersion.CSharp7_3)]
    [DataRow(LanguageVersion.CSharp8)]
    [DataRow(LanguageVersion.Latest)]
    public void RulesAreReadInTheLanguageOfTheProject(LanguageVersion language)
    {
        var compilation = TestSources.Compile(OldLanguage, language: language);

        Assert.IsEmpty(InProject(compilation));
        var bound = Selvage.Frontend.Binding.ContractBinder.Bind(compilation);
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        Assert.HasCount(3, bound.Rules);

        var call = InProject(TestSources.Compile(OldLanguage.Replace("(b == \"x\" && c == 1)", "(Math.Abs(1) == 1)", StringComparison.Ordinal), language: language));
        TestSources.AssertAt(TestSources.Single(call, "SEL1002"), "Math.Abs(1)");
        Assert.HasCount(1, call);
    }

    private static ImmutableArray<Diagnostic> InProject(Compilation compilation)
        => compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
}
