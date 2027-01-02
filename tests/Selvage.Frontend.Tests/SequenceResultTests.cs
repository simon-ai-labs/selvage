namespace Selvage.Frontend.Tests;

/// <summary>A list as the result of a method with a rule (ADR-76): which types are accepted, what a clause can say about it, and from which heap it reads.</summary>
[TestClass]
public sealed class SequenceResultTests // issue 570
{
    private static BindingResult Bound(string clauses, string head) => ContractBinder.Bind(TestSources.Compile($$"""
        using Selvage;
        using System.Collections.Generic;
        using System.Linq;
        public enum Mode { Off, On }
        public class Open { public int Value; }
        public struct Point { public int X; }
        public sealed class Line { public int Units; public string Name; }
        public sealed class T
        {
            public List<Line> Lines;
            [Verify]
            public {{head}}
            {
                {{clauses}}
                return default;
            }
        }
        """));

    private static IrRule Bind(string clauses, string head)
    {
        var bound = Bound(clauses, head);
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        var rule = bound.Rules.Single().Rule;
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        return rule;
    }

    private static string Show(IrObservation o) => o.Kind + " " + string.Join(" ", o.Places.Select(p => (p.Root < 0 ? "result" : "arg" + p.Root) + string.Concat(p.Fields.Select(f => "." + f.Name)) + (p.Old ? "@old" : "")));

    private static IrObject List(int id, params object?[] entries) => new(id, "") { Items = [.. entries.Select(e => e is int n ? IrValue.Of(IrType.Int32, n) : e)] };

    private static IrObject Line(int id, int units) => new(id, "Line") { Fields = { [new IrField("Line", "Units")] = IrValue.Of(IrType.Int32, units) } };

