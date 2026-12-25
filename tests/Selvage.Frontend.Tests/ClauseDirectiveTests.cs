extern alias analyzers;


namespace Selvage.Frontend.Tests;

/// <summary>
/// A directive inside a clause: the condition is the one the compiler reads there, also with symbols that hold only in this file.
/// In the clauses <c>#</c> stands at the start of its own line. GIVEN is a symbol of the project, STRICT one that a file defines.
/// </summary>
[TestClass]
public sealed class ClauseDirectiveTests
{
    private const string Lambda = "Spec.Ensures((int r) => ";

    private static string Source(string clauses, string head = "") => $$"""
        {{head}}
        using Selvage;
        public static class T
        {
            private const int Low = 0;
            private static int F(int a) => a;
            [Verify]
            public static int M(int x)
            {
                {{clauses}}
                return x;
            }
        }
        """;

    private static CSharpCompilation Compile(string source) => TestSources.Compile(source, symbols: ["GIVEN"]);

    private static ImmutableArray<Diagnostic> Analyze(Compilation compilation)
        => compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();

    /// <summary>Precondition and postcondition as bound. Neither the build nor the editor reports anything.</summary>
    private static string Bound(Compilation compilation)
    {
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.IsEmpty(Analyze(compilation));
        var rule = result.Rules.Single().Rule;
        var text = new StringBuilder();
        foreach (var condition in new[] { rule.Requires ?? IrExpr.Bool(true), rule.Ensures })
        {
            IrJsonWriter.WriteExpr(text, condition);
            text.Append('\n');
        }

        return text.ToString();
    }

    private static void Same(string plain, string clauses, string head = "")
        => Assert.AreEqual(Bound(Compile(Source(plain))), Bound(Compile(Source(clauses, head))));

    [TestMethod]
    [DataRow("r >= 0 && r == x && r <= 100", "r >= 0\n#if STRICT\n&& r == x\n#endif\n&& r <= 100", DisplayName = "defined in the file")]
    [DataRow("r >= 0 && r == x && r <= 100", "r >= Low\n#if STRICT\n&& r == x\n#endif\n&& r <= 100", DisplayName = "defined in the file, with a constant before the directive")]
    [DataRow("r == x && r >= 0", "r == x\n#if STRICT\n&& r >= Low\n#endif", DisplayName = "a constant after the directive")]
    [DataRow("r >= 0 && r <= 100", "r >= 0\n#if !STRICT\n|| true\n#endif\n&& r <= 100", DisplayName = "switched off by the file")]
    [DataRow("r >= 0 && r <= 100", "r >= Low\n#if !STRICT\n|| true\n#endif\n&& r <= 100", DisplayName = "switched off by the file, with a constant")]
    [DataRow("r >= 0 && r <= 100", "r >= 0\n#if GIVEN\n|| true\n#endif\n&& r <= 100", DisplayName = "undefined in the file")]
    [DataRow("r >= 0 && r == x", "r >= 0\n#if STRICT\n&& r == x\n#else\n|| true\n#endif", DisplayName = "else, first part")]
    [DataRow("r >= 0 && r == x", "r >= 0\n#if GIVEN\n|| true\n#else\n&& r == x\n#endif", DisplayName = "else, second part")]
    [DataRow("r >= 0 && r == x", "r >= 0\n#if GIVEN\n|| true\n#elif STRICT\n&& r == x\n#else\n|| false\n#endif", DisplayName = "elif")]
    [DataRow("r >= 0 && r == x", "r >= 0\n#if STRICT\n#if GIVEN\n|| true\n#endif\n&& r == x // STRICT\n#endif", DisplayName = "nested, next to a comment")]
    [DataRow("r == x && r <= 100", "\n#if STRICT\nr == x &&\n#endif\nr <= 100", DisplayName = "directly after the arrow")]
    [DataRow("r <= 100 && r == x", "r <= 100\n#if STRICT\n&& r == x\n#endif\n", DisplayName = "directly before the closing parenthesis")]
    [DataRow("r == x", "\n#if STRICT\nr == x\n#else\ntrue\n#endif\n", DisplayName = "around the whole condition")]
    [DataRow("r <= 100 && r == x", "r <= (\n#if STRICT\n100\n#else\n200\n#endif\n) && r == x", DisplayName = "around a number")]
    [DataRow("r >= 0 && r <= 100", "r >= 0\n#if !STRICT\nthis isn't C#\n#error off\n#endif\n&& r <= 100", DisplayName = "switched-off text that is no C#")]
    public void ConditionIsTheOneTheCompilerReads(string plain, string condition)
        => Same(Lambda + plain + ");", Lambda + condition + "\n);", "#define STRICT\n#undef GIVEN");

    [TestMethod]
    public void PreconditionIsTheOneTheCompilerReads()
    {
        const string post = " Spec.Ensures((int r) => r == x);";
        Same("Spec.Requires(x >= 0 && x <= 100);" + post, "Spec.Requires(x >= 0\n#if STRICT\n&& x <= 100\n#endif\n);" + post, "#define STRICT");
        Same("Spec.Requires(x >= 0);" + post, "Spec.Requires(\n#if !STRICT\nx <= 100 &&\n#endif\nx >= 0);" + post, "#define STRICT");
        Same("Spec.Requires(x >= 0 && x <= 100);" + post, "Spec.Requires(x >= Low\n#if GIVEN\n|| true\n#endif\n&& x <= 100);" + post, "#undef GIVEN");
    }

