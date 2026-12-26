namespace Selvage.Tests;

/// <summary>The comparison of a DLL with its project through the portable PDB: what differs, and what is left out of it.</summary>
[TestClass]
public sealed class PdbOriginTests
{
    private const string Code = "namespace N { public static class T { public static int M(int a) => a; } }";

    private static string NewDirectory() => Directory.CreateTempSubdirectory("selvage-pdb").FullName;

    private static CSharpCompilation Compilation(string directory, string code = Code, string file = "T.cs", bool check = false, LanguageVersion language = LanguageVersion.CSharp12,
        SourceHashAlgorithm hash = SourceHashAlgorithm.Sha256, params string[] defines)
    {
        var path = Path.Combine(directory, file);
        File.WriteAllText(path, code);
        using var stream = File.OpenRead(path);
        var tree = CSharpSyntaxTree.ParseText(SourceText.From(stream, checksumAlgorithm: hash), new CSharpParseOptions(language, preprocessorSymbols: defines), path);
        return CSharpCompilation.Create("Pdb", [tree], TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: check));
    }

    private static string Emit(CSharpCompilation compilation, string directory, DebugInformationFormat format = DebugInformationFormat.PortablePdb, Encoding? codePage = null)
    {
        var dll = Path.Combine(directory, "Pdb.dll");
        using (var image = File.Create(dll))
        {
            using var pdb = format == DebugInformationFormat.Embedded ? null : File.Create(Path.Combine(directory, "Pdb.pdb"));
            Assert.IsTrue(compilation.Emit(image, pdb, options: new EmitOptions(debugInformationFormat: format, pdbFilePath: "Pdb.pdb", defaultSourceFileEncoding: codePage)).Success);
        }

        return dll;
    }

    [TestMethod]
    [DataRow(DebugInformationFormat.PortablePdb, SourceHashAlgorithm.Sha256)]
    [DataRow(DebugInformationFormat.PortablePdb, SourceHashAlgorithm.Sha1)]
    [DataRow(DebugInformationFormat.PortablePdb, SourceHashAlgorithm.Sha384)]
    [DataRow(DebugInformationFormat.PortablePdb, SourceHashAlgorithm.Sha512)]
    [DataRow(DebugInformationFormat.Embedded, SourceHashAlgorithm.Sha256)]
    public void SameSourcesAndOptionsAreNoDifferenceAndAnotherStateOfAFileIs(DebugInformationFormat format, SourceHashAlgorithm hash)
    {
        var directory = NewDirectory();
        var dll = Emit(Compilation(directory, hash: hash), directory, format);

        Assert.IsNull(PdbOrigin.Difference(dll, Compilation(directory), null));
        Assert.AreEqual("it was compiled from another state of 'T.cs' than the one the rules were read from",
            PdbOrigin.Difference(dll, Compilation(directory, Code + "\n"), null));
    }

    /// <summary>What cannot be compared is no agreement, and the message does not blame the file (issue 241).</summary>
    [TestMethod]
    public void ChecksumOfAnUnknownAlgorithmIsRefusedWithATextOfItsOwn()
    {
        var directory = NewDirectory();
        var compilation = Compilation(directory);
        var dll = Emit(compilation, directory);
        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null));

        var path = Path.Combine(directory, "Pdb.pdb");
        var pdb = File.ReadAllBytes(path);
        var algorithm = pdb.AsSpan().IndexOf(new Guid("8829D00F-11B8-4213-878B-770E8597AC16").ToByteArray());
        Assert.IsGreaterThanOrEqualTo(0, algorithm);
        new Guid("00000000-1111-2222-3333-444444444444").ToByteArray().CopyTo(pdb, algorithm);
        File.WriteAllBytes(path, pdb);

        Assert.AreEqual("its PDB records the checksum of 'T.cs' with an algorithm that this version of Selvage does not know", PdbOrigin.Difference(dll, compilation, null));
    }

    [TestMethod]
    public void EveryRecordedOptionIsCompared()
    {
        var directory = NewDirectory();
        var dll = Emit(Compilation(directory, defines: ["A", "B"]), directory);

        Assert.IsNull(PdbOrigin.Difference(dll, Compilation(directory, defines: ["B", "A"]), null));
        Assert.AreEqual("it was compiled with the preprocessor symbols 'A, B', the project was read with 'A'", PdbOrigin.Difference(dll, Compilation(directory, defines: ["A"]), null));
        Assert.AreEqual("it was compiled with the arithmetic 'unchecked', the project was read with 'checked'", PdbOrigin.Difference(dll, Compilation(directory, check: true, defines: ["A", "B"]), null));
        Assert.AreEqual("it was compiled with the C# version '12.0', the project was read with '13.0'",
            PdbOrigin.Difference(dll, Compilation(directory, language: LanguageVersion.CSharp13, defines: ["A", "B"]), null));
        StringAssert.EndsWith(PdbOrigin.Difference(dll, Compilation(directory, defines: ["A", "B"]), "1.0.0"), "the project was read with '1.0.0'");
    }

    /// <summary>A code page gives the bytes of a file other characters, and the checksum of the file is the same (issue 240).</summary>
    [TestMethod]
    public void CodePageOfTheSourcesIsCompared()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var western = Encoding.GetEncoding(1252);
        var directory = NewDirectory();
        var compilation = Compilation(directory, Code + " // §");

        var dll = Emit(compilation, directory, codePage: western);
        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, western));
        Assert.AreEqual("it was compiled with the code page 'windows-1252', the project was read with 'none'", PdbOrigin.Difference(dll, compilation, null, null));
        Assert.AreEqual("it was compiled with the code page 'windows-1252', the project was read with 'utf-8'", PdbOrigin.Difference(dll, compilation, null, Encoding.UTF8));

        dll = Emit(compilation, directory);
        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, null));
        Assert.AreEqual("it was compiled with the code page 'none', the project was read with 'windows-1252'", PdbOrigin.Difference(dll, compilation, null, western));
    }

    /// <summary>To name UTF-8 or nothing is the same for a file that is UTF-8. Another file the compiler reads in the code page of its system if nothing is named.</summary>
    [TestMethod]
    [DataRow(true, null)]
    [DataRow(false, "it was compiled with the code page 'utf-8', the project was read with 'none'")]
    public void NamedUtf8IsNoDifferenceForFilesInUtf8(bool unicode, string? difference)
    {
        var directory = NewDirectory();
        var compilation = Compilation(directory, [.. Encoding.ASCII.GetBytes(Code + "//"), .. unicode ? "§"u8 : [0xA7]]);

        var named = Emit(compilation, directory, codePage: Encoding.UTF8);
        Assert.AreEqual(difference, PdbOrigin.Difference(named, compilation, null, null));
        Assert.IsNull(PdbOrigin.Difference(named, compilation, null, Encoding.UTF8));

        var unnamed = Emit(compilation, directory);
        Assert.AreEqual(unicode, PdbOrigin.Difference(unnamed, compilation, null, Encoding.UTF8) is null);
        Assert.IsNull(PdbOrigin.Difference(unnamed, compilation, null, null));
    }

    private static CSharpCompilation Compilation(string directory, byte[] bytes)
    {
        var path = Path.Combine(directory, "T.cs");
        File.WriteAllBytes(path, bytes);
        return CSharpCompilation.Create("Pdb", [CSharpSyntaxTree.ParseText(SourceText.From(bytes, bytes.Length, checksumAlgorithm: SourceHashAlgorithm.Sha256), path: path)],
            TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    /// <summary>
    /// The PDB names both code pages 'euc-jp' (issue 240). The bytes A1 F2 are a pound sign in the first and a full-width one in the second; A4 A2 is the same letter in both.
    /// Only for the DLL of the command line that was read the number is known.
    /// </summary>
    [TestMethod]
    [DataRow(new byte[] { 0xA1, 0xF2 }, false, true)]
    [DataRow(new byte[] { 0xA4, 0xA2 }, false, false)]
    [DataRow(new byte[] { (byte)'-' }, false, false)]
    [DataRow(new byte[] { 0xC2, 0xA7 }, true, false)]
    public void OneNameForTwoCodePagesIsADifferenceIfTheyReadAFileDifferently(byte[] sign, bool mark, bool differs)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var directory = NewDirectory();
        byte[] start = mark ? [.. Encoding.UTF8.Preamble] : [];
        var compilation = Compilation(directory, [.. start, .. Encoding.ASCII.GetBytes(Code + " // "), .. sign]);
        var difference = differs ? "its PDB names the code page 'euc-jp', which can be 20932 or 51932, and 'T.cs' has other characters in one than in the other" : null;

        foreach (var built in new[] { 20932, 51932 })
        {
            var dll = Emit(compilation, directory, codePage: Encoding.GetEncoding(built));
            foreach (var read in new[] { 20932, 51932 })
            {
                Assert.AreEqual(difference, PdbOrigin.Difference(dll, compilation, null, Encoding.GetEncoding(read)), $"{built} read as {read}");
                Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, Encoding.GetEncoding(read), ownCompilation: true));
            }
        }
    }

    /// <summary>Every number of a code page is asked for, so a further pair with one name in a later .NET is found here.</summary>
    [TestMethod]
    public void NoTwoCodePagesThatReadDifferentlyCountAsOne()
    {
        static Encoding? Page(int number)
        {
            try
            {
                return Encoding.GetEncoding(number);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var directory = NewDirectory();
        var found = new List<string>();
        foreach (var pages in Enumerable.Range(1, 65535).Select(Page).OfType<Encoding>().GroupBy(e => e.WebName, StringComparer.Ordinal))
        {
            foreach (var other in pages.Skip(1))
            {
                var first = pages.First();
                var sign = Enumerable.Range(0x8080, 0x7F80).Select(i => new[] { (byte)(i >> 8), (byte)i }).FirstOrDefault(b => first.GetString(b) != other.GetString(b));
                if (sign is null)
                {
                    continue;
                }

                found.Add(pages.Key);
                var compilation = Compilation(directory, [.. Encoding.ASCII.GetBytes(Code + " // "), .. sign]);
                Assert.IsNotNull(PdbOrigin.Difference(Emit(compilation, directory, codePage: first), compilation, null, other), $"{first.CodePage} and {other.CodePage}");
            }
        }

        CollectionAssert.AreEqual(new[] { "euc-jp" }, found);
    }

    /// <summary>A PDB of another build does not belong to the DLL and says nothing about it; a damaged one that claims to is reported.</summary>
    [TestMethod]
    public void OnlyThePdbOfTheDllCounts()
    {
        var directory = NewDirectory();
        var other = NewDirectory();
        var dll = Emit(Compilation(directory), directory);
        Emit(Compilation(other, Code.Replace("=> a", "=> -a", StringComparison.Ordinal)), other);
        var changed = Compilation(directory, Code + "\n");
        Assert.IsNotNull(PdbOrigin.Difference(dll, changed, null));

        File.Copy(Path.Combine(other, "Pdb.pdb"), Path.Combine(directory, "Pdb.pdb"), overwrite: true);
        Assert.IsNull(PdbOrigin.Difference(dll, changed, null));

        File.WriteAllText(Path.Combine(directory, "Pdb.pdb"), "no PDB");
        StringAssert.StartsWith(PdbOrigin.Difference(dll, changed, null), "its PDB cannot be read: ");

        File.Delete(Path.Combine(directory, "Pdb.pdb"));
        Assert.IsNull(PdbOrigin.Difference(dll, changed, null));
    }

    /// <summary>
    /// Where rules are proven, a DLL without a PDB that says what it was compiled from is a difference of its own (issue 239). The old format of Windows is recognised by the
    /// entry in the DLL. No compiler writes it on Linux, so the entry of a portable PDB is changed to that of such a one: its minor version is 0x504D for a portable PDB and 0 otherwise.
    /// </summary>
    [TestMethod]
    [DataRow("no PDB", "there is no portable PDB of it next to it or inside it, ")]
    [DataRow("another build", "there is no portable PDB of it next to it or inside it, ")]
    [DataRow("Windows format", "there is no portable PDB of it next to it or inside it, ")]
    [DataRow("no options", "its PDB does not record the options of the compiler, ")]
    public void MissingPdbIsADifferenceOnlyIfOneIsRequired(string state, string expected)
    {
        var directory = NewDirectory();
        var compilation = Compilation(directory);
        var dll = Emit(compilation, directory);
        var path = Path.Combine(directory, "Pdb.pdb");
        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, required: true), "Neighbouring case, the PDB of the DLL.");

        switch (state)
        {
            case "no PDB":
                File.Delete(path);
                break;
            case "another build":
                var other = NewDirectory();
                Emit(Compilation(other, Code.Replace("=> a", "=> -a", StringComparison.Ordinal)), other);
                File.Copy(Path.Combine(other, "Pdb.pdb"), path, overwrite: true);
                break;
            case "Windows format":
                // An entry of the debug directory: characteristics, time stamp, major and minor version, then the type, which is 2 for CodeView.
                var image = File.ReadAllBytes(dll);
                byte[] entry = [0x00, 0x01, 0x4D, 0x50, 0x02, 0x00, 0x00, 0x00];
                var at = image.AsSpan().IndexOf(entry);
                Assert.IsGreaterThan(0, at);
                image.AsSpan(at, 4).Clear();
                File.WriteAllBytes(dll, image);
                break;
            default:
                var pdb = File.ReadAllBytes(path);
                var kind = pdb.AsSpan().IndexOf(new Guid("B5FEEC05-8CD0-4A83-96DA-466284BB4BD8").ToByteArray());
                Assert.IsGreaterThan(0, kind);
                pdb[kind]++;
                File.WriteAllBytes(path, pdb);
                break;
        }

        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null));
        StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null, required: true), expected);
    }

    /// <summary>A PDB inside the DLL is enough, and what it says is compared as ever.</summary>
    [TestMethod]
    public void EmbeddedPdbIsEnoughWhereOneIsRequired()
    {
        var directory = NewDirectory();
        var dll = Emit(Compilation(directory), directory, DebugInformationFormat.Embedded);

        Assert.IsNull(PdbOrigin.Difference(dll, Compilation(directory), null, required: true));
        Assert.AreEqual("it was compiled from another state of 'T.cs' than the one the rules were read from",
            PdbOrigin.Difference(dll, Compilation(directory, Code + "\n"), null, required: true));
    }

    /// <summary>A template that generated code names with <c>#line</c> is no file the compiler read.</summary>
    [TestMethod]
    public void FilesThatOnlyALineDirectiveNamesAreLeftOut()
    {
        var directory = NewDirectory();
        var compilation = Compilation(directory, "namespace N { public static class T {\n#line 1 \"Page.cshtml\"\npublic static int M(int a) => a;\n#line 1 \"Other.cs\"\npublic static int K(int a) => a;\n} }");

        Assert.IsNull(PdbOrigin.Difference(Emit(compilation, directory), compilation, null));
    }

    /// <summary>The SDK writes the source revision into such a file. With code in it the same difference counts.</summary>
    [TestMethod]
    [DataRow("", true)]
    [DataRow("class C { int M() => 1; }", false)]
    public void ChangedAssemblyAttributesAloneAreNoDifference(string code, bool ignored)
    {
        var directory = NewDirectory();
        CSharpCompilation Both(string version) => Compilation(directory).AddSyntaxTrees(Compilation(directory,
            $"using System.Reflection;\n[assembly: AssemblyInformationalVersion(\"{version}\")]\n{code}", "Pdb.AssemblyInfo.cs").SyntaxTrees);

        var dll = Emit(Both("1.0+a"), directory);
        Assert.AreEqual(ignored, PdbOrigin.Difference(dll, Both("1.0+b"), null) is null);
    }

    [TestMethod]
    public void CompilerOfAnSdkThatIsNotInstalledIsUnknown()
    {
        Assert.IsNull(PdbOrigin.CompilerOf("0.0.1"));
        Assert.IsNull(PdbOrigin.CompilerOf(null));
    }
}
