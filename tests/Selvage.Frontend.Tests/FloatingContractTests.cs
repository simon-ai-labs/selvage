extern alias analyzers;

namespace Selvage.Frontend.Tests;

[TestClass]
public sealed class FloatingContractTests
{
    // issue 351
    [TestMethod]
    [DataRow("float")]
    [DataRow("double")]
    public void EditorAcceptsFloatingBoundsAndRejectsAddition(string type)
    {
        var compilation = TestSources.Compile($$"""
            using Selvage;
            public static class Rules
            {
                [Verify] public static {{type}} Bound({{type}} x)
                {
                    Spec.Requires(!{{type}}.IsNaN(x));
                    Spec.Ensures(({{type}} r) => r >= 0);
                    return x;
                }
                [Verify] public static {{type}} Sum({{type}} x)
                {
                    Spec.Ensures(({{type}} r) => r == x + x);
                    return x;
                }
            }
            """);
        var diagnostics = compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()])
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        Assert.HasCount(1, diagnostics, TestSources.Show(diagnostics));
        TestSources.AssertAt(TestSources.Single(diagnostics, "SEL1001"), "x + x");
        var target = ContractBinder.TargetOf(TestSources.Method(compilation, "Rules", "Bound"));
        Assert.IsNotNull(target);
        var width = type == "float" ? IrType.Single : IrType.Double;
        Assert.AreEqual(width, target.Parameters.Single());
        Assert.AreEqual(width, target.Returns);
    }

    // issue 351
    [TestMethod]
    [DataRow("Single", 32, 0x7f800000UL)]
    [DataRow("Double", 64, 0x7ff0000000000000UL)]
    public void FloatingRelationsAgreeWithRuntime(string name, int width, ulong infinity)
    {
        var type = Enum.Parse<IrType>(name);
        var sign = 1UL << (width - 1);
        ulong[] bits = [0, 1, infinity - 1, infinity, infinity + 1, sign - 1];
        var values = bits.Concat(bits.Select(b => b | sign)).ToList();
        double Read(ulong b) => width == 32 ? BitConverter.UInt32BitsToSingle((uint)b) : BitConverter.UInt64BitsToDouble(b);
        var x = IrExpr.Param(0, type);
        var y = IrExpr.Param(1, type);
        var minus = IrExpr.Unary(IrOp.Neg, type, false, x);
        var nan = IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, x);
        foreach (var a in values)
        {
            var left = IrValue.Of(type, a);
            Assert.AreEqual(IrValue.Of(type, a ^ sign), IrEvaluator.Evaluate(minus, [left], null));
            Assert.AreEqual(double.IsNaN(Read(a)), IrEvaluator.Evaluate(nan, [left], null).IsTrue);
            foreach (var b in values)
            {
                var (l, r) = (Read(a), Read(b));
                void Check(IrOp op, bool expected)
                {
                    var comparison = IrExpr.Binary(op, IrType.Bool, false, x, y);
                    Assert.AreEqual(IrValue.Of(expected), IrEvaluator.Evaluate(comparison, [left, IrValue.Of(type, b)], null), $"{a} {op} {b}");
                }

                Check(IrOp.Eq, l == r);
                Check(IrOp.Ne, l != r);
                Check(IrOp.Lt, l < r);
                Check(IrOp.Le, l <= r);
                Check(IrOp.Gt, l > r);
                Check(IrOp.Ge, l >= r);
            }
        }
    }

    // issue 351
    [TestMethod]
    [DataRow("Single", "4294967295", "4294967296")]
    [DataRow("Double", "18446744073709551615", "18446744073709551616")]
    public void FloatingContractsRejectArithmeticAndMixedWidths(string name, string max, string outside)
    {
        var type = Enum.Parse<IrType>(name);
        Assert.IsTrue(IrConstants.IsValid(type, max));
        foreach (var invalid in new[] { "-1", "00", "1.5", "NaN", outside })
        {
            Assert.IsFalse(IrConstants.IsValid(type, invalid));
        }

        var target = new IrTarget("A", "N.T", "M", [type], type);
        var x = IrExpr.Param(0, type);
        IReadOnlyList<string> Errors(IrExpr e) => IrTypeChecker.Check(new IrRule("R01", target, null,
            IrExpr.Binary(IrOp.Eq, IrType.Bool, false, e, e)));
        Assert.IsEmpty(Errors(IrExpr.Unary(IrOp.Neg, type, false, x)));
        Assert.IsNotEmpty(Errors(IrExpr.Unary(IrOp.Neg, type, true, x)));
        Assert.IsNotEmpty(Errors(IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, IrExpr.Int32(1))));
        Assert.IsNotEmpty(Errors(IrExpr.Binary(IrOp.Add, type, false, x, x)));
        Assert.IsNotEmpty(Errors(IrExpr.Binary(IrOp.Lt, IrType.Bool, true, x, x)));
        var other = Enum.Parse<IrType>(name == "Single" ? "Double" : "Single");
        Assert.IsNotEmpty(Errors(IrExpr.Binary(IrOp.Ge, IrType.Bool, false, x, IrExpr.Const(other, "0"))));
    }

    // issue 351
    [TestMethod]
    [DataRow(IrType.Single, "single", "2147483648")]
    [DataRow(IrType.Double, "double", "9223372036854775808")]
    public void ProgramContractPreservesWidthAndNegativeZero(IrType type, string name, string bits)
    {
        var nan = IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, IrExpr.Param(0, type));
        var post = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(type), IrExpr.Const(type, bits));
        var rule = new IrRule("R01", new IrTarget("A", "T", "M", [type], type), nan, post,
            [IrObservation.Value(new IrPlace(0, [], true), type)]);
        Assert.IsEmpty(IrTypeChecker.Check(rule));

        var contract = LeanEmitter.ProgramContract(rule, _ => "0", _ => "0");
        StringAssert.Contains(contract, "Selvage.Op1.isNaN");
        StringAssert.Contains(contract, "Selvage.Expr.param 0 Selvage.Ty." + name);
        StringAssert.Contains(contract, "Selvage.Expr.result Selvage.Ty." + name);
        StringAssert.Contains(contract, "Selvage.Val." + name + " " + bits);
        var hull = LeanEmitter.ProgramHull(rule, "", contract, 12);
        StringAssert.Contains(hull, "import Selvage.Program.Floats");
        StringAssert.Contains(hull, "  sel_float_program contract");
        StringAssert.Contains(LeanEmitter.ProgramHull(rule, "", contract, 12, catches: true), "  sel_outcomes 12 []");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => LeanEmitter.Contract(rule));
    }

    // issue 351
    [TestMethod]
    [DataRow("float", "f", IrType.Single, "1065353216", "2147483648")]
    [DataRow("double", "d", IrType.Double, "4607182418800017408", "9223372036854775808")]
    public void BindFloatingClauses(string keyword, string suffix, IrType type, string one, string minusZero)
    {
        var compilation = TestSources.Compile($$"""
            using Selvage;
            public static class Box
            {
                [Verify] public static {{keyword}} M({{keyword}} x)
                {
                    Spec.Requires(!{{keyword}}.IsNaN(x));
                    Spec.Ensures(({{keyword}} r) => r >= -0{{suffix}} && r <= 1);
                    Spec.Ensures(({{keyword}} r) => -r <= 0);
                    return x;
                }
            }
            """);
        var rejected = ContractBinder.Bind(compilation).Diagnostics.Single();
        Assert.AreEqual("SEL1009", rejected.Id);
        TestSources.AssertAt(rejected, "M");
        var bound = ContractBinder.Bind(compilation, default, floatingPoint: true);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));
        var rule = bound.Rules.Single().Rule;
        Assert.AreEqual(type, rule.Target.Returns);
        var text = LeanEmitter.ProgramContract(rule, _ => "0", _ => "0");
        StringAssert.Contains(text, "Selvage.Op1.isNaN");
        StringAssert.Contains(text, "Selvage.Op1.neg");
        StringAssert.Contains(text, "Selvage.Val." + type.ToString().ToLowerInvariant() + " " + one + ")");
        StringAssert.Contains(text, "Selvage.Val." + type.ToString().ToLowerInvariant() + " " + minusZero + ")");
    }

    // issue 351
    [TestMethod]
    [DataRow("x + 1f > 0f", "SEL1001", "x + 1f")]
    [DataRow("x / 2f == r", "SEL1001", "x / 2f")]
    [DataRow("x % 2f == r", "SEL1001", "x % 2f")]
    [DataRow("x > 0.1d", "SEL1006", "x")]
    [DataRow("double.IsNaN(x)", "SEL1006", "x")]
    [DataRow("IsNaN(x)", "SEL1002", "IsNaN(x)")]
    [DataRow("float.IsInfinity(x)", "SEL1002", "float.IsInfinity(x)")]
    public void FloatingClausesRejectUnsupportedOperations(string condition, string code, string span)
    {
        var compilation = TestSources.Compile($$"""
            using Selvage;
            public static class C
            {
                static bool IsNaN(float input) => false;
                [Verify] public static float M(float x)
                {
                    Spec.Ensures((float r) => {{condition}});
                    return x;
                }
            }
            """);
        var bound = ContractBinder.Bind(compilation, default, floatingPoint: true);
        Assert.IsEmpty(bound.Rules);
        var diagnostic = bound.Diagnostics.Single();
        Assert.AreEqual(code, diagnostic.Id);
        TestSources.AssertAt(diagnostic, span, span == "x" ? 1 : 0);
    }

    // issue 351
    [TestMethod]
    public void FloatingEqualityUsesValuesRatherThanReferences()
    {
        var compilation = TestSources.Compile("""
            using Selvage;
            public static class Box
            {
                [Verify] public static bool M(double x, double y)
                {
                    Spec.Ensures((bool r) => r == (x == y));
                    return x == y;
                }
            }
            """);
        var bound = ContractBinder.Bind(compilation, default, floatingPoint: true);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));
        var comparison = bound.Rules.Single().Rule.Ensures.Children[1];
        Assert.AreEqual(IrOp.Eq, comparison.Op);
        Assert.IsTrue(comparison.Children.All(e => e.Type == IrType.Double));
    }

    // issue 351
    [TestMethod]
    public void FloatingFieldsPreserveBeforeAndAfter()
    {
        var compilation = TestSources.Compile("""
            using Selvage;
            public sealed class Box
            {
                public float X;
                [Verify] public void Flip()
                {
                    Spec.Ensures(() => X != Spec.Old(X) || X == 0f);
                    X = -X;
                }
            }
            """);
        var rejected = ContractBinder.Bind(compilation).Diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        Assert.HasCount(4, rejected);
        Assert.IsTrue(rejected.All(d => d.Id == "SEL1001"));
        TestSources.AssertAt(rejected[0], "X", 1);
        TestSources.AssertAt(rejected[1], "X", 2);
        TestSources.AssertAt(rejected[2], "X", 3);
        TestSources.AssertAt(rejected[3], "0f");
        var bound = ContractBinder.Bind(compilation, default, floatingPoint: true);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));
        var fields = bound.Rules.Single().Rule.Observed.Where(o => o.Type == IrType.Single).ToList();
        Assert.AreEqual(2, fields.Count);
        Assert.AreNotEqual(fields[0].Place.Old, fields[1].Place.Old);
    }
}
