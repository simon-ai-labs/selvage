extern alias analyzers;


namespace Selvage.Frontend.Tests;

[TestClass]
public sealed class StructuralComparisonTests
{
    private static string Source(string types, string comparison = "Spec.SameValues(a, b)", string requires = "") => $$"""
        using Selvage;
        {{types}}
        public static class Rules
        {
            [Verify] public static bool Match(Item a, Item b)
            {
                {{requires}}
                Spec.Ensures((bool r) => {{comparison}});
                return true;
            }
        }
        """;

    private static IrRule Bind(string source)
    {
        var result = ContractBinder.Bind(TestSources.Compile(source));
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    private static void Reject(string source, string code, string at)
    {
        var compilation = TestSources.Compile(source);
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        TestSources.AssertAt(TestSources.Single(result.Diagnostics, code), at);
        var diagnostics = compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()])
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        TestSources.AssertAt(TestSources.Single(diagnostics, code), at);
    }

    [TestMethod]
    public void IncludesEmptyAndRepeatedChildrenInTheContractDigest()
    {
        const string types = "public sealed class Child {} public sealed record Item(Child Left, Child Right);";
        var rule = Bind(Source(types));
        Assert.HasCount(2, rule.Storage);
        Assert.IsEmpty(rule.Storage.Single(t => t.Owner == "Child").Fields);
        Assert.HasCount(2, rule.Storage.Single(t => t.Owner == "Item").Fields);
        Assert.IsEmpty(Bind(Source(types, "a.Left is null")).Storage);
        var old = new IrRule(rule.Id, rule.Target, rule.Requires, rule.Ensures, rule.Observations);
        Assert.AreNotEqual(IrJsonWriter.WriteRule(old), IrJsonWriter.WriteRule(rule));
        Assert.AreEqual(IrJsonWriter.WriteRule(rule), IrJsonWriter.WriteRule(Bind(Source(types))));
    }

    [TestMethod]
    public void ComparesAllStoredFieldsAndNeverCallsGettersOrEquals()
    {
        var rule = Bind(Source("""
            public enum Kind : long { A }
            public sealed record Part(Kind Code);
            public sealed class Item
            {
                public Part Left, Right;
                private bool _hidden;
                public int Quantity { get; set; }
                public static string Ignored;
                public int Broken => throw new System.Exception();
                public override bool Equals(object obj) => false;
                public override int GetHashCode() => 0;
            }
            """));
        IrObject Item(int id, bool hidden, long? code, int qty = 1) => new(id, "Item")
        {
            Fields =
            {
                [new("Item", "_hidden")] = IrValue.Of(hidden),
                [new("Item", "<Quantity>k__BackingField")] = IrValue.Of(qty),
                [new("Item", "Left")] = null,
                [new("Item", "Right")] = code is long c ? new IrObject(id + 10, "Part")
                    { Fields = { [new("Part", "<Code>k__BackingField")] = IrValue.Of(c) } } : null,
            },
        };

        bool Equal(IrObject? a, IrObject? b)
        {
            var call = IrCall.Returned([a, b], [a, b], true);
            var result = IrEvaluator.Evaluate(rule.Ensures, call.Read(rule), null);
            Assert.IsFalse(result.IsOverflow);
            return result.IsTrue;
        }

        var x = Item(0, true, long.MinValue);
        Assert.IsTrue(Equal(null, null));
        Assert.IsFalse(Equal(null, x));
        Assert.IsFalse(Equal(x, null));
        Assert.IsTrue(Equal(x, x));
        Assert.IsTrue(Equal(x, Item(1, true, long.MinValue)));
        Assert.IsFalse(Equal(x, Item(1, false, long.MinValue)));
        Assert.IsFalse(Equal(x, Item(1, true, long.MaxValue)));
        Assert.IsFalse(Equal(x, Item(1, true, long.MinValue, int.MaxValue)));
        Assert.IsFalse(Equal(x, Item(1, true, null)));
        Assert.IsFalse(Equal(Item(1, true, null), x));
    }

    [TestMethod]
    [DataRow("public sealed class Item { public int Units { get; set => field = value < 0 ? 0 : value; } }", "<Units>k__BackingField")]
    [DataRow("public sealed partial class Item { } public sealed partial class Item { private int _cache; }", "_cache")]
    [DataRow("public sealed record Item(int Units) { public int Units { get; init; } = Units; }", "<Units>k__BackingField")]
    public void FindsStorageThatIsNotAnOrdinaryField(string declaration, string field)
    {
        var read = Bind(Source(declaration)).Observed.Where(o => o.Kind == IrObservationKind.Value).Select(o => o.Place.Fields.Single().ToString());
        CollectionAssert.AreEqual(new[] { new IrField("Item", field).ToString(), new IrField("Item", field).ToString() }, read.ToArray());
    }

    [TestMethod]
    public void OldSelectsTheHeapForAllDescendantsEvenOnTheSameReference()
    {
        var rule = Bind(Source("public sealed class Item { public int Units; }",
            "Spec.SameValues(a, Spec.Old(a)) && Spec.SameValues(Spec.Old(a), a)", "Spec.Requires(Spec.SameValues(a, b));"));
        IrObject Item(int n) => new(0, "Item") { Fields = { [new("Item", "Units")] = IrValue.Of(n) } };
        var before = Item(2);
        var after = Item(3);
        var call = IrCall.Returned([before, before], [after, after], true);
        Assert.IsTrue(IrEvaluator.Evaluate(rule.Requires!, call.Read(rule), null).IsTrue);
        Assert.AreEqual(IrValue.Of(false), IrEvaluator.Evaluate(rule.Ensures, call.Read(rule), null));
        Assert.HasCount(6, rule.Observed, "Repeated observations are shared.");
    }

    [TestMethod]
    [DataRow("public class Item {}")]
    [DataRow("public class Base {} public sealed class Item : Base {}")]
    [DataRow("public sealed class Item { public Item Next; }")]
    [DataRow("public sealed class Item { public string Id; }")]
    [DataRow("public sealed class Item { public System.Collections.Generic.List<int> Items; }")]
    [DataRow("public sealed class Item { public System.DayOfWeek Day; }")]
    [DataRow("public sealed class Item { public event System.Action Changed; }")]
    [DataRow("public sealed class Item(int x) { public int X => x; }")]
    public void NeverSkipsAnUnsupportedMember(string declaration)
        => Reject(Source(declaration), "SEL1001", "Spec.SameValues(a, b)");

    [TestMethod]
    public void ComparesAnEnumOfAnAssemblyDeliveredWithTheProject()
    {
        var library = TestSources.Compile("public enum Status : long { Open }", contracts: false);
        var compilation = TestSources.Compile(Source("public sealed class Item { public Status State; }"), references: library.ToMetadataReference());
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.AreEqual(2, result.Rules.Single().Rule.Observed.Count(o => o.Kind == IrObservationKind.Value && o.Type == IrType.Int64));
    }

    [TestMethod]
    public void BoundsTheExpandedSizeEvenWithoutCycles()
    {
        string Fields(int count) => "public sealed class Item { public int " +
            string.Join(",", Enumerable.Range(0, count).Select(i => "F" + i)) + "; }";
        Assert.HasCount(258, Bind(Source(Fields(128))).Observed);
        Reject(Source(Fields(129)), "SEL1001", "Spec.SameValues(a, b)");
    }

    private static string Arrays(string type, string clauses = "Spec.Ensures((bool r) => r == Spec.SameValues(a, b));", string more = "") => $$"""
        using Selvage; using System.Collections.Generic;
        public enum Tone { Low } public enum Wide : long { A }
        public sealed record Line(int Units); public class Open { public int Units; }
        public sealed class Box { public Line[] Lines; public List<Line> More; }
        public static class Rules
        {
            [Verify] public static bool Match({{type}} a, {{type}} b{{more}})
            {
                {{clauses}}
                return true;
            }
        }
        """;

    private static IrObject Array(int id, params object?[] entries) => new(id, "[]") { Items = [.. entries] };

    [TestMethod]
    [DataRow("int[]")]
    [DataRow("long[]")]
    [DataRow("Tone[]")]
    [DataRow("Wide[]")]
    public void ArraysOfNumbersAreComparedByLengthAndEntry(string type)
    {
        var rule = Bind(Arrays(type, "Spec.Ensures((bool r) => Spec.SameValues(a, b));"));
        Assert.AreEqual(IrObservationKind.Items, rule.Observed.Single().Kind, "One observation, whatever the length.");
        IrValue Number(long n) => IrValue.Of(n);
        bool Equal(IrObject? a, IrObject? b) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([a, b], [a, b], true).Read(rule), null).IsTrue;

        var two = Array(0, Number(1), Number(-2));
        Assert.IsTrue(Equal(null, null));
        Assert.IsFalse(Equal(two, null));
        Assert.IsFalse(Equal(null, two));
        Assert.IsTrue(Equal(two, two));
        Assert.IsTrue(Equal(Array(0), Array(1)));
        Assert.IsTrue(Equal(two, Array(1, Number(1), Number(-2))));
        Assert.IsFalse(Equal(two, Array(1, Number(1))));
        Assert.IsFalse(Equal(two, Array(1, Number(-2), Number(1))), "The order counts.");
        Assert.IsFalse(Equal(two, new IrObject(1, "Line")), "An object that is no array matches nothing.");
    }

    [TestMethod]
    public void MissingEntriesMatchEachOtherAndObjectsMatchByTheirFields()
    {
        var rule = Bind(Arrays("Line[]", "Spec.Requires(a != null); Spec.Ensures((bool r) => r == Spec.SameValues(a, Spec.Old(b)));"));
        IrObject Line(int id, long units) => new(id, "Line") { Fields = { [new("Line", "<Units>k__BackingField")] = IrValue.Of(units) } };
        bool Equal(IrObject a, IrObject b, IrObject later) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([a, b], [a, later], true).Read(rule), IrValue.Of(true)).IsTrue;

        var a = Array(0, null, Line(2, 7));
        Assert.IsTrue(Equal(a, Array(1, null, Line(3, 7)), Array(1, Line(3, 7), null)), "Old selects the entries before the call.");
        Assert.IsFalse(Equal(a, Array(1, null, Line(3, 8)), a));
        Assert.IsFalse(Equal(a, Array(1, Line(3, 7), Line(3, 7)), a));
        Assert.IsFalse(Equal(a, Array(1, null, null), a));
        StringAssert.Contains(IrJsonWriter.WriteRule(rule), "\"equal\": ");
        var lean = LeanEmitter.ProgramContract(rule, _ => "0x02000004", _ => "0x04000001");
        StringAssert.Contains(lean, ".array (");
        StringAssert.Contains(lean, "items := [");
    }

    [TestMethod]
    [DataRow("Open[]", "Open[]", DisplayName = "class that can have derived ones")]
    [DataRow("sbyte[]", "sbyte[]")]
    [DataRow("short[]", "short[]")]
    [DataRow("char[]", "char[]")]
    [DataRow("double[]", "double[]")]
    [DataRow("object[]", "object[]")]
    [DataRow("int[][]", "int[][]")]
    [DataRow("int[,]", "int[*,*]")]
    [DataRow("System.DayOfWeek[]", "System.DayOfWeek[]")]
    [DataRow("System.Collections.Immutable.ImmutableArray<short>", "System.Collections.Immutable.ImmutableArray<short>")] // issue 571
    [DataRow("System.Collections.Immutable.ImmutableArray<double>", "System.Collections.Immutable.ImmutableArray<double>")]
    [DataRow("System.Collections.Immutable.ImmutableList<int>", "System.Collections.Immutable.ImmutableList<int>")]
    [DataRow("List<bool>", "System.Collections.Generic.List<bool>")]
    [DataRow("IReadOnlyList<double>", "System.Collections.Generic.IReadOnlyList<double>")]
    [DataRow("List<int[]>", "System.Collections.Generic.List<int[]>")]
    [DataRow("List<List<int>>", "System.Collections.Generic.List<System.Collections.Generic.List<int>>")]
    [DataRow("List<int>[]", "System.Collections.Generic.List<int>[]")]
    [DataRow("IList<int>", "System.Collections.Generic.IList<int>", DisplayName = "interface; what stands behind it is unknown")]
    [DataRow("SortedSet<int>", "System.Collections.Generic.SortedSet<int>")]
    public void ArrayOfOtherEntriesIsRefused(string type, string shown)
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile(Arrays(type, "Spec.Ensures((bool r) => r);"))).Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        StringAssert.Contains(diagnostic.GetMessage(), "parameter type " + shown);
        StringAssert.Contains(diagnostic.GetMessage(), "also an array of bool, byte, ushort, int, uint, long, ulong, an enum over them, string or a sealed class of the same assembly, and a List<T>, IReadOnlyList<T> or IReadOnlyCollection<T> of int, long, an enum over them, string, a sealed class or a struct of the same assembly or a tuple; as a parameter or a field also such a list of any other class of the assembly, and an ImmutableArray<T> of any of these entries; and as a parameter an IEnumerable<T> of what a list can hold");
    }

    /// <summary>Two entries of a class that is not sealed can have fields of derived classes, which nothing here compares.</summary>
    [TestMethod] // issue 571
    public void EntriesOfAClassThatIsNotSealedAreNotCompared()
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile(Arrays("List<Open>", "Spec.Ensures((bool r) => Spec.SameValues(a, b));"))).Diagnostics.Single();

        TestSources.AssertAt(diagnostic, "Spec.SameValues(a, b)");
        StringAssert.Contains(diagnostic.GetMessage(), "a finite tree of sealed classes without a custom base, found Open");
    }

    [TestMethod]
    public void OnlyParametersAreComparedAsArrays()
    {
        const string both = "Spec.Ensures((bool r) => Spec.SameValues(a, b) && Spec.SameValues(a, b));";
        Assert.HasCount(1, Bind(Arrays("int[]", both)).Observed, "The same comparison twice is one.");
        Assert.HasCount(2, Bind(Arrays("int[]", "Spec.Ensures((bool r) => Spec.SameValues(a, b) && Spec.SameValues(b, a));")).Observed, "Two comparisons are two (issue 567).");
        Reject(Arrays("Box", "Spec.Ensures((bool r) => Spec.SameValues(a.Lines, b.Lines));"), "SEL1001", "Spec.SameValues(a.Lines, b.Lines)");
    }

    private static bool Holds(IrRule rule, IrObject? a, IrObject? b) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([a, b], [a, b], IrValue.Of(true)).Read(rule), IrValue.Of(true)).IsTrue;

    [TestMethod]
    [DataRow("List<int>", "Int32", "System.Int32")]
    [DataRow("List<long>", "Int64", "System.Int64")]
    [DataRow("List<Tone>", "Int32", "Tone")]
    [DataRow("List<Wide>", "Int64", "Wide")]
    [DataRow("List<Line>", "Ref", "Line")]
    public void ListIsAParameterOfItsOwnKindAndNoArray(string type, string element, string name)
    {
        var rule = Bind(Arrays(type));
        var slot = rule.Target.Declared[0];
        Assert.IsTrue(slot.IsList);
        Assert.AreEqual(element, slot.Element!.Kind);
        Assert.AreEqual($"List<{element}>", slot.Kind);
        Assert.AreEqual($"System.Collections.Generic.List`1<{name}>", slot.Name);
        Assert.IsFalse(Bind(Arrays("int[]")).Target.Declared[0].IsList);
        var lean = LeanEmitter.ProgramContract(rule, _ => "0x02000004", _ => "0x04000001");
        StringAssert.Contains(lean, ".list (");
        Assert.DoesNotContain(".array (", lean);
    }

    [TestMethod]
    public void ListsAreComparedByLengthAndEntry()
    {
        var rule = Bind(Arrays("List<int>"));
        IrObject List(int id, params long[] entries) => Array(id, [.. entries.Select(e => (object?)IrValue.Of(e))]);
        Assert.IsTrue(Holds(rule, null, null));
        Assert.IsFalse(Holds(rule, List(0), null));
        Assert.IsTrue(Holds(rule, List(0), List(1)));
        Assert.IsTrue(Holds(rule, List(0, 1, 2), List(1, 1, 2)));
        Assert.IsFalse(Holds(rule, List(0, 1, 2), List(1, 2, 1)), "The order counts.");
        Assert.IsFalse(Holds(rule, List(0, 1, 2), List(1, 1)));
    }

    private const string InAnyOrder = "Spec.Ensures((bool r) => r == Spec.SameValuesInAnyOrder(a, b));";

    [TestMethod]
    [DataRow("int[]")]
    [DataRow("List<int>")]
    public void ComparisonInAnyOrderCountsRepeatedEntries(string type)
    {
        var rule = Bind(Arrays(type, InAnyOrder));
        Assert.IsTrue(rule.Observed.Single().AnyOrder);
        IrObject Of(int id, params long[] entries) => Array(id, [.. entries.Select(e => (object?)IrValue.Of(e))]);
        Assert.IsTrue(Holds(rule, null, null));
        Assert.IsFalse(Holds(rule, null, Of(1)));
        Assert.IsFalse(Holds(rule, Of(0), null));
        Assert.IsTrue(Holds(rule, Of(0), Of(1)));
        Assert.IsTrue(Holds(rule, Of(0, 1, 2, 1), Of(1, 2, 1, 1)));
        Assert.IsFalse(Holds(rule, Of(0, 1, 2, 1), Of(1, 2, 1, 2)), "The same set, but not as often.");
        Assert.IsFalse(Holds(rule, Of(0, 1, 2), Of(1, 1, 2, 2)));
        Assert.IsFalse(Holds(rule, Of(0, 1, 2, 2), Of(1, 1, 2)));
        Assert.IsFalse(Holds(rule, Of(0, 1), Of(1, 3)));
    }

    [TestMethod]
    public void MissingAndEqualObjectsCountInAnyOrder()
    {
        var rule = Bind(Arrays("List<Line>", InAnyOrder));
        IrObject Line(int id, long units) => new(id, "Line") { Fields = { [new("Line", "<Units>k__BackingField")] = IrValue.Of(units) } };
        var a = Array(0, null, Line(2, 7), Line(3, 7));
        Assert.IsTrue(Holds(rule, a, Array(1, Line(4, 7), Line(5, 7), null)));
        Assert.IsTrue(Holds(rule, a, Array(1, Line(2, 7), Line(2, 7), null)), "Twice the same object counts twice.");
        Assert.IsFalse(Holds(rule, a, Array(1, Line(4, 7), null, null)));
        Assert.IsFalse(Holds(rule, a, Array(1, Line(4, 7), Line(5, 8), null)));
    }

    [TestMethod]
    public void OrderIsPartOfTheContract()
    {
        var ordered = Bind(Arrays("List<int>"));
        var free = Bind(Arrays("List<int>", InAnyOrder));
        Assert.IsFalse(ordered.Observed.Single().AnyOrder);
        Assert.AreNotEqual(ordered.Observed.Single(), free.Observed.Single());
        Assert.AreNotEqual(IrJsonWriter.WriteRule(ordered), IrJsonWriter.WriteRule(free));
        StringAssert.Contains(IrJsonWriter.WriteRule(free), "\"anyOrder\": true");
        Assert.DoesNotContain("anyOrder", IrJsonWriter.WriteRule(ordered), "Contracts from before keep their hash.");
        StringAssert.Contains(LeanEmitter.ProgramContract(free, _ => "0", _ => "0"), ",\n    true, none, false⟩]");
        StringAssert.Contains(LeanEmitter.ProgramContract(ordered, _ => "0", _ => "0"), ",\n    false, none, false⟩]");
    }

    [TestMethod]
    public void ComparisonInAnyOrderNeedsTwoCollectionsThatAreParameters()
    {
        Reject(Arrays("Line", InAnyOrder), "SEL1001", "Spec.SameValuesInAnyOrder(a, b)");
        Reject(Arrays("Box", "Spec.Ensures((bool r) => Spec.SameValuesInAnyOrder(a.More, b.More));"), "SEL1001", "Spec.SameValuesInAnyOrder(a.More, b.More)");
        Assert.HasCount(2, Bind(Arrays("List<int>", "Spec.Ensures((bool r) => Spec.SameValues(a, b) || Spec.SameValuesInAnyOrder(a, b));")).Observed, "One of them may be in any order (issue 567).");
        Reject(Arrays("List<int>", "Spec.Ensures((bool r) => Spec.SameValuesInAnyOrder(a, b) && Spec.SameValuesInAnyOrder(b, a));"), "SEL1001", "Spec.SameValuesInAnyOrder(b, a)");
        Assert.HasCount(1, Bind(Arrays("List<int>", "Spec.Ensures((bool r) => Spec.SameValuesInAnyOrder(a, b) && Spec.SameValuesInAnyOrder(a, b));")).Observed);
    }

    [TestMethod]
    public void ReferencesOfArraysAreCompared()
    {
        var rule = Bind(Arrays("int[]", "Spec.Requires(a != null); Spec.Ensures((bool r) => r == ReferenceEquals(a, b));"));
        CollectionAssert.AreEquivalent(new[] { IrObservationKind.IsNull, IrObservationKind.Same }, rule.Observed.Select(o => o.Kind).ToArray());
    }

    [TestMethod]
    public void OnlyPlacesInsideClausesAreAllowed()
    {
        const string item = "public sealed class Item {}";
        Reject(Source(item, "Spec.SameValues(new Item(), b)"), "SEL1002", "new Item()");
        Reject(Source(item, "Spec.SameValues(a, new Item())"), "SEL1002", "new Item()");
        Reject(Source(item, "r", "Spec.Requires(Spec.SameValues(Spec.Old(a), b));"), "SEL1005", "Spec.Old(a)");
        Reject("using Selvage; public sealed class Item { bool M(Item a, Item b) => Spec.SameValues(a, b); }",
            "SEL1005", "Spec.SameValues(a, b)");
        Reject("using Selvage; public sealed class Item { bool M(Item[] a, Item[] b) => Spec.SameValuesInAnyOrder(a, b); }",
            "SEL1005", "Spec.SameValuesInAnyOrder(a, b)");
        Assert.ThrowsExactly<InvalidOperationException>(() => Spec.SameValues(new object(), new object()));
        Assert.ThrowsExactly<InvalidOperationException>(() => Spec.SameValuesInAnyOrder(new[] { 1 }, new[] { 1 }));
    }
}
