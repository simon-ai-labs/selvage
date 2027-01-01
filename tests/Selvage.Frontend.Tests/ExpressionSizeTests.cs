namespace Selvage.Frontend.Tests;

/// <summary>Constructs that use an operand more than once, put inside each other. The size counts here and never the time: what is too large is refused before it is made.</summary>
// issue 484
[TestClass]
public sealed class ExpressionSizeTests
{
    private const int Limit = 4096;

    private static string Names(string type, int count) => $"public enum {type} {{ {string.Join(", ", Enumerable.Range(0, count).Select(i => type + i))} }} ";

    private static string Repeat(string start, int levels, Func<string, int, string> around) => Enumerable.Range(0, levels).Aggregate(start, around);

    /// <summary>A value with so many parts or levels, the parameters and the type of the method that gives it back, and what else has to be declared.</summary>
    private static readonly Dictionary<string, Func<int, (string Value, string Parameters, string Type, string Types)>> Kinds = new()
    {
        ["texts of two enums"] = n => ("x.ToString() + y.ToString()", "A x, B y", "string", Names("A", n) + Names("B", n)),
        ["texts of three enums"] = n => ("x.ToString() + y.ToString() + z.ToString()", "A x, B y, C z", "string", Names("A", n) + Names("B", n) + Names("C", n)),
        ["choices in a joined text"] = n => (string.Join(" + ", Enumerable.Range(0, n).Select(i => $"(n == {i} ? s : t)")), "int n, string s, string t", "string", ""),
        ["other values of a nullable"] = n => (Repeat("0", n, (inner, _) => $"(n + 1).GetValueOrDefault({inner})"), "int? n", "int", ""),
        ["conditions that compare texts"] = n => (Repeat("s", n, (inner, _) => $"({inner} == \"x\" ? s : t)"), "string s, string t", "string", ""),
        ["conditions over nullable values"] = n => (Repeat("a", n, (inner, _) => $"({inner} == 1 ? a : b)"), "int? a, int? b", "int?", ""),
        ["checked sums of nullable values"] = n => ($"checked({string.Join(" + ", Enumerable.Repeat("a", n))})", "int? a", "int?", ""),
        ["calls of Math"] = n => (Repeat("a", n, (inner, _) => $"System.Math.Max(0, {inner})"), "int a", "int", ""),
    };

    private static BindingResult Bind(string kind, int size)
    {
        var (value, parameters, type, types) = Kinds[kind](size);
        return ContractBinder.Bind(TestSources.Compile($"using Selvage; {types}public static class T {{ [Verify] public static {type} M({parameters}) {{ Spec.Ensures(({type} r) => r == {value}); return {value}; }} }}"));
    }

    /// <summary>The numbers of terms show how far the last one that is allowed is from the limit.</summary>
    [TestMethod]
    [DataRow("texts of two enums", 13, 3923)]
    [DataRow("texts of three enums", 4, 2503)]
    [DataRow("choices in a joined text", 7, 2563)]
    [DataRow("other values of a nullable", 6, 3035)]
    [DataRow("conditions that compare texts", 4, 3011)]
    [DataRow("conditions over nullable values", 6, 2088)]
    [DataRow("checked sums of nullable values", 30, 4011)]
    [DataRow("calls of Math", 9, 2558)]
    public void ClauseIsBoundUpToTheLimitAndRefusedAboveIt(string kind, int last, int terms)
    {
        var bound = Bind(kind, last);
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        Assert.AreEqual(terms, bound.Rules.Single().Rule.Ensures.Terms);
        Assert.IsLessThanOrEqualTo(Limit, terms);

        var refused = Bind(kind, last + 1);
        Assert.IsEmpty(refused.Rules);
        StringAssert.Contains(TestSources.Single(refused.Diagnostics, "SEL1001").GetMessage(), "'an expression with more than 4096 terms when it is written out'");
    }

