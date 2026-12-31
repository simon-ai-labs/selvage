namespace Selvage.Frontend.Tests;

/// <summary>Every binder diagnostic at its exact source location, and the neighbouring case that binds.</summary>
[TestClass]
public sealed class BinderDiagnosticTests
{
    private const string Product = """
        namespace Shop
        {
            public struct Money
            {
                public static implicit operator long(Money m) => 0;
                public static bool operator !(Money m) => true;
                public static bool operator ==(Money a, Money b) => true;
                public static bool operator !=(Money a, Money b) => false;
                public override bool Equals(object? o) => true;
                public override int GetHashCode() => 0;
            }
            public static class Calc
            {
                public static long Diff(long a, long b) => a - b;
                public static long Scale(long a, int b) => a;
                public static string Name(long a) => "";
                [System.Runtime.InteropServices.DllImport("native")]
                public static extern long Native(long a);
            }
            public class Outer
            {
                public static class Inner
                {
                    public static long Id(long a) => a;
                }
            }
        }
        public static class Top
        {
            public static long Id(long a) => a;
        }
        """;

    private const string Diff = "Verify.For<long, long, long>(Calc.Diff)";
    private const string Scale = "Verify.For<long, int, long>(Calc.Scale)";
    private static readonly IrExpr N = IrExpr.Param(1, IrType.Int32);

    private static BindingResult BindSource(string source, bool valid = true)
    {
        var compilation = TestCompilation.Create(source, product: Product);
        if (valid)
        {
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsEmpty(errors, "The test source must compile: " + TestSources.Show(errors));
        }

        return ContractBinder.Bind(compilation);
    }

    private static BindingResult Bind(string rule, bool valid = true) => BindSource(TestCompilation.Wrap(rule), valid);

    /// <summary>Binds <c>target.Rule("R01").Ensures(predicate)</c> and returns the postcondition.</summary>
    private static IrExpr Ensures(string predicate, string target = Diff)
    {
        var result = Bind(target + ".Rule(\"R01\").Ensures(" + predicate + ")");
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.HasCount(1, result.Rules);
        return result.Rules[0].Rule.Ensures;
    }

    /// <summary>The predicate is rejected: no rule is bound and exactly the returned diagnostics are reported.</summary>
    private static ImmutableArray<Diagnostic> Rejected(string predicate, string target = Diff, bool valid = true)
    {
        var result = Bind(target + ".Rule(\"R01\").Ensures(" + predicate + ")", valid);
        Assert.IsEmpty(result.Rules, "A rejected rule must not be bound.");
        Assert.IsNotEmpty(result.Diagnostics);
        return result.Diagnostics;
    }

    private static string Json(IrExpr e)
    {
        var sb = new StringBuilder();
        IrJsonWriter.WriteExpr(sb, e);
        return sb.ToString();
    }

    private static void Same(IrExpr expected, IrExpr actual) => Assert.AreEqual(Json(expected), Json(actual));

    private static IrExpr Eq(IrExpr left, IrExpr right) => Ir.Bin(IrOp.Eq, left, right);

    [TestMethod]
    public void BindingResultWithoutDeclaredRulesHasNone()
    {
        var result = new BindingResult(ImmutableArray<BoundRule>.Empty, ImmutableArray<Diagnostic>.Empty);
        Assert.IsEmpty(result.Declared);
        Assert.IsEmpty(result.Rules);
        Assert.IsEmpty(result.Diagnostics);
    }

    [TestMethod]
    public void BoundRuleCarriesTheRuleCallLocationAndTheTargetSymbol()
    {
        var result = Bind(Diff + """.Rule("R01").Ensures((a, b, r) => r == a - b)""");
        Assert.IsEmpty(result.Diagnostics);
        var bound = result.Rules.Single();
        TestSources.AssertAt(bound.Location, Diff + """.Rule("R01")""");
        Assert.AreEqual("Shop.Calc.Diff(long, long)", bound.TargetSymbol.ToDisplayString());
    }

