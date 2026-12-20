using Sizzle.Frontend.Binding;
using Sizzle.Frontend.Ir;
using Microsoft.CodeAnalysis;

namespace Sizzle.Frontend.Tests;

/// <summary>A01: Regelbindung, unbekannte API, Ueberladung und Aliase.</summary>
[TestClass]
public sealed class BinderTests
{
    private static BindingResult Bind(string rule, string usings = "")
    {
        var compilation = TestCompilation.Create(TestCompilation.Wrap(rule, usings));
        var compileErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(compileErrors, "Testquelle muss uebersetzbar sein: " + string.Join("\n", compileErrors.Select(e => e.ToString())));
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
        Assert.IsEmpty(result.Rules, "Eine abgelehnte Regel darf nicht gebunden werden.");
        Assert.IsTrue(result.Diagnostics.Any(d => d.Id == id), "Erwartet " + id + ", erhalten: " + string.Join(", ", result.Diagnostics.Select(d => d.Id)));
        foreach (var d in result.Diagnostics)
        {
            Assert.IsTrue(d.Location.IsInSource, "Abgelehnte Konstrukte haben einen Ort.");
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
        Assert.IsTrue(rule.Ensures.Children[1].Checked, "checked muss erhalten bleiben.");
    }

    [TestMethod]
    public void SelectsInt32OverloadByDelegateType()
    {
        var rule = Single(Bind("""Verify.For<int, int, int>(Calc.Diff).Rule("R02").Ensures((a, b, r) => r == a - b)"""));
        Assert.AreEqual("System.Int32 Shop.Calc::Diff(System.Int32,System.Int32)", rule.Target.Signature);
        Assert.IsFalse(rule.Ensures.Children[1].Checked, "Ohne checked gilt der Standard unchecked.");
    }

    [TestMethod]
    public void ResolvesTypeAliasToRealSymbol()
    {
        var rule = Single(Bind("""Verify.For<long, long, long>(C.Diff).Rule("R03").Ensures((a, b, r) => r == b - a)""", "using C = Other.Calc;"));
        Assert.AreEqual("System.Int64 Other.Calc::Diff(System.Int64,System.Int64)", rule.Target.Signature);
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
        Assert.IsEmpty(result.Rules, "Nur Symbole aus Sizzle.Contracts zaehlen, nicht gleichnamige Methoden.");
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
        // Der C#-Compiler lehnt dynamic in Ausdrucksbaeumen selbst ab (CS1963). Der Binder darf
        // aus einer solchen fehlerhaften Uebersetzung trotzdem keine Regel gewinnen.
        var compilation = TestCompilation.Create(TestCompilation.Wrap(
            """Verify.For<long, long, long>(Calc.Diff).Rule("R06").Ensures((a, b, r) => (dynamic)r == a)"""));
        Assert.IsTrue(compilation.GetDiagnostics().Any(d => d.Id == "CS1963"));
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        Assert.IsTrue(result.Diagnostics.Any(d => d.Id is "SIZ1011" or "SIZ1001" or "SIZ1006"));
    }

    [TestMethod]
    public void RejectsOverloadedOperator()
        => Rejected(Bind("""Verify.For<decimal, decimal>(Calc.Money).Rule("R07").Ensures((a, r) => r == a)"""), "SIZ1009");

    [TestMethod]
    public void RejectsUserDefinedOperatorInsidePredicate()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R08").Ensures((a, b, r) => (decimal)r == 1m)"""), "SIZ1006");

    [TestMethod]
    public void RejectsNarrowingConversion()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R09").Ensures((a, b, r) => (int)r == 0)"""), "SIZ1006");

    [TestMethod]
    public void RejectsCapturedLocalAndStaticField()
    {
        var source = """
            using Sizzle.Contracts;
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
        Rejected(ContractBinder.Bind(TestCompilation.Create(source)), "SIZ1004");
    }

    [TestMethod]
    public void RejectsMethodCallInsidePredicate()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R11").Ensures((a, b, r) => r == System.Math.Abs(a))"""), "SIZ1002");

    [TestMethod]
    public void RejectsNonShortCircuitLogic()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R12").Ensures((a, b, r) => r == a & b == 0L)"""), "SIZ1001");

    [TestMethod]
    public void RejectsMultiplication()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R13").Ensures((a, b, r) => r == a * b)"""), "SIZ1001");

    [TestMethod]
    public void RejectsInstanceGenericAndByRefTargets()
    {
        Rejected(Bind("""Verify.For<long, long>(new Service().Instance).Rule("R14").Ensures((a, r) => r == a)"""), "SIZ1009");
        Rejected(Bind("""Verify.For<long, long>(Calc.Generic<int>).Rule("R15").Ensures((a, r) => r == a)"""), "SIZ1009");
        Rejected(Bind("""Verify.For<long, long>(x => x).Rule("R16").Ensures((a, r) => r == a)"""), "SIZ1009");
    }

    [TestMethod]
    public void RejectsNonLiteralAndMalformedRuleId()
    {
        Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("r-17").Ensures((a, b, r) => r == a)"""), "SIZ1007");
        Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule(string.Concat("R", "18")).Ensures((a, b, r) => r == a)"""), "SIZ1007");
    }

    [TestMethod]
    public void RejectsRuleWithoutPostcondition()
        => Rejected(Bind("""Verify.For<long, long, long>(Calc.Diff).Rule("R19").Requires((a, b) => a > b)"""), "SIZ1005");

    [TestMethod]
    public void RejectsDuplicateRuleIds()
    {
        var source = """
            using Sizzle.Contracts;
            using Shop;
            public static class Rules
            {
                public static readonly IRule A = Verify.For<long, long, long>(Calc.Diff).Rule("R20").Ensures((a, b, r) => r == a - b);
                public static readonly IRule B = Verify.For<long, long, long>(Calc.Sum).Rule("R20").Ensures((a, b, r) => r == a + b);
            }
            """;
        var result = ContractBinder.Bind(TestCompilation.Create(source));
        Assert.IsEmpty(result.Rules, "Bei doppelter Kennung darf keine der Regeln gebunden bleiben.");
        Assert.AreEqual(2, result.Diagnostics.Count(d => d.Id == "SIZ1008"));
    }

    [TestMethod]
    public void OutputIsIdenticalForDifferentCheckoutPathsAndOrder()
    {
        const string rules = """
            using Sizzle.Contracts;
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
        Assert.AreEqual(a, b, "Dieselbe Regel ergibt auf zwei Rechnern dieselbe Darstellung.");
        Assert.DoesNotContain("work", a);
        Assert.IsLessThan(a.IndexOf("R22", StringComparison.Ordinal), a.IndexOf("R21", StringComparison.Ordinal), "Regeln sind nach ID sortiert.");
    }

    [TestMethod]
    public void BindsInvoicePilotRules()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", "InvoiceRules.cs"));
        var product = MetadataReference.CreateFromFile(typeof(Invoice.Amounts).Assembly.Location);
        var compilation = TestCompilation.Create("// leer").RemoveAllSyntaxTrees()
            .AddSyntaxTrees(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("global using System.Collections.Generic;\n" + source, path: "InvoiceRules.cs"))
            .AddReferences(product);
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics.Select(d => d.ToString())));
        CollectionAssert.AreEqual(new[] { "I01", "I02", "I03" }, result.Rules.Select(r => r.Rule.Id).ToArray());
        Assert.AreEqual("System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)", result.Rules[0].Rule.Target.Signature);
    }
}