    /// <summary>The message stands at the smallest part that is too large: the comparison, or the value in it. A joined text is refused before its forms are multiplied.</summary>
    [TestMethod]
    [DataRow("texts of two enums", 14, "r == x.ToString() + y.ToString()")]
    [DataRow("texts of two enums", 30, "x.ToString() + y.ToString()")]
    [DataRow("texts of two enums", 70, "x.ToString() + y.ToString()")]
    [DataRow("texts of three enums", 50, "x.ToString() + y.ToString() + z.ToString()")]
    [DataRow("calls of Math", 10, "@")]
    [DataRow("calls of Math", 12, "System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, System.Math.Max(0, a))))))))))")]
    [DataRow("checked sums of nullable values", 31, "r == checked(a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a + a)")]
    public void RefusalStandsAtThePartThatIsTooLarge(string kind, int size, string place)
    {
        var refused = TestSources.Single(Bind(kind, size).Diagnostics, "SEL1001").Location;
        Assert.AreEqual(place == "@" ? Kinds[kind](size).Value : place, refused.SourceTree!.GetText().ToString(refused.SourceSpan));
    }

    /// <summary>A sum without <c>checked</c> repeats nothing, so a long one is allowed.</summary>
    [TestMethod]
    public void ValueThatIsTooLargeIsRefusedInsideOfALongSum()
    {
        var refused = TestSources.Single(Bind("checked sums of nullable values", 80).Diagnostics, "SEL1001").Location;
        var place = refused.SourceTree!.GetText().ToString(refused.SourceSpan);
        StringAssert.Matches(place, new("^a( \\+ a){30,78}$"), "The first sum that is too large, and not the whole clause.");

        var free = ContractBinder.Bind(TestSources.Compile($"using Selvage; public static class T {{ [Verify] public static int? M(int? a) {{ Spec.Ensures((int? r) => r == {string.Join(" + ", Enumerable.Repeat("a", 200))}); return a; }} }}"));
        Assert.IsEmpty(free.Diagnostics, TestSources.Show(free.Diagnostics));
    }

    /// <summary>In memory a part stands at several places; counted is what is written out. The number itself is not written: it would change the digest of every rule.</summary>
    [TestMethod]
    public void SizeCountsEachPlaceOfAPartAndIsNotInTheJson()
    {
        var one = IrExpr.Param(0, IrType.Int32);
        var two = IrExpr.Binary(IrOp.Add, IrType.Int32, true, one, one);
        var all = Enumerable.Range(0, 40).Aggregate(two, (e, _) => IrExpr.Binary(IrOp.Add, IrType.Int32, true, e, e));
        Assert.AreEqual((1, 3, int.MaxValue), (one.Terms, two.Terms, all.Terms));

        var rule = Bind("calls of Math", 2).Rules.Single().Rule;
        var before = IrJsonWriter.WriteRule(rule);
        Assert.AreEqual(18, rule.Ensures.Terms);
        Assert.AreEqual(before, IrJsonWriter.WriteRule(rule));
        Assert.IsFalse(before.Contains("terms", StringComparison.OrdinalIgnoreCase), before);
    }

    /// <summary>The values of the variables are put into the conditions behind them. The path ends in front of the first one that is too large.</summary>
    [TestMethod]
    [DataRow(3, 2)]
    [DataRow(24, 0)]
    public void PathOfAnOpenRuleEndsInFrontOfAConditionThatIsTooLarge(int lines, int branches)
    {
        var compilation = TestSources.Compile($"public static class T {{ public static int M(int x) {{ {string.Concat(Enumerable.Repeat("x = x * 31 + x; ", lines))} if (x > 0) {{ return 1; }} return 2; }} }}");
        var method = TestSources.Method(compilation, "T", "M");
        var target = new IrTarget("Sample", "T", "M", [IrType.Int32], IrType.Int32);
        Assert.HasCount(branches, SourceTrace.For(method, compilation)!.Paths(new IrRule("I01", target, null, IrExpr.Bool(true))).Branches());
    }
}
