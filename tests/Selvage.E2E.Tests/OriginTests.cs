using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Selvage.E2E.Tests;

/// <summary>
/// The rule is read from the source files after the build (issue 238). A file the compiler never saw can change what the rule means, so every file that was read has to be one
/// the PDB lists. The DLL breaks the rule with the greatest value 100 it was compiled with and keeps the one with 1000 that is read afterwards.
/// </summary>
[TestClass]
public sealed class OriginTests
{
    private const string Orders = """
        using Rules;
        using Selvage;

        namespace Shop
        {
            public static class Orders
            {
                [Verify]
                public static int Clamp(int amount)
                {
                    Spec.Ensures((int r) => r <= Limits.Max);
                    return amount > 1000 ? 1000 : amount;
                }

                public static int Limit() => Limits.Max;
            }
        }
        """;

    private const string Changed = "does not come from the project as it was read: ";

    /// <summary>Without the files the SDK adds, the last item of the project is the last source file.</summary>
    private const string NoAttributes = "<GenerateAssemblyInfo>false</GenerateAssemblyInfo><GenerateTargetFrameworkAttribute>false</GenerateTargetFrameworkAttribute>";

    private static string Limits(string ns, int max) => $"namespace {ns} {{ public static class Limits {{ public const int Max = {max}; }} }}";

