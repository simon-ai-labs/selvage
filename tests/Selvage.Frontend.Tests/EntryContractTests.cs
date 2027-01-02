namespace Selvage.Frontend.Tests;

/// <summary>An entry of an array or a list at a position that a parameter, a field, a variable or the result says (ADR-79).</summary>
[TestClass]
public class EntryContractTests // issue 580
{
    private static BindingResult Bound(string clause, string type = "int[]", string result = "int", string requires = "true") => ContractBinder.Bind(TestSources.Compile($$"""
        using Selvage;
        using System.Collections.Generic;
        using System.Linq;
        public sealed class Line { public int Units; public string Name; public Line Next; public int[] Parts; }
        public sealed class T
        {
            public int Limit; public int[] Kept;
            [Verify]
            public {{result}} M({{type}} a, int k, short s, long l, string[] names, Line line)
            {
                Spec.Requires({{requires}});
                Spec.Ensures(({{result}} r) => {{clause}});
                return default;
            }
        }
        """));

    private static IrRule Bind(string clause, string type = "int[]", string result = "int", string requires = "true")
    {
        var bound = Bound(clause, type, result, requires);
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        var rule = bound.Rules.Single().Rule;
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        return rule;
    }

    private static IrValue Number(int value) => IrValue.Of(IrType.Int32, value);

    private static IrObject Numbers(params int[] entries) => new(1, "") { Items = entries.Select(e => (object?)Number(e)).ToList() };

    private static IrObject Of(int id, string type, params (string Name, object? Value)[] fields)
    {
        var made = new IrObject(id, type);
        foreach (var (name, value) in fields)
        {
            made.Fields[new IrField(type, name)] = value;
        }

        return made;
    }

    private static List<object?> Arguments(object? a, int k = 0, int limit = 0, object? kept = null)
        => [Of(100, "T", ("Limit", Number(limit)), ("Kept", kept)), a, Number(k), Number(k), IrValue.Of(IrType.Int64, k), null, null];

