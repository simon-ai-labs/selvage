namespace Selvage.Frontend.Tests;

/// <summary><c>Any</c> and <c>All</c> over an array or a list in a clause (ADR-63).</summary>
[TestClass]
public class PredicateContractTests // issue 118
{
    private static string Source(string clause, string head) => $$"""
        using Selvage;
        using System.Collections.Generic;
        using System.Linq;
        public enum Tone { Low, High }
        public sealed class Line { public int Units; public string Name; public Line Next; public int[] Parts; public static bool Good(Line x) => true; }
        public class Open { public int Units; }
        public sealed class T
        {
            public int Limit; public int[] Kept;
            [Verify]
            public {{head}}
            {
                Spec.Ensures({{clause}});
                return default;
            }
        }
        """;

    private static BindingResult Bound(string clause, string head) => ContractBinder.Bind(TestSources.Compile(Source("(bool r) => " + clause, "static bool M(" + head + ")")));

    private static IrRule Bind(string clause, string head)
    {
        var result = Bound(clause, head);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    private static readonly IrValue True = IrValue.Of(true);

    private static bool Holds(IrRule rule, IrObject? entries) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([entries], [entries], True).Read(rule), True).IsTrue;

    private static IrObject Numbers(params int[] entries) => new(0, "") { Items = entries.Select(e => (object?)IrValue.Of(IrType.Int32, e)).ToList() };

    [TestMethod]
    [DataRow("a.All(x => x > 0)", new[] { 1, 2 }, true)]
    [DataRow("a.All(x => x > 0)", new[] { 1, 0 }, false)]
    [DataRow("a.All(x => x > 0)", new int[0], true)]
    [DataRow("a.Any(x => x > 0)", new[] { -1, 2 }, true)]
    [DataRow("a.Any(x => x > 0)", new[] { -1, 0 }, false)]
    [DataRow("a.Any(x => x > 0)", new int[0], false)]
    [DataRow("!a.Any((int x) => (x == 3))", new[] { 3 }, false)]
    [DataRow("Enumerable.All(a, x => x == 1 || x == 2)", new[] { 2, 1 }, true)]
    [DataRow("a.All(x => x > 0) && a.All(x => x > 0)", new[] { 1 }, true, DisplayName = "the same condition twice is one comparison")]
    public void TheClauseMeansWhatTheMethodDoes(string clause, int[] entries, bool holds)
    {
        foreach (var type in new[] { "int[]", "List<int>" })
        {
            var rule = Bind(clause, type + " a");
            Assert.HasCount(1, rule.Observed.Where(o => o.Kind == IrObservationKind.Items));
            Assert.AreEqual(holds, Holds(rule, Numbers(entries)));
            Assert.IsFalse(Holds(rule, null), "C# throws for null, so the clause does not hold.");
        }
    }

    [TestMethod]
    [DataRow("a.All(x => x != null && x.Units > 0)")]
    [DataRow("a.Any(x => x is not null && !(x.Name == null))")]
    [DataRow("a.All(x => x == null || x.Units > 0 && x.Units < 9)")]
    [DataRow("a.All(x => x == null ? true : x.Units > 0)")]
    [DataRow("a.Any(x => x != null && x.Next != null && x.Next.Units == 1)")]
    [DataRow("a.Any(x => !(x == null || x.Next == null) && x.Next.Units == 1)")]
    [DataRow("a.All(x => x != null && x.Name == \"big\")")]
    [DataRow("a.All(x => x != null && unchecked(x.Units + 1) > 0)")]
    [DataRow("Spec.Old(a.All(x => x != null && x.Units > 0))")]
    public void AConditionThatHasAValueForEveryEntryIsAccepted(string clause) => Bind(clause, "List<Line> a");

    [TestMethod]
    [DataRow("a.All(x => x.Units > 0)", "x.Units > 0", "ends in an exception for some entry")]
    [DataRow("a.Any(x => x == null || x.Next.Units > 0)", "x == null || x.Next.Units > 0", "ends in an exception for some entry")]
    [DataRow("a.Any(x => x == null && x.Units > 0)", "x == null && x.Units > 0", "ends in an exception for some entry")]
    [DataRow("a.All(x => x != null && checked(x.Units + 1) > 0)", "x != null && checked(x.Units + 1) > 0", "ends in an exception for some entry")]
    [DataRow("a.All(x => x != null && x.Units > k)", "k", "names something else than the entry: k")]
    [DataRow("a.All(x => r)", "r", "names something else than the entry: r")]
    [DataRow("a.All(x => x != null) && a.All(x => x == null)", "a.All(x => x == null)", "a second comparison of arrays or lists")]
    [DataRow("a.All(Line.Good)", "Line.Good", "a condition for entries that is no lambda")]
    [DataRow("a.All(x => x != null && x.Parts != null && x.Parts.Length > 0)", "x != null && x.Parts != null && x.Parts.Length > 0", "reads an array")]
    [DataRow("a.All(x => a.All(y => y != null))", "a.All(y => y != null)", "inside of another one")]
    [DataRow("a.All(x => x != null) || a.Any(x => x != null)", "a.Any(x => x != null)", "a second comparison of arrays or lists")]
    public void OtherConditionsAreRefusedWhereTheyStand(string clause, string at, string reason)
    {
        var diagnostic = Bound(clause, "List<Line> a, int k").Diagnostics.Single();
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), reason);
        Assert.AreEqual("SEL1001", diagnostic.Id);
    }

    [TestMethod]
    [DataRow("Kept.All(x => x > 0)", "Kept.All(x => x > 0)", "it needs a parameter")]
    [DataRow("Spec.SameValues(b, b) && b.All(x => x > 0)", "b.All(x => x > 0)", "a second comparison of arrays or lists")]
    [DataRow("b.All(x => x > Limit)", "Limit", "names something else than the entry")]
    [DataRow("c.All(x => x != null)", "c.All(x => x != null)", "it needs a parameter")]
    public void FieldsAndOtherEntriesAreRefused(string clause, string at, string reason)
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile(Source("(bool r) => " + clause, "bool M(int[] b, string[] c)"))).Diagnostics.Single();
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), reason);
    }

    [TestMethod]
    [DataRow("a.Any()")]
    [DataRow("a.Count(x => x > 0) == 1")]
    [DataRow("a.First(x => x > 0) == 1")]
    public void OtherMethodsOfLinqStayUnknownCalls(string clause) => TestSources.Single(Bound(clause, "int[] a").Diagnostics, "SEL1002");
}
