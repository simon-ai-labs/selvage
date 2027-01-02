namespace Selvage.E2E.Tests;

/// <summary>
/// The contract is read with the command line the compiler got (issue 237). Every project here has an option that changes what a clause
/// means: read without it, the wrong body is proven, or the right one is refused through the PDB (SEL4027). Both bodies have to get their own result.
/// </summary>
[TestClass]
public sealed class CompilerOptionTests
{
    private const string Near = "namespace Shop; public static class Limits { public const int Max = 100; }";
    private const string NearButWide = "namespace Shop; public static class Limits { public const int Max = 1000; }";
    private const string Wide = "namespace Rules; public static class Limits { public const int Max = 1000; }";
    private const string Far = "namespace Rules; public static class Limits { public const int Max = 100; }";

    /// <summary>Limits is the class of the namespace Shop if the compiler sees one, otherwise that of Rules.</summary>
    private const string Clamp = """
        using Rules;
        using Selvage;

        namespace Shop;

        public static class Orders
        {
            [Verify]
            public static int Clamp(int amount)
            {
                Spec.Ensures((int r) => r <= Limits.Max);
                return amount > BOUND ? BOUND : amount;
            }
        }
        """;

    private const string Percent = """
        using Selvage;

        public static class Discount
        {
            [Verify]
            public static int Percent(int years)
            {
                Spec.Ensures((int r) => r >= 0);
        #if STRICT
                Spec.Ensures((int r) => r <= 20);
        #endif
                return years > 10 ? BOUND : 5;
            }
        }
        """;

    /// <summary>In checked arithmetic the clause has no value for the greatest number.</summary>
    private const string Next = """
        using Selvage;

        public static class Delivery
        {
            [Verify]
            public static int Next(int a)
            {
                BOUND
                Spec.Ensures((int r) => r == a + 1);
                return unchecked(a + 1);
            }
        }
        """;

    private const string City = """
        using Selvage;

        public static class Delivery
        {
            [Verify]
            public static string City(int amount)
            {
                Spec.Ensures((string r) => r != "Zürich" || amount >= 1000);
                return amount > BOUND ? "Zürich" : "-";
            }
        }
        """;

