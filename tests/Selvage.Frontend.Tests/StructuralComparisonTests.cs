extern alias analyzers;

using Microsoft.CodeAnalysis.Diagnostics;
using Selvage.Frontend.Binding;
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