    [TestMethod]
    public void CancelledBindingStopsWithoutAResult()
    {
        var compilation = TestCompilation.Create(TestCompilation.Wrap(Diff + """.Rule("R01").Ensures((a, b, r) => r == a - b)"""), product: Product);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => ContractBinder.Bind(compilation, cancelled.Token));
    }

    [TestMethod]
    public void RuleMustDirectlyFollowVerifyFor()
    {
        var result = BindSource("""
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static IRule Make()
                {
                    var target = Verify.For<long, long, long>(Calc.Diff);
                    return target.Rule("R30").Ensures((a, b, r) => r == a - b);
                }
            }
            """);
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1005", diagnostic.Id);
        TestSources.AssertAt(diagnostic, """target.Rule("R30")""");
        StringAssert.Contains(diagnostic.GetMessage(), "R30");
    }

    /// <summary>Shapes in which the called name stands elsewhere than in <c>target.Rule</c>. The call is no rule, and it must be said.</summary>
    [TestMethod]
    [DataRow(Diff + "?.Rule(\"R30\").Ensures((a, b, r) => r == a - b)", ".Rule(\"R30\")")]
    [DataRow(Diff + "?.@Rule(\"R30\").Ensures((a, b, r) => r == a - b)", ".@Rule(\"R30\")")]
    [DataRow("(" + Diff + "?.Rule(\"R30\"))?.Ensures((a, b, r) => r == a - b)", ".Rule(\"R30\")")]
    [DataRow("new[] { " + Diff + " }?[0].Rule(\"R30\").Ensures((a, b, r) => r == a - b)", "[0].Rule(\"R30\")")]
    [DataRow("new[] { " + Diff + " }?[0]?.Rule(\"R30\").Ensures((a, b, r) => r == a - b)", ".Rule(\"R30\")")]
    [DataRow("new[] { " + Diff + " }?[0]!.Rule(\"R30\").Ensures((a, b, r) => r == a - b)", "[0]!.Rule(\"R30\")")]
    [DataRow("(true ? " + Diff + " : null!).Rule(\"R30\").Ensures((a, b, r) => r == a - b)", "(true ? " + Diff + " : null!).Rule(\"R30\")")]
    [DataRow("((MethodTarget<long, long, long>)(object)" + Diff + ").Rule(\"R30\").Ensures((a, b, r) => r == a - b)", "((MethodTarget<long, long, long>)(object)" + Diff + ").Rule(\"R30\")")]
    public void RuleThatDoesNotDirectlyFollowIsReportedInEveryShape(string rule, string at)
    {
        var result = Bind(rule + "!");
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1005", diagnostic.Id);
        TestSources.AssertAt(diagnostic, at);
        StringAssert.Contains(diagnostic.GetMessage(), "Rule must directly follow Verify.For(...)");
    }

    /// <summary>The compiler refuses the '!' behind the method. What it calls is known all the same, so the rule is still read.</summary>
    [TestMethod]
    public void RuleBehindAMisplacedSuppressionIsStillRead()
    {
        var source = TestCompilation.Wrap(Diff + ".Rule!(\"R30\")");
        Assert.AreEqual("CS8598", TestCompilation.Create(source, product: Product).GetDiagnostics().Single(d => d.Severity == DiagnosticSeverity.Error).Id);
        var diagnostic = BindSource(source, valid: false).Diagnostics.Single();
        Assert.AreEqual("SEL1005", diagnostic.Id);
        TestSources.AssertAt(diagnostic, Diff + ".Rule!(\"R30\")");
    }

    [TestMethod]
    public void PredicateMustBeALambdaWrittenAtTheClause()
    {
        var result = BindSource("""
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static readonly System.Linq.Expressions.Expression<System.Func<long, long, long, bool>> Post = (a, b, r) => r == a - b;
                public static readonly IRule R = Verify.For<long, long, long>(Calc.Diff).Rule("R31").Ensures(Post);
            }
            """);
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Post", occurrence: 1);
    }

    [TestMethod]
    public void RepeatedClausesAreReportedAtTheRepeatedCall()
    {
        const string once = Diff + """.Rule("R32").Requires((a, b) => a >= b)""";
        const string twice = once + ".Requires((a, b) => b >= 0L)";
        const string ensured = twice + ".Ensures((a, b, r) => r >= 0L)";
        const string ensuredTwice = ensured + ".Ensures((a, b, r) => r == a - b)";
        var result = Bind(ensuredTwice);
        Assert.IsEmpty(result.Rules);
        Assert.HasCount(2, result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.IsTrue(result.Diagnostics.All(d => d.Id == "SEL1005"));
        var requires = result.Diagnostics.Single(d => d.GetMessage().Contains("Requires"));
        TestSources.AssertAt(requires, twice);
        var ensures = result.Diagnostics.Single(d => d.GetMessage().Contains("Ensures"));
        TestSources.AssertAt(ensures, ensuredTwice);

        Assert.HasCount(1, Bind(Diff + """.Rule("R32").Requires((a, b) => a >= b).Ensures((a, b, r) => r >= 0L)""").Rules, "Once each is the valid neighbour.");
    }

    [TestMethod]
    public void RuleIdDiagnosticsPointAtTheArgument()
    {
        var malformed = Bind(Diff + """.Rule("r-17").Ensures((a, b, r) => r == a)""");
        var first = TestSources.Single(malformed.Diagnostics, "SEL1007");
        TestSources.AssertAt(first, "\"r-17\"");
        StringAssert.Contains(first.GetMessage(), "'r-17'");

        var notLiteral = BindSource("""
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                private const string Id = "R18";
                public static readonly IRule R = Verify.For<long, long, long>(Calc.Diff).Rule(Id).Ensures((a, b, r) => r == a);
            }
            """);
        Assert.IsEmpty(notLiteral.Rules, "A named constant is not a literal: the ID must be readable at the rule.");
        TestSources.AssertAt(notLiteral.Diagnostics.Single(d => d.Id == "SEL1007"), "Id", occurrence: 1);
    }

    [TestMethod]
    public void DuplicateRuleIdsAreReportedAtBothRules()
    {
        var result = BindSource("""
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static readonly IRule A = Verify.For<long, long, long>(Calc.Diff).Rule("R20").Ensures((a, b, r) => r == a - b);
                public static readonly IRule B = Verify.For<long, long>(Top.Id).Rule("R20").Ensures((a, r) => r == a);
                public static readonly IRule C = Verify.For<long, long>(Top.Id).Rule("R21").Ensures((a, r) => r == a);
            }
            """);
        CollectionAssert.AreEqual(new[] { "R21" }, result.Rules.Select(r => r.Rule.Id).ToArray(), "Only the rule with a unique ID stays bound.");
        Assert.HasCount(2, result.Diagnostics);
        var ordered = result.Diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        Assert.IsTrue(ordered.All(d => d.Id == "SEL1008" && d.GetMessage().Contains("R20")));
        TestSources.AssertAt(ordered[0], """Verify.For<long, long, long>(Calc.Diff).Rule("R20")""");
        TestSources.AssertAt(ordered[1], """Verify.For<long, long>(Top.Id).Rule("R20")""");
    }

    [TestMethod]
    public void TargetsOutsideTheProfileAreReportedAtVerifyFor()
    {
        var returnsString = Bind("""Verify.For<long, string>(Calc.Name).Rule("R33").Ensures((a, r) => r == null)""");
        Assert.IsEmpty(returnsString.Rules);
        var diagnostic = returnsString.Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Verify.For<long, string>(Calc.Name)");
        StringAssert.Contains(diagnostic.GetMessage(), "string");

        var native = Bind("""Verify.For<long, long>(Calc.Native).Rule("R34").Ensures((a, r) => r == a)""");
        Assert.IsEmpty(native.Rules);
        diagnostic = native.Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Verify.For<long, long>(Calc.Native)");
        StringAssert.Contains(diagnostic.GetMessage(), "extern");
    }

    [TestMethod]
    public void LocalFunctionIsNotAnOrdinaryMethod()
    {
        var result = BindSource("""
            using Selvage.Contracts;
            public static class Rules
            {
                public static IRule Make()
                {
                    static long Local(long a) => a;
                    return Verify.For<long, long>(Local).Rule("R35").Ensures((a, r) => r == a);
                }
            }
            """);
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Verify.For<long, long>(Local)");
        StringAssert.Contains(diagnostic.GetMessage(), "'Local'");
    }

    [TestMethod]
    public void NestedAndGlobalTargetTypesUseMetadataNames()
    {
        var nested = Bind("""Verify.For<long, long>(Outer.Inner.Id).Rule("R36").Ensures((a, r) => r == a)""");
        Assert.AreEqual("System.Int64 Shop.Outer/Inner::Id(System.Int64)", nested.Rules.Single().Rule.Target.Signature);
        var global = Bind("""Verify.For<long, long>(Top.Id).Rule("R37").Ensures((a, r) => r == a)""");
        Assert.AreEqual("Top", global.Rules.Single().Rule.Target.DeclaringType);
        Assert.AreEqual("System.Int64 Top::Id(System.Int64)", global.Rules.Single().Rule.Target.Signature);
    }

    [TestMethod]
    public void TargetOfNamesTheReasonForEveryMethodOutsideTheProfile()
    {
        var compilation = TestSources.Compile("""
            using System.Threading.Tasks;
            namespace Shop
            {
                public class Service
                {
                    public long Instance(long a) => a;
                }
                public static class Gen<T>
                {
                    public static long Id(long a) => a;
                }
                public struct Money
                {
                    public static Money operator +(Money a, Money b) => a;
                    public long Cents(long a) => a;
                }
                public static class Odd
                {
                    private static long cell;
                    public static long Fine(int a, bool b) => a;
                    public static long ByRef(ref long a) => a;
                    public static ref long RefReturn(long a) => ref cell;
                    public static ref readonly long RefReadonly(long a) => ref cell;
                    public static async Task<long> Later(long a) { await Task.Yield(); return a; }
                    public static long Generic<T>(long a) => a;
                    public static long Text(System.Half a) => 0;
                    public static void Nothing(long a) { }
                }
            }
            """);

        string Problem(string type, string name)
        {
            var problems = new List<string>();
            Assert.IsNull(ContractBinder.TargetOf(TestSources.Method(compilation, type, name), problems.Add));
            return problems.Single();
        }

        var fine = ContractBinder.TargetOf(TestSources.Method(compilation, "Shop.Odd", "Fine"), _ => Assert.Fail("A method inside the profile has no problem."));
        Assert.IsNotNull(fine);
        Assert.AreEqual("Sample", fine.Assembly);
        Assert.AreEqual("System.Int64 Shop.Odd::Fine(System.Int32,System.Boolean)", fine.Signature);

        StringAssert.Contains(Problem("Shop.Money", "Cents"), "'Shop.Money' is not a class");
        StringAssert.Contains(Problem("Shop.Gen`1", "Id"), "generic");
        StringAssert.Contains(Problem("Shop.Odd", "Generic"), "generic");
        StringAssert.Contains(Problem("Shop.Money", "op_Addition"), "'op_Addition'");
        StringAssert.Contains(Problem("Shop.Odd", "Later"), "async");
        StringAssert.Contains(Problem("Shop.Odd", "ByRef"), "ref");
        StringAssert.Contains(Problem("Shop.Odd", "RefReturn"), "ref");
        StringAssert.Contains(Problem("Shop.Odd", "RefReadonly"), "ref");
        StringAssert.Contains(Problem("Shop.Odd", "Text"), "System.Half");

        // Instance methods of classes and methods without a result are inside the profile (ADR-05).
        var instance = ContractBinder.TargetOf(TestSources.Method(compilation, "Shop.Service", "Instance"));
        Assert.AreEqual("System.Int64 Shop.Service::Instance(System.Int64)", instance!.Signature);
        Assert.IsTrue(instance.IsInstance);
        Assert.IsFalse(fine.IsInstance);
        Assert.IsTrue(ContractBinder.TargetOf(TestSources.Method(compilation, "Shop.Odd", "Nothing"))!.Result.IsVoid);

        Assert.IsNull(ContractBinder.TargetOf(TestSources.Method(compilation, "Shop.Money", "Cents")), "Without a callback the answer is still no target.");
    }

    [TestMethod]
    public void ConstantsAreFoldedIntoTheTypeOfTheirPosition()
    {
        Same(Eq(Ir.R, IrExpr.Int64(0)), Ensures("(a, b, r) => r == 0"));
        Same(Eq(Ir.R, IrExpr.Int64(0)), Ensures("(a, b, r) => r == default(long)"));
        Same(Eq(Ir.R, IrExpr.Int64(3)), Ensures("(a, b, r) => r == 1L + 2L"));
        Same(Eq(Ir.R, IrExpr.Int64(-1)), Ensures("(a, b, r) => r == -1L"));
        Same(Ir.Bin(IrOp.Or, Eq(Ir.R, Ir.A), IrExpr.Bool(false)), Ensures("(a, b, r) => r == a || !true"));
        Same(IrExpr.Bool(true), Ensures("(a, b, r) => 2 > 1"));
        Same(Eq(N, IrExpr.Int32(7)), Ensures("(a, b, r) => b == 7", Scale));
    }

    [TestMethod]
    public void ConstantLocalIsInlinedAndMutableLocalIsACapture()
    {
        const string source = """
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static IRule Make()
                {
                    KIND long limit = 5;
                    return Verify.For<long, long, long>(Calc.Diff).Rule("R38").Ensures((a, b, r) => r == limit);
                }
            }
            """;
        var constant = BindSource(source.Replace("KIND", "const"));
        Assert.IsEmpty(constant.Diagnostics);
        Same(Eq(Ir.R, IrExpr.Int64(5)), constant.Rules.Single().Rule.Ensures);

        var mutable = BindSource(source.Replace("KIND ", ""));
        Assert.IsEmpty(mutable.Rules);
        var diagnostic = mutable.Diagnostics.Single();
        Assert.AreEqual("SEL1004", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "limit", occurrence: 1);
        StringAssert.Contains(diagnostic.GetMessage(), "'limit'");
    }

    [TestMethod]
    public void NegationKeepsItsOverflowModeAndWidth()
    {
        Same(Eq(Ir.R, IrExpr.Unary(IrOp.Neg, IrType.Int64, false, Ir.A)), Ensures("(a, b, r) => r == -a"));
        Same(Eq(Ir.R, IrExpr.Unary(IrOp.Neg, IrType.Int64, true, Ir.A)), Ensures("(a, b, r) => r == checked(-a)"));
        Same(Eq(Ir.R, IrExpr.Widen(IrExpr.Unary(IrOp.Neg, IrType.Int32, false, N))), Ensures("(a, b, r) => r == -b", Scale));
    }

    [TestMethod]
    public void IdentityCastIsTransparent()
        => Same(Eq(Ir.R, Ir.A), Ensures("(a, b, r) => (long)r == a"));

    [TestMethod]
    public void ExplicitWideningCastBecomesWiden()
        => Same(Eq(Ir.R, IrExpr.Widen(N)), Ensures("(a, b, r) => r == (long)b", Scale));

    [TestMethod]
    public void UnsupportedUnaryOperatorsAreReportedAtTheOperator()
    {
        var complement = Rejected("(a, b, r) => r == +a").Single();
        Assert.AreEqual("SEL1001", complement.Id);
        TestSources.AssertAt(complement, "+a");
        StringAssert.Contains(complement.GetMessage(), "'+a'");

        var plus = Rejected("(a, b, r) => r == +a").Single();
        Assert.AreEqual("SEL1001", plus.Id);
        TestSources.AssertAt(plus, "+a");
        StringAssert.Contains(plus.GetMessage(), "'+a'");
    }

    [TestMethod]
    public void ConstructsWithoutATranslationAreQuotedAndLongOnesShortened()
    {
        const string array = "new long[] { 1000000000L, 2000000000L, 3000000000L, 4000000000L, 5000000000L }[0]";
        var diagnostic = Rejected("(a, b, r) => r == " + array).Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
        TestSources.AssertAt(diagnostic, array);
        StringAssert.Contains(diagnostic.GetMessage(), "'" + array.Substring(0, 57) + "...'");

        var literal = Rejected("(a, b, total) => total == 1.5");
        Assert.HasCount(2, literal, TestSources.Show(literal));
        var unsupported = TestSources.Single(literal, "SEL1001");
        TestSources.AssertAt(unsupported, "1.5");
        StringAssert.Contains(unsupported.GetMessage(), "'1.5'");
        var conversion = TestSources.Single(literal, "SEL1006");
        TestSources.AssertAt(conversion, "total", occurrence: 1);
        StringAssert.Contains(conversion.GetMessage(), "implicit conversion from long to double");
    }

    [TestMethod]
    public void ConstantsOutsideTheProfileAreReportedThroughTheirOperands()
    {
        var negative = Rejected("(a, b, r) => r == -1.5");
        TestSources.AssertAt(TestSources.Single(negative, "SEL1001"), "1.5");
        var sum = Rejected("(a, b, r) => r == 1.5 + 2.5");
        CollectionAssert.AreEquivalent(new[] { "SEL1006", "SEL1001", "SEL1001" }, sum.Select(d => d.Id).ToArray());
        TestSources.AssertAt(sum.Single(d => d.GetMessage().Contains("'1.5'")), "1.5");
        TestSources.AssertAt(sum.Single(d => d.GetMessage().Contains("'2.5'")), "2.5");
    }

    [TestMethod]
    public void ConversionsOutsideTheProfileNameKindAndTypes()
    {
        var doubles = Rejected("(a, b, r) => (double)1 > (double)a");
        Assert.HasCount(2, doubles, TestSources.Show(doubles));
        Assert.IsTrue(doubles.All(d => d.Id == "SEL1006"));
        var constant = doubles.Single(d => d.GetMessage().Contains("from int to double"));
        TestSources.AssertAt(constant, "(double)1");
        TestSources.AssertAt(doubles.Single(d => d.GetMessage().Contains("from long to double")), "(double)a");

        var fromDouble = Rejected("(a, b, r) => r == (long)(double)a").Single();
        TestSources.AssertAt(fromDouble, "(long)(double)a");
        StringAssert.Contains(fromDouble.GetMessage(), "explicit conversion from double to long");

        var narrowing = Rejected("(a, b, r) => (int)r == 0").Single();
        TestSources.AssertAt(narrowing, "(int)r");
        StringAssert.Contains(narrowing.GetMessage(), "narrowing conversion from long to int");

        var userDefined = Rejected("(a, b, r) => r == (long)default(Money)").Single();
        Assert.AreEqual("SEL1006", userDefined.Id);
        TestSources.AssertAt(userDefined, "(long)default(Money)");
        StringAssert.Contains(userDefined.GetMessage(), "user-defined conversion from Money to long");
    }

    [TestMethod]
    public void FailedOperandOfAWideningIsReportedOnce()
    {
        var diagnostic = Rejected("(a, b, r) => r == (long)(b << 2)", Scale).Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "b << 2");
    }

    [TestMethod]
    public void UserDefinedOperatorsAreReportedWithTheirMetadataName()
    {
        var not = Rejected("(a, b, r) => !default(Money)").Single();
        Assert.AreEqual("SEL1010", not.Id);
        TestSources.AssertAt(not, "!default(Money)");
        StringAssert.Contains(not.GetMessage(), "'op_LogicalNot'");

        var equal = Rejected("(a, b, r) => default(Money) == default(Money)").Single();
        Assert.AreEqual("SEL1010", equal.Id);
        TestSources.AssertAt(equal, "default(Money) == default(Money)");
        StringAssert.Contains(equal.GetMessage(), "'op_Equality'");
    }

    [TestMethod]
    public void PropertiesAndObjectCreationsCountAsCalls()
    {
        var property = Rejected("(a, b, r) => r == \"abc\".Length").Single();
        Assert.AreEqual("SEL1002", property.Id);
        TestSources.AssertAt(property, "\"abc\".Length");
        StringAssert.Contains(property.GetMessage(), "'\"abc\".Length'");

        var creation = Rejected("(a, b, r) => new object() == null");
        var call = TestSources.Single(creation, "SEL1002");
        TestSources.AssertAt(call, "new object()");
        var untyped = TestSources.Single(creation, "SEL1006");
        TestSources.AssertAt(untyped, "null");
        StringAssert.Contains(untyped.GetMessage(), "from ? to object");
    }

    [TestMethod]
    public void FailedBranchOfAConditionalRejectsTheRuleWithOneDiagnostic()
    {
        var diagnostic = Rejected("(a, b, r) => b == 1L ? r == System.Math.Abs(a) : r == 0L").Single();
        Assert.AreEqual("SEL1002", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "System.Math.Abs(a)");
        Same(IrExpr.Cond(IrType.Bool, Eq(Ir.B, IrExpr.Int64(1)), Eq(Ir.R, Ir.A), Eq(Ir.R, IrExpr.Int64(0))),
            Ensures("(a, b, r) => b == 1L ? r == a : r == 0L"));
    }

    [TestMethod]
    public void ParametersOfTheEnclosingMethodAndInstanceFieldsAreCaptures()
    {
        var result = BindSource("""
            using Selvage.Contracts;
            using Shop;
            public sealed class Rules
            {
                private long limit = 5;
                public IRule Make(long outer) => Verify.For<long, long, long>(Calc.Diff).Rule("R39").Ensures((a, b, r) => r == outer || r == this.limit);
            }
            """);
        Assert.IsEmpty(result.Rules);
        var captures = result.Diagnostics.Where(d => d.Id == "SEL1004").OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        Assert.HasCount(2, captures, TestSources.Show(result.Diagnostics));
        TestSources.AssertAt(captures[0], "outer", occurrence: 1);
        StringAssert.Contains(captures[0].GetMessage(), "'outer'");
        TestSources.AssertAt(captures[1], "this.limit");
        StringAssert.Contains(captures[1].GetMessage(), "'this.limit'");
    }

    [TestMethod]
    public void StatementBodiedPredicateIsRejectedWhileItIsBeingTyped()
    {
        // The compiler rejects statement bodies in expression trees itself (CS0834); the binder must not bind them either.
        const string lambda = "(a, b, r) => { var x = a; return r == x; }";
        var diagnostic = Rejected(lambda, valid: false).Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
        TestSources.AssertAt(diagnostic, lambda);
    }

    [TestMethod]
    public void DynamicNeverYieldsARule()
    {
        foreach (var predicate in new[] { "(a, b, r) => (dynamic)r == a", "(a, b, r) => ((dynamic)r).Holds()", "(a, b, r) => r == a || (dynamic)r" })
        {
            var diagnostics = Rejected(predicate, valid: false);
            Assert.IsTrue(diagnostics.All(d => d.Id is "SEL1011" or "SEL1006"), TestSources.Show(diagnostics));
            TestSources.AssertAt(diagnostics.Single(), predicate.Substring("(a, b, r) => ".Length));
        }
    }
}
