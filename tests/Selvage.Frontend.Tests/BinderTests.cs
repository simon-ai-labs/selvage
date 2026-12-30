namespace Selvage.Frontend.Tests;

/// <summary>A01: rule binding, unknown API, overloading and aliases.</summary>
[TestClass]
public sealed class BinderTests
{
    private const string For = "Verify.For<long, long, long>(Calc.Diff)";

    private static BindingResult Bind(string rule, string usings = "")
    {
        var compilation = TestCompilation.Create(TestCompilation.Wrap(rule, usings));
        var compileErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(compileErrors, "Test source must compile: " + string.Join("\n", compileErrors.Select(e => e.ToString())));
        return ContractBinder.Bind(compilation);
    }

    private static IrRule Single(BindingResult result)
    {
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics.Select(d => d.ToString())));
        Assert.HasCount(1, result.Rules);
        return result.Rules[0].Rule;
    }

    private static void Rejected(BindingResult result, string id)
    {
        Assert.IsEmpty(result.Rules, "A rejected rule must not be bound.");
        Assert.IsTrue(result.Diagnostics.Any(d => d.Id == id), "Expected " + id + ", got: " + string.Join(", ", result.Diagnostics.Select(d => d.Id)));
        foreach (var d in result.Diagnostics)
        {
            Assert.IsTrue(d.Location.IsInSource, "Rejected constructs have a location.");
        }
    }

    [TestMethod]
    public void BindsRuleWithExactOverloadAndSignature()
    {
        var rule = Single(Bind("""
            Verify.For<long, long, long>(Calc.Diff).Rule("R01")
                .Requires((a, b) => a >= b)
                .Ensures((a, b, r) => r == checked(a - b))
            """));
        Assert.AreEqual("R01", rule.Id);
        Assert.AreEqual("System.Int64 Shop.Calc::Diff(System.Int64,System.Int64)", rule.Target.Signature);
        Assert.AreEqual("Shop", rule.Target.Assembly);
        Assert.IsTrue(rule.Ensures.Children[1].Checked, "checked must be preserved.");
    }

    /// <summary>
    /// The binder looks at the written name before it asks the compiler. Every way to write the call has to pass that look,
    /// because a rule that does not is gone without a diagnostic.
    /// </summary>
    [TestMethod]
    [DataRow("(" + For + ").Rule(\"R01\")", "")]
    [DataRow(For + "!.Rule(\"R01\")", "")]
    [DataRow("checked(" + For + ").Rule(\"R01\")", "")]
    [DataRow(For + ".@Rule(\"R01\")", "")]
    [DataRow(For + ".\\u0052ule(\"R01\")", "")]
    [DataRow(For + ".Ru\\u200Dle(\"R01\")", "")]
    [DataRow(For + ".Ru\u200Dle(\"R01\")", "")]
    [DataRow(For + " . /* the rule */ Rule /* its name */ (id: \"R01\")", "")]
    [DataRow("(" + For + ".Rule)(\"R01\")", "")]
    [DataRow("((" + For + "!.Rule))(\"R01\")", "")]
    [DataRow("checked(" + For + ".Rule)(\"R01\")", "")]
    [DataRow("(" + For + ".Rule(\"R01\"))", "")]
    [DataRow("V.For<long, long, long>(Calc.Diff).Rule(\"R01\")", "using V = Selvage.Contracts.Verify;")]
    [DataRow("For<long, long, long>(Calc.Diff).Rule(\"R01\")", "using static Selvage.Contracts.Verify;")]
    [DataRow("global::Selvage.Contracts.Verify.For<long, long, long>(Calc.Diff).Rule(\"R01\")", "")]
    public void BindsEveryWayToWriteTheRuleCall(string call, string usings)
    {
        const string ensures = ".Ensures((a, b, r) => r == checked(a - b))";
        var plain = Single(Bind(For + ".Rule(\"R01\")" + ensures));
        Assert.AreEqual(IrJsonWriter.WriteRule(plain), IrJsonWriter.WriteRule(Single(Bind(call + ensures, usings))));
    }

    /// <summary>The neighbouring cases: the name or the delegate alone does not make a rule.</summary>
    [TestMethod]
    [DataRow("Rule(\"R01\")")]
    [DataRow("Rule<int>(\"R01\")")]
    [DataRow("Named.Rule(\"R01\")")]
    [DataRow("Make()(\"R01\")")]
    [DataRow("All[0](\"R01\")")]
    [DataRow("Named(\"R01\")")]
    [DataRow("Named?.Invoke(\"R01\")")]
    public void OwnMethodNamedRuleAndDelegateMadeFromRuleAreNoRule(string call)
    {
        var compilation = TestCompilation.Create($$"""
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                private static readonly System.Func<string, RuleBuilder<long, long, long>> Named = {{For}}.Rule;
                private static readonly System.Func<string, RuleBuilder<long, long, long>>[] All = { Named };
                private static System.Func<string, RuleBuilder<long, long, long>> Make() => Named;
                private static string Rule(string id) => id;
                private static string Rule<T>(string id) => id;
                private static string Rule(this System.Delegate named, string id) => id;
                public static object? Value() => {{call}};
            }
            """);
        Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        Assert.IsEmpty(result.Diagnostics);
    }

    [TestMethod]
    public void SelectsInt32OverloadByDelegateType()
    {
        var rule = Single(Bind("""Verify.For<int, int, int>(Calc.Diff).Rule("R02").Ensures((a, b, r) => r == a - b)"""));
        Assert.AreEqual("System.Int32 Shop.Calc::Diff(System.Int32,System.Int32)", rule.Target.Signature);
        Assert.IsFalse(rule.Ensures.Children[1].Checked, "Without checked the default unchecked applies.");
    }

    [TestMethod]
    public void ResolvesTypeAliasToRealSymbol()
    {
        var rule = Single(Bind("""Verify.For<long, long, long>(C.Diff).Rule("R03").Ensures((a, b, r) => r == b - a)""", "using C = Other.Calc;"));
        Assert.AreEqual("System.Int64 Other.Calc::Diff(System.Int64,System.Int64)", rule.Target.Signature);
    }

    /// <summary>The '@' before a keyword belongs to the source text of C#. The assembly has the name without it, and only that one is found there.</summary>
    [TestMethod]
    public void KeywordsAsNamesAreBoundAsTheAssemblyHasThem()
    {
        var result = ContractBinder.Bind(TestCompilation.Create("""
            namespace Bücher.@event.@class
            {
                public class @new { public class @if { public int @void; } }

                public static class @static
                {
                    [Selvage.Verify]
                    public static int @return(@new.@if @this)
                    {
                        Selvage.Spec.Requires(@this != null);
                        Selvage.Spec.Ensures((int r) => r == @this.@void);
                        return @this.@void;
                    }
                }
            }
            """));

        Assert.IsEmpty(result.Diagnostics, string.Join("; ", result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.AreEqual("System.Int32 Bücher.event.class.static::return(Bücher.event.class.new/if)", rule.Target.Signature);
        Assert.DoesNotContain("@", IrJsonWriter.WriteRule(rule));
    }

    [TestMethod]
    public void IgnoresLookalikeApiFromOtherNamespace()
    {
        var source = """
            namespace Fake
            {
                public static class Verify
                {
                    public static Target For(System.Func<long, long, long> f) => new Target();
                }
                public sealed class Target
                {
                    public Target Rule(string id) => this;
                    public Target Ensures(System.Func<long, long, long, bool> f) => this;
                }
                public static class Rules
                {
                    public static readonly Target R = Verify.For(Shop.Calc.Diff).Rule("R04").Ensures((a, b, r) => true);
                }
            }
            """;
        var result = ContractBinder.Bind(TestCompilation.Create(source));
        Assert.IsEmpty(result.Rules, "Only symbols from Selvage.Contracts count, not methods of the same name.");
        Assert.IsEmpty(result.Diagnostics);
    }

    [TestMethod]
    public void KeepsShortCircuitConversionAndConditional()
    {
        var rule = Single(Bind("""
            Verify.For<long, int, long>(Calc.Scale).Rule("R05")
                .Requires((a, b) => b > 0 && a <= long.MaxValue - b)
                .Ensures((a, b, r) => b == 1 ? r == a : !(r != a) || r >= -1L)
            """));
        var json = IrJsonWriter.WriteRule(rule);
        StringAssert.Contains(json, "\"op\": \"and\"");
        StringAssert.Contains(json, "{\"k\": \"widen\", \"t\": \"Int64\", \"a\": [{\"k\": \"param\", \"t\": \"Int32\", \"i\": 1}]}");
        StringAssert.Contains(json, "{\"k\": \"const\", \"t\": \"Int64\", \"v\": \"9223372036854775807\"}");
        StringAssert.Contains(json, "{\"k\": \"const\", \"t\": \"Int64\", \"v\": \"-1\"}");
        StringAssert.Contains(json, "\"k\": \"cond\"");
        Assert.IsEmpty(IrTypeChecker.Check(rule));
    }

    [TestMethod]
    public void RejectsDynamic()
    {
        // The C# compiler itself rejects dynamic in expression trees (CS1963). The binder must
        // nevertheless not obtain a rule from such a faulty compilation.
        var compilation = TestCompilation.Create(TestCompilation.Wrap(
            """Verify.For<long, long, long>(Calc.Diff).Rule("R06").Ensures((a, b, r) => (dynamic)r == a)"""));
        Assert.IsTrue(compilation.GetDiagnostics().Any(d => d.Id == "CS1963"));
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        Assert.IsTrue(result.Diagnostics.Any(d => d.Id is "SEL1011" or "SEL1001" or "SEL1006"));
    }

    [TestMethod]
    public void RejectsOverloadedOperator()
        => Rejected(Bind("""Verify.For<System.Half, System.Half>(Calc.Money).Rule("R07").Ensures((a, r) => r == a)"""), "SEL1009");

    [TestMethod]
    public void RejectsUserDefinedOperatorInsidePredicate()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R08").Ensures((a, b, r) => (long)(System.Int128)r == 1L)"""), "SEL1006");

    [TestMethod]
    public void RejectsNarrowingConversion()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R09").Ensures((a, b, r) => (int)r == 0)"""), "SEL1006");

    [TestMethod]
    public void RejectsCapturedLocalAndStaticField()
    {
        var source = """
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static long Limit = 5;
                public static IRule Make()
                {
                    long local = 3;
                    return Verify.For<long, long, long>(Calc.Diff).Rule("R10").Ensures((a, b, r) => r == local || r == Limit);
                }
            }
            """;
        Rejected(ContractBinder.Bind(TestCompilation.Create(source)), "SEL1004");
    }

    [TestMethod]
    public void RejectsMethodCallInsidePredicate()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R11").Ensures((a, b, r) => r == System.Math.Abs(a))"""), "SEL1002");

    [TestMethod]
    public void RejectsNonShortCircuitLogic()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R12").Ensures((a, b, r) => r == a & b == 0L)"""), "SEL1001");

    [TestMethod]
    [DataRow("a >> 3")]
    [DataRow("a << 2")]

    public void RejectsOperatorsWithoutAMeaningInTheModel(string value)
    {
        var refused = Bind("Verify.For<long, long, long>(Calc.Diff).Rule(\"R13\").Ensures((a, b, r) => r == " + value + ")");
        Rejected(refused, "SEL1001");
        StringAssert.Contains(refused.Diagnostics.Single().GetMessage(), "'" + value + "'", "The expression is named, not the compiler's name for the operator.");
    }

    [TestMethod]
    [DataRow("a * b", false)]
    [DataRow("checked(a * 19L)", true)]
    public void MultiplicationKeepsItsOverflowMode(string value, bool isChecked)
    {
        var bound = Bind("Verify.For<long, long, long>(Calc.Diff).Rule(\"R13\").Ensures((a, b, r) => r == " + value + ")");
        Assert.IsEmpty(bound.Diagnostics);
        var product = bound.Rules.Single().Rule.Ensures.Children[1];
        Assert.AreEqual(IrOp.Mul, product.Op);
        Assert.AreEqual(isChecked, product.Checked);
    }

    [TestMethod]
    public void RejectsInstanceGenericAndByRefTargets()
    {
        Rejected(Bind("""Verify.For<long, long>(new Service().Instance).Rule("R14").Ensures((a, r) => r == a)"""), "SEL1009");
        Rejected(Bind("""Verify.For<long, long>(Calc.Generic<int>).Rule("R15").Ensures((a, r) => r == a)"""), "SEL1009");
        Rejected(Bind("""Verify.For<long, long>(x => x).Rule("R16").Ensures((a, r) => r == a)"""), "SEL1009");
    }

    [TestMethod]
    public void RejectsNonLiteralAndMalformedRuleId()
    {
        Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("r-17").Ensures((a, b, r) => r == a)"""), "SEL1007");
        Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule(string.Concat("R", "18")).Ensures((a, b, r) => r == a)"""), "SEL1007");
    }

    [TestMethod]
    public void RejectsRuleWithoutPostcondition()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R19").Requires((a, b) => a > b)"""), "SEL1005");

    [TestMethod]
    public void RejectsDuplicateRuleIds()
    {
        var source = """
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static readonly IRule A = Verify.For<long, long, long>(Calc.Diff).Rule("R20").Ensures((a, b, r) => r == a - b);
                public static readonly IRule B = Verify.For<long, long, long>(Calc.Sum).Rule("R20").Ensures((a, b, r) => r == a + b);
            }
            """;
        var result = ContractBinder.Bind(TestCompilation.Create(source));
        Assert.IsEmpty(result.Rules, "With a duplicate identifier none of the rules may remain bound.");
        Assert.AreEqual(2, result.Diagnostics.Count(d => d.Id == "SEL1008"));
    }

    [TestMethod]
    public void OutputIsIdenticalForDifferentCheckoutPathsAndOrder()
    {
        const string rules = """
            using Selvage.Contracts;
            using Shop;
            public static class Rules
            {
                public static readonly IRule B = Verify.For<long, long, long>(Calc.Sum).Rule("R22").Ensures((a, b, r) => r == a + b);
                public static readonly IRule A = Verify.For<long, long, long>(Calc.Diff).Rule("R21").Requires((a, b) => a >= b).Ensures((a, b, r) => r == a - b);
            }
            """;
        var first = ContractBinder.Bind(TestCompilation.Create(rules, @"C:\work\one\Rules.cs"));
        var second = ContractBinder.Bind(TestCompilation.Create(rules.Replace("\n", "\r\n"), "/home/ci/two/Rules.cs"));
        var a = IrJsonWriter.Write(first.Rules.Select(r => r.Rule).ToList());
        var b = IrJsonWriter.Write(second.Rules.Select(r => r.Rule).ToList());
        Assert.AreEqual(a, b, "The same rule yields the same representation on two machines.");
        Assert.DoesNotContain("work", a);
        Assert.IsLessThan(a.IndexOf("R22", StringComparison.Ordinal), a.IndexOf("R21", StringComparison.Ordinal), "Rules are sorted by ID.");
    }

    [TestMethod]
    public void BindsInvoicePilotRules()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", "InvoiceRules.cs"));
        var product = MetadataReference.CreateFromFile(typeof(Invoice.Amounts).Assembly.Location);
        var compilation = TestCompilation.Create("// empty").RemoveAllSyntaxTrees()
            .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("global using System.Collections.Generic;\n" + source, path: "InvoiceRules.cs"))
            .AddReferences(product);
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics.Select(d => d.ToString())));
        CollectionAssert.AreEqual(new[] { "I01", "I02", "I03" }, result.Rules.Select(r => r.Rule.Id).ToArray());
        Assert.AreEqual("System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)", result.Rules[0].Rule.Target.Signature);
    }
}
