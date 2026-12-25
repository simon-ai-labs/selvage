using System.Globalization;

namespace Selvage.Frontend.Tests;

/// <summary><c>BigInteger</c> in signatures, contracts and the search for the return that was reached (ADR-36).</summary>
[TestClass]
public sealed class BigIntegerTests
{
    private const string Head = "using System; using System.Numerics; using Selvage; public static class Own { public static BigInteger Zero => 5; } public static class T { [Verify] ";

    private static BindingResult Bind(string member) => ContractBinder.Bind(TestSources.Compile(Head + member + " }"));

    private static IrRule Single(string member)
    {
        var result = Bind(member);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        return rule;
    }

    [TestMethod]
    public void ParameterResultAndClauseAreWrittenAsIntegersWithoutAWidth()
    {
        var rule = Single("public static BigInteger M(BigInteger a, long b) { Spec.Requires(a > -3); Spec.Ensures((BigInteger r) => r == a + b * BigInteger.One); return a + b; }");

        Assert.AreEqual(IrType.BigInteger, rule.Target.Declared[0].Scalar);
        Assert.IsNull(rule.Target.Declared[0].Number);
        Assert.AreEqual("System.Numerics.BigInteger T::M(System.Numerics.BigInteger,System.Int64)", rule.Target.Signature);
        Assert.IsTrue(rule.Ensures.HasBigInteger && rule.Requires!.HasBigInteger);
        var lean = LeanEmitter.ProgramContract(rule, _ => "0", _ => "0");
        foreach (var text in new[] { "params := [.big, .int64]", "(Selvage.Expr.param 0 Selvage.Ty.big)", "(Selvage.Val.big (-3))", "(Selvage.Val.big 1)", "(Selvage.Expr.widenBig\n", "Selvage.Op2.mul false" })
        {
            StringAssert.Contains(lean, text);
        }
    }

