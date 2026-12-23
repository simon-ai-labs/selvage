using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Selvage.Cli.Identity;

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

    private static string Emit(CSharpCompilation compilation, string directory, DebugInformationFormat format = DebugInformationFormat.PortablePdb)
    {
        var dll = Path.Combine(directory, "Pdb.dll");
        using (var image = File.Create(dll))
        {
            using var pdb = format == DebugInformationFormat.Embedded ? null : File.Create(Path.Combine(directory, "Pdb.pdb"));
            Assert.IsTrue(compilation.Emit(image, pdb, options: new EmitOptions(debugInformationFormat: format, pdbFilePath: "Pdb.pdb")).Success);
        }

        return dll;
    }

    [TestMethod]
    [DataRow(DebugInformationFormat.PortablePdb, SourceHashAlgorithm.Sha256)]
    [DataRow(DebugInformationFormat.PortablePdb, SourceHashAlgorithm.Sha1)]
    [DataRow(DebugInformationFormat.Embedded, SourceHashAlgorithm.Sha256)]
    public void SameSourcesAndOptionsAreNoDifferenceAndAnotherStateOfAFileIs(DebugInformationFormat format, SourceHashAlgorithm hash)
    {
        var directory = NewDirectory();
        var dll = Emit(Compilation(directory, hash: hash), directory, format);

        Assert.IsNull(PdbOrigin.Difference(dll, Compilation(directory), null));
        Assert.AreEqual("it was compiled from another state of 'T.cs' than the one the rules were read from",
            PdbOrigin.Difference(dll, Compilation(directory, Code + "\n"), null));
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
