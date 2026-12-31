namespace Selvage.Frontend.Tests;

/// <summary>Clauses about the length and the entries of an array (ADR-29): how a step is bound, read and written, and what is refused where.</summary>
[TestClass]
public sealed class ArrayContractTests
{
    private static string Source(string clauses, string head) => $$"""
        using Selvage; using System.Collections.Generic;
        public enum Mode { Off, On }
        public class Open { public int Value; }
        public sealed class Line { public int Units; public Line[] Parts; }
        public sealed class Order { public Line[] Lines; public string[] Names; public Open[] Opens; public short[] Shorts; public int[] Ints; }
        public sealed class Shelf { public IReadOnlyList<Line> Lines { get; } public List<string> Names; public List<double> Sums; public IList<int> Open; }
        public static class T
        {
            [Verify]
            public static {{head}}
            {
                {{clauses}}
                return default;
            }
        }
        """;

    private static IrRule Bind(string clauses, string head)
    {
        var result = ContractBinder.Bind(TestSources.Compile(Source(clauses, head)));
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    private static string Show(IrObservation o) => o.Kind + " " + string.Join(" ", o.Places.Select(p => (p.Root < 0 ? "result" : "arg" + p.Root) + string.Concat(p.Fields.Select(f => "." + f.Name)) + (p.Old ? "@old" : "")));

    [TestMethod]
    [DataRow("int[] M(int a)", "(int[] r) => r.Length == 2 && r[0] == a", "Value result.Length|Value result.0|Value arg0@old")]
    [DataRow("bool[] M(int a)", "(bool[] r) => r[1]", "Value result.1")]
    [DataRow("uint[] M(int a)", "(uint[] r) => r[255] > 1", "Value result.255")]
    [DataRow("Mode[] M(int a)", "(Mode[] r) => r[0] == Mode.On", "Value result.0")]
    [DataRow("Line[] M(Line a)", "(Line[] r) => r[0] == a && r[1] == null && r[2].Units == 3", "Same result.0 arg0@old|IsNull result.1|Value result.2.Units")]
    [DataRow("string[] M(string a)", "(string[] r) => r[0] == null || r[0].Length == 3", "IsNull result.0|Value result.0.value|Value result.0.length")]
    [DataRow("bool M(Order o)", "(bool r) => r == (o.Lines[0].Parts.Length == o.Ints[2])", "Value arg0.Lines.0.Parts.Length|Value arg0.Ints.2")]
    [DataRow("bool M(Order o)", "(bool r) => r == (Spec.Old(o.Ints[0]) == o.Ints[0])", "Value arg0.Ints.0@old|Value arg0.Ints.0")]
    [DataRow("bool M(Order o)", "(bool r) => o.Ints != null && (o.Ints).Length > 0", "IsNull arg0.Ints|Value arg0.Ints.Length")]
    public void LengthAndEntryAreStepsOfAPlace(string head, string clause, string observed)
        => Assert.AreEqual(observed, string.Join("|", Bind($"Spec.Ensures({clause});", head).Observed.Select(Show)));

    [TestMethod]
    [DataRow("int M(int[] a, int i)", "r == a[i]", "a[i]", "an entry of an array or a list at an index that is no constant from 0 to 255")]
    [DataRow("int M(int[] a)", "r == a[256]", "a[256]", "an entry of an array or a list at an index that is no constant from 0 to 255")]
    [DataRow("int M(int[] a)", "r == a[^1]", "a[^1]", "an entry of an array or a list at an index that is no constant from 0 to 255")]
    [DataRow("int M(int[] a)", "r == Spec.Old(a).Length", "Spec.Old(a).Length", "an array or a list after Spec.Old; write Spec.Old around the whole access")]
    [DataRow("int M(int[] a)", "r == Spec.Old(a)[0]", "Spec.Old(a)[0]", "an array or a list after Spec.Old; write Spec.Old around the whole access")]
    [DataRow("int M(Order o)", "r == o.Opens.Length", "o.Opens", "of type Open[]", DisplayName = "entries of a class that can have derived ones")]
    [DataRow("int M(Order o)", "r == o.Shorts[0]", "o.Shorts", "of type short[]")]
    [DataRow("int M(bool[] a, bool[] b)", "Spec.SameValues(a, b)", "Spec.SameValues(a, b)", "Spec.SameValues on arrays or lists of bool; it compares entries of int, long, an enum over them or a sealed class of the same assembly")]
    [DataRow("int M(string[] a, string[] b)", "Spec.SameValues(a, b)", "Spec.SameValues(a, b)", "Spec.SameValues on arrays or lists of string")]
    public void OtherAccessesAreRefusedWhereTheyStand(string head, string clause, string at, string reason)
    {
        var diagnostics = ContractBinder.Bind(TestSources.Compile(Source($"Spec.Ensures((int r) => {clause});", head))).Diagnostics;
        var diagnostic = TestSources.Single(diagnostics, "SEL1001");
        TestSources.AssertAt(diagnostic, at);
        StringAssert.Contains(diagnostic.GetMessage(), reason);
    }

    [TestMethod]
    [DataRow("List<int> a", "a.Count == a[1]", "Value arg0.Length|Value arg0.1")]
    [DataRow("IReadOnlyList<Line> a", "a.Count == a[0].Units", "Value arg0.Length|Value arg0.0.Units")]
    [DataRow("IReadOnlyCollection<string> a", "a.Count == 1", "Value arg0.Length")]
    [DataRow("Shelf a", "a.Lines.Count == Spec.Old(a.Lines[2].Units) && a.Names[0] == null", "Value arg0.<Lines>k__BackingField.Length|Value arg0.<Lines>k__BackingField.2.Units@old|IsNull arg0.Names.0|Value arg0.Names.0.value|Value arg0.Names.0.length")]
    public void CountAndEntryOfAListAreTheSameSteps(string parameter, string clause, string observed) // issue 117
        => Assert.AreEqual(observed, string.Join("|", Bind($"Spec.Ensures((bool r) => {clause});", $"bool M({parameter})").Observed.Select(Show)));

    [TestMethod]
    [DataRow("List<int> a, int i", "a[i] == 0", "a[i]", "SEL1001", "an entry of an array or a list at an index that is no constant from 0 to 255")]
    [DataRow("List<int> a", "a.Capacity == 0", "a.Capacity", "SEL1002", "call to 'a.Capacity'")]
    [DataRow("List<int> a", "a.Contains(1)", "a.Contains(1)", "SEL1002", "call to 'List<int>.Contains(int)'")]
    [DataRow("Shelf a", "a.Sums.Count == 0", "a.Sums", "SEL1001", "of type System.Collections.Generic.List<double>")]
    [DataRow("Shelf a", "a.Open.Count == 0", "a.Open.Count", "SEL1002", "call to 'a.Open.Count'", DisplayName = "an interface that can change it")]
    public void OtherQuestionsToAListAreRefusedWhereTheyStand(string parameter, string clause, string at, string code, string reason) // issue 117
    {
        var diagnostic = TestSources.Single(ContractBinder.Bind(TestSources.Compile(Source($"Spec.Ensures((bool r) => {clause});", $"bool M({parameter})"))).Diagnostics, code);
        TestSources.AssertAt(diagnostic, at);
        StringAssert.Contains(diagnostic.GetMessage(), reason);
    }

    [TestMethod]
    [DataRow("IReadOnlyList<int>", "System.Collections.Generic.IReadOnlyList`1<System.Int32>")]
    [DataRow("IReadOnlyCollection<Line>", "System.Collections.Generic.IReadOnlyCollection`1<Line>")]
    public void AnInterfaceThatReadsAListKeepsItsNameInTheSignature(string type, string name) // issue 117
    {
        var slot = Bind("Spec.Ensures((bool r) => r);", $"bool M({type} a)").Target.Declared[0];
        Assert.IsTrue(slot.IsList);
        Assert.AreEqual(name, slot.Name);
    }

    [TestMethod]
    public void AnEntryBehindTheEndDoesNotExist()
    {
        var rule = Bind("Spec.Ensures((int[] r) => r.Length == 2 && r[0] == a); Spec.Ensures((int[] r) => r[1] == 5);", "int[] M(int a)");
        bool Holds(params int[] entries)
        {
            var array = new IrObject(0, "System.Int32[]") { Items = entries.Select(v => (object?)IrValue.Of(IrType.Int32, v)).ToList() };
            return IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([IrValue.Of(7)], [IrValue.Of(7)], array).Read(rule), null).IsTrue;
        }

        Assert.IsTrue(Holds(7, 5));
        Assert.IsFalse(Holds(5, 7));
        Assert.IsFalse(Holds(7, 5, 0));
        Assert.IsFalse(Holds(7), "The second entry is missing.");
        Assert.IsFalse(Holds());
    }

