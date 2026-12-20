using Sizzle.Frontend.Binding;
using Sizzle.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sizzle.Frontend.Tests;

/// <summary>Vertraege als Attribute an der Methode: gleiche Darstellung, Meldungen am Quelltext.</summary>
[TestClass]
public sealed class AttributeContractTests
{
    private static Compilation Product(string body)
    {
        var source = "using Sizzle.Contracts;\nnamespace Shop\n{\n    public static class Calc\n    {\n" + body + "\n    }\n}\n";
        return TestCompilation.Create("// leer").RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, path: "Calc.cs"));
    }

    private const string Outstanding = """
                [Rule("I01", Title = "Restbetrag", Owner = "Fach")]
                [Requires("total >= 0L && paid >= 0L")]
                [Ensures("result >= 0L && (total >= paid ? result == checked(total - paid) : result == 0L)")]
                [Example(100L, 30L, Returns = 70L, Note = "Teilzahlung")]
                [Example(0, 0, Returns = 0)]
                public static long Outstanding(long total, long paid) => total > paid ? checked(total - paid) : 0L;
        """;

    [TestMethod]
    public void AttributeAndFluentFormGiveTheSameRepresentation()
    {
        var attributes = ContractBinder.Bind(Product(Outstanding));
        Assert.IsEmpty(attributes.Diagnostics, string.Join("\n", attributes.Diagnostics));
        var fluent = ContractBinder.Bind(TestCompilation.Create("""
            using Sizzle.Contracts;
            public static class Rules
            {
                public static readonly IRule R = Verify.For<long, long, long>(Shop2.Calc.Outstanding).Rule("I01")
                    .Requires((total, paid) => total >= 0L && paid >= 0L)
                    .Ensures((total, paid, result) => result >= 0L && (total >= paid ? result == checked(total - paid) : result == 0L));
            }
            """, product: "namespace Shop2 { public static class Calc { public static long Outstanding(long total, long paid) => 0; } }"));
        Assert.IsEmpty(fluent.Diagnostics, string.Join("\n", fluent.Diagnostics));
        Assert.AreEqual(
            IrJsonWriter.WriteRule(fluent.Rules.Single().Rule).Replace("Shop2.Calc", "Shop.Calc").Replace("\"Shop\"", "\"Shop.Contracts\""),
            IrJsonWriter.WriteRule(attributes.Rules.Single().Rule));
    }

    [TestMethod]
    public void RuleIsLocatedAtTheMethodName()
    {
        var result = ContractBinder.Bind(Product(Outstanding));
        var span = result.Rules.Single().Location.GetLineSpan();
        Assert.AreEqual("Calc.cs", span.Path);
        Assert.AreEqual("Outstanding", result.Rules.Single().Location.SourceTree!.GetText().ToString(result.Rules.Single().Location.SourceSpan));
    }

    [TestMethod]
    public void DeclaredRuleCarriesTitleOwnerAndExamples()
    {
        var declared = ContractBinder.Bind(Product(Outstanding)).Declared.Single();
        Assert.AreEqual("Restbetrag", declared.Title);
        Assert.AreEqual("Fach", declared.Owner);
        Assert.IsTrue(declared.IsContract);
        Assert.HasCount(2, declared.Examples);
        CollectionAssert.AreEqual(new[] { "100", "30" }, declared.Examples[0].Arguments.ToArray());
        Assert.AreEqual("70", declared.Examples[0].Returns);
        Assert.AreEqual("Teilzahlung", declared.Examples[0].Note);
    }

    [TestMethod]
    public void UnknownNameIsReportedInsideTheAttributeString()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("R1")]
                [Ensures("result == totl")]
                public static long Id(long total) => total;
        """));
        var diagnostic = result.Diagnostics.First();
        Assert.AreEqual("SZ1001", diagnostic.Id);
        Assert.AreEqual("Calc.cs", diagnostic.Location.GetLineSpan().Path);
        Assert.AreEqual("totl", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.IsEmpty(result.Rules);
    }

    [TestMethod]
    public void UnsupportedCallIsReportedInsideTheAttributeString()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("R1")]
                [Ensures("result == System.Math.Abs(total)")]
                public static long Id(long total) => total;
        """));
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SZ1006", diagnostic.Id);
        StringAssert.Contains(diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan), "Math.Abs");
    }

    [TestMethod]
    public void MissingEnsuresIsIncomplete()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("R1")]
                [Requires("total >= 0L")]
                public static long Id(long total) => total;
        """));
        Assert.AreEqual("SZ1005", result.Diagnostics.Single().Id);
    }

    [TestMethod]
    public void RequiresWithoutRuleIsIncomplete()
    {
        var result = ContractBinder.Bind(Product("""
                [Ensures("result == total")]
                public static long Id(long total) => total;
        """));
        Assert.AreEqual("SZ1005", result.Diagnostics.Single().Id);
    }

    [TestMethod]
    public void PrivateMethodIsRejected()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("R1")]
                [Ensures("result == total")]
                private static long Id(long total) => total;
        """));
        Assert.AreEqual("SZ1009", result.Diagnostics.Single().Id);
    }

    [TestMethod]
    public void DuplicateIdsAcrossMethodsAreReported()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("R1")] [Ensures("result == a")] public static long A(long a) => a;
                [Rule("R1")] [Ensures("result == b")] public static long B(long b) => b;
        """));
        Assert.IsTrue(result.Diagnostics.All(d => d.Id == "SZ1008"), string.Join("\n", result.Diagnostics));
        Assert.HasCount(2, result.Diagnostics);
        Assert.IsEmpty(result.Rules);
    }

    [TestMethod]
    public void ExampleNeedsOneValuePerParameterAndReturns()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("R1")]
                [Ensures("result == a")]
                [Example(1L, 2L, Returns = 1L)]
                [Example(1L)]
                public static long A(long a) => a;
        """));
        Assert.HasCount(2, result.Diagnostics);
        Assert.IsTrue(result.Diagnostics.All(d => d.Id == "SZ1005"));
    }

    [TestMethod]
    public void NamedStatementsNeedNoContract()
    {
        var result = ContractBinder.Bind(Product("""
                [Rule("F01", Statement = "Spec.Filing.F01", Proof = "FilingCil.Decide.f01", Level = "CilRefinement")]
                [Rule("F02", Statement = "Spec.Filing.F02", Proof = "FilingCil.Decide.f02", Level = "CilRefinement")]
                [Example(2, 2, Returns = 1, Rule = "F01")]
                [Example(0, 0, Returns = 0, Rule = "F02")]
                public static int Decide(int state, int action) => 0;
        """));
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
        Assert.IsEmpty(result.Rules);
        Assert.HasCount(2, result.Declared);
        Assert.AreEqual("Spec.Filing.F01", result.Declared[0].Statement);
        Assert.HasCount(1, result.Declared[0].Examples);
        Assert.AreEqual("1", result.Declared[0].Examples[0].Returns);
    }

    [TestMethod]
    public void SampleProjectsBindWithoutDiagnostics()
    {
        foreach (var file in new[] { "samples/Invoice/Invoice/Amounts.cs", "samples/Filing/Filing/Decide.cs" })
        {
            var root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "Sizzle.slnx")))
            {
                root = Path.GetDirectoryName(root)!;
            }

            var compilation = TestCompilation.Create("// leer").RemoveAllSyntaxTrees()
                .AddSyntaxTrees(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file)), path: file));
            var result = ContractBinder.Bind(compilation);
            Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
            Assert.IsNotEmpty(result.Declared);
        }
    }
}
