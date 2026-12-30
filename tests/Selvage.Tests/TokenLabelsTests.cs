using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Selvage.Backend.Lean;
using Selvage.Fixtures;

namespace Selvage.Tests;

// issue 199
/// <summary>Which tokens of a program get a number of their own in the proof file. The bytes of the bodies stay those of the DLL.</summary>
[TestClass]
public sealed class TokenLabelsTests
{
    private const string Types = """
        using System;
        public class Cell { public int A; public Cell Next; public virtual int Kind() => 1; }
        public class Sub : Cell { public override int Kind() => 2; }

        """;

    private static ProgramExtraction Extract(string members, string front = "")
    {
        var image = TestAssemblies.Compile("Labels", $"{Types}{front}public static class T {{ {members} }}\n");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.GetString(t.Name) == "T").GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        var extraction = ProgramExtractor.Extract(image, token, [], texts: IrText.Number);
        Assert.IsNull(extraction.Unsupported);
        return extraction;
    }

    private static bool Labelled(ProgramImage image, int token)
    {
        var (labels, held) = (new TokenLabels(image), image.Methods.Any(m => Convert.ToHexString(m.Body).Contains(Convert.ToHexString(BitConverter.GetBytes(token)), StringComparison.Ordinal)));
        Assert.AreEqual(!held, labels.Labelled.Contains(token));
        Assert.AreEqual(held, labels.Of(token) == token);
        return !held;
    }

    [TestMethod]
    public void TokenThatOnlyTiesTheTablesTogetherGetsTheNextNumber()
    {
        var image = Extract("public static int M(int a) => a > 3 ? 1 : 2;").Image!;
        Assert.IsTrue(Labelled(image, image.Entry));
        Assert.IsTrue(Labelled(image, image.Methods[0].Owner));
        var text = ProgramText.Section(Extract("public static int M(int a) => a > 3 ? 1 : 2;"), "s");
        StringAssert.Contains(text, "  entry := 0x71000001\n");
        StringAssert.Contains(text, "⟨0x71000001, 0x71000002, true, false, [.int32], (some (.int32)), 0x00000000, [],");
        StringAssert.Contains(text, "⟨0x71000002, [0x71000002], true⟩");
    }

    [TestMethod]
    public void TokenInABodyStays()
    {
        var operand = Extract("static int Two(int a) => a + a; public static int M(int a) => Two(a);").Image!;
        Assert.IsTrue(Labelled(operand, operand.Entry));
        Assert.IsFalse(Labelled(operand, operand.Methods.Single(m => m.Name == "T::Two").Token), "in the operand of the call");

        var header = Extract("public static int M(int a, int b) { int x = a / 3, y = b / 5; for (var i = 0; i < 3; i++) { x += y; y -= x; } return x * y + x; }").Image!;
        Assert.AreNotEqual(0, header.Methods[0].LocalsToken);
        Assert.IsFalse(Labelled(header, header.Methods[0].LocalsToken), "in the header");

        var caught = Extract("public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { return 0; } }").Image!;
        Assert.IsTrue(caught.HasCatch);
        Assert.IsFalse(Labelled(caught, caught.Caught.Keys.Single()), "in the table of the exceptions");
    }

    [TestMethod]
    public void NumbersOfTheModelStay()
    {
        var extraction = Extract("public static bool M(string a, int? b) => a == \"x\" && b.HasValue;");
        var labels = new TokenLabels(extraction.Image!);
        Assert.IsTrue(labels.Labelled.All(t => t is > 0 and < SyntheticTokens.Literals));
        foreach (var token in new[] { 0, SyntheticTokens.Literals, SyntheticTokens.Zeros + 2, ProgramStrings.Class, SyntheticTokens.OptionalClasses + 1, 0x02FFFFFF })
        {
            Assert.AreEqual(token, labels.Of(token));
        }

        StringAssert.Contains(ProgramText.Section(extraction, "s"), "  text := some 0x7B000001\n");
    }

    [TestMethod]
    public void ConstantInTheRangeOfTheLabelsLeavesTheFileWithTheTokensOfTheDll()
    {
        var extraction = Extract("public static int M(int a) => a + 0x71000001;");
        Assert.IsEmpty(new TokenLabels(extraction.Image!).Labelled);
        StringAssert.Contains(ProgramText.Section(extraction, "s"), $"  entry := {ProgramText.Token(extraction.MethodToken)}\n");
        Assert.AreNotEqual(0, new TokenLabels(Extract("public static int M(int a) => a + 0x72000001;").Image!).Labelled.Count);
    }

    [TestMethod]
    public void MethodThatOnlyMovedHasTheSameFile()
    {
        const string front = "public static class Added { public static int One() => 1; public static int Two() => 2; }\n";
        const string plain = "public static int M(Cell c, int a) { if (c == null) return 0; return a > 3 ? 1 : 2; }";
        var (before, after) = (Extract(plain), Extract(plain, front));
        Assert.AreNotEqual(before.MethodToken, after.MethodToken);
        Assert.AreEqual(ProgramText.Section(before, "s"), ProgramText.Section(after, "s"));

        const string calling = "static int Two(int a) => a + a; public static int M(int a) => Two(a);";
        Assert.AreNotEqual(ProgramText.Section(Extract(calling), "s"), ProgramText.Section(Extract(calling, front), "s"), "Neighbouring case: the bytes name a method that moved.");
    }

    [TestMethod]
    [DataRow("public static int M(Cell c, int a) { var d = new Sub(); d.A = a; return d.Kind() + c.Kind(); }")]
    [DataRow("public static int M(Cell c) { if (c == null) return 0; Func<int> f = () => 3; return c.A + f(); }")]
    [DataRow("static readonly Cell F = new Cell(); public static Cell M(int a) => F;")]
    [DataRow("public static int[] M(int a) => Array.Empty<int>();")]
    [DataRow("public static bool M(string a) => a == \"x\";")]
    [DataRow("public static bool M(Cell[] a, Cell b) => a != null && a.Length > 0 && a[0] == b;")]
    public void NoTableKeepsATokenThatOnlyTheTablesName(string members)
    {
        var text = ProgramText.Section(Extract(members), "s");
        Assert.IsEmpty(RawTokens.Forgotten(text), text);
        var label = text.IndexOf("0x71", StringComparison.Ordinal);
        Assert.HasCount(1, RawTokens.Forgotten(text[..label] + "0x02ABCDEF" + text[(label + 10)..]), "The search finds one.");
    }

    [TestMethod]
    public void EveryLabelStandsForOneToken()
    {
        var image = Extract("public static int M(Cell c, int a) { var d = new Sub(); d.A = a; return d.Kind() + c.Kind(); }").Image!;
        var labels = new TokenLabels(image);
        var numbers = labels.Labelled.Select(labels.Of).Order().ToList();
        CollectionAssert.AreEqual(Enumerable.Range(1, numbers.Count).Select(i => SyntheticTokens.Labels + i).ToList(), numbers);
        Assert.AreEqual("0x" + labels.Of(image.Entry).ToString("X8", CultureInfo.InvariantCulture), labels.Text(image.Entry));
    }
}
