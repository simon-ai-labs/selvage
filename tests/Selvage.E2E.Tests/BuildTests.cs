namespace Selvage.E2E.Tests;

/// <summary>
/// dotnet build with the files of Selvage.Sdk: the contract that the compiler of this very build saw is the
/// one that is proven, and a Release build cannot leave the verification out.
/// </summary>
[TestClass]
public sealed class BuildTests
{
    private const string Conditional = """
        using Selvage;

        public static partial class Delivery
        {
            [Verify]
            public static long Value(long x)
            {
        #if STRICT
                Spec.Ensures((long r) => r == Expected);
        #else
                Spec.Ensures((long r) => r == 0L);
        #endif
                return RESULT;
            }
        }
        """;

    /// <summary>A project on the layout of the SDK package, with the command-line tool of this test run.</summary>
    internal static Fixture Create(string source, string framework = "", string name = "Delivery")
    {
        var sdk = E2E.NewDirectory("sdk");
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Sdk", "Sdk"), Path.Combine(sdk, "Sdk"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "build"), Path.Combine(sdk, "targets"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "skills"), Path.Combine(sdk, "skills"), _ => true);
        Directory.CreateDirectory(Path.Combine(sdk, "contracts"));
        File.Copy(E2E.ContractsDll, Path.Combine(sdk, "contracts", "Selvage.Contracts.dll"));
        File.Copy(Path.ChangeExtension(E2E.ContractsDll, ".xml"), Path.Combine(sdk, "contracts", "Selvage.Contracts.xml"));
        var fixture = Fixture.Create(name, source);
        File.WriteAllText(fixture.ProjectPath, $"""
            <Project>
              <Import Project="{sdk}/Sdk/Sdk.props" />
              <PropertyGroup>
                {framework}
                <SelvageCommand>dotnet exec --roll-forward LatestMajor "{Path.Combine(AppContext.BaseDirectory, "selvage.dll")}"</SelvageCommand>
                <SelvageLock>{E2E.LockPath}</SelvageLock>
                <SelvageProofs>{E2E.ProofRoot}</SelvageProofs>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="Code.cs" />
                <Compile Include="Strict.cs" Condition="$(DefineConstants.Contains('STRICT'))" />
              </ItemGroup>
              <Import Project="{sdk}/Sdk/Sdk.targets" />
              <ItemGroup>
                <Analyzer Remove="@(Analyzer)" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(fixture.Directory, "Strict.cs"), "public static partial class Delivery { private const long Expected = 1L; }\n");
        return fixture;
    }

    internal static Task<ProcessResult> BuildAsync(Fixture fixture, params string[] extra) => DotnetAsync("build", fixture, extra);

    /// <summary>
    /// Without node reuse: a build of several frameworks starts a worker process of MSBuild that otherwise outlives
    /// the build and keeps its output open, so that the caller waits for the worker instead of the build.
    /// </summary>
    internal static Task<ProcessResult> DotnetAsync(string command, Fixture fixture, params string[] extra)
        => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", [command, fixture.ProjectPath, "-nologo", "-v:m", .. extra], fixture.Directory, TimeSpan.FromMinutes(10),
            new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" }));

    internal static string OutDir(Fixture fixture) => Path.Combine(fixture.Directory, "obj", "selvage");

    [TestMethod]
    public async Task ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild()
    {
        var digests = new HashSet<string>();
        // %3B is how two symbols are given on the command line. MSBuild leaves the semicolon in the value, the compiler gets two names.
        foreach (var (symbols, value, line) in new[] { ("STRICT", "1L", 0), ("A%3BSTRICT", "1L", 0), ("STRICT", "0L", 9), ("", "0L", 0), ("", "1L", 11) })
        {
            var fixture = Create(Conditional.Replace("RESULT", value, StringComparison.Ordinal));

            var build = await BuildAsync(fixture, symbols.Length > 0 ? ["-c", "Release", "-p:DefineConstants=" + symbols] : ["-c", "Release"]);

            var result = E2E.ReadResult(OutDir(fixture)).Results.Single();
            Assert.AreEqual(Hashing.Sha256File(fixture.AssemblyPath), result.Subject!.AssemblySha256, "The DLL in the output directory is the one that was checked.");
            if (line == 0)
            {
                Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
                Assert.AreEqual(ResultStatus.Proven, result.Status, result.Reason);
                digests.Add(result.ContractSha256!);
            }
            else
            {
                Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
                Assert.AreEqual(ResultStatus.Refuted, result.Status, result.Reason);
                StringAssert.Contains(build.StandardOutput, "error SEL2001");
                StringAssert.Contains(build.StandardOutput, "error SEL2000");
                StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}({line},", "The violated clause is the active one.");
            }
        }

        Assert.HasCount(2, digests);
    }

    /// <summary>What the terminal logger shows behind the arrow in the line with the result of a project.</summary>
    private const string Shown = "(Selvage: all rules proven)";

    /// <summary>Whether a build with '-v:d' ran this target. One whose condition is false is not in the output.</summary>
    private static bool Ran(ProcessResult build, string target) => build.StandardOutput.Contains($"Target \"{target}\" in file", StringComparison.Ordinal);

    /// <summary>The terminal logger, which '-tl:on' also forces on a redirected output, shows no message of the build but this one.</summary>
    [TestMethod]
    public async Task TerminalShowsThatAllRulesAreProven()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.targets"), """
            <Project>
              <Target Name="ChangePublished" AfterTargets="CopyFilesToPublishDirectory" Condition="'$(ChangePublished)' == 'true'">
                <WriteLinesToFile File="$(PublishDir)Delivery.dll" Lines="another file" Overwrite="true" />
              </Target>
            </Project>
            """);

        async Task<string> Terminal(string command, params string[] extra)
        {
            var run = await DotnetAsync(command, fixture, ["-c", "Release", "-tl:on", .. extra]);
            Assert.AreEqual(0, run.ExitCode, run.StandardOutput);
            Assert.IsFalse(run.StandardOutput.Contains("are proven for", StringComparison.Ordinal), "The terminal logger is in use: " + run.StandardOutput);
            return run.StandardOutput;
        }

        StringAssert.Contains(await Terminal("build"), "Delivery.dll " + Shown);
        StringAssert.Contains(await Terminal("pack"), "Delivery.dll " + Shown);
        StringAssert.Contains(await Terminal("publish"), $"publish{Path.DirectorySeparatorChar} {Shown}");
        // Nothing was verified in this run, and here another file than the proven one lies in the directory.
        Assert.DoesNotContain(Shown, await Terminal("publish", "--no-build"));
        Assert.DoesNotContain(Shown, await Terminal("publish", "-p:ChangePublished=true"));

        var console = await BuildAsync(fixture, "-c", "Release", "-v:d");
        Assert.AreEqual(0, console.ExitCode, console.StandardOutput);
        StringAssert.Contains(console.StandardOutput, "Selvage: all rules of Delivery are proven for " + fixture.AssemblyPath);
        // issue 180
        var starts = Regex.Matches(console.StandardOutput, @"(?m)^.*\s(build-verify|setup|init|any-rule)\s.*--lock ").Select(m => m.Groups[1].Value).ToList();
        CollectionAssert.AreEqual(new[] { "build-verify" }, starts, "Nothing is missing, so the tool starts once: " + console.StandardOutput);
        Assert.IsTrue(Ran(console, "SelvageSetup"));
        Assert.IsFalse(Ran(console, "SelvageDownloadsLean"), "Lean is there.");
    }

    /// <summary>What was proven is another DLL than the one behind the arrow, and the line says so.</summary>
    [TestMethod]
    [DataRow("Production")]
    [DataRow("Debug")]
    public async Task TerminalNamesTheOptimisedForm(string configuration)
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var build = await DotnetAsync("build", fixture, "-tl:on", "-c", configuration);
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "Delivery.dll (Selvage: all rules proven for the optimised form)");

        var publish = await DotnetAsync("publish", fixture, "-tl:on", "-c", configuration);
        Assert.AreNotEqual(0, publish.ExitCode, publish.StandardOutput);
        Assert.DoesNotContain("rules proven)", publish.StandardOutput);
        StringAssert.Contains(publish.StandardOutput, "SEL4024");
    }

    /// <summary>A refuted rule, a verification that was switched off, and no net11.0.</summary>
    [TestMethod]
    [DataRow("1L", "SEL2001", "-c", "Release")]
    [DataRow("0L", "SEL4020", "-c", "Release", "-p:SelvageVerifyOnBuild=false")]
    [DataRow("0L", "SEL4021", "-c", "Release", "-p:TargetFramework=net10.0")]
    [DataRow("1L", "SEL2001", "-c", "Debug")]
    [DataRow("0L", "SEL4020", "-c", "Debug", "-p:SelvageVerifyOnBuild=false")]
    public async Task TerminalNamesNoProofWhereThereIsNone(string result, string expected, params string[] arguments)
    {
        var fixture = Create(Conditional.Replace("RESULT", result, StringComparison.Ordinal));

        foreach (var command in new[] { "build", "publish" })
        {
            var run = await DotnetAsync(command, fixture, ["-tl:on", .. arguments]);

            Assert.DoesNotContain("rules proven", run.StandardOutput);
            Assert.AreNotEqual(0, run.ExitCode, run.StandardOutput);
            StringAssert.Contains(run.StandardOutput, expected);
        }
    }

    /// <summary>Adds properties at the end of the project file, so that they see what the SDK has set.</summary>
    internal static void AddProperties(Fixture fixture, string properties, string items = "")
        => File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath)
            .Replace("</Project>", $"<PropertyGroup>{properties}</PropertyGroup><ItemGroup>{items}</ItemGroup></Project>", StringComparison.Ordinal));

    /// <summary>The symbols that the compiler wrote into the PDB are the measure, for the inputs a build hands over and for those the tool asks MSBuild for.</summary>
    [TestMethod]
    [DataRow("X_A;X_B", "X_A X_B")]
    [DataRow("X_A%3BX_B", "X_A X_B")]
    [DataRow("X_A,X_B", "X_A X_B")]
    [DataRow("X_A X_B", "X_A X_B")]
    [DataRow("X_A;X_B;X_C=1", "X_A X_B")]
    [DataRow("X_A;\n      X_B\n    ", "X_A")]
    [DataRow("X_A;X_B&#9;", "X_A")]
    [DataRow("X_A;*.cs;'X_B'", "X_A")]
    [DataRow("@(Symbol)", "X_A X_B")]
    [DataRow("@(Symbol)", "X_A X_B", true)]
    [DataRow("@(Symbol->'%(Identity)_1');@(Nothing)", "X_A_1 X_B_1", true)]
    [DataRow("X_A;@(Text)", "X_A", true)]
    [DataRow(";X_A;, X_B ", "X_A X_B")]
    [DataRow("1X_A;X_B", "X_B")]
    [DataRow("\"X_A\";X_B", "X_B")]
    [DataRow("", "")]
    public async Task SymbolsAreReadAsTheCompilerGotThem(string value, string expected, bool untouched = false)
    {
        var fixture = Create("public static class Empty { }\n");
        // The SDK assigns the value again in a target and thereby resolves item lists, unless the project turns its own symbols off.
        AddProperties(fixture, $"<DisableImplicitFrameworkDefines>{untouched}</DisableImplicitFrameworkDefines><DefineConstants>$(DefineConstants);{value}</DefineConstants>",
            """<Symbol Include="X_A;X_B" /><Text Include="%40(Symbol)" />""");

        var build = await BuildAsync(fixture, "-c", "Release", "-t:CoreBuild;_SelvageCaptureCompilation");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var (captured, problem) = CompilationInputs.Read(Path.Combine(OutDir(fixture), "Delivery.compilation.txt"));
        Assert.IsNotNull(captured, problem);
        Assert.IsTrue(File.Exists(Path.ChangeExtension(fixture.AssemblyPath, ".pdb")), "Without a PDB the comparison says nothing.");

        foreach (var inputs in new[] { captured, null })
        {
            var bound = await Cli.InToolEnvironmentAsync(() => ContractProject.BindAsync(fixture.ProjectPath, "Release", null, inputs, ProjectAccess.Build, CancellationToken.None));

            Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
            Assert.IsNull(Selvage.Cli.Identity.PdbOrigin.Difference(fixture.AssemblyPath, bound.Compilation!, null));
            var read = bound.Compilation!.SyntaxTrees.First().Options.PreprocessorSymbolNames.Where(n => n.StartsWith("X_", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
            Assert.AreEqual(expected, string.Join(' ', read));
        }
    }

    /// <summary>
    /// The compiler does not define a name with a line break at it, and it defines the names of an item list. The clause below <c>#if</c>
    /// belongs to the rule of this DLL accordingly.
    /// </summary>
    [TestMethod]
    [DataRow("$(DefineConstants);\n      DRAFT\n    ", "!DRAFT", true, DisplayName = "a line of its own")]
    [DataRow("$(DefineConstants);DRAFT", "!DRAFT", false, DisplayName = "one line")]
    [DataRow("$(DefineConstants);@(Symbol)", "DRAFT", true, DisplayName = "an item list")]
    [DataRow("$(DefineConstants);@(Symbol)", "!DRAFT", false, DisplayName = "an item list, negated")]
    public async Task ClauseTheCompilerSawIsPartOfTheRule(string symbols, string condition, bool seen)
    {
        var fixture = Create("""
            using Selvage;

            public static class Discount
            {
                [Verify]
                public static int Percent(int years)
                {
                    Spec.Ensures((int r) => r >= 0);
            #if CONDITION
                    Spec.Ensures((int r) => r <= 20);
            #endif
                    return years > 10 ? 50 : 5;
                }
            }
            """.Replace("CONDITION", condition, StringComparison.Ordinal));
        AddProperties(fixture, $"<DisableImplicitFrameworkDefines>true</DisableImplicitFrameworkDefines><DefineConstants>{symbols}</DefineConstants>",
            """<Symbol Include="DRAFT" />""");
        var outDir = fixture.NewOut();

        var build = await BuildAsync(fixture, "-c", "Release");
        var run = await fixture.RunAsync("verify", outDir);

        foreach (var (exitCode, output, results) in new[] { (build.ExitCode, build.StandardOutput, OutDir(fixture)), (run.ExitCode, run.ToString(), outDir) })
        {
            var result = E2E.ReadResult(results).Results.Single();
            Assert.AreEqual(seen ? ResultStatus.Refuted : ResultStatus.Proven, result.Status, result.Reason);
            Assert.AreEqual(!seen, exitCode == 0, output);
            Assert.AreEqual(seen, output.Contains(Codes.Refuted, StringComparison.Ordinal), output);
        }

        if (seen)
        {
            StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(10,", "The violated clause is the one that was not read before.");
        }
    }

    /// <summary>
    /// A project proven with an earlier version has the library of that version: without the program model as in 1.0.0,
    /// or with all files but another content. The next build brings it up to date, and the one after it has nothing to do.
    /// </summary>
    // issue 450: two methods, because each compiles the library and they can run in different processes
    [TestMethod]
    public Task LibraryWithoutAModuleIsRenewedByTheBuild() => LibraryOfAnEarlierVersionIsRenewedAsync(complete: false);

    [TestMethod]
    public Task LibraryWithAnotherModuleIsRenewedByTheBuild() => LibraryOfAnEarlierVersionIsRenewedAsync(complete: true);

    private static async Task LibraryOfAnEarlierVersionIsRenewedAsync(bool complete)
    {
        var fixture = Create("""
            using Selvage;

            public sealed class Account
            {
                private long _balance;

                [Verify]
                public void Clear()
                {
                    Spec.Ensures(() => _balance == 0L);
                    _balance = 0L;
                }
            }
            """);
        var earlier = E2E.NewLibrary();
        if (complete)
        {
            File.AppendAllText(Path.Combine(earlier, "Selvage", "Expr.lean"), "\n-- Of an earlier version.\n");
        }
        else
        {
            Directory.Delete(Path.Combine(earlier, "Selvage", "Program"), recursive: true);
            File.Delete(Path.Combine(earlier, "Selvage", "Program.lean"));
            var root = Path.Combine(earlier, "Selvage.lean");
            File.WriteAllLines(root, File.ReadAllLines(root).Where(l => !l.StartsWith("import Selvage.Program", StringComparison.Ordinal)));
        }

        var proofs = Path.Combine(fixture.Directory, "proofs");
        var init = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Delivery", "--lock", E2E.LockPath, "--library", earlier);
        Assert.AreEqual(0, init.ExitCode, init.ToString());

        var package = AsPackage(fixture, proofs);
        File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.targets"), """
            <Project>
              <Target Name="BeforeInit" BeforeTargets="SelvageInit"><Message Importance="high" Text="Hook before SelvageInit" /></Target>
              <Target Name="AfterInit" AfterTargets="SelvageInit"><Message Importance="high" Text="Hook after SelvageInit" /></Target>
            </Project>
            """);

        var build = await BuildAsync(fixture, "-c", "Release", "-v:d");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(OutDir(fixture)).Results.Single().Status);
        Assert.IsTrue(ProofWorkspace.HasLibrary(proofs, Path.Combine(package, "lean")));
        StringAssert.Contains(build.StandardOutput, "Building the Lean library");
        Assert.IsTrue(Ran(build, "SelvagePreparesLeanLibrary"));
        var order = new[] { "Hook before SelvageInit", "Building the Lean library", "Hook after SelvageInit" }.Select(t => build.StandardOutput.IndexOf(t, StringComparison.Ordinal)).ToList();
        CollectionAssert.DoesNotContain(order, -1);
        CollectionAssert.AreEqual(order.Order().ToList(), order, "A target hooked to the name runs on its side of the step.");

        var again = await BuildAsync(fixture, "-c", "Release", "-v:d");
        Assert.IsFalse(Ran(again, "SelvagePreparesLeanLibrary"));
        Assert.AreEqual(0, again.ExitCode, again.StandardOutput);
        Assert.DoesNotContain("Building the Lean library", again.StandardOutput);
    }

    /// <summary>
    /// The targets and the tool find the library of their own version next to themselves, as in the package. Returns the directory of the package.
    /// <paramref name="compiled"/> is for a test that is not about the first build: the proof package is there already, if the run has prepared one.
    /// </summary>
    private static string AsPackage(Fixture fixture, string proofs, bool compiled = false)
    {
        if (compiled && E2E.CompiledLibrary is { } library)
        {
            E2E.CopyTree(library, proofs, _ => true);
        }

        var project = File.ReadAllText(fixture.ProjectPath);
        var package = project.Split("<Import Project=\"")[1].Split("/Sdk/Sdk.props")[0];
        E2E.CopyTree(AppContext.BaseDirectory, Path.Combine(package, "tools"), _ => true);
        E2E.CopyTree(E2E.NewLibrary(), Path.Combine(package, "lean"), _ => true);
        File.WriteAllText(fixture.ProjectPath, project
            .Replace(Path.Combine(AppContext.BaseDirectory, "selvage.dll"), Path.Combine(package, "tools", "selvage.dll"), StringComparison.Ordinal)
            .Replace($"<SelvageProofs>{E2E.ProofRoot}</SelvageProofs>", $"<SelvageProofs>{proofs}</SelvageProofs>", StringComparison.Ordinal));
        return package;
    }

    /// <summary>The first Release build of a project creates its Lean package, whatever the project is called. A false rule stays refuted at its line.</summary>
    [TestMethod]
    [DataRow("my-app", true)]
    [DataRow("my-app", false)]
    [DataRow("1st app", true)]
    [DataRow("Lean.Tools", true)]
    public async Task ProjectIsVerifiedWhateverItIsCalled(string name, bool holds)
    {
        var fixture = Create($$"""
            using Selvage;

            public static class Hyphen
            {
                [Verify]
                public static int Same(int x)
                {
                    Spec.Ensures((int r) => r == x);
                    return {{(holds ? "x" : "0")}};
                }
            }
            """, name: name);
        var proofs = Path.Combine(fixture.Directory, "proofs");
        AsPackage(fixture, proofs);

        var build = await BuildAsync(fixture, "-c", "Release");

        var result = E2E.ReadResult(OutDir(fixture)).Results.Single();
        Assert.AreEqual(name, result.Subject!.AssemblyName);
        Assert.IsTrue(File.Exists(Path.Combine(proofs, "lakefile.toml")), "The build created the package.");
        if (holds)
        {
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
            Assert.AreEqual(ResultStatus.Proven, result.Status, result.Reason);
        }
        else
        {
            Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
            Assert.AreEqual(ResultStatus.Refuted, result.Status, result.Reason);
            StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(9,9): error SEL2001: Method Same is refuted. Input (x = ");
        }
    }

    /// <summary>A handwritten rule next to the one a source generator adds.</summary>
    internal const string First = """
        using Selvage;

        public static class First
        {
            [Verify]
            public static bool Same(bool b)
            {
                Spec.Ensures((bool r) => r == b);
                return b;
            }
        }
        """;

    /// <summary>A generator that adds <c>Second.Flip</c> with this return expression in line 9.</summary>
    internal static string Generator(string returns)
    {
        var generated = $$"""
            using Selvage;

            public static class Second
            {
                [Verify]
                public static bool Flip(bool b)
                {
                    Spec.Ensures((bool r) => r == !b);
                    return {{returns}};
                }
            }
            """.ReplaceLineEndings("\n");
        return Generator("Second.g.cs", SymbolDisplay.FormatLiteral(generated, quote: true));
    }

    /// <summary>A generator that adds one file. The text is an expression: a string, which becomes UTF-8 with a byte order mark, or a SourceText with another encoding.</summary>
    internal static string Generator(string file, string text, string assembly = "Rules")
    {
        var source = $$"""
            [Microsoft.CodeAnalysis.Generator]
            public sealed class Rules : Microsoft.CodeAnalysis.IIncrementalGenerator
            {
                public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context)
                    => context.RegisterPostInitializationOutput(c => c.AddSource("{{file}}", {{text}}));
            }
            """;
        return CompiledGenerator(source, assembly);
    }

    /// <summary>A generator that adds the text of an additional file under this name.</summary>
    internal static string GeneratorOf(string additionalFile, string name) => CompiledGenerator($$"""
        [Microsoft.CodeAnalysis.Generator]
        public sealed class Rules : Microsoft.CodeAnalysis.IIncrementalGenerator
        {
            public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context)
                => context.RegisterSourceOutput(context.AdditionalTextsProvider, (c, f) =>
                {
                    if (f.Path.EndsWith("{{Path.GetFileName(additionalFile)}}"))
                    {
                        c.AddSource("{{name}}", f.GetText()!.ToString());
                    }
                });
        }
        """);

    internal static string CompiledGenerator(string source, string assembly = "Rules")
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { typeof(object).Assembly.Location, Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "netstandard.dll"), typeof(ISymbol).Assembly.Location };
        var library = Path.Combine(E2E.NewDirectory("generator"), assembly + ".dll");
        var emit = CSharpCompilation.Create(assembly, [CSharpSyntaxTree.ParseText(source)], references.Select(r => MetadataReference.CreateFromFile(r)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(library);
        Assert.IsTrue(emit.Success, string.Join("\n", emit.Diagnostics));
        return library;
    }

    private static Fixture WithGenerator(string returns)
    {
        var fixture = Create(First);
        SetGenerator(fixture, returns);
        return fixture;
    }

    internal static void SetGenerator(Fixture fixture, string returns) => UseGenerator(fixture, Generator(returns));

    internal static void UseGenerator(Fixture fixture, string library)
    {
        var project = File.ReadAllText(fixture.ProjectPath);
        var start = project.IndexOf("<ItemGroup Label=\"generator\">", StringComparison.Ordinal);
        project = start < 0 ? project[..project.LastIndexOf("</Project>", StringComparison.Ordinal)] : project[..start];
        File.WriteAllText(fixture.ProjectPath, project + $"<ItemGroup Label=\"generator\"><Analyzer Include=\"{library}\" /></ItemGroup></Project>");
    }

    [TestMethod]
    public async Task RulesOfASourceGeneratorAreCheckedInTheBuild()
    {
        var fixture = WithGenerator("b");

        var wrong = await BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, wrong.ExitCode, wrong.StandardOutput);
        var results = E2E.ReadResult(OutDir(fixture)).Results;
        CollectionAssert.AreEquivalent(new[] { "Same", "Flip" }, results.Select(r => r.Title).ToList());
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r.Title == "Same").Status);
        var flip = results.Single(r => r.Title == "Flip");
        Assert.AreEqual(ResultStatus.Refuted, flip.Status, flip.Reason);
        StringAssert.Contains(wrong.StandardOutput, "Input (b = false)");
        StringAssert.Contains(wrong.StandardOutput, "Second.g.cs(9,", "The return statement in the generated file.");

        SetGenerator(fixture, "!b");
        var right = await BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(0, right.ExitCode, right.StandardOutput);
        results = E2E.ReadResult(OutDir(fixture)).Results;
        Assert.HasCount(2, results);
        Assert.IsTrue(results.All(r => r.Status == ResultStatus.Proven && r.Subject!.AssemblySha256 == Hashing.Sha256File(fixture.AssemblyPath)));
    }

    /// <summary>
    /// The compiler has the text of a generator and writes the file in the encoding the generator chose (issue 240). In every row the DLL returns
    /// exactly the constant that the rule forbids. ASCII writes the question mark for it, so the file does not show that anything is missing.
    /// </summary>
    [TestMethod]
    [DataRow("GetEncoding(28591)", "§", "without a byte order mark")]
    [DataRow("GetEncoding(28591)", "Â§", "without a byte order mark")]
    [DataRow("ASCII", "§", "without a byte order mark")]
    [DataRow("UTF8", "\\uD800", "has the character U+FFFD (line 1, column 62)")]
    [DataRow("UTF8", "§", null)]
    [DataRow("Unicode", "§", null)]
    public async Task ConstantOfASourceGeneratorIsReadAsItWasCompiled(string encoding, string value, string? unknown)
    {
        var fixture = Create($$"""
            using Selvage;