    [TestMethod]
    public void ModelOfASingleMethodHasNoBigInteger()
        => Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => LeanEmitter.Contract(Single("public static bool M(BigInteger a) { Spec.Ensures((bool r) => r); return true; }")));

    /// <summary>A rule on long alone may compare in integers; no overflow can hide a wrong sum then.</summary>
    [TestMethod]
    public void ClauseOverLongMayCalculateWithoutAnOverflow()
    {
        var rule = Single("public static bool M(long a, long b) { Spec.Ensures((bool r) => r == ((BigInteger)a + b > long.MaxValue)); return (BigInteger)a + b > long.MaxValue; }");
        bool Holds(long a, long b, bool r) => IrEvaluator.Evaluate(rule.Ensures, [IrValue.Of(a), IrValue.Of(b)], IrValue.Of(r)).IsTrue;
        Assert.IsTrue(Holds(long.MaxValue, 1, true) && Holds(long.MaxValue, 0, false) && Holds(long.MinValue, long.MinValue, false));
        Assert.IsFalse(Holds(long.MaxValue, 1, false));
    }

    private static readonly BigInteger[] Numbers = [0, 1, -1, 4, int.MinValue, long.MaxValue, long.MaxValue + BigInteger.One, long.MinValue, long.MinValue - BigInteger.One, -(BigInteger.One << 100)];

    /// <summary>The runtime says what a clause means, for numbers on both sides of the limits of long.</summary>
    [TestMethod]
    [DataRow("a == b")]
    [DataRow("a != b")]
    [DataRow("a < b || a > c")]
    [DataRow("c <= a && a >= b")]
    [DataRow("a * b == c - a")]
    [DataRow("-a == b + c")]
    [DataRow("a.IsZero || b.IsOne")]
    [DataRow("(a - b).IsZero")]
    [DataRow("a == BigInteger.Zero || b == BigInteger.One")]
    [DataRow("(b > a ? b : a) == c")]
    [DataRow("a == default(BigInteger)")]
    [DataRow("a == 4")]
    [DataRow("(long)i * 3 + a > 5000000000")]
    [DataRow("i == a")]
    [DataRow("checked(a + c) == a + (BigInteger)c")]
    public void ConditionMeansWhatCSharpSays(string condition)
    {
        var rule = Single("public static bool M(BigInteger a, BigInteger b, long c, int i) { Spec.Ensures((bool r) => r == (" + condition + ")); return " + condition + "; }");
        using var image = new MemoryStream();
        Assert.IsTrue(TestSources.Compile("using System.Numerics; public static class E { public static bool M(BigInteger a, BigInteger b, long c, int i) => " + condition + "; }").Emit(image).Success);
        var runtime = System.Reflection.Assembly.Load(image.ToArray()).GetType("E")!.GetMethod("M")!.CreateDelegate<Func<BigInteger, BigInteger, long, int, bool>>();
        foreach (var (a, b) in Numbers.SelectMany(a => Numbers.Select(b => (a, b))))
        {
            foreach (var c in new[] { 0L, 5L, long.MinValue })
            {
                var i = (int)(c % 100);
                var expected = runtime(a, b, c, i);
                bool Holds(bool r) => IrEvaluator.Evaluate(rule.Ensures, [IrValue.Of(IrType.BigInteger, a), IrValue.Of(IrType.BigInteger, b), IrValue.Of(c), IrValue.Of(i)], IrValue.Of(r)).IsTrue;
                Assert.IsTrue(Holds(expected) && !Holds(!expected), $"{condition} with a = {a}, b = {b}, c = {c}, i = {i}");
            }
        }
    }

    [TestMethod]
    [DataRow("a / 2 == 0", "a / 2", "SEL1010", DisplayName = "division")]
    [DataRow("a % 2 == 0", "a % 2", "SEL1010", DisplayName = "remainder")]
    [DataRow("(a << 1) == 0", "a << 1", "SEL1010", DisplayName = "shift")]
    [DataRow("(a & 1) == 0", "a & 1", "SEL1010", DisplayName = "bits")]
    [DataRow("(int)a == 0", "(int)a", "SEL1006", DisplayName = "conversion back, which can throw")]
    [DataRow("a == u", "a == u", "SEL1010", DisplayName = "the operator for ulong")]
    [DataRow("(BigInteger)u > a", "(BigInteger)u", "SEL1006", DisplayName = "conversion from ulong")]
    [DataRow("a == BigInteger.MinusOne", "BigInteger.MinusOne", "SEL1002", DisplayName = "another constant")]
    [DataRow("a == Own.Zero", "Own.Zero", "SEL1002", DisplayName = "a property of the same name")]
    [DataRow("a.IsEven", "a.IsEven", "SEL1002", DisplayName = "another property")]
    [DataRow("a.Equals(a)", "a.Equals(a)", "SEL1002", DisplayName = "a method")]
    [DataRow("a == new BigInteger(3)", "new BigInteger(3)", "SEL1002", DisplayName = "constructor")]
    public void OtherMembersAreReportedWhereTheyStand(string condition, string at, string id)
    {
        var diagnostics = Bind("public static bool M(BigInteger a, ulong u) { Spec.Ensures((bool r) => " + condition + "); return true; }").Diagnostics;
        var diagnostic = TestSources.Single(diagnostics, id);
        Assert.HasCount(1, diagnostics);
        TestSources.AssertAt(diagnostic, at);
    }

    [TestMethod]
    [DataRow("BigInteger? a", "System.Numerics.BigInteger?")]
    [DataRow("BigInteger[] a", "System.Numerics.BigInteger[]")]
    [DataRow("System.Collections.Generic.List<BigInteger> a", "System.Collections.Generic.List<System.Numerics.BigInteger>")]
    [DataRow("Complex a", "System.Numerics.Complex")]
    public void PlacesOutsideTheProfileAreNamed(string parameter, string type)
    {
        var diagnostic = Bind("public static bool M(" + parameter + ") { Spec.Ensures((bool r) => r); return true; }").Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        StringAssert.Contains(diagnostic.GetMessage(), $"parameter type {type} is outside the profile (bool, an integer type, BigInteger, enum");
    }

    [TestMethod]
    public void StructOfTheSameNameInTheAssemblyIsNoBigInteger()
    {
        var source = "namespace System.Numerics { public struct BigInteger { public int A; } } public static class T { [Selvage.Verify] public static bool M(System.Numerics.BigInteger a) { Selvage.Spec.Ensures((bool r) => r); return true; } }";
        var slot = ContractBinder.Bind(TestSources.Compile(source)).Rules.Single().Rule.Target.Declared.Single();
        Assert.AreEqual(("System.Numerics.BigInteger", (IrType?)null), (slot.Name, slot.Scalar), "It is an object with fields.");
    }

    /// <summary>
    /// The type stands in the clause alone, so the extractor never sees it, and the clause C# compiles would calculate with the other struct. Its
    /// assembly differs from the one of .NET in one mark each.
    /// </summary>
    [TestMethod]
    [DataRow("System.Runtime.Numerics", "11.0.0.0", "", false, DisplayName = "no key")]
    [DataRow("System.Runtime.Numerics", "99.0.0.0", "", true, DisplayName = "another version")]
    [DataRow("System.Runtime.Numerics", "11.0.0.0", "de", true, DisplayName = "a culture")]
    [DataRow("Other", "11.0.0.0", "", true, DisplayName = "another name")]
    public void StructOfTheSameNameFromAnotherAssemblyHasNoMeaningInAClause(string name, string version, string culture, bool key)
    {
        const string template = """
            [assembly: System.Reflection.AssemblyVersion("{0}")]
            [assembly: System.Reflection.AssemblyCulture("{1}")]
            namespace System.Numerics
            {
                public struct BigInteger
                {
                    private long _v;
                    public static BigInteger Zero => default;
                    public static BigInteger One => default;
                    public bool IsZero => _v != 0;
                    public static implicit operator BigInteger(int a) => new BigInteger { _v = a };
                    public static implicit operator BigInteger(long a) => new BigInteger { _v = a };
                    public static BigInteger operator -(BigInteger a) => a;
                    public static BigInteger operator +(BigInteger a, BigInteger b) => new BigInteger { _v = a._v - b._v };
                    public static bool operator >(BigInteger a, BigInteger b) => a._v > b._v;
                    public static bool operator <(BigInteger a, BigInteger b) => a._v < b._v;
                }
            }
            """;
        var platform = TestSources.Compile("").References.Where(r => Path.GetFileName(r.Display) != "System.Runtime.Numerics.dll").ToList();
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        if (key)
        {
            options = options.WithPublicSign(true).WithCryptoPublicKey([.. typeof(BigInteger).Assembly.GetName().GetPublicKey()!]);
        }

        using var library = new MemoryStream();
        var source = template.Replace("{0}", version, StringComparison.Ordinal).Replace("{1}", culture, StringComparison.Ordinal);
        var emitted = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], platform, options).Emit(library);
        Assert.IsTrue(emitted.Success, TestSources.Show(emitted.Diagnostics));
        var other = MetadataReference.CreateFromImage(library.ToArray());

        foreach (var (condition, at, id) in new[]
        {
            ("a + (long)b > 0 == (BigInteger)a > (BigInteger)b", "(BigInteger)a > (BigInteger)b", "SEL1010"),
            ("a == 0 || BigInteger.Zero.IsZero", "BigInteger.Zero.IsZero", "SEL1002"),
            ("(-default(BigInteger)).IsZero", "(-default(BigInteger)).IsZero", "SEL1002"),
        })
        {
            var compilation = TestSources.Compile("using System.Numerics; public static class T { [Selvage.Verify] public static bool M(int a, int b) { Selvage.Spec.Ensures((bool r) => r == (" + condition + ")); return true; } }", valid: false);
            Assert.IsEmpty(ContractBinder.Bind(compilation).Diagnostics, "Neighbouring case: that of .NET.");

            var foreign = compilation.WithReferences([.. platform, other]);
            Assert.IsEmpty(foreign.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), TestSources.Show(foreign.GetDiagnostics()));
            var diagnostics = ContractBinder.Bind(foreign).Diagnostics;
            TestSources.AssertAt(TestSources.Single(diagnostics, id), at);
            Assert.HasCount(1, diagnostics);
        }

        var signature = TestSources.Compile("using System.Numerics; public static class T { [Selvage.Verify] public static bool M(BigInteger a) { Selvage.Spec.Ensures((bool r) => r); return true; } }");
        Assert.IsEmpty(ContractBinder.Bind(signature).Diagnostics, "Neighbouring case: that of .NET.");
        TestSources.AssertAt(TestSources.Single(ContractBinder.Bind(signature.WithReferences([.. platform, other])).Diagnostics, "SEL1009"), "M");
    }

    [TestMethod]
    public void NodesOverBigIntegerAreCheckedForTheirTypes()
    {
        var big = IrExpr.Param(0, IrType.BigInteger);
        var wide = IrExpr.Param(1, IrType.Int64);
        var small = IrExpr.Param(2, IrType.Bool);
        List<string> Errors(IrExpr ensures) => [.. IrTypeChecker.Check(new IrRule("B01", new IrTarget("A", "T", "M", [IrType.BigInteger, IrType.Int64, IrType.Bool], IrType.Bool), null, ensures))];
        IrExpr Compare(IrExpr a, IrExpr b) => IrExpr.Binary(IrOp.Lt, IrType.Bool, false, a, b);

        Assert.AreEqual("", string.Join("\n", Errors(Compare(IrExpr.Unary(IrOp.Neg, IrType.BigInteger, false, big), IrExpr.WidenBig(wide)))));
        Assert.AreEqual("", string.Join("\n", Errors(Compare(big, IrExpr.Const(IrType.BigInteger, (BigInteger.One << 200).ToString())))));
        Assert.IsNotEmpty(Errors(Compare(big, wide)), "Two types.");
        StringAssert.Contains(string.Join("\n", Errors(Compare(big, IrExpr.WidenBig(small)))), "widenbig widens exactly Int32 or Int64 to BigInteger.");
        Assert.IsNotEmpty(Errors(Compare(big, IrExpr.Binary(IrOp.Add, IrType.BigInteger, true, big, big))), "Nothing overflows, so there is no checked mode.");
        Assert.IsNotEmpty(Errors(Compare(big, IrExpr.Binary(IrOp.Div, IrType.BigInteger, false, big, big))), "Division has no meaning here.");
    }

    [TestMethod]
    [DataRow("Limits", "0", "return 1;")]
    [DataRow("Limits", "1", "return 2;")]
    [DataRow("Limits", "9223372036854775808", "return 3;")]
    [DataRow("Limits", "-1267650600228229401496703205376", "return 4;")]
    [DataRow("Limits", "-5", "return 5;")]
    [DataRow("Moves", "3", "return 1;")]
    [DataRow("Moves", "-9223372036854775809", "return 2;")]
    [DataRow("Moves", "7", "return 3;")]
    [DataRow("Reads", "0", "return 1;")]
    [DataRow("Reads", "9223372036854775808", "return 2;")]
    [DataRow("Reads", "8", "return 3;")]
    public void ReachedReturnIsFound(string method, string argument, string expected)
    {
        const string source = """
            using System.Numerics;
            public sealed class Box { public BigInteger N; }
            public static class Sums
            {
                public static int Limits(BigInteger a) { if (a.IsZero) { return 1; } if (a.IsOne) { return 2; } if (a > long.MaxValue) { return 3; } if (-a >= BigInteger.One * long.MaxValue) { return 4; } return 5; }
                public static int Moves(BigInteger a) { var b = a; b *= 2; b -= 6; if (b == default) { return 1; } if (b + a < long.MinValue) { return 2; } return (int)a == 7 ? 0 : 3; }
                public static int Reads(Box a) { if (a.N == BigInteger.Zero) { return 1; } if (a.N > long.MaxValue) { return 2; } return 3; }
            }
            """;
        var compilation = TestSources.Compile(source);
        var trace = SourceTrace.For(TestSources.Method(compilation, "Sums", method), compilation)!;
        var value = IrValue.Of(IrType.BigInteger, BigInteger.Parse(argument, CultureInfo.InvariantCulture));
        object given = method == "Reads" ? new IrObject(0, "Box") { Fields = { [new IrField("Box", "N")] = IrValue.Of(IrType.Int64, value.Number) } } : value;
        StringAssert.Contains(trace.Leaves([given], true)!.Text, method == "Moves" && expected == "return 3;" ? "return (int)a == 7" : expected);
        Assert.AreEqual(argument, trace.DisplayArgument(0, argument));
    }
}
