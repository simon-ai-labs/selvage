using System.Text.RegularExpressions;

namespace Selvage.E2E.Tests;

/// <summary>
/// The compiler does not run in a verified build in which nothing changed (issue 186). The rules are then read with the command line of the earlier
/// compilation, so the PDB cannot show an option that changed since: each of these tests looks at the result of the rules and not only at whether the compiler ran.
/// </summary>
[TestClass]
public sealed class CompilerSkipTests
{
    private const string Switched = """
        using Selvage;

        public static partial class Delivery
        {
            [Verify]
            public static int Next(int a)
            {
                Spec.Ensures((int r) => r == a + 1);
                return RETURN;
            }
        }
        """;

    /// <summary>In checked arithmetic the clause has no value for the greatest number, so the rule holds only without it.</summary>
    private static readonly string Wrapping = Switched.Replace("RETURN", "unchecked(a + 1)", StringComparison.Ordinal);

    private const string Limited = """
        using Selvage;

        public static class Delivery
        {
            [Verify]
            public static int Clamp(int a)
            {
                Spec.Ensures((int r) => r <= Limits.Max);
                return a > 100 ? 100 : a;
            }
        }
        """;

    private static string Limits(int max) => $"public static class Limits {{ public const int Max = {max}; }}";

    private static string Generated(Fixture fixture) => Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "selvage-generated");

    private static List<string> GeneratedFiles(Fixture fixture)
        => [.. Directory.EnumerateFiles(Generated(fixture), "*", SearchOption.AllDirectories).Select(f => $"{Path.GetFileName(f)} {Hashing.Sha256File(f)}").Order(StringComparer.Ordinal)];

    private static void AddFiles(Fixture fixture, params (string Name, string Text)[] files)
    {
        foreach (var (name, text) in files)
        {
            var file = Path.Combine(fixture.Directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
    }

    private static void ReplaceInProject(Fixture fixture, string old, string by)
    {
        var project = File.ReadAllText(fixture.ProjectPath);
        StringAssert.Contains(project, old);
        File.WriteAllText(fixture.ProjectPath, project.Replace(old, by, StringComparison.Ordinal));
    }

    /// <summary>Other content under a time before every build. MSBuild alone takes the file for unchanged.</summary>
    private static void WriteOlder(string file, byte[] content)
    {
        File.WriteAllBytes(file, content);
        File.SetLastWriteTimeUtc(file, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    /// <summary>Builds, and says whether the compiler ran and what became of the rules. The log of the build is the measure.</summary>
    private static async Task AssertBuildAsync(Fixture fixture, bool compiles, bool proven, string because, params string[] options)
    {
        var build = await BuildTests.BuildAsync(fixture, ["-c", "Release", "-v:d", .. options]);

        // The whole log has thousands of lines.
        because += "\n" + string.Join('\n', build.StandardOutput.Split('\n').Where(l => l.Contains("error ", StringComparison.Ordinal) || l.Contains("\"CoreCompile\"", StringComparison.Ordinal)));
        Assert.AreEqual(compiles, build.StandardOutput.Contains("Task \"Csc\"", StringComparison.Ordinal), because);
        Assert.AreEqual(proven, build.ExitCode == 0, because);
        Assert.AreEqual(proven, !build.StandardOutput.Contains("error SEL2001", StringComparison.Ordinal), because);
        var results = E2E.ReadResult(BuildTests.OutDir(fixture)).Results;
        Assert.AreEqual(proven, results.All(r => r.Status == ResultStatus.Proven), because);
        Assert.IsTrue(results.All(r => r.Subject!.AssemblySha256 == Hashing.Sha256File(fixture.AssemblyPath)), because);
    }

    [TestMethod]
    [DataRow("Selvage.Sdk", true)]
    [DataRow("Selvage.Sdk", false)]
    [DataRow("Selvage.Build", true)]
    public async Task SecondBuildVerifiesWithoutTheCompiler(string package, bool proven)
    {
        var fixture = package == "Selvage.Sdk" ? BuildTests.Create(BuildTests.First) : BuildTests.CreateWithPackage(BuildTests.First);
        if (package == "Selvage.Build")
        {
            // NuGet writes the import into this file, which the SDK reads in the middle of its own targets.
            var import = Regex.Match(File.ReadAllText(fixture.ProjectPath), "<Import Project=\"[^\"]*Selvage.Build.targets\" />").Value;
            ReplaceInProject(fixture, import, "");
            AddFiles(fixture, (Path.Combine("obj", "Delivery.csproj.selvage.g.targets"), $"<Project>{import}</Project>"));
        }

        BuildTests.SetGenerator(fixture, proven ? "!b" : "b");
        var receipt = Path.Combine(E2E.ProfileDirectory(BuildTests.OutDir(fixture)), "verified.txt");

        await AssertBuildAsync(fixture, compiles: true, proven, "first");
        var (dll, files, first) = (Hashing.Sha256File(fixture.AssemblyPath), GeneratedFiles(fixture), E2E.ReadResult(BuildTests.OutDir(fixture)));
        var run = proven ? File.ReadAllText(receipt) : null;
        await AssertBuildAsync(fixture, compiles: false, proven, "second");
        await AssertBuildAsync(fixture, compiles: false, proven, "third");

        var last = E2E.ReadResult(BuildTests.OutDir(fixture));
        Assert.AreEqual(dll, Hashing.Sha256File(fixture.AssemblyPath));
        CollectionAssert.AreEqual(files, GeneratedFiles(fixture));
        CollectionAssert.AreEquivalent(new[] { "Same", "Flip" }, last.Results.Select(r => r.Title).ToList());
        CollectionAssert.AreEqual(first.Results.Select(r => (r.Rule, r.Status, r.ContractSha256)).ToList(), last.Results.Select(r => (r.Rule, r.Status, r.ContractSha256)).ToList());
        Assert.AreNotEqual(first.Run, last.Run);
        Assert.AreEqual(proven, File.Exists(receipt));
        if (proven)
        {
            Assert.AreNotEqual(run, File.ReadAllText(receipt), "Every build has a receipt of its own.");
        }
    }

    /// <summary>MSBuild alone would keep the DLL. The PDB fits the command line of that DLL, so it shows nothing either.</summary>
    [TestMethod]
    [DataRow("-p:CheckForOverflowUnderflow=true", false)]
    [DataRow("-p:DefineConstants=STRICT", false)]
    [DataRow("-p:Features=strict", true)]
    [DataRow("-p:PlatformTarget=x64", true)]
    [DataRow("-p:Nullable=disable", true)]
    [DataRow("-p:WarningLevel=3", true)]
    public async Task ChangedOptionCompiles(string option, bool proven)
    {
        var fixture = BuildTests.Create(Wrapping.Replace("        return ", "#if STRICT\n        a = 0;\n#endif\n        return ", StringComparison.Ordinal));
        AddFiles(fixture, ("Strict.cs", ""));

        await AssertBuildAsync(fixture, compiles: true, proven: true, "without the option");
        var plain = Hashing.Sha256File(fixture.AssemblyPath);
        await AssertBuildAsync(fixture, compiles: true, proven, "with it", option);
        await AssertBuildAsync(fixture, compiles: false, proven, "with it again", option);
        await AssertBuildAsync(fixture, compiles: true, proven: true, "without it again");

        Assert.AreEqual(plain, Hashing.Sha256File(fixture.AssemblyPath));
    }

    [TestMethod]
    public async Task ChangedGeneratedFilesAreRestored()
    {
        var fixture = BuildTests.Create(BuildTests.First);
        BuildTests.SetGenerator(fixture, "b");
        await AssertBuildAsync(fixture, compiles: true, proven: false, "first");
        var files = GeneratedFiles(fixture);
        var file = Directory.EnumerateFiles(Generated(fixture), "Second.g.cs", SearchOption.AllDirectories).Single();

        WriteOlder(file, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(File.ReadAllText(file).Replace("return b;", "return !b;", StringComparison.Ordinal))).ToArray());
        await AssertBuildAsync(fixture, compiles: true, proven: false, "the correct body is only in the file");
        CollectionAssert.AreEqual(files, GeneratedFiles(fixture));

        AddFiles(fixture, (Path.Combine("obj", "Release", "net11.0", "selvage-generated", "More.cs"), "public static class More { }"));
        await AssertBuildAsync(fixture, compiles: true, proven: false, "one file more");
        CollectionAssert.AreEqual(files, GeneratedFiles(fixture));

        Directory.Delete(Generated(fixture), recursive: true);
        await AssertBuildAsync(fixture, compiles: true, proven: false, "no directory");
        CollectionAssert.AreEqual(files, GeneratedFiles(fixture));
        await AssertBuildAsync(fixture, compiles: false, proven: false, "nothing changed");
    }

    [TestMethod]
    public async Task FilesOfARemovedGeneratorAreGone()
    {
        var other = BuildTests.Generator("Third.g.cs", "\"public static class Third { }\"", "Other");
        var fixture = BuildTests.Create(BuildTests.First);
        BuildTests.SetGenerator(fixture, "!b");
        ReplaceInProject(fixture, "<ItemGroup Label=\"generator\">", $"<ItemGroup><Analyzer Include=\"{other}\" Condition=\"'$(Third)' != 'no'\" /></ItemGroup><ItemGroup Label=\"generator\">");
        await AssertBuildAsync(fixture, compiles: true, proven: true, "two generators");
        Assert.HasCount(2, GeneratedFiles(fixture));

        await AssertBuildAsync(fixture, compiles: true, proven: true, "one generator", "-p:Third=no");

        StringAssert.StartsWith(GeneratedFiles(fixture).Single(), "Second.g.cs ");
        Assert.HasCount(2, E2E.ReadResult(BuildTests.OutDir(fixture)).Results);
    }

    /// <summary>Each file gets other content under an older time, which decides whether the rule holds.</summary>
    [TestMethod]
    [DataRow("source")]
    [DataRow("reference")]
    [DataRow("generator")]
    [DataRow("additional file of a generator")]
    [DataRow("signing key")]
    [DataRow("response file")]
    public async Task ChangedFileWithAnOlderTimeCompiles(string kind)
    {
        var directory = E2E.NewDirectory("input");
        Fixture fixture;
        string file;
        Func<bool, byte[]> content;
        switch (kind)
        {
            case "source":
                fixture = BuildTests.Create(Limited);
                BuildTests.AddProperties(fixture, "", "<Compile Include=\"Limits.cs\" />");
                (file, content) = (Path.Combine(fixture.Directory, "Limits.cs"), right => Encoding.UTF8.GetBytes(Limits(right ? 100 : 50)));
                break;
            case "reference":
                var library = (string name, bool right) => CompilerOptionTests.Library(Path.Combine(directory, name), "Rules", Limits(right ? 100 : 50));
                file = library("used", true);
                fixture = CompilerOptionTests.Create(Limited, items: CompilerOptionTests.Reference(file));
                content = right => File.ReadAllBytes(library("new", right));
                break;
            case "generator":
                fixture = BuildTests.Create(BuildTests.First);
                file = Path.Combine(directory, "Rules.dll");
                BuildTests.UseGenerator(fixture, file);
                content = right => File.ReadAllBytes(BuildTests.Generator(right ? "!b" : "b"));
                break;
            case "additional file of a generator":
                fixture = BuildTests.Create(Limited);
                file = Path.Combine(directory, "limit.txt");
                BuildTests.UseGenerator(fixture, BuildTests.GeneratorOf(file, "Limits.g.cs"));
                BuildTests.AddProperties(fixture, "", $"<AdditionalFiles Include=\"{file}\" />");
                content = right => Encoding.UTF8.GetBytes(Limits(right ? 100 : 50));
                break;
            case "signing key":
                // With its friend's key the project sees the inner class Limits, with another one that of the second library.
                var (key, publicKey) = CompilerOptionTests.Key();
                var (stranger, _) = CompilerOptionTests.Key();
                var core = CompilerOptionTests.Library(directory, "Core", $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Delivery, PublicKey={publicKey}\")] "
                    + "namespace Shop; internal static class Limits { public const int Max = 100; }", key);
                var rules = CompilerOptionTests.Library(directory, "Rules", "namespace Rules; public static class Limits { public const int Max = 50; }");
                file = Path.Combine(directory, "used.snk");
                fixture = CompilerOptionTests.Create(Limited.Replace("public static class Delivery", "namespace Shop;\n\npublic static class Delivery", StringComparison.Ordinal).Replace("using Selvage;", "using Rules;\nusing Selvage;", StringComparison.Ordinal),
                    $"<SignAssembly>true</SignAssembly><AssemblyOriginatorKeyFile>{file}</AssemblyOriginatorKeyFile>", CompilerOptionTests.Reference(core) + CompilerOptionTests.Reference(rules));
                content = right => File.ReadAllBytes(right ? key : stranger);
                break;
            default:
                fixture = BuildTests.Create(Wrapping);
                BuildTests.AddProperties(fixture, "<CompilerResponseFile>compiler.rsp</CompilerResponseFile>");
                (file, content) = (Path.Combine(fixture.Directory, "compiler.rsp"), right => Encoding.UTF8.GetBytes(right ? "/checked-\n" : "/checked+\n"));
                break;
        }

        // What a response file names is not looked at, so with one the compiler always runs.
        var always = kind == "response file";
        WriteOlder(file, content(true));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        await AssertBuildAsync(fixture, always, proven: true, "nothing changed");
        WriteOlder(file, content(false));
        await AssertBuildAsync(fixture, compiles: true, proven: false, "other content");
        await AssertBuildAsync(fixture, always, proven: false, "nothing changed again");
    }

    [TestMethod]
    public async Task BuildAfterACompileErrorIsComplete()
    {
        var fixture = BuildTests.Create(BuildTests.First);
        BuildTests.SetGenerator(fixture, "!b");
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        var files = GeneratedFiles(fixture);

        fixture.WriteSource(BuildTests.First + "error");
        var broken = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreNotEqual(0, broken.ExitCode);
        StringAssert.Contains(broken.StandardOutput, "error CS");

        // The source is the one of the DLL again, but the files of the generator are gone or those of the broken compilation.
        WriteOlder(fixture.SourcePath, Encoding.UTF8.GetBytes(BuildTests.First));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "repaired");
        CollectionAssert.AreEqual(files, GeneratedFiles(fixture));
        await AssertBuildAsync(fixture, compiles: false, proven: true, "nothing changed");
    }

    /// <summary>A build that is not verified writes to the same directory and leaves the marker alone. The DLL there is then not the one of the marker.</summary>
    [TestMethod]
    public async Task DllOfABuildWithoutVerificationIsCompiledAgain()
    {
        var fixture = BuildTests.Create(Wrapping);
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        var dll = Hashing.Sha256File(fixture.AssemblyPath);

        fixture.WriteSource(Wrapping.Replace("unchecked(a + 1)", "unchecked(a + 2)", StringComparison.Ordinal));
        var unverified = await BuildTests.BuildAsync(fixture, "-c", "Release", "-p:SelvageVerifyOnBuild=false");
        StringAssert.Contains(unverified.StandardOutput, "error SEL4020");
        Assert.AreNotEqual(dll, Hashing.Sha256File(fixture.AssemblyPath));
        WriteOlder(fixture.SourcePath, Encoding.UTF8.GetBytes(Wrapping));

        await AssertBuildAsync(fixture, compiles: true, proven: true, "the source of the first build");
        Assert.AreEqual(dll, Hashing.Sha256File(fixture.AssemblyPath));
    }

    /// <summary>Copying skips a file of the same size and time, so MSBuild alone would leave the other DLL in place.</summary>
    [TestMethod]
    public async Task DllPutIntoTheOutputDirectoryIsReplaced()
    {
        var fixture = BuildTests.Create(Wrapping);
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        var dll = Hashing.Sha256File(fixture.AssemblyPath);
        var time = File.GetLastWriteTimeUtc(fixture.AssemblyPath);
        var image = File.ReadAllBytes(fixture.AssemblyPath);
        image[^1] ^= 1;
        File.WriteAllBytes(fixture.AssemblyPath, image);
        File.SetLastWriteTimeUtc(fixture.AssemblyPath, time);

        await AssertBuildAsync(fixture, compiles: true, proven: true, "second");

        Assert.AreEqual(dll, Hashing.Sha256File(fixture.AssemblyPath));
    }

    /// <summary>A delivery gives the DLL a new time. A source that was saved before it is then older than the DLL and still another one.</summary>
    [TestMethod]
    public async Task SourceChangedBeforeADeliveryIsCompiled()
    {
        var fixture = BuildTests.Create(Wrapping);
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        fixture.WriteSource(Wrapping.Replace("unchecked(a + 1)", "unchecked(a + 2)", StringComparison.Ordinal));
        var publish = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["publish", fixture.ProjectPath, "-c", "Release", "--no-build", "-o", E2E.NewDirectory("published")], fixture.Directory, TimeSpan.FromMinutes(10)));
        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        Assert.IsGreaterThan(File.GetLastWriteTimeUtc(fixture.SourcePath), File.GetLastWriteTimeUtc(Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "Delivery.dll")));

        await AssertBuildAsync(fixture, compiles: true, proven: false, "the changed source");
    }

    /// <summary>The rules are read with the kept command line, so another one is not taken.</summary>
    [TestMethod]
    public async Task ChangedCommandLineIsNotTaken()
    {
        var fixture = BuildTests.Create(Wrapping);
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        var kept = Generated(fixture) + ".arguments";
        var lines = File.ReadAllText(kept);
        StringAssert.Contains(lines, "/checked-");

        File.WriteAllText(kept, lines.Replace("/checked-", "/checked+", StringComparison.Ordinal));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "second");

        Assert.AreEqual(lines, File.ReadAllText(kept));
    }

    /// <summary>Spaces and characters beyond ASCII come back from the file as they were.</summary>
    [TestMethod]
    public async Task CommandLineIsKeptAsItWas()
    {
        var fixture = BuildTests.Create(Wrapping);
        BuildTests.AddProperties(fixture, "<PathMap>/nowhere=/My Zürich </PathMap>");
        var inputs = Path.Combine(BuildTests.OutDir(fixture), "Delivery.compilation.txt");

        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        var first = File.ReadAllLines(inputs);
        await AssertBuildAsync(fixture, compiles: false, proven: true, "second");

        Assert.HasCount(1, first.Where(l => l.Contains("/My Zürich ", StringComparison.Ordinal)).ToList());
        CollectionAssert.AreEqual(first, File.ReadAllLines(inputs));
    }

    /// <summary>A name that the project writes out reaches the condition of MSBuild with its apostrophe, and one found by a pattern does not.</summary>
    [TestMethod]
    public async Task FileWithAnApostropheInItsNameIsVerified()
    {
        var fixture = BuildTests.Create(Limited);
        BuildTests.AddProperties(fixture, "", "<Compile Include=\"O'Brien.cs\" />");
        var file = Path.Combine(fixture.Directory, "O'Brien.cs");
        WriteOlder(file, Encoding.UTF8.GetBytes(Limits(100)));

        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        await AssertBuildAsync(fixture, compiles: false, proven: true, "nothing changed");
        WriteOlder(file, Encoding.UTF8.GetBytes(Limits(50)));
        await AssertBuildAsync(fixture, compiles: true, proven: false, "other content");
    }

    /// <summary>The apostrophe does not hide the sequence that MSBuild decodes: the file is still refused by its name.</summary>
    [TestMethod]
    public async Task AmbiguousNameWithAnApostropheIsRejected()
    {
        var fixture = BuildTests.Create(Wrapping);
        BuildTests.AddProperties(fixture, "", "<Compile Include=\"O'Br%2541n.cs\" />");
        AddFiles(fixture, ("O'Br%41n.cs", "public static class More { }"));

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"{Codes.CatalogInvalid}: ");
        StringAssert.Contains(build.StandardOutput, "'O'Br%41n.cs'");
    }

    /// <summary>A target behind the last import of the SDK runs after the decision. What it adds is not in the marker, so there is none.</summary>
    [TestMethod]
    public async Task FileAddedAfterTheDecisionAlwaysCompiles()
    {
        var fixture = BuildTests.Create(Limited);
        ReplaceInProject(fixture, "</Project>", "<Target Name=\"Late\" BeforeTargets=\"CoreCompile\"><ItemGroup><Compile Include=\"Limits$(Late).cs\" /></ItemGroup></Target></Project>");
        AddFiles(fixture, ("Limits.cs", Limits(100)), ("LimitsLow.cs", Limits(50)));

        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        await AssertBuildAsync(fixture, compiles: true, proven: true, "second");
        await AssertBuildAsync(fixture, compiles: true, proven: false, "another file", "-p:Late=Low");
    }

    /// <summary>
    /// The file comes only after a compilation without it, and is too old for MSBuild to compile. The files and the command line of the earlier compilation do not belong to this build, so
    /// it fails, and the next one compiles.
    /// </summary>
    [TestMethod]
    public async Task FileThatAppearsAfterTheDecisionStopsTheBuildOnce()
    {
        var fixture = BuildTests.Create(Limited);
        ReplaceInProject(fixture, "</Project>", "<Target Name=\"Late\" BeforeTargets=\"CoreCompile\" Condition=\"'$(Late)' != ''\"><ItemGroup><Compile Include=\"More.cs\" /></ItemGroup></Target>"
            + "<ItemGroup><Compile Include=\"Limits.cs\" /></ItemGroup></Project>");
        AddFiles(fixture, ("Limits.cs", Limits(100)));
        WriteOlder(Path.Combine(fixture.Directory, "More.cs"), Encoding.UTF8.GetBytes("public static class More { }"));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");

        var stopped = await BuildTests.BuildAsync(fixture, "-c", "Release", "-p:Late=yes");
        Assert.AreNotEqual(0, stopped.ExitCode, stopped.StandardOutput);
        StringAssert.Contains(stopped.StandardOutput, $"{Codes.CatalogInvalid}: ");
        StringAssert.Contains(stopped.StandardOutput, "have no command line of the compiler: it did not run in this build.");

        await AssertBuildAsync(fixture, compiles: true, proven: true, "next", "-p:Late=yes");
    }

    /// <summary>Another call of the compiler leaves its command line also in a build in which that of the project does not run. It is no more taken for the one of the project than before.</summary>
    [TestMethod]
    public async Task CommandLineOfAnotherCallIsNotTakenWithoutTheCompiler()
    {
        var fixture = BuildTests.Create(Wrapping);
        AddFiles(fixture, ("Extra.cs", "public static class Extra { }"));
        // Taken from the property file of the user, the target comes before those of Selvage.
        AddFiles(fixture, ("Directory.Build.props", """
            <Project><Target Name="Second" AfterTargets="CoreCompile" Condition="'$(Second)' != ''">
              <Csc Sources="Extra.cs" DefineConstants="SECOND" References="@(ReferencePathWithRefAssemblies)" NoStandardLib="true" TargetType="library" OutputAssembly="obj/Extra.dll" ProvideCommandLineArgs="true">
                <Output TaskParameter="CommandLineArgs" ItemName="CscCommandLineArgs" />
              </Csc>
            </Target></Project>
            """));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");

        var second = await BuildTests.BuildAsync(fixture, "-c", "Release", "-v:d", "-p:Second=yes");

        Assert.IsTrue(File.Exists(Path.Combine(fixture.Directory, "obj", "Extra.dll")), "The second call ran.");
        StringAssert.Contains(second.StandardOutput, "Skipping target \"CoreCompile\"");
        Assert.AreNotEqual(0, second.ExitCode);
        StringAssert.Contains(second.StandardOutput, "do not have exactly one command line");

        await AssertBuildAsync(fixture, compiles: false, proven: true, "without the second call");
    }

    /// <summary>
    /// Several projects can build one with other properties at the same time, and all these builds share its directory. Here the second one runs inside the first, right after its
    /// compilation, so that the DLL there is that of the second. The marker of the first must not name it: its options are others, and the PDB fits the files of the second.
    /// </summary>
    [TestMethod]
    public async Task DllOfAnotherBuildInTheSameDirectoryIsNotKept()
    {
        var fixture = BuildTests.Create(Limited);
        BuildTests.UseGenerator(fixture, BuildTests.GeneratorOf("limit.txt", "Limits.g.cs"));
        BuildTests.AddProperties(fixture, "", "<AdditionalFiles Include=\"$(Folder)limit.txt\" />");
        AddFiles(fixture, ("limit.txt", Limits(50)), (Path.Combine("right", "limit.txt"), Limits(100)), ("Directory.Build.props", """
            <Project><Target Name="Inner" AfterTargets="CoreCompile" Condition="'$(Inner)' == 'yes'">
              <MSBuild Projects="$(MSBuildProjectFullPath)" Targets="CoreBuild" Properties="Inner=no;Folder=right/" />
            </Target></Project>
            """));

        var both = await BuildTests.BuildAsync(fixture, "-c", "Release", "-v:d", "-p:Inner=yes");
        Assert.HasCount(2, Regex.Matches(both.StandardOutput, "Task \"Csc\""), both.StandardOutput);

        await AssertBuildAsync(fixture, compiles: true, proven: false, "the build of the project as it is");
        await AssertBuildAsync(fixture, compiles: false, proven: false, "nothing changed");
    }

    /// <summary>
    /// A build that skips the compiler moves no file of the last one: another build of the same project may be reading them. The inner build stands for that one.
    /// </summary>
    [TestMethod]
    public async Task FilesOfTheLastCompilationStayInPlaceWhileTheCompilerIsSkipped()
    {
        var fixture = BuildTests.Create(BuildTests.First);
        BuildTests.SetGenerator(fixture, "!b");
        AddFiles(fixture, ("Directory.Build.targets", """
            <Project><Target Name="Look" AfterTargets="_SelvageDecideCompile" Condition="'$(Inner)' == 'yes'">
              <MSBuild Projects="$(MSBuildProjectFullPath)" Targets="CoreBuild" Properties="Inner=no" />
            </Target></Project>
            """));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");

        await AssertBuildAsync(fixture, compiles: false, proven: true, "another build between the decision and the compilation", "-p:Inner=yes");
        await AssertBuildAsync(fixture, compiles: false, proven: true, "nothing changed");
    }

    /// <summary>The compiler reads a file after the marker has its hash. If it was saved in between and then put back with its old time, the DLL is that of the other content.</summary>
    [TestMethod]
    public async Task FileChangedBetweenTheDecisionAndTheCompilerIsNotKept()
    {
        var fixture = BuildTests.Create(Limited);
        BuildTests.UseGenerator(fixture, BuildTests.GeneratorOf("limit.txt", "Limits.g.cs"));
        BuildTests.AddProperties(fixture, "", "<AdditionalFiles Include=\"limit.txt\" />");
        AddFiles(fixture, ("Directory.Build.targets", $"""
            <Project><Target Name="Save" AfterTargets="_SelvageDecideCompile" Condition="'$(Save)' == 'yes'">
              <WriteLinesToFile File="limit.txt" Lines="{Limits(100).Replace(";", "%3B", StringComparison.Ordinal)}" Overwrite="true" />
            </Target></Project>
            """));
        var file = Path.Combine(fixture.Directory, "limit.txt");
        WriteOlder(file, Encoding.UTF8.GetBytes(Limits(50)));
        await AssertBuildAsync(fixture, compiles: true, proven: true, "saved in between", "-p:Save=yes");
        WriteOlder(file, Encoding.UTF8.GetBytes(Limits(50)));

        await AssertBuildAsync(fixture, compiles: true, proven: false, "put back");
        await AssertBuildAsync(fixture, compiles: false, proven: false, "nothing changed");
    }

    /// <summary>MSBuild compiles if a file is newer than the DLL, also if its content is the same. The directory of the generated files is empty then as well.</summary>
    [TestMethod]
    public async Task TouchedFileCompiles()
    {
        var fixture = BuildTests.Create(BuildTests.First);
        BuildTests.SetGenerator(fixture, "!b");
        await AssertBuildAsync(fixture, compiles: true, proven: true, "first");
        var files = GeneratedFiles(fixture);

        fixture.WriteSource(BuildTests.First);

        await AssertBuildAsync(fixture, compiles: true, proven: true, "saved again");
        CollectionAssert.AreEqual(files, GeneratedFiles(fixture));
        await AssertBuildAsync(fixture, compiles: false, proven: true, "nothing changed");
    }

    [TestMethod]
    public async Task ProjectFindsItsGeneratedFilesWithAndWithoutTheCompiler()
    {
        var fixture = BuildTests.Create(BuildTests.First);
        BuildTests.AddProperties(fixture, "<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles><CompilerGeneratedFilesOutputPath>own</CompilerGeneratedFilesOutputPath>");
        BuildTests.SetGenerator(fixture, "!b");
        foreach (var compiles in new[] { true, false })
        {
            await AssertBuildAsync(fixture, compiles, proven: true, $"compiles: {compiles}");

            var own = Path.Combine(fixture.Directory, "own");
            Assert.HasCount(1, Directory.GetFiles(own, "Second.g.cs", SearchOption.AllDirectories));
            Directory.Delete(own, recursive: true);
        }
    }

    /// <summary>
    /// What the SDK hands to the compiler is what the marker has to name. A new SDK with one more property or item fails here, before a change of it can go unseen.
    /// </summary>
    [TestMethod]
    public async Task EveryInputOfTheCompilerIsInTheMarker()
    {
        // These change what the compiler says or how it is started, and not the DLL.
        string[] others = ["ErrorEndLocation", "ErrorReport", "GenerateFullPaths", "MSBuildAllProjects", "MSBuildProjectName", "NoLogo", "NonExistentFile", "PreferredUILang", "ProvideCommandLineArgs", "ReportAnalyzer", "ReportIVTs", "SharedCompilationId",
            "SkipCompilerExecution", "TargetFrameworkVersion", "TargetsTriggeredByCompilation", "UseHostCompilerIfAvailable", "UseSharedCompilation", "Utf8Output", "VsSessionGuid", "BuildingInsideVisualStudio", "VisualStudioVersion",
            "IntermediateOutputPath", "TargetName", "_DebugSymbolsProduced", "EmbedInBinlog", "EmbeddedDocumentation", "CustomAdditionalCompileInputs", "CustomAdditionalCompileOutputs", "CscCommandLineArgs"];
        var fixture = BuildTests.Create(BuildTests.First);
        var asked = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["msbuild", fixture.ProjectPath, "-getProperty:RoslynTargetsPath"], fixture.Directory, TimeSpan.FromMinutes(10)));
        Assert.AreEqual(0, asked.ExitCode, asked.StandardOutput);
        var core = File.ReadAllText(Path.Combine(asked.StandardOutput.Trim(), "Microsoft.CSharp.Core.targets"));
        var target = Regex.Match(core, "<Target Name=\"CoreCompile\".*?</Target>", RegexOptions.Singleline).Value;
        var body = target[target.IndexOf('>', StringComparison.Ordinal)..];
        var read = Regex.Matches(target[..^body.Length].Split("DependsOnTargets")[0] + body, @"[$@]\((\w+)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CheckForOverflowUnderflow", read);

        var marker = File.ReadAllText(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "build", "Selvage.Compile.targets"));
        var named = Regex.Matches(marker, @"[$@]\((\w+)").Select(m => m.Groups[1].Value);

        CollectionAssert.AreEqual(Array.Empty<string>(), read.Except(others).Except(named).Order(StringComparer.Ordinal).ToArray());
    }
}