    private static void Write(Fixture fixture, string file, string text)
    {
        var path = Path.Combine(fixture.Directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void AddTargets(Fixture fixture, string targets)
        => File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", targets + "</Project>", StringComparison.Ordinal));

    /// <summary>A DLL with its PDB is kept, then the files change, and the DLL is handed over.</summary>
    [TestMethod]
    [DataRow("Near.cs", "", "it was compiled from 4 source files, the rules were read from 5, for example 'Near.cs', which its PDB does not list", DisplayName = "a new file")]
    [DataRow("Near.cs", "[assembly: System.Reflection.AssemblyTrademark(\"T\")]", "it was compiled from another state of 'Near.cs' than the one the rules were read from", DisplayName = "a file of attributes gets a type")]
    [DataRow("Rules/Limits.cs", "", "it was compiled from another state of 'Limits.cs' than the one the rules were read from", DisplayName = "changed, and a file of attributes has the same name")]
    public async Task DllThatIsHandedOverIsRefusedIfAnotherFileWasCompiled(string file, string before, string difference)
    {
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 100));
        if (file != "Near.cs")
        {
            Write(fixture, "Properties/Limits.cs", "[assembly: System.Reflection.AssemblyTrademark(\"T\")]");
        }

        if (before.Length > 0)
        {
            Write(fixture, file, before);
        }

        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var dll = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        Write(fixture, file, Limits(file == "Near.cs" ? "Shop" : "Rules", 1000));

        var outDir = fixture.NewOut();
        var older = await fixture.RunAsync("verify", outDir, "--assembly", "Shop=" + dll);

        Assert.AreEqual(ExitCodes.TechnicalError, older.ExitCode, older.ToString());
        StringAssert.Contains(older.All, $"{Codes.SourceMismatch}: The DLL '{dll}' {Changed}{difference}.");
        Assert.IsFalse(E2E.ReadResult(outDir).Released);
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode, "Neighbouring case, the DLL of the new files.");
    }

    /// <summary>The SDK writes version and commit into a file of attributes. Nothing else is different, so the DLL of the other commit is proven.</summary>
    [TestMethod]
    public async Task DllOfAnotherCommitIsProven()
    {
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1000));
        var project = File.ReadAllText(fixture.ProjectPath);
        string With(string version, string commit) => project.Replace("</PropertyGroup>",
            $"<Version>{version}</Version><SourceRevisionId>{commit}</SourceRevisionId><Description>The \"{commit}\"</Description></PropertyGroup>", StringComparison.Ordinal);
        File.WriteAllText(fixture.ProjectPath, With("1.0.0", "0123abc"));
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var dll = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        File.WriteAllText(fixture.ProjectPath, With("2.1.0", "4567def"));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Shop=" + dll);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(File.ReadAllText(Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "Shop.AssemblyInfo.cs")), "2.1.0+4567def", "The file is that of the other commit.");
    }

    /// <summary>The SDK writes a text of more than 81 characters in several lines, one of 256 to 1500 as a verbatim string, an apostrophe with a backslash, and a short version as the project names it.</summary>
    [TestMethod]
    public async Task DllOfAnotherCommitIsProvenWhateverFormTheSdkGivesTheTexts()
    {
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1000));
        var project = File.ReadAllText(fixture.ProjectPath);
        string With(string version, char commit) => project.Replace("</PropertyGroup>",
            $"<AssemblyVersion>{version}</AssemblyVersion><InformationalVersion>{version}.0-feature-orders.12+Branch.feature-orders.Sha.{new string(commit, 40)}</InformationalVersion>"
            + $"<Product>The team's {commit}</Product><Description>{new string(commit, 200)} \"the team's\" {new string('x', 100)}</Description></PropertyGroup>", StringComparison.Ordinal);
        File.WriteAllText(fixture.ProjectPath, With("1.2", 'a'));
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var dll = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        File.WriteAllText(fixture.ProjectPath, With("1.3", 'b'));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Shop=" + dll);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var written = File.ReadAllText(Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "Shop.AssemblyInfo.cs"));
        foreach (var form in new[] { "AssemblyVersionAttribute(\"1.3\")", "The team\\'s b\"", "AssemblyInformationalVersionAttribute((\"1.3.0-feature", "AssemblyDescriptionAttribute(@\"bbb" })
        {
            StringAssert.Contains(written, form, "The forms this test is about.");
        }

        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1001));
        var changed = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Shop=" + dll);
        Assert.AreEqual(ExitCodes.TechnicalError, changed.ExitCode, "Neighbouring case, a source is another one as well. " + changed);
        StringAssert.Contains(changed.All, $"{Changed}it was compiled from another state of 'Limits.cs'");
    }

    /// <summary>A target puts another file in front of the compiler and the first one back. The tool builds the project itself here, and looks at that DLL as at any other.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task FileThatATargetPutsBackAfterTheCompilerIsFound(bool swapped)
    {
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1000));
        Write(fixture, "compiled.txt", Limits("Rules", 100));
        Write(fixture, "read.txt", Limits("Rules", 1000));
        if (swapped)
        {
            AddTargets(fixture, """
                <Target Name="Before" BeforeTargets="CoreCompile"><Copy SourceFiles="compiled.txt" DestinationFiles="Rules/Limits.cs" /></Target>
                <Target Name="After" AfterTargets="CoreCompile"><Copy SourceFiles="read.txt" DestinationFiles="Rules/Limits.cs" /></Target>
                """);
        }

        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(swapped ? ExitCodes.TechnicalError : 0, run.ExitCode, run.ToString());
        Assert.AreEqual(swapped, run.All.Contains($"{Codes.SourceMismatch}: The DLL '{fixture.AssemblyPath}' {Changed}it was compiled from another state of 'Limits.cs'", StringComparison.Ordinal), run.ToString());
        Assert.AreEqual(!swapped, E2E.ReadResult(outDir).Released);
    }

    /// <summary>
    /// A Compile item that is added before the compiler is part of the rule. One that is added afterwards is not: the files are those of the command line of the compiler, so the rule
    /// is the one the DLL was compiled with, and it is refuted.
    /// </summary>
    [TestMethod]
    [DataRow("BeforeTargets", true)]
    [DataRow("AfterTargets", false)]
    public async Task OnlyAFileTheCompilerGotIsPartOfTheRule(string when, bool compiled)
    {
        var fixture = BuildTests.Create(Orders);
        BuildTests.AddProperties(fixture, "", "<Compile Include=\"Limits.cs\" />");
        Write(fixture, "Limits.cs", Limits("Rules", 100));
        Write(fixture, "Near.cs", Limits("Shop", 1000));
        AddTargets(fixture, $"""<Target Name="Add" {when}="CoreCompile"><ItemGroup><Compile Include="Near.cs" /></ItemGroup></Target>""");

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(compiled, build.ExitCode == 0, build.StandardOutput);
        Assert.AreEqual(!compiled, build.StandardOutput.Contains("error SEL2001", StringComparison.Ordinal), build.StandardOutput);
        Assert.IsFalse(build.StandardOutput.Contains(Codes.SourceMismatch, StringComparison.Ordinal), build.StandardOutput);
    }

    /// <summary>
    /// A tool that rewrites the DLL after the compiler writes the PDB again, and Fody leaves out the files without code. What the compiler read of such a file is then not known.
    /// The target stands for such a tool: it replaces the PDB by the same one without the last file, which the first build shows.
    /// </summary>
    [TestMethod]
    public async Task PdbFromWhichAToolDropsAFileIsRefused()
    {
        var fixture = BuildTests.Create(Orders);
        BuildTests.AddProperties(fixture, NoAttributes, "<Compile Include=\"Info.cs;Limits.cs\" />");
        Write(fixture, "Info.cs", "[assembly: System.Runtime.Versioning.TargetFramework(\".NETCoreApp,Version=v11.0\")]");
        Write(fixture, "Limits.cs", Limits("Rules", 1000));
        var plain = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, plain.ExitCode, plain.StandardOutput);
        File.WriteAllBytes(Path.Combine(fixture.Directory, "woven.pdb"), WithoutLastDocument(File.ReadAllBytes(Path.ChangeExtension(fixture.AssemblyPath, ".pdb"))));
        AddTargets(fixture, """<Target Name="Weave" AfterTargets="CoreCompile"><Copy SourceFiles="woven.pdb" DestinationFiles="@(_DebugSymbolsIntermediatePath)" /></Target>""");

        var woven = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, woven.ExitCode, woven.StandardOutput);
        StringAssert.Contains(woven.StandardOutput, $"error {Codes.SourceMismatch}: The DLL '{fixture.AssemblyPath}' {Changed}its PDB does not list 'Limits.cs', so what was compiled from this file is not known.");
    }

    /// <summary>The table of the documents is the first one in a PDB (ECMA-335 II.24.2.6). The tables behind it move up by one row, and the rest stays where it is.</summary>
    private static byte[] WithoutLastDocument(byte[] pdb)
    {
        using var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(pdb, writable: false));
        var md = provider.GetMetadataReader();
        var tables = Enum.GetValues<TableIndex>().Where(t => md.GetTableRowCount(t) > 0).ToList();
        var start = md.GetTableMetadataOffset(TableIndex.Document);
        var size = md.GetTableRowSize(TableIndex.Document);
        var last = start + (md.Documents.Count - 1) * size;
        var end = tables.Max(t => md.GetTableMetadataOffset(t) + md.GetTableRowCount(t) * md.GetTableRowSize(t));
        byte[] changed = [.. pdb.AsSpan(0, last), .. pdb.AsSpan((last + size)..end), .. new byte[size], .. pdb.AsSpan(end)];
        BitConverter.GetBytes(md.Documents.Count - 1).CopyTo(changed, start - tables.Count * sizeof(int));
        return changed;
    }
}
