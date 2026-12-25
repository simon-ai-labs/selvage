extern alias analyzers;

namespace Selvage.Frontend.Tests;

/// <summary>Issue 250: a rule written with <c>Verify.For</c> is one of a contract project of its own and is never dropped without a word.</summary>
[TestClass]
public sealed class ContractChainTests
{
    private const string Marked = """
        public static class Marked
        {
            [Selvage.Verify] public static long Id(long x) { Selvage.Spec.Ensures((long r) => r == x); return x; }
        }

        """;

    /// <summary>Uses of the entry point; the comment names what is reported.</summary>
    private const string Chains = """
        using Selvage.Contracts;
        using static Selvage.Contracts.Verify;
        using Entry = Selvage.Contracts.Verify;

        public static class Calc
        {
            public static long Twice(long a) => a * 2L;
        }

        public static class Rules
        {
            public static readonly IRule Written = Verify.For<long, long>(Calc.Twice)
                .Rule("C01")
                .Ensures((a, r) => r == a);
            public static readonly IRule Imported = For<long, long>(Calc.Twice).Rule("C02").Ensures((a, r) => r == a);
            public static readonly IRule Full = global::Selvage.Contracts.Verify.For<long, long>(Calc.Twice).Rule("C03").Ensures((a, r) => r == a);
            public static readonly object Unfinished = Entry.For<long, long>(Calc.Twice);
            public static readonly System.Func<System.Func<long, long>, MethodTarget<long, long>> Group = Selvage.Contracts.Verify.For<long, long>;
        }

        """;

    private static readonly (int Line, string Text)[] Places =
    [
        (12, "Verify.For<long, long>"),
        (15, "For<long, long>"),
        (16, "global::Selvage.Contracts.Verify.For<long, long>"),
        (17, "Entry.For<long, long>"),
        (18, "Selvage.Contracts.Verify.For<long, long>"),
    ];

    private static (int Line, string Text)[] At(IEnumerable<Diagnostic> diagnostics)
        => diagnostics.Where(d => d.Id == "SEL1017").OrderBy(d => d.Location.SourceSpan.Start)
            .Select(d => (d.Location.GetLineSpan().StartLinePosition.Line + 1, d.Location.SourceTree!.ToString().Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)))
            .ToArray();

    private static ImmutableArray<Diagnostic> Analyze(Compilation compilation)
        => compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();

    [TestMethod]
    public void ChainNextToAMarkedMethodIsReportedAtEveryPlace()
    {
        var compilation = TestSources.Compile(Chains + Marked);

        var result = ContractBinder.Bind(compilation);

        CollectionAssert.AreEqual(Places, At(result.Diagnostics), TestSources.Show(result.Diagnostics));
        Assert.HasCount(Places.Length, result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.IsTrue(result.Diagnostics.All(d => d.Severity == DiagnosticSeverity.Error));
        StringAssert.Contains(result.Diagnostics[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture), "with [Verify] and Spec.Ensures; a rule written with Verify.For is never proven, in no project");
        CollectionAssert.AreEqual(Places, At(Analyze(compilation)), "The editor says the same at the same place.");
    }

    [TestMethod]
    public void ChainInAnotherFileThanTheMarkedMethodIsReported()
    {
        var compilation = TestSources.Compile(Marked).AddSyntaxTrees(CSharpSyntaxTree.ParseText(Chains, path: "Rules.cs"));

        var reported = ContractBinder.Bind(compilation).Diagnostics;

        CollectionAssert.AreEqual(Places, At(reported));
        Assert.IsTrue(reported.All(d => d.Location.SourceTree!.FilePath == "Rules.cs"));
    }

    [TestMethod]
    public void ContractProjectOfItsOwnIsBoundWithoutADiagnostic()
    {
        var compilation = TestSources.Compile(Chains);

        var result = ContractBinder.Bind(compilation);

        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        CollectionAssert.AreEqual(new[] { "C01", "C02", "C03" }, result.Rules.Select(r => r.Rule.Id).ToArray());
        CollectionAssert.AreEqual(Places, At(result.Chains), "Who reads the project with --project has to refuse them.");
        Assert.IsEmpty(Analyze(compilation), "The analyzer cannot know how the project is read.");
    }

    [TestMethod]
    public void OtherMembersOfThatNameAreNoRules()
    {
        var result = ContractBinder.Bind(TestSources.Compile("""
            public static class Verify
            {
                public static long For(long x) => x;
            }

            public static class Uses
            {
                /// <summary><see cref="Selvage.Contracts.Verify.For{T1, TResult}"/></summary>
                public const string Name = nameof(Selvage.Contracts.Verify.For);
                public static readonly long Own = Verify.For(1L);
                public static readonly System.Func<string, bool> Neighbour = Selvage.Contracts.RuleId.IsValid;
                private static readonly long For = 1L;
                public static long Field => For;
            }

            """ + Marked));

        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.IsEmpty(result.Chains);
        Assert.HasCount(1, result.Rules);
    }
}