    private static IrValue Value(IrRule rule, IReadOnlyList<object?> before, IReadOnlyList<object?> after, int result = 0)
        => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(before, after, Number(result)).Read(rule), Number(result));

    private static IrValue Value(IrRule rule, IReadOnlyList<object?> arguments, int result = 0) => Value(rule, arguments, arguments, result);

    [TestMethod]
    [DataRow("a[k] == 7", 0, true)]
    [DataRow("a[k] == 7", 1, false)]
    [DataRow("a[(k)] >= 7", 1, true)]
    [DataRow("a[s] == 7", 0, true, DisplayName = "a position of a narrower type")]
    [DataRow("a[k] == 7", 2, null, DisplayName = "the length")]
    [DataRow("a[k] == 7", -1, null)]
    [DataRow("!(a[k] == 7)", -1, null)]
    [DataRow("a[k] == 7", int.MinValue, null)]
    [DataRow("a[k] == 7", int.MaxValue, null)]
    [DataRow("k < 0 || a[k] >= 7", -1, true, DisplayName = "C# does not read it")]
    public void AnEntryIsReadWhereAParameterSays(string clause, int k, bool? holds)
    {
        foreach (var type in new[] { "int[]", "List<int>" })
        {
            var rule = Bind(clause, type);
            var value = Value(rule, Arguments(Numbers(7, 8), k));
            Assert.AreEqual(holds is null, value.IsOverflow);
            Assert.AreEqual(holds ?? false, value.IsTrue);
            Assert.AreEqual(clause.StartsWith("k < 0", StringComparison.Ordinal), !Value(rule, Arguments(null, k)).IsOverflow, "C# throws for null.");
        }
    }

    [TestMethod]
    public void TheResultIsAPosition()
    {
        var rule = Bind("r == -1 || a[r] == k");
        Assert.IsTrue(Value(rule, Arguments(Numbers(7, 8), 8), 1).IsTrue);
        Assert.IsFalse(Value(rule, Arguments(Numbers(7, 8), 8), 0).IsTrue);
        Assert.IsTrue(Value(rule, Arguments(Numbers(7, 8), 8), -1).IsTrue);
        Assert.IsTrue(Value(rule, Arguments(Numbers(7, 8), 8), 2).IsOverflow);
    }

    [TestMethod]
    public void ThePositionAndTheEntryChooseBeforeAndAfterTheCallForThemselves()
    {
        // Before the call the position is 0 and the entries are 1 and 2; after it the position is 1 and the entries are 3 and 4.
        var (before, after) = (Arguments(Numbers(1, 2), 0, 0), Arguments(Numbers(3, 4), 0, 1));
        foreach (var (read, value) in new[] { ("a[Limit]", 4), ("a[Spec.Old(Limit)]", 3), ("Spec.Old(a[Limit])", 1) })
        {
            var rule = Bind("r == " + read);
            CollectionAssert.AreEqual(new[] { value }, Enumerable.Range(0, 6).Where(r => Value(rule, before, after, r).IsTrue).ToArray(), read);
        }

        Assert.IsTrue(Value(Bind("Spec.Old(Kept[k]) == 5"), Arguments(null, 1, 0, Numbers(4, 5)), Arguments(null, 1)).IsTrue, "an array in a field");
    }

    [TestMethod]
    public void AnEntryThatIsAnObjectHasFieldsAndCanBeNull()
    {
        var big = Of(7, "Line", ("Units", Number(9)), ("Next", null), ("Parts", Numbers(1, 2)));
        IrObject lines = new(1, "") { Items = [big, null] };
        foreach (var type in new[] { "Line[]", "List<Line>" })
        {
            bool? Of(string clause, int k) => Value(Bind(clause, type), Arguments(lines, k)) is { IsOverflow: false } value ? value.IsTrue : null;
            Assert.IsTrue(Of("a[k] != null && a[k].Units > 3", 0));
            Assert.IsFalse(Of("a[k] != null && a[k].Units > 3", 1));
            Assert.IsFalse(Of("a[k] is null", 0));
            Assert.IsTrue(Of("a[k] is null", 1));
            Assert.IsNull(Of("a[k] is null", 2));
            Assert.IsNull(Of("a[k].Units > 3", 1));
            Assert.IsTrue(Of("a[k].Next == null", 0));
            Assert.IsTrue(Of("a[k].Parts.Length == 2 && a[k].Parts[1] == 2", 0));
        }
    }

    [TestMethod]
    public void APreconditionReadsTheEntryBeforeTheCall()
    {
        var rule = Bind("r == 0", requires: "a != null && k >= 0 && k < a.Length && a[k] > 0");
        Assert.IsTrue(IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered(Arguments(Numbers(0, 1), 1)).Read(rule), null).IsTrue);
        Assert.IsFalse(IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered(Arguments(Numbers(0, 1), 0)).Read(rule), null).IsTrue);
    }

    [TestMethod]
    [DataRow("a[k + 1] == 0", "a[k + 1]")]
    [DataRow("a[l] == 0", "a[l]")]
    [DataRow("a[^1] == 0", "a[^1]")]
    [DataRow("a[a[k]] == 0", "a[a[k]]")]
    [DataRow("names[k] == \"x\"", "names[k]")]
    [DataRow("Spec.Old(a[r]) == 0", "r", DisplayName = "before the call there is no result")]
    [DataRow("names[k] == null", "names[k]")]
    [DataRow("a.All(x => x < a[k])", "x < a[k]")]
    [DataRow("object.ReferenceEquals(line, line.Next) || Kept[k + 1] == 0", "Kept[k + 1]")]
    public void WhatHasNoMeaningIsRefusedWhereItStands(string clause, string at)
    {
        var diagnostic = Bound(clause).Diagnostics.Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    [DataRow("object.ReferenceEquals(a[k], line)", "a[k]")]
    [DataRow("a[k] == line", "a[k]")]
    [DataRow("a[k].Name == \"x\"", "a[k]")]
    [DataRow("a[k].Parts[k] == 0", "a[k].Parts[k]")]
    public void AnEntryIsNoPlaceForEverythingElse(string clause, string at)
    {
        var diagnostic = Bound(clause, "Line[]").Diagnostics.Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    public void TheRepresentationKeepsBothPlaces()
    {
        StringAssert.Contains(IrJsonWriter.WriteRule(Bind("a[Limit] == 0")), """{"o": "entry", "t": "Int32", "p": [{"root": 1, "fields": [], "old": false}, {"root": 0, "fields": ["T::Limit"], "old": false}], "below": [], "null": false}""");
        StringAssert.Contains(IrJsonWriter.WriteRule(Bind("a[Spec.Old(Limit)] == 0")), """{"o": "entry", "t": "Int32", "p": [{"root": 1, "fields": [], "old": false}, {"root": 0, "fields": ["T::Limit"], "old": true}], "below": [], "null": false}""");
        StringAssert.Contains(IrJsonWriter.WriteRule(Bind("a[k].Next == null", "Line[]")), "\"below\": [\"Line::Next\"], \"null\": true}");
    }
}
