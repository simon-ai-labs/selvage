namespace Selvage.Frontend.Tests;

/// <summary>A clause is read by a method that calls itself for every level. Without a bound one that is too deep ended the process, with no diagnostic (issue 575).</summary>
[TestClass]
public sealed class SizeOfARuleTests
{
    private static BindingResult Bind(string body)
        => ContractBinder.Bind(TestSources.Compile($$"""
            using Selvage;
            public static class T
            {
                [Verify]
                public static int M(int a)
                {
                    {{body}}
                    return a;
                }
            }
            """));

    /// <summary>A sum of that many parameters: one level for each addition and one for the parameter.</summary>
    private static string Sum(int count) => string.Join(" + ", Enumerable.Repeat("a", count));

    private static string Clauses(string name, int count) => string.Concat(Enumerable.Range(0, count).Select(i => name == "Requires" ? $"Spec.Requires(a != {i}); " : $"Spec.{name}((int r) => r != {i}); "));

    private static void AssertRefused(string body, string place, string what)
    {
        var refused = Bind(body).Diagnostics.Single();
        Assert.AreEqual("SEL1001", refused.Id);
        TestSources.AssertAt(refused, place);
        StringAssert.Contains(refused.GetMessage(), what);
    }

    // issue 575
    [TestMethod]
    [DataRow(499)]
    [DataRow(500)]
    [DataRow(20000)]
    public void ClauseIsReadUpToTheLimitAndNamedBehindIt(int count)
    {
        var body = $"Spec.Ensures((int r) => r == {Sum(count)});";
        if (count == 499)
        {
            Assert.IsEmpty(Bind(body).Diagnostics);
            return;
        }

        AssertRefused(body, "r == " + Sum(count), "a condition with more than 500 operations inside each other");
    }

    // issue 575
    [TestMethod]
    [DataRow("Ensures")]
    [DataRow("Requires")]
    public void ClausesCountTogether(string name)
    {
        var ensures = name == "Requires" ? "Spec.Ensures((int r) => r == a);" : "";
        Assert.IsEmpty(Bind(Clauses(name, 499) + ensures).Diagnostics);
        AssertRefused(Clauses(name, 500) + ensures, "M", "more than 500 clauses and operations inside each other");
    }

    // issue 575
    [TestMethod]
    public void ClausesOfALoopCountTogetherAndOnTheirOwn()
    {
        static string Loop(string invariants) => "Spec.Ensures((int r) => r == a); while (a > 0) { " + invariants + " Spec.Decreases(() => a); a--; }";
        static string Invariants(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"Spec.Invariant(() => a != -{i + 1}); "));
        Assert.IsEmpty(Bind(Loop(Invariants(400))).Diagnostics);
        AssertRefused(Loop(Invariants(600)), "while", "more than 500 clauses and operations inside each other");
        AssertRefused(Loop($"Spec.Invariant(() => 0 == {Sum(600)});"), "0 == " + Sum(600), "a condition with more than 500 operations inside each other");
    }

    // issue 575
    [TestMethod]
    public void ConditionOfAClassIsBoundedToo()
    {
        var result = ContractBinder.Bind(TestSources.Compile($$"""
            using Selvage;
            public sealed class T
            {
                private int a;

                private void Always() { Spec.Always(a == {{Sum(600)}}); }

                [Verify]
                public int M()
                {
                    Spec.Ensures((int r) => r == 0);
                    return 0;
                }
            }
            """));
        Assert.IsTrue(result.Diagnostics.Any(d => d.Id == "SEL1001" && d.GetMessage().Contains("more than 500 operations inside each other")), TestSources.Show(result.Diagnostics));
    }

    // issue 567
    [TestMethod]
    [DataRow("")]
    [DataRow("xs != null && ")]
    public void ConditionForEntriesIsBoundedToo(string before)
    {
        static BindingResult Of(string condition) => ContractBinder.Bind(TestSources.Compile($$"""
            using System.Linq;
            using Selvage;
            public static class T
            {
                [Verify]
                public static int M(int[] xs, int a)
                {
                    Spec.Requires({{condition}});
                    Spec.Ensures((int r) => r == a);
                    return a;
                }
            }
            """));

        Assert.IsEmpty(Of(before + "xs.All(x => x > " + Sum(100) + ")").Diagnostics);
        var refused = Of(before + "xs.All(x => x > " + Sum(20000) + ")").Diagnostics.Single();
        Assert.AreEqual("SEL1001", refused.Id);
        TestSources.AssertAt(refused, before + "xs.All(x => x > " + Sum(20000) + ")");
        StringAssert.Contains(refused.GetMessage(), "a condition with more than 500 operations inside each other");
    }
}
