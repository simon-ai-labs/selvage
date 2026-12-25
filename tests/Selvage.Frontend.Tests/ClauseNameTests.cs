extern alias analyzers;


namespace Selvage.Frontend.Tests;

/// <summary>
/// Names in Spec clauses mean what they mean in the user's source: what is not allowed is reported there,
/// what is allowed keeps its meaning in the lowered contract.
/// </summary>
[TestClass]
public sealed class ClauseNameTests
{
    private const string Transition = "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)] public static int Decide(int state, int action) ";

    /// <summary>A class with members of every kind, in a namespace, and one marked method.</summary>
    private static string Source(string method, string outside = "") => $$"""
        using Selvage;
        {{outside}}
        namespace N
        {
            using Num = System.Int32;
            public enum Color { Red, Green = 5 }
            public static class Limits { public const int Max = 9; public const short Small = 5; }
            public static class X
            {
                public static int G;
                private static int hidden;
                public static readonly int Fixed = 3;
                public static int P => 1;
                private static int Q { get; set; }
                public static int F(int a) => a + hidden;
                private static int H(int a) => a;
                private const int Own = -7;
                private const short OwnShort = 6;
                private const uint OwnUnsigned = 8;
                private const char Letter = 'A';
                private const string Text = "ab";
                private const double Ratio = 2.5;
                private enum Secret { None, One }
                public static class Inner { public const int K = 4; public static int G; public static int F(int a) => a; public static int P => 2; }
                {{method}}
            }
        }
        """;

    private static string Ensures(string condition, string outside = "")
        => Source("[Verify] public static int M(int a, Color c) { Spec.Ensures((int r) => " + condition + "); return a; }", outside);

    private static ImmutableArray<Diagnostic> Analyze(Compilation compilation)
        => compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();

    private static (string, Location)[] Places(IEnumerable<Diagnostic> diagnostics)
        => diagnostics.Select(d => (d.ToString(), Location.Create(d.Location.SourceTree!, d.Location.SourceSpan))).OrderBy(d => d.Item1, StringComparer.Ordinal).ToArray();

