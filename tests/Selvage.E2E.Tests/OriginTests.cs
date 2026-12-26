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

    /// <summary>
    /// The SDK writes the address of the repository into the same kind of attribute as the project does in a file of its own (issue 317). The DLL has the attributes in the order of the
    /// command line, where the file of the SDK comes last, and by its path it is before the first of the two places. An attribute that is the same in both files stands there once.
    /// </summary>
    [TestMethod]
    [DataRow("zz/Info.cs", "")]
    [DataRow("Properties/Info.cs", "[assembly: AssemblyMetadata(\"RepositoryUrl\", \"https://example.com/shop\")]\n")]
    public async Task DllOfAnotherCommitIsReleasedIfAnAttributeStandsInTwoFiles(string file, string same)
    {
        string Info(string value) => $"using System.Reflection;\n[assembly: AssemblyMetadata(\"Serviceable\", \"{value}\")]\n{same}";
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1000));
        Write(fixture, file, Info("True"));
        var project = File.ReadAllText(fixture.ProjectPath);
        string With(string commit) => project.Replace("</PropertyGroup>",
            $"<PublishRepositoryUrl>true</PublishRepositoryUrl><RepositoryUrl>https://example.com/shop</RepositoryUrl><SourceRevisionId>{commit}</SourceRevisionId></PropertyGroup>", StringComparison.Ordinal);
        File.WriteAllText(fixture.ProjectPath, With("0123abc"));
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var dll = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        File.WriteAllText(fixture.ProjectPath, With("4567def"));

        var check = await fixture.RunAsync("check", outDir);

        Assert.AreEqual(0, check.ExitCode, check.ToString());
        var written = File.ReadAllText(Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "Shop.AssemblyInfo.cs"));
        StringAssert.Contains(written, "4567def", "The file is that of the other commit.");
        StringAssert.Contains(written, "AssemblyMetadataAttribute(\"RepositoryUrl\"", "The attribute stands in both files.");
        var verify = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Shop=" + dll);
        Assert.AreEqual(0, verify.ExitCode, verify.ToString());

        Write(fixture, file, Info("False"));
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1001));
        var changed = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Shop=" + dll);
        Assert.AreEqual(ExitCodes.TechnicalError, changed.ExitCode, "Neighbouring case, a source is another one as well. " + changed);
        StringAssert.Contains(changed.All, $"{Codes.SourceMismatch}: The DLL '{dll}' {Changed}it was compiled from another state of 'Limits.cs'");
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

    private const string Wide = "<DefineConstants>$(DefineConstants);WIDE</DefineConstants>";

    /// <summary>
    /// Two projects, and the second one refers to the first. The build of the second compiles the first one again, without the target framework on its command line, so there it does not have
    /// <paramref name="properties"/>. With <see cref="Wide"/> this second DLL breaks the rule and the first one keeps it.
    /// </summary>
    private static (Fixture First, Fixture Second) TwoProjects(string properties)
    {
        var first = Fixture.Create("Shop", Orders);
        Write(first, "Rules/Limits.cs", properties == Wide ? $"#if WIDE\n{Limits("Rules", 1000)}\n#else\n{Limits("Rules", 100)}\n#endif\n" : Limits("Rules", 1000));
        Write(first, "Directory.Build.props", $"<Project><PropertyGroup Condition=\"'$(TargetFramework)' == 'net11.0'\">{properties}</PropertyGroup></Project>");
        var second = Fixture.Create("Till", Sources.Ledger(ns: "Till"));
        BuildTests.AddProperties(second, "", $"<ProjectReference Include=\"{first.ProjectPath}\" />");
        return (first, second);
    }

    private static string NotCompared(string dll) => $"{Codes.SubjectMismatch}: The DLL '{dll}' is not the one that was compared with the sources of its project";

    /// <summary>The DLL that is there at the end was never compared with the sources (issue 316). In the second case there is none when the project is read, and the later build puts one there.</summary>
    [TestMethod]
    [DataRow("verify", Wide, true)]
    [DataRow("verify", "<CopyBuildOutputToOutputDirectory>false</CopyBuildOutputToOutputDirectory>", true)]
    [DataRow("verify", "", false)]
    [DataRow("accept", Wide, true)]
    [DataRow("accept", "", false)]
    public async Task DllThatTheBuildOfALaterProjectWritesAgainIsRefused(string command, string properties, bool replaced)
    {
        var (first, second) = TwoProjects(properties);

        var outDir = first.NewOut();
        var run = await first.RunAsync(command, outDir, "--project", second.ProjectPath);

        Assert.AreEqual(replaced ? ExitCodes.TechnicalError : 0, run.ExitCode, run.ToString());
        foreach (var result in (command == "accept" ? new[] { "run-1", "run-2" } : [""]).Select(d => Path.Combine(outDir, d)))
        {
            Assert.AreEqual(!replaced, E2E.ReadResult(result).Released, run.ToString());
            Assert.AreEqual(replaced ? 1 : 0, E2E.ReadResult(result).Problems.Count(p => p.StartsWith(NotCompared(first.AssemblyPath), StringComparison.Ordinal)), run.ToString());
            Assert.AreEqual(!replaced, File.Exists(Path.Combine(E2E.ProfileDirectory(result), "verified.txt")), "The receipt permits a delivery.");
        }

        Assert.AreEqual(replaced, run.All.Contains("Give the project the same options in every build.", StringComparison.Ordinal), "What helps. " + run);
        Assert.IsFalse(run.All.Contains(second.AssemblyPath, StringComparison.Ordinal), "Nobody wrote the other DLL again. " + run);
    }

    /// <summary>
    /// The DLL of the second project is handed over, so only the first one is built, and that writes the library the DLL was compiled against again with another constant (issues 316 and 329). The clause
    /// was then read with the new value, and a rule that the DLL breaks was released. A later run of the second project alone reads the same library.
    /// </summary>
    [TestMethod]
    [DataRow("verify", Wide, true)]
    [DataRow("accept", Wide, true)]
    [DataRow("verify", "", false)]
    public async Task DllIsRefusedIfARunWritesALibraryAgainThatItWasCompiledAgainst(string command, string properties, bool replaced)
    {
        var (first, second) = TwoProjects(properties);
        second.WriteSource(Orders.Replace("namespace Shop", "namespace Till", StringComparison.Ordinal));
        var build = await BuildTests.BuildAsync(second, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var dll = second.WithImage(File.ReadAllBytes(second.AssemblyPath));
        var refusal = $"{Codes.SourceMismatch}: The DLL '{dll}' {Changed}it was compiled with another version of the reference 'Shop.dll' than the one the rules were read with.";
        var before = second.NewOut();
        Assert.AreEqual(replaced ? ExitCodes.Refuted : 0, (await second.RunAsync("verify", before, "--assembly", "Till=" + dll)).ExitCode, "With the library of its build the rule is refuted.");

        var both = await first.RunAsync(command, first.NewOut(), "--project", second.ProjectPath, "--assembly", "Till=" + dll);
        var alone = await second.RunAsync("verify", second.NewOut(), "--assembly", "Till=" + dll);
        var check = await second.RunAsync("check", before, "--assembly", "Till=" + dll);

        foreach (var run in new[] { both, alone, check })
        {
            Assert.AreEqual(replaced ? ExitCodes.TechnicalError : 0, run.ExitCode, run.ToString());
            Assert.AreEqual(replaced, run.All.Contains(refusal, StringComparison.Ordinal), run.ToString());
        }
    }

    /// <summary>The same in a Release build that verifies further projects.</summary>
    [TestMethod]
    [DataRow(Wide, true)]
    [DataRow("", false)]
    public async Task BuildRefusesAFurtherProjectThatALaterOneCompiledAgain(string properties, bool replaced)
    {
        var (first, second) = TwoProjects(properties);
        var main = BuildTests.Create(Sources.Ledger());
        BuildTests.AddProperties(main, "", $"<SelvageProject Include=\"{first.ProjectPath};{second.ProjectPath}\" />");

        var build = await BuildTests.BuildAsync(main, "-c", "Release");

        Assert.AreEqual(!replaced, build.ExitCode == 0, build.StandardOutput);
        Assert.AreEqual(replaced, build.StandardOutput.Contains("error " + NotCompared(first.AssemblyPath), StringComparison.Ordinal), build.StandardOutput);
        Assert.AreEqual(!replaced, E2E.ReadResult(BuildTests.OutDir(main)).Released);
    }

    /// <summary>Another process writes DLL and PDB while the rules are proven. The proof is about the new DLL, but its sources are not those the rule was read from. The same bytes once more are no change.</summary>
    [TestMethod]
    [DataRow(100, false)]
    [DataRow(1000, true)]
    public async Task DllThatIsReplacedDuringTheRunIsRefused(int max, bool released)
    {
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", max));
        await fixture.RunAsync("verify", fixture.NewOut());
        var other = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1000));
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var dll = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        var replaced = false;
        var output = new TriggerWriter("[", () =>
        {
            File.Copy(other, dll, overwrite: true);
            File.Copy(Path.ChangeExtension(other, ".pdb"), Path.ChangeExtension(dll, ".pdb"), overwrite: true);
            replaced = true;
        });

        var outDir = fixture.NewOut();
        var run = await Cli.RunAsync(null, output, fixture.Args("verify", outDir, "--assembly", "Shop=" + dll));

        Assert.IsTrue(replaced, "The first rule is named after everything was read. " + run);
        Assert.AreEqual(released ? 0 : ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(released, E2E.ReadResult(outDir).Released);
        Assert.AreEqual(!released, run.All.Contains(NotCompared(dll), StringComparison.Ordinal), run.ToString());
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

    /// <summary>
    /// A DLL that another compiler made is refused, however the tool was started (issue 318). Through <c>dotnet selvage.dll</c> it knows the installation of .NET from the host. Its own
    /// executable has no such host, and without the variable <c>DOTNET_ROOT</c> the version of the compiler was not compared. An empty variable stands for the executable here.
    /// </summary>
    [TestMethod]
    [DataRow("dotnet")]
    [DataRow("")]
    public async Task DllOfAnotherCompilerIsRefusedHoweverTheToolIsStarted(string host)
    {
        var fixture = Fixture.Create("Shop", Orders);
        Write(fixture, "Rules/Limits.cs", Limits("Rules", 1000));
        var directory = Environment.GetEnvironmentVariable("PATH")!.Split(Path.PathSeparator).First(d => File.Exists(Path.Combine(d, Host)));
        var environment = new Dictionary<string, string?> { ["DOTNET_HOST_PATH"] = host.Length == 0 ? "" : Path.Combine(directory, Host), ["DOTNET_ROOT"] = null };
        Task<CliResult> Run(string command, string outDir, params string[] extra) => Cli.RunAsync(environment, fixture.Args(command, outDir, extra));
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await Run("verify", outDir)).ExitCode);
        var own = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        var other = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        var (built, read) = NameAnotherCompiler(Path.ChangeExtension(other, ".pdb"));

        foreach (var command in new[] { "check", "verify" })
        {
            var same = await Run(command, outDir, "--assembly", "Shop=" + own);
            var refused = await Run(command, fixture.NewOut(), "--assembly", "Shop=" + other);

            Assert.AreEqual(0, same.ExitCode, "Neighbouring case, the same DLL with its own PDB. " + same);
            Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
            StringAssert.Contains(refused.All, $"{Codes.SourceMismatch}: The DLL '{other}' {Changed}it was compiled with the compiler version '{built}', the project was read with '{read}'.");
        }
    }

    private static string Host => OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";

    /// <summary>Changes the first digit of the version of the compiler, which stands in the PDB behind its name. The identifier of the PDB stays, so it still belongs to the DLL.</summary>
    private static (string Other, string Own) NameAnotherCompiler(string pdb)
    {
        var bytes = File.ReadAllBytes(pdb);
        var name = "compiler-version\0"u8;
        var start = bytes.AsSpan().IndexOf(name) + name.Length;
        string Version() => System.Text.Encoding.UTF8.GetString(bytes.AsSpan(start, bytes.AsSpan(start).IndexOf((byte)0)));
        var own = Version();
        bytes[start] = (byte)(bytes[start] == '9' ? '8' : '9');
        File.WriteAllBytes(pdb, bytes);
        return (Version(), own);
    }

    /// <summary>The inputs of a build name the compiler of its SDK. If that SDK is gone, nothing can be proven with them. A check proves nothing and leaves the comparison out (assumption A12).</summary>
    [TestMethod]
    public async Task WithoutTheCompilerOfTheSdkNothingIsProven()
    {
        var fixture = BuildTests.Create(Orders);
        BuildTests.AddProperties(fixture, "", "<Compile Include=\"Limits.cs\" />");
        Write(fixture, "Limits.cs", Limits("Rules", 1000));
        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, "Neighbouring case, the compiler is there. " + build.StandardOutput);
        var file = Path.Combine(BuildTests.OutDir(fixture), "Delivery.compilation.txt");
        var lines = File.ReadAllLines(file);
        var compiler = lines.Single(l => l.StartsWith("compilerPath=", StringComparison.Ordinal))["compilerPath=".Length..];
        Assert.IsTrue(File.Exists(compiler), compiler);
        File.WriteAllLines(file, lines.Select(l => l.Replace("compilerPath=" + compiler, "compilerPath=" + compiler + ".gone", StringComparison.Ordinal)));

        foreach (var command in new[] { "verify", "accept" })
        {
            var refused = await fixture.RunAsync(command, fixture.NewOut(), "--compilation", file);
            Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
            StringAssert.Contains(refused.All, $"{Codes.SourceMismatch}: The DLL '{fixture.AssemblyPath}' {Changed}the version of the compiler of its .NET SDK cannot be read from '{compiler}.gone', "
                + "so nothing says whether the DLL was compiled with it. Build the project again.");
        }

        var check = await fixture.RunAsync("check", BuildTests.OutDir(fixture), "--compilation", file);
        Assert.AreEqual(0, check.ExitCode, check.ToString());
    }

    private const string Value = """
        using Selvage;

        namespace Shop
        {
            public static class Orders
            {
                [Verify]
                public static long Value(int amount)
                {
                    Spec.Ensures((long r) => r == K.E);
                    return 0L;
                }
            }
        }
        """;

    private static string Constant(int value) => $"public static class K {{ public const long E = {value}; }}";

    /// <summary>
    /// The project takes its library from a directory that depends on a property. The constant in the clause is 0 in the first one and 1 in the second, so the DLL built with the second breaks
    /// the rule (issue 329). For an alias both directories have the same two libraries, and the property says which of them the clause names. The third directory has the files of the first.
    /// </summary>
    [TestMethod]
    [DataRow("version", "it was compiled with another version of the reference 'K.dll' than the one the rules were read with")]
    [DataRow("module", "it was compiled with another version of the reference 'K.netmodule' than the one the rules were read with")]
    [DataRow("alias", "it was compiled with other Aliases or another EmbedInteropTypes for the reference 'One.dll' than the rules were read with")]
    public async Task DllCompiledWithAnotherLibraryIsRefused(string kind, string difference)
    {
        var libraries = E2E.NewDirectory("libraries");
        foreach (var (directory, value) in new[] { ("first", 0), ("second", 1) })
        {
            CompilerOptionTests.Library(Path.Combine(libraries, directory), "K", Constant(value));
            CompilerOptionTests.Library(Path.Combine(libraries, directory), "K", Constant(value), kind: OutputKind.NetModule);
            CompilerOptionTests.Library(Path.Combine(libraries, directory), "One", Constant(0));
            CompilerOptionTests.Library(Path.Combine(libraries, directory), "Two", Constant(1));
        }

        // The compiler makes other bytes each time, so equal libraries are copies.
        E2E.CopyTree(Path.Combine(libraries, "first"), Path.Combine(libraries, "copy"), _ => true);
        File.Copy(Path.Combine(libraries, "first", "One.dll"), Path.Combine(libraries, "second", "One.dll"), overwrite: true);
        File.Copy(Path.Combine(libraries, "first", "Two.dll"), Path.Combine(libraries, "second", "Two.dll"), overwrite: true);

        string At(string file) => Path.Combine(libraries, "$(Flavor)", file);
        var fixture = Fixture.Create("Shop", Value);
        BuildTests.AddProperties(fixture, "<Flavor Condition=\"'$(Flavor)' == ''\">first</Flavor><Other>One</Other><Other Condition=\"'$(Flavor)' != 'second'\">Two</Other>", kind switch
        {
            "version" => CompilerOptionTests.Reference(At("K.dll")),
            "module" => $"<AddModules Include=\"{At("K.netmodule")}\" />",
            _ => CompilerOptionTests.Reference(At("One.dll")) + CompilerOptionTests.Reference(At("Two.dll")) + "<Reference Update=\"$(Other)\" Aliases=\"other\" />",
        });
        Task<CliResult> With(string flavor, string command, string outDir, params string[] extra)
            => Cli.RunAsync(new Dictionary<string, string?> { ["Flavor"] = flavor }, fixture.Args(command, outDir, extra));

        var second = await With("second", "verify", fixture.NewOut());
        Assert.AreEqual(ExitCodes.Refuted, second.ExitCode, second.ToString());
        var broken = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        var outDir = fixture.NewOut();
        var first = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, first.ExitCode, first.ToString());
        var right = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        var catalog = Path.Combine(E2E.NewDirectory("catalog"), "catalog.json");
        Assert.AreEqual(0, (await Cli.RunAsync("catalog", "--project", fixture.ProjectPath, "--out", catalog)).ExitCode);

        void Refused(CliResult run)
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.All, $"{Codes.SourceMismatch}: The DLL '{broken}' {Changed}{difference}.");
        }

        foreach (var command in new[] { "verify", "accept", "check" })
        {
            Refused(await fixture.RunAsync(command, command == "check" ? outDir : fixture.NewOut(), "--assembly", "Shop=" + broken));
        }

        foreach (var command in new[] { "verify", "check" })
        {
            Refused(await Cli.RunAsync(command, "--catalog", catalog, "--contracts", fixture.ProjectPath, "--assembly", "Shop=" + broken, "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot,
                "--out", command == "check" ? outDir : fixture.NewOut()));
        }

        foreach (var command in new[] { "verify", "check" })
        {
            var same = await With("copy", command, outDir, "--assembly", "Shop=" + right);
            Assert.AreEqual(0, same.ExitCode, "Neighbouring case, the same libraries at another path. " + same);
        }
    }

    /// <summary>
    /// A library shows its internal constant only to the project signed with one key (issue 329). The build does not sign, so its clause names the public constant of the other library. A run by hand with
    /// <c>SignAssembly</c> reads the internal one, which is nearer. Without the friend the key changes nothing, and a project that only another build signs is accepted.
    /// </summary>
    [TestMethod]
    [DataRow(true, 1)]
    [DataRow(false, 0)]
    public async Task DllCompiledWithoutTheKeyThatOpensALibraryIsRefused(bool friend, int constant)
    {
        var (key, publicKey) = CompilerOptionTests.Key();
        var one = CompilerOptionTests.Library(E2E.NewDirectory("one"), "One",
            (friend ? $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Shop, PublicKey={publicKey}\")] " : "") + "namespace Shop { internal static class K { public const long E = 0; } }", key);
        var two = CompilerOptionTests.Library(E2E.NewDirectory("two"), "Two", Constant(constant));
        var fixture = Fixture.Create("Shop", Value);
        BuildTests.AddProperties(fixture, $"<AssemblyOriginatorKeyFile>{key}</AssemblyOriginatorKeyFile>", CompilerOptionTests.Reference(one) + CompilerOptionTests.Reference(two));
        var outDir = fixture.NewOut();
        var build = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(friend ? ExitCodes.Refuted : 0, build.ExitCode, build.ToString());
        var dll = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));

        foreach (var command in new[] { "verify", "accept", "check" })
        {
            var signed = await Cli.RunAsync(new Dictionary<string, string?> { ["SignAssembly"] = "true" }, fixture.Args(command, command == "check" ? outDir : fixture.NewOut(), "--assembly", "Shop=" + dll));

            Assert.AreEqual(friend ? ExitCodes.TechnicalError : 0, signed.ExitCode, $"{command}: {signed}");
            Assert.AreEqual(friend, signed.All.Contains($"{Codes.SourceMismatch}: The DLL '{dll}' {Changed}its name and key are 'Shop, PublicKeyToken=null', the project was read as 'Shop, PublicKeyToken=", StringComparison.Ordinal),
                signed.ToString());
        }
    }

    /// <summary>
    /// A project reference is compiled again after the DLL. Its reference assembly stays the same, also without <c>Deterministic</c>. Without a reference assembly every compilation
    /// makes another library, and nothing shows that the two mean the same.
    /// </summary>
    [TestMethod]
    [DataRow("", true)]
    [DataRow("<ProduceReferenceAssembly>false</ProduceReferenceAssembly>", false)]
    public async Task ProjectReferenceMayBeCompiledAgain(string properties, bool accepted)
    {
        var library = Fixture.Create("K", Constant(0));
        BuildTests.AddProperties(library, "<Deterministic>false</Deterministic>" + properties);
        var fixture = Fixture.Create("Shop", Value);
        BuildTests.AddProperties(fixture, "", $"<ProjectReference Include=\"{library.ProjectPath}\" />");
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var before = Hashing.Sha256File(library.AssemblyPath);

        var build = await BuildTests.BuildAsync(library, "-c", "Release", "--no-incremental");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreNotEqual(before, Hashing.Sha256File(library.AssemblyPath), "The library was compiled again.");

        foreach (var command in new[] { "verify", "check" })
        {
            var run = await fixture.RunAsync(command, outDir, "--assembly", "Shop=" + fixture.AssemblyPath);
            Assert.AreEqual(accepted ? 0 : ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            Assert.AreEqual(!accepted, run.All.Contains($"{Codes.SourceMismatch}: The DLL '{fixture.AssemblyPath}' {Changed}it was compiled with another version of the reference 'K.dll' than the one the rules were read with.",
                StringComparison.Ordinal), run.ToString());
        }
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
