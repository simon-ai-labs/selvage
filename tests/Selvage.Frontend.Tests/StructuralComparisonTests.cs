extern alias analyzers;

using Microsoft.CodeAnalysis.Diagnostics;
using Selvage.Frontend.Binding;
using Selvage.Frontend.Emit;
using Selvage.Frontend.Ir;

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
        using Selvage;
        public enum Tone { Low } public enum Wide : long { A }
        public sealed record Line(int Units); public class Open { public int Units; }
        public sealed class Box { public Line[] Lines; }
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
    [DataRow("bool[]", "bool[]")]
    [DataRow("string[]", "string[]")]
    [DataRow("int[][]", "int[][]")]
    [DataRow("int[,]", "int[*,*]")]
    [DataRow("System.DayOfWeek[]", "System.DayOfWeek[]")]
    public void ArrayOfOtherEntriesIsRefused(string type, string shown)
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile(Arrays(type, "Spec.Ensures((bool r) => r);"))).Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        StringAssert.Contains(diagnostic.GetMessage(), "parameter type " + shown);
        StringAssert.Contains(diagnostic.GetMessage(), "as a parameter also an array of int, long, an enum or a sealed class of the same assembly");
    }

    [TestMethod]
    public void OnlyOnePairOfParametersIsComparedAsArrays()
    {
        const string both = "Spec.Ensures((bool r) => Spec.SameValues(a, b) && Spec.SameValues(a, b));";
        Assert.HasCount(1, Bind(Arrays("int[]", both)).Observed, "The same comparison twice is one.");
        Reject(Arrays("int[]", "Spec.Ensures((bool r) => Spec.SameValues(a, b) && Spec.SameValues(b, a));"), "SEL1001", "Spec.SameValues(b, a)");
        Reject(Arrays("Box", "Spec.Ensures((bool r) => Spec.SameValues(a.Lines, b.Lines));"), "SEL1001", "a.Lines");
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
        Assert.ThrowsExactly<InvalidOperationException>(() => Spec.SameValues(new object(), new object()));
    }
}