            public static class Text
            {
                [Verify]
                public static string Separator(bool wide)
                {
                    Spec.Ensures((string r) => r != Signs.Paragraph);

                    return wide ? "{{value}}" : ";";
                }
            }
            """);
        // The generator has the character itself in its text, also where C# would need an escape sequence to keep it in a file.
        var text = $"\"public static class Signs {{ public const string Paragraph = \\\"{value}\\\"; }}\"";
        UseGenerator(fixture, Generator("Signs.cs", $"Microsoft.CodeAnalysis.Text.SourceText.From({text}, System.Text.Encoding.{encoding})"));

        var build = await BuildAsync(fixture, "-c", "Release");
        var run = await fixture.RunAsync("verify", fixture.NewOut());

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(unknown is null ? ExitCodes.Refuted : ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        foreach (var output in new[] { build.StandardOutput, run.All })
        {
            if (unknown is null)
            {
                StringAssert.Contains(output, Codes.Refuted);
                Assert.DoesNotContain(Codes.CatalogInvalid, output);
            }
            else
            {
                StringAssert.Contains(output, $"{Codes.CatalogInvalid}: '");
                StringAssert.Contains(output, $"Signs.cs' was written by a source generator");
                StringAssert.Contains(output, unknown);
            }
        }

        Assert.AreEqual(unknown is null, build.StandardOutput.Contains($"{fixture.SourcePath}(10,", StringComparison.Ordinal), "The place is that of the return.");
    }

    [TestMethod]
    public async Task ImportBeforeTheSdkKeepsEverythingInTheIntermediateDirectory()
    {
        // As in eng/build/Product.props: the SDK has not set IntermediateOutputPath yet when the target is imported.
        var fixture = WithGenerator("!b");
        var project = File.ReadAllText(fixture.ProjectPath);
        var sdk = System.Text.RegularExpressions.Regex.Match(project, "Import Project=\"(.*)/Sdk/Sdk.props\"").Groups[1].Value;
        File.WriteAllText(fixture.ProjectPath, project.Replace("<ItemGroup>\n    <Compile", $"<Import Project=\"{sdk}/targets/Selvage.Build.targets\" />\n  <ItemGroup>\n    <Compile"));
        StringAssert.Contains(File.ReadAllText(fixture.ProjectPath), "Selvage.Build.targets");

        var build = await BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.HasCount(2, E2E.ReadResult(OutDir(fixture)).Results);
        Assert.IsEmpty(Directory.EnumerateFileSystemEntries(fixture.Directory, "selvage-generated*").ToList());
    }

    [TestMethod]
    public async Task RulesOfASourceGeneratorAreCheckedByTheTool()
    {
        var fixture = WithGenerator("b");
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(2, E2E.ReadResult(outDir).Results);
        Assert.AreEqual(ResultStatus.Refuted, E2E.ReadResult(outDir).Results.Single(r => r.Title == "Flip").Status);
    }

    [TestMethod]
    public async Task CompilerInputsWithoutTheGeneratedSourceAreRejected()
    {
        var fixture = WithGenerator("!b");
        var build = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var file = Path.Combine(OutDir(fixture), "Delivery.compilation.txt");
        var lines = File.ReadAllLines(file);
        var complete = await fixture.RunAsync("check", OutDir(fixture), "--compilation", file);
        Assert.AreEqual(0, complete.ExitCode, complete.ToString());
        File.WriteAllLines(file, lines.Where(l => !l.EndsWith("Second.g.cs", StringComparison.Ordinal)));

        var incomplete = await fixture.RunAsync("verify", fixture.NewOut(), "--compilation", file);

        Assert.AreEqual(ExitCodes.TechnicalError, incomplete.ExitCode, incomplete.ToString());
        StringAssert.Contains(incomplete.Out, Codes.CatalogInvalid);
        StringAssert.Contains(incomplete.Out, "Flip");
    }

    [TestMethod]
    public async Task RuleWrittenAsAChainStopsTheBuildAtItsLine()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal) + """


            public static class Rules
            {
                public static readonly Selvage.Contracts.IRule Wrong = Selvage.Contracts.Verify.For<long, long>(Delivery.Value).Rule("W01").Ensures((x, r) => r == x);
            }
            """);

        var build = await BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(19,60): error SEL1017");
        Assert.DoesNotContain(Codes.ToolFailure, build.StandardOutput, "The diagnostic keeps its own code and place.");
        Assert.DoesNotContain("are proven", build.StandardOutput);
    }

    [TestMethod]
    public async Task OnlyAFreshProofOfThisBuildCounts()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        async Task Rejected(string property, string code)
        {
            var build = await BuildAsync(fixture, "-c", "Release", property);
            Assert.AreNotEqual(0, build.ExitCode, property + build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "error " + code);
            Assert.IsFalse(build.StandardOutput.Contains("are proven", StringComparison.Ordinal), build.StandardOutput);
        }

        async Task AllRejected()
        {
            foreach (var value in new[] { "--help", "-h", "0", "86401", "1 --help", "abc" })
            {
                await Rejected("-p:SelvageTimeoutSeconds=" + value, value == "86401" ? "SEL4000" : Codes.InvalidArguments);
            }

            await Rejected("-p:SelvageHintSeconds=0", Codes.InvalidArguments);
            await Rejected("-p:SelvageHintSeconds=1 --help", Codes.InvalidArguments);
            await Rejected("-p:SelvageProfile=../x", Codes.InvalidArguments);
            // A command that ends with success and has checked nothing.
            await Rejected("-p:SelvageCommand=echo", "SEL4023");
        }

        await AllRejected();
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(OutDir(fixture)), "result.json")));

        var valid = await BuildAsync(fixture, "-c", "Release", "-p:SelvageTimeoutSeconds=300");
        Assert.AreEqual(0, valid.ExitCode, valid.StandardOutput);
        StringAssert.Contains(valid.StandardOutput, "are proven");
        Assert.IsTrue(E2E.ReadResult(OutDir(fixture)).Released);

        // The success of the earlier build lies in the output directory and changes nothing.
        await AllRejected();
    }

    [TestMethod]
    public async Task CheckedArithmeticOfTheBuildAppliesToTheContract()
    {
        var fixture = Create("""
            using Selvage;
            public static class Delivery
            {
                [Verify]
                public static long Twice(long x)
                {
                    Spec.Requires(x >= 0L && x <= 1000L);
                    Spec.Ensures((long r) => r == x + x);
                    return x + x;
                }
            }
            """);
        var ir = Path.Combine(E2E.ProfileDirectory(OutDir(fixture)), "contract.ir.json");

        var plain = await BuildAsync(fixture, "-c", "Release");
        var wrapping = File.ReadAllText(ir);
        var strict = await BuildAsync(fixture, "-c", "Release", "-p:CheckForOverflowUnderflow=true");

        // Both the DLL and the contract follow the property. Without it both wrap around, and the proof is one about wrapping arithmetic.
        Assert.AreEqual(0, plain.ExitCode, plain.StandardOutput);
        Assert.AreEqual(0, strict.ExitCode, strict.StandardOutput);
        Assert.AreNotEqual(wrapping, File.ReadAllText(ir));
    }

    /// <summary>
    /// MSBuild knows more words for true than one, and the compiler gets the same switch for each. The sum in the clause then has no value
    /// for the greatest number; read as wrapping arithmetic, the rule would hold.
    /// </summary>
    [TestMethod]
    [DataRow("on", true)]
    [DataRow("off", false)]
    [DataRow("@(Flag)", true)]
    [DataRow("@(Nothing)", false)]
    public async Task CheckedArithmeticIsReadAsMSBuildReadsIt(string value, bool isChecked)
    {
        var fixture = Create("""
            using Selvage;