    private static string Runtime(string assembly) => Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, assembly);

    /// <summary>Compiles a library, or a module, that the project references.</summary>
    internal static string Library(string directory, string name, string source, string? key = null, OutputKind kind = OutputKind.DynamicallyLinkedLibrary)
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, name + (kind == OutputKind.NetModule ? ".netmodule" : ".dll"));
        var options = new CSharpCompilationOptions(kind, cryptoKeyFile: key, strongNameProvider: new DesktopStrongNameProvider());
        var emit = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(Runtime("System.Runtime.dll"))], options).Emit(file);
        Assert.IsTrue(emit.Success, string.Join("\n", emit.Diagnostics));
        return file;
    }

    internal static string Reference(string file, string metadata = "") => $"<Reference Include=\"{Path.GetFileNameWithoutExtension(file)}\" HintPath=\"{file}\" {metadata}/>";

    private static void AddItems(Fixture fixture, string items)
        => File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", $"<ItemGroup>{items}</ItemGroup></Project>", StringComparison.Ordinal));

    internal static Fixture Create(string source, string properties = "", string items = "")
    {
        var fixture = BuildTests.Create(source);
        BuildTests.AddProperties(fixture, properties);
        AddItems(fixture, items);
        return fixture;
    }

    /// <summary>A project with a response file next to it.</summary>
    private static Fixture WithResponse(string source, string response, string items = "")
    {
        var fixture = Create(source, "<CompilerResponseFile>compiler.rsp</CompilerResponseFile>", items);
        File.WriteAllText(Path.Combine(fixture.Directory, "compiler.rsp"), response + "\n");
        return fixture;
    }

    /// <summary>A key pair, and the public half as the attribute InternalsVisibleTo names it.</summary>
    internal static (string File, string Public) Key()
    {
        using var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(1024);
        var file = Path.Combine(E2E.NewDirectory("key"), "key.snk");
        File.WriteAllBytes(file, rsa.ExportCspBlob(includePrivateParameters: true));
        var signed = CSharpCompilation.Create("Signed", options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, cryptoKeyFile: file, strongNameProvider: new DesktopStrongNameProvider()));
        return (file, Convert.ToHexStringLower(signed.Assembly.Identity.PublicKey.AsSpan()));
    }

    /// <summary>A signed library with the internal class Limits, whose friend is the project, signed with the same key.</summary>
    private static Fixture Friend(string source, string limits, string items)
    {
        var (key, publicKey) = Key();
        var core = Library(E2E.NewDirectory("core"), "Core",
            $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Delivery, PublicKey={publicKey}\")] " + limits.Replace("public static class", "internal static class", StringComparison.Ordinal), key);
        return Create(source, $"<SignAssembly>true</SignAssembly><AssemblyOriginatorKeyFile>{key}</AssemblyOriginatorKeyFile>", Reference(core) + items);
    }

    private static Fixture Project(string option, bool correct)
    {
        var clamp = Clamp.Replace("BOUND", correct ? "100" : "1000", StringComparison.Ordinal);
        string Rules(string source = Wide) => Reference(Library(E2E.NewDirectory("rules"), "Rules", source));
        switch (option)
        {
            case "symbol in a response file":
                return WithResponse(Percent.Replace("BOUND", correct ? "20" : "50", StringComparison.Ordinal), "/define:STRICT");
            case "checked in a response file":
                return WithResponse(Next.Replace("BOUND", correct ? "Spec.Requires(a < int.MaxValue);" : "", StringComparison.Ordinal), "/checked+");
            case "reference in a response file":
                return WithResponse(clamp, $"/reference:\"{Library(E2E.NewDirectory("near"), "Near", Near)}\"", Rules());
            case "signing key":
                return Friend(clamp, Near, Rules());
            case "code page":
                var city = Create("", "<CodePage>1252</CodePage>");
                File.WriteAllText(city.SourcePath, City.Replace("BOUND", correct ? "999" : "100", StringComparison.Ordinal), Encoding.Latin1);
                return city;
            case "added module":
                return Create(clamp, items: Rules() + $"<AddModules Include=\"{Library(E2E.NewDirectory("module"), "Near", Near, kind: OutputKind.NetModule)}\" />");
            case "reference assembly":
                var directory = E2E.NewDirectory("both");
                var compiledWith = Library(Path.Combine(directory, "ref"), "Rules", Far);
                var fixture = Create(clamp, items: Reference(Library(directory, "Rules", Wide)));
                File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", $"""
                    <Target Name="Other" AfterTargets="ResolveAssemblyReferences"><ItemGroup>
                    <ReferencePath Condition="'%(Filename)' == 'Rules'"><ReferenceAssembly>{compiledWith}</ReferenceAssembly></ReferencePath>
                    </ItemGroup></Target></Project>
                    """, StringComparison.Ordinal));
                return fixture;
            case "options changed after the compiler":
                // The compiler had STRICT. Whoever reads the property afterwards does not find it.
                var changed = Create(Percent.Replace("BOUND", correct ? "20" : "50", StringComparison.Ordinal), "<DefineConstants>$(DefineConstants);STRICT</DefineConstants>");
                var text = File.ReadAllText(changed.ProjectPath);
                File.WriteAllText(changed.ProjectPath, text.Insert(text.LastIndexOf("<Import Project", StringComparison.Ordinal), """
                    <Target Name="Change" AfterTargets="CoreCompile"><PropertyGroup><DefineConstants>TRACE</DefineConstants></PropertyGroup></Target>
                    """));
                return changed;
            case "source names that differ in case":
                var twice = Create(clamp, items: "<Compile Include=\"Limits.cs\" /><Compile Include=\"limits.cs\" />");
                File.WriteAllText(Path.Combine(twice.Directory, "Limits.cs"), Far);
                File.WriteAllText(Path.Combine(twice.Directory, "limits.cs"), NearButWide);
                return twice;
            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }
    }

    [TestMethod]
    [DataRow("symbol in a response file")]
    [DataRow("checked in a response file")]
    [DataRow("reference in a response file")]
    [DataRow("signing key")]
    [DataRow("code page")]
    [DataRow("added module")]
    [DataRow("reference assembly")]
    [DataRow("options changed after the compiler")]
    public Task ClauseMeansWhatTheCompilerRead(string option) => AssertReadAsCompiledAsync(correct => Project(option, correct));

    /// <summary>The compiler leaves out the second file. Only a file system that tells the two names apart can hold both.</summary>
    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    public Task SourceTheCompilerLeavesOutIsNotRead() => AssertReadAsCompiledAsync(correct => Project("source names that differ in case", correct));

    /// <summary>The build, and the tool that builds the project itself: the wrong body is refuted at its return, the right one is proven.</summary>
    internal static async Task AssertReadAsCompiledAsync(Func<bool, Fixture> project)
    {
        foreach (var correct in new[] { false, true })
        {
            var fixture = project(correct);
            var outDir = fixture.NewOut();

            var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
            var run = await fixture.RunAsync("verify", outDir);

            var line = File.ReadAllLines(fixture.SourcePath).ToList().FindIndex(l => l.Contains("return ", StringComparison.Ordinal)) + 1;
            foreach (var (exitCode, output, results) in new[] { (build.ExitCode, build.StandardOutput, BuildTests.OutDir(fixture)), (run.ExitCode, run.ToString(), outDir) })
            {
                Assert.AreEqual(correct, exitCode == 0, output);
                var result = E2E.ReadResult(results).Results.Single();
                Assert.AreEqual(correct ? ResultStatus.Proven : ResultStatus.Refuted, result.Status, result.Reason);
                Assert.AreEqual(!correct, output.Contains(Codes.Refuted, StringComparison.Ordinal), output);
            }

            if (!correct)
            {
                StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}({line},", "The place is that of the return.");
            }
        }
    }

    private const string Sign = """
        using Selvage;

        public static class Text
        {
            [Verify]
            public static string Separator(bool wide)
            {
                Spec.Ensures((string r) => r != "§");

                return wide ? "§" : ";";
            }
        }
        """;

    private static readonly string[] CompileOnly = ["-c", "Release", "-t:CoreBuild;_SelvageCaptureCompilation"];

    /// <summary>The DLL and the PDB of a build with these options, without a verification, at a place of its own.</summary>
    private static async Task<string> CompiledAsync(Fixture fixture, params string[] options)
    {
        var build = await BuildTests.BuildAsync(fixture, [.. CompileOnly, .. options]);
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var copy = Path.Combine(E2E.NewDirectory("elsewhere"), "Delivery.dll");
        File.Copy(fixture.AssemblyPath, copy);
        File.Copy(Path.ChangeExtension(fixture.AssemblyPath, ".pdb"), Path.ChangeExtension(copy, ".pdb"));
        return copy;
    }

    /// <summary>
    /// The project names no code page and its file is not UTF-8 (issue 240). A Windows with code page 1252 compiles it as this build does with the option, and
    /// the DLL returns the text the rule forbids. It does not help to hand over the compiler inputs of a build of this system together with that DLL.
    /// </summary>
    [TestMethod]
    public async Task FileInTheCodePageOfAnotherSystemIsNotReadForADllFromThere()
    {
        var fixture = BuildTests.Create("");
        File.WriteAllText(fixture.SourcePath, Sign, Encoding.Latin1);
        var foreign = await CompiledAsync(fixture, "-p:CodePage=1252");
        var own = await CompiledAsync(fixture);
        string[] inputs = ["--compilation", Path.Combine(BuildTests.OutDir(fixture), "Delivery.compilation.txt")];

        var alone = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Delivery=" + foreign);
        var withInputs = await fixture.RunAsync("verify", fixture.NewOut(), ["--assembly", "Delivery=" + foreign, .. inputs]);
        var ofThisBuild = await fixture.RunAsync("verify", fixture.NewOut(), ["--assembly", "Delivery=" + own, .. inputs]);

        foreach (var run in new[] { alone, withInputs })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.All, $"{Codes.CatalogInvalid}: '{fixture.SourcePath}' is not UTF-8 (line 8, column 42), and the project states no CodePage.");
        }

        Assert.AreEqual(ExitCodes.Refuted, ofThisBuild.ExitCode, "The DLL of the captured build: " + ofThisBuild);
    }

    /// <summary>The bytes of the file are the same, so its checksum in the PDB does not tell that the compiler read other characters.</summary>
    [TestMethod]
    public async Task DllCompiledInAnotherCodePageIsRefused()
    {
        var fixture = BuildTests.Create(Sign);
        var foreign = await CompiledAsync(fixture, "-p:CodePage=1252");
        var own = await CompiledAsync(fixture);

        var other = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Delivery=" + foreign);
        var same = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Delivery=" + own, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.TechnicalError, other.ExitCode, other.ToString());
        StringAssert.Contains(other.All, $"{Codes.SourceMismatch}: The DLL '{foreign}' does not come from the project as it was read: it was compiled with the code page 'windows-1252', the project was read with 'none'.");
        Assert.AreEqual(ExitCodes.Refuted, same.ExitCode, same.ToString());
        StringAssert.Contains(same.All, $"{fixture.SourcePath}(10,", "The place is that of the return.");
    }

    /// <summary>
    /// The code pages 20932 and 51932 have one name in the PDB and give the bytes A1 F2 the sign U+00A3 or U+FFE1. The DLL returns the one its own clause forbids, and the
    /// project as it is read forbids the other. The build knows the number and verifies its own DLL.
    /// </summary>
    [TestMethod]
    public async Task DllCompiledInAnotherCodePageOfTheSameNameIsRefused()
    {
        var fixture = BuildTests.Create("");
        BuildTests.AddProperties(fixture, "<CodePage>51932</CodePage>");
        File.WriteAllBytes(fixture.SourcePath, Encoding.Latin1.GetBytes(Sign.Replace("§", "\u00A1\u00F2", StringComparison.Ordinal)));
        var foreign = await CompiledAsync(fixture, "-p:CodePage=20932");
        var own = await CompiledAsync(fixture);
        string[] inputs = ["--compilation", Path.Combine(BuildTests.OutDir(fixture), "Delivery.compilation.txt")];

        var alone = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Delivery=" + foreign);
        var withInputs = await fixture.RunAsync("verify", fixture.NewOut(), ["--assembly", "Delivery=" + foreign, .. inputs]);
        var ofThisBuild = await fixture.RunAsync("verify", fixture.NewOut(), ["--assembly", "Delivery=" + own, .. inputs]);

        foreach (var run in new[] { alone, withInputs })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.All, $"{Codes.SourceMismatch}: The DLL '{foreign}' does not come from the project as it was read: its PDB names the code page 'euc-jp', which can be 20932 or 51932, and "
                + $"'{Path.GetFileName(fixture.SourcePath)}' has other characters in one than in the other.");
        }

        Assert.AreEqual(ExitCodes.Refuted, ofThisBuild.ExitCode, "The DLL of the captured build: " + ofThisBuild);

        File.WriteAllBytes(fixture.SourcePath, Encoding.Latin1.GetBytes(Sign.Replace("? \"§\"", "? \".\"", StringComparison.Ordinal).Replace("§", "\u00A1\u00F2", StringComparison.Ordinal)));
        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        var check = await fixture.RunAsync("check", BuildTests.OutDir(fixture), "--delivered", "Delivery=" + fixture.AssemblyPath);
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(BuildTests.OutDir(fixture)).Results.Single().Status);
        Assert.AreEqual(0, check.ExitCode, check.ToString());
    }

    /// <summary>Such a file is common in old projects. The compiler and the tool of one build read it alike, and a check accepts the evidence.</summary>
    [TestMethod]
    public async Task CommentInTheCodePageOfTheSystemIsNoObstacleInABuild()
    {
        var fixture = BuildTests.Create("");
        File.WriteAllText(fixture.SourcePath, Sign.Replace("? \"§\"", "? \".\"", StringComparison.Ordinal).Replace("\"§\");", "\"-\"); // größer", StringComparison.Ordinal), Encoding.Latin1);

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        var check = await fixture.RunAsync("check", BuildTests.OutDir(fixture), "--delivered", "Delivery=" + fixture.AssemblyPath);

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(BuildTests.OutDir(fixture)).Results.Single().Status);
        Assert.AreEqual(0, check.ExitCode, check.ToString());
    }

    /// <summary>With a PDB the same project was refused, with SEL4027. Now it is read as it was compiled, and the comparison confirms it.</summary>
    [TestMethod]
    public async Task SymbolOfAResponseFileAgreesWithThePdb()
    {
        foreach (var correct in new[] { false, true })
        {
            var fixture = Project("symbol in a response file", correct);

            var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

            Assert.IsTrue(File.Exists(Path.ChangeExtension(fixture.AssemblyPath, ".pdb")));
            Assert.AreEqual(correct, build.ExitCode == 0, build.StandardOutput);
            Assert.AreEqual(!correct, build.StandardOutput.Contains(Codes.Refuted, StringComparison.Ordinal), build.StandardOutput);
            Assert.IsFalse(build.StandardOutput.Contains(Codes.SourceMismatch, StringComparison.Ordinal), build.StandardOutput);
        }
    }

    /// <summary>Projects the compiler accepts and the reading by single properties refused.</summary>
    [TestMethod]
    [DataRow("friend of a signed library")]
    [DataRow("experimental")]
    [DataRow("interceptors by Features")]
    [DataRow("text in a code page")]
    [DataRow("the same source twice")]
    [DataRow("a file without code twice")]
    public async Task ProjectTheCompilerAcceptsIsProven(string option)
    {
        var fixture = option switch
        {
            "friend of a signed library" => Friend(Clamp.Replace("using Rules;\n", "", StringComparison.Ordinal).Replace("BOUND", "100", StringComparison.Ordinal), Near, ""),
            "experimental" => Create(Clamp.Replace("BOUND", "100", StringComparison.Ordinal), "<NoWarn>$(NoWarn);SHOP001</NoWarn>", Reference(Library(E2E.NewDirectory("rules"), "Rules",
                Far.Replace("public static", "[System.Diagnostics.CodeAnalysis.Experimental(\"SHOP001\")] public static", StringComparison.Ordinal)))),
            "interceptors by Features" => WithInterceptor(),
            "text in a code page" => Create("", "<CodePage>1252</CodePage>"),
            "a file without code twice" => Create(Percent.Replace("BOUND", "20", StringComparison.Ordinal), items: "<Compile Include=\"Notes.cs\" /><Compile Include=\"./Notes.cs\" />"),
            _ => Create(Percent.Replace("BOUND", "20", StringComparison.Ordinal), items: "<Compile Include=\"../$(MSBuildProjectDirectory.Substring($([MSBuild]::Add($(MSBuildProjectDirectory.LastIndexOf('/')), 1))))/Code.cs\" />"),
        };
        if (option == "text in a code page")
        {
            File.WriteAllText(fixture.SourcePath, City.Replace("r != \"Zürich\" || amount >= 1000", "amount <= 100 || r == \"Zürich\"", StringComparison.Ordinal).Replace("BOUND", "100", StringComparison.Ordinal), Encoding.Latin1);
        }

        File.WriteAllText(Path.Combine(fixture.Directory, "Notes.cs"), "// nothing\n");
        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(BuildTests.OutDir(fixture)).Results.Single().Status);
        Assert.AreEqual(option.EndsWith("twice", StringComparison.Ordinal), build.StandardOutput.Contains("CS2002", StringComparison.Ordinal), build.StandardOutput);
    }

    /// <summary>The call of Two in the source is intercepted; the compiler allows it only for a namespace that is named to it.</summary>
    private static Fixture WithInterceptor()
    {
        var source = Percent.Replace("BOUND", "20", StringComparison.Ordinal) + "\npublic static class Calls { public static int Two() => 2; public static int Call() => Two(); }\n";
        var fixture = Create(source, "<Features>$(Features);InterceptorsNamespaces=Shop.Generated</Features><InterceptorsNamespaces></InterceptorsNamespaces>", "<Compile Include=\"Interceptor.cs\" />");
        var tree = CSharpSyntaxTree.ParseText(source, path: fixture.SourcePath);
        var model = CSharpCompilation.Create("Calls", [tree], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]).GetSemanticModel(tree);
        var call = tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>().Single(i => i.ToString() == "Two()");
        var location = model.GetInterceptableLocation(call)!;
        File.WriteAllText(Path.Combine(fixture.Directory, "Interceptor.cs"), $$"""
            namespace System.Runtime.CompilerServices
            {
                [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
                file sealed class InterceptsLocationAttribute(int version, string data) : Attribute { public int Version => version; public string Data => data; }
            }

            namespace Shop.Generated
            {
                file static class Interceptor
                {
                    [System.Runtime.CompilerServices.InterceptsLocation({{location.Version}}, "{{location.Data}}")]
                    public static int Three() => 3;
                }
            }
            """);
        return fixture;
    }

    /// <summary>
    /// The files of the generator are then not where they are looked for. Without the option the same project is refuted by the
    /// rule of the generator, so it is read.
    /// </summary>
    [TestMethod]
    public async Task GeneratedFilesTheCompilerWritesElsewhereAreAnError()
    {
        const string first = "using Selvage;\npublic static partial class Delivery { [Verify] public static long Same(long x) { Spec.Ensures((long r) => r == x); return x; } }\n";
        foreach (var elsewhere in new[] { true, false })
        {
            var fixture = WithResponse(first, elsewhere ? "/generatedfilesout:obj/elsewhere" : "/define:STRICT");
            Directory.CreateDirectory(Path.Combine(fixture.Directory, "obj", "elsewhere"));
            BuildTests.SetGenerator(fixture, "b");

            var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
            var run = await fixture.RunAsync("verify", fixture.NewOut());

            Assert.AreEqual(elsewhere ? ExitCodes.TechnicalError : ExitCodes.Refuted, run.ExitCode, run.ToString());
            foreach (var output in new[] { build.StandardOutput, run.All })
            {
                Assert.AreEqual(elsewhere, output.Contains(Codes.CatalogInvalid, StringComparison.Ordinal), output);
                StringAssert.Contains(output, elsewhere ? "/generatedfilesout" : Codes.Refuted);
            }
        }
    }

    /// <summary>
    /// A target of the project calls the compiler a second time and puts its command line into the same item, as the Razor SDK does.
    /// After the command line has been taken that changes nothing, because the call writes another file; before it, the two cannot be told apart and that is an error.
    /// A target in front of the import of the SDK runs directly after the compiler, but before the one that takes the command line.
    /// </summary>
    [TestMethod]
    [DataRow("after", "OutputAssembly=\"obj/Extra.dll\"", ExitCodes.Refuted)]
    [DataRow("before", "OutputAssembly=\"obj/Extra.dll\"", ExitCodes.TechnicalError)]
    [DataRow("before", "ResponseFiles=\"extra.rsp\"", ExitCodes.TechnicalError)]
    [DataRow("between", "OutputAssembly=\"obj/Extra.dll\"", ExitCodes.TechnicalError)]
    [DataRow("between", "", ExitCodes.TechnicalError, DisplayName = "nothing but a response file")]
    public async Task SecondCallOfTheCompilerIsNeverTakenForTheProject(string when, string target, int expected)
    {
        // With the symbols of both calls the clause would be gone, and the rule proven.
        var fixture = Create(Percent.Replace("#if STRICT", "#if !SECOND", StringComparison.Ordinal).Replace("BOUND", "50", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(fixture.Directory, "Extra.cs"), "public static class Extra { }\n");
        var bare = target.Length == 0;
        File.WriteAllText(Path.Combine(fixture.Directory, "extra.rsp"),
            bare ? $"/noconfig /nostdlib+ /target:library /define:SECOND /reference:\"{typeof(object).Assembly.Location}\" Extra.cs\n" : "/out:obj/Extra.dll\n");
        var call = bare ? "ResponseFiles=\"extra.rsp\""
            : $"Sources=\"Extra.cs\" DefineConstants=\"SECOND\" References=\"@(ReferencePathWithRefAssemblies)\" NoStandardLib=\"true\" TargetType=\"library\" {target}";
        var place = when == "between" ? "<Import Project" : "</Project>";
        var text = File.ReadAllText(fixture.ProjectPath);
        File.WriteAllText(fixture.ProjectPath, text.Insert(text.LastIndexOf(place, StringComparison.Ordinal), $"""
            <Target Name="Second" {(when == "before" ? "BeforeTargets" : "AfterTargets")}="CoreCompile">
              <Csc {call} ProvideCommandLineArgs="true">
                <Output TaskParameter="CommandLineArgs" ItemName="CscCommandLineArgs" />
              </Csc>
            </Target>
            """));

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");
        var run = await fixture.RunAsync("verify", fixture.NewOut());

        Assert.IsTrue(File.Exists(Path.Combine(fixture.Directory, bare ? "" : "obj", "Extra.dll")), "The second call ran.");
        Assert.AreEqual(expected, run.ExitCode, run.ToString());
        foreach (var output in new[] { build.StandardOutput, run.All })
        {
            StringAssert.Contains(output, expected == ExitCodes.Refuted ? Codes.Refuted : $"{Codes.CatalogInvalid}: The compiler inputs");
            Assert.AreEqual(expected == ExitCodes.TechnicalError, output.Contains("do not have exactly one command line", StringComparison.Ordinal), output);
        }
    }

    /// <summary>
    /// The second call writes the DLL of the project once more, with another symbol. The command line that was taken is not that of this DLL. The PDB
    /// shows it. The neighbour writes the same DLL again.
    /// </summary>
    [TestMethod]
    [DataRow("STRICT", false)]
    [DataRow("", true)]
    public async Task DllThatASecondCallReplacesIsFoundThroughItsPdb(string symbol, bool same)
    {
        var fixture = Create(Percent.Replace("BOUND", "50", StringComparison.Ordinal));
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", $"""
            <Target Name="Second" AfterTargets="CoreCompile">
              <Csc Sources="@(Compile)" DefineConstants="$(DefineConstants);{symbol}" References="@(ReferencePathWithRefAssemblies)" NoStandardLib="true" TargetType="library" LangVersion="$(LangVersion)"
                   Nullable="$(Nullable)" Deterministic="true" Optimize="true" DebugType="portable" PdbFile="$(IntermediateOutputPath)Delivery.pdb" OutputAssembly="@(IntermediateAssembly)" />
            </Target></Project>
            """, StringComparison.Ordinal));

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(same, build.ExitCode == 0, build.StandardOutput);
        Assert.AreEqual(!same, build.StandardOutput.Contains($"error {Codes.SourceMismatch}", StringComparison.Ordinal), build.StandardOutput);
        Assert.AreEqual(!same, build.StandardOutput.Contains("STRICT", StringComparison.Ordinal), build.StandardOutput);
    }

    /// <summary>The check signs nothing, but without the key it cannot tell what a clause names. The message has to say so.</summary>
    [TestMethod]
    public async Task CheckOfASignedProjectNeedsItsKey()
    {
        var fixture = Friend(Clamp.Replace("using Rules;\n", "", StringComparison.Ordinal).Replace("BOUND", "100", StringComparison.Ordinal), Near, "");
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var delivered = "Delivery=" + fixture.AssemblyPath;
        var project = File.ReadAllText(fixture.ProjectPath);
        var key = project.Split("<AssemblyOriginatorKeyFile>")[1].Split('<')[0];

        var delivery = await fixture.RunAsync("check", outDir, "--delivered", delivered);
        File.Delete(key);
        var without = await fixture.RunAsync("check", outDir, "--delivered", delivered);

        Assert.AreEqual(0, delivery.ExitCode, delivery.ToString());
        Assert.AreEqual(ExitCodes.TechnicalError, without.ExitCode, without.ToString());
        StringAssert.Contains(without.All, $"{Codes.CatalogInvalid}: The project '{fixture.ProjectPath}' needs '{key}', which does not exist. The project is signed with this key.");
    }

    /// <summary>MSBuild hands the name on as cB.cs. That file exists here and has another content than the one that was compiled.</summary>
    [TestMethod]
    public async Task NameThatMSBuildDecodesIsNotReadAsAnotherFile()
    {
        var fixture = Create(Clamp.Replace("BOUND", "1000", StringComparison.Ordinal), items: "<Compile Include=\"c%2542.cs\" />" + Reference(Library(E2E.NewDirectory("rules"), "Rules", Far)));
        File.WriteAllText(Path.Combine(fixture.Directory, "c%42.cs"), "public static class Compiled { }\n");
        File.WriteAllText(Path.Combine(fixture.Directory, "cB.cs"), NearButWide);

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, build.ExitCode);
        StringAssert.Contains(build.StandardOutput, $"error {Codes.CatalogInvalid}");
        StringAssert.Contains(build.StandardOutput, "c%42.cs");
    }

    /// <summary>
    /// A project that is up to date: the compiler has nothing to do, but its command line is still needed. The Release build runs it again,
    /// and the tool, which must not write, has the task return the command line alone. The directory has characters that mean something to MSBuild.
    /// </summary>
    [TestMethod]
    public async Task ProjectThatIsUpToDateIsReadWithoutChangingIt()
    {
        var plain = Project("symbol in a response file", correct: true);
        var directory = Path.Combine(E2E.NewDirectory("names"), "a b;c,d='(e)");
        E2E.CopyTree(plain.Directory, directory, _ => true);
        var project = Path.Combine(directory, "Delivery.csproj");
        Task<ProcessResult> Again() => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["build", project, "-c", "Release", "-nologo", "-v:m"], directory, TimeSpan.FromMinutes(10),
            new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" }));
        Dictionary<string, (string, DateTime)> Files() => new[] { "bin", Path.Combine("obj", "Release") }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(directory, d), "*", SearchOption.AllDirectories)).ToDictionary(f => f, f => (Hashing.Sha256File(f), File.GetLastWriteTimeUtc(f)));

        foreach (var build in new[] { await Again(), await Again() })
        {
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "Selvage: all rules of Delivery are proven");
        }

        var before = Files();
        var dll = "Delivery=" + Path.Combine(directory, "bin", "Release", "net11.0", "Delivery.dll");
        string[] common = ["--project", project, "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot];
        var check = await Cli.RunAsync(["check", .. common, "--out", Path.Combine(directory, "obj", "selvage"), "--delivered", dll]);
        var verify = await Cli.RunAsync(["verify", .. common, "--out", plain.NewOut(), "--assembly", dll]);

        Assert.AreEqual(0, check.ExitCode, check.ToString());
        Assert.AreEqual(0, verify.ExitCode, verify.ToString());
        CollectionAssert.AreEquivalent(before, Files());
    }

    /// <summary>MSBuild knows more words for true than one, and the compiler gets the same switch for each. The PDB is the measure.</summary>
    [TestMethod]
    public async Task SwitchIsReadAsTheCompilerGotIt()
    {
        var fixture = BuildTests.Create("public static class Empty { }\n");
        var project = File.ReadAllText(fixture.ProjectPath);
        foreach (var (value, expected) in new[]
                 {
                     ("true", true), ("True", true), ("on", true), ("YES", true), ("!false", true), ("!off", true), ("!no", true), ("false", false), ("off", false), ("!true", false), ("", false),
                 })
        {
            File.WriteAllText(fixture.ProjectPath, project);
            BuildTests.AddProperties(fixture, $"<CheckForOverflowUnderflow>{value}</CheckForOverflowUnderflow>");

            var bound = await Cli.InToolEnvironmentAsync(() => ContractProject.BindAsync(fixture.ProjectPath, "Release", CancellationToken.None));

            Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
            Assert.IsNull(Selvage.Cli.Identity.PdbOrigin.Difference(fixture.AssemblyPath, bound.Compilation!, null), value);
            Assert.AreEqual(expected, bound.Compilation!.Options.CheckOverflow, value);
        }
    }

    [TestMethod]
    public async Task ProjectThatDoesNotCompileNamesTheErrorOfTheCompiler()
    {
        var fixture = Create(Percent.Replace("BOUND", "nothing", StringComparison.Ordinal));

        var run = await fixture.RunAsync("verify", fixture.NewOut());

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, fixture.SourcePath + "(12,29): error CS0103");
    }
}
