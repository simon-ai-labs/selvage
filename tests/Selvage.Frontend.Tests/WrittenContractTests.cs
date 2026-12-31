namespace Selvage.Frontend.Tests;

/// <summary>The text of an <c>int</c> and of an enum in a clause (ADR-61).</summary>
[TestClass]
public class WrittenContractTests // issue 115
{
    private static string Source(string clause, string head) => $$"""
        using Selvage;
        using System;
        using System.Globalization;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Small : byte { No, Yes = 200 }
        [Flags] public enum Rights { None, Read }
        public enum Twice { One = 1, Eins = 1 }
        public enum Wide : long { A }
        public sealed class Item { public int V; public Tone T; }
        public sealed class T
        {
            [Verify]
            public {{head}}
            {
                Spec.Ensures({{clause}});
                return default;
            }
        }
        """;

    private static BindingResult Bound(string clause, string head) => ContractBinder.Bind(TestSources.Compile(Source("(string r) => " + clause, "static string M(" + head + ")")));

    private static IrRule Bind(string clause, string head)
    {
        var result = Bound(clause, head);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    private static bool Holds(IrRule rule, object argument, string result)
    {
        var text = new IrObject(9, "System.String") { Text = result, Fields = { [IrText.Field] = IrValue.Of(IrType.Int64, IrText.Number(result)), [IrText.Length] = IrValue.Of(IrType.Int32, result.Length) } };
        return IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([argument], [argument], text).Read(rule), IrValue.Of(true)).IsTrue;
    }

    [TestMethod]
    [DataRow("r == n.ToString(CultureInfo.InvariantCulture)", "int n", 0, "0")]
    [DataRow("r == n.ToString(CultureInfo.InvariantCulture)", "int n", int.MinValue, "-2147483648")]
    [DataRow("r == \"<\" + n.ToString(CultureInfo.InvariantCulture) + \">\"", "int n", -12, "<-12>")]
    [DataRow("r == Spec.Old(n.ToString(CultureInfo.InvariantCulture))", "int n", 7, "7")]
    [DataRow("r == n.ToString()", "Tone n", 5, "Mid")]
    [DataRow("r == n.ToString()", "Tone n", -3, "High")]
    [DataRow("r == n.ToString()", "Tone n", 1, "1", DisplayName = "a value without a name")]
    [DataRow("r == n.ToString()", "Small n", 200, "Yes")]
    [DataRow("r == n.ToString() + \"!\"", "Tone n", 0, "Low!")]
    public void TheClauseMeansTheTextOfTheRuntime(string clause, string head, int argument, string text)
    {
        var rule = Bind(clause, head);
        Assert.IsTrue(Holds(rule, IrValue.Of(IrType.Int32, argument), text));
        Assert.IsFalse(Holds(rule, IrValue.Of(IrType.Int32, argument), text + "0"));
        Assert.IsFalse(Holds(rule, IrValue.Of(IrType.Int32, argument), "8"));
        Assert.IsTrue(rule.Observed.Any(o => o.Text is { } joined && joined.All.Any(t => t.IsNumber)));
        StringAssert.Contains(LeanEmitter.ProgramContract(rule, _ => "1", _ => "2"), "(.decimal ⟨.arg 0, [], true⟩)");
        StringAssert.Contains(IrJsonWriter.Write([rule]), "{\"decimal\": ");
    }

    [TestMethod]
    [DataRow("i != null && r == i.T.ToString() + i.V.ToString(CultureInfo.InvariantCulture)")]
    public void AFieldIsWrittenAsItIs(string clause)
    {
        var item = new IrObject(0, "Item");
        item.Fields[new IrField("Item", "V")] = IrValue.Of(IrType.Int32, 3);
        item.Fields[new IrField("Item", "T")] = IrValue.Of(IrType.Int32, 5);
        Assert.IsTrue(Holds(Bind(clause, "Item i"), item, "Mid3"));
    }

    [TestMethod]
    [DataRow("r == n.ToString()", "int n", "n.ToString()", "a number as text other than ToString(CultureInfo.InvariantCulture) of an int")]
    [DataRow("r == n.ToString(\"N2\")", "int n", "n.ToString(\"N2\")", "a number as text other than")]
    [DataRow("r == n.ToString(CultureInfo.CurrentCulture)", "int n", "n.ToString(CultureInfo.CurrentCulture)", "a number as text other than")]
    [DataRow("r == n.ToString(CultureInfo.InvariantCulture)", "long n", "n.ToString(CultureInfo.InvariantCulture)", "a number as text other than")]
    [DataRow("r == n.ToString(CultureInfo.InvariantCulture)", "byte n", "n.ToString(CultureInfo.InvariantCulture)", "a number as text other than")]
    [DataRow("r == n.ToString()", "Rights n", "n.ToString()", "the text of an enum with [Flags]")]
    [DataRow("r == n.ToString()", "Twice n", "n.ToString()", "the text of an enum with two constants of the same value")]
    [DataRow("r == n.ToString()", "Wide n", "n.ToString()", "the text of an enum of uint, long or ulong")]
    [DataRow("r == n.ToString(\"D\")", "Tone n", "n.ToString(\"D\")", "the text of an enum with a format")]
    [DataRow("r == ((DayOfWeek)n).ToString()", "int n", "((DayOfWeek)n).ToString()", "the text of an enum of another assembly")]
    [DataRow("r == $\"{n}\"", "int n", "n", "a part of a joined text that is no string")]
    public void OtherTextsAreRefusedWhereTheyStand(string clause, string head, string at, string reason)
    {
        var diagnostic = Bound(clause, head).Diagnostics.Single();
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), reason);
    }

    [TestMethod]
    public void ANumberHasTheNumberOfItsTextAndNoOtherTextLooksLikeOne()
    {
        foreach (var n in new[] { 0, 7, -1, 42, int.MaxValue, int.MinValue })
        {
            var text = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(((long)text[0] << 48) | (0xDEC1L << 32) | (uint)n, IrText.Number(text));
        }

        foreach (var text in new[] { "007", "+7", "-0", " 7", "7 ", "2147483648", "7.0", "", "x" }.Concat(Enumerable.Range(0, 200_000).Select(i => "x" + i)))
        {
            Assert.AreNotEqual(0xDEC1, (IrText.Number(text) >> 32) & 0xFFFF, text);
        }
    }
}