            public static class Delivery
            {
                [Verify]
                public static int Next(int a)
                {
                    Spec.Ensures((int r) => r == a + 1);
                    return unchecked(a + 1);
                }
            }
            """);
        AddProperties(fixture, $"<CheckForOverflowUnderflow>{value}</CheckForOverflowUnderflow>", """<Flag Include="true" />""");
        var outDir = fixture.NewOut();

        var build = await BuildAsync(fixture, "-c", "Release");
        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(!isChecked, build.ExitCode == 0, build.StandardOutput);
        Assert.AreEqual(isChecked ? ExitCodes.Refuted : 0, run.ExitCode, run.ToString());
        foreach (var results in new[] { OutDir(fixture), outDir })
        {
            var result = E2E.ReadResult(results).Results.Single();
            Assert.AreEqual(isChecked ? ResultStatus.Refuted : ResultStatus.Proven, result.Status, result.Reason);
        }
    }

    [TestMethod]
    [DataRow("Release")]
    [DataRow("Debug")]
    [DataRow("Production")]
    public async Task BuildWithoutVerificationFailsInEveryConfiguration(string configuration)
    {
        var fixture = Create(Conditional.Replace("RESULT", "5L", StringComparison.Ordinal));

        foreach (var property in new[] { "-p:SelvageVerifyOnBuild=false", "-p:SelvageTargetFramework=net10.0" })
        {
            var switchedOff = await BuildAsync(fixture, "-c", configuration, property);
            Assert.AreNotEqual(0, switchedOff.ExitCode, switchedOff.StandardOutput);
            StringAssert.Contains(switchedOff.StandardOutput, $"error SEL4020: Selvage: the verification of this {configuration} build was switched off");
        }

        var formerGuard = await BuildAsync(fixture, "-c", configuration, "-p:SELVAGE_INNER=1");
        StringAssert.Contains(formerGuard.StandardOutput, "error SEL2001", "No property makes the build believe that it is an inner one.");
    }

    /// <summary>Without a PDB nothing shows that the DLL comes from the sources that were read (issue 239). The build says so before it looks for Lean.</summary>
    [TestMethod]
    [DataRow("-p:DebugType=none")]
    [DataRow("-p:DebugType=")]
    [DataRow("-p:DebugSymbols=false")]
    public async Task ReleaseBuildWithoutAPdbIsRefusedAndTheOptimisedFormHasOne(string property)
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        // The tool that would look for Lean is not there. If the build called it first, this would be SEL4000.
        var release = await BuildAsync(fixture, "-c", "Release", property, "-p:SelvageCommand=no-such-tool");
        Assert.AreNotEqual(0, release.ExitCode, release.StandardOutput);
        StringAssert.Contains(release.StandardOutput, $"error {Codes.SourceMismatch}: Selvage: this build writes no portable PDB (DebugType is '");
        Assert.IsFalse(Directory.Exists(E2E.ProfileDirectory(OutDir(fixture))), "There is no receipt.");

        var debug = await BuildAsync(fixture, "-c", "Debug", property);
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
        StringAssert.Contains(debug.StandardOutput, "are proven for the optimised form");
    }

    /// <summary>A response file and a PDB that is not copied are not seen by the build itself. The verifier refuses the DLL.</summary>
    [TestMethod]
    [DataRow("<CompilerResponseFile>compiler.rsp</CompilerResponseFile>", DisplayName = "the response file switches it off")]
    [DataRow("<CopyOutputSymbolsToOutputDirectory>false</CopyOutputSymbolsToOutputDirectory>", DisplayName = "the PDB stays in obj")]
    public async Task DllWithoutAPdbIsRefusedByTheVerifier(string property)
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        AddProperties(fixture, property);
        File.WriteAllText(Path.Combine(fixture.Directory, "compiler.rsp"), "/debug-\n");

        var build = await BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"error {Codes.SourceMismatch}: The DLL '{fixture.AssemblyPath}' does not come from the project as it was read: there is no portable PDB of it next to it or inside it");
        Assert.IsFalse(File.Exists(Receipt(fixture)));
    }

    [TestMethod]
    public async Task PdbInsideTheDllOrLeftOutOfAPublishIsEnough()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var embedded = await BuildAsync(fixture, "-c", "Release", "-p:DebugType=embedded");
        Assert.AreEqual(0, embedded.ExitCode, embedded.StandardOutput);
        Assert.IsFalse(File.Exists(Path.ChangeExtension(fixture.AssemblyPath, ".pdb")));
        StringAssert.EndsWith(File.ReadAllText(Receipt(fixture)).TrimEnd(), Hashing.Sha256File(fixture.AssemblyPath));

        var published = E2E.NewDirectory("published");
        var publish = await DotnetAsync("publish", fixture, "-c", "Release", "-p:CopyOutputSymbolsToPublishDirectory=false", "-o", published);
        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        Assert.IsTrue(File.Exists(Path.Combine(published, "Delivery.dll")));
        Assert.IsEmpty(Directory.GetFiles(published, "*.pdb"));
    }

    private static string Skill(string root, string assistant) => Path.Combine(root, assistant, "skills", "selvage", "SKILL.md");

    [TestMethod]
    [DataRow("directory", DisplayName = "a clone, where .git is a directory")]
    [DataRow("file", DisplayName = "a worktree, where .git is a file")]
    [DataRow("none", DisplayName = "no Git repository")]
    public async Task BuildPutsTheSkillAtTheRootOfTheRepository(string git)
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        // The project moves one level down, so that the root of the repository is another directory.
        var root = E2E.NewDirectory("repository");
        var directory = Path.Combine(root, "src");
        E2E.CopyTree(fixture.Directory, directory, _ => true);
        if (git == "directory")
        {
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/main\n");
        }
        else if (git == "file")
        {
            File.WriteAllText(Path.Combine(root, ".git"), "gitdir: elsewhere\n");
        }

        var expected = git == "none" ? directory : root;
        var build = await ProcessRunner.RunAsync("dotnet", ["build", Path.Combine(directory, Path.GetFileName(fixture.ProjectPath)), "-nologo", "-v:m"],
            directory, TimeSpan.FromMinutes(10), new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" });

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "wrote the skill for AI assistants");
        var source = File.ReadAllText(Path.Combine(E2E.RepoRoot, "pack", "skills", "selvage", "SKILL.md"));
        foreach (var assistant in new[] { ".claude", ".agents" })
        {
            Assert.AreEqual(source, File.ReadAllText(Skill(expected, assistant)));
        }

        Assert.HasCount(2, Directory.GetFiles(root, "SKILL.md", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
    }

    /// <summary>What decides whether a copy is older has its tests in Selvage.Tests (SkillTests), without the prover.</summary>
    // issue 222
    [TestMethod]
    [DataRow("Debug")]
    [DataRow("Release")]
    public async Task BuildReplacesTheSkillOfAnEarlierVersionOnceAndCompilesNoSecondTime(string configuration)
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        string[] copies = [Skill(fixture.Directory, ".claude"), Skill(fixture.Directory, ".agents")];
        foreach (var copy in copies)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllText(copy, "# Writing code with Selvage\n\nAll diagnostics and limits: https://github.com/simon-ai-labs/selvage\n");
        }

        var build = await BuildAsync(fixture, "-c", configuration, "-v:d");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "are proven for");
        StringAssert.Contains(build.StandardOutput, "Task \"Csc\"");
        var source = File.ReadAllText(Path.Combine(E2E.RepoRoot, "pack", "skills", "selvage", "SKILL.md"));
        foreach (var copy in copies)
        {
            Assert.AreEqual(source, File.ReadAllText(copy));
            StringAssert.Contains(build.StandardOutput, $"Selvage: updated the skill for AI assistants in {copy}. Commit it with the project.");
        }

        var again = await BuildAsync(fixture, "-c", configuration, "-v:d");
        Assert.AreEqual(0, again.ExitCode, again.StandardOutput);
        Assert.DoesNotContain("the skill for AI assistants", again.StandardOutput);
        Assert.IsTrue(copies.All(c => File.ReadAllText(c) == source));
        Assert.DoesNotContain("Task \"Csc\"", again.StandardOutput, "The compiler does not run again (issue 186).");
    }

    [TestMethod]
    public async Task SkillThatCannotBeWrittenIsAWarningAndChangesNoResult()
    {
        foreach (var (value, proven) in new[] { ("0L", true), ("5L", false) })
        {
            var fixture = Create(Conditional.Replace("RESULT", value, StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(fixture.Directory, ".claude"), "a file where the directory should be");

            var build = await BuildAsync(fixture, "-c", "Release");

            StringAssert.Contains(build.StandardOutput, "warning MSB");
            Assert.AreEqual(proven, build.ExitCode == 0, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, proven ? "are proven" : "error SEL2001");
        }
    }

    [TestMethod]
    public async Task FrameworkWithoutEvidenceIsStated()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var other = await BuildAsync(fixture, "-c", "Debug", "-p:SelvageTargetFramework=net10.0");
        StringAssert.Contains(other.StandardOutput, "warning SEL1102");
        StringAssert.Contains(other.StandardOutput, "error SEL4020", "The packages do not leave it at that.");

        var debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.IsFalse(debug.StandardOutput.Contains("SEL1102", StringComparison.Ordinal), debug.StandardOutput);

        // issue 158
        var multi = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal),
            framework: "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>");

        static void WarnsForTen(ProcessResult result)
        {
            Assert.AreEqual(0, result.ExitCode, result.StandardOutput);
            var warnings = result.StandardOutput.Split('\n').Where(line => line.Contains("warning SEL1102", StringComparison.Ordinal)).ToList();
            Assert.IsNotEmpty(warnings, result.StandardOutput);
            Assert.IsTrue(warnings.All(line => line.Contains("no evidence for net10.0", StringComparison.Ordinal)), result.StandardOutput);
        }

        WarnsForTen(await BuildAsync(multi, "-c", "Release"));
        WarnsForTen(await DotnetAsync("pack", multi, "-c", "Release", "--no-build"));
        WarnsForTen(await DotnetAsync("publish", multi, "-c", "Release", "--no-build", "-f", "net10.0"));
        var verified = await DotnetAsync("publish", multi, "-c", "Release", "--no-build", "-f", "net11.0");
        Assert.AreEqual(0, verified.ExitCode, verified.StandardOutput);
        Assert.DoesNotContain("SEL1102", verified.StandardOutput);
        WarnsForTen(await BuildAsync(multi, "-c", "Debug"));
    }

    [TestMethod]
    public async Task BuildWithoutLockNamesTheMissingProperty()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var build = await BuildAsync(fixture, "-c", "Release", "-p:SelvageLock=");
        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"error {Codes.ToolchainMismatch}: SelvageLock is not set");
    }

    [TestMethod]
    public async Task VerifyBuildsAProjectOfTheSdkWithoutStartingItself()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.IsTrue(File.Exists(fixture.AssemblyPath));
        Assert.IsFalse(Directory.Exists(OutDir(fixture)), "The build of the tool runs no verification of its own.");
    }

    // issue 563
    [TestMethod]
    public async Task OutputOfAProjectWithTheSdkHoldsNothingOfTheContracts()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var build = await BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "Selvage: all rules of Delivery are proven");
        Assert.IsTrue(File.Exists(fixture.AssemblyPath));
        var files = Directory.EnumerateFiles(Path.Combine(fixture.Directory, "bin"), "Selvage.Contracts.*", SearchOption.AllDirectories).ToList();
        Assert.IsEmpty(files, "The built DLL does not use the contracts: " + string.Join(", ", files));
    }

    /// <summary>
    /// A project as 'dotnet add package Selvage.Build' leaves it: its own SDK, and the two files that NuGet imports
    /// from the package before and after the project file.
    /// </summary>
    internal static Fixture CreateWithPackage(string source, string sdk = "Microsoft.NET.Sdk", string framework = "<TargetFramework>net11.0</TargetFramework>")
    {
        var package = E2E.NewDirectory("package");
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "nuget"), Path.Combine(package, "build"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "build"), Path.Combine(package, "targets"), _ => true);
        Directory.CreateDirectory(Path.Combine(package, "contracts"));
        File.Copy(E2E.ContractsDll, Path.Combine(package, "contracts", "Selvage.Contracts.dll"));
        File.Copy(Path.ChangeExtension(E2E.ContractsDll, ".xml"), Path.Combine(package, "contracts", "Selvage.Contracts.xml"));
        var fixture = Fixture.Create("Delivery", source);
        File.WriteAllText(fixture.ProjectPath, $"""
            <Project>
              <Import Project="Sdk.props" Sdk="{sdk}" />
              <Import Project="{package}/build/Selvage.Build.props" />
              <PropertyGroup>
                {framework}
                <ImplicitUsings>enable</ImplicitUsings>
                <SelvageCommand>dotnet exec --roll-forward LatestMajor "{Path.Combine(AppContext.BaseDirectory, "selvage.dll")}"</SelvageCommand>
                <SelvageLock>{E2E.LockPath}</SelvageLock>
                <SelvageProofs>{E2E.ProofRoot}</SelvageProofs>
              </PropertyGroup>
              <Import Project="Sdk.targets" Sdk="{sdk}" />
              <Import Project="{package}/build/Selvage.Build.targets" />
            </Project>
            """);
        return fixture;
    }

    /// <summary>NuGet writes the import of the targets into this file, which the SDK reads in the middle of its own targets.</summary>
    internal static Fixture ImportAsNuGetDoes(Fixture fixture)
    {
        var project = File.ReadAllText(fixture.ProjectPath);
        var import = Regex.Match(project, "<Import Project=\"[^\"]*Selvage.Build.targets\" />").Value;
        StringAssert.Contains(import, "Selvage.Build.targets");
        File.WriteAllText(fixture.ProjectPath, project.Replace(import, "", StringComparison.Ordinal));
        Directory.CreateDirectory(Path.Combine(fixture.Directory, "obj"));
        File.WriteAllText(Path.Combine(fixture.Directory, "obj", Path.GetFileName(fixture.ProjectPath) + ".selvage.g.targets"), $"<Project>{import}</Project>");
        return fixture;
    }

    [TestMethod]
    [DataRow("Microsoft.NET.Sdk", "")]
    [DataRow("Microsoft.NET.Sdk", "Console.WriteLine(Delivery.Value(1L));")]
    [DataRow("Microsoft.NET.Sdk.Web", "var app = WebApplication.Create(args); app.MapGet(\"/\", () => Delivery.Value(1L)); app.Run();")]
    public async Task PackageVerifiesLibrariesProgramsAndWebProjects(string sdk, string program)
    {
        foreach (var (value, proven) in new[] { ("0L", true), ("1L", false) })
        {
            var fixture = CreateWithPackage(Conditional.Replace("RESULT", value, StringComparison.Ordinal), sdk);
            if (program.Length > 0)
            {
                File.WriteAllText(Path.Combine(fixture.Directory, "Program.cs"), program);
            }

            var build = await BuildAsync(fixture, program.Length > 0 ? ["-c", "Release", "-p:OutputType=Exe"] : ["-c", "Release"]);

            Assert.AreEqual(proven, build.ExitCode == 0, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, proven ? "Selvage: all rules of Delivery are proven" : "error SEL2001");
            Assert.IsEmpty(Directory.EnumerateFiles(Path.Combine(fixture.Directory, "bin"), "Selvage.Contracts.*", SearchOption.AllDirectories), "Nothing of Selvage is delivered.");
            if (proven && sdk == "Microsoft.NET.Sdk.Web")
            {
                Assert.IsTrue(File.Exists(Path.Join(fixture.Directory, ProofIndex.FileName)));
                var published = fixture.NewOut();
                var publish = await DotnetAsync("publish", fixture, "-c", "Release", "-p:OutputType=Exe", "-o", published);
                Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
                Assert.IsEmpty(Directory.GetFiles(published, ProofIndex.FileName, SearchOption.AllDirectories));
            }
        }
    }

    /// <summary>The names of the two files that make up Roslyn, in the packages and in the build output.</summary>
    private static readonly string[] Roslyn = ["Microsoft.CodeAnalysis.CSharp.dll", "Microsoft.CodeAnalysis.dll"];

    /// <summary>
    /// The three packages with the tool, packed here from this checkout: Roslyn lies in them as IL and with native code for Windows and Linux on x64, and
    /// nothing else has native code. The .NET host takes the file of its platform and, where there is none, as on a Mac, the IL (ADR-15).
    /// </summary>
    [TestMethod]
    public async Task PackagesHoldRoslynPrecompiledForWindowsAndLinux()
    {
        string[] platforms = ["win-x64", "linux-x64"];
        CollectionAssert.IsSubsetOf(platforms, E2E.ReadJson(E2E.LockPath)["leanArchives"]!.AsObject().Select(p => p.Key).ToList());
        var tool = "";
        foreach (var (project, directory) in new[] { ("pack/Selvage.Build", "tools"), ("pack/Selvage.Sdk", "tools"), ("src/Selvage.Cli", "tools/net11.0/any") })
        {
            var output = E2E.NewDirectory("packages");
            var pack = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["pack", project, "-c", "Release", "-o", output, "-nologo", "-v:m"], E2E.RepoRoot, TimeSpan.FromMinutes(20),
                new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" }));
            Assert.AreEqual(0, pack.ExitCode, pack.StandardOutput + pack.StandardError);
            var package = E2E.NewDirectory("package");
            System.IO.Compression.ZipFile.ExtractToDirectory(Directory.GetFiles(output, "*.nupkg").Single(), package);
            Directory.Delete(output, recursive: true);
            tool = Path.Combine(package, directory);

            var expected = platforms.SelectMany(platform => Roslyn.Select(file => (Path: $"runtimes/{platform}/lib/net10.0/{file}", Platform: platform, File: file))).ToList();
            var named = E2E.ReadJson(Path.Combine(tool, "selvage.deps.json"))["targets"]!.AsObject().Single().Value!.AsObject()
                .SelectMany(library => library.Value!["runtimeTargets"]?.AsObject().Select(f => $"{f.Value!["rid"]} {f.Value["assetType"]} {f.Key}") ?? []).ToList();
            CollectionAssert.AreEquivalent(expected.Select(e => $"{e.Platform} runtime {e.Path}").ToList(), named, project);
            CollectionAssert.AreEquivalent(expected.Select(e => Path.GetFullPath(Path.Combine(tool, e.Path))).ToList(),
                Directory.GetFiles(package, "*.dll", SearchOption.AllDirectories).Where(f => Image(f).Native).ToList(), project);
            foreach (var (path, platform, file) in expected)
            {
                var precompiled = Image(Path.Combine(tool, path));
                Assert.AreEqual(Image(Path.Combine(tool, file)).Mvid, precompiled.Mvid, path);
                // The runtime tells the operating systems apart by the machine: 0x7B79 stands for Linux (IMAGE_FILE_MACHINE_NATIVE_OS_OVERRIDE), Windows changes nothing.
                Assert.AreEqual(platform == "linux-x64" ? 0x8664 ^ 0x7B79 : 0x8664, precompiled.Machine, path);
            }
        }

        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var ir = Path.Combine(fixture.Directory, "contract.ir.json");
        Assert.AreEqual(0, (await Cli.RunAsync("bind", "--contracts", fixture.ProjectPath, "--out", ir)).ExitCode);
        var own = (OperatingSystem.IsWindows() ? "win-" : "linux-") + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        await Starts(platforms.Contains(own) ? $"runtimes/{own}/lib/net10.0/" : "");
        // The same package on a platform it has no file for.
        var deps = Path.Combine(tool, "selvage.deps.json");
        File.WriteAllText(deps, File.ReadAllText(deps).Replace($"\"rid\": \"{own}\"", "\"rid\": \"other-x64\"", StringComparison.Ordinal));
        await Starts("");

        async Task Starts(string directory)
        {
            var (trace, written) = (Path.Combine(E2E.NewDirectory("trace"), "host.txt"), Path.Combine(E2E.NewDirectory("bind"), "contract.ir.json"));
            var run = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", [Path.Combine(tool, "selvage.dll"), "bind", "--contracts", fixture.ProjectPath, "--out", written], fixture.Directory, TimeSpan.FromMinutes(10),
                new Dictionary<string, string?> { ["DOTNET_HOST_TRACE"] = "1", ["DOTNET_HOST_TRACEFILE"] = trace, ["DOTNET_HOST_TRACE_VERBOSITY"] = "4" }));

            Assert.AreEqual(0, run.ExitCode, run.StandardOutput + run.StandardError);
            // The builds the tool starts write into the same file; they load no DLL from the directory of the tool.
            var loaded = Regex.Matches(File.ReadAllText(trace), "Adding tpa entry: ([^,\r\n]+)").Select(m => Path.GetFullPath(m.Groups[1].Value))
                .Where(f => f.StartsWith(Path.GetFullPath(tool), StringComparison.Ordinal) && Roslyn.Contains(Path.GetFileName(f)));
            CollectionAssert.AreEquivalent(Roslyn.Select(f => Path.GetFullPath(Path.Combine(tool, directory + f))).ToList(), loaded.ToList());
            Assert.AreEqual(File.ReadAllText(ir), File.ReadAllText(written));
        }
    }

    /// <summary>
    /// What else lies in the package cache of the machine decides nothing: a machine that has published a self-contained web application holds the runtime pack of ASP.NET Core as well. The two
    /// packs that compile Roslyn still have to be there and to be the pinned ones. A copy of the project, so that no other test is packing it at the same time.
    /// </summary>
    // issue 449
    [TestMethod]
    [DataRow("Microsoft.AspNetCore.App.Runtime", "", null)]
    [DataRow("Microsoft.NETCore.App.Crossgen2", "", "Not one of the packs pinned in Precompiled.csproj: Microsoft.NETCore.App.Crossgen2.RID b3RoZXI=")]
    [DataRow("Microsoft.NETCore.App.Runtime", "", "Not one of the packs pinned in Precompiled.csproj: Microsoft.NETCore.App.Runtime.RID b3RoZXI=")]
    [DataRow("Microsoft.AspNetCore.App.Runtime", "-p:PublishReadyToRun=false", "The packs that compile Roslyn were not restored: ")]
    public async Task OnlyThePacksThatCompileRoslynAreCheckedWhenPacking(string inTheCache, string option, string? refused)
    {
        var platform = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
        var root = E2E.NewDirectory("precompiled");
        foreach (var file in new[] { "Directory.Build.props", "Directory.Packages.props", "global.json", "pack/Precompiled/Precompiled.csproj", "pack/Precompiled/packages.lock.json" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
            File.Copy(Path.Combine(E2E.RepoRoot, file), Path.Combine(root, file));
        }

        // The packages of the machine are read from its cache; this one is found first and holds one pack more, or another one under the pinned version.
        var (cache, name) = (Path.Combine(root, "cache"), $"{inTheCache}.{platform}".ToLowerInvariant());
        var pack = Directory.CreateDirectory(Path.Combine(cache, name, "11.0.0")).FullName;
        File.WriteAllText(Path.Combine(pack, ".nupkg.metadata"), """{ "version": 2, "contentHash": "b3RoZXI=", "source": "nowhere" }""");
        File.WriteAllText(Path.Combine(pack, $"{name}.11.0.0.nupkg.sha512"), "b3RoZXI=");
        File.WriteAllText(Path.Combine(pack, $"{name}.nuspec"), $"<package><metadata><id>{name}</id><version>11.0.0</version><authors>nobody</authors><description>none</description></metadata></package>");
        var machine = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        Directory.CreateDirectory(machine);

        string[] arguments = ["msbuild", "-restore", "-nologo", "-v:m", "-t:CheckPinnedPacks", $"-p:RuntimeIdentifier={platform}", $"-p:RestoreFallbackFolders={machine}", .. option.Length > 0 ? [option] : Array.Empty<string>()];
        var run = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", arguments, Path.Combine(root, "pack", "Precompiled"), TimeSpan.FromMinutes(10),
            new Dictionary<string, string?> { ["NUGET_PACKAGES"] = cache, ["MSBUILDDISABLENODEREUSE"] = "1" }));

        Assert.AreEqual(refused is null, run.ExitCode == 0, run.StandardOutput + run.StandardError);
        if (refused is not null)
        {
            StringAssert.Contains(run.StandardOutput, "error : " + refused.Replace("RID", platform, StringComparison.Ordinal));
        }
    }

    private static (bool Native, Guid Mvid, int Machine) Image(string path)
    {
        using var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(path));
        var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        return (pe.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.Size > 0, metadata.GetGuid(metadata.GetModuleDefinition().Mvid), (ushort)pe.PEHeaders.CoffHeader.Machine);
    }

    [TestMethod]
    public async Task PackageRefusesABuildInWhichNothingCanBeProven()
    {
        var source = Conditional.Replace("RESULT", "5L", StringComparison.Ordinal);
        var other = CreateWithPackage(source, framework: "<TargetFramework>net10.0</TargetFramework>");
        var both = CreateWithPackage(source, framework: "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>");
        var current = CreateWithPackage(source);

        var unproven = await BuildAsync(other, "-c", "Release");
        Assert.AreNotEqual(0, unproven.ExitCode);
        StringAssert.Contains(unproven.StandardOutput, "error SEL4021");
        unproven = await BuildAsync(other, "-c", "Production", "-p:Optimize=true");
        Assert.AreNotEqual(0, unproven.ExitCode);
        StringAssert.Contains(unproven.StandardOutput, "error SEL4021");
        unproven = await BuildAsync(other, "-c", "Debug");
        Assert.AreNotEqual(0, unproven.ExitCode);
        StringAssert.Contains(unproven.StandardOutput, "error SEL4021");

        // The project or Directory.Build.props names one framework beside the list, and the build takes that one.
        var ofSdk = Create(source);
        File.WriteAllText(ofSdk.ProjectPath, File.ReadAllText(ofSdk.ProjectPath).Replace("<EnableDefaultCompileItems>", "<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(ofSdk.Directory, "Directory.Build.props"), "<Project><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>");
        foreach (var beside in new[] { ofSdk, CreateWithPackage(source, framework: "<TargetFramework>net10.0</TargetFramework><TargetFrameworks>net10.0;net11.0</TargetFrameworks>") })
        {
            var single = await BuildAsync(beside, "-c", "Release");
            Assert.AreNotEqual(0, single.ExitCode);
            StringAssert.Contains(single.StandardOutput, "error SEL4021");
            var compiled = await DotnetAsync("msbuild", beside, "-t:Compile;CopyFilesToOutputDirectory", "-p:Configuration=Release");
            Assert.AreEqual(0, compiled.ExitCode, compiled.StandardOutput);
            var publish = await DotnetAsync("publish", beside, "-c", "Release", "--no-build");
            Assert.AreNotEqual(0, publish.ExitCode);
            StringAssert.Contains(publish.StandardOutput, "error SEL4024", "A DLL that lies there without a proof is not delivered either.");
        }

        var refuted = await BuildAsync(both, "-c", "Release");
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001", "One of the frameworks is net11.0 and is verified.");
        Assert.IsFalse(refuted.StandardOutput.Contains("SEL4021", StringComparison.Ordinal), refuted.StandardOutput);

        var switchedOff = await BuildAsync(current, "-c", "Release", "-p:SelvageVerifyOnBuild=false");
        Assert.AreNotEqual(0, switchedOff.ExitCode);
        StringAssert.Contains(switchedOff.StandardOutput, "error SEL4020");
    }

    /// <summary>
    /// Selvage.Sdk sets net11.0 before the project is read. A list of frameworks takes the place of that default, wherever it stands,
    /// and also of a single one next to it or in Directory.Build.props.
    /// </summary>
    [TestMethod]
    [DataRow("<TargetFrameworks>net10.0;net11.0</TargetFrameworks>", "")]
    [DataRow("<TargetFramework>net11.0</TargetFramework><TargetFrameworks>net10.0;net11.0</TargetFrameworks>", "")]
    [DataRow("", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    [DataRow("<TargetFrameworks>net10.0;net11.0</TargetFrameworks>", "<TargetFramework>net10.0</TargetFramework>")]
    public async Task SdkBuildsAndPacksEveryFrameworkOfTheList(string project, string directory)
    {
        var fixture = Create(Conditional.Replace("RESULT", "1L", StringComparison.Ordinal), project);
        SetDirectoryProperties(fixture, directory);

        var refuted = await BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, refuted.ExitCode, refuted.StandardOutput);
        StringAssert.Contains(refuted.StandardOutput, $"{fixture.SourcePath}(13,9): error SEL2001", "net11.0 is one of the frameworks and is verified.");
        Assert.AreEqual("net10.0 net11.0", Built(fixture, "Release"));
        Assert.IsFalse(File.Exists(Receipt(fixture)));

        File.WriteAllText(fixture.SourcePath, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var packed = E2E.NewDirectory("packed");
        var pack = await DotnetAsync("pack", fixture, "-c", "Release", "-o", packed);

        Assert.AreEqual(0, pack.ExitCode, pack.StandardOutput);
        StringAssert.Contains(pack.StandardOutput, "are proven");
        using (var archive = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(packed, "*.nupkg").Single()))
        {
            CollectionAssert.AreEquivalent(new[] { "lib/net10.0/Delivery.dll", "lib/net11.0/Delivery.dll" },
                archive.Entries.Select(e => e.FullName).Where(n => n.EndsWith("/Delivery.dll", StringComparison.Ordinal)).ToList());
        }

        Assert.AreEqual(Hashing.Sha256File(fixture.AssemblyPath), PackedSha256(packed));
        StringAssert.EndsWith(File.ReadAllText(Receipt(fixture)).TrimEnd(), PackedSha256(packed));
    }

    [TestMethod]
    [DataRow("<TargetFrameworks>net10.0</TargetFrameworks>", "")]
    [DataRow("<TargetFramework>net10.0</TargetFramework>", "")]
    [DataRow("<TargetFramework>net10.0</TargetFramework>", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    public async Task SdkRefusesABuildOfAnotherFrameworkAlone(string project, string directory)
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), project);
        SetDirectoryProperties(fixture, directory);

        foreach (var configuration in new[] { "Release", "Debug" })
        {
            var build = await BuildAsync(fixture, "-c", configuration);
            Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "error SEL4021: Selvage: this project builds net10.0");
            Assert.AreEqual("", Built(fixture, configuration));
        }
    }

    /// <summary>
    /// net11.0 is the default as long as no list is named, also below a Directory.Build.props with another single framework.
    /// A project that names net11.0 leaves the list it inherits, as with Microsoft.NET.Sdk, and can be published without a framework on the command line.
    /// </summary>
    [TestMethod]
    [DataRow("", "")]
    [DataRow("", "<TargetFramework>net10.0</TargetFramework>")]
    [DataRow("<TargetFramework>net11.0</TargetFramework>", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    [DataRow("<TargetFrameworks></TargetFrameworks>", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    public async Task SdkBuildsAndPublishesNet11Alone(string project, string directory)
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), project);
        SetDirectoryProperties(fixture, directory);

        var publish = await DotnetAsync("publish", fixture, "-c", "Release");

        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        StringAssert.Contains(publish.StandardOutput, "are proven");
        Assert.AreEqual("net11.0", Built(fixture, "Release"));
        Assert.AreEqual(Hashing.Sha256File(fixture.AssemblyPath), Hashing.Sha256File(Path.Combine(fixture.Directory, "bin", "Release", "net11.0", "publish", "Delivery.dll")));
    }

    /// <summary>What every project below the directory gets before its own file is read.</summary>
    private static void SetDirectoryProperties(Fixture fixture, string properties)
    {
        if (properties.Length > 0)
        {
            File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.props"), $"<Project><PropertyGroup>{properties}</PropertyGroup></Project>");
        }
    }

    /// <summary>The frameworks for which the DLL lies in the output directory.</summary>
    private static string Built(Fixture fixture, string configuration)
        => string.Join(' ', new[] { "net10.0", "net11.0" }.Where(f => File.Exists(Path.Combine(fixture.Directory, "bin", configuration, f, "Delivery.dll"))));

    /// <summary>One rule about numbers and one about an object, for which the child process is called in different ways.</summary>
    private static string TwoSearches(string number, string held) => $$"""
        using Selvage;

