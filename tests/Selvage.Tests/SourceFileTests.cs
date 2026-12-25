namespace Selvage.Tests;

/// <summary>A source file has to be read with the characters the compiler had (issue 240). The code page of the system is a parameter here.</summary>
[TestClass]
public sealed class SourceFileTests
{
    private const string Plain = "class C { }\n";
    private static readonly Encoding Western = Page(1252);

    private static Encoding Page(int number)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(number);
    }

    private static byte[] WithMark(Encoding encoding, string text) => [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];

    private static string Read(byte[] bytes, Encoding? codePage, Encoding system) => new SourceFile("T.cs", bytes, Generated: false).Text(codePage, system, SourceHashAlgorithm.Sha256).ToString();

    [TestMethod]
    [DataRow(65001)]
    [DataRow(1200)]
    [DataRow(1201)]
    public void ByteOrderMarkDecidesWhateverCodePageIsNamed(int page)
    {
        var bytes = WithMark(Page(page), "§ →");
        Assert.AreEqual("§ →", Read(bytes, null, Western));
        Assert.AreEqual("§ →", Read(bytes, Western, Western));
    }

    [TestMethod]
    public void WithoutAMarkTheCodePageOfTheProjectComesFirstThenUtf8ThenTheSystem()
    {
        var utf8 = Encoding.UTF8.GetBytes("§");
        Assert.AreEqual("§", Read(utf8, null, Western));
        Assert.AreEqual("Â§", Read(utf8, Western, Encoding.UTF8));

        Assert.AreEqual("§", Read([0xA7], null, Western));
        Assert.AreEqual("\uFFFD", Read([0xA7], null, Page(65001)));
        Assert.AreEqual("§", Read([0xA7], Western, Page(65001)));
        Assert.AreEqual("\uFFFD", Read([0xA7], Page(65001), Western), "A project that names UTF-8 does not get the code page of the system.");
    }

    /// <summary>The text of a generator is never in a code page, neither in that of the project nor in that of the system.</summary>
    [TestMethod]
    public void GeneratedFileIsReadWithoutACodePage()
        => Assert.AreEqual("§", new SourceFile("G.cs", Encoding.UTF8.GetBytes("§"), Generated: true).Text(Western, Western, SourceHashAlgorithm.Sha256).ToString());

    [TestMethod]
    public void FileThatIsNotUtf8IsUnknownOnlyWithoutACodePageAndOnAnotherSystem()
    {
        var file = new SourceFile("/src/Text.cs", [.. Encoding.UTF8.GetBytes(Plain + "// ä\r\n// "), 0xA7, (byte)'\n'], Generated: false);

        Assert.AreEqual("'/src/Text.cs' is not UTF-8 (line 3, column 4), and the project states no CodePage. The compiler then reads it in the code page of its system, "
            + "and which one that was for this DLL is not known. Save the file as UTF-8 or set CodePage.", file.Unknown(null, sameSystem: false));
        Assert.IsNull(file.Unknown(null, sameSystem: true));
        Assert.IsNull(file.Unknown(Western, sameSystem: false));
        foreach (var bytes in new[] { Encoding.UTF8.GetBytes("// §"), WithMark(Encoding.UTF8, "// §"), WithMark(Encoding.Unicode, "// §"), [] })
        {
            Assert.IsNull((file with { Bytes = bytes }).Unknown(null, sameSystem: false));
        }

        StringAssert.Contains((file with { Bytes = [.. "//"u8, 0xC2] }).Unknown(null, sameSystem: false), "(line 1, column 3)", "The file ends in the middle of a character.");
    }

    /// <summary>
    /// What the generator meant is the paragraph sign, or an A with a macron. The bytes are no UTF-8 in the first row, another text in UTF-8 in the
    /// second, and in the last three nothing but ASCII.
    /// </summary>
    [TestMethod]
    [DataRow(28591, "§")]
    [DataRow(28591, "Â§")]
    [DataRow(20127, "§")]
    [DataRow(28591, "Ā")]
    [DataRow(50220, "日")]
    public void GeneratedFileWithoutAMarkIsUnknown(int page, string text)
    {
        var bytes = Page(page).GetBytes(text);
        Assert.AreNotEqual(text, Encoding.UTF8.GetString(bytes), "Read as UTF-8 it is not what was compiled.");
        foreach (var codePage in new[] { null, Western })
        {
            StringAssert.StartsWith(new SourceFile("/obj/Signs.cs", bytes, Generated: true).Unknown(codePage, sameSystem: true), "'/obj/Signs.cs' was written by a source generator without a byte order mark.");
        }
    }

    [TestMethod]
    [DataRow(65001)]
    [DataRow(1200)]
    [DataRow(1201)]
    public void GeneratedFileWithAMarkIsKnownUnlessACharacterWasReplaced(int page)
    {
        var file = new SourceFile("/obj/Signs.cs", WithMark(Page(page), Plain + "// §"), Generated: true);
        Assert.IsNull(file.Unknown(null, sameSystem: false));

        var halved = file with { Bytes = WithMark(Page(page), Plain + "// \uD800") };
        StringAssert.StartsWith(halved.Unknown(null, sameSystem: true), "'/obj/Signs.cs' was written by a source generator and has the character U+FFFD (line 2, column 4).");
        Assert.IsNull((halved with { Generated = false }).Unknown(null, sameSystem: false), "In a file of the project the compiler reads the same character.");
    }
}