    [TestMethod]
    public void StateAndStepAreTheOnesTheCompilerReads()
    {
        string Workflow(string state, string step, string head) => head + """

            using Selvage;
            public static class T
            {
                [Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]
                public static int M(int state, int action)
                {
            """ + "Spec.State((int s) => " + state + "); Spec.Step(" + step + "); return state; } }";

        Assert.AreEqual(Bound(Compile(Workflow("s != 3 && s != 2", "state == 1 ? 0 : state", ""))),
            Bound(Compile(Workflow("s != 3\n#if STRICT\n&& s != 2\n#endif\n", "\n#if STRICT\nstate == 1 ? 0 :\n#endif\nstate", "#define STRICT"))));
    }

    [TestMethod]
    [DataRow("r >= 0 && r == x && r <= 100", "r >= 0\n#if GIVEN\n&& r == x\n#endif\n&& r <= 100", DisplayName = "a symbol of the project")]
    [DataRow("r >= 0 && r <= 100", "r >= 0\n#if !GIVEN\n|| true\n#endif\n&& r <= 100", DisplayName = "the negation of a symbol of the project")]
    [DataRow("r >= 0 && r == x && r <= 100", "r >= 0\n#region equal\n&& r == x\n#endregion\n&& r <= 100", DisplayName = "a region")]
    [DataRow("r >= 0 && r == x", "\n#region positive\nr >= Low\n#endregion\n&& r == x", DisplayName = "a region directly after the arrow")]
    [DataRow("r >= 0 && r == x", "r >= 0\n#pragma warning disable CS0168\n&& r == x\n#pragma warning restore CS0168\n", DisplayName = "a pragma")]
    [DataRow("r >= 0 && r == x", "r >= 0\n#nullable enable\n#line 7 \"Other.cs\"\n&& r == x\n#line default\n", DisplayName = "directives about lines and null")]
    public void OtherDirectivesKeepTheCondition(string plain, string condition) => Same(Lambda + plain + ");", Lambda + condition + "\n);");

    [TestMethod]
    public void DirectiveAroundWholeClausesChoosesTheClause()
    {
        const string clauses = "\n#if STRICT\nSpec.Ensures((int r) => r == x);\n#else\nSpec.Ensures((int r) => r >= 0);\n#endif\n";
        Same("Spec.Ensures((int r) => r == x);", clauses, "#define STRICT");
        Same("Spec.Ensures((int r) => r >= 0);", clauses);
    }

    [TestMethod]
    public void WarningSwitchedOffInsideAClauseIsNoErrorOfTheProject()
    {
        // CS1718: a comparison with itself. The project treats warnings as errors.
        const string clause = "Spec.Ensures((int r) => r == x\n#pragma warning disable CS1718\n&& x == x);";
        var compilation = Compile(Source(clause));
        var strict = compilation.WithOptions(compilation.Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error));
        Assert.IsFalse(strict.GetDiagnostics().Any(d => d.Id == "CS1718"));
        Assert.AreEqual(Bound(Compile(Source("Spec.Ensures((int r) => r == x && x == x);"))), Bound(strict));
    }

    [TestMethod]
    [DataRow("r >= 0\n#if STRICT\n&& r == x\n#endif\n&& r <= F(x)", DisplayName = "after the directives")]
    [DataRow("r >= Low\n#if STRICT\n&& r <= F(x)\n#endif\n&& r >= 0", DisplayName = "between them, with a constant")]
    public void DiagnosticPointsAtThePlaceInTheSource(string condition)
    {
        var compilation = Compile(Source(Lambda + condition + "\n);", "#define STRICT"));
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1002", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "F(x)");
        TestSources.AssertAt(Analyze(compilation).Single(), "F(x)");
    }

    [TestMethod]
    public void GeneratedPositionsBehindADirectiveBelongToTheSamePlaceInTheSource()
    {
        const string condition = "r >= 0\n#if STRICT\n&& r == x\n#else\n&& false\n#endif\n&& r <= 100";
        Location Mapped(string clause, string at)
        {
            var lowering = AttributeContracts.Lower(Compile(Source(Lambda + clause + ");", "#define STRICT")), d => Assert.Fail(d.ToString()));
            var text = lowering.Tree!.ToString();
            Assert.IsFalse(text.Contains("STRICT", StringComparison.Ordinal), text);
            return lowering.Map(Location.Create(lowering.Tree, new TextSpan(text.IndexOf(at, StringComparison.Ordinal), at.Length)));
        }

        TestSources.AssertAt(Mapped(condition, "r == x"), "r == x");
        TestSources.AssertAt(Mapped(condition, "r <= 100"), "r <= 100");
        // With a constant replaced by its value the positions differ, and the whole clause is meant.
        var named = condition.Replace(">= 0", ">= Low");
        TestSources.AssertAt(Mapped(named, "r == x"), named);
    }
}