    /// <summary>The rule is not bound, and binder and analyzer report exactly these diagnostics.</summary>
    private static ImmutableArray<Diagnostic> Rejected(string source, params MetadataReference[] references)
    {
        var compilation = TestSources.Compile(source, references: references);
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules, "A rejected rule must not be bound.");
        Assert.IsNotEmpty(result.Diagnostics);
        CollectionAssert.AreEqual(Places(result.Diagnostics), Places(Analyze(compilation)), "The editor shows the same as the build.");
        return result.Diagnostics;
    }

    private static IrRule Bound(string source, params MetadataReference[] references)
    {
        var compilation = TestSources.Compile(source, references: references);
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.IsEmpty(Analyze(compilation));
        return result.Rules.Single().Rule;
    }

    private static string Json(IrExpr e)
    {
        var text = new System.Text.StringBuilder();
        IrJsonWriter.WriteExpr(text, e);
        return text.ToString();
    }

    private static void Same(IrExpr expected, IrExpr actual) => Assert.AreEqual(Json(expected), Json(actual));

    private static readonly IrExpr A = IrExpr.Param(0, IrType.Int32);
    private static readonly IrExpr R = IrExpr.Result(IrType.Int32);

    [TestMethod]
    [DataRow("F(a)", "SEL1002", "X.F(int)")]
    [DataRow("X.F(a)", "SEL1002", "X.F(int)")]
    [DataRow("N.X.F(a)", "SEL1002", "X.F(int)")]
    [DataRow("global::N.X.F(a)", "SEL1002", "X.F(int)")]
    [DataRow("H(a)", "SEL1002", "X.H(int)")]
    [DataRow("X.H(a)", "SEL1002", "X.H(int)")]
    [DataRow("Inner.F(a)", "SEL1002", "X.Inner.F(int)")]
    [DataRow("X.Inner.F(a)", "SEL1002", "X.Inner.F(int)")]
    [DataRow("System.Math.Abs(a)", "SEL1002", "Math.Abs(int)")]
    [DataRow("P", "SEL1002", "P")]
    [DataRow("X.P", "SEL1002", "X.P")]
    [DataRow("Q", "SEL1002", "Q")]
    [DataRow("Inner.P", "SEL1002", "Inner.P")]
    [DataRow("Text.Length", "SEL1002", "Text.Length")]
    [DataRow("G", "SEL1004", "G")]
    [DataRow("X.G", "SEL1004", "X.G")]
    [DataRow("N.X.G", "SEL1004", "N.X.G")]
    [DataRow("hidden", "SEL1004", "hidden")]
    [DataRow("X.hidden", "SEL1004", "X.hidden")]
    [DataRow("Fixed", "SEL1004", "Fixed")]
    [DataRow("Inner.G", "SEL1004", "Inner.G")]
    public void MemberInAClauseIsReportedOnceAtTheExpression(string expression, string id, string named)
    {
        var diagnostic = Rejected(Ensures("r == /**/" + expression)).Single();
        Assert.AreEqual(id, diagnostic.Id);
        TestSources.AssertAt(diagnostic, expression, Occurrence(Ensures("r == /**/" + expression), expression));
        StringAssert.Contains(diagnostic.GetMessage(), "'" + named + "'");
    }

    /// <summary>Which occurrence of the text is the one behind the marker comment.</summary>
    private static int Occurrence(string source, string expression)
    {
        var at = source.IndexOf("/**/", StringComparison.Ordinal) + 4;
        var count = 0;
        for (var i = source.IndexOf(expression, StringComparison.Ordinal); i < at; i = source.IndexOf(expression, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [TestMethod]
    [DataRow("Spec.Requires(MARK > 0); Spec.Step(state);")]
    [DataRow("Spec.State((int s) => s != MARK); Spec.Step(state);")]
    [DataRow("Spec.Step(MARK);")]
    [DataRow("Spec.Step(state); Spec.Ensures((int r) => r >= MARK);")]
    public void EveryClauseReportsMembersAtTheExpression(string clauses)
    {
        foreach (var (expression, id) in new[] { ("X.F(state)", "SEL1002"), ("X.P", "SEL1002"), ("X.G", "SEL1004") })
        {
            var diagnostic = Rejected(Source(Transition + "{ " + clauses.Replace("MARK", expression) + " return state; }")).Single();
            Assert.AreEqual(id, diagnostic.Id);
            TestSources.AssertAt(diagnostic, expression);
        }

        Bound(Source(Transition + "{ " + clauses.Replace("MARK", "Limits.Max") + " return state; }"));
    }

    [TestMethod]
    public void EveryClauseOfARuleIsReported()
    {
        var diagnostics = Rejected(Source(Transition + "{ Spec.Requires(X.F(state) > 0); Spec.State((int s) => s != X.G); Spec.Step(state << 1); return state; }"));
        CollectionAssert.AreEqual(new[] { "SEL1001", "SEL1002", "SEL1004" }, diagnostics.Select(d => d.Id).Order().ToArray());
        TestSources.AssertAt(TestSources.Single(diagnostics, "SEL1002"), "X.F(state)");
        TestSources.AssertAt(TestSources.Single(diagnostics, "SEL1004"), "X.G");
        TestSources.AssertAt(TestSources.Single(diagnostics, "SEL1001"), "state << 1");
    }

    [TestMethod]
    [DataRow("Own", -7)]
    [DataRow("X.Own", -7)]
    [DataRow("OwnShort", 6)]
    [DataRow("Letter", 65)]
    [DataRow("Limits.Max", 9)]
    [DataRow("Limits.Small", 5)]
    [DataRow("N.Limits.Small", 5)]
    [DataRow("Inner.K", 4)]
    [DataRow("byte.MaxValue", 255)]
    [DataRow("(int)OwnUnsigned", 8)]
    [DataRow("(int)Ratio", 2)]
    [DataRow("(int)Color.Green", 5)]
    [DataRow("(int)N.Color.Green", 5)]
    [DataRow("(int)default(Color)", 0)]
    [DataRow("(int)Secret.One", 1)]
    public void ConstantIsItsValueWhereverItIsDeclared(string expression, int value)
        => Same(Ir.Bin(IrOp.Eq, R, IrExpr.Int32(value)), Bound(Ensures("r == " + expression)).Ensures);

    [TestMethod]
    public void ConstantsKeepTheTypeOfTheirPosition()
    {
        Same(Ir.Bin(IrOp.Gt, IrExpr.Widen(A), IrExpr.Int64(8)), Bound(Ensures("a > OwnUnsigned")).Ensures);
        Same(Ir.Bin(IrOp.Eq, IrExpr.Param(1, IrType.Int32), IrExpr.Int32(5)), Bound(Ensures("c == Color.Green")).Ensures);
        Same(Ir.Bin(IrOp.Eq, IrExpr.Param(1, IrType.Int32), IrExpr.Int32(5)), Bound(Ensures("c == (Color)Limits.Small")).Ensures);
        Same(IrExpr.Bool(true), Bound(Ensures("Text == \"ab\"")).Ensures);
        Same(IrExpr.Bool(true), Bound(Ensures("nameof(a) == \"a\"")).Ensures);
    }

    /// <summary>A rule about a method on uint, whose class has a constant of every type that is narrower than int.</summary>
    private static IrRule Unsigned(string clauses) => Bound($$"""
        using Selvage;
        public static class T
        {
            private const short Small = 3;
            private const short Negative = -3;
            private const sbyte Tiny = 3;
            private const byte Octet = 3;
            private const ushort Wide = 3;
            private const char Letter = 'A';
            private const int Own = 3;
            private enum Secret : short { None, Three = 3 }
            [Verify] public static uint M(uint x) { const short here = 3; {{clauses}} return x; }
        }
        """);

    private static readonly IrExpr X = IrExpr.Param(0, IrType.UInt32);
    private static readonly IrExpr U = IrExpr.Result(IrType.UInt32);

    [TestMethod]
    [DataRow("Small", 3L)]
    [DataRow("T.Small", 3L)]
    [DataRow("(Small)", 3L)]
    [DataRow("Tiny", 3L)]
    [DataRow("here", 3L)]
    [DataRow("short.MaxValue", 32767L)]
    [DataRow("sbyte.MaxValue", 127L)]
    [DataRow("Negative", -3L)]
    [DataRow("short.MinValue", -32768L)]
    [DataRow("(short)Own", 3L)]
    [DataRow("(short)Secret.Three", 3L)]
    [DataRow("(sbyte)Letter", 65L)]
    [DataRow("(true ? Small : Tiny)", 3L)]
    public void UnsignedNumberAndSignedNarrowConstantMeetInLong(string constant, long value)
        => Same(Ir.Bin(IrOp.Ge, Ir.Sub(IrExpr.Widen(U), IrExpr.Int64(value)), IrExpr.Int64(0)), Unsigned("Spec.Ensures((uint r) => r - " + constant + " >= 0);").Ensures);

    [TestMethod]
    [DataRow("Octet", 3)]
    [DataRow("Wide", 3)]
    [DataRow("(Wide)", 3)]
    [DataRow("Letter", 65)]
    [DataRow("Own", 3)]
    [DataRow("byte.MaxValue", 255)]
    [DataRow("(byte)Secret.Three", 3)]
    [DataRow("+Small", 3)]
    [DataRow("(Small + Tiny)", 6)]
    public void UnsignedNumberAndAnyOtherConstantThatFitsStayUnsigned(string constant, int value)
    {
        var number = IrExpr.Const(IrType.UInt32, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Same(Ir.Bin(IrOp.Ge, Ir.Sub(U, number), IrExpr.Const(IrType.UInt32, "0")), Unsigned("Spec.Ensures((uint r) => r - " + constant + " >= 0);").Ensures);
    }

    [TestMethod]
    public void NarrowConstantKeepsItsTypeInEveryClause()
    {
        var rule = Unsigned("Spec.Requires(x - Small < 5); Spec.Ensures((uint r) => r == x - Small);");
        var difference = Ir.Sub(IrExpr.Widen(X), IrExpr.Int64(3));
        Same(Ir.Bin(IrOp.Lt, difference, IrExpr.Int64(5)), rule.Requires!);
        Same(Ir.Bin(IrOp.Eq, IrExpr.Widen(U), difference), rule.Ensures);
    }

    [TestMethod]
    [DataRow("Octet")]
    [DataRow("Wide")]
    public void ChoiceOfNarrowConstantsNextToAnUnsignedNumberIsReportedWhereItIsWritten(string constant)
    {
        // In C# the choice is a byte or a ushort and computed in uint; of two int constants it would be an int and computed in long.
        var choice = "x > 9u ? " + constant + " : " + constant;
        var source = "using Selvage; public static class T { const byte Octet = 3; const ushort Wide = 3; [Verify] public static uint M(uint x) { Spec.Ensures((uint r) => r - (" + choice + ") >= 0); return x; } }";
        var diagnostic = Rejected(source).Single();
        Assert.AreEqual("SEL1006", diagnostic.Id);
        TestSources.AssertAt(diagnostic, choice);
    }

    [TestMethod]
    public void TypeThatTheContractCannotNameIsReportedAtTheName()
    {
        var secret = Rejected(Ensures("(Secret)r == Secret.One")).Single();
        Assert.AreEqual("SEL1001", secret.Id);
        TestSources.AssertAt(secret, "Secret", occurrence: 1);

        var local = Rejected(Ensures("(Local)r == (Local)a", outside: "file enum Local { One }")).Single();
        Assert.AreEqual("SEL1001", local.Id);
        TestSources.AssertAt(local, "Local", occurrence: 1);

        Same(Ir.Bin(IrOp.Eq, R, A), Bound(Ensures("(Color)r == (Color)a")).Ensures);
    }

    [TestMethod]
    [DataRow("Spec.Ensures((int r) => r == Nope(a));", "Nope", "CS0103")]
    [DataRow("Spec.Ensures((int r) => r == Nope);", "Nope", "CS0103")]
    [DataRow("Spec.Ensures((int r) => r == X.Nope);", "Nope", "CS0117")]
    [DataRow("Spec.Requires(Nope); Spec.Ensures((int r) => r == a);", "Nope", "CS0103")]
    [DataRow("Spec.Requires(); Spec.Ensures((int r) => r == a);", "Requires", "CS7036")]
    [DataRow("Spec.Ensures(r => r == a);", "=>", "CS1593")]
    public void ClauseThatDoesNotCompileIsBlockedByTheErrorOfTheCompilerAlone(string clauses, string at, string id)
    {
        var compilation = TestSources.Compile(Source("[Verify] public static int M(int a) { " + clauses + " return a; }"), valid: false);
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
        // The common part of the source contains arrows of its own.
        var text = compilation.SyntaxTrees.Single().ToString();
        TestSources.AssertAt(diagnostic, at, at == "=>" ? text[..text.IndexOf(clauses, StringComparison.Ordinal)].Split("=>").Length - 1 : 0);
        Assert.IsEmpty(Analyze(compilation), "The editor and the build already show the error of the compiler.");
    }

    [TestMethod]
    public void UnknownNameInStateAndStepIsBlockedByTheErrorOfTheCompilerAlone()
    {
        foreach (var clauses in new[] { "Spec.State((int s) => s != Nope); Spec.Step(state);", "Spec.Step(Nope);" })
        {
            var result = ContractBinder.Bind(TestSources.Compile(Source(Transition + "{ " + clauses + " return state; }"), valid: false));
            Assert.IsEmpty(result.Rules);
            Assert.AreEqual("CS0103", result.Diagnostics.Single().Id);
            TestSources.AssertAt(result.Diagnostics.Single(), "Nope");
        }
    }

    [TestMethod]
    public void DynamicArgumentIsReportedAtTheArgument()
    {
        var diagnostic = Rejected(Source("[Verify] public static int M(int a) { Spec.Requires((dynamic)true); Spec.Ensures((int r) => r == a); return a; }")).Single();
        Assert.AreEqual("SEL1011", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "(dynamic)true");
    }

    [TestMethod]
    [DataRow("static int result;", "Spec.Step(result);", "result", DisplayName = "the unnamed return value")]
    [DataRow("static int r;", "Spec.Step(r); Spec.Ensures((int r) => r >= 0);", "r", DisplayName = "the return value named by Spec.Ensures")]
    public void FieldNamedLikeTheReturnValueIsNotTheReturnValue(string field, string clauses, string name)
    {
        // Bound outside the class, the step would read "result == result" and hold for every method.
        var source = "using Selvage; public static class T { " + field + " " + Transition + "{ " + clauses + " return state; } }";
        var diagnostic = Rejected(source).Single();
        Assert.AreEqual("SEL1004", diagnostic.Id);
        Assert.AreEqual(source.IndexOf("Spec.Step(", StringComparison.Ordinal) + "Spec.Step(".Length, diagnostic.Location.SourceSpan.Start);
        Assert.AreEqual(name.Length, diagnostic.Location.SourceSpan.Length);
    }

    [TestMethod]
    public void ConstantNamedLikeTheReturnValueKeepsItsValue()
    {
        foreach (var type in new[] { "int", "short" })
        {
            var rule = Bound("using Selvage; public static class T { const " + type + " result = 3; " + Transition + "{ Spec.Step(result); return state; } }");
            Same(Ir.Bin(IrOp.Eq, R, IrExpr.Int32(3)), rule.Ensures);
        }
    }

    [TestMethod]
    public void ParametersHideMembersAndTypesOfTheSameName()
    {
        var rule = Bound("""
            using Selvage;
            public static class T
            {
                public const int a = 100;
                public const int r = 200;
                public enum c { One }
                [Verify] public static int M(int a, int c) { Spec.Ensures((int r) => r == a && c == T.a); return a; }
            }
            """);
        Same(Ir.Bin(IrOp.And, Ir.Bin(IrOp.Eq, R, A), Ir.Bin(IrOp.Eq, IrExpr.Param(1, IrType.Int32), IrExpr.Int32(100))), rule.Ensures);
    }

    [TestMethod]
    public void ParameterOfTheStateLambdaMayHideTheActionAndStillIsTheState()
    {
        var rule = Bound(Source(Transition + "{ Spec.State((int action) => action != 3); Spec.Step(state); return state; }"));
        IrValue Requires(int state, int action) => IrEvaluator.Evaluate(rule.Requires!, [IrValue.Of(state), IrValue.Of(action)], null);
        Assert.IsFalse(Requires(3, 0).IsTrue);
        Assert.IsTrue(Requires(2, 1).IsTrue);
    }

    [TestMethod]
    public void TypeOfTheSameNameOutsideTheNamespaceIsNotMeant()
    {
        const string decoys = """
            public static class Limits { public const short Small = 99; public const int Max = 99; }
            public enum Color { Green = 99 }
            """;
        Same(Ir.Bin(IrOp.Eq, R, IrExpr.Int32(5)), Bound(Ensures("r == Limits.Small", decoys)).Ensures);
        Same(Ir.Bin(IrOp.Eq, R, IrExpr.Int32(9)), Bound(Ensures("r == Limits.Max", decoys)).Ensures);
        Same(Ir.Bin(IrOp.Eq, R, IrExpr.Int32(5)), Bound(Ensures("r == (int)Color.Green", decoys)).Ensures);
    }

    /// <summary>A library as the compiler gets it from a file, with the aliases of its reference.</summary>
    private static MetadataReference Library(string name, string source, params string[] aliases)
    {
        using var image = new MemoryStream();
        Assert.IsTrue(TestSources.Compile(source).WithAssemblyName(name).Emit(image).Success);
        return MetadataReference.CreateFromImage(image.ToArray(), new MetadataReferenceProperties(aliases: [.. aliases]));
    }

    private const string Narrow = "namespace Rules; public enum Color : int { Red = 1 } public static class Outer { public enum Shade : int { Red = 1 } }";
    private static readonly string Broad = Narrow.Replace(": int", ": long", StringComparison.Ordinal);

    private static string Difference(string type, string more = "") => $$"""
        extern alias old;
        extern alias @class;
        using Selvage;
        public static class T
        {
            [Verify] public static long F(int x, int y) { Spec.Ensures((long r) => r == (long)(({{type}})x - ({{type}})y)); return (long)x - y; }
        }
        {{more}}
        """;

    /// <summary>
    /// The difference of two enum values has the integer type behind the enum. A type of the same full name, in another library or in the
    /// project itself, can have another one, and with it the false rule about <c>int</c> would be the true one about <c>long</c>.
    /// </summary>
    [TestMethod]
    [DataRow("old::Rules.Color", true)]
    [DataRow("old::Rules.Outer.Shade", true)]
    [DataRow("@class::Rules.Color", true)]
    [DataRow("Rules.Color", false)]
    [DataRow("global::Rules.Outer.Shade", false)]
    public void TypeBehindAnExternAliasIsNotItsNamesake(string type, bool narrow)
    {
        var y = IrExpr.Param(1, IrType.Int32);
        var expected = Ir.Bin(IrOp.Eq, Ir.R, narrow ? IrExpr.Widen(Ir.Sub(A, y)) : Ir.Sub(IrExpr.Widen(A), IrExpr.Widen(y)));
        var old = Library("Old", Narrow, "old", "class");

        Same(expected, Bound(Difference(type), Library("Current", Broad), old).Ensures);
        Same(expected, Bound(Difference(type, Broad.Replace("Rules;", "Rules {", StringComparison.Ordinal) + " }"), old).Ensures);
        if (narrow)
        {
            Same(expected, Bound(Difference(type), old).Ensures);
        }
    }

    [TestMethod]
    public void ConstantAndParameterOfAnEnumBehindAnAliasKeepTheirType()
    {
        const string more = "namespace Rules { public enum Color : long { Red = 1 } }";
        var old = Library("Old", Narrow, "old", "class");

        // Red + x is computed in int; next to the namesake it would be computed in long and never leave its range.
        var constant = Bound(Difference("int", more).Replace("(long)((int)x - (int)y)", "(long)(old::Rules.Color.Red + x)", StringComparison.Ordinal), old);
        Same(Ir.Bin(IrOp.Eq, Ir.R, IrExpr.Widen(Ir.Add(IrExpr.Int32(1), A))), constant.Ensures);

        var parameter = Bound(Difference("int", more).Replace("int x", "old::Rules.Color x", StringComparison.Ordinal).Replace("(int)x - (int)y", "x - (old::Rules.Color)y", StringComparison.Ordinal)
            .Replace("return (long)x", "return (long)(int)x", StringComparison.Ordinal), old);
        Same(Ir.Bin(IrOp.Eq, Ir.R, IrExpr.Widen(Ir.Sub(A, IrExpr.Param(1, IrType.Int32)))), parameter.Ensures);
        Assert.AreEqual(IrType.Int32, parameter.Target.Parameters[0]);
    }

    /// <summary>
    /// The type of a constant can be hidden without an alias: the project has one of the same name, and the constant comes from a library. No name leads
    /// to its type then. Where the whole expression is a number, the type is not needed.
    /// </summary>
    [TestMethod]
    public void ConstantWhoseTypeAnotherOneHidesIsReported()
    {
        const string own = "namespace Rules { public enum Color : long { Red = 1 } }";
        var library = Library("Old", Narrow + " public static class Paint { public const Color Usual = Color.Red; }");
        string Source(string clause, string more) => "using Selvage; public static class T { [Verify] public static long F(int x) { Spec.Ensures((long r) => r == " + clause + "); return 1L + x; } } " + more;

        var diagnostic = Rejected(Source("(long)(Rules.Paint.Usual + x)", own), library).Single();

        Assert.AreEqual("SEL1001", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Rules.Paint.Usual");
        Same(Ir.Bin(IrOp.Eq, Ir.R, IrExpr.Widen(Ir.Add(IrExpr.Int32(1), A))), Bound(Source("(long)(Rules.Paint.Usual + x)", ""), library).Ensures);
        Same(Ir.Bin(IrOp.Eq, Ir.R, IrExpr.Int64(1)), Bound(Source("(long)Rules.Paint.Usual", own), library).Ensures);
    }

    [TestMethod]
    public void AliasMeansTheTypeItMeansInItsOwnFile()
    {
        const string source = """
            global using Num = System.Int64;
            using Selvage;
            namespace N
            {
                using Num = System.Int32;
                public static class X { [Verify] public static long M(long a, int b) { Spec.Ensures((long r) => r == (Num)PARAMETER); return a; } }
            }
            """;
        var narrowing = Rejected(source.Replace("PARAMETER", "a")).Single();
        Assert.AreEqual("SEL1006", narrowing.Id);
        TestSources.AssertAt(narrowing, "(Num)a");
        Same(Ir.Bin(IrOp.Eq, Ir.R, IrExpr.Widen(IrExpr.Param(1, IrType.Int32))), Bound(source.Replace("PARAMETER", "b")).Ensures);
    }

    [TestMethod]
    public void MethodTheContractCannotNameIsReportedOnceAtItsName()
    {
        const string method = "static class X { [Verify ATTRIBUTE] public static int M(REF int a) { Spec.Ensures((int r) => r == a); return a; } }";
        string Variant(string prefix, string attribute, string modifier) => "using Selvage; " + prefix + method.Replace("ATTRIBUTE", attribute).Replace("REF ", modifier);
        foreach (var (source, id) in new[]
        {
            (Variant("file ", "", ""), "SEL1009"),
            (Variant("", "", "ref ").Replace("r == a", "r == 1"), "SEL1009"),
            (Variant("", ", System.Obsolete(\"gone\", true)", ""), "SEL1001"),
        })
        {
            var diagnostic = Rejected(source).Single();
            Assert.AreEqual(id, diagnostic.Id);
            Assert.AreEqual(source.IndexOf(" M(", StringComparison.Ordinal) + 1, diagnostic.Location.SourceSpan.Start);
            Assert.AreEqual(1, diagnostic.Location.SourceSpan.Length);
        }

        Bound(Variant("", "", ""));
    }
}