    [TestMethod]
    public void AStepStandsOnlyBehindAnArrayOrAList()
    {
        var rule = Bind("Spec.Ensures((int[] r) => r.Length == 2);", "int[] M(int a)");
        var line = new IrField("Line", "Units");
        IReadOnlyList<string> Problems(IrSlot result, params IrField[] steps)
            => IrTypeChecker.Check(new IrRule(rule.Id, new IrTarget("Code", "T", "M", false, [IrSlot.Of(IrType.Int32)], result), rule.Requires, rule.Ensures,
                [IrObservation.Value(new IrPlace(IrPlace.ResultRoot, steps, false), IrType.Int32)]));

        var ints = IrSlot.Array(IrSlot.Of(IrType.Int32));
        Assert.IsEmpty(Problems(ints, IrArray.Length));
        Assert.IsNotEmpty(Problems(ints, line));
        Assert.IsNotEmpty(Problems(IrSlot.Class("Line"), IrArray.Length));
        Assert.IsEmpty(Problems(IrSlot.List(IrSlot.Of(IrType.Int32)), IrArray.Length)); // issue 117
        Assert.IsNotEmpty(Problems(IrSlot.List(IrSlot.Of(IrType.Int32)), line));
        Assert.IsEmpty(Problems(IrSlot.Class("Line"), line), "Neighbouring case: a field of an object.");
    }

    /// <summary>For the runtime an <c>uint[]</c> can be an <c>int[]</c>, so the model has one kind for both.</summary>
    [TestMethod]
    [DataRow("uint[]", ".array (.int32)")]
    [DataRow("ulong[]", ".array (.int64)")]
    [DataRow("byte[]", ".array (.num .u8)")]
    [DataRow("bool[]", ".array (.bool)")]
    [DataRow("string[]", ".array (.ref (some 0x02000009))")]
    public void TheContractNamesTheKindOfTheEntries(string type, string kind)
    {
        var lean = LeanEmitter.ProgramContract(Bind("Spec.Ensures((bool r) => r == (a == null || a.Length == 0));", $"bool M({type} a)"), _ => "0x02000009", f => f.Equals(IrArray.Length) ? "0x79000000" : "?");
        StringAssert.Contains(lean, kind);
        StringAssert.Contains(lean, "0x79000000");
    }
}