        public static class A
        {
            [Verify]
            public static int Id(int x)
            {
                Spec.Ensures((int r) => r == x);
                return {{number}};
            }
        }

        public sealed class Box
        {
            private readonly int _held;

            public Box(int held) => _held = held;

            [Verify]
            public int Read()
            {
                Spec.Ensures((int r) => r == _held);
                return {{held}};
            }
        }
        """;

    /// <summary>The architecture this machine does not have, as <c>PlatformTarget</c> names it, and its own (ADR-39).</summary>
    internal static (string Other, string Own) Architectures { get; } =
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? ("x64", "arm64") : ("arm64", "x64");

    [TestMethod]
    public async Task DllForTheOtherArchitectureIsSearchedOnThisMachineAndProven()
    {
        var note = $"The search ran the IL of Delivery.dll on {Architectures.Own}; the DLL is built for {Architectures.Other}.";
        foreach (var platform in new[] { Architectures.Other, "AnyCPU" })
        {
            var fixture = Create(TwoSearches("x", "_held"));

            var build = await BuildAsync(fixture, "-c", "Release", "-p:PlatformTarget=" + platform);

            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
            var result = E2E.ReadResult(OutDir(fixture));
            Assert.HasCount(2, result.Results);
            Assert.IsTrue(result.Results.All(r => r.Status == ResultStatus.Proven && r.Subject!.AssemblySha256 == Hashing.Sha256File(fixture.AssemblyPath)), "The proof is about the file, not about an image in memory.");
            StringAssert.EndsWith(File.ReadAllText(Receipt(fixture)).TrimEnd(), Hashing.Sha256File(fixture.AssemblyPath));
            Assert.AreEqual(platform == "AnyCPU" ? 0 : 1, result.Notes.Count(n => n == note), string.Join('\n', result.Notes));
            Assert.AreEqual(platform != "AnyCPU", build.StandardOutput.Contains(note, StringComparison.Ordinal), build.StandardOutput);
            Assert.AreEqual(platform != "AnyCPU", result.Notes.Any(n => n.Contains("The search ran", StringComparison.Ordinal)));
        }
    }

    [TestMethod]
    public async Task WrongMethodInADllForTheOtherArchitectureIsRefutedWithAnInput()
    {
        var fixture = Create(TwoSearches("x == 7 ? 8 : x", "_held == 7 ? 8 : _held"));

        var build = await BuildAsync(fixture, "-c", "Release", "-p:PlatformTarget=" + Architectures.Other);

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(9,9): error SEL2001: Method Id is refuted. Input (x = 7): the DLL returns 8. Violated: (int r) => r == x");
        StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(23,9): error SEL2001: Method Read is refuted. Input (this = new, this._held = 7): the DLL returns 8. Violated: (int r) => r == _held");
    }

    [TestMethod]
    public async Task DllFor32BitsCannotBeSearchedAndIsNotProven()
    {
        var fixture = Create(TwoSearches("x", "_held"));

        var build = await BuildAsync(fixture, "-c", "Release", "-p:PlatformTarget=x86");

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        foreach (var (place, method) in new[] { ("(6,23)", "Id"), ("(20,16)", "Read") })
        {
            StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}{place}: error SEL4010: Method {method} cannot be checked. The probe process failed: probe: Delivery.dll is built for x86 and cannot be run in this process "
                + $"({Architectures.Own}), so no counterexample can be searched. Set <PlatformTarget>AnyCPU</PlatformTarget> in its project.");
        }

        Assert.IsFalse(File.Exists(Receipt(fixture)), "Nothing was accepted.");
        Assert.IsTrue(E2E.ReadResult(OutDir(fixture)).Results.All(r => r.Status == ResultStatus.Error));
    }

    // issue 157
    [TestMethod]
    public async Task RewritingTheAssemblyBeforeVerificationPreservesTheDeliveredBytes()
    {
        const string marker = "rewritten";
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var project = File.ReadAllText(fixture.ProjectPath);
        var target = """
              <Target Name="Rewrite" Condition="'$(SkipCompilerExecution)' != 'true'">
                <WriteLinesToFile File="@(IntermediateAssembly)" Lines="rewritten" Overwrite="false" />
              </Target>
            </Project>
            """;
        File.WriteAllText(fixture.ProjectPath, project.Replace("</Project>", """
              <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                <TargetsTriggeredByCompilation>$(TargetsTriggeredByCompilation);Rewrite</TargetsTriggeredByCompilation>
              </PropertyGroup>
            """ + target, StringComparison.Ordinal));
        var intermediate = Path.Combine(fixture.Directory, "obj", "Release", "net11.0", "Delivery.dll");
        var first = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, first.ExitCode, first.StandardOutput);
        var bytes = File.ReadAllBytes(intermediate);
        Assert.IsTrue(bytes.AsSpan().EndsWith(Encoding.UTF8.GetBytes(marker + Environment.NewLine)));
        var hash = Hashing.Sha256File(intermediate);
        var second = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, second.ExitCode, second.StandardOutput);
        Assert.AreEqual(hash, Hashing.Sha256File(intermediate));
        Assert.AreEqual(hash, Hashing.Sha256File(fixture.AssemblyPath));
        StringAssert.EndsWith(File.ReadAllText(Receipt(fixture)).TrimEnd(), hash);
        Assert.AreEqual(hash, PackedSha256(await DeliveredAsync("pack", fixture, "--no-build")));
        Assert.AreEqual(hash, Hashing.Sha256File(Path.Combine(await DeliveredAsync("publish", fixture, "--no-build"), "Delivery.dll")));

        File.SetLastWriteTimeUtc(fixture.SourcePath, File.GetLastWriteTimeUtc(intermediate).AddSeconds(2));
        var check = await fixture.RunAsync("check", OutDir(fixture));
        Assert.AreEqual(0, check.ExitCode, check.All);
        Assert.AreEqual(hash, Hashing.Sha256File(intermediate));

        File.WriteAllText(fixture.SourcePath, Conditional.Replace("RESULT", "5L", StringComparison.Ordinal));
        var wrong = await BuildAsync(fixture, "-c", "Release");
        Assert.AreNotEqual(0, wrong.ExitCode);
        StringAssert.Contains(wrong.StandardOutput, "error SEL2001");
        await DeliveryRefusedAsync(fixture);

        File.WriteAllText(fixture.SourcePath, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        File.WriteAllText(fixture.ProjectPath, project.Replace("</Project>", """
              <Target Name="Rewrite" AfterTargets="Build" Condition="'$(SkipCompilerExecution)' != 'true'">
                <WriteLinesToFile File="@(IntermediateAssembly)" Lines="rewritten" Overwrite="false" />
                <WriteLinesToFile File="$(TargetPath)" Lines="rewritten" Overwrite="false" />
              </Target>
            </Project>
            """, StringComparison.Ordinal));
        var late = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, late.ExitCode, late.StandardOutput);
        await RefusedAsync(fixture, "Release", "changed the DLL after verification", "--no-build");
    }

    private static string Receipt(Fixture fixture) => Path.Combine(E2E.ProfileDirectory(OutDir(fixture)), "verified.txt");

    /// <summary>The digest of the net11.0 DLL in the package in this directory.</summary>
    private static string PackedSha256(string directory)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(directory, "*.nupkg").Single());
        using var entry = archive.GetEntry("lib/net11.0/Delivery.dll")!.Open();
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(entry));
    }

    /// <summary>Both ways to deliver. Of several frameworks publishing takes one, packing takes all.</summary>
    private static (string Command, string[] Framework)[] Deliveries(Fixture fixture)
        => [("publish", File.ReadAllText(fixture.ProjectPath).Contains("<TargetFrameworks>", StringComparison.Ordinal) ? ["-f", "net11.0"] : []), ("pack", [])];

    /// <summary>'dotnet publish' and 'dotnet pack' with --no-build are refused, and nothing is delivered.</summary>
    private static Task DeliveryRefusedAsync(Fixture fixture, params string[] extra)
        => RefusedAsync(fixture, "Release", "Run 'dotnet build -c Release' and correct what it reports.", ["--no-build", .. extra]);

    /// <summary>'dotnet publish' and 'dotnet pack' end with SEL4024 and this advice, and nothing is delivered.</summary>
    private static async Task RefusedAsync(Fixture fixture, string configuration, string advice, params string[] extra)
    {
        foreach (var (command, framework) in Deliveries(fixture))
        {
            var output = E2E.NewDirectory("refused");
            var delivery = await DotnetAsync(command, fixture, ["-c", configuration, "-o", output, .. framework, .. extra]);
            Assert.AreNotEqual(0, delivery.ExitCode, command + delivery.StandardOutput);
            StringAssert.Contains(delivery.StandardOutput, "error SEL4024");
            StringAssert.Contains(delivery.StandardOutput, advice);
            Assert.IsEmpty(Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories), command);
        }
    }

    /// <summary>What a refused delivery says in a configuration without Optimize.</summary>
    private static string NotOptimised(string configuration) => $"The configuration '{configuration}' does not set Optimize: Selvage verifies the optimised form of such a build and never the bytes in its output directory.";

    /// <summary>Properties of the project that hold in one configuration.</summary>
    private static string In(string configuration, string properties) => string.Concat(properties.Split('|').Select(p => p.Split('=', 2))
        .Select(p => $"<{p[0]} Condition=\"'$(Configuration)' == '{configuration}'\">{p[1]}</{p[0]}>"));

    private static Fixture CreateFor(string package, string source, string properties)
    {
        var fixture = package == "Selvage.Sdk" ? Create(source, properties) : CreateWithPackage(source, framework: "<TargetFramework>net11.0</TargetFramework>" + properties);
        File.WriteAllText(Path.Combine(fixture.Directory, "Strict.cs"), "public static partial class Delivery { private const long Expected = 1L; }\n");
        return fixture;
    }

    private static string DllOf(Fixture fixture, string configuration) => Path.Join(fixture.Directory, $"bin/{configuration}/net11.0/Delivery.dll");

    private static string ReceiptOf(Fixture fixture, string configuration) => Path.Join(E2E.ProfileDirectory(OutDir(fixture) + "-" + configuration), "verified.txt");

    /// <summary>
    /// Whether the DLL of a build itself is verified follows from Optimize and not from the name of the configuration. The rule is the one the compiler saw, here
    /// below a symbol that only Production sets, and each configuration delivers with its own receipt alone.
    /// </summary>
    [TestMethod]
    [DataRow("Selvage.Sdk")]
    [DataRow("Selvage.Build")]
    public async Task OptimisedConfigurationIsVerifiedWhateverItIsCalled(string package)
    {
        // Production demands 1, every other configuration 0.
        var fixture = CreateFor(package, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), In("Production", "Optimize=true|DefineConstants=$(DefineConstants);STRICT"));

        var refuted = await BuildAsync(fixture, "-c", "Production");
        Assert.AreNotEqual(0, refuted.ExitCode, refuted.StandardOutput);
        StringAssert.Contains(refuted.StandardOutput, $"{fixture.SourcePath}(9,", "The violated clause is the one below the symbol.");
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001");
        foreach (var command in new[] { "publish", "pack" })
        {
            var output = E2E.NewDirectory("refused");
            var delivery = await DotnetAsync(command, fixture, "-c", "Production", "-o", output);
            Assert.AreNotEqual(0, delivery.ExitCode, delivery.StandardOutput);
            StringAssert.Contains(delivery.StandardOutput, "error SEL2001");
            Assert.IsEmpty(Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories), command);
        }

        await RefusedAsync(fixture, "Production", "Run 'dotnet build -c Production' and correct what it reports.", "--no-build");
        var release = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        var switchedOff = await BuildAsync(fixture, "-c", "Production", "-p:SelvageVerifyOnBuild=false");
        Assert.AreNotEqual(0, switchedOff.ExitCode, switchedOff.StandardOutput);
        StringAssert.Contains(switchedOff.StandardOutput, "error SEL4020: Selvage: the verification of this Production build was switched off");

        async Task Delivered(string configuration, string receipt, params string[] extra)
        {
            foreach (var command in new[] { "publish", "pack" })
            {
                var output = E2E.NewDirectory("delivered");
                var delivery = await DotnetAsync(command, fixture, ["-c", configuration, "-o", output, .. extra]);
                Assert.AreEqual(0, delivery.ExitCode, command + delivery.StandardOutput);
                var delivered = command == "publish" ? Hashing.Sha256File(Path.Combine(output, "Delivery.dll")) : PackedSha256(output);
                Assert.AreEqual(Hashing.Sha256File(DllOf(fixture, configuration)), delivered);
                StringAssert.EndsWith(File.ReadAllText(receipt).TrimEnd(), delivered);
            }
        }

        // What Production did, and what it did wrong, leaves the proven Release deliverable, and the other way round.
        await Delivered("Release", Receipt(fixture), "--no-build");
        fixture.WriteSource(Conditional.Replace("RESULT", "1L", StringComparison.Ordinal));
        await Delivered("Production", ReceiptOf(fixture, "Production"));
        StringAssert.Contains((await BuildAsync(fixture, "-c", "Release")).StandardOutput, $"{fixture.SourcePath}(11,");
        await DeliveryRefusedAsync(fixture);
        await Delivered("Production", ReceiptOf(fixture, "Production"), "--no-build");
    }

    /// <summary>A build without Optimize verifies its optimised form. What lies in the output directory is another DLL, so it is not delivered.</summary>
    [TestMethod]
    [DataRow("Selvage.Sdk", "Production")]
    [DataRow("Selvage.Build", "Production")]
    [DataRow("Selvage.Build", "Debug")]
    public async Task ConfigurationWithoutOptimizeIsVerifiedAndNotDelivered(string package, string configuration)
    {
        var fixture = CreateFor(package, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), "");

        var build = await BuildAsync(fixture, "-c", configuration);

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.IsTrue(File.Exists(DllOf(fixture, configuration)));
        StringAssert.Contains(build.StandardOutput, "Selvage: all rules of Delivery are proven for the optimised form of this build, ");
        Assert.IsFalse(build.StandardOutput.Contains("are proven for " + DllOf(fixture, configuration), StringComparison.Ordinal), build.StandardOutput);
        Assert.IsFalse(build.StandardOutput.Contains("warning SEL", StringComparison.Ordinal), build.StandardOutput);
        await RefusedAsync(fixture, configuration, NotOptimised(configuration));
        await RefusedAsync(fixture, configuration, NotOptimised(configuration), "--no-build");

        // The proof of the optimised build is none of these bytes.
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release")).ExitCode);
        await RefusedAsync(fixture, configuration, NotOptimised(configuration));

        // The same name with Optimize, wherever it is set, is delivered.
        File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.targets"), "<Project><PropertyGroup><Optimize>true</Optimize></PropertyGroup></Project>");
        var optimised = await DotnetAsync("publish", fixture, "-c", configuration);
        Assert.AreEqual(0, optimised.ExitCode, optimised.StandardOutput);
        StringAssert.Contains(optimised.StandardOutput, "are proven");
    }

    /// <summary>Release is a verified build also without Optimize. It stops, because only optimised code has evidence.</summary>
    [TestMethod]
    [DataRow("Selvage.Sdk", false)]
    [DataRow("Selvage.Build", false)]
    [DataRow("Selvage.Build", true)]
    public async Task ReleaseBuildWithoutOptimizeStops(string package, bool late)
    {
        const string off = "<Optimize>false</Optimize>";
        var fixture = CreateFor(package, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), late ? "" : off);
        if (late)
        {
            File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.targets"), $"<Project><PropertyGroup>{off}</PropertyGroup></Project>");
        }

        var build = await BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "error SEL4016");
        await DeliveryRefusedAsync(fixture);
    }

    /// <summary>
    /// Release and Production compile the same bytes, with a PDB, and write their evidence to one directory. A PDB records the symbols of the compiler and a
    /// DLL the digest of its PDB, so both compile with the same symbols. What tells them apart lies outside: Production has a set of approved rules of its own,
    /// and in the end one of them is missing in the source.
    /// </summary>
    private static Fixture CreateWithSameBytes(string productionRequires)
    {
        const string same = "<DebugType>embedded</DebugType><DisableImplicitConfigurationDefines>true</DisableImplicitConfigurationDefines><GenerateAssemblyInfo>false</GenerateAssemblyInfo>"
            + "<SelvageOutput>$(MSBuildProjectDirectory)/evidence</SelvageOutput>";
        var fixture = CreateFor("Selvage.Build", Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), same + In("Production", "Optimize=true|SelvageRequired=" + productionRequires));
        AddProperties(fixture, "<ImplicitUsings>disable</ImplicitUsings><GenerateTargetFrameworkAttribute>false</GenerateTargetFrameworkAttribute>");
        File.WriteAllText(Path.Combine(fixture.Directory, "Framework.cs"), "[assembly: System.Runtime.Versioning.TargetFramework(\".NETCoreApp,Version=v11.0\")]\n");
        return fixture;
    }

    /// <summary>A set of approved rules with one that the project does not have.</summary>
    private static string RequiredWithARuleThatIsGone()
    {
        var file = Path.Combine(E2E.NewDirectory("required"), "production.required.json");
        File.WriteAllText(file, $$"""
            {
              "schema": "selvage.required/3",
              "profile": "{{E2E.Profile}}",
              "rules": [
                {
                  "id": "GONE00000000",
                  "signature": "System.Int64 Delivery::Gone(System.Int64)",
                  "title": "Gone",
                  "contractSha256": "{{new string('0', 64)}}",
                  "clauses": [ "Spec.Ensures((long r) => r == 0L)" ]
                }
              ]
            }
            """);
        return file;
    }

    private static void AssertSameBytes(Fixture fixture)
        => Assert.AreEqual(Hashing.Sha256File(DllOf(fixture, "Release")), Hashing.Sha256File(DllOf(fixture, "Production")), "The bytes do not tell the two apart.");

    /// <summary>
    /// One directory of evidence for all configurations, and nothing in the DLL that tells them apart. The receipt of one configuration then says nothing
    /// about the other, although it names the same bytes: here Production is refused because an approved rule is missing.
    /// </summary>
    [TestMethod]
    public async Task ReceiptOfAnotherConfigurationDoesNotCoverTheSameBytes()
    {
        var fixture = CreateWithSameBytes(RequiredWithARuleThatIsGone());

        StringAssert.Contains((await BuildAsync(fixture, "-c", "Production")).StandardOutput, $"error {Codes.RequiredMissing}");
        var release = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        AssertSameBytes(fixture);

        await RefusedAsync(fixture, "Production", "Run 'dotnet build -c Production' and correct what it reports.", "--no-build");
        var receipt = Path.Combine(E2E.ProfileDirectory(Path.Combine(fixture.Directory, "evidence")), "verified.txt");
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Debug")).ExitCode);
        Assert.IsTrue(File.Exists(receipt), "A build that could not deliver with the receipt leaves it.");
        var delivery = await DotnetAsync("publish", fixture, "-c", "Release", "--no-build");
        Assert.AreEqual(0, delivery.ExitCode, delivery.StandardOutput);
    }

    /// <summary>
    /// The same for a run by hand, in which <c>--configuration</c> or captured compiler inputs decide what was read: it lets only the configuration
    /// whose rules it proved be delivered, and that one it does.
    /// </summary>
    [TestMethod]
    public async Task RunByHandDeliversOnlyTheConfigurationItRead()
    {
        var fixture = CreateWithSameBytes("");
        var evidence = Path.Combine(fixture.Directory, "evidence");
        var receipt = Path.Combine(E2E.ProfileDirectory(evidence), "verified.txt");
        async Task Deliverable(string configuration, string directory)
        {
            foreach (var command in new[] { "publish", "pack" })
            {
                var delivery = await DotnetAsync(command, fixture, "-c", configuration, "--no-build", "-o", E2E.NewDirectory("delivered"), "-p:SelvageOutput=" + directory);
                Assert.AreEqual(0, delivery.ExitCode, delivery.StandardOutput);
            }
        }

        foreach (var configuration in new[] { "Release", "Production" })
        {
            var build = await BuildAsync(fixture, "-c", configuration);
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        }

        AssertSameBytes(fixture);

        // What the build of Production captured is not what a run reads that names no configuration.
        var captured = Path.Combine(evidence, "Delivery.compilation.txt");
        var unnamed = await fixture.RunAsync("verify", evidence, "--compilation", captured);
        Assert.AreEqual(ExitCodes.TechnicalError, unnamed.ExitCode, unnamed.ToString());
        StringAssert.Contains(unnamed.Out, "are those of the configuration 'Production', and this run reads 'Release'. Name it with --configuration.");
        Assert.IsFalse(File.Exists(receipt));

        var accepted = Path.Combine(fixture.Directory, "accepted");
        foreach (var (command, output, written, extra) in new[]
        {
            ("verify", evidence, evidence, new[] { "--compilation", captured }),
            ("verify", evidence, evidence, []),
            ("accept", accepted, Path.Combine(accepted, "run-1"), []),
        })
        {
            var run = await fixture.RunAsync(command, output, ["--configuration", "production", .. extra]);
            Assert.AreEqual(0, run.ExitCode, run.ToString());
            Assert.IsTrue(File.Exists(Path.Combine(E2E.ProfileDirectory(written), "verified.txt")));
            await DeliveryRefusedAsync(fixture, "-p:SelvageOutput=" + written);
            await Deliverable("Production", written);
        }

        var release = await fixture.RunAsync("verify", evidence);
        Assert.AreEqual(0, release.ExitCode, release.ToString());
        await RefusedAsync(fixture, "Production", "Run 'dotnet build -c Production' and correct what it reports.", "--no-build");
        await Deliverable("Release", evidence);
    }

    /// <summary>Two rules. The second stands in <paramref name="other"/>, so that it can be removed.</summary>
    private static string TwoRules(string other) => $$"""
        using Selvage;

