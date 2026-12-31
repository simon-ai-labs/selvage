namespace Selvage.Frontend.Tests;

/// <summary><c>decimal</c> in signatures, contracts and the search for the return that was reached (ADR-48, issue 350).</summary>
[TestClass]
public sealed class DecimalTests
{
    private const string Head = "using System; using Selvage; public static class T { const decimal Rate = 0.19m; [Verify] ";

    private static BindingResult Bind(string member) => ContractBinder.Bind(TestSources.Compile(Head + member + " }"));

    private static IrRule Single(string member)
    {
        var result = Bind(member);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        return rule;
    }

    private static IrValue Value(decimal number) => IrValue.Of(IrType.Decimal, IrDecimal.Units(number));

    // issue 350
    [TestMethod]
    public void ParameterResultAndClauseAreWrittenInUnits()
    {
        var rule = Single("public static decimal M(decimal a, long b) { Spec.Requires(a > -0.5m); Spec.Ensures((decimal r) => r == a + b - 1.50m); return a + b - 1.50m; }");
        Assert.AreEqual(IrType.Decimal, rule.Target.Declared[0].Scalar);
        Assert.IsNull(rule.Target.Declared[0].Number);
        Assert.AreEqual("System.Decimal T::M(System.Decimal,System.Int64)", rule.Target.Signature);
        Assert.IsTrue(rule.Ensures.HasExact && rule.Requires!.HasExact);
        var lean = LeanEmitter.ProgramContract(rule, _ => "0", _ => "0");
        foreach (var text in new[] { "params := [.dec, .int64]", "(Selvage.Expr.param 0 Selvage.Ty.big)", "(Selvage.Val.big (-5000000000000000000000000000))", "(Selvage.Val.big 15000000000000000000000000000)", "(Selvage.Expr.widenBig\n", "Selvage.Op1.round false", "Selvage.Op2.sub false" })
        {
            StringAssert.Contains(lean, text);
        }

        Assert.AreEqual(lean.Count(c => c == '('), lean.Count(c => c == ')'), "Each bracket is closed.");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => LeanEmitter.Contract(Single("public static bool M(decimal a) { Spec.Ensures((bool r) => r); return true; }")), "The model of a single method has none.");
    }

    private static readonly decimal[] Numbers = [0m, 1.00m, -1m, 0.19m, 19.99m, -0.5m, 0.0000000000000000000000000001m, 7922816251426433759354395033.5m, 79228162514264337593543950334.5m, decimal.MaxValue, decimal.MinValue];

    /// <summary>The runtime says what a clause means, also for sums that are rounded and for those that throw.</summary>
    // issue 350
    [TestMethod]
    [DataRow("a == b")]
    [DataRow("a != b")]
    [DataRow("a < b || a > c")]
    [DataRow("c <= a && a >= b")]
    [DataRow("a + b == c - a")]
    [DataRow("-a == b + 0.5m")]
    [DataRow("a == decimal.MaxValue || b == decimal.Zero")]
    [DataRow("(b > a ? b : a) == 0.19m")]
    [DataRow("a == default(decimal)")]
    [DataRow("a == 1")]
    [DataRow("(long)i * 3 + a > 5000000000m")]
    [DataRow("a + b + 0.1m > b")]
    [DataRow("unchecked(a + b) == b + a")]
    [DataRow("a - b <= 1.5m")]
    public void ConditionMeansWhatCSharpSays(string condition)
    {
        var rule = Single("public static bool M(decimal a, decimal b, long c, int i) { Spec.Ensures((bool r) => r == (" + condition + ")); return " + condition + "; }");
        using var image = new MemoryStream();
        Assert.IsTrue(TestSources.Compile("public static class E { public static bool M(decimal a, decimal b, long c, int i) => " + condition + "; }").Emit(image).Success);
        var runtime = System.Reflection.Assembly.Load(image.ToArray()).GetType("E")!.GetMethod("M")!.CreateDelegate<Func<decimal, decimal, long, int, bool>>();
        foreach (var (a, b) in Numbers.SelectMany(a => Numbers.Select(b => (a, b))))
        {
            foreach (var c in new[] { 0L, 5L, long.MinValue })
            {
                var i = (int)(c % 100);
                bool? expected;
                try
                {
                    expected = runtime(a, b, c, i);
                }
                catch (OverflowException)
                {
                    expected = null;
                }

                bool Holds(bool r) => IrEvaluator.Evaluate(rule.Ensures, [Value(a), Value(b), IrValue.Of(c), IrValue.Of(i)], IrValue.Of(r)).IsTrue;
                Assert.AreEqual((expected == true, expected == false), (Holds(true), Holds(false)), $"{condition} with a = {a}, b = {b}, c = {c}, i = {i}");
            }
        }
    }

    /// <summary>The proof may use that an input is a <c>decimal</c>. What stands behind another object can be missing, and the rule would not hold for null then.</summary>
    // issue 350
    [TestMethod]
    public void ContractSaysThatTheInputsAreDecimals()
    {
        var rule = ContractBinder.Bind(TestSources.Compile("using Selvage; public sealed class C { private decimal _n; [Verify] public decimal M(decimal a, C c) { Spec.Requires(c != null && a > 0m); Spec.Ensures((decimal r) => r == a && _n == Spec.Old(_n) && c._n == Spec.Old(c._n)); return a; } }")).Rules.Single().Rule!;
        string Of(bool inputs) => LeanEmitter.ProgramContract(rule, _ => "1", _ => "2", inputs: inputs);
        const string rounded = "(Selvage.Expr.binary Selvage.Op2.eq false (Selvage.Expr.unary Selvage.Op1.round false ";
        var read = rule.Observed.Select((o, i) => (o, i)).Where(o => o.o.Type == IrType.Decimal && o.o.Place.Root != IrPlace.ResultRoot && (o.o.Place.Fields.Count == 0 || o.o.Place.Root == 0)).Select(o => o.i).ToList();
        Assert.HasCount(3, read, "a, the field now and before; not the one of c.");
        CollectionAssert.AreEqual(read, Of(true).Split(rounded).Skip(1).Select(t => int.Parse(t.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture)).ToList());
        Assert.DoesNotContain(rounded, Of(false));
    }

    // issue 350
    [TestMethod]
    public void RoundingAgreesWithTheRuntime()
    {
        var random = new Random(350);
        decimal Next() => new(random.Next(int.MinValue, int.MaxValue), random.Next(int.MinValue, int.MaxValue), random.Next(3) == 0 ? 0 : random.Next(int.MinValue, int.MaxValue), random.Next(2) == 0, (byte)(random.Next(3) == 0 ? 0 : random.Next(29)));
        var (rounded, large) = (0, 0);
        for (var i = 0; i < 20_000; i++)
        {
            var (a, b) = (Next(), Next());
            var exact = IrDecimal.Units(a) + IrDecimal.Units(b);
            BigInteger? expected = null;
            try
            {
                expected = IrDecimal.Units(a + b);
            }
            catch (OverflowException)
            {
                large++;
            }

            Assert.AreEqual(expected, IrDecimal.Round(exact), $"{a} + {b}");
            rounded += expected is not null && expected != exact ? 1 : 0;
        }

        Assert.IsTrue(rounded > 100 && large > 100, $"{rounded} rounded, {large} too large");
    }

    // issue 350
    [TestMethod]
    [DataRow("19.99m", true)]
    [DataRow("-0.0000000000000000000000000001m", true)]
    [DataRow("79228162514264337593543950335m", true)]
    [DataRow("0m", true)]
    [DataRow("1.0m", false)]
    [DataRow("-0m", false)]
    [DataRow("1,5m", false)]
    [DataRow("+1m", false)]
    [DataRow(".5m", false)]
    [DataRow("1e2m", false)]
    [DataRow("0.00000000000000000000000000001m", false)]
    [DataRow("79228162514264337593543950336m", false)]
    [DataRow("1", false)]
    [DataRow("m", false)]
    [DataRow("1M", false)]
    [DataRow(null, false)]
    public void NumberIsReadTheWayItIsWritten(string? text, bool readable)
    {
        Assert.AreEqual(readable, IrDecimal.Parse(text) is not null);
        if (IrDecimal.Parse(text) is { } units)
        {
            Assert.AreEqual(text, IrValue.Of(IrType.Decimal, units).ToString());
        }
    }

    // issue 350
    [TestMethod]
    [DataRow("a * 2 == 0", "a * 2", "SEL1001", DisplayName = "product")]
    [DataRow("a / 2 == 0", "a / 2", "SEL1001", DisplayName = "division")]
    [DataRow("a % 2 == 0", "a % 2", "SEL1001", DisplayName = "remainder")]
    [DataRow("(int)a == 0", "(int)a", "SEL1006", DisplayName = "conversion to int")]
    [DataRow("a == (decimal)u", "(decimal)u", "SEL1006", DisplayName = "conversion from ulong")]
    [DataRow("a.Equals(a)", "a.Equals(a)", "SEL1002", DisplayName = "a method")]
    [DataRow("Math.Round(a, 2) == a", "Math.Round(a, 2)", "SEL1002", DisplayName = "rounding")]
    [DataRow("a == new decimal(3)", "new decimal(3)", "SEL1002", DisplayName = "constructor")]
    public void OtherMembersAreReportedWhereTheyStand(string condition, string at, string id)
    {
        var diagnostics = Bind("public static bool M(decimal a, ulong u) { Spec.Ensures((bool r) => " + condition + "); return true; }").Diagnostics;
        TestSources.AssertAt(TestSources.Single(diagnostics, id), at);
        Assert.HasCount(1, diagnostics);
    }

    // issue 350
    [TestMethod]
    [DataRow("decimal? a", "decimal?")]
    [DataRow("decimal[] a", "decimal[]")]
    [DataRow("System.Collections.Generic.List<decimal> a", "System.Collections.Generic.List<decimal>")]
    public void PlacesOutsideTheProfileAreNamed(string parameter, string type)
    {
        var diagnostic = Bind("public static bool M(" + parameter + ") { Spec.Ensures((bool r) => r); return true; }").Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        StringAssert.Contains(diagnostic.GetMessage(), $"parameter type {type} is outside the profile (bool, an integer type, decimal, BigInteger, enum");
    }

    // issue 350
    [TestMethod]
    public void NodesOverDecimalAreCheckedForTheirTypes()
    {
        var number = IrExpr.Param(0, IrType.Decimal);
        List<string> Errors(IrExpr ensures) => [.. IrTypeChecker.Check(new IrRule("D01", new IrTarget("A", "T", "M", [IrType.Decimal, IrType.Int64, IrType.Bool], IrType.Bool), null, ensures))];
        IrExpr Compare(IrExpr a, IrExpr b) => IrExpr.Binary(IrOp.Lt, IrType.Bool, false, a, b);

        Assert.AreEqual("", string.Join("\n", Errors(Compare(IrExpr.Unary(IrOp.Neg, IrType.Decimal, false, number), IrExpr.WidenDec(IrExpr.Param(1, IrType.Int64))))));
        Assert.AreEqual("", string.Join("\n", Errors(Compare(number, IrExpr.Const(IrType.Decimal, IrDecimal.Units(decimal.MaxValue).ToString())))));
        Assert.IsNotEmpty(Errors(Compare(number, IrExpr.Const(IrType.Decimal, (IrDecimal.Units(decimal.MaxValue) + 1).ToString()))), "No decimal has this value.");
        Assert.IsNotEmpty(Errors(Compare(number, IrExpr.Param(1, IrType.Int64))), "Two types.");
        StringAssert.Contains(string.Join("\n", Errors(Compare(number, IrExpr.WidenDec(IrExpr.Param(2, IrType.Bool))))), "widendec widens exactly Int32 or Int64 to Decimal.");
        Assert.IsNotEmpty(Errors(Compare(number, IrExpr.Binary(IrOp.Add, IrType.Decimal, true, number, number))), "There is no mode.");
        Assert.IsNotEmpty(Errors(Compare(number, IrExpr.Binary(IrOp.Mul, IrType.Decimal, false, number, number))), "A product has no meaning here.");
    }

    // issue 350
    [TestMethod]
    [DataRow("Limits", "0m", "return 1;")]
    [DataRow("Limits", "19.99m", "return 2;")]
    [DataRow("Limits", "1000m", "return 3;")]
    [DataRow("Limits", "-79228162514264337593543950335m", "return 4;")]
    [DataRow("Limits", "-5m", "return 5;")]
    [DataRow("Moves", "0.5m", "return 1;")]
    [DataRow("Moves", "-3m", "return 2;")]
    [DataRow("Moves", "7.25m", "return 3;")]
    [DataRow("Reads", "0m", "return 1;")]
    [DataRow("Reads", "0.01m", "return 2;")]
    public void ReachedReturnIsFound(string method, string argument, string expected)
    {
        const string source = """
            public sealed class Box { public decimal N; }
            public static class Sums
            {
                public static int Limits(decimal a) { if (a == 0m) { return 1; } if (a == 19.990m) { return 2; } if (a > 100) { return 3; } if (-a >= decimal.MaxValue) { return 4; } return 5; }
                public static int Moves(decimal a) { var b = a; b += 1.5m; b -= 2; if (b == default) { return 1; } if (b + a < -3L) { return 2; } return 3; }
                public static int Reads(Box a) { if (a.N == 0) { return 1; } return 2; }
            }
            """;
        var compilation = TestSources.Compile(source);
        var trace = SourceTrace.For(TestSources.Method(compilation, "Sums", method), compilation)!;
        var value = IrValue.Of(IrType.Decimal, IrDecimal.Parse(argument)!.Value);
        object given = method == "Reads" ? new IrObject(0, "Box") { Fields = { [new IrField("Box", "N")] = value } } : value;
        StringAssert.Contains(trace.Leaves([given], true)!.Text, expected);
        Assert.AreEqual(argument, trace.DisplayArgument(0, argument));
    }
}
