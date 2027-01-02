namespace Selvage.Frontend.Tests;

/// <summary><c>Any</c> and <c>All</c> over an array or a list in a clause (ADR-63).</summary>
[TestClass]
public class PredicateContractTests // issue 118
{
    private static string Source(string clause, string head) => $$"""
        using Selvage;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Linq;
        public enum Tone { Low, High }
        public sealed class Line { public int Units; public string Name; public Line Next; public int[] Parts; public static bool Good(Line x) => true; }
        public class Open { public int Units; } public struct Coin { public int Cents; }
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
    [DataRow("a.All(Line.Good)", "Line.Good", "a condition for entries that is no lambda")]
    [DataRow("a.All(x => x != null && x.Parts != null && x.Parts.Length > 0)", "x != null && x.Parts != null && x.Parts.Length > 0", "reads an array")]
    [DataRow("a.All(x => a.All(y => y != null))", "a.All(y => y != null)", "inside of another one")]
    public void OtherConditionsAreRefusedWhereTheyStand(string clause, string at, string reason)
    {
        var diagnostic = Bound(clause, "List<Line> a, int k").Diagnostics.Single();
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), reason);
        Assert.AreEqual("SEL1001", diagnostic.Id);
    }

    [TestMethod]
    [DataRow("Kept.All(x => x > 0)", "Kept.All(x => x > 0)", "it needs a parameter")]
    [DataRow("c.All(x => x)", "c.All(x => x)", "it needs a parameter")]
    public void FieldsAndOtherEntriesAreRefused(string clause, string at, string reason)
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile(Source("(bool r) => " + clause, "bool M(int[] b, bool[] c)"))).Diagnostics.Single();
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), reason);
    }

    [TestMethod]
    [DataRow("a.First(x => x > 0) == 1", "a.First(x => x > 0)")]
    [DataRow("a.FirstOrDefault(x => x > 0) == 1", "a.FirstOrDefault(x => x > 0)")]
    [DataRow("a.First() == 1", "a.First()")]
    [DataRow("a.LongCount(x => x > 0) == 1", "a.LongCount(x => x > 0)")]
    [DataRow("known.Any()", "known.Any()")]
    [DataRow("known.Count(x => x > 0) == 1", "known.Count(x => x > 0)")]
    public void OtherMethodsOfLinqAreRefusedWhereTheyStand(string clause, string at) // issue 568
    {
        var diagnostic = Bound(clause, "int[] a, HashSet<int> known").Diagnostics.Single();
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.AreEqual(clause.StartsWith("known.Count", StringComparison.Ordinal) ? "SEL1001" : "SEL1002", diagnostic.Id);
    }

    /// <summary>The number of entries that meet a condition (ADR-74).</summary>
    [TestMethod] // issue 568
    [DataRow("a.Count(x => x > 0) == 1", new[] { 1, -2 }, true)]
    [DataRow("a.Count(x => x > 0) == 1", new[] { 1, 2 }, false)]
    [DataRow("a.Count(x => x > 0) == 0", new int[0], true)]
    [DataRow("Enumerable.Count(a, (x) => x == 3) >= 2", new[] { 3, 4, 3 }, true)]
    [DataRow("a.Count(x => x > 0) + a.Count(x => x > 0) == 2", new[] { 1 }, true, DisplayName = "the same number twice is one observation")]
    public void TheNumberOfEntriesThatMeetAConditionIsThatOfCount(string clause, int[] entries, bool holds)
    {
        foreach (var type in new[] { "int[]", "List<int>", "IReadOnlyList<int>", "IEnumerable<int>" })
        {
            var rule = Bind(clause, type + " a");
            var counted = rule.Observed.Single(o => o.Kind == IrObservationKind.Items);
            Assert.AreEqual(IrType.Int32, counted.Type);
            Assert.AreEqual(holds, Holds(rule, Numbers(entries)));
            Assert.IsFalse(Holds(rule, null), "C# throws for null, so the clause does not hold.");
            StringAssert.Contains(LeanEmitter.ProgramContract(rule, c => c, f => f.ToString()), "false, none, true⟩");
        }

        Assert.HasCount(2, Bind("a.Count(x => x > 0) == 1 == a.All(x => x > 0)", "int[] a").Observed.Where(o => o.Kind == IrObservationKind.Items), "All with the same condition is another observation.");
    }

    /// <summary>Without a condition it is a question about the length.</summary>
    [TestMethod] // issue 568
    [DataRow("a.Any()", new[] { 1 }, true)]
    [DataRow("a.Any()", new int[0], false)]
    [DataRow("!a.Any()", new int[0], true)]
    [DataRow("a.Count() == 2", new[] { 1, 2 }, true)]
    [DataRow("Enumerable.Count(a) == a.Count()", new[] { 1, 2 }, true)]
    public void AnyAndCountWithoutAConditionReadTheLength(string clause, int[] entries, bool holds)
    {
        foreach (var type in new[] { "int[]", "List<int>", "IReadOnlyCollection<int>", "IEnumerable<int>" })
        {
            var rule = Bind(clause, type + " a");
            Assert.AreEqual(IrArray.Length, rule.Observed.Single().Place.Fields.Single());
            Assert.AreEqual(holds, Holds(rule, Numbers(entries)));
            Assert.IsFalse(Holds(rule, null), "C# throws for null, so the clause does not hold.");
        }

        Bind("a.Any() && a.Count() < 9", "List<string> a");
    }

    /// <summary>The number of entries that are structs brings the same condition along as <c>All</c> does: none of them is null (ADR-77).</summary>
    [TestMethod] // issue 571
    public void TheNumberOfStructsNeedsThemToBeThere()
    {
        var rule = BindWhole("Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count(x => x.Low > 0));", "List<Range> a", "int");

        Assert.Contains(o => o.Kind == IrObservationKind.Items && !o.IsCount, rule.Observed);
        Assert.AreEqual(IrOp.And, rule.Requires!.Op);
    }

    /// <summary>C# throws for the first entry if an object of the call is missing, and then there is no number.</summary>
    [TestMethod] // issue 568
    public void ANumberThatNeedsAMissingObjectIsAnErrorAsSoonAsThereIsAnEntry()
    {
        var rule = BindWhole("Spec.Ensures((int r) => r == a.Count(x => x < limits.Max));", "int[] a, Limits limits", "int");

        Assert.IsTrue(Ensured(rule, Number(0), This(), Numbers(1), null).IsOverflow);
        Assert.IsTrue(Ensured(rule, Number(0), This(), Numbers(), null).IsTrue);
        Assert.IsTrue(Ensured(rule, Number(1), This(), Numbers(1, 5), Of(1, "Limits", ("Max", Number(3)))).IsTrue);
    }

    /// <summary>The record calls the number an <c>Int32</c>; a comparison is a <c>Bool</c>.</summary>
    [TestMethod] // issue 568
    public void TheRepresentationTellsANumberFromAComparison()
    {
        StringAssert.Contains(IrJsonWriter.WriteRule(Bind("a.Count(x => x > 0) == 1", "int[] a")), "{\"o\": \"items\", \"t\": \"Int32\"");
        StringAssert.Contains(IrJsonWriter.WriteRule(Bind("a.All(x => x > 0)", "int[] a")), "{\"o\": \"items\", \"t\": \"Bool\"");
    }

    /// <summary>The entries before a position, as <c>Take</c> has them: none for a negative number, all beyond the end.</summary>
    [TestMethod] // issue 580
    [DataRow("a.Take(k).All(x => x > 0)", 2, true)]
    [DataRow("a.Take(k).All(x => x > 0)", 3, false)]
    [DataRow("a.Take(k).All(x => x > 0)", 9, false)]
    [DataRow("a.Take(k).All(x => x > 0)", int.MaxValue, false)]
    [DataRow("a.Take(k).All(x => x > 5)", 0, true)]
    [DataRow("a.Take(k).All(x => x > 5)", -1, true)]
    [DataRow("a.Take(k).All(x => x > 5)", int.MinValue, true)]
    [DataRow("a.Take(k).Any(x => x == 2)", 1, false)]
    [DataRow("a.Take(k).Any(x => x == 2)", 2, true)]
    [DataRow("!Enumerable.Take(a, (k)).Any(x => x == 2)", 1, true)]
    [DataRow("a.Take(k).Count(x => x > 0) == 1", 1, true, DisplayName = "the number of the first")] // issue 568
    [DataRow("a.Take(k).Count(x => x > 0) == 2", 2, true, DisplayName = "the number of the first two")]
    [DataRow("a.Take(k).Count(x => x > 0) == 2", 9, true, DisplayName = "the number of all")]
    [DataRow("a.Take(k).Count(x => x > 0) == 0", int.MinValue, true, DisplayName = "the number of none")]
    [DataRow("a.Take(k).Count(x => x > 0) == a.Count(x => x > 0)", 1, false, DisplayName = "the number of some and of all")]
    public void TakeCountsTheEntriesBeforeAPosition(string clause, int k, bool holds)
    {
        foreach (var type in new[] { "int[]", "List<int>" })
        {
            var rule = Bind(clause, type + " a, int k");
            Assert.IsEmpty(IrTypeChecker.Check(rule));
            IrValue Of(IrObject? a) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([a, Number(k)], [a, Number(k)], True).Read(rule), True);
            Assert.AreEqual(holds, Of(Numbers(1, 2, -3)).IsTrue);
            Assert.IsTrue(Of(null).IsOverflow, "C# throws for null.");
        }
    }

    [TestMethod] // issue 580
    public void TakeReadsTheResultAndAFieldBeforeOrAfterTheCall()
    {
        var rule = BindWhole("Spec.Ensures((int r) => a.Take(r).All(x => x != k) && a.Take(Spec.Old(Limit)).All(x => x > 0));", "int[] a, int k", "int");
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        IrValue Of(int result, int before, int after) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([This(before), Numbers(1, 2, -3), Number(-3)], [This(after), Numbers(1, 2, -3), Number(-3)], Number(result)).Read(rule), Number(result));
        Assert.IsTrue(Of(2, 2, 3).IsTrue);
        Assert.IsFalse(Of(3, 2, 2).IsTrue);
        Assert.IsFalse(Of(2, 3, 2).IsTrue);
    }

    /// <summary>C# looks at no entry and so reads nothing of the call if the number is zero.</summary>
    [TestMethod] // issue 580
    public void AMissingObjectIsNoErrorWhereNoEntryCounts()
    {
        var rule = BindWhole("Spec.Ensures((bool r) => a.Take(k).All(x => x < limits.Max));", "int[] a, int k, Limits limits");
        Assert.IsTrue(Ensured(rule, True, This(), Numbers(1), Number(0), null).IsTrue);
        Assert.IsTrue(Ensured(rule, True, This(), Numbers(1), Number(-1), null).IsTrue);
        Assert.IsTrue(Ensured(rule, True, This(), Numbers(1), Number(1), null).IsOverflow);
    }

    [TestMethod] // issues 568 and 580
    public void ANumberNeedsAMissingObjectOnlyIfAnEntryCounts()
    {
        var rule = BindWhole("Spec.Ensures((int r) => r == a.Take(k).Count(x => x < limits.Max));", "int[] a, int k, Limits limits", "int");
        Assert.IsTrue(Ensured(rule, Number(0), This(), Numbers(1), Number(0), null).IsTrue);
        Assert.IsTrue(Ensured(rule, Number(0), This(), Numbers(1), Number(1), null).IsOverflow);
        Assert.IsTrue(Ensured(rule, Number(1), This(), Numbers(1, 2), Number(1), Of(1, "Limits", ("Max", Number(3)))).IsTrue);
    }

    [TestMethod] // issue 580
    [DataRow("a.Take(k + 1).All(x => x > 0)", "k + 1", "SEL1001")]
    [DataRow("a.Take(3).All(x => x > 0)", "3", "SEL1001")]
    [DataRow("a.Take(..k).All(x => x > 0)", "..k", "SEL1001")]
    [DataRow("a.Take(k).Take(k).All(x => x > 0)", "a.Take(k)", "SEL1002")]
    [DataRow("a.Take(k).Count() > 0", "a.Take(k)", "SEL1002")]
    public void AnotherNumberOfEntriesIsRefusedWhereItStands(string clause, string at, string code)
    {
        var diagnostic = Bound(clause, "int[] a, int k").Diagnostics.Single();
        Assert.AreEqual(code, diagnostic.Id);
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    private const string Limits = "public sealed class Limits { public int Max; public Limits Next; public string Name; public int[] Parts; public HashSet<int> Known; } public struct Range { public int Low; }";

    private static BindingResult Whole(string clauses, string head, string result = "bool", string fields = "") => ContractBinder.Bind(TestSources.Compile($$"""
        using Selvage;
        using System.Collections.Generic;
        using System.Linq;
        public sealed class Line { public int Units; public string Name; }
        {{Limits}}
        public sealed class T
        {
            public int Limit; public readonly Limits Own; {{fields}}
            [Verify]
            public {{result}} M({{head}})
            {
                {{clauses}}
                return default;
            }
        }
        """));

    private static IrRule BindWhole(string clauses, string head, string result = "bool")
    {
        var bound = Whole(clauses, head, result);
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        return bound.Rules.Single().Rule;
    }

    private static IrObject Of(int id, string type, params (string Name, object? Value)[] fields)
    {
        var made = new IrObject(id, type);
        foreach (var (name, value) in fields)
        {
            made.Fields[new IrField(type, name)] = value;
        }

        return made;
    }

    private static IrValue Number(int value) => IrValue.Of(IrType.Int32, value);

    private static IrValue Ensured(IrRule rule, IrValue result, params object?[] arguments) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(arguments, arguments, result).Read(rule), result);

    private static IrObject This(int limit = 0, object? own = null) => Of(100, "T", ("Limit", Number(limit)), ("Own", own));

    [TestMethod] // issue 567
    public void TwoConditionsInOneRuleKeepTheirMeaning()
    {
        var rule = BindWhole("Spec.Ensures((bool r) => r == (a.All(x => x > 0) && !a.Any(x => x > 9) || b.All(x => x == 1)));", "int[] a, List<int> b");

        Assert.HasCount(3, rule.Observed.Where(o => o.Kind == IrObservationKind.Items));
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.IsTrue(Ensured(rule, True, This(), Numbers(1, 9), Numbers(2)).IsTrue);
        Assert.IsFalse(Ensured(rule, True, This(), Numbers(1, 10), Numbers(2)).IsTrue);
        Assert.IsTrue(Ensured(rule, True, This(), Numbers(1, 10), Numbers(1)).IsTrue);
    }

    [TestMethod] // issue 567
    [DataRow("a.All(x => x <= k)", 3, true)]
    [DataRow("a.All(x => x <= k)", 1, false)]
    [DataRow("a.All(x => x <= Limit)", 1, true, DisplayName = "a field of this")]
    [DataRow("a.Any(x => x == k)", 2, true)]
    [DataRow("a.All(x => x <= k && x < Spec.Old(Limit))", 2, true)]
    public void AConditionNamesParametersAndFields(string clause, int k, bool holds)
        => Assert.AreEqual(holds, Ensured(BindWhole("Spec.Ensures((bool r) => " + clause + ");", "int[] a, int k"), True, This(7), Numbers(1, 2), Number(k)).IsTrue);

    [TestMethod] // issue 567
    public void AConditionNamesTheResult()
    {
        var rule = BindWhole("Spec.Ensures((int r) => a.All(x => x <= r) && a.Any(x => x == r));", "int[] a", "int");

        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.IsTrue(Ensured(rule, Number(5), This(), Numbers(5, 2)).IsTrue);
        Assert.IsFalse(Ensured(rule, Number(6), This(), Numbers(5, 2)).IsTrue);
        Assert.IsFalse(Ensured(rule, Number(2), This(), Numbers(5, 2)).IsTrue);
    }

    /// <summary>C# throws for the first entry if <c>limits</c> is null, and not at all without an entry.</summary>
    [TestMethod] // issue 567
    [DataRow("a.All(x => x < limits.Max)")]
    [DataRow("!a.All(x => x < limits.Max)")]
    [DataRow("a.Any(x => limits.Max > x)")]
    [DataRow("a.All(x => limits.Max > x && x > 0)")]
    [DataRow("a.All(x => limits.Next == null || x > 0)")]
    public void AMissingObjectOfTheCallIsAnErrorAsSoonAsThereIsAnEntry(string clause)
    {
        var rule = BindWhole("Spec.Ensures((bool r) => r == " + clause + ");", "int[] a, Limits limits");

        Assert.IsTrue(Ensured(rule, True, This(), Numbers(1), null).IsOverflow);
        Assert.IsTrue(Ensured(rule, IrValue.Of(false), This(), Numbers(1), null).IsOverflow);
        Assert.IsFalse(Ensured(rule, True, This(), Numbers(), null).IsOverflow);
        Assert.IsFalse(Ensured(rule, True, This(), Numbers(1), Of(1, "Limits", ("Max", Number(3)), ("Next", null))).IsOverflow);
    }

    [TestMethod] // issue 567
    [DataRow("a.All(x => limits != null && x < limits.Max)")]
    [DataRow("a.All(x => limits == null || limits.Next == null || x < limits.Next.Max)")]
    [DataRow("a.All(x => limits == null ? x > 0 : x < limits.Max)")]
    [DataRow("a.All(x => x > range.Low)")]
    [DataRow("a.All(x => x > 0 && x > Limit)")]
    [DataRow("a.All(x => limits.Max > x && limits.Max > 0)")]
    [DataRow("a.All(x => x < a.Length)")]
    public void AConditionThatHasAValueForEveryCallIsAccepted(string clause) => BindWhole("Spec.Ensures((bool r) => " + clause + ");", "int[] a, Limits limits, Range range");

    /// <summary>The rule says nothing about a call without the object, so it is there.</summary>
    [TestMethod] // issue 567
    [DataRow("Spec.Requires(limits != null); Spec.Ensures((bool r) => a.All(x => x > 0 && x < limits.Max));")]
    [DataRow("Spec.Requires(limits is not null && k > 0); Spec.Ensures((bool r) => a.All(x => x > 0 && x < limits.Max));")]
    [DataRow("Spec.Requires(a != null && (null != limits) && a.All(x => x > 0 && x < limits.Max)); Spec.Ensures((bool r) => r);")]
    [DataRow("Spec.Requires(Own != null && Own.Next != null); Spec.Ensures((bool r) => a.All(x => x > 0 && x < Spec.Old(Own.Next.Max)));")]
    public void WhatThePreconditionAsksForIsThere(string clauses) => BindWhole(clauses, "int[] a, Limits limits, int k");

    [TestMethod] // issue 567
    [DataRow("Spec.Requires(limits != null || k > 0); Spec.Ensures((bool r) => a.All(x => x > 0 && x < limits.Max));")]
    [DataRow("Spec.Requires(limits == null); Spec.Ensures((bool r) => a.All(x => x > 0 && x < limits.Max));")]
    [DataRow("Spec.Requires(Own != null); Spec.Ensures((bool r) => a.All(x => x > 0 && x < Own.Max));", DisplayName = "the call can change the field")]
    [DataRow("Spec.Ensures((bool r) => limits != null); Spec.Ensures((bool r) => a.All(x => x > 0 && x < limits.Max));")]
    public void WhatNoPreconditionAsksForMayBeMissing(string clauses)
        => StringAssert.Contains(Whole(clauses, "int[] a, Limits limits, int k").Diagnostics.Single().GetMessage(), "ends in an exception for some entry");

    /// <summary>C# reaches what stands behind a condition only for some entries, and a rule cannot say for which.</summary>
    [TestMethod] // issue 567
    [DataRow("a.All(x => x > 0 && x < limits.Max)", "x > 0 && x < limits.Max", "ends in an exception for some entry", "SEL1001")]
    [DataRow("a.Any(x => limits == null && x < limits.Max)", "limits == null && x < limits.Max", "ends in an exception for some entry", "SEL1001")]
    [DataRow("a.All(x => x == 0 ? limits.Max > 0 : true)", "x == 0 ? limits.Max > 0 : true", "ends in an exception for some entry", "SEL1001")]
    [DataRow("a.All(x => checked(x + k) > 0)", "checked(x + k) > 0", "ends in an exception for some entry", "SEL1001")]
    [DataRow("a.All(x => x < a[0])", "x < a[0]", "reads an array", "SEL1001")]
    [DataRow("a.All(x => limits != null && limits.Known.Contains(x))", "limits != null && limits.Known.Contains(x)", "reads an array", "SEL1001")]
    [DataRow("a.All(x => Spec.SameValues(a, a))", "Spec.SameValues(a, a)", "a comparison of arrays or lists inside of a condition for entries", "SEL1001")]
    [DataRow("a.All(x => a.All(y => y > x))", "a.All(y => y > x)", "inside of another one", "SEL1001")]
    [DataRow("a.Count(x => x > 0 && x < limits.Max) == 1", "x > 0 && x < limits.Max", "ends in an exception for some entry", "SEL1001")]
    public void WhatACallCannotSayForEveryEntryIsRefusedWhereItStands(string clause, string at, string reason, string id)
    {
        var diagnostic = Whole("Spec.Ensures((bool r) => " + clause + ");", "int[] a, int k, Limits limits").Diagnostics.Single();

        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), reason);
        Assert.AreEqual(id, diagnostic.Id);
    }

    [TestMethod] // issue 567
    public void TheResultInAConditionIsAValueAndStandsAfterTheCall()
    {
        void Refused(string clauses, string result, string at, string reason)
        {
            var diagnostic = Whole(clauses, "int[] a, List<Line> b", result).Diagnostics.Single();
            Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
            StringAssert.Contains(diagnostic.GetMessage(), reason);
        }

        Refused("Spec.Ensures((Line r) => b.All(x => x != r));", "Line", "r", "a condition for entries that names a result which is no value");
        Refused("Spec.Ensures((int r) => a.All(x => x > Spec.Old(r)));", "int", "r", "Spec.Old of the result");
        Refused("Spec.Ensures((int r) => Spec.Old(a.All(x => x > r)));", "int", "r", "Spec.Old of the result");
    }

    [TestMethod] // issue 567
    public void ASecondComparisonInAnyOrderIsRefused()
    {
        var diagnostic = Whole("Spec.Ensures((bool r) => Spec.SameValuesInAnyOrder(a, b) && Spec.SameValuesInAnyOrder(b, c));", "int[] a, int[] b, int[] c").Diagnostics.Single();

        Assert.AreEqual("Spec.SameValuesInAnyOrder(b, c)", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), "a second comparison of arrays or lists in any order; a rule has at most one");
        BindWhole("Spec.Ensures((bool r) => Spec.SameValuesInAnyOrder(a, b) && Spec.SameValues(b, c) && a.All(x => x > 0));", "int[] a, int[] b, int[] c");
    }

    /// <summary>An entry is an object of the heap, and <c>Spec.Old</c> reads it as it was.</summary>
    [TestMethod] // issue 567
    public void AConditionReadsTheEntriesBeforeAndAfterTheCall()
    {
        var rule = BindWhole("Spec.Ensures((bool r) => b.All(x => x != null && x.Units == Spec.Old(x.Units) + k));", "List<Line> b, int k");
        static IrObject Lines(int units) => new(1, "") { Items = [Of(2, "Line", ("Units", Number(units)), ("Name", null))] };

        IrValue After(int units) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([This(), Lines(3), Number(2)], [This(), Lines(units), Number(2)], True).Read(rule), True);
        Assert.IsTrue(After(5).IsTrue);
        Assert.IsFalse(After(3).IsTrue);
    }

    [TestMethod] // issue 567
    public void TheRepresentationShowsWhereAConditionReads()
    {
        var json = IrJsonWriter.WriteRule(BindWhole("Spec.Ensures((int r) => a.All(x => x < k + r));", "int[] a, int k", "int"));

        StringAssert.Contains(json, """{"root": 4, "fields": [], "old": true}""");
        StringAssert.Contains(json, """{"root": "result", "fields": [], "old": false}""");
    }

    [TestMethod] // issue 580
    public void TheRepresentationShowsHowManyEntriesCount()
    {
        string Json(string clause) => IrJsonWriter.WriteRule(BindWhole("Spec.Ensures((int r) => " + clause + ");", "int[] a, int k", "int"));

        StringAssert.Contains(Json("a.Take(k).All(x => x > 0)"), """
            "p": [{"root": 1, "fields": [], "old": false}, {"root": 1, "fields": [], "old": false}, {"root": 2, "fields": [], "old": true}]
            """);
        Assert.AreNotEqual(Json("a.Take(k).All(x => x > 0)"), Json("a.Take(r).All(x => x > 0)"));
        Assert.AreNotEqual(Json("a.Take(k).All(x => x > 0)"), Json("a.All(x => x > 0)"));
        Assert.AreNotEqual(Json("a.Take(k).Count(x => x > 0) == 1"), Json("a.Count(x => x > 0) == 1"));
    }

    /// <summary>What is passed behind <c>IEnumerable</c> counts as a list, and the entries of a list can be of a class that has derived ones (ADR-77).</summary>
    [TestMethod] // issue 571
    [DataRow("IEnumerable<int> a", "a.All(x => x > 0)", "System.Collections.Generic.IEnumerable`1<System.Int32>")]
    [DataRow("IEnumerable<Tone> a", "a.Any(x => x == Tone.High)", "System.Collections.Generic.IEnumerable`1<Tone>")]
    [DataRow("IEnumerable<Line> a", "a.All(x => x != null && x.Units > 0)", "System.Collections.Generic.IEnumerable`1<Line>")]
    [DataRow("IEnumerable<Open> a", "a.Any(x => x != null && x.Units > 0)", "System.Collections.Generic.IEnumerable`1<Open>")]
    [DataRow("List<Open> a", "a.Any(x => x != null && x.Units > 0)", "System.Collections.Generic.List`1<Open>")]
    [DataRow("IReadOnlyCollection<Open> a", "a.All(x => x == null)", "System.Collections.Generic.IReadOnlyCollection`1<Open>")]
    public void ASequenceThatIsPassedIsAList(string head, string clause, string name)
    {
        var rule = Bind(clause, head);
        var slot = rule.Target.Declared[0];

        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.IsTrue(slot.IsList);
        Assert.AreEqual(name, slot.Name);
        Assert.IsFalse(Holds(rule, null), "All and Any throw for null, so the clause does not hold.");
    }

    /// <summary>An <c>ImmutableArray</c> is the array in it, and null for the one of <c>default</c> (ADR-77).</summary>
    [TestMethod] // issue 571
    [DataRow("a.Length == 2", false, false, true)]
    [DataRow("a.IsEmpty", false, true, false)]
    [DataRow("a.IsDefault", true, false, false)]
    [DataRow("a.IsDefaultOrEmpty", true, true, false)]
    [DataRow("!a.IsEmpty", false, false, true, DisplayName = "the one of default is neither empty nor not empty")]
    [DataRow("a[0] == 1", false, false, true)]
    [DataRow("a.All(x => x > 0)", false, true, true)]
    [DataRow("a.Any(x => x > 1)", false, false, true)]
    public void AnImmutableArrayIsTheArrayInIt(string clause, bool none, bool empty, bool two)
    {
        var rule = Bind(clause, "ImmutableArray<int> a");

        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.IsFalse(rule.Target.Declared[0].IsList);
        Assert.AreEqual("System.Collections.Immutable.ImmutableArray`1<System.Int32>", rule.Target.Declared[0].Name);
        Assert.AreEqual(none, Holds(rule, null));
        Assert.AreEqual(empty, Holds(rule, Numbers()));
        Assert.AreEqual(two, Holds(rule, Numbers(1, 2)));
    }

    [TestMethod] // issue 571
    [DataRow("a.Contains(1)", "a.Contains(1)", "SEL1002")]
    [DataRow("a == b", "a == b", "SEL1010")]
    [DataRow("a.First() == 1", "a.First()", "SEL1002")]
    [DataRow("a.Any()", "a.Any()", "SEL1002")]
    public void AnotherMemberOfAnImmutableArrayIsRefusedWhereItStands(string clause, string at, string code)
    {
        var diagnostic = Bound(clause, "ImmutableArray<int> a, ImmutableArray<int> b").Diagnostics.Single();

        Assert.AreEqual(code, diagnostic.Id);
        TestSources.AssertAt(diagnostic, at);
    }

    /// <summary>What can be a parameter and no result.</summary>
    [TestMethod] // issue 571
    [DataRow("IEnumerable<int>")]
    [DataRow("System.Collections.Immutable.ImmutableArray<int>")]
    public void ASequenceWithoutADescribedResultIsRefused(string type)
    {
        BindWhole("Spec.Ensures((bool r) => r);", type + " a");
        var diagnostic = Whole("Spec.Ensures((" + type + " r) => a > 0);", "int a", type).Diagnostics.Single();

        Assert.AreEqual("SEL1009", diagnostic.Id);
        StringAssert.Contains(diagnostic.GetMessage(), "return type ");
        Assert.IsEmpty(Whole("Spec.Ensures((List<Limits> r) => a > 0);", "int a", "List<Limits>").Diagnostics);
    }

    /// <summary><c>Count</c> is one of <c>IEnumerable</c>, which C# makes of the array.</summary>
    [TestMethod] // issue 571
    public void CountOfAnImmutableArrayIsRefusedWhereItStands()
    {
        var diagnostic = TestSources.Single(Bound("frozen.Count(x => x > 0) == 1", "ImmutableArray<int> frozen").Diagnostics, "SEL1001");

        TestSources.AssertAt(diagnostic, "frozen", occurrence: 1);
    }

    /// <summary>
    /// For the model an entry that is a struct is a reference and could be null. .NET has no such null, so the rule assumes that there is none, and only where a clause has a condition for the entries (ADR-77).
    /// </summary>
    [TestMethod] // issue 571
    [DataRow("List<Coin>", "a.All(x => x.Cents > 0)", 2)]
    [DataRow("IReadOnlyCollection<Coin>", "a.Any(x => x.Cents > 0)", 2)]
    [DataRow("IEnumerable<Coin>", "a.All(x => x.Cents > 0)", 2)]
    [DataRow("ImmutableArray<Coin>", "a.All(x => x.Cents > 0)", 2)]
    [DataRow("IEnumerable<(int N, Coin M)>", "a.All(x => x.N > x.M.Cents)", 2)]
    [DataRow("IEnumerable<Coin>", "a.All(x => x.Cents > 0) || a.Any(x => x.Cents < 0)", 3, DisplayName = "assumed once for two conditions")]
    [DataRow("IEnumerable<Coin>", "a == null", 0, DisplayName = "no condition")]
    [DataRow("IEnumerable<Line>", "a.All(x => x != null && x.Units > 0)", 1, DisplayName = "objects can be null")]
    public void AnEntryThatIsAStructIsNeverNull(string type, string clause, int comparisons)
    {
        var rule = Bind(clause, type + " a");

        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.HasCount(comparisons, rule.Observed.Where(o => o.Kind == IrObservationKind.Items));
        Assert.AreEqual(comparisons > 1, rule.Requires is not null);
        if (rule.Requires is { } requires)
        {
            bool Given(IrObject? entries) => IrEvaluator.Evaluate(requires, IrCall.Entered([entries]).Read(rule), True).IsTrue;
            Assert.IsTrue(Given(null), "Nothing is assumed of the list itself.");
            Assert.IsTrue(Given(new(0, "") { Items = [] }));
            Assert.IsFalse(Given(new(0, "") { Items = [null] }), "An entry that no .NET program can have.");
        }
    }

    private static IrObject Text(int id, string text)
    {
        var made = Of(id, "System.String", (IrText.Field.Name, IrValue.Of(IrType.BigInteger, IrText.Number(text))), (IrText.Length.Name, Number(text.Length)));
        made.Text = text;
        return made;
    }

    private static IrObject Texts(string?[] entries) => new(0, "") { Items = entries.Select((e, n) => e is null ? null : (object?)Text(n + 1, e)).ToList() };

    /// <summary>A string as an entry: compared with null, a literal and a parameter, and its length where null was asked for (ADR-77).</summary>
    [TestMethod] // issue 571
    [DataRow("a.All(x => x != null)", new[] { "a", null }, false)]
    [DataRow("a.All(x => x != null)", new[] { "a", "" }, true)]
    [DataRow("a.Any(x => x == \"big\")", new[] { null, "big" }, true)]
    [DataRow("a.Any(x => x == \"big\")", new[] { null, "Big" }, false)]
    [DataRow("a.Any(x => x == name)", new[] { null, "k" }, true)]
    [DataRow("a.Any(x => x == name)", new[] { null, "" }, false)]
    [DataRow("a.All(x => x != null && x.Length > 1)", new[] { "ab", "abc" }, true)]
    [DataRow("a.All(x => x != null && x.Length > 1)", new[] { "ab", "a" }, false)]
    [DataRow("a.All(x => x != null && x.Length > 1)", new[] { "ab", null }, false)]
    [DataRow("a.All(x => x is null || x.Length > 1)", new[] { "ab", null }, true)]
    [DataRow("a.Any(x => !(x == null) && x.Length == 0)", new[] { null, "" }, true)]
    [DataRow("a.Any(x => x == \"ab\" && x.Length == 2)", new[] { "ab" }, true)]
    public void AConditionAsksAStringAsAnEntry(string clause, string?[] entries, bool holds)
    {
        foreach (var type in new[] { "string[]", "List<string>", "IReadOnlyList<string>", "IEnumerable<string>", "ImmutableArray<string>" })
        {
            var rule = Bind(clause, type + " a, string name");
            Assert.IsEmpty(IrTypeChecker.Check(rule));
            object?[] arguments = [Texts(entries), Text(9, "k")];
            Assert.AreEqual(holds, IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(arguments, arguments, True).Read(rule), True).IsTrue, type);
        }
    }

    [TestMethod] // issue 571
    [DataRow("a.All(x => x.Length > 1)", "x.Length > 1")]
    [DataRow("a.All(x => x == null || x == name || name.Length > x.Length)", "x == null || x == name || name.Length > x.Length", DisplayName = "the string of the call is not asked for")]
    [DataRow("a.Any(x => x == null && x.Length > 1)", "x == null && x.Length > 1")]
    [DataRow("a.Any(x => x != \"ab\" && x.Length > 1)", "x != \"ab\" && x.Length > 1", DisplayName = "null is another text as well")]
    public void TheLengthOfAStringThatMayBeNullIsRefused(string clause, string at)
    {
        var diagnostic = TestSources.Single(Bound(clause, "List<string> a, string name").Diagnostics, "SEL1001");

        TestSources.AssertAt(diagnostic, at);
        StringAssert.Contains(diagnostic.GetMessage(), "ends in an exception for some entry");
    }

    /// <summary>An array of an open class can be one of a derived class. What a field holds behind <c>IEnumerable</c> can be a query.</summary>
    [TestMethod] // issue 571
    [DataRow("bool M(Open[] a)", "r", "M", "SEL1009", "parameter type Open[]")]
    [DataRow("bool M(Coin[] a)", "r", "M", "SEL1009", "parameter type Coin[]")]
    [DataRow("bool M((int, int)[] a)", "r", "M", "SEL1009", "parameter type (int, int)[]")]
    [DataRow("bool M(IEnumerable<int?> a)", "r", "M", "SEL1009", "parameter type System.Collections.Generic.IEnumerable<int?>")]
    [DataRow("bool M(IEnumerable<double> a)", "r", "M", "SEL1009", "parameter type System.Collections.Generic.IEnumerable<double>")]
    [DataRow("bool M(IEnumerable<object> a)", "r", "M", "SEL1009", "parameter type System.Collections.Generic.IEnumerable<object>")]
    [DataRow("bool M(System.Collections.IEnumerable a)", "r", "M", "SEL1009", "parameter type System.Collections.IEnumerable")]
    [DataRow("ImmutableArray<int> M(int a)", "a == 0", "M", "SEL1009", "return type System.Collections.Immutable.ImmutableArray<int>")]
    [DataRow("IEnumerable<int> M(int a)", "a == 0", "M", "SEL1009", "return type System.Collections.Generic.IEnumerable<int>")]
    [DataRow("bool M(Holder a)", "a.Kept == null", "a.Kept", "SEL1001", "of type System.Collections.Generic.IEnumerable<int>")]
    [DataRow("bool M(Holder a)", "a.Kept.All(x => x > 0)", "a.Kept", "SEL1001", "of type System.Collections.Generic.IEnumerable<int>")]
    public void OtherSequencesAreRefusedWhereTheyStand(string head, string clause, string at, string code, string reason)
    {
        var lambda = $"({head[..head.IndexOf(' ', StringComparison.Ordinal)]} r) => ";
        var diagnostic = TestSources.Single(ContractBinder.Bind(TestSources.Compile(Source(lambda + clause, head) + " public sealed class Holder { public IEnumerable<int> Kept; }")).Diagnostics, code);

        TestSources.AssertAt(diagnostic, at);
        StringAssert.Contains(diagnostic.GetMessage(), reason);
    }
}