        public static class Delivery
        {
            [Verify]
            public static int Value(int x)
            {
                Spec.Ensures((int r) => r == x);
                return x;
            }

            {{other}}
        }
        """;

    private const string OtherRule = "[Verify] public static int Other(int x) { Spec.Ensures((int r) => r == 7); return 7; }";

    private const string OtherWithoutRule = "public static int Other(int x) => 8;";

    private static string ApprovedOf(Fixture fixture) => Path.Combine(fixture.Directory, "selvage.required.json");

    private static async Task ApproveAsync(Fixture fixture, string file)
    {
        var approve = await fixture.RunAsync("approve", fixture.NewOut("approve"), "--required", file);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());
    }

    // issue 164
    [TestMethod]
    public async Task DemandedApprovalStopsTheBuildAtTheMethod()
    {
        var fixture = CreateWithPackage(TwoRules(OtherRule));
        var build = await BuildAsync(fixture, "-c", "Release", "-p:SelvageRequireApproval=true");
        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Matches(build.StandardOutput, new System.Text.RegularExpressions.Regex($@"\.cs\(6,\d+(,\d+,\d+)?\): error {Codes.NotApproved}:"));
        StringAssert.Matches(build.StandardOutput, new System.Text.RegularExpressions.Regex($@"\.cs\(12,\d+(,\d+,\d+)?\): error {Codes.NotApproved}:"));
        await DeliveryRefusedAsync(fixture);

        await ApproveAsync(fixture, ApprovedOf(fixture));
        build = await BuildAsync(fixture, "-c", "Release", "-p:SelvageRequireApproval=true");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        await DeliveredAsync("publish", fixture, "--no-build");
    }

    /// <summary>A build ends with SEL4003 if an approved rule is gone. A run by hand that does not name the approved rules ends the same way, and releases nothing (issue 332).</summary>
    [TestMethod]
    public async Task RunByHandFindsTheApprovedRulesNextToTheProject()
    {
        const string note = "No approved rules are recorded (selvage.required.json)";
        var fixture = CreateWithPackage(TwoRules(OtherRule));
        await ApproveAsync(fixture, ApprovedOf(fixture));
        fixture.WriteSource(TwoRules(OtherWithoutRule));

        var build = await BuildAsync(fixture, "-c", "Release");
        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"error {Codes.RequiredMissing}: The required rule Other (System.Int32 Delivery::Other(System.Int32)) from selvage.required.json is no longer marked");
        await DeliveryRefusedAsync(fixture);

        foreach (var (command, receipts) in new[] { ("verify", OutDir(fixture)), ("check", OutDir(fixture)), ("accept", Path.Combine(OutDir(fixture), "run-1")) })
        {
            var run = await fixture.RunAsync(command, OutDir(fixture));
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, $"{Codes.RequiredMissing}: The required rule Other");
            await DeliveryRefusedAsync(fixture, "-p:SelvageOutput=" + receipts);
        }

        // Without the file a run by hand works as before and says that nothing was compared.
        File.Move(ApprovedOf(fixture), ApprovedOf(fixture) + ".kept");
        var without = await fixture.RunAsync("verify", OutDir(fixture));
        Assert.AreEqual(0, without.ExitCode, without.ToString());
        StringAssert.Contains(without.Out, note);
        await DeliveredAsync("publish", fixture, "--no-build");
        await DeliveredAsync("pack", fixture, "--no-build");

        // The receipt says so too: once the file is back, that run is not enough.
        File.Move(ApprovedOf(fixture) + ".kept", ApprovedOf(fixture));
        await NotComparedAsync(fixture, ApprovedOf(fixture));

        // The neighbouring case: every approved rule is there.
        fixture.WriteSource(TwoRules(OtherRule));
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release")).ExitCode);
        await DeliveredAsync("publish", fixture, "--no-build");
        var compared = await fixture.RunAsync("verify", OutDir(fixture));
        Assert.AreEqual(0, compared.ExitCode, compared.ToString());
        Assert.DoesNotContain(note, compared.Out);
        await DeliveredAsync("publish", fixture, "--no-build");
        await DeliveredAsync("pack", fixture, "--no-build");
    }

    /// <summary>The bytes are proven, but the run did not compare these approved rules: nothing is delivered.</summary>
    private static async Task NotComparedAsync(Fixture fixture, string approved, params string[] extra)
    {
        await RefusedAsync(fixture, "Release", $"Selvage: {fixture.Name} is neither published nor packed: the last verification did not compare the approved rules in {approved} as they are now (receipt: ", ["--no-build", .. extra]);
    }

    /// <summary>The tool does not know which set <c>SelvageRequired</c> names. The receipt says which one was compared, and the project delivers only with its own.</summary>
    [TestMethod]
    public async Task DeliveryDemandsThatTheApprovedRulesOfTheProjectWereCompared()
    {
        var fixture = CreateWithPackage(TwoRules(OtherRule));
        var approved = Path.Combine(Directory.CreateDirectory(Path.Combine(fixture.Directory, "approved")).FullName, "rules.json");
        await ApproveAsync(fixture, approved);
        AddProperties(fixture, "<SelvageRequired Condition=\"'$(SelvageRequired)' == ''\">approved/rules.json</SelvageRequired>");
        var build = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "2 rules proven, all approved in rules.json.");
        await DeliveredAsync("publish", fixture, "--no-build");

        // A check makes no receipt. It keeps this one, also if it did not compare the set itself.
        Assert.AreEqual(0, (await fixture.RunAsync("check", OutDir(fixture))).ExitCode);
        await DeliveredAsync("pack", fixture, "--no-build");

        var unnamed = await fixture.RunAsync("verify", OutDir(fixture));
        Assert.AreEqual(0, unnamed.ExitCode, unnamed.ToString());
        await NotComparedAsync(fixture, approved);
        await NotComparedAsync(fixture, Path.Combine(fixture.Directory, "gone.json"), "-p:SelvageRequired=gone.json");

        var named = await fixture.RunAsync("verify", OutDir(fixture), "--required", approved);
        Assert.AreEqual(0, named.ExitCode, named.ToString());
        await DeliveredAsync("publish", fixture, "--no-build");
        await DeliveredAsync("pack", fixture, "--no-build");
        await NotComparedAsync(fixture, Path.Combine(fixture.Directory, "gone.json"), "-p:SelvageRequired=gone.json");

        // Another content under the same name was not compared, neither after the run nor if it changes while the verifier starts.
        File.AppendAllText(approved, "\n");
        await NotComparedAsync(fixture, approved);
        File.WriteAllText(Path.Combine(fixture.Directory, "approved", "later.json"), File.ReadAllText(approved) + "\n");
        File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.targets"), """
            <Project>
              <Target Name="Meanwhile" AfterTargets="_SelvageApprovedSets">
                <Copy SourceFiles="approved/later.json" DestinationFiles="approved/rules.json" />
              </Target>
            </Project>
            """);
        var changed = await BuildAsync(fixture, "-c", "Release");
        Assert.AreNotEqual(0, changed.ExitCode, changed.StandardOutput);
        StringAssert.Contains(changed.StandardOutput, $"error SEL4023: Selvage: the verifier ended without an error, but left no receipt that this run compared the approved rules in {approved}.");
        Assert.DoesNotContain("are proven", changed.StandardOutput);
    }

    /// <summary>A further project has approved rules of its own. They hold in the build that delivers its DLL, beside those of the main project.</summary>
    [TestMethod]
    public async Task ApprovedRulesOfAFurtherProjectAreCompared()
    {
        var (main, other) = CreateWithFurther("<TargetFramework>net11.0</TargetFramework>");
        await ApproveAsync(main, ApprovedOf(main));
        await ApproveAsync(other, ApprovedOf(other));
        var build = await BuildAsync(main, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "2 rules proven, all approved in selvage.required.json.");
        await DeliveredAsync("publish", main, "--no-build");

        string[] both = ["--project", other.ProjectPath];
        var named = await main.RunAsync("verify", OutDir(main), [.. both, "--required", ApprovedOf(main)]);
        Assert.AreEqual(0, named.ExitCode, named.ToString());
        await NotComparedAsync(main, ApprovedOf(other));
        var found = await main.RunAsync("verify", OutDir(main), both);
        Assert.AreEqual(0, found.ExitCode, found.ToString());
        await DeliveredAsync("publish", main, "--no-build");

        // A rule of the main project stays, so the run has one to prove; the approved one of the further project is gone.
        other.WriteSource("public static class Further { public static long Zero(long x) => 5L; }\n");
        var gone = await BuildAsync(main, "-c", "Release");
        Assert.AreNotEqual(0, gone.ExitCode, gone.StandardOutput);
        StringAssert.Contains(gone.StandardOutput, $"error {Codes.RequiredMissing}: The required rule Zero (System.Int64 Further::Zero(System.Int64)) from selvage.required.json");
        await DeliveryRefusedAsync(main);
    }

    /// <summary>
    /// The mark of the configuration is made twice, by MSBuild and by the tool. For the first letter here their tables of upper case differ, and the second
    /// is no Release although an upper case would make it one.
    /// </summary>
    [TestMethod]
    [DataRow("\uA7DBb")]
    [DataRow("Relea\u017Fe")]
    public async Task ConfigurationWithAnyLettersIsVerifiedAndDelivered(string configuration)
    {
        var fixture = CreateFor("Selvage.Build", Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), In(configuration, "Optimize=true"));

        var build = await BuildAsync(fixture, "-c", configuration);

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "are proven");
        var delivery = await DotnetAsync("publish", fixture, "-c", configuration, "--no-build");
        Assert.AreEqual(0, delivery.ExitCode, delivery.StandardOutput);
    }

    /// <summary>A further project whose rules the build has proven is built by the verifier, in the configuration of the build and with its symbols.</summary>
    [TestMethod]
    public async Task FurtherProjectIsVerifiedInTheConfigurationOfTheBuild()
    {
        var other = Fixture.Create("Other", Conditional.Replace("RESULT", "0L", StringComparison.Ordinal).Replace("Expected", "1L", StringComparison.Ordinal));
        File.WriteAllText(other.ProjectPath, File.ReadAllText(other.ProjectPath).Replace("<PropertyGroup>", "<PropertyGroup>" + In("Production", "Optimize=true|DefineConstants=$(DefineConstants);STRICT"), StringComparison.Ordinal));
        var fixture = CreateFor("Selvage.Build", First, In("Production", "Optimize=true"));
        AddProperties(fixture, "", $"<SelvageProject Include=\"{other.ProjectPath}\" />");

        var release = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);

        var production = await BuildAsync(fixture, "-c", "Production");
        Assert.AreNotEqual(0, production.ExitCode, production.StandardOutput);
        StringAssert.Contains(production.StandardOutput, $"{other.SourcePath}(9,");
        StringAssert.Contains(production.StandardOutput, "error SEL2001");
    }

    /// <summary>A further project with rules. Under STRICT its method violates the rule.</summary>
    private const string Further = """
        using Selvage;

