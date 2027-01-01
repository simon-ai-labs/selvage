using System.Collections.Immutable;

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
    [DataRow("no references", "its PDB does not record the references of the compiler, ")]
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
                var kind = pdb.AsSpan().IndexOf(new Guid(state == "no options" ? "B5FEEC05-8CD0-4A83-96DA-466284BB4BD8" : "7E4D4708-096E-4C5C-AEDA-CB10BA6A740D").ToByteArray());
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

    /// <summary>A DLL or a PDB that was cut off or changed. .NET ends with other exceptions here than for a file that is no DLL at all.</summary>
    [TestMethod] // issue 480
    [DataRow(DebugInformationFormat.Embedded)]
    [DataRow(DebugInformationFormat.PortablePdb)]
    public void DamagedDllOrPdbIsADifferenceAndNoneOfAnotherDllIs(DebugInformationFormat format)
    {
        var directory = NewDirectory();
        var compilation = Compilation(directory);
        var dll = Emit(compilation, directory, format);
        var image = File.ReadAllBytes(dll);
        foreach (var required in new[] { true, false })
        {
            Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, required: required), "Neighbouring case, the files of the compiler.");
            StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null, required: required, bytes: TestAssemblies.WithDamagedPdbEntry(image)), "its PDB cannot be read: The file is damaged. ");
            StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null, required: required, bytes: TestAssemblies.WithDamagedMetadata(image)), "its PDB cannot be read: The file is damaged. ");
        }

        if (format == DebugInformationFormat.PortablePdb)
        {
            var pdb = Path.Combine(directory, "Pdb.pdb");
            var written = File.ReadAllBytes(pdb);
            File.WriteAllBytes(pdb, TestAssemblies.WithDamagedMetadata(written));
            StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null, required: true), "its PDB cannot be read: The file is damaged. ");

            // The PDB of another DLL, and none at all
            var other = NewDirectory();
            Emit(Compilation(other, Code.Replace("=> a", "=> -a", StringComparison.Ordinal)), other);
            File.Copy(Path.Combine(other, "Pdb.pdb"), pdb, overwrite: true);
            StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null, required: true), "there is no portable PDB of it");
            File.Delete(pdb);
            StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null, required: true), "there is no portable PDB of it");
        }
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

    private const string Attribute = "[assembly: System.Reflection.AssemblyTrademark(\"T\")]\n";
    private const string Far = "namespace Rules { public static class Limits { public const int Max = 100; } }\n";
    private const string Near = "namespace N { public static class Limits { public const int Max = 100; } }\n";

    /// <summary>Stands for the attributes that name a key: a real one needs the key.</summary>
    private const string Key = " namespace System.Reflection { public class OwnKeyAttribute : Attribute { public OwnKeyAttribute(string s) { } } }";

    /// <summary>A compilation of the files, each written as "path|text" and parsed as the tool reads it.</summary>
    private static CSharpCompilation Files(string directory, params string[] files)
    {
        SyntaxTree Tree(string file)
        {
            var (name, text) = (file.Split('|')[0], file[(file.IndexOf('|', StringComparison.Ordinal) + 1)..]);
            var path = Path.Combine(directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            var bytes = File.ReadAllBytes(path);
            return CSharpSyntaxTree.ParseText(SourceText.From(bytes, bytes.Length, checksumAlgorithm: SourceHashAlgorithm.Sha256), path: path);
        }

        return CSharpCompilation.Create("Pdb", files.Select(Tree).ToList(), TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    /// <summary>What was read without having been compiled can change the meaning of a rule, as a nearer class of constants does (issue 238).</summary>
    [TestMethod]
    [DataRow(new[] { "T.cs|" + Code }, new[] { "T.cs|" + Code, "Near.cs|" + Near },
        "it was compiled from 1 source file, the rules were read from 2, for example 'Near.cs', which its PDB does not list", DisplayName = "a new file")]
    [DataRow(new[] { "T.cs|" + Code, "Info.cs|" + Attribute }, new[] { "T.cs|" + Code, "Info.cs|" + Attribute, "Near.txt|// nothing" },
        "it was compiled from 2 source files, the rules were read from 3, for example 'Near.txt', which its PDB does not list", DisplayName = "a new file without code")]
    [DataRow(new[] { "T.cs|" + Code, "Near.cs|" + Near }, new[] { "T.cs|" + Code },
        "it was compiled from another state of 'Near.cs' than the one the rules were read from", DisplayName = "a file that is gone")]
    [DataRow(new[] { "T.cs|" + Code, "Rules/Limits.cs|" + Far, "Properties/Limits.cs|" + Attribute }, new[] { "T.cs|" + Code, "Rules/Limits.cs|" + Far + "\n", "Properties/Limits.cs|" + Attribute },
        "it was compiled from another state of 'Limits.cs' than the one the rules were read from", DisplayName = "changed, and another file with its name holds only attributes")]
    [DataRow(new[] { "T.cs|" + Code, "Near.cs|" + Near }, new[] { "T.cs|" + Code, "Near.cs|// " + Near },
        "it was compiled from another state of 'Near.cs' than the one the rules were read from", DisplayName = "commented out")]
    [DataRow(new[] { "T.cs|" + Code, "Near.cs|" + Attribute + Near }, new[] { "T.cs|" + Code, "Near.cs|" + Attribute },
        "it was compiled from another state of 'Near.cs' than the one the rules were read from", DisplayName = "attributes that had a type next to them")]
    [DataRow(new[] { "T.cs|" + Code, "Info.cs|global using Limits = System.Math;\n" + Attribute }, new[] { "T.cs|" + Code, "Info.cs|" + Attribute },
        "it was compiled from another state of 'Info.cs' than the one the rules were read from", DisplayName = "attributes that had a global using above them")]
    [DataRow(new[] { "T.cs|" + Code, "Limits.txt|" + Far }, new[] { "T.cs|" + Code, "Limits.txt|" + Far + "\n" },
        "it was compiled from another state of 'Limits.txt' than the one the rules were read from", DisplayName = "another ending than .cs")]
    [DataRow(new[] { "T.cs|" + Code, "A.cs|// a", "B.cs|// a" }, new[] { "T.cs|" + Code, "A.cs|// a", "B.cs|// b" },
        "it was compiled from another state of 'B.cs' than the one the rules were read from", DisplayName = "one of two files with the same content")]
    [DataRow(new[] { "T.cs|" + Code + Key, "Info.cs|[assembly: System.Reflection.OwnKey(\"a\")]" }, new[] { "T.cs|" + Code + Key, "Info.cs|[assembly: System.Reflection.OwnKey(\"b\")]" },
        "it was compiled from another state of 'Info.cs' than the one the rules were read from", DisplayName = "the name of a key")]
    [DataRow(new[] { "T.cs|" + Code, "Info.cs|[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"a\")]" }, new[] { "T.cs|" + Code, "Info.cs|[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"b\")]" },
        "it was compiled from another state of 'Info.cs' than the one the rules were read from", DisplayName = "an attribute that does not describe the assembly")]
    [DataRow(new[] { "T.cs|" + Code, "Info.cs|" + Attribute }, new[] { "T.cs|" + Code, "Info.cs|\n" + Attribute },
        "it was compiled from another state of 'Info.cs' than the one the rules were read from", DisplayName = "attributes with another line above them")]
    public void EveryFileThatWasReadHasToBeOneThatWasCompiled(string[] compiled, string[] read, string expected)
    {
        var directory = NewDirectory();
        var dll = Emit(Files(directory, compiled), directory);
        Assert.IsNull(PdbOrigin.Difference(dll, Files(directory, [.. compiled.Reverse()]), null, required: true), "Neighbouring case, the same files in another order.");

        Assert.AreEqual(expected, PdbOrigin.Difference(dll, Files(directory, read), null, required: true));
        Assert.AreEqual(expected, PdbOrigin.Difference(dll, Files(directory, read), null), "The same without the demand for a PDB.");
    }

    /// <summary>The SDK writes version and source revision into attributes, and a text next to them may be another one as well.</summary>
    [TestMethod]
    [DataRow("a \"quoted\" \\ title", "a title", "2.0.0.0")]
    [DataRow("a title", "a \"quoted\" \\ title", "1.0.0.0")]
    public void AttributesWithOtherValuesAreNoDifference(string built, string now, string version)
    {
        var directory = NewDirectory();
        static string Info(string title, string version) => $"""
            Info.cs|using System.Reflection;
            [assembly: AssemblyTitle({SymbolDisplay.FormatLiteral(title, quote: true)})]
            [assembly: AssemblyVersion("{version}"), AssemblyFileVersion(version: "{version}")]
            [assembly: AssemblyMetadata("Same", "0"), AssemblyMetadata(nameof(System), "0")]
            [assembly: AssemblyMetadata("Commit", "{title.Length}")]
            [assembly: System.CLSCompliant(false)] // §
            """;
        var dll = Emit(Files(directory, "T.cs|" + Code, Info(built, "1.0.0.0")), directory);

        Assert.IsNull(PdbOrigin.Difference(dll, Files(directory, "T.cs|" + Code, Info(now, version)), null, required: true));
    }

    /// <summary>
    /// The attributes of all files stand in the DLL one behind the other, in the order of the files, and equal ones only once (issue 317).
    /// So the texts of a file are found by its place, and the files before it count.
    /// </summary>
    [TestMethod]
    [DataRow("Serviceable", "True", DisplayName = "the same attribute with other texts")]
    [DataRow("Repository", "R", DisplayName = "the same attribute with the same texts")]
    [DataRow("Commit", null, DisplayName = "the same attribute, and both change")]
    public void AttributeMayStandInTwoFiles(string key, string? value)
    {
        var directory = NewDirectory();
        string[] With(string commit, string more = "") =>
        [
            "T.cs|" + Code,
            $"zz/Info.cs|using System.Reflection;\n[assembly: AssemblyMetadata(\"{key}\", \"{value ?? commit}\")]",
            $"obj/Pdb.AssemblyInfo.cs|using System.Reflection;\n[assembly: AssemblyMetadata(\"Repository\", \"R\")]\n[assembly: AssemblyMetadata(\"Commit\", \"{commit}\")]{more}",
        ];
        var dll = Emit(Files(directory, With("a")), directory);

        Assert.IsNull(PdbOrigin.Difference(dll, Files(directory, With("b")), null, required: true));
        Assert.AreEqual("it was compiled from another state of 'Pdb.AssemblyInfo.cs' than the one the rules were read from",
            PdbOrigin.Difference(dll, Files(directory, With("b", " // §")), null, required: true), "Neighbouring case, another line in the file.");
    }

    /// <summary>
    /// Attributes that are equal now can have been two in the DLL, each with a text of its own (issue 317). The number of them in the DLL says so. If it says that only some of them were one,
    /// or that two were one that are not equal now, their places are not known, and the DLL is refused.
    /// </summary>
    [TestMethod]
    [DataRow("Channel=stable", "Channel=beta", "Channel=stable", "Channel=stable", true, DisplayName = "two in the DLL, equal now")]
    [DataRow("Channel=beta", "Channel=beta", "Channel=stable", "Channel=stable", true, DisplayName = "one in the DLL, equal now")]
    [DataRow("Channel=stable", "Channel=stable", "Channel=stable", "Channel=beta", false, DisplayName = "one in the DLL, two now")]
    [DataRow("Channel=stable Site=s", "Channel=beta Site=s", "Channel=stable Site=s", "Channel=stable Site=s", false, DisplayName = "one pair of two is one in the DLL, both are equal now")]
    public void EqualAttributesMayHaveBeenTwo(string firstBuilt, string secondBuilt, string firstNow, string secondNow, bool accepted)
    {
        var directory = NewDirectory();
        static string Info(string values) => "using System.Reflection;\n"
            + string.Concat(values.Split(' ').Select(v => v.Split('=')).Select(v => $"[assembly: AssemblyMetadata(\"{v[0]}\", \"{v[1]}\")]\n"));
        string[] With(string first, string second) => ["T.cs|" + Code, "Info.cs|" + Info(first), "obj/Pdb.AssemblyInfo.cs|" + Info(second)];
        var dll = Emit(Files(directory, With(firstBuilt, secondBuilt)), directory);

        Assert.AreEqual(accepted, PdbOrigin.Difference(dll, Files(directory, With(firstNow, secondNow)), null, required: true) is null);
    }

    /// <summary>Text of n characters.</summary>
    private static string Of(int n) => new('x', n);

    /// <summary>A text and how the SDK writes it, by a name for the test.</summary>
    private static readonly Dictionary<string, (string Value, string Written)> TextsOfTheSdk = new()
    {
        ["escapes"] = ("The team's \"\\\t\r\n\0\u0085\u2028\u2029 ä", """
            "The team\'s \"\\\t\r\n\0\u0085\u2028\u2029 ä"
            """),
        ["81 characters"] = (Of(81), $"\"{Of(81)}\""),
        ["82 characters"] = (Of(82), $"(\"{Of(81)}\" +\n    \"x\")"),
        ["162 characters"] = (Of(162), $"(\"{Of(81)}\" +\n    \"{Of(80)}\" +\n    \"x\")"),
        ["surrogates at the end of a line"] = (Of(80) + "\U0001F600", $"\"{Of(80)}\U0001F600\""),
        ["surrogates before a new line"] = (Of(80) + "\U0001F600y", $"(\"{Of(80)}\U0001F600\" +\n    \"y\")"),
        ["255 characters"] = (Of(254) + "'", $"(\"{Of(81)}\" +\n    \"{Of(80)}\" +\n    \"{Of(80)}\" +\n    \"{Of(13)}\\'\")"),
        ["256 characters"] = (Of(253) + "'\"\\", $"@\"{Of(253)}'\"\"\\\""),
        ["1500 characters"] = (Of(1500), $"@\"{Of(1500)}\""),
        ["1501 characters"] = (Of(1501), "(\"" + Of(81) + string.Concat(Enumerable.Repeat($"\" +\n    \"{Of(80)}", 17)) + $"\" +\n    \"{Of(60)}\")"),
        ["256 characters with a zero"] = ("\0" + Of(255), $"(\"\\0{Of(80)}\" +\n    \"{Of(80)}\" +\n    \"{Of(80)}\" +\n    \"{Of(15)}\")"),
    };

    /// <summary>The SDK writes a long text in several lines or as a verbatim string, and an apostrophe with a backslash. The way back to a short text is one as well.</summary>
    [TestMethod]
    [DataRow("escapes")]
    [DataRow("81 characters")]
    [DataRow("82 characters")]
    [DataRow("162 characters")]
    [DataRow("surrogates at the end of a line")]
    [DataRow("surrogates before a new line")]
    [DataRow("255 characters")]
    [DataRow("256 characters")]
    [DataRow("1500 characters")]
    [DataRow("1501 characters")]
    [DataRow("256 characters with a zero")]
    public void TextsAreReplacedInTheFormTheSdkWrites(string text)
    {
        var (value, written) = TextsOfTheSdk[text];
        Assert.AreEqual(value, CSharpSyntaxTree.ParseText($"[assembly: A({written})]").GetRoot().DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken)).Aggregate("", (all, t) => all + t.ValueText));
        var directory = NewDirectory();
        foreach (var newLine in new[] { "\n", "\r\n" })
        {
            string[] With(string literal, string end = "") => ["T.cs|" + Code, "Info.cs|" + $"using System.Reflection;\n[assembly: AssemblyTitle({literal})]\n{end}".Replace("\n", newLine, StringComparison.Ordinal)];
            var dll = Emit(Files(directory, With(written)), directory);
            Assert.IsNull(PdbOrigin.Difference(dll, Files(directory, With("\"short\"")), null, required: true));
            Assert.AreEqual("it was compiled from another state of 'Info.cs' than the one the rules were read from",
                PdbOrigin.Difference(dll, Files(directory, With("\"short\"", "// §")), null, required: true), "Neighbouring case, another line in the file.");

            dll = Emit(Files(directory, With("\"short\"")), directory);
            Assert.IsNull(PdbOrigin.Difference(dll, Files(directory, With(written)), null, required: true));
        }
    }

    /// <summary>The DLL always has a version of four parts, and the project can name fewer. Then only parts that are 0 are missing.</summary>
    [TestMethod]
    [DataRow("1.2", "1.3", true)]
    [DataRow("1.2", "1.3.4.5", true)]
    [DataRow("1", "2", true)]
    [DataRow("1.0.3", "1.0.4", true)]
    [DataRow("0.0.0.0", "1.2", true)]
    [DataRow("1.2", "1.2", true)]
    [DataRow("01.2", "01.2", true)]
    [DataRow("01.2", "1.3", false)]
    public void VersionMayHaveFewerPartsThanTheOneOfTheDll(string built, string now, bool accepted)
    {
        var directory = NewDirectory();
        static string[] With(string version, string commit) => ["T.cs|" + Code, $"Info.cs|using System.Reflection;\n[assembly: AssemblyVersion(\"{version}\")]\n[assembly: AssemblyInformationalVersion(\"{commit}\")]"];
        var dll = Emit(Files(directory, With(built, "a")), directory);

        Assert.AreEqual(accepted ? null : "it was compiled from another state of 'Info.cs' than the one the rules were read from",
            PdbOrigin.Difference(dll, Files(directory, With(now, "b")), null, required: true));
    }

    /// <summary>The file of attributes keeps its byte order mark and its encoding.</summary>
    [TestMethod]
    [DataRow("utf-8")]
    [DataRow("utf-16")]
    public void AttributesWithAByteOrderMarkMayHaveOtherValues(string encoding)
    {
        var directory = NewDirectory();
        CSharpCompilation With(string title)
        {
            var path = Path.Combine(directory, "T.cs");
            File.WriteAllText(path, $"[assembly: System.Reflection.AssemblyTitle(\"{title}\")]", Encoding.GetEncoding(encoding));
            return Compilation(directory, File.ReadAllBytes(path));
        }

        var dll = Emit(With("ä"), directory);
        Assert.IsNull(PdbOrigin.Difference(dll, With("b"), null, required: true));
    }

    /// <summary>A module holds no values of an assembly that could take the place of others.</summary>
    [TestMethod]
    public void AttributesOfAModuleHaveNoOtherValues()
    {
        var directory = NewDirectory();
        CSharpCompilation With(string title)
        {
            var files = Files(directory, "T.cs|" + Code, $"Info.cs|[assembly: System.Reflection.AssemblyTitle(\"{title}\")]");
            return files.WithOptions(files.Options.WithOutputKind(OutputKind.NetModule));
        }

        var module = Emit(With("a"), directory);
        Assert.IsNull(PdbOrigin.Difference(module, With("a"), null, required: true));
        Assert.AreEqual("it was compiled from another state of 'Info.cs' than the one the rules were read from", PdbOrigin.Difference(module, With("b"), null, required: true));
    }

    /// <summary>A type of the project can have a name in System.Reflection and be used without arguments or with others than one text.</summary>
    [TestMethod]
    public void AttributesOfAnyShapeAreCompared()
    {
        const string own = "Own.cs|namespace System.Reflection { [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)] public class OwnAttribute : Attribute { public OwnAttribute(params string[] s) { } public OwnAttribute() { } public OwnAttribute(int n) { } } }";
        var directory = NewDirectory();
        static string Info(string value) => $"Info.cs|[assembly: System.Reflection.Own]\n[assembly: System.Reflection.Own(1)]\n[assembly: System.Reflection.Own(\"a\", \"b\")]\n[assembly: System.Reflection.AssemblyTitle(\"{value}\")]";
        var dll = Emit(Files(directory, own, Info("a")), directory);

        Assert.IsNull(PdbOrigin.Difference(dll, Files(directory, own, Info("b")), null, required: true));
        Assert.IsNotNull(PdbOrigin.Difference(dll, Files(directory, own, Info("b").Replace("\"a\", \"b\"", "\"a\", \"c\"", StringComparison.Ordinal)), null, required: true));
    }

    /// <summary>Behind the source files the PDB lists templates with a checksum, as Razor names them, and embedded files. The compiler compiled none of them.</summary>
    [TestMethod]
    public void DocumentsThatAreNoSourceFilesAreLeftOut()
    {
        var directory = NewDirectory();
        const string page = "#pragma checksum \"Page.cs\" \"{8829d00f-11b8-4213-878b-770e8597ac16}\" \"00000000000000000000000000000000000000000000000000000000000000ff\"\n";
        var compilation = Files(directory, "T.cs|" + page + Code.Replace("public static int M", "\n#line 1 \"Page.cs\"\npublic static int M", StringComparison.Ordinal), "Same/T.cs|// a");
        var dll = Path.Combine(directory, "Pdb.dll");
        using (var image = File.Create(dll))
        {
            var notes = Path.Combine(directory, "Notes.cs");
            var embedded = EmbeddedText.FromSource(notes, SourceText.From("no code", Encoding.UTF8));
            var options = new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded, pdbFilePath: "Pdb.pdb");
            Assert.IsTrue(compilation.Emit(image, options: options, embeddedTexts: [embedded]).Success);
        }

        using (var pe = new PEReader(File.OpenRead(dll)))
        {
            using var pdb = pe.ReadEmbeddedPortablePdbDebugDirectoryData(pe.ReadDebugDirectory().Single(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb));
            var names = pdb.GetMetadataReader().Documents.Select(d => Path.GetFileName(pdb.GetMetadataReader().GetString(pdb.GetMetadataReader().GetDocument(d).Name))).ToList();
            CollectionAssert.AreEquivalent(new[] { "T.cs", "T.cs", "Page.cs", "Notes.cs" }, names);
            CollectionAssert.AreEqual(new[] { "T.cs", "T.cs" }, names.Take(2).ToList(), "The source files are the first ones.");
        }

        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, required: true));
    }

    /// <summary>What is compared with the PDB is the text the rules were read from, and not what stands in the file by then.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FileThatIsWrittenAgainAfterItWasReadIsADifference(bool there)
    {
        var directory = NewDirectory();
        var dll = Emit(Files(directory, "T.cs|" + Code, "Limits.cs|" + Far), directory);
        var read = Files(directory, "T.cs|" + Code, "Limits.cs|" + Far.Replace("100", "1000", StringComparison.Ordinal));
        var limits = Path.Combine(directory, "Limits.cs");
        if (there)
        {
            File.WriteAllText(limits, Far); // What was compiled is back, so the file alone would say nothing.
        }
        else
        {
            File.Delete(limits);
        }

        Assert.AreEqual("'Limits.cs' was changed after the rules had been read from it", PdbOrigin.Difference(dll, read, null));
    }

    /// <summary>
    /// A tool that rewrites the DLL after the compiler, such as Fody, leaves out the files without code. The number of files stays in the options. The last document of the
    /// PDB is taken away as such a tool does it: nothing refers to it.
    /// </summary>
    [TestMethod]
    public void PdbThatListsFewerFilesThanWereCompiledIsADifference()
    {
        var directory = NewDirectory();
        var compilation = Files(directory, "T.cs|" + Code, "Limits.cs|" + Far);
        var dll = Emit(compilation, directory);
        Assert.IsNull(PdbOrigin.Difference(dll, compilation, null, required: true));
        var path = Path.Combine(directory, "Pdb.pdb");
        File.WriteAllBytes(path, TestAssemblies.WithoutLastDocument(File.ReadAllBytes(path)));

        Assert.AreEqual("its PDB does not list 'Limits.cs', so what was compiled from this file is not known. A tool that rewrites the DLL after the compiler can leave files out",
            PdbOrigin.Difference(dll, compilation, null, required: true));
        Assert.AreEqual("it was compiled from 2 source files, the rules were read from 1", PdbOrigin.Difference(dll, Files(directory, "T.cs|" + Code), null, required: true));
    }

    /// <summary>A map of paths can give two files one name. The compiler then lists only one of them, and nothing says what the other held. With a name for each there is no difference.</summary>
    [TestMethod]
    [DataRow("/_/", false)]
    [DataRow("/_1/", true)]
    public void MappedPathsAreNoDifferenceUnlessTwoFilesGetOne(string second, bool same)
    {
        var directory = NewDirectory();
        var compilation = Files(directory, "a/T.cs|" + Code, "b/T.cs|" + Far);
        var map = ImmutableArray.Create(KeyValuePair.Create(Path.Combine(directory, "a") + "/", "/_/"), KeyValuePair.Create(Path.Combine(directory, "b") + "/", second));
        var dll = Emit(compilation.WithOptions(compilation.Options.WithSourceReferenceResolver(new SourceFileResolver([], directory, map))), directory);

        Assert.AreEqual(same ? null : "its PDB does not list 'T.cs', so what was compiled from this file is not known. A tool that rewrites the DLL after the compiler can leave files out",
            PdbOrigin.Difference(dll, compilation, null, required: true));
    }

    [TestMethod]
    public void VersionOfACompilerThatIsNotInstalledIsUnknown()
    {
        var compiler = typeof(CSharpCompilation).Assembly.Location;
        var directory = NewDirectory();

        Assert.IsNull(PdbOrigin.VersionOf(null));
        Assert.IsNull(PdbOrigin.VersionOf(compiler + ".gone"));
        Assert.IsNull(PdbOrigin.Difference(Emit(Compilation(directory), directory), Compilation(directory), PdbOrigin.VersionOf(compiler), required: true), "Neighbouring case, the compiler that made the DLL.");
    }

    /// <summary>
    /// Compiles a library in a directory of its own. The attributes are those of a library whose types a project can embed. A netmodule is what <c>/addmodule</c> takes.
    /// </summary>
    private static string Library(string name, int constant, Platform platform = Platform.AnyCpu)
    {
        var module = name.EndsWith(".netmodule", StringComparison.Ordinal);
        const string embeddable = "[assembly: System.Runtime.InteropServices.Guid(\"6E0C2A2B-0C3B-4C41-9B0C-6C1A7A5E3B10\")]\n[assembly: System.Runtime.InteropServices.ImportedFromTypeLib(\"K\")]\n";
        var file = Path.Combine(NewDirectory(), name);
        var compiled = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(name), [CSharpSyntaxTree.ParseText($"{(module ? "" : embeddable)}public static class K {{ public const int E = {constant}; }}")],
            [.. TestAssemblies.Runtime, MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.InteropServices.dll"))],
            new CSharpCompilationOptions(module ? OutputKind.NetModule : OutputKind.DynamicallyLinkedLibrary, platform: platform, deterministic: true)).Emit(file);
        Assert.IsTrue(compiled.Success, string.Join("\n", compiled.Diagnostics));
        return file;
    }

    /// <summary>Each reference is written as file=constant, with the aliases behind a colon. The alias <c>embed</c> stands for EmbedInteropTypes.</summary>
    private static CSharpCompilation WithReferences(string directory, params string[] references)
        => Compilation(directory).AddReferences(references.Select(r =>
        {
            var parts = r.Split('=', ':');
            var file = Library(parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture));
            var kind = file.EndsWith(".netmodule", StringComparison.Ordinal) ? MetadataImageKind.Module : MetadataImageKind.Assembly;
            var embedded = parts.Length > 2 && parts[2] == "embed";
            return MetadataReference.CreateFromFile(file, new MetadataReferenceProperties(kind, parts.Length > 2 && !embedded ? [.. parts[2].Split(',')] : [], embedded));
        }));

    /// <summary>
    /// A constant in a clause has the value of the library the rules were read with, and the DLL that of the one it was compiled with (issue 329). Every library is compiled
    /// into a directory of its own, so none has the path of the other side.
    /// </summary>
    [TestMethod]
    [DataRow("K.dll=1", "K.dll=1", null)]
    [DataRow("K.dll=1:old,older", "K.dll=1:older,old", null)]
    [DataRow("K.dll=1|K.dll=1:old", "K.dll=1:global,old", null, DisplayName = "the compiler joins two references to one library")]
    [DataRow("K.dll=1:embed", "K.dll=1:embed", null)]
    [DataRow("K.netmodule=1", "K.netmodule=1", null)]
    [DataRow("K.dll=1", "K.dll=0", "it was compiled with another version of the reference 'K.dll' than the one the rules were read with")]
    [DataRow("K.netmodule=1", "K.netmodule=0", "it was compiled with another version of the reference 'K.netmodule' than the one the rules were read with")]
    [DataRow("K.dll=1:old|Near.dll=0", "K.dll=1|Near.dll=0:old", "it was compiled with other Aliases or another EmbedInteropTypes for the reference 'K.dll' than the rules were read with")]
    [DataRow("K.dll=1:embed", "K.dll=1", "it was compiled with other Aliases or another EmbedInteropTypes for the reference 'K.dll' than the rules were read with")]
    [DataRow("K.dll=1", "Near.dll=1", "it was compiled with the reference 'K.dll', which the rules were not read with")]
    [DataRow("", "K.dll=1", "it was compiled without the reference 'K.dll', which the rules were read with")]
    public void ReferencesAreCompared(string built, string read, string? difference)
    {
        var directory = NewDirectory();
        var dll = Emit(WithReferences(directory, built.Split('|', StringSplitOptions.RemoveEmptyEntries)), directory);
        var now = WithReferences(directory, read.Split('|'));

        Assert.AreEqual(difference, PdbOrigin.Difference(dll, now, null, required: true));
        Assert.AreEqual(difference, PdbOrigin.Difference(dll, now, null), "A check compares them too.");
    }

    /// <summary>A program has a class with its entry point, and the table of files of a DLL also has resources that lie next to it. Neither is a reference.</summary>
    [TestMethod]
    public void ReferencesOfAProgramWithALinkedFileAreCompared()
    {
        var directory = NewDirectory();
        var program = Compilation(directory, "public static class T { public static void Main() { } }").AddReferences(MetadataReference.CreateFromFile(Library("K.dll", 1)));
        program = program.WithOptions(program.Options.WithOutputKind(OutputKind.ConsoleApplication).WithMainTypeName("T"));
        var dll = Path.Combine(directory, "Pdb.dll");
        using (var image = File.Create(dll))
        {
            Assert.IsTrue(program.Emit(image, manifestResources: [new ResourceDescription("Text", "Text.txt", () => new MemoryStream([1]), isPublic: true)],
                options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded)).Success);
        }

        Assert.IsNull(PdbOrigin.Difference(dll, program, null, required: true));
        Assert.AreEqual("it was compiled with the reference 'K.dll', which the rules were not read with",
            PdbOrigin.Difference(dll, program.RemoveReferences(program.References.Last()), null, required: true));
    }

    [TestMethod]
    public void ReferencesThatCannotBeComparedAreADifference()
    {
        var directory = NewDirectory();
        var compilation = WithReferences(directory, "K.dll=1");
        var dll = Emit(compilation, directory);
        var agnostic = compilation.AddReferences(MetadataReference.CreateFromFile(Library("K.netmodule", 1, Platform.X64), new MetadataReferenceProperties(MetadataImageKind.Module)));
        StringAssert.StartsWith(PdbOrigin.Difference(dll, agnostic, null), "its references cannot be compared with those of the project: error CS8010: ");

        // The last entry of the record: name, no alias, flags, time stamp, size and module version id. Without a zero the name has no end.
        var path = Path.Combine(directory, "Pdb.pdb");
        var pdb = File.ReadAllBytes(path);
        var entry = pdb.AsSpan().IndexOf("K.dll\0\0"u8);
        Assert.IsGreaterThan(0, entry);
        pdb.AsSpan(entry, 32).Fill((byte)'x');
        File.WriteAllBytes(path, pdb);
        StringAssert.StartsWith(PdbOrigin.Difference(dll, compilation, null), "its PDB cannot be read: ");
    }

    /// <summary>
    /// The PDB does not say which key the DLL is signed with, and a library can show its internal members to one key only (issue 329). Then a clause can mean another member than the compiler saw.
    /// Where every library treats both the same, the key is no difference: a project can be signed by its release build alone.
    /// </summary>
    [TestMethod]
    [DataRow("Pdb, PublicKey=K", "K", "", "Pdb")]
    [DataRow("Pdb, PublicKey=K", "", "K", "Pdb")]
    [DataRow("Pdb, PublicKey=K", "K", "L", "Pdb")]
    [DataRow("Pdb", "", "", "Other", DisplayName = "the name of the project depends on a property")]
    [DataRow("Pdb, PublicKey=K", "K", "K", null)]
    [DataRow("Pdb, PublicKey=K", "", "L", null, DisplayName = "neither of the two is a friend")]
    [DataRow("Pdb", "K", "", null, DisplayName = "both are friends, because the library names no key")]
    [DataRow("Other, PublicKey=K", "K", "", null, DisplayName = "the friend is another project")]
    [DataRow("", "K", "", null)]
    public void KeyIsADifferenceIfALibraryOpensToOneOfTheTwo(string friend, string builtWith, string readWith, string? name)
    {
        var keys = new[] { "K", "L" }.ToDictionary(k => k, _ => NewKey());
        string Hex(string key) => Convert.ToHexString(keys[key].AsSpan());
        string Named(string assembly, string key)
            => $"'{assembly}, PublicKeyToken={(key.Length == 0 ? "null" : Convert.ToHexStringLower(new AssemblyIdentity("A", publicKeyOrToken: keys[key], hasPublicKey: true).PublicKeyToken.AsSpan()))}'";
        var attribute = friend.Length == 0 ? "" : $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{friend.Replace("=K", "=" + Hex("K"), StringComparison.Ordinal)}\")] ";
        var directory = NewDirectory();
        var library = Path.Combine(directory, "Friendly.dll");
        Assert.IsTrue(CSharpCompilation.Create("Friendly", [CSharpSyntaxTree.ParseText(attribute + "internal static class K { }")], TestAssemblies.Runtime,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(library).Success);
        CSharpCompilation Signed(string key)
        {
            var project = Compilation(directory).AddReferences(MetadataReference.CreateFromFile(library));
            return key.Length == 0 ? project : project.WithOptions(project.Options.WithCryptoPublicKey(keys[key]).WithDelaySign(true));
        }

        var dll = Emit(Signed(builtWith), directory);
        var read = Signed(readWith).WithAssemblyName(name ?? "Pdb");
        var difference = name is null ? null : $"its name and key are {Named("Pdb", builtWith)}, the project was read as {Named(name, readWith)}, and 'Friendly' shows its internal members to only one of them";

        Assert.AreEqual(difference, PdbOrigin.Difference(dll, read, null, required: true));
        File.Delete(Path.Combine(directory, "Pdb.pdb"));
        Assert.AreEqual(difference, PdbOrigin.Difference(dll, read, null), "The key stands in the DLL, so a check compares it without a PDB too.");
    }

    /// <summary>The public half of a new key, as an assembly has it.</summary>
    private static ImmutableArray<byte> NewKey()
    {
        using var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(1024);
        var file = Path.Combine(NewDirectory(), "key.snk");
        File.WriteAllBytes(file, rsa.ExportCspBlob(includePrivateParameters: true));
        return CSharpCompilation.Create("Signed", options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, cryptoKeyFile: file, strongNameProvider: new DesktopStrongNameProvider())).Assembly.Identity.PublicKey;
    }
}