    private static IrValue Ensured(IrRule rule, object? result, IReadOnlyList<object?> before, IReadOnlyList<object?> after) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(before, after, result).Read(rule), null);

    [TestMethod]
    [DataRow("List<int>", "System.Collections.Generic.List`1<System.Int32>")]
    [DataRow("IReadOnlyList<long>", "System.Collections.Generic.IReadOnlyList`1<System.Int64>")]
    [DataRow("IReadOnlyCollection<Line>", "System.Collections.Generic.IReadOnlyCollection`1<Line>")]
    [DataRow("IReadOnlyList<Mode>", "System.Collections.Generic.IReadOnlyList`1<Mode>")]
    [DataRow("List<string>", "System.Collections.Generic.List`1<System.String>")]
    public void AListIsAResultUnderItsName(string type, string name)
    {
        var result = Bind($"Spec.Ensures(({type} r) => r != null && r.Count == 2);", $"static {type} M(int a)").Target.Result;

        Assert.IsTrue(result.IsList);
        Assert.AreEqual(name, result.Name);
    }

    /// <summary>A tuple is never null (ADR-78). Of the entries of a result the precondition cannot say so, because it has no result yet.</summary>
    [TestMethod]
    public void AListOfTuplesIsAResultAndThePreconditionSaysNothingAboutIt()
    {
        var rule = Bind("Spec.Ensures((List<(int N, string S)> r) => r.Count > 0 && r[0].N > 0 && r.All(x => x.N > 0));", "static List<(int N, string S)> M(List<(int N, string S)> a)");
        Assert.AreEqual("System.Collections.Generic.List`1<System.ValueTuple`2<System.Int32,System.String>>", rule.Target.Result.Name);
        Assert.IsNull(rule.Requires);

        // Of the same entries of a parameter it does.
        rule = Bind("Spec.Ensures((List<(int N, string S)> r) => a.All(x => x.N > 0));", "static List<(int N, string S)> M(List<(int N, string S)> a)");
        Assert.IsNotNull(rule.Requires);
    }

    [TestMethod]
    [DataRow("IEnumerable<int>", DisplayName = "a query could run after the method")]
    [DataRow("IList<int>")]
    [DataRow("ICollection<int>")]
    [DataRow("List<double>")]
    [DataRow("List<Open>", DisplayName = "a class that can have derived ones")]
    [DataRow("IReadOnlyList<List<int>>")]
    [DataRow("HashSet<int>")]
    public void OtherCollectionsAreNoResult(string type)
    {
        var diagnostic = TestSources.Single(Bound($"Spec.Ensures(({type} r) => r != null);", $"static {type} Made(int a)").Diagnostics, "SEL1009");

        TestSources.AssertAt(diagnostic, "Made");
        StringAssert.Contains(diagnostic.GetMessage(), "return type ");
        StringAssert.Contains(diagnostic.GetMessage(), "and a List<T>, IReadOnlyList<T> or IReadOnlyCollection<T>");
    }

    [TestMethod]
    [DataRow("List<int>", "r.Count == 2 && r[0] == a", "Value result.Length|Value result.0|Value arg0@old")]
    [DataRow("IReadOnlyList<Line>", "r[0] == null || r[1].Units == a", "IsNull result.0|Value result.1.Units|Value arg0@old")]
    [DataRow("IReadOnlyList<string>", "r[0] == null", "IsNull result.0|Value result.0.value|Value result.0.length")]
    [DataRow("List<int>", "r.All(x => x > a)", "Value result.Length|Items result result")]
    [DataRow("int[]", "r.Any(x => x == a)", "Value result.Length|Items result result")]
    public void AClauseNamesTheLengthAndTheEntries(string type, string clause, string observed)
        => Assert.AreEqual(observed, string.Join("|", Bind($"Spec.Ensures(({type} r) => {clause});", $"static {type} M(int a)").Observed.Select(Show)));

    /// <summary>The result can be the list that was passed. Its entries are those after the call, and <c>Spec.Old</c> reads the parameter as it was.</summary>
    [TestMethod]
    public void TheResultIsReadAfterTheCallAndOldBeforeIt()
    {
        var rule = Bind("Spec.Ensures((List<int> r) => r == a && r.Count == Spec.Old(a.Count) + 1 && r[0] == a[0] && Spec.Old(a[0]) == 1 && r.All(x => x > 1) && !Spec.Old(a.All(x => x > 1)));", "static List<int> M(List<int> a)");

        Assert.IsTrue(Ensured(rule, List(0, 5, 6), [List(0, 1)], [List(0, 5, 6)]).IsTrue);
        Assert.IsFalse(Ensured(rule, List(1, 5, 6), [List(0, 1)], [List(0, 5, 6)]).IsTrue, "another list with the same entries");
        Assert.IsFalse(Ensured(rule, List(0, 5, 1), [List(0, 1)], [List(0, 5, 1)]).IsTrue);

        // An object in the list: what its field holds after the call.
        rule = Bind("Spec.Ensures((IReadOnlyList<Line> r) => r.All(x => x != null && x.Units == 2));", "static IReadOnlyList<Line> M(Line a)");
        Assert.IsTrue(Ensured(rule, List(1, Line(0, 2)), [Line(0, 1)], [Line(0, 2)]).IsTrue);
        Assert.IsFalse(Ensured(rule, List(1, Line(0, 2), null), [Line(0, 1)], [Line(0, 2)]).IsTrue);
    }

    [TestMethod]
    [DataRow("r.Count == 0")]
    [DataRow("r.All(x => x > 0)")]
    [DataRow("!r.Any(x => x > 0)")]
    [DataRow("!r.All(x => x > 0)")]
    public void ForNullTheClauseHasNoValue(string clause)
    {
        var rule = Bind($"Spec.Ensures((List<int> r) => {clause});", "static List<int> M(int a)");

        Assert.IsTrue(Ensured(rule, null, [IrValue.Of(1)], [IrValue.Of(1)]).IsOverflow);
        Assert.AreEqual(clause[0] != '!' || clause.Contains("Any", StringComparison.Ordinal), Ensured(rule, List(3), [IrValue.Of(1)], [IrValue.Of(1)]).IsTrue, "No entries.");
    }

    [TestMethod]
    [DataRow("r.All(x => x.Units > 0)", "x.Units > 0", "ends in an exception for some entry")]
    [DataRow("r.All(x => x != null && Spec.Old(x.Units) > 0)", "x != null && Spec.Old(x.Units) > 0", "an entry of the result before the call")]
    [DataRow("Spec.Old(r.All(x => x != null))", "r", "Spec.Old of the result")]
    [DataRow("Spec.Old(r.Count) > 0", "r", "Spec.Old of the result")]
    [DataRow("a.All(x => x != null && r.Count > 0)", "r", "names a result which is no value")]
    [DataRow("r.All(x => r.All(y => y != null))", "r.All(y => y != null)", "inside of another one")]
    [DataRow("r[i + 1] == null", "r[i + 1]", "at an index that is no constant")]
    [DataRow("Spec.Old(r[i]) == null", "r", "Spec.Old of the result")]
    [DataRow("Spec.SameValues(r, a)", "Spec.SameValues(r, a)", "that are not parameters of the method")]
    public void WhatCannotBeSaidIsRefusedWhereItStands(string clause, string at, string reason)
    {
        var diagnostic = Bound($"Spec.Ensures((List<Line> r) => {clause});", "static List<Line> M(List<Line> a, int i)").Diagnostics.Single();

        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), reason);
        Assert.AreEqual("SEL1001", diagnostic.Id);
    }

    [TestMethod]
    public void TheContractNamesTheResult()
    {
        var rule = Bind("Spec.Ensures((IReadOnlyList<int> r) => r.All(x => x > 0));", "static IReadOnlyList<int> M(int a)");

        var lean = LeanEmitter.ProgramContract(rule, _ => "1", f => f.Equals(IrArray.Length) ? "lengthStep" : "?");
        StringAssert.Contains(lean, "returns := some (.list (.int32))");
        StringAssert.Contains(lean, "⟨.result, [], false⟩, ⟨.result, [], false⟩");
        StringAssert.Contains(IrJsonWriter.Write([rule]), "\"root\": \"result\"");

        // Before the call there is no result, and a comparison with a parameter needs the same type.
        var items = rule.Observed.Single(o => o.Kind == IrObservationKind.Items);
        var early = new IrRule(rule.Id, rule.Target, IrExpr.Param(0, IrType.Bool), IrExpr.Bool(true), [items]);
        Assert.Contains("observe/0: the result does not exist before the call.", IrTypeChecker.Check(early).ToList());
        var number = new IrTarget("", "T", "M", false, [IrSlot.Of(IrType.Int32)], IrSlot.Of(IrType.Int32));
        Assert.Contains("observe/0: only parameters and results that are arrays or lists are compared entry by entry.", IrTypeChecker.Check(new IrRule(rule.Id, number, null, IrExpr.Param(0, IrType.Bool), [items])).ToList());
    }
}