        public static class Further
        {
            [Verify]
            public static long Zero(long x)
            {
        #if STRICT
                Spec.Ensures((long r) => r == 1L);
        #else
                Spec.Ensures((long r) => r == 0L);
        #endif
                return 0L;
            }
        }
        """;

    /// <summary>
    /// A project that has a further one verified with its own rules, references it and delivers its DLL: in a publish, and in a package through these items or
    /// else as the documentation of NuGet shows it. The last target stands for the tools of the SDK that publish another file than the one they were given.
    /// </summary>
    private static (Fixture Main, Fixture Other) CreateWithFurther(string framework, string packed = "")
    {
        var other = Fixture.Create("Further", Further);
        File.WriteAllText(other.ProjectPath, File.ReadAllText(other.ProjectPath).Replace("<TargetFramework>net11.0</TargetFramework>", framework, StringComparison.Ordinal));
        var main = CreateWithPackage(First, framework: framework);
        AddProperties(main, "<BuildProjectReferences Condition=\"'$(NoBuild)' == 'true'\">false</BuildProjectReferences>"
            + (packed.Length > 0 ? "" : "<TargetsForTfmSpecificBuildOutput>$(TargetsForTfmSpecificBuildOutput);PackReferences</TargetsForTfmSpecificBuildOutput>"),
            $"""<ProjectReference Include="{other.ProjectPath}" /><SelvageProject Include="{other.ProjectPath}" />{packed}""");
        File.WriteAllText(main.ProjectPath, File.ReadAllText(main.ProjectPath).Replace("</Project>", """
              <Target Name="PackReferences" DependsOnTargets="ResolveReferences">
                <ItemGroup><BuildOutputInPackage Include="@(ReferenceCopyLocalPaths->WithMetadataValue('ReferenceSourceTarget', 'ProjectReference'))" /></ItemGroup>
              </Target>
              <Target Name="PublishInstead" AfterTargets="ComputeResolvedFilesToPublishList" Condition="'$(Instead)' != ''">
                <WriteLinesToFile File="$(IntermediateOutputPath)$(Instead)" Lines="another file" Overwrite="true" />
                <ItemGroup>
                  <ResolvedFileToPublish Remove="@(ResolvedFileToPublish)" Condition="'%(Filename)' == 'Further'" />
                  <ResolvedFileToPublish Include="$(IntermediateOutputPath)$(Instead)" RelativePath="Further.dll" CopyToPublishDirectory="Always" />
                  <ResolvedFileToPublish Include="$(IntermediateOutputPath)$(Instead)" RelativePath="Another.dll" CopyToPublishDirectory="Always" Condition="'$(Twice)' == 'true'" />
                </ItemGroup>
              </Target>
            </Project>
            """, StringComparison.Ordinal));
        return (main, other);
    }

    private static async Task<string> DeliveredAsync(string command, Fixture fixture, params string[] extra)
    {
        var output = E2E.NewDirectory("delivered");
        var delivery = await DotnetAsync(command, fixture, ["-c", "Release", "-o", output, .. extra]);
        Assert.AreEqual(0, delivery.ExitCode, command + string.Join(' ', extra) + delivery.StandardOutput);
        return output;
    }

    /// <summary>The delivery ends with an error that names this DLL, and nothing is delivered.</summary>
    private static async Task<string> RefusedForAsync(string dll, string command, Fixture fixture, params string[] extra)
    {
        var output = E2E.NewDirectory("refused");
        var delivery = await DotnetAsync(command, fixture, ["-c", "Release", "-o", output, .. extra]);
        Assert.AreNotEqual(0, delivery.ExitCode, command + string.Join(' ', extra) + delivery.StandardOutput);
        StringAssert.Contains(delivery.StandardOutput, $"error SEL4024: Selvage: {dll} is not {(command == "pack" ? "packed" : "published")}: the last verification did not prove these bytes (receipt: ");
        Assert.IsEmpty(Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories), command);
        return delivery.StandardOutput;
    }

    /// <summary>A project without rules, and without Selvage, that references this one.</summary>
    private static Fixture ApplicationOf(Fixture main, string properties = "")
    {
        var application = Fixture.Create("Application", "System.Console.WriteLine(First.Same(true));");
        File.WriteAllText(application.ProjectPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType>{properties}</PropertyGroup>
              <ItemGroup><ProjectReference Include="{main.ProjectPath}" /></ItemGroup>
            </Project>
            """);
        return application;
    }

    /// <summary>The receipt names the DLL of a further project too, and what is delivered under its name has to be that DLL: also by a third project, which has no receipt.</summary>
    [TestMethod]
    public async Task DllOfAFurtherProjectIsDeliveredOnlyWithItsProvenBytes()
    {
        var (main, other) = CreateWithFurther("<TargetFramework>net11.0</TargetFramework>");
        var application = ApplicationOf(main);
        var build = await BuildAsync(application, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "2 rules proven");
        var proven = Hashing.Sha256File(other.AssemblyPath);
        StringAssert.Contains(File.ReadAllText(Receipt(main)), $" {E2E.Profile} Further {proven}");

        // A newer file of another build lies in the place in which the proven one is published.
        var published = await DeliveredAsync("publish", main, "--no-build");
        Assert.AreEqual(proven, Hashing.Sha256File(Path.Combine(published, "Further.dll")));
        File.WriteAllBytes(Path.Combine(published, "Further.dll"), new byte[new FileInfo(other.AssemblyPath).Length]);
        File.SetLastWriteTimeUtc(Path.Combine(published, "Further.dll"), DateTime.UtcNow);
        var again = await DotnetAsync("publish", main, "-c", "Release", "--no-build", "-o", published);
        Assert.AreEqual(0, again.ExitCode, again.StandardOutput);
        Assert.AreEqual(proven, Hashing.Sha256File(Path.Combine(published, "Further.dll")));

        Assert.AreEqual(proven, Hashing.Sha256File(Path.Combine(await DeliveredAsync("publish", application, "--no-build"), "Further.dll")));
        var packed = await DeliveredAsync("pack", main, "--no-build");
        using (var archive = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(packed, "*.nupkg").Single()))
        {
            using var entry = archive.GetEntry("lib/net11.0/Further.dll")!.Open();
            Assert.AreEqual(proven, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(entry)));
        }

        // Trimming and ReadyToRun write another DLL out of the proven one, to these directories. Any other file in its place is refused, however it is called there.
        foreach (var rewritten in new[] { "linked", "R2R" })
        {
            await DeliveredAsync("publish", main, "--no-build", $"-p:Instead={rewritten}/Further.dll");
        }

        await RefusedForAsync(Path.Combine(main.Directory, "obj", "Release", "net11.0", "other", "Another.dll"), "publish", main, "--no-build", "-p:Instead=other/Another.dll");
        await RefusedForAsync(Path.Combine(main.Directory, "obj", "Release", "net11.0", "other", "Another.dll"), "publish", main, "--no-build", "-p:Instead=other/Another.dll", "-p:Twice=true");

        // The further project is changed and built alone, which verifies nothing.
        other.WriteSource(Further.Replace("return 0L", "return 2L", StringComparison.Ordinal));
        Assert.AreEqual(0, (await BuildAsync(other, "-c", "Release")).ExitCode);
        Assert.AreNotEqual(proven, Hashing.Sha256File(other.AssemblyPath));
        await RefusedForAsync(other.AssemblyPath, "publish", main, "--no-build");
        await RefusedForAsync(other.AssemblyPath, "publish", application, "--no-build");
        await RefusedForAsync(other.AssemblyPath, "pack", main, "--no-build");
        await RefusedForAsync(other.AssemblyPath, "publish", main, "--no-build", "-p:Instead=R2R/Further.dll");

        // What the message advises to do finds the reason.
        var refuted = await BuildAsync(main, "-c", "Release");
        Assert.AreNotEqual(0, refuted.ExitCode, refuted.StandardOutput);
        StringAssert.Contains(refuted.StandardOutput, $"{other.SourcePath}(11,");
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001");
    }

    /// <summary>The verifier builds a further project without the properties of the command line, so it proves another DLL than the one that would be delivered.</summary>
    [TestMethod]
    [DataRow("publish")]
    [DataRow("pack")]
    public async Task DllOfAFurtherProjectWithOtherPropertiesIsNotDelivered(string command)
    {
        var (main, other) = CreateWithFurther("<TargetFramework>net11.0</TargetFramework>");

        // For a publish the copy beside the DLL of the project counts as well, because another project can ask for the same.
        var dlls = new[] { other, main }.Select(f => Path.Combine(f.Directory, "bin", "x64", "Release", "net11.0", "Further.dll")).Take(command == "publish" ? 2 : 1);
        var output = await RefusedForAsync(string.Join(", ", dlls), command, main, "-p:Platform=x64", "-p:DefineConstants=STRICT");

        StringAssert.Contains(output, "2 rules proven");
        StringAssert.Contains(output, "A project in SelvageProject is verified in the configuration of this build, but without any other property of the command line");
    }

    /// <summary>
    /// A project without transitive references takes the DLL of the further project from the directory of the one with the rules. The build copies it there
    /// before the verifier runs, which then proves another one.
    /// </summary>
    [TestMethod]
    public async Task CopyBesideTheVerifiedDllIsDeliveredOnlyWithItsProvenBytes()
    {
        var (main, other) = CreateWithFurther("<TargetFramework>net11.0</TargetFramework>");
        File.WriteAllText(Path.Combine(main.Directory, "Uses.cs"), "public static class Uses { public static long Zero() => Further.Zero(1L); }\n");
        var application = ApplicationOf(main, "<DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>");
        var beside = Path.Combine(Path.GetDirectoryName(main.AssemblyPath)!, "Further.dll");

        var output = await RefusedForAsync(beside, "publish", application, "-p:DefineConstants=STRICT");
        StringAssert.Contains(output, "2 rules proven");
        await RefusedForAsync(beside, "publish", application, "--no-build");

        var published = await DeliveredAsync("publish", application);
        Assert.AreEqual(Hashing.Sha256File(other.AssemblyPath), Hashing.Sha256File(Path.Combine(published, "Further.dll")));
        File.WriteAllText(beside, "another file");
        await RefusedForAsync(beside, "publish", application, "--no-build");
    }

    /// <summary>
    /// The items of the project with the rules can hand a file on, to its own publish and to that of a project that references it. The name counts, where the
    /// file lies and where it goes; one with the proven bytes or another name is no such file. A publish behind the build compares the same.
    /// </summary>
    [TestMethod]
    public async Task FileThatIsHandedOnUnderTheNameOfAProvenDllHasItsBytes()
    {
        var (main, other) = CreateWithFurther("<TargetFramework>net11.0</TargetFramework>",
            "<None Include=\"$(Handed)\" Condition=\"'$(Handed)' != ''\" Link=\"$(Place)\" CopyToPublishDirectory=\"PreserveNewest\" />");
        File.WriteAllText(main.ProjectPath, File.ReadAllText(main.ProjectPath).Replace("<Import Project=\"Sdk.targets\"",
            "<Target Name=\"Publishes\" AfterTargets=\"Build\" Condition=\"'$(PublishesBehindBuild)' == 'true'\"><CallTarget Targets=\"Publish\" /></Target><Import Project=\"Sdk.targets\"", StringComparison.Ordinal));
        var application = ApplicationOf(main);
        var build = await BuildAsync(application, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var directory = E2E.NewDirectory("another");
        var sameName = Path.Combine(directory, "Further.dll");
        var otherName = Path.Combine(directory, "Another.dll");
        File.WriteAllText(sameName, "another file");
        File.WriteAllText(otherName, "another file");

        foreach (var project in new[] { main, application })
        {
            foreach (var (file, place) in new[] { (sameName, "plugins/Further.dll"), (otherName, "plugins/Further.dll"), (otherName, "plugins\\further.dll") })
            {
                await RefusedForAsync(file, "publish", project, "--no-build", "-p:Handed=" + file, "-p:Place=" + place);
            }

            var published = await DeliveredAsync("publish", project, "--no-build", "-p:Handed=" + other.AssemblyPath, "-p:Place=plugins/Further.dll");
            Assert.AreEqual(Hashing.Sha256File(other.AssemblyPath), Hashing.Sha256File(Path.Combine(published, "plugins", "Further.dll")));
            published = await DeliveredAsync("publish", project, "--no-build", "-p:Handed=" + otherName, "-p:Place=plugins/Another.dll");
            Assert.IsTrue(File.Exists(Path.Combine(published, "plugins", "Another.dll")));
        }

        await RefusedForAsync(sameName, "publish", application, "-p:Handed=" + sameName, "-p:Place=plugins/Further.dll");
        var output = E2E.NewDirectory("refused");
        var behind = await BuildAsync(main, "-c", "Release", $"-p:PublishDir={output}/", "-p:PublishesBehindBuild=true", "-p:Handed=" + sameName, "-p:Place=plugins/Further.dll");
        Assert.AreNotEqual(0, behind.ExitCode, behind.StandardOutput);
        StringAssert.Contains(behind.StandardOutput, $"error SEL4024: Selvage: {sameName} is not published");
        Assert.IsEmpty(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>A file that the items put into the package. What net11.0 does not load from there is not compared: a reference assembly, and the DLL of another framework.</summary>
    [TestMethod]
    [DataRow("<TargetFramework>net11.0</TargetFramework>")]
    [DataRow("<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    public async Task FileInThePackageUnderTheNameOfAProvenDllHasItsBytes(string framework)
    {
        var (main, other) = CreateWithFurther(framework, "<None Include=\"$(Packed)\" Condition=\"'$(Packed)' != ''\" Pack=\"true\" PackagePath=\"$(Where)\" />");
        var build = await BuildAsync(main, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var another = Path.Combine(E2E.NewDirectory("another"), "Further.dll");
        File.WriteAllText(another, "another file");

        await DeliveredAsync("pack", main, "--no-build", "-p:Packed=" + other.AssemblyPath, "-p:Where=lib/net11.0/more");
        foreach (var place in new[] { "lib/net11.0/more", "tools", "lib/net10.0%3Btools" })
        {
            await RefusedForAsync(another, "pack", main, "--no-build", "-p:Packed=" + another, "-p:Where=" + place);
        }

        foreach (var place in new[] { "ref/net11.0", "lib/net8.0", "lib\\netstandard2.0" })
        {
            await DeliveredAsync("pack", main, "--no-build", "-p:Packed=" + another, "-p:Where=" + place);
        }

        // Nothing is packed, so there is nothing to compare, also in a build that verifies nothing.
        var none = await DotnetAsync("pack", main, "-c", "Debug", "-p:IsPackable=false", "-p:Packed=" + another, "-p:Where=tools");
        Assert.AreEqual(0, none.ExitCode, none.StandardOutput);
    }

    [TestMethod]
    [DataRow("Selvage.Sdk", "")]
    [DataRow("Selvage.Sdk", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    [DataRow("Selvage.Build", "<TargetFramework>net11.0</TargetFramework>")]
    [DataRow("Selvage.Build", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    public async Task DeliveryWithoutABuildNeedsTheProofOfItsBytes(string package, string framework)
    {
        var refuted = Conditional.Replace("RESULT", "1L", StringComparison.Ordinal);
        var fixture = package == "Selvage.Sdk" ? Create(refuted, framework) : CreateWithPackage(refuted, framework: framework);

        var broken = await BuildAsync(fixture, "-c", "Release");
        StringAssert.Contains(broken.StandardOutput, "error SEL2001");
        Assert.IsTrue(File.Exists(fixture.AssemblyPath), "The refuted DLL stays behind.");
        await DeliveryRefusedAsync(fixture);
        await DeliveryRefusedAsync(fixture, "-p:SelvageVerifyOnBuild=false");

        var published = E2E.NewDirectory("published");
        var packed = E2E.NewDirectory("packed");
        async Task Delivered(string configuration, params string[] extra)
        {
            foreach (var (command, target) in Deliveries(fixture))
            {
                var output = command == "publish" ? published : packed;
                var delivery = await DotnetAsync(command, fixture, ["-c", configuration, "-o", output, .. target, .. extra]);
                Assert.AreEqual(0, delivery.ExitCode, command + delivery.StandardOutput);
                Assert.IsFalse(delivery.StandardOutput.Contains("are proven", StringComparison.Ordinal), "No new proof run.");
            }
        }

        File.WriteAllText(fixture.SourcePath, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var proven = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, proven.ExitCode, proven.StandardOutput);
        var receipt = File.ReadAllText(Receipt(fixture));
        await Delivered("Release", "--no-build");

        // A check that confirms the evidence of the build changes nothing about what may be delivered.
        async Task<CliResult> Check() => await fixture.RunAsync("check", OutDir(fixture), "--assembly", "Delivery=" + fixture.AssemblyPath);
        var confirmed = await Check();
        Assert.AreEqual(0, confirmed.ExitCode, confirmed.ToString());
        Assert.AreEqual(receipt, File.ReadAllText(Receipt(fixture)));
        await Delivered("Release", "--no-build");
        File.WriteAllText(fixture.SourcePath, refuted);

        // Debug delivers nothing and takes nothing away. A newer file of it lies in the place in which the Release is delivered below.
        foreach (var (command, target) in Deliveries(fixture))
        {
            StringAssert.Contains((await DotnetAsync(command, fixture, ["-c", "Debug", .. target])).StandardOutput, "error SEL2001");
        }

        await RefusedAsync(fixture, "Debug", NotOptimised("Debug"), "--no-build");
        File.Copy(DllOf(fixture, "Debug"), Path.Combine(published, "Delivery.dll"), overwrite: true);
        File.SetLastWriteTimeUtc(Path.Combine(published, "Delivery.dll"), DateTime.UtcNow);

        await Delivered("Release", "--no-build");
        Assert.AreEqual(receipt, File.ReadAllText(Receipt(fixture)));
        StringAssert.EndsWith(receipt.TrimEnd(), Hashing.Sha256File(Path.Combine(published, "Delivery.dll")));
        StringAssert.EndsWith(receipt.TrimEnd(), PackedSha256(packed));

        // Refused, because the source is no longer the one of the DLL. The bytes are the same, and yet they are not delivered any more.
        var refused = await Check();
        Assert.AreNotEqual(0, refused.ExitCode, refused.ToString());
        StringAssert.Contains(refused.Out, Codes.SourceMismatch);
        Assert.IsFalse(File.Exists(Receipt(fixture)));
        await DeliveryRefusedAsync(fixture);

        // A check proves nothing, so one that says yes later does not bring the receipt back.
        File.WriteAllText(fixture.SourcePath, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var again = await Check();
        Assert.AreEqual(0, again.ExitCode, again.ToString());
        Assert.IsFalse(File.Exists(Receipt(fixture)));
        await DeliveryRefusedAsync(fixture);
    }

    /// <summary>Built once for each of two runtime identifiers. Without an apphost nothing of them has to be downloaded.</summary>
    private const string TwoIdentifiers = "<TargetFramework>net11.0</TargetFramework><RuntimeIdentifiers>linux-x64;linux-musl-x64</RuntimeIdentifiers><UseAppHost>false</UseAppHost>";

    /// <summary>The receipt of a build whose evidence is below this directory of <see cref="OutDir"/>.</summary>
    private static string ReceiptBelow(Fixture fixture, string directory) => Path.Combine(E2E.ProfileDirectory(Path.Combine(OutDir(fixture), directory)), "verified.txt");

    /// <summary>The evidence is as far apart as the DLLs: a build neither deletes the receipt of another one nor takes its place.</summary>
    [TestMethod]
    [DataRow("-p:RuntimeIdentifier=linux-x64", "linux-x64", "-p:RuntimeIdentifier=linux-musl-x64", "linux-musl-x64", "", DisplayName = "two runtime identifiers")]
    [DataRow("-p:Platform=AnyCPU", "", "-p:RuntimeIdentifier=linux-x64", "linux-x64", "", DisplayName = "without and with an identifier")]
    [DataRow("-p:Platform=x64", "x64", "-p:Platform=AnyCPU", "", "", DisplayName = "two platforms")]
    [DataRow("-p:Platform=x64", "x64", "-p:Platform=AnyCPU", "", "<AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>", DisplayName = "two platforms without the framework in the path")]
    public async Task EveryVariantDeliversTheDllOfItsOwnProof(string first, string firstBelow, string second, string secondBelow, string layout)
    {
        var source = Conditional.Replace("RESULT", "0L", StringComparison.Ordinal);
        var fixture = CreateWithPackage(source, framework: TwoIdentifiers + layout);
        async Task Delivered(string variant, string below)
        {
            var receipt = File.ReadAllText(ReceiptBelow(fixture, below)).TrimEnd();
            foreach (var command in new[] { "publish", "pack" })
            {
                var output = E2E.NewDirectory("delivered");
                var delivery = await DotnetAsync(command, fixture, "-c", "Release", "--no-build", "-o", output, variant);
                Assert.AreEqual(0, delivery.ExitCode, command + delivery.StandardOutput);
                StringAssert.EndsWith(receipt, command == "publish" ? Hashing.Sha256File(Path.Combine(output, "Delivery.dll")) : PackedSha256(output));
            }
        }

        foreach (var variant in new[] { first, second })
        {
            var build = await BuildAsync(fixture, "-c", "Release", variant);
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        }

        await Delivered(first, firstBelow);
        await Delivered(second, secondBelow);

        // A wrong method: the second build is refuted, and what the first one proved stays what it was.
        fixture.WriteSource(Conditional.Replace("RESULT", "1L", StringComparison.Ordinal));
        var refuted = await BuildAsync(fixture, "-c", "Release", second);
        Assert.AreNotEqual(0, refuted.ExitCode, refuted.StandardOutput);
        StringAssert.Contains(refuted.StandardOutput, $"{fixture.SourcePath}(11,");
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001");
        Assert.IsFalse(File.Exists(ReceiptBelow(fixture, secondBelow)));
        await DeliveryRefusedAsync(fixture, second);
        await Delivered(first, firstBelow);
    }

    /// <summary>An earlier version left the evidence of every build in <c>obj/selvage</c>. A build with an identifier does not read it there.</summary>
    [TestMethod]
    public async Task ReceiptInTheDirectoryOfAnEarlierVersionIsNotTaken()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), framework: TwoIdentifiers);
        const string identifier = "-p:RuntimeIdentifier=linux-x64";
        var build = await BuildAsync(fixture, "-c", "Release", identifier);
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.IsFalse(Directory.Exists(E2E.ProfileDirectory(OutDir(fixture))), "Nothing of this build is in the directory of a build without an identifier.");

        Directory.CreateDirectory(E2E.ProfileDirectory(OutDir(fixture)));
        File.Move(ReceiptBelow(fixture, "linux-x64"), Receipt(fixture));

        await DeliveryRefusedAsync(fixture, identifier);
        Assert.IsTrue(File.Exists(Receipt(fixture)));
    }

    [TestMethod]
    public async Task DirectoryNamedByTheProjectIsTakenAsItIsAlsoWithAnIdentifier()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), framework: TwoIdentifiers + "<SelvageOutput>$(MSBuildProjectDirectory)/evidence</SelvageOutput>");
        const string identifier = "-p:RuntimeIdentifier=linux-x64";
        var evidence = Path.Combine(fixture.Directory, "evidence");

        var build = await BuildAsync(fixture, "-c", "Release", identifier);

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(evidence).Results.Single().Status);
        Assert.IsFalse(Directory.Exists(OutDir(fixture)));
        var published = E2E.NewDirectory("published");
        var delivery = await DotnetAsync("publish", fixture, "-c", "Release", "--no-build", "-o", published, identifier);
        Assert.AreEqual(0, delivery.ExitCode, delivery.StandardOutput);
        StringAssert.EndsWith(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(evidence), "verified.txt")).TrimEnd(), Hashing.Sha256File(Path.Combine(published, "Delivery.dll")));
    }

    /// <summary>The evidence is in a directory of its own exactly where the DLL is, for the build and for a delivery without one.</summary>
    [TestMethod]
    [DataRow("obj/selvage")]
    [DataRow("obj/selvage", "-p:Platform=AnyCPU")]
    [DataRow("obj/selvage/linux-x64", "-p:RuntimeIdentifier=linux-x64")]
    [DataRow("obj/selvage/linux-x64", "-p:RuntimeIdentifier=linux-x64", "-p:OutputPath=elsewhere/")]
    [DataRow("obj/selvage", "-p:RuntimeIdentifier=linux-x64", "-p:AppendRuntimeIdentifierToOutputPath=false")]
    [DataRow("obj/selvage/x64", "-p:Platform=x64")]
    [DataRow("obj/selvage/x64/linux-x64", "-p:Platform=x64", "-p:RuntimeIdentifier=linux-x64")]
    [DataRow("obj/selvage", "-p:Platform=x64", "-p:AppendPlatformToOutputPath=false")]
    [DataRow("obj/selvage", "-p:AppendTargetFrameworkToOutputPath=false")]
    [DataRow("obj/selvage/x64", "-p:Platform=x64", "-p:AppendTargetFrameworkToOutputPath=false")]
    [DataRow("obj/selvage/linux-x64", "-p:RuntimeIdentifier=linux-x64", "-p:AppendTargetFrameworkToOutputPath=false")]
    [DataRow("obj/selvage/x64/linux-x64", "-p:Platform=x64", "-p:RuntimeIdentifier=linux-x64", "-p:AppendTargetFrameworkToOutputPath=false")]
    [DataRow("obj/selvage", "-p:Platform=x64", "-p:AppendPlatformToOutputPath=false", "-p:AppendTargetFrameworkToOutputPath=false")]
    [DataRow("obj/selvage", "-p:UseArtifactsOutput=true", "-p:Platform=x64")]
    [DataRow("obj/selvage/linux-x64", "-p:UseArtifactsOutput=true", "-p:RuntimeIdentifier=linux-x64")]
    [DataRow("obj/selvage/linux-x64", "-p:UseArtifactsOutput=true", "-p:RuntimeIdentifier=linux-x64", "-p:AppendRuntimeIdentifierToOutputPath=false")]
    [DataRow("obj/selvage", "-p:UseArtifactsOutput=true", "-p:OutputType=Exe", "-p:PublishSingleFile=true", "-p:_IsPublishing=true", DisplayName = "an identifier that is inferred for publishing only")]
    [DataRow("obj/selvage-Production", "-p:Configuration=Production")]
    [DataRow("obj/selvage-Debug", "-p:Configuration=Debug")]
    [DataRow("obj/selvage-x64", "-p:Configuration=x64", DisplayName = "a configuration with the name of a platform")]
    [DataRow("obj/selvage-Production/x64/linux-x64", "-p:Configuration=Production", "-p:Platform=x64", "-p:RuntimeIdentifier=linux-x64")]
    [DataRow("obj/selvage-Production/linux-x64", "-p:Configuration=Production", "-p:UseArtifactsOutput=true", "-p:RuntimeIdentifier=linux-x64")]
    [DataRow("own", "-p:SelvageOutput=own", "-p:Configuration=Production", "-p:Optimize=true", DisplayName = "a directory the project names for every configuration")]
    [DataRow("own/Production", "-p:SelvageOutput=own", "-p:Configuration=Production", DisplayName = "beside the evidence of Release for a build that delivers nothing")]
    [DataRow("own/Debug", "-p:SelvageOutput=own/", "-p:Configuration=Debug", DisplayName = "the same with a slash")]
    [DataRow("own", "-p:SelvageOutput=own", "-p:RuntimeIdentifier=linux-x64", "-p:Platform=x64", DisplayName = "a directory the project names")]
    public async Task EvidenceIsKeptApartWhereTheDllIs(string expected, params string[] properties)
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var asked = await BuildAsync(fixture, ["-p:Configuration=Release", "--no-restore", "-t:_SelvageReceiptPath", "-getProperty:_SelvageReceiptFile", .. properties]);

        Assert.AreEqual(0, asked.ExitCode, asked.StandardOutput);
        Assert.AreEqual($"{expected}/{E2E.Profile}/verified.txt", Path.GetRelativePath(fixture.Directory, Path.Combine(fixture.Directory, asked.StandardOutput.Trim())).Replace('\\', '/'));
    }

    /// <summary>The SDK builds the identifiers of a tool side by side. The names of the packages and of the files in them are its own.</summary>
    [TestMethod]
    public async Task ToolForTwoIdentifiersIsPackedWithTheProvenDlls()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), framework: TwoIdentifiers + "<OutputType>Exe</OutputType><PackAsTool>true</PackAsTool>");
        File.WriteAllText(Path.Combine(fixture.Directory, "Program.cs"), "Console.WriteLine(Delivery.Value(1L));");

        foreach (var options in new[] { ["-m:2"], new[] { "--no-build" } })
        {
            var output = E2E.NewDirectory("tool");
            var pack = await DotnetAsync("pack", fixture, ["-c", "Release", "-o", output, .. options]);
            Assert.AreEqual(0, pack.ExitCode, pack.StandardOutput);
            var digests = new HashSet<string>();
            foreach (var identifier in new[] { "linux-x64", "linux-musl-x64" })
            {
                using var archive = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(output, $"Delivery.{identifier}.*.nupkg").Single());
                using var entry = archive.GetEntry($"tools/net11.0/{identifier}/Delivery.dll")!.Open();
                var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(entry));
                StringAssert.EndsWith(File.ReadAllText(ReceiptBelow(fixture, identifier)).TrimEnd(), digest);
                digests.Add(digest);
            }

            Assert.HasCount(2, digests, "Each identifier has its own DLL.");
        }
    }

    [TestMethod]
    public async Task ApplicationForTwoIdentifiersDeliversTheProvenDllOfEach()
    {
        var library = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), framework: TwoIdentifiers);
        var application = Fixture.Create("Application", "System.Console.WriteLine(Delivery.Value(1L));");
        File.WriteAllText(application.ProjectPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>{TwoIdentifiers}<OutputType>Exe</OutputType></PropertyGroup>
              <ItemGroup><ProjectReference Include="{library.ProjectPath}" /></ItemGroup>
            </Project>
            """);
        string[] identifiers = ["linux-x64", "linux-musl-x64"];
        foreach (var identifier in identifiers)
        {
            var build = await BuildAsync(application, "-c", "Release", "-r", identifier);
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        }

        async Task Delivered(string identifier)
        {
            var published = E2E.NewDirectory("published");
            var delivery = await DotnetAsync("publish", application, "-c", "Release", "--no-build", "-r", identifier, "-o", published);
            Assert.AreEqual(0, delivery.ExitCode, delivery.StandardOutput);
            StringAssert.EndsWith(File.ReadAllText(ReceiptBelow(library, identifier)).TrimEnd(), Hashing.Sha256File(Path.Combine(published, "Delivery.dll")));
        }

        await Delivered(identifiers[0]);
        await Delivered(identifiers[1]);

        library.WriteSource(Conditional.Replace("RESULT", "1L", StringComparison.Ordinal));
        StringAssert.Contains((await BuildAsync(application, "-c", "Release", "-r", identifiers[1])).StandardOutput, "error SEL2001");
        var refused = E2E.NewDirectory("refused");
        var publish = await DotnetAsync("publish", application, "-c", "Release", "--no-build", "-r", identifiers[1], "-o", refused);
        Assert.AreNotEqual(0, publish.ExitCode, publish.StandardOutput);
        StringAssert.Contains(publish.StandardOutput, "error SEL4024");
        Assert.IsFalse(File.Exists(Path.Combine(refused, "Delivery.dll")), "The refuted DLL is not delivered.");
        await Delivered(identifiers[0]);
    }

    [TestMethod]
    public async Task ApplicationThatReferencesTheProjectDeliversOnlyItsProvenDll()
    {
        var library = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var application = Fixture.Create("Application", "System.Console.WriteLine(Delivery.Value(1L));");
        File.WriteAllText(application.ProjectPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
              <ItemGroup><ProjectReference Include="{library.ProjectPath}" /></ItemGroup>
            </Project>
            """);
        var build = await BuildAsync(application, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var published = E2E.NewDirectory("published");
        var delivery = await DotnetAsync("publish", application, "-c", "Release", "--no-build", "-o", published);
        Assert.AreEqual(0, delivery.ExitCode, delivery.StandardOutput);
        StringAssert.EndsWith(File.ReadAllText(Receipt(library)).TrimEnd(), Hashing.Sha256File(Path.Combine(published, "Delivery.dll")));

        File.WriteAllText(library.SourcePath, Conditional.Replace("RESULT", "1L", StringComparison.Ordinal));
        StringAssert.Contains((await BuildAsync(application, "-c", "Release")).StandardOutput, "error SEL2001");

        var refused = E2E.NewDirectory("refused");
        var publish = await DotnetAsync("publish", application, "-c", "Release", "--no-build", "-o", refused);
        Assert.AreNotEqual(0, publish.ExitCode, publish.StandardOutput);
        StringAssert.Contains(publish.StandardOutput, "error SEL4024");
        Assert.IsFalse(File.Exists(Path.Combine(refused, "Delivery.dll")), "The refuted DLL is not delivered.");

        // Nor is one of a configuration without Optimize, also not through another project. The rule holds here; otherwise the build would stop first.
        File.WriteAllText(library.SourcePath, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        foreach (var configuration in new[] { "Debug", "Production" })
        {
            publish = await DotnetAsync("publish", application, "-c", configuration, "-o", refused);
            Assert.AreNotEqual(0, publish.ExitCode, publish.StandardOutput);
            StringAssert.Contains(publish.StandardOutput, "error SEL4024");
            StringAssert.Contains(publish.StandardOutput, NotOptimised(configuration));
            Assert.IsFalse(File.Exists(Path.Combine(refused, "Delivery.dll")), configuration);
        }
    }

    /// <summary>The build refutes its DLL. A run by hand that reads another version of the library must not release it afterwards (issue 329).</summary>
    [TestMethod]
    public async Task RefutedDllIsNotDeliveredAfterARunByHandWithAnotherLibrary()
    {
        var libraries = E2E.NewDirectory("libraries");
        CompilerOptionTests.Library(Path.Combine(libraries, "a"), "K", "public static class K { public const long E = 0; }");
        CompilerOptionTests.Library(Path.Combine(libraries, "b"), "K", "public static class K { public const long E = 1; }");
        var fixture = CreateWithPackage("""
            using Selvage;

            public static class Delivery
            {
                [Verify]
                public static long Value(int amount)
                {
                    Spec.Ensures((long r) => r == K.E);
                    return 0L;
                }
            }
            """);
        AddProperties(fixture, "<Flavor Condition=\"'$(Flavor)' == ''\">a</Flavor>", CompilerOptionTests.Reference(Path.Combine(libraries, "$(Flavor)", "K.dll")));
        StringAssert.Contains((await BuildAsync(fixture, "-c", "Release", "-p:Flavor=b")).StandardOutput, "error SEL2001");
        await DeliveryRefusedAsync(fixture, "-p:Flavor=b");

        var byHand = await fixture.RunAsync("verify", OutDir(fixture), "--assembly", "Delivery=" + fixture.AssemblyPath);

        Assert.AreEqual(ExitCodes.TechnicalError, byHand.ExitCode, byHand.ToString());
        StringAssert.Contains(byHand.All, $"{Codes.SourceMismatch}: The DLL '{fixture.AssemblyPath}' does not come from the project as it was read: "
            + "it was compiled with another version of the reference 'K.dll' than the one the rules were read with.");
        Assert.IsFalse(File.Exists(Receipt(fixture)), "The receipt permits a delivery.");
        await DeliveryRefusedAsync(fixture, "-p:Flavor=b");

        var build = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        byHand = await fixture.RunAsync("verify", OutDir(fixture), "--assembly", "Delivery=" + fixture.AssemblyPath);
        Assert.AreEqual(0, byHand.ExitCode, "Neighbouring case, the library of the build. " + byHand);
        var publish = await DotnetAsync("publish", fixture, "-c", "Release", "--no-build", "-o", E2E.NewDirectory("published"));
        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
    }

    /// <summary>
    /// A target that the project hooks behind the build is no step of it. A publish from there is a delivery like any other, also where the target only takes
    /// the steps that copy the files, or asks for the same project once more.
    /// </summary>
    [TestMethod]
    [DataRow("><CallTarget Targets=\"Publish\" /></Target>")]
    [DataRow("><MSBuild Projects=\"$(MSBuildProjectFullPath)\" Targets=\"Publish\" /></Target>")]
    [DataRow(" DependsOnTargets=\"ComputeFilesToPublish;CopyFilesToPublishDirectory\" />")]
    public async Task PublishFromATargetAfterTheBuildIsADelivery(string publishes)
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath)
            .Replace("<Import Project=\"Sdk.targets\"", "<Target Name=\"Publishes\" AfterTargets=\"Build\"" + publishes + "<Import Project=\"Sdk.targets\"", StringComparison.Ordinal));
        var output = E2E.NewDirectory("published");

        var debug = await BuildAsync(fixture, "-c", "Debug", $"-p:PublishDir={output}/");
        Assert.AreNotEqual(0, debug.ExitCode, debug.StandardOutput);
        StringAssert.Contains(debug.StandardOutput, "error SEL4024");
        StringAssert.Contains(debug.StandardOutput, NotOptimised("Debug"));
        Assert.IsEmpty(Directory.GetFiles(output));

        var release = await BuildAsync(fixture, "-c", "Release", $"-p:PublishDir={output}/");
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        StringAssert.Contains(release.StandardOutput, "are proven");
        Assert.AreEqual(Hashing.Sha256File(fixture.AssemblyPath), Hashing.Sha256File(Path.Combine(output, "Delivery.dll")));

        File.Delete(Path.Combine(output, "Delivery.dll"));
        fixture.WriteSource(Conditional.Replace("RESULT", "1L", StringComparison.Ordinal));
        var refuted = await BuildAsync(fixture, "-c", "Release", $"-p:PublishDir={output}/");
        Assert.AreNotEqual(0, refuted.ExitCode, refuted.StandardOutput);
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001");
        Assert.IsFalse(File.Exists(Path.Combine(output, "Delivery.dll")), "The refuted DLL is not delivered.");
    }

    /// <summary>
    /// The SDK for MSIX packages computes after every build which files a publish would take. Those for iOS, Mac Catalyst and macOS do it within the build, and
    /// there they also take the steps that copy the files.
    /// </summary>
    private const string ComputesPublishItems = "<Target Name=\"_CreateAppBundle\" AfterTargets=\"Build\" DependsOnTargets=\"ComputeFilesToPublish;PublishItemsOutputGroup\" />";
    private const string FillsAnAppBundle = "<PropertyGroup><BuildDependsOn>$(BuildDependsOn);_CreateAppBundle</BuildDependsOn></PropertyGroup>"
        + "<Target Name=\"_CreateAppBundle\" DependsOnTargets=\"ComputeFilesToPublish;CopyFilesToPublishDirectory\" />";

    /// <summary>
    /// A build without Optimize that only asks what would be published delivers nothing, so it succeeds, in the project with the rules and in one that
    /// references it. What copies the files is refused all the same: publishing, packing a tool, and in the project with the rules also a target named by hand.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task BuildThatOnlyComputesPublishItemsIsNoDelivery(bool referenced)
    {
        const string program = "public static class Program { public static void Main() => System.Console.WriteLine(Delivery.Value(1L)); }";
        const string framework = "<TargetFramework>net11.0</TargetFramework>";
        const string tool = framework + "<OutputType>Exe</OutputType><PackAsTool>true</PackAsTool><UseAppHost>false</UseAppHost>";
        var project = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), framework: referenced ? framework : tool);
        if (referenced)
        {
            var library = project;
            project = Fixture.Create("Application", program);
            File.WriteAllText(project.ProjectPath, $"""
                <Project>
                  <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
                  <PropertyGroup>{tool}</PropertyGroup>
                  <ItemGroup><ProjectReference Include="{library.ProjectPath}" /></ItemGroup>
                  <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
                </Project>
                """);
        }
        else
        {
            File.WriteAllText(Path.Combine(project.Directory, "Program.cs"), program);
        }

        File.WriteAllText(project.ProjectPath, File.ReadAllText(project.ProjectPath).Replace("</Project>", ComputesPublishItems + "</Project>", StringComparison.Ordinal));

        foreach (var configuration in new[] { "Debug", "Production", "Release" })
        {
            var build = await BuildAsync(project, "-c", configuration);
            Assert.AreEqual(0, build.ExitCode, configuration + build.StandardOutput);
        }

        async Task Refused(string command, params string[] options)
        {
            var output = E2E.NewDirectory("refused") + "/";
            var delivery = await DotnetAsync(command, project, ["-p:PublishDir=" + output, "-p:PackageOutputPath=" + output, .. options]);
            Assert.AreNotEqual(0, delivery.ExitCode, command + string.Join(' ', options) + delivery.StandardOutput);
            StringAssert.Contains(delivery.StandardOutput, "error SEL4024");
            StringAssert.Contains(delivery.StandardOutput, NotOptimised("Debug"));
            Assert.IsEmpty(Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories), command);
        }

        await Refused("publish", "-c", "Debug");
        await Refused("publish", "-c", "Debug", "--no-build");
        await Refused("pack", "-c", "Debug");
        await Refused("build", "-c", "Debug", "-p:DeployOnBuild=true", "-t:Publish");
        await Refused("msbuild", "-p:Configuration=Debug", "-p:NoBuild=true", "-t:Publish");
        if (!referenced)
        {
            await Refused("msbuild", "-p:Configuration=Debug", "-t:Publish");
            await Refused("msbuild", "-p:Configuration=Debug", "-t:_CopyResolvedFilesToPublishAlways");
            // A single file is already written while the list of the files is made.
            await Refused("build", "-c", "Debug", "-r", System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier, "-t:Build;ComputeFilesToPublish",
                "-p:PublishSingleFile=true", "-p:EnableSingleFileAnalyzer=false", "-p:SelfContained=false", "-p:UseAppHost=true");
        }

        File.WriteAllText(project.ProjectPath, File.ReadAllText(project.ProjectPath).Replace(ComputesPublishItems, FillsAnAppBundle, StringComparison.Ordinal));
        var bundle = E2E.NewDirectory("bundle");
        var debug = await BuildAsync(project, "-c", "Debug", $"-p:PublishDir={bundle}/");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
        Assert.IsTrue(File.Exists(Path.Combine(bundle, "Delivery.dll")));
        await Refused("publish", "-c", "Debug");
        if (!referenced)
        {
            var late = await DotnetAsync("msbuild", project, "-p:Configuration=Debug", "-t:Publish");
            Assert.AreNotEqual(0, late.ExitCode, late.StandardOutput);
            StringAssert.Contains(late.StandardOutput, "error SEL4024");
        }

        var published = E2E.NewDirectory("published");
        var release = await DotnetAsync("publish", project, "-c", "Release", "-o", published);
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        Assert.IsTrue(File.Exists(Path.Combine(published, "Delivery.dll")));
    }

    [TestMethod]
    public async Task BuildKeepsAProofAcrossCheckoutsUnlessDisabled()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var first = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, first.ExitCode, first.StandardOutput);
        StringAssert.Contains(first.StandardOutput, "No approved rules are recorded (selvage.required.json)");
        Assert.IsTrue(E2E.ReadResult(OutDir(fixture)).Results.Single().FreshProof, "There was nothing to keep.");

        var kept = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, kept.ExitCode, kept.StandardOutput);
        StringAssert.Contains(kept.StandardOutput, "1 of 1 proofs were kept (selvage.proofs.json)");
        Assert.IsFalse(E2E.ReadResult(OutDir(fixture)).Results.Single().FreshProof);
        StringAssert.EndsWith(File.ReadAllText(Receipt(fixture)).TrimEnd(), Hashing.Sha256File(fixture.AssemblyPath));
        Assert.AreEqual(File.ReadAllText(Receipt(fixture)).Split(' ')[0], E2E.ReadResult(OutDir(fixture)).Run, "The result names the run of this build.");

        var copy = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var index = Path.Join(fixture.Directory, ProofIndex.FileName);
        var moved = Path.Join(copy.Directory, ProofIndex.FileName);
        File.Copy(index, moved);
        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var checkout = await BuildAsync(copy, "-c", configuration);
            Assert.AreEqual(0, checkout.ExitCode, checkout.StandardOutput);
            StringAssert.Contains(checkout.StandardOutput, "1 of 1 proofs were kept");
            Assert.AreEqual(File.ReadAllText(index), File.ReadAllText(moved));
        }

        var again = await BuildAsync(fixture, "-c", "Release", "-p:SelvageReuseProofs=false");
        Assert.AreEqual(0, again.ExitCode, again.StandardOutput);
        Assert.IsTrue(E2E.ReadResult(OutDir(fixture)).Results.Single().FreshProof);
    }

    [TestMethod]
    public async Task BuildProvesOnlyTheChangedMethodAgainAndDeliversTheNewDll()
    {
        const string source = """
            using Selvage;
            namespace Two;
            public static class Rules
            {
                [Verify]
                public static long Cap(long value)
                {
                    Spec.Ensures((long r) => r <= 100L);
                    return value > 100L ? 100L : value;
                }

                [Verify]
                public static long Floor(long value)
                {
                    Spec.Ensures((long r) => r >= 0L);
                    return value < 0L ? 0L : value;
                }
            }
            """;
        var fixture = CreateWithPackage(source);
        string[] options = ["-c", "Release", "-p:SelvageReuseProofs=true"];
        var first = await BuildAsync(fixture, options);
        Assert.AreEqual(0, first.ExitCode, first.StandardOutput);

        fixture.WriteSource(source.Replace("value < 0L ? 0L : value", "value >= 0L ? value : 0L", StringComparison.Ordinal));
        var second = await BuildAsync(fixture, options);

        Assert.AreEqual(0, second.ExitCode, second.StandardOutput);
        StringAssert.Contains(second.StandardOutput, "1 of 2 proofs were kept (selvage.proofs.json)");
        Assert.IsTrue(E2E.ReadResult(OutDir(fixture)).Results.Single(r => r.FreshProof == true).Rule.StartsWith("FLOOR", StringComparison.Ordinal));
        var delivered = Hashing.Sha256File(fixture.AssemblyPath);
        StringAssert.EndsWith(File.ReadAllText(Receipt(fixture)).TrimEnd(), delivered);
        var published = E2E.NewDirectory("published");
        var publish = await DotnetAsync("publish", fixture, "-c", "Release", "--no-build", "-o", published);
        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        Assert.AreEqual(delivered, Hashing.Sha256File(Path.Combine(published, Path.GetFileName(fixture.AssemblyPath))));

        // A defect in one method stops the build at its line, whatever is kept for the other.
        fixture.WriteSource(source.Replace("value < 0L ? 0L : value", "value", StringComparison.Ordinal));
        var broken = await BuildAsync(fixture, options);
        Assert.AreNotEqual(0, broken.ExitCode, broken.StandardOutput);
        StringAssert.Contains(broken.StandardOutput, "error SEL2001");
        Assert.IsFalse(File.Exists(Receipt(fixture)));
    }

    [TestMethod]
    public async Task ReceiptOfAnEarlierBuildDoesNotCoverALaterOne()
    {
        var source = Conditional.Replace("RESULT", "0L", StringComparison.Ordinal);
        var fixture = CreateWithPackage(source);
        var proven = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, proven.ExitCode, proven.StandardOutput);
        var digest = Hashing.Sha256File(fixture.AssemblyPath);

        // The same source gives the same bytes, but this build proved nothing about them.
        var switchedOff = await BuildAsync(fixture, "-c", "Release", "-p:SelvageVerifyOnBuild=false");
        StringAssert.Contains(switchedOff.StandardOutput, "error SEL4020");
        Assert.AreEqual(digest, Hashing.Sha256File(fixture.AssemblyPath));
        await DeliveryRefusedAsync(fixture);

        // Publishing takes the DLL from obj: compiled again without a build, it is not the one that was proven.
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release")).ExitCode);
        File.WriteAllText(fixture.SourcePath, source.Replace("return 0L", "return 1L", StringComparison.Ordinal));
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release", "-t:Compile")).ExitCode);
        Assert.AreEqual(digest, Hashing.Sha256File(fixture.AssemblyPath));
        var publish = await DotnetAsync("publish", fixture, "-c", "Release", "--no-build");
        Assert.AreNotEqual(0, publish.ExitCode, publish.StandardOutput);
        StringAssert.Contains(publish.StandardOutput, "error SEL4024");
    }

    [TestMethod]
    public async Task DeliveryOfAnotherFrameworkAloneIsRefused()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal), framework: "<TargetFramework>net10.0</TargetFramework>");
        var compiled = await BuildAsync(fixture, "-c", "Release", "-t:Compile;CopyFilesToOutputDirectory");
        Assert.AreEqual(0, compiled.ExitCode, compiled.StandardOutput);

        await DeliveryRefusedAsync(fixture);
    }

    [TestMethod]
    [DataRow("Selvage.Build", "<TargetFramework>net11.0</TargetFramework>")]
    [DataRow("Selvage.Build", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    [DataRow("Selvage.Sdk", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>")]
    public async Task PackageOnBuildIsMadeAfterTheProof(string package, string framework)
    {
        var source = Conditional.Replace("RESULT", "1L", StringComparison.Ordinal);
        framework += "<GeneratePackageOnBuild>true</GeneratePackageOnBuild>";
        var fixture = package == "Selvage.Sdk" ? Create(source, framework) : CreateWithPackage(source, framework: framework);
        var output = Path.Combine(fixture.Directory, "bin", "Release");

        var refuted = await BuildAsync(fixture, "-c", "Release");
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001");
        Assert.IsEmpty(Directory.GetFiles(output, "*.nupkg"));

        File.WriteAllText(fixture.SourcePath, Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var proven = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, proven.ExitCode, proven.StandardOutput);
        Assert.AreEqual(Hashing.Sha256File(fixture.AssemblyPath), PackedSha256(output));

        // Such a project packs in every build, also in one whose DLL is not the proven one.
        var unverified = Path.Combine(fixture.Directory, "bin", "Debug");
        var debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.AreNotEqual(0, debug.ExitCode, debug.StandardOutput);
        StringAssert.Contains(debug.StandardOutput, "error SEL4024");
        StringAssert.Contains(debug.StandardOutput, NotOptimised("Debug"));
        const string way = "<GeneratePackageOnBuild Condition=\"'$(Optimize)' == 'true'\">true</GeneratePackageOnBuild>";
        StringAssert.Contains(debug.StandardOutput, way);
        StringAssert.Contains(debug.StandardOutput, "This line belongs in the project file, below any line there that sets Optimize; in Directory.Build.props Optimize is still empty");
        Assert.IsEmpty(Directory.GetFiles(unverified, "*.nupkg"));

        // The way out that the message names.
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<GeneratePackageOnBuild>true</GeneratePackageOnBuild>", way, StringComparison.Ordinal));
        debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
        Assert.IsEmpty(Directory.GetFiles(unverified, "*.nupkg"));
        File.Delete(Directory.GetFiles(output, "*.nupkg").Single());
        proven = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, proven.ExitCode, proven.StandardOutput);
        Assert.AreEqual(Hashing.Sha256File(fixture.AssemblyPath), PackedSha256(output));
    }

    [TestMethod]
    public async Task PackageNeedsTheSdk11InEveryConfiguration()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var old = await BuildAsync(fixture, "-c", "Debug", "-p:NETCoreSdkVersion=10.0.400");

        Assert.AreNotEqual(0, old.ExitCode);
        StringAssert.Contains(old.StandardOutput, "error SEL4001: Selvage needs the .NET SDK 11; this build runs with 10.0.400");
    }

    /// <summary>An older SDK ends the restore of a net11.0 project with its own NETSDK1045; the SDK package answers first.</summary>
    [TestMethod]
    public async Task SdkPackageNamesTheMissingSdk11AlreadyInTheRestore()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var old = await BuildAsync(fixture, "-c", "Debug", "-p:NETCoreSdkVersion=10.0.400", "-p:NETCoreAppMaximumVersion=10.0");
        Assert.AreNotEqual(0, old.ExitCode);
        StringAssert.Contains(old.StandardOutput, "error SEL4001: Selvage needs the .NET SDK 11; this build runs with 10.0.400");
        Assert.IsFalse(old.StandardOutput.Contains("NETSDK1045", StringComparison.Ordinal), old.StandardOutput);

        var current = await BuildAsync(fixture, "-c", "Debug");
        Assert.AreEqual(0, current.ExitCode, current.StandardOutput);
    }

    /// <summary>
    /// The machine of the refused build has no Lean and the project no Lean package, as before the first build. The archive that is named does
    /// not exist, so an attempt to install Lean would say so.
    /// </summary>
    [TestMethod]
    public async Task SdkOfAnotherFeatureBandIsRefusedBeforeLeanIsFetchedAndAnythingIsProven()
    {
        var pinned = E2E.ReadJson(E2E.LockPath)["verifierSdk"]!;
        var version = Version.Parse(pinned["version"]!.GetValue<string>());
        string Sdk(int patch) => $"{version.Major}.{version.Minor}.{(version.Build / 100 * 100) + patch}";
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var empty = E2E.NewDirectory("home");
        var proofs = Path.Combine(empty, "proofs");
        var saved = new[] { "SELVAGE_HOME", "ELAN_HOME" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        ProcessResult refused;
        try
        {
            foreach (var name in saved.Keys)
            {
                Environment.SetEnvironmentVariable(name, empty);
            }

            refused = await BuildAsync(fixture, "-c", "Release", "-p:NETCoreSdkVersion=" + Sdk(100), "-p:SelvageProofs=" + proofs, "-p:SelvageLeanArchive=" + Path.Combine(empty, "absent.zip"));
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }

        Assert.AreNotEqual(0, refused.ExitCode);
        // MSBuild repeats every error in its summary.
        var error = refused.StandardOutput.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("error SEL4009", StringComparison.Ordinal)).Distinct().Single();
        StringAssert.Contains(error, $"error SEL4009: This build runs with the .NET SDK {Sdk(100)}; the toolchain lock admits {version} (rollForward {pinned["rollForward"]}).");
        StringAssert.Contains(error, $$"""global.json: { "sdk": { "version": "{{version}}", "rollForward": "{{pinned["rollForward"]}}" } }""");
        StringAssert.Contains(refused.StandardOutput, "error SEL4000: Selvage: verification could not be run (code 4). The error before this one names the reason.");
        Assert.DoesNotContain("SEL4001", refused.StandardOutput);
        Assert.IsEmpty(Directory.GetFileSystemEntries(empty), "Neither Lean nor a Lean package was put there.");
        Assert.IsFalse(Directory.Exists(E2E.ProfileDirectory(OutDir(fixture))), "The verification did not start.");

        var debug = await BuildAsync(fixture, "-c", "Debug", "-p:NETCoreSdkVersion=" + Sdk(100));
        Assert.AreNotEqual(0, debug.ExitCode, debug.StandardOutput);
        StringAssert.Contains(debug.StandardOutput, "error SEL4009");

        var admitted = await BuildAsync(fixture, "-c", "Release", "-p:NETCoreSdkVersion=" + Sdk(99));
        Assert.AreEqual(0, admitted.ExitCode, admitted.StandardOutput);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(OutDir(fixture)).Results.Single().Status);
    }

    /// <summary>The archive comes from a target that is hooked before SelvageSetup, as a project does it that fetches it itself.</summary>
    [TestMethod]
    [DataRow("Release", "")]
    [DataRow("Debug", "-Debug")]
    public async Task BuildWithoutLeanStopsBeforeTheVerification(string configuration, string evidence)
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var absent = Path.Combine(fixture.Directory, "absent.zip");
        File.WriteAllText(Path.Combine(fixture.Directory, "Directory.Build.targets"), $"""
            <Project>
              <Target Name="NameArchive" BeforeTargets="SelvageSetup">
                <PropertyGroup><SelvageLeanArchive>{absent}</SelvageLeanArchive></PropertyGroup>
              </Target>
            </Project>
            """);
        var empty = E2E.NewDirectory("home");
        var saved = new[] { "SELVAGE_HOME", "ELAN_HOME" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in saved.Keys)
            {
                Environment.SetEnvironmentVariable(name, empty);
            }

            var build = await BuildAsync(fixture, "-c", configuration, "-v:d", "-p:SelvageLeanArchive=" + absent + ".other");

            Assert.AreNotEqual(0, build.ExitCode);
            Assert.IsTrue(Ran(build, "SelvageDownloadsLean"), build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "error SEL4001: Lean could not be installed");
            StringAssert.Contains(build.StandardOutput, $"--archive \"{absent}\"");
            StringAssert.Contains(build.StandardOutput, "error SEL4000");
            StringAssert.Contains(build.StandardOutput, "Selvage: Lean is needed to prove Value.", "The project was read before (issue 265).");
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(OutDir(fixture) + evidence), "result.json")), "Nothing was decided.");
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    /// <summary>The tool of the package, which has its library next to it.</summary>
    private static Task<ProcessResult> ToolAsync(string package, Fixture fixture, string command, string proofs, string outDir)
        => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["exec", "--roll-forward", "LatestMajor", Path.Combine(package, "tools", "selvage.dll"), command,
            "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--proofs", proofs, "--out", outDir], fixture.Directory, TimeSpan.FromMinutes(30)));

    /// <summary>The directories a build makes, gone as in a fresh checkout. The file with the digests stays.</summary>
    private static void FreshCheckout(Fixture fixture)
    {
        foreach (var directory in new[] { "obj", "bin", "proofs" }.Select(d => Path.Combine(fixture.Directory, d)).Where(Directory.Exists))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Runs with an empty home for Lean and with a Lake that does not exist, or with none named.</summary>
    private static async Task WithoutLeanAsync(string? lake, Func<string, Task> work)
    {
        var empty = E2E.NewDirectory("home");
        var values = new Dictionary<string, string?> { ["SELVAGE_HOME"] = empty, ["ELAN_HOME"] = empty, ["SELVAGE_LAKE"] = lake };
        var saved = values.Keys.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (name, value) in values)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            await work(empty);
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    // issue 265
    [TestMethod]
    public async Task BuildThatKeepsEveryProofNeedsNoLean()
    {
        var fixture = Create(TwoRules(OtherRule));
        var package = Path.Combine(fixture.Directory, "proofs");
        var tool = AsPackage(fixture, package);
        var first = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, first.ExitCode, first.StandardOutput);
        FreshCheckout(fixture);

        await WithoutLeanAsync(Path.Combine(fixture.Directory, "no-lake"), async home =>
        {
            var kept = await BuildAsync(fixture, "-c", "Release");
            Assert.AreEqual(0, kept.ExitCode, kept.StandardOutput);
            Assert.IsFalse(Directory.Exists(package), "Nothing was created.");
            Assert.IsEmpty(Directory.GetFileSystemEntries(home));
            await DeliveredAsync("publish", fixture, "--no-build");
            var check = await ToolAsync(tool, fixture, "check", package, OutDir(fixture));
            Assert.AreEqual(0, check.ExitCode, check.StandardOutput);
        });

        // One changed body: the message names the rule that needs Lean.
        fixture.WriteSource(TwoRules(OtherRule.Replace("return 7;", "return x - x + 7;", StringComparison.Ordinal)));
        await WithoutLeanAsync(null, async _ =>
        {
            var changed = await BuildAsync(fixture, "-c", "Release", "-p:SelvageLeanArchive=" + Path.Combine(fixture.Directory, "absent.zip"));
            Assert.AreNotEqual(0, changed.ExitCode);
            StringAssert.Contains(changed.StandardOutput, "Selvage: Lean is needed to prove Other.");
            StringAssert.Contains(changed.StandardOutput, "error SEL4001: Lean could not be installed");
        });

        // With Lean the package is created once, and one rule is proven.
        var proven = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, proven.ExitCode, proven.StandardOutput);
        StringAssert.Contains(proven.StandardOutput, "1 of 2 proofs were kept");
        Assert.IsTrue(File.Exists(Path.Combine(package, "Selvage.lean")));

        // A library of another version matters only for a rule that is proven.
        var module = Path.Combine(package, "Selvage", "Program.lean");
        File.AppendAllText(module, "-- another version\n");
        var old = File.ReadAllText(module);
        var again = await BuildAsync(fixture, "-c", "Release", "--no-incremental");
        Assert.AreEqual(0, again.ExitCode, again.StandardOutput);
        Assert.AreEqual(old, File.ReadAllText(module), "It was not looked at.");
        fixture.WriteSource(TwoRules(OtherRule.Replace("return 7;", "return 7 + x - x;", StringComparison.Ordinal)));
        var renewed = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, renewed.ExitCode, renewed.StandardOutput);
        Assert.AreNotEqual(old, File.ReadAllText(module), "The library was replaced first.");
    }

    // issue 265
    [TestMethod]
    public async Task ReleaseRunCreatesTheProofPackageThatTheBuildDidNotNeed()
    {
        var fixture = Create(TwoRules(OtherRule));
        var package = Path.Combine(fixture.Directory, "proofs");
        var tool = AsPackage(fixture, package);
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release")).ExitCode);
        await ApproveAsync(fixture, ApprovedOf(fixture));
        FreshCheckout(fixture);
        var build = await BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.IsFalse(Directory.Exists(package));

        // A changed contract is still explained by Lean, and for that the build creates the package first.
        fixture.WriteSource(TwoRules(OtherRule.Replace("r == 7", "r >= 7", StringComparison.Ordinal)));
        var changed = await BuildAsync(fixture, "-c", "Release");
        Assert.AreNotEqual(0, changed.ExitCode);
        StringAssert.Contains(changed.StandardOutput, "error SEL4004");
        StringAssert.Contains(changed.StandardOutput, "Selvage: Lean is needed to say how a changed contract relates to the approved one.");
        StringAssert.Contains(changed.StandardOutput, "weaker");

        fixture.WriteSource(TwoRules(OtherRule));
        FreshCheckout(fixture);
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release")).ExitCode);
        var accept = await ToolAsync(tool, fixture, "accept", package, fixture.NewOut("accept"));
        Assert.AreEqual(0, accept.ExitCode, accept.StandardOutput);
        Assert.IsTrue(File.Exists(Path.Combine(package, "Selvage.lean")));
    }

    /// <summary>
    /// A project has no Lean package any more: all of a machine check their proofs against one compiled library, and it is compared before each run that proves something. Only the first
    /// compilation is a real one; the later ones hand out its result, so that this test does not take minutes for each.
    /// </summary>
    // issue 210
    [TestMethod]
    public async Task ProofsAreCheckedAgainstTheOneLibraryOfTheMachine()
    {
        var first = CreateWithPackage(TwoRules(OtherRule));
        var package = File.ReadAllText(first.ProjectPath).Split("<Import Project=\"")[2].Split("/build/Selvage.Build.props")[0];
        E2E.CopyTree(AppContext.BaseDirectory, Path.Combine(package, "tools"), _ => true);
        var brought = Path.Combine(package, "lean");
        E2E.CopyTree(E2E.NewLibrary(), brought, _ => true);
        var project = Regex.Replace(File.ReadAllText(first.ProjectPath), "<SelvageProofs>.*?</SelvageProofs>", "").Replace(Path.Combine(AppContext.BaseDirectory, "selvage.dll"), Path.Combine(package, "tools", "selvage.dll"), StringComparison.Ordinal);
        File.WriteAllText(first.ProjectPath, project);
        var second = Fixture.Create("Delivery", TwoRules(OtherRule));
        File.WriteAllText(second.ProjectPath, project);
        // What an earlier version left beside the sources is not used and not touched.
        var old = Path.Combine(first.Directory, "proofs", "lakefile.toml");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, "of an earlier version");

        var home = E2E.NewDirectory("home");
        var environment = new Dictionary<string, string?> { ["SELVAGE_HOME"] = home, ["MSBUILDDISABLENODEREUSE"] = "1" };
        Task<ProcessResult> Build(Fixture fixture, params string[] extra)
            => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["build", fixture.ProjectPath, "-nologo", "-v:m", "-c", "Release", "-p:SelvageReuseProofs=false", .. extra], fixture.Directory, TimeSpan.FromMinutes(30), environment));

        // Side by side on a machine without the library.
        var builds = await Task.WhenAll(Build(first), Build(second));
        foreach (var (build, fixture) in builds.Zip(new[] { first, second }))
        {
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
            Assert.IsTrue(E2E.ReadResult(OutDir(fixture)).Results.All(r => r.Status == ResultStatus.Proven));
            Assert.IsEmpty(Directory.EnumerateFiles(fixture.Directory, "*", SearchOption.AllDirectories).Where(f => f != old && Path.GetFileName(f) is var name && (name.Contains(".olean", StringComparison.Ordinal) || name == "lakefile.toml")));
        }

        Assert.AreEqual("of an earlier version", File.ReadAllText(old));
        const string compiling = "Selvage: compiling the Lean library in";
        Assert.HasCount(1, builds.Where(b => b.StandardOutput.Contains(compiling, StringComparison.Ordinal)));
        var entry = Directory.GetDirectories(Path.Combine(home, "library")).Single();
        var saved = E2E.NewDirectory("saved");
        E2E.CopyTree(entry, saved, name => name == ".lake");

        // A release run with the second kernel uses it as well.
        string[] by = ["--project", first.ProjectPath, "--lock", E2E.LockPath];
        Task<ProcessResult> Tool(params string[] arguments)
            => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", [Path.Combine(package, "tools", "selvage.dll"), .. arguments, .. by], first.Directory, TimeSpan.FromMinutes(30), environment));
        var accepted = first.NewOut("accept");
        var accept = await Tool("accept", "--out", accepted);
        Assert.AreEqual(0, accept.ExitCode, accept.StandardOutput + accept.StandardError);
        Assert.DoesNotContain(compiling, accept.StandardOutput);
        // A machine that only checks needs no compiled library.
        var empty = new Dictionary<string, string?>(environment) { ["SELVAGE_HOME"] = E2E.NewDirectory("home") };
        var check = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", [Path.Combine(package, "tools", "selvage.dll"), "check", "--out", OutDir(first), .. by], first.Directory, TimeSpan.FromMinutes(10), empty));
        Assert.AreEqual(0, check.ExitCode, check.StandardOutput + check.StandardError);

        // Robocopy ends with 1 if it copied something, and with 8 or more if it could not.
        environment["SELVAGE_LAKE"] = StandIn.Write(E2E.NewDirectory("lake"), "lake", $"""
            if [ "$1" = build ]; then cp -R "{saved}/.lake" . ; else exec lake "$@"; fi

            """, $"""
            if "%1"=="build" goto build
            lake %*
            exit /b
            :build
            robocopy "{saved}\.lake" .lake /e /njh /njs /nfl /ndl /np >nul
            if errorlevel 8 exit /b 1
            exit /b 0

            """);
        const string olean = ".lake/build/lib/lean/Selvage/Binding.olean";
        var module = Path.Combine(entry, olean);

        // One file more that Lean does not load changes nothing; one changed byte of a module does.
        File.WriteAllText(Path.Combine(entry, "notes.txt"), "");
        var untouched = await Build(first);
        Assert.AreEqual(0, untouched.ExitCode, untouched.StandardOutput);
        Assert.DoesNotContain(compiling, untouched.StandardOutput);
        var bytes = File.ReadAllBytes(module);
        bytes[^1] ^= 1;
        File.WriteAllBytes(module, bytes);
        var renewed = await Build(first);
        Assert.AreEqual(0, renewed.ExitCode, renewed.StandardOutput);
        StringAssert.Contains(renewed.StandardOutput, $"Selvage: '{olean}' in the compiled Lean library {entry} is not the file that belongs there; the library is compiled again.");
        CollectionAssert.AreNotEqual(bytes, File.ReadAllBytes(module));

        // The list of a release that this machine fulfils, and one that it does not.
        var list = Path.Combine(brought, SharedLibrary.ReleaseList);
        File.Copy(Path.Combine(entry, "files.sha256"), list);
        var listed = await Build(first);
        Assert.AreEqual(0, listed.ExitCode, listed.StandardOutput);
        Assert.DoesNotContain(compiling, listed.StandardOutput);
        File.WriteAllLines(list, File.ReadAllLines(list).Select(l => l.EndsWith(olean, StringComparison.Ordinal) ? new string('0', 64) + " " + olean : l));
        var refused = $"SEL4010: '{olean}' of the proof library, compiled on this machine, is not the file that Selvage";
        foreach (var run in new[] { await Build(first), await Tool("verify", "--out", first.NewOut("verify")), await Tool("accept", "--out", first.NewOut("accept")) })
        {
            Assert.AreNotEqual(0, run.ExitCode, run.StandardOutput);
            StringAssert.Contains(run.StandardOutput + run.StandardError, refused);
            Assert.DoesNotContain("rules proven", run.StandardOutput);
        }
    }

    /// <summary>
    /// The proofs of a project with a Lean package of its own are checked against a library in which one definition below the statement is another one. Its sources are untouched, so nothing but
    /// the comparison of the definitions sees it: Lean and the second kernel both accept the proof, and an ordinary verification still does.
    /// </summary>
    // issue 363
    [TestMethod]
    public async Task ReleaseIsRefusedIfADefinitionBehindTheStatementIsAnotherOne()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var package = Path.Combine(fixture.Directory, "own");
        var tool = AsPackage(fixture, package, compiled: true);
        Assert.AreEqual(0, (await BuildAsync(fixture, "-c", "Release")).ExitCode);

        async Task<ResultDocument> AcceptAsync(int exit)
        {
            var directory = fixture.NewOut("accept");
            var accept = await ToolAsync(tool, fixture, "accept", package, directory);
            Assert.AreEqual(exit, accept.ExitCode, accept.StandardOutput + accept.StandardError);
            return E2E.ReadResult(Path.Combine(directory, "run-1"));
        }

        Assert.IsTrue((await AcceptAsync(0)).Released);

        var source = Path.Combine("Selvage", "Program", "Rule.lean");
        var text = File.ReadAllText(Path.Combine(package, source));
        const string definition = "def Contract.Obligation (c : Contract) (body : Image) : Prop :=\n  ";
        Assert.IsTrue(text.Contains(definition, StringComparison.Ordinal));
        var other = E2E.NewDirectory("other");
        var changed = Path.Combine(other, source);
        Directory.CreateDirectory(Path.GetDirectoryName(changed)!);
        File.WriteAllText(changed, text.Replace(definition, definition + "id <| ", StringComparison.Ordinal));
        var olean = Path.Combine(package, ".lake", "build", "lib", "lean", "Selvage", "Program", "Rule.olean");
        var original = File.ReadAllBytes(olean);
        var compiled = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("lake", ["env", "lean", "--root=" + other, "-o", olean, changed], package, TimeSpan.FromMinutes(10)));
        Assert.AreEqual(0, compiled.ExitCode, compiled.StandardOutput + compiled.StandardError);
        CollectionAssert.AreNotEqual(original, File.ReadAllBytes(olean));

        var verify = await ToolAsync(tool, fixture, "verify", package, fixture.NewOut("verify"));
        Assert.AreEqual(0, verify.ExitCode, "What this test is about is seen: " + verify.StandardOutput + verify.StandardError);
        var refused = (await AcceptAsync(ExitCodes.TechnicalError)).Results.Single();
        Assert.AreEqual(Codes.DefinitionsDiffer, refused.Code, refused.Reason);
        StringAssert.Contains(refused.Reason, "Selvage.Program.Contract.Obligation");

        File.WriteAllBytes(olean, original);
        Assert.IsTrue((await AcceptAsync(0)).Released);

        // The way of issue 281: Lake would compile the library from another directory. That is refused before.
        var lakefile = Path.Combine(package, "lakefile.toml");
        File.WriteAllText(lakefile, File.ReadAllText(lakefile).Replace("name = \"Selvage\"", "name = \"Selvage\"\nsrcDir = \"other\"", StringComparison.Ordinal));
        var moved = await ToolAsync(tool, fixture, "accept", package, fixture.NewOut("accept"));
        Assert.AreEqual(ExitCodes.TechnicalError, moved.ExitCode);
        StringAssert.Contains(moved.StandardOutput + moved.StandardError, Codes.LibraryMismatch);
    }

    // issue 209
    [TestMethod]
    [DataRow("proofs")]
    [DataRow("obj/selvage/proofs")]
    public async Task WebProjectPublishesNothingOfTheLeanPackage(string place)
    {
        var fixture = CreateWithPackage(TwoRules(OtherRule) + "\npublic static class Start { public static void Main() { } }\n", "Microsoft.NET.Sdk.Web");
        var package = Path.Combine(fixture.Directory, place);
        Directory.CreateDirectory(package);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed names in the directory of the test
        File.WriteAllText(Path.Combine(package, "lakefile.toml"), "name = \"x\"\n");
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed names in the directory of the test
        File.WriteAllText(Path.Combine(package, "lake-manifest.json"), "{}");
        var target = E2E.NewDirectory("published");
        var publish = await DotnetAsync("publish", fixture, "-c", "Release", "-o", target);
        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        Assert.IsEmpty(Directory.GetFiles(target, "lake*", SearchOption.AllDirectories));
    }
}
