namespace Selvage.Tests;

// issue 184
[TestClass]
public sealed class AssemblyImageTests
{
    private const string Source = """
        public class Cell { public int A; public Cell Next; public class Inner { public int B; } }
        public static class T
        {
            public static int Add(int a, int b) => checked(a + b);
            public static int Read(Cell c) => c is null ? 7 : c.A;
            public static int Deep(Cell.Inner c) => c.B + Add(1, 2);
            public static string Name(int a) => a > 42 ? "high" : "low";
            public static int Loop(int a) { var s = 0; for (var i = 0; i < a; i++) s++; return s; }
        }
        """;

    [TestMethod]
    public void DigestAndReadersBelongToTheBytesThatWereRead()
    {
        var bytes = TestAssemblies.Compile("Images", Source);
        var file = Path.Combine(Directory.CreateTempSubdirectory("selvage-image").FullName, "Images.dll");
        File.WriteAllBytes(file, bytes);
        var digest = Hashing.Sha256File(file);
        using var read = AssemblyImage.Read(file);
        using var made = new AssemblyImage(bytes);

        // Neither the array nor the file it came from is looked at again.
        Array.Clear(bytes);
        File.WriteAllBytes(file, TestAssemblies.Compile("Other", "public class Other { }"));
        foreach (var image in new[] { read, made })
        {
            Assert.AreEqual(digest, image.Sha256);
            Assert.AreEqual(digest, Hashing.Sha256Hex(image.Bytes.ToArray()));
            Assert.AreEqual("Images", image.Metadata.GetString(image.Metadata.GetAssemblyDefinition().Name));
            Assert.AreEqual(digest, AssemblyInspector.Inspect(image, file).Sha256);
            Assert.AreEqual(digest, CilExtractor.Extract(image, 0x06000001).Extraction?.AssemblySha256 ?? digest);
        }

        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
    }

    [TestMethod]
    public void MethodsAreReadSideBySideAsOneByOne()
    {
        var bytes = TestAssemblies.Compile("Images", Source);
        using var shared = new AssemblyImage(bytes);
        var tokens = shared.Metadata.MethodDefinitions.Where(m => shared.Metadata.GetMethodDefinition(m).RelativeVirtualAddress != 0).Select(m => MetadataTokens.GetToken(m)).ToList();

        static string Text(AssemblyImage image, int token)
        {
            var program = ProgramExtractor.Extract(image, token, [new FieldName("Cell", "A"), new FieldName("Cell/Inner", "B")]);
            var body = CilExtractor.Extract(image, token).Extraction;
            return $"{program.Unsupported ?? ProgramText.Section(program, "s")} {Convert.ToHexString(body!.Body)} {string.Join(',', CodeConstants.Of(image, token))}";
        }

        var alone = tokens.ConvertAll(t =>
        {
            using var own = new AssemblyImage(bytes);
            return Text(own, t);
        });
        Assert.IsGreaterThan(3, alone.Count(a => a.Contains("def body", StringComparison.Ordinal)), string.Join('\n', alone));
        var together = Enumerable.Range(0, 40).AsParallel().AsOrdered().WithDegreeOfParallelism(8).Select(i => Text(shared, tokens[i % tokens.Count])).ToList();
        for (var i = 0; i < together.Count; i++)
        {
            Assert.AreEqual(alone[i % tokens.Count], together[i]);
        }
    }

    [TestMethod]
    [DataRow("no assembly")]
    [DataRow("")]
    public void BytesThatAreNoAssemblyAreRefusedByEveryCaller(string text)
    {
        using var image = new AssemblyImage(Encoding.UTF8.GetBytes(text));
        Assert.IsNull(CilExtractor.Extract(image, 0x06000001).Extraction);
        StringAssert.StartsWith(CilExtractor.Extract(image, 0x06000001).Reason, "The file is not a readable .NET assembly: ");
        StringAssert.StartsWith(ProgramExtractor.Extract(image, 0x06000001, []).Unsupported, "The assembly cannot be read: ");
        Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.Inspect(image, "x.dll"));
        Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.HasNativeCode(image));
    }
}
