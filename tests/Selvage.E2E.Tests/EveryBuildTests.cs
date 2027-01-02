namespace Selvage.E2E.Tests;

/// <summary>
/// A build without Optimize, such as Debug, verifies its rules like every other one: for its optimised form, which it compiles from its own command line (ADR-41, issue 197).
/// The danger is a second DLL that does not belong to the sources of the build, because it is the one that is proven.
/// </summary>
[TestClass]
public sealed class EveryBuildTests
{
    private const string Method = """
        using Selvage;

        public static class Delivery
        {
            [Verify]
            public static int Next(int a)
            {
                Spec.Ensures((int r) => r == a + 1);
                return RETURN;
            }
        }
        """;

    private const string Clamp = """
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

    private static string Right => Method.Replace("RETURN", "unchecked(a + 1)", StringComparison.Ordinal);
    private static string Wrong => Method.Replace("RETURN", "unchecked(a + 2)", StringComparison.Ordinal);

    [TestMethod]
    public async Task WarningBuildKeepsTheRefutationAndDeliveryChecksTheBytes()
    {
        var fixture = Create(Wrong);
        var config = AddFile(fixture, "selvage.config", """{"debug":"warning"}""");
        var debug = await BuildTests.BuildAsync(fixture, "-c", "Debug");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
        StringAssert.Contains(debug.StandardOutput, "warning SEL2001");
        StringAssert.Contains(debug.StandardOutput, "a = -2147483648");
        StringAssert.Contains(debug.StandardOutput, config);
        Assert.AreEqual(ResultStatus.Refuted, E2E.ReadResult(Evidence(fixture)).Results.Single().Status);
        var strict = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreNotEqual(0, strict.ExitCode, strict.StandardOutput);
        StringAssert.Contains(strict.StandardOutput, "error SEL2001");

        File.WriteAllText(config, """{"release":"warning"}""");
        strict = await BuildTests.BuildAsync(fixture, "-c", "Debug");
        Assert.AreNotEqual(0, strict.ExitCode, strict.StandardOutput);
        StringAssert.Contains(strict.StandardOutput, "error SEL2001");
        var release = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        StringAssert.Contains(release.StandardOutput, "warning SEL2001");
        Assert.IsEmpty(E2E.ReadJson(Path.Join(fixture.Directory, ProofIndex.FileName))["proofs"]!.AsObject());

        async Task Deliver(bool allowed)
        {
            foreach (var verb in new[] { "publish", "pack" })
            {
                var delivery = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet",
                    [verb, fixture.ProjectPath, "-c", "Release", "--no-build"], fixture.Directory, TimeSpan.FromMinutes(10)));
                Assert.AreEqual(allowed, delivery.ExitCode == 0, delivery.StandardOutput);
                StringAssert.Contains(delivery.StandardOutput, allowed ? "warning SEL4024" : "error SEL4024");
            }
        }

        await Deliver(false);
        File.WriteAllText(config, """{"publish":"warning"}""");
        await Deliver(true);
        File.AppendAllText(Dll(fixture, "Release"), "changed");
        File.AppendAllText(Path.Join(fixture.Directory, "obj", "Release", "net11.0", "Delivery.dll"), "changed");
        await Deliver(false);
        File.WriteAllText(config, """{"debug":"warnig"}""");
        StringAssert.Contains((await BuildTests.BuildAsync(fixture, "-c", "Debug")).StandardOutput, "error SEL4031");
    }

    private static string Evidence(Fixture fixture, string configuration = "Debug") => BuildTests.OutDir(fixture) + "-" + configuration;
    private static string Dll(Fixture fixture, string configuration = "Debug") => Path.Combine(fixture.Directory, "bin", configuration, "net11.0", "Delivery.dll");
    private static string Form(Fixture fixture, string configuration = "Debug") => Path.Combine(fixture.Directory, "obj", configuration, "net11.0", "selvage-optimised");

    /// <summary>The second DLL that a build without a change would take again. The marker names its directory.</summary>
    private static string FormDll(Fixture fixture) => Path.Combine(Form(fixture), File.ReadAllText(Form(fixture) + ".marker").Split(' ')[0], "Delivery.dll");

    private static Fixture Create(string source, string framework = "<TargetFramework>net11.0</TargetFramework>")
        => BuildTests.ImportAsNuGetDoes(BuildTests.CreateWithPackage(source, framework: framework));

    private static string AddFile(Fixture fixture, string name, string text)
    {
        var file = Path.Combine(fixture.Directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    /// <summary>Other content under a time before every build. MSBuild alone takes the file for unchanged.</summary>
    private static void WriteOlder(string file, string content)
    {
        File.WriteAllText(file, content);
        File.SetLastWriteTimeUtc(file, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    /// <summary>Builds Debug and says how often the compiler ran and what became of the rules. A proven or refuted DLL is always the second one of this build.</summary>
    private static async Task<ProcessResult> AssertBuildAsync(Fixture fixture, int compilers, bool proven, string because, params string[] options)
    {
        var build = await BuildTests.BuildAsync(fixture, ["-c", "Debug", "-v:d", .. options]);

        because += "\n" + string.Join('\n', build.StandardOutput.Split('\n').Where(l => l.Contains("error ", StringComparison.Ordinal)));
        Assert.HasCount(compilers, Regex.Matches(build.StandardOutput, "Task \"Csc\""), because);
        Assert.AreEqual(proven, build.ExitCode == 0, because);
        Assert.AreEqual(proven, !build.StandardOutput.Contains("error SEL2001", StringComparison.Ordinal), because);
        var results = E2E.ReadResult(Evidence(fixture)).Results;
        Assert.IsTrue(results.All(r => r.Status == ResultStatus.Proven) == proven, because);
        Assert.IsTrue(results.All(r => r.Subject!.AssemblySha256 == Hashing.Sha256File(FormDll(fixture))), because);
        return build;
    }

    /// <summary>What a reader of the output of 'dotnet build' alone learns: the code, the line and the inputs.</summary>
    [TestMethod]
    [DataRow("Debug", "")]
    [DataRow("Production", "")]
    [DataRow("Production", "<Optimize>true</Optimize>")]
    public async Task RuleThatIsNotProvenStopsTheBuild(string configuration, string properties)
    {
        // issue 364: the DLL in the output directory is not the one that was refuted, unless the build optimises.
        var subject = properties.Length > 0 ? "the DLL" : "the optimised form";
        foreach (var (source, code, line, text) in new[]
        {
            (Wrong, "SEL2001", 9, $"Method Next is refuted. Input (a = -2147483648): {subject} returns -2147483646. Violated: "),
            (Sources.Uncovered("int s = a; for (int i = 0; i < 1; i++) { s = unchecked(s + 1); } return s;", "a >= 0 && a <= 1000"), "SEL3001", 0, "Proof open: the automation does not cover this method yet ("),
            (Sources.OutsideTheModel("Same(a) && b"), "SEL1101", 8, ""),
        })
        {
            var fixture = Create(source, framework: "<TargetFramework>net11.0</TargetFramework>" + properties);

            var build = await BuildTests.BuildAsync(fixture, "-c", configuration);

            Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
            var error = build.StandardOutput.Split('\n').First(l => l.Contains($"error {code}: ", StringComparison.Ordinal)).Trim();
            StringAssert.StartsWith(error, fixture.SourcePath + (line == 0 ? "(" : $"({line},"));
            StringAssert.Contains(error, text);
            Assert.DoesNotContain("are proven", build.StandardOutput);
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(Evidence(fixture, configuration)), "verified.txt")));
            var report = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(Evidence(fixture, configuration)), "report.md"));
            Assert.AreEqual(properties.Length == 0, report.Contains("net11.0/Release, the optimised form of the build and not the DLL in its output directory\n", StringComparison.Ordinal), report);
        }
    }

    /// <summary>The first build after 'dotnet add package' has no rule yet. Its errors say what to do and name no report, because there is none; those of a refuted rule name one that is there.</summary>
    // issue 365
    [TestMethod]
    public async Task OnlyAReportThatExistsIsNamed()
    {
        foreach (var (source, code, summary) in new[] { ("public static class Delivery { }", "SEL4019", "SEL4000"), (Wrong, "SEL2001", "SEL2000") })
        {
            var fixture = Create(source);

            var build = await BuildTests.BuildAsync(fixture);

            Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, $"error {code}: ");
            var line = build.StandardOutput.Split('\n').First(l => l.Contains($"error {summary}: ", StringComparison.Ordinal));
            var report = Path.Combine(E2E.ProfileDirectory(Evidence(fixture)), "report.md");
            Assert.AreEqual(File.Exists(report), code == "SEL2001");
            StringAssert.Contains(line, File.Exists(report) ? "Report: " + report : "The error before this one names the reason.");
            Assert.AreEqual(File.Exists(report), line.Contains("Report: ", StringComparison.Ordinal), line);
        }
    }

    /// <summary>The proof is one about the bytecode, so the same proof means that the second compilation gave the bytecode of a Release build. A Debug DLL has another one.</summary>
    [TestMethod]
    [DataRow("Programs/Deliveries.cs", "Days")]
    [DataRow("Reconciliation/Manifests.cs;Reconciliation/Comparison.cs", "RecentFirst")]
    public async Task DebugAndReleaseHaveTheSameProof(string sources, string method)
    {
        var fixture = Create("");
        foreach (var source in sources.Split(';'))
        {
            AddFile(fixture, Path.GetFileName(source), File.ReadAllText(Path.Combine(E2E.RepoRoot, "samples", source)));
        }

        async Task<string> Proof(string configuration, string evidence)
        {
            // Compare the digests returned by Lean itself. A matching line has no verifier report.
            var build = await BuildTests.BuildAsync(fixture, "-c", configuration, "-p:SelvageReuseProofs=false");
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
            var rule = E2E.ReadResult(evidence).Results.Single(r => r.Title == method).Rule;
            return EvidenceJson.Read<JobEvidence>(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(evidence), rule, "evidence.json"))).Verifier!.ProofSha256!;
        }

        Assert.AreEqual(await Proof("Release", BuildTests.OutDir(fixture)), await Proof("Debug", Evidence(fixture)));
    }

    /// <summary>What developers do all day takes nothing away from the Release build that was proven, also if the project puts all evidence into one directory.</summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("<SelvageOutput>$(MSBuildProjectDirectory)/evidence</SelvageOutput>")]
    public async Task DebugLeavesTheProvenReleaseDeliverable(string properties)
    {
        var fixture = Create(Right, framework: "<TargetFramework>net11.0</TargetFramework>" + properties);
        var release = await BuildTests.BuildAsync(fixture, "-c", "Release");
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        var dll = Hashing.Sha256File(Dll(fixture, "Release"));

        fixture.WriteSource(Wrong);
        StringAssert.Contains((await BuildTests.BuildAsync(fixture)).StandardOutput, "error SEL2001");
        fixture.WriteSource(Right);
        Assert.AreEqual(0, (await BuildTests.BuildAsync(fixture)).ExitCode);

        var output = E2E.NewDirectory("published");
        var publish = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["publish", fixture.ProjectPath, "-c", "Release", "--no-build", "-o", output], fixture.Directory, TimeSpan.FromMinutes(10)));
        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        Assert.AreEqual(dll, Hashing.Sha256File(Path.Combine(output, "Delivery.dll")));
    }

    /// <summary>Debugging works as without Selvage: the DLL and its PDB are the ones of a build in which nothing was verified. The second compilation gets the key and the generator too.</summary>
    [TestMethod]
    public async Task DllOfTheBuildIsTheOneWithoutTheVerification()
    {
        var (key, _) = CompilerOptionTests.Key();
        var fixture = CompilerOptionTests.Create(BuildTests.First, $"<SignAssembly>true</SignAssembly><AssemblyOriginatorKeyFile>{key}</AssemblyOriginatorKeyFile>",
            CompilerOptionTests.Reference(CompilerOptionTests.Library(E2E.NewDirectory("library"), "Rules2", "public static class Beside { }")));
        BuildTests.SetGenerator(fixture, "!b");

        var without = await BuildTests.BuildAsync(fixture, "-p:SelvageVerifyOnBuild=false");
        StringAssert.Contains(without.StandardOutput, "error SEL4020");
        Assert.IsFalse(Directory.Exists(Form(fixture)));
        string[] files = [Dll(fixture), Path.ChangeExtension(Dll(fixture), ".pdb")];
        var plain = files.Select(Hashing.Sha256File).ToList();
        Directory.Delete(Path.Combine(fixture.Directory, "bin"), recursive: true);
        Directory.Delete(Path.Combine(fixture.Directory, "obj"), recursive: true);

        await AssertBuildAsync(fixture, compilers: 2, proven: true, "verified");

        CollectionAssert.AreEqual(plain, files.Select(Hashing.Sha256File).ToList());
        CollectionAssert.AreEquivalent(new[] { "Same", "Flip" }, E2E.ReadResult(Evidence(fixture)).Results.Select(r => r.Title).ToList());
        Assert.AreNotEqual(plain[0], Hashing.Sha256File(FormDll(fixture)));
        CollectionAssert.AreEqual(System.Reflection.AssemblyName.GetAssemblyName(Dll(fixture)).GetPublicKey(), System.Reflection.AssemblyName.GetAssemblyName(FormDll(fixture)).GetPublicKey());
        Assert.IsFalse(Directory.EnumerateFiles(fixture.Directory, "*.g.cs", SearchOption.AllDirectories).Any(f => !f.StartsWith(Form(fixture), StringComparison.Ordinal) && f.EndsWith("Second.g.cs", StringComparison.Ordinal)),
            "The compiler of the build itself writes no more files than without Selvage.");
    }

    /// <summary>The symbols of a Release build decide. What only a Debug build does is not proven, and the messages say that another form was.</summary>
    [TestMethod]
    [DataRow("Debug", "DEBUG", true)]
    [DataRow("Debug", "!RELEASE", true)]
    [DataRow("Debug", "RELEASE", false)]
    [DataRow("Debug", "!DEBUG", false)]
    [DataRow("Debug", "OWN", false)]
    [DataRow("Production", "PRODUCTION", false)]
    [DataRow("Production", "RELEASE", true)]
    public async Task SymbolsAreThoseOfARelease(string configuration, string wrongUnder, bool proven)
    {
        var fixture = Create(Right.Replace("        return ", $"#if {wrongUnder}\n        a = unchecked(a + 1);\n#endif\n        return ", StringComparison.Ordinal),
            framework: "<TargetFramework>net11.0</TargetFramework><DefineConstants>$(DefineConstants);OWN</DefineConstants>");

        var build = await BuildTests.BuildAsync(fixture, "-c", configuration);

        Assert.AreEqual(proven, build.ExitCode == 0, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, proven ? "are proven for the optimised form" : "error SEL2001");
    }

    /// <summary>Without DEBUG a variable or a field can be unused. The build has given its warnings; those of the second compilation concern nobody and stop nothing.</summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("[*.cs]\ndotnet_diagnostic.CS0169.severity = error\ndotnet_diagnostic.CS0219.severity = error\ndotnet_diagnostic.CS1998.severity = error\n")]
    public async Task WarningsOfTheOptimisedFormStopNothing(string editorconfig)
    {
        var fixture = Create(Right + """

            public class Counter
            {
                private int calls;
            #if DEBUG
                public int Calls => calls++;
            #endif
                public static async System.Threading.Tasks.Task WaitAsync()
                {
            #if DEBUG
                    await System.Threading.Tasks.Task.Yield();
            #endif
                }

                public static void Run()
                {
                    int only = 1;
            #if DEBUG
                    System.Console.WriteLine(only);
            #endif
                }
            }
            """, framework: "<TargetFramework>net11.0</TargetFramework><TreatWarningsAsErrors>true</TreatWarningsAsErrors>");
        AddFile(fixture, ".editorconfig", "root = true\n" + editorconfig);

        var build = await BuildTests.BuildAsync(fixture);

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.DoesNotContain("CS0169", build.StandardOutput);
        Assert.DoesNotContain("CS0219", build.StandardOutput);
        Assert.DoesNotContain("CS1998", build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "are proven");
    }

    /// <summary>
    /// A source generator that fails is only a warning for the compiler, and its files are missing. If it fails in the second compilation alone, its rules are in the DLL of the build and not in the one that
    /// is verified, so nobody would hear of them.
    /// </summary>
    [TestMethod]
    [DataRow("throw new System.InvalidOperationException(\"only here\");", false)]
    [DataRow("", true)]
    public async Task GeneratorThatFailsInTheOptimisedFormStopsTheBuild(string whenOptimised, bool proven)
    {
        var rule = Right.Replace("Delivery", "Generated", StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal);
        var fixture = BuildTests.Create(Right);
        BuildTests.UseGenerator(fixture, BuildTests.CompiledGenerator($$"""
            [Microsoft.CodeAnalysis.Generator]
            public sealed class Rules : Microsoft.CodeAnalysis.IIncrementalGenerator
            {
                public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context)
                    => context.RegisterSourceOutput(context.CompilationProvider, (c, p) =>
                    {
                        if (p.Options.OptimizationLevel == Microsoft.CodeAnalysis.OptimizationLevel.Release)
                        {
                            {{whenOptimised}}
                        }

                        c.AddSource("Generated.g.cs", {{SymbolDisplay.FormatLiteral(rule, quote: true)}});
                    });
            }
            """));

        for (var i = 0; i < 2; i++)
        {
            var build = await BuildTests.BuildAsync(fixture);

            Assert.AreEqual(proven, build.ExitCode == 0, build.StandardOutput);
            Assert.AreEqual(!proven, build.StandardOutput.Contains("error CS8785: Generator 'Rules' failed to generate source.", StringComparison.Ordinal), build.StandardOutput);
            Assert.AreEqual(!proven, build.StandardOutput.Contains("error SEL4030", StringComparison.Ordinal), build.StandardOutput);
            Assert.AreEqual(proven, build.StandardOutput.Contains("2 rules proven", StringComparison.Ordinal), build.StandardOutput);
            Assert.AreEqual(proven, File.Exists(Path.Combine(E2E.ProfileDirectory(Evidence(fixture)), "verified.txt")));
        }
    }

    /// <summary>
    /// issue 364: a source generator that fails stops every build that verifies, whatever the project says about the warnings CS8784 and CS8785, because the rules in its files would be missing without a word.
    /// One that works, or that only warns itself, stops nothing, also if the project has switched the warnings of the compiler off and makes errors of them.
    /// </summary>
    [TestMethod]
    [DataRow("Release", "fails", "", "CS8785")]
    [DataRow("Release", "fails at the start", "", "CS8784")]
    [DataRow("Release", "fails", "<NoWarn>$(NoWarn);cs8784,CS8785;08785</NoWarn>", "CS8785")]
    [DataRow("Release", "fails", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningsNotAsErrors>CS8784;CS8785</WarningsNotAsErrors>", "CS8785")]
    [DataRow("Release", "fails", "<TreatWarningsAsErrors>false</TreatWarningsAsErrors><WarningLevel>0</WarningLevel>", "CS8785")]
    [DataRow("Debug", "fails", "<NoWarn>8784;8785</NoWarn>", "CS8785")]
    [DataRow("Debug", "fails if optimised", "<NoWarn>8784;8785</NoWarn><WarningLevel>0</WarningLevel>", "CS8785")]
    [DataRow("Release", "warns", "", null)]
    [DataRow("Release", "warns", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningLevel>0</WarningLevel>", null)]
    [DataRow("Debug", "warns", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningLevel>0</WarningLevel>", null)]
    public async Task GeneratorThatFailsStopsEveryVerifiedBuild(string configuration, string generator, string properties, string? error)
    {
        var fixture = Create(Right + "\npublic static class Waiting\n{\n    public static async System.Threading.Tasks.Task WaitAsync()\n    {\n    }\n}\n", framework: "<TargetFramework>net11.0</TargetFramework>" + properties);
        AddFile(fixture, ".editorconfig", "root = true\n[*]\ndotnet_diagnostic.CS8784.severity = none\ndotnet_diagnostic.CS8785.severity = none\n");
        BuildTests.UseGenerator(fixture, FailingGenerator(generator));

        var build = await BuildTests.BuildAsync(fixture, "-c", configuration);

        Assert.AreEqual(error is null, build.ExitCode == 0, build.StandardOutput);
        Assert.AreEqual(error is null, build.StandardOutput.Contains("2 rules proven", StringComparison.Ordinal), build.StandardOutput);
        Assert.DoesNotContain("1 rule proven", build.StandardOutput);
        if (error is not null)
        {
            StringAssert.Contains(build.StandardOutput, $"error {error}: Generator 'Rules' failed to ");
        }
        else
        {
            StringAssert.Contains(build.StandardOutput, "warning GEN001");
            Assert.DoesNotContain("CS1998", build.StandardOutput, "The project has switched the warnings of the compiler off.");
        }
    }

    /// <summary>issue 364: where nothing is verified, a source generator that fails is the warning that the project made of it.</summary>
    [TestMethod]
    [DataRow("", true)]
    [DataRow("<NoWarn>CS8785</NoWarn>", false)]
    public async Task GeneratorThatFailsIsAWarningWhereNothingIsVerified(string properties, bool shown)
    {
        var fixture = Create(Right, framework: "<TargetFramework>net11.0</TargetFramework>" + properties);
        BuildTests.UseGenerator(fixture, FailingGenerator("fails"));

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release", "-t:Compile", "-p:SelvageVerifyOnBuild=false");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(shown, build.StandardOutput.Contains("warning CS8785", StringComparison.Ordinal), build.StandardOutput);
    }

    private static string FailingGenerator(string how)
    {
        var rule = SymbolDisplay.FormatLiteral(Right.Replace("Delivery", "Generated", StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal), quote: true);
        return BuildTests.CompiledGenerator($$"""
            using Microsoft.CodeAnalysis;

            [Generator]
            public sealed class Rules : IIncrementalGenerator
            {
                private const string How = "{{how}}";
                private static readonly DiagnosticDescriptor Own = new DiagnosticDescriptor("GEN001", "own", "own", "own", DiagnosticSeverity.Warning, true);

                public void Initialize(IncrementalGeneratorInitializationContext context)
                {
                    if (How == "fails at the start")
                    {
                        throw new System.InvalidOperationException("start");
                    }

                    context.RegisterSourceOutput(context.CompilationProvider, (c, p) =>
                    {
                        if (How == "fails" || (How == "fails if optimised" && p.Options.OptimizationLevel == OptimizationLevel.Release))
                        {
                            throw new System.InvalidOperationException("work");
                        }

                        if (How == "warns")
                        {
                            c.ReportDiagnostic(Diagnostic.Create(Own, null));
                        }

                        c.AddSource("Generated.g.cs", {{rule}});
                    });
                }
            }
            """);
    }

    [TestMethod]
    public async Task CodeThatNeedsDebugStopsTheBuildAndIsNotProvenLater()
    {
        const string broken = "\npublic static class Trace\n{\n#if DEBUG\n    public const int On = 1;\n#endif\n    public static int Read() => On;\n}\n";
        var fixture = Create(Right);
        await AssertBuildAsync(fixture, compilers: 2, proven: true, "first");

        fixture.WriteSource(Right + broken);
        for (var i = 0; i < 2; i++)
        {
            var build = await BuildTests.BuildAsync(fixture);

            Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(17,33): error CS0103");
            StringAssert.Contains(build.StandardOutput, "error SEL4030: Selvage verifies the optimised form of this build, without the symbol DEBUG, and it does not compile.");
            StringAssert.Contains(build.StandardOutput, "Move what those lines miss out of '#if DEBUG', or put the lines into it."); // issue 365
            Assert.DoesNotContain("are proven", build.StandardOutput);
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(Evidence(fixture)), "verified.txt")));
        }

        WriteOlder(fixture.SourcePath, Wrong);
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "wrong");
    }

    /// <summary>A build in which nothing changed starts no compiler and runs no proof again. Whatever changes, both DLLs are made anew, also if the time of the file is older.</summary>
    [TestMethod]
    [DataRow("Selvage.Build")]
    [DataRow("Selvage.Sdk")]
    public async Task SecondDllAlwaysBelongsToTheSources(string package)
    {
        var fixture = package == "Selvage.Sdk" ? BuildTests.Create(Right) : Create(Right);
        await AssertBuildAsync(fixture, compilers: 2, proven: true, "first");
        var again = await AssertBuildAsync(fixture, compilers: 0, proven: true, "nothing changed");
        StringAssert.Contains(again.StandardOutput, "1 of 1 proofs were kept (selvage.proofs.json)");

        WriteOlder(fixture.SourcePath, Wrong);
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "wrong, with an older time");
        await AssertBuildAsync(fixture, compilers: 0, proven: false, "still wrong");
        WriteOlder(fixture.SourcePath, Right);
        await AssertBuildAsync(fixture, compilers: 2, proven: true, "right again");

        // An option that changes only the bytecode, and back.
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "another option", "-p:CheckForOverflowUnderflow=true", "-p:DefineConstants=X");
        await AssertBuildAsync(fixture, compilers: 2, proven: true, "the option is gone");

        // A build that verifies nothing compiles the wrong source and leaves the second DLL alone.
        WriteOlder(fixture.SourcePath, Wrong);
        StringAssert.Contains((await BuildTests.BuildAsync(fixture, "-p:SelvageVerifyOnBuild=false")).StandardOutput, "error SEL4020");
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "the second DLL is that of the right source");
    }

    /// <summary>What a build that was stopped, or a hand, leaves behind. The second DLL is taken only with a marker that names its bytes and those of the compilation it came from.</summary>
    [TestMethod]
    public async Task SecondDllThatIsNotTheRecordedOneIsNotTaken()
    {
        var fixture = Create(Wrong);
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "wrong");
        fixture.WriteSource(Right);
        await AssertBuildAsync(fixture, compilers: 2, proven: true, "right");
        var (rightDll, rightPdb, rightMarker) = (File.ReadAllBytes(FormDll(fixture)), File.ReadAllBytes(Path.ChangeExtension(FormDll(fixture), ".pdb")), File.ReadAllBytes(Form(fixture) + ".marker"));
        fixture.WriteSource(Wrong);
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "wrong again");

        void PutRight(bool pdb, bool marker)
        {
            File.WriteAllBytes(FormDll(fixture), rightDll);
            if (pdb)
            {
                File.WriteAllBytes(Path.ChangeExtension(FormDll(fixture), ".pdb"), rightPdb);
            }

            if (marker)
            {
                File.WriteAllBytes(Form(fixture) + ".marker", rightMarker);
            }
        }

        PutRight(pdb: false, marker: false);
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "the DLL alone");
        PutRight(pdb: true, marker: false);
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "the DLL with its PDB");
        PutRight(pdb: true, marker: true);
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "all of the earlier build, whose compilation was another one");
        File.Delete(Form(fixture) + ".marker");
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "stopped before the marker was written");
        File.Delete(Path.ChangeExtension(FormDll(fixture), ".pdb"));
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "no PDB");
        Directory.Delete(Form(fixture), recursive: true);
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "no DLL");
        File.Delete(Path.Combine(fixture.Directory, "obj", "Debug", "net11.0", "selvage-generated.marker"));
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "the build itself was stopped");
        await AssertBuildAsync(fixture, compilers: 0, proven: false, "nothing changed");
    }

    /// <summary>What a generator reads is not in the PDB, so only the marker sees it.</summary>
    [TestMethod]
    [DataRow("additional file")]
    [DataRow("reference")]
    [DataRow("changed while the compilers run")]
    public async Task InputThatNoPdbNamesIsSeen(string kind)
    {
        var fixture = BuildTests.Create(Clamp);
        static string Limits(int max) => $"public static class Limits {{ public const int Max = {max}; }}";
        if (kind == "reference")
        {
            var library = CompilerOptionTests.Library(E2E.NewDirectory("used"), "Rules", Limits(100));
            var other = CompilerOptionTests.Library(E2E.NewDirectory("other"), "Rules", Limits(50));
            BuildTests.AddProperties(fixture, "", CompilerOptionTests.Reference(library));
            await AssertBuildAsync(fixture, compilers: 2, proven: true, "first");
            File.Copy(other, library, overwrite: true);
            File.SetLastWriteTimeUtc(library, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            await AssertBuildAsync(fixture, compilers: 2, proven: false, "another library");
            return;
        }

        var file = Path.Combine(fixture.Directory, "limit.txt");
        BuildTests.UseGenerator(fixture, BuildTests.GeneratorOf(file, "Limits.g.cs"));
        BuildTests.AddProperties(fixture, "", $"<AdditionalFiles Include=\"{file}\" />");
        if (kind == "additional file")
        {
            WriteOlder(file, Limits(100));
            await AssertBuildAsync(fixture, compilers: 2, proven: true, "first");
            WriteOlder(file, Limits(50));
            await AssertBuildAsync(fixture, compilers: 2, proven: false, "another file");
            return;
        }

        // The compiler of the build reads the wrong number and the second one the right one. The next build finds the wrong one again, as if nothing had happened.
        var right = AddFile(fixture, "right.txt", Limits(100));
        var wrong = AddFile(fixture, "wrong.txt", Limits(50));
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", $"""
            <Target Name="Swap" AfterTargets="CoreCompile" Condition="'$(Swap)' == 'yes'"><Copy SourceFiles="{right}" DestinationFiles="{file}" /></Target></Project>
            """, StringComparison.Ordinal));
        WriteOlder(file, Limits(50));
        var between = await BuildTests.BuildAsync(fixture, "-p:Swap=yes");
        Assert.AreNotEqual(0, between.ExitCode, between.StandardOutput);
        StringAssert.Contains(between.StandardOutput, "error SEL4027: Selvage: a file that the compiler reads was written while this build ran");
        Assert.DoesNotContain("proven for", between.StandardOutput);
        File.Copy(wrong, file, overwrite: true);
        await AssertBuildAsync(fixture, compilers: 1, proven: false, "the number of the first compiler, whose DLL is still the one of these files");
    }

    /// <summary>The same with a source, which was even put back with its old time before anybody looked.</summary>
    [TestMethod]
    [DataRow("saved", true)]
    [DataRow("saved and put back", true)]
    [DataRow("nothing", false)]
    public async Task FileWrittenBetweenTheCompilersStopsTheBuild(string what, bool stops)
    {
        var fixture = Create(Right);
        var saved = AddFile(fixture, "saved.txt", what == "saved" ? Wrong : Right);
        fixture.WriteSource(Right);
        AddFile(fixture, "Directory.Build.targets", $"""
            <Project><Target Name="Save" AfterTargets="CoreCompile" Condition="'{what}' != 'nothing'">
              <Copy SourceFiles="{saved}" DestinationFiles="{fixture.SourcePath}" />
              <Touch Files="{fixture.SourcePath}" Time="2001-01-01" />
            </Target></Project>
            """);

        var build = await BuildTests.BuildAsync(fixture);

        Assert.AreEqual(stops, build.ExitCode != 0, build.StandardOutput);
        Assert.AreEqual(stops, build.StandardOutput.Contains("error SEL4027", StringComparison.Ordinal), build.StandardOutput);
        Assert.AreEqual(!stops, File.Exists(Path.Combine(E2E.ProfileDirectory(Evidence(fixture)), "verified.txt")));
    }

    /// <summary>
    /// Another build of the same project with other inputs runs in the same directories while this one is on its way, as if two projects referred to it with different properties.
    /// Each proves or refutes the DLL of its own inputs. The inner build stands for the other one, at every point where this one has something to lose.
    /// </summary>
    [TestMethod]
    [DataRow("CoreCompile", true)]
    [DataRow("CoreCompile", false)]
    [DataRow("SelvageCompilesOptimisedForm", true)]
    [DataRow("SelvageCompilesOptimisedForm", false)]
    public async Task BuildWithOtherPropertiesInBetweenChangesNothing(string after, bool proven)
    {
        // The other build is always right. Its limit is another one, so its DLL is another one as well.
        var fixture = Create("""
            using Selvage;

            public static class Delivery
            {
                [Verify]
                public static int Clamp(int a)
                {
                    Spec.Ensures((int r) => r <= 100);
            #if INNER
                    return a > 90 ? 90 : a;
            #elif WRONG
                    return a > 200 ? 200 : a;
            #else
                    return a > 100 ? 100 : a;
            #endif
                }
            }
            """);
        BuildTests.AddProperties(fixture, "<DefineConstants>$(DefineConstants);$(Which)</DefineConstants>", "");
        AddFile(fixture, "Directory.Build.targets", $"""
            <Project><Target Name="Other" AfterTargets="{after}" Condition="'$(Which)' != 'INNER'">
              <MSBuild Projects="$(MSBuildProjectFullPath)" Targets="Build" Properties="Which=INNER" />
            </Target></Project>
            """);

        var both = await BuildTests.BuildAsync(fixture, "-v:d", proven ? "-p:Which=RIGHT" : "-p:Which=WRONG");

        Assert.HasCount(4, Regex.Matches(both.StandardOutput, "Task \"Csc\""), both.StandardOutput);
        Assert.AreEqual(proven, both.ExitCode == 0, both.StandardOutput);
        Assert.AreEqual(!proven, both.StandardOutput.Contains("error SEL2001: Method Clamp is refuted. Input (a = 101): the optimised form returns 101.", StringComparison.Ordinal), both.StandardOutput);
        var subject = E2E.ReadResult(Evidence(fixture)).Results.Single().Subject!.AssemblySha256;
        Assert.HasCount(1, Directory.EnumerateFiles(Form(fixture), "Delivery.dll", SearchOption.AllDirectories).Where(f => Hashing.Sha256File(f) == subject), "The last verification is that of this build.");

        // Neither of the two leaves something that the next build could take for its own.
        foreach (var (which, right) in new[] { ("RIGHT", true), ("WRONG", false) })
        {
            var next = await BuildTests.BuildAsync(fixture, "-p:Which=" + which);
            Assert.AreEqual(right, next.ExitCode == 0, next.StandardOutput);
        }
    }

    /// <summary>
    /// Several projects refer to one with different properties, and MSBuild builds it for each at the same time. The compiler of .NET cannot write one file twice at once, with or without
    /// Selvage, so nothing is left to compile here. What remains is what Selvage does: each verifies in the same directory and needs its own receipt.
    /// </summary>
    [TestMethod]
    [DataRow("Debug")]
    [DataRow("Release")]
    public async Task ReferencesWithDifferentPropertiesAreVerifiedAtTheSameTime(string configuration)
    {
        var fixture = Create(Right);
        Assert.AreEqual(0, (await BuildTests.BuildAsync(fixture, "-c", configuration)).ExitCode);
        var solution = Fixture.Create("Solution", "public static class Nothing;");
        File.WriteAllText(solution.ProjectPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup>
                {string.Concat(Enumerable.Range(1, 4).Select(i => $"<ProjectReference Include=\"{fixture.ProjectPath}\" AdditionalProperties=\"Number={i}\" ReferenceOutputAssembly=\"false\" />"))}
              </ItemGroup>
            </Project>
            """);

        var build = await BuildTests.BuildAsync(solution, "-c", configuration, "-m:4");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.HasCount(4, Regex.Matches(build.StandardOutput, "Selvage: all rules of Delivery are proven"), build.StandardOutput);
    }

    /// <summary>An editor asks for the compiler inputs all the time. That compiles nothing and leaves what the last build recorded.</summary>
    [TestMethod]
    public async Task DesignTimeBuildCompilesNothing()
    {
        var fixture = Create(Right);
        async Task Ask()
        {
            var design = await BuildTests.BuildAsync(fixture, "-v:d", "-t:Compile", "-p:DesignTimeBuild=true", "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-p:BuildingInsideVisualStudio=true");
            Assert.AreEqual(0, design.ExitCode, design.StandardOutput);
            Assert.DoesNotContain("optimised-form", design.StandardOutput);
            Assert.DoesNotContain("Target \"SelvageVerify\"", design.StandardOutput);
        }

        await Ask();
        Assert.IsFalse(Directory.Exists(Form(fixture)));
        await AssertBuildAsync(fixture, compilers: 2, proven: true, "first");
        await Ask();
        await AssertBuildAsync(fixture, compilers: 0, proven: true, "after the editor asked");
    }

    /// <summary>
    /// Tools that read a project as an editor does, such as Buildalyzer and with it Stryker.NET, ask for the target Build. The compiler does not run there either, so there is nothing to verify.
    /// Such a build says nothing about the rules and leaves no receipt. One in which only the compiler is switched off is an ordinary build, and it fails.
    /// </summary>
    // issue 365
    [TestMethod]
    public async Task DesignTimeBuildOfTheTargetBuildProvesNothingAndPermitsNothing()
    {
        string[] design = ["-v:d", "-c", "Release", "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-p:SkipCopyBuildProduct=true", "-p:CopyBuildOutputToOutputDirectory=false", "-p:CopyOutputSymbolsToOutputDirectory=false"];
        var fixture = Create(Right);
        var receipt = Path.Combine(E2E.ProfileDirectory(BuildTests.OutDir(fixture)), "verified.txt");
        Assert.AreEqual(0, (await BuildTests.BuildAsync(fixture, "-c", "Release")).ExitCode);
        Assert.IsTrue(File.Exists(receipt));
        fixture.WriteSource(Wrong);

        var asked = await BuildTests.BuildAsync(fixture, [.. design, "-p:DesignTimeBuild=true"]);

        Assert.AreEqual(0, asked.ExitCode, asked.StandardOutput);
        Assert.DoesNotContain("Target \"SelvageVerify\"", asked.StandardOutput);
        Assert.DoesNotContain("proven", asked.StandardOutput);
        Assert.IsFalse(File.Exists(receipt));

        var ordinary = await BuildTests.BuildAsync(fixture, design);
        Assert.AreNotEqual(0, ordinary.ExitCode, ordinary.StandardOutput);
        StringAssert.Contains(ordinary.StandardOutput, "error SEL4000");
    }

    /// <summary>A web project publishes every JSON file below it that no exclusion names. With its obj somewhere else the SDK does not leave out the one with the evidence, which every Debug build writes.</summary>
    // issue 365
    [TestMethod]
    public async Task EvidenceIsNotPublishedWithAWebProject()
    {
        var fixture = BuildTests.CreateWithPackage(Right, "Microsoft.NET.Sdk.Web");
        AddFile(fixture, "Program.cs", "var app = WebApplication.Create(args); app.MapGet(\"/\", () => Delivery.Next(1)); app.Run();");
        AddFile(fixture, "Directory.Build.props", $"<Project><PropertyGroup><BaseIntermediateOutputPath>{E2E.NewDirectory("elsewhere")}/</BaseIntermediateOutputPath></PropertyGroup></Project>");
        var debug = await BuildTests.BuildAsync(fixture, "-p:OutputType=Exe");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
        Assert.IsTrue(File.Exists(Path.Combine(E2E.ProfileDirectory(Evidence(fixture)), "result.json")));

        var output = E2E.NewDirectory("published");
        for (var i = 0; i < 2; i++)
        {
            var publish = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["publish", fixture.ProjectPath, "-c", "Release", "-p:OutputType=Exe", "-o", output], fixture.Directory, TimeSpan.FromMinutes(10)));
            Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        }

        Assert.IsTrue(File.Exists(Path.Combine(output, "Delivery.dll")));
        CollectionAssert.DoesNotContain(Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToList(), "result.json");
        Assert.IsFalse(Directory.Exists(Path.Combine(output, "obj")));
    }

    /// <summary>
    /// Where a plain build worked before every build was verified and cannot be verified now, the message names the cause and the way out: an app of a single file ('dotnet run app.cs', which hands
    /// over the first two properties), a project for a platform, and a directory for the evidence that cannot be created, as in a read-only project directory.
    /// </summary>
    // issue 365
    [TestMethod]
    [DataRow("SEL4019", "dotnet project convert \"app.cs\"", "-p:FileBasedProgram=true", "-p:EntryPointFilePath=app.cs")]
    [DataRow("SEL4021", "move the methods with rules into a project that builds net11.0", "-p:TargetFramework=net10.0")]
    [DataRow("SEL4010", "name a writable one in the property SelvageOutput", "-p:SelvageOutput=Code.cs/evidence")]
    public async Task BuildThatCannotBeVerifiedSaysWhatToDo(string code, string advice, params string[] options)
    {
        var fixture = Create(Right);

        var build = await BuildTests.BuildAsync(fixture, options);

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        var error = build.StandardOutput.Split('\n').First(l => l.Contains($"error {code}: ", StringComparison.Ordinal));
        StringAssert.Contains(error, advice);
        Assert.DoesNotContain("MSB4018", build.StandardOutput);
        Assert.DoesNotContain("are proven", build.StandardOutput);

        var neighbour = await BuildTests.BuildAsync(fixture);
        Assert.AreEqual(0, neighbour.ExitCode, neighbour.StandardOutput);
    }

    /// <summary>
    /// A machine without Lean, and a project without a Lean package. Without any rule the build says so and has fetched and written nothing. A rule that only a generator or a further project has
    /// is one, so the build goes on to Lean: the archive that is named does not exist, and the message about it shows that.
    /// </summary>
    // issue 365
    [TestMethod]
    [DataRow("none", "Debug", "SEL4019")]
    [DataRow("none", "Release", "SEL4019")]
    [DataRow("own", "Debug", "SEL4001")]
    [DataRow("warning", "Debug", "SEL4001")]
    [DataRow("generated", "Debug", "SEL4001")]
    [DataRow("further", "Debug", "SEL4001")]
    public async Task ProjectWithoutARuleStopsBeforeLeanIsFetched(string rule, string configuration, string expected)
    {
        var fixture = Create(rule is "own" or "warning" ? Right : "public static class Delivery { public static bool Verify(bool a) => a; }");
        if (rule == "warning")
        {
            AddFile(fixture, "selvage.config", """{"debug":"warning"}""");
        }
        else if (rule == "generated")
        {
            BuildTests.SetGenerator(fixture, "!b");
        }
        else if (rule == "further")
        {
            var other = Fixture.Create("Other", Right.Replace("Delivery", "Other", StringComparison.Ordinal));
            BuildTests.AddProperties(fixture, "", $"<SelvageProject Include=\"{other.ProjectPath}\" />");
        }

        var empty = E2E.NewDirectory("home");
        var saved = new[] { "SELVAGE_HOME", "ELAN_HOME" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        ProcessResult build;
        try
        {
            foreach (var name in saved.Keys)
            {
                Environment.SetEnvironmentVariable(name, empty);
            }

            build = await BuildTests.BuildAsync(fixture, "-c", configuration, "-p:SelvageProofs=" + Path.Combine(empty, "proofs"), "-p:SelvageLeanArchive=" + Path.Combine(empty, "absent.zip"));
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        var codes = Regex.Matches(build.StandardOutput, "error (SEL[0-9]+)").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(new[] { "SEL4000", expected }, codes, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "error SEL4000: Selvage: verification could not be run");
        Assert.IsFalse(Directory.Exists(Path.Combine(empty, "proofs")), "No Lean package was written.");
        if (expected == "SEL4019")
        {
            Assert.IsEmpty(Directory.GetFileSystemEntries(empty), "Nothing was put where Lean belongs.");
        }
    }

    /// <summary>Lean is on the machine and the project has no Lean package yet: compiling the library for it would take a minute, and the package would stay in the project.</summary>
    // issue 365
    [TestMethod]
    public async Task ProjectWithoutARuleGetsNoLeanPackage()
    {
        var fixture = Create("public static class Delivery { }");
        var proofs = Path.Combine(fixture.Directory, "proofs");

        var build = await BuildTests.BuildAsync(fixture, "-p:SelvageProofs=" + proofs);

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "error SEL4019: No method in the given projects carries a [Verify] attribute");
        Assert.DoesNotContain("MSB3073", build.StandardOutput);
        Assert.IsFalse(Directory.Exists(proofs));
    }

    /// <summary>A web project takes every JSON file beside it for content. The approved rules are for the people who work on the project; they stay visible in it and are not delivered.</summary>
    // issue 365
    [TestMethod]
    public async Task ApprovedRulesAreNotDeliveredWithAWebProject()
    {
        var fixture = BuildTests.CreateWithPackage(Right, "Microsoft.NET.Sdk.Web");
        AddFile(fixture, "Program.cs", "var app = WebApplication.Create(args); app.MapGet(\"/\", () => Delivery.Next(1)); app.Run();");
        AddFile(fixture, "appsettings.json", "{ }");
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        Assert.AreEqual(0, (await BuildTests.BuildAsync(fixture, "-c", "Release", "-p:OutputType=Exe")).ExitCode);
        var approve = await fixture.RunAsync("approve", fixture.NewOut("approve"), "--required", required);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());
        var output = E2E.NewDirectory("published");

        var publish = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["publish", fixture.ProjectPath, "-c", "Release", "-p:OutputType=Exe", "-o", output], fixture.Directory, TimeSpan.FromMinutes(10)));

        Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
        StringAssert.Contains(publish.StandardOutput, "all approved in selvage.required.json");
        var delivered = Directory.EnumerateFiles(output, "*.json", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(Path.Combine(fixture.Directory, "bin"), "*.json", SearchOption.AllDirectories)).Select(Path.GetFileName).ToList();
        CollectionAssert.Contains(delivered, "appsettings.json");
        CollectionAssert.DoesNotContain(delivered, "selvage.required.json");
        var items = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["msbuild", fixture.ProjectPath, "-nologo", "-getItem:None"], fixture.Directory, TimeSpan.FromMinutes(10)));
        StringAssert.Contains(items.StandardOutput, "\"Identity\": \"selvage.required.json\"");
    }

    /// <summary>The DLL of the project and of what it refers to lie in different directories now. The runtime that tries the inputs still finds them.</summary>
    [TestMethod]
    public async Task ReferencedProjectIsFoundWhenInputsAreTried()
    {
        var library = Fixture.Create("Rates", "namespace Rates; public static class Rate { public static int Of(int a) => a; }");
        var fixture = Create(Method.Replace("RETURN", "Rates.Rate.Of(a)", StringComparison.Ordinal));
        BuildTests.AddProperties(fixture, "", $"<ProjectReference Include=\"{library.ProjectPath}\" />");

        var build = await BuildTests.BuildAsync(fixture);

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(9,9): error SEL2001: Method Next is refuted. Input (a = -2147483648): the optimised form returns -2147483648.");
    }

    /// <summary>The tool builds a further project itself, in the configuration of the build, and verifies its optimised form as well.</summary>
    [TestMethod]
    [DataRow("DEBUG", true)]
    [DataRow("RELEASE", false)]
    public async Task FurtherProjectIsVerifiedInItsOptimisedForm(string wrongUnder, bool proven)
    {
        var other = Fixture.Create("Other", Right.Replace("Delivery", "Other", StringComparison.Ordinal).Replace("        return ", $"#if {wrongUnder}\n        a = unchecked(a + 1);\n#endif\n        return ", StringComparison.Ordinal));
        var fixture = Create(Right);
        BuildTests.AddProperties(fixture, "", $"<SelvageProject Include=\"{other.ProjectPath}\" />");

        for (var i = 0; i < 2; i++)
        {
            var build = await BuildTests.BuildAsync(fixture);

            Assert.AreEqual(proven, build.ExitCode == 0, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, proven ? "2 rules proven" : $"{other.SourcePath}(12,9): error SEL2001");
        }
    }

    /// <summary>
    /// issue 364: the tool builds a further project without the package. A file that is written while its first compiler runs, and put back to its old time, stops that build as well: the two DLLs are of
    /// other sources.
    /// </summary>
    [TestMethod]
    [DataRow("true", true)]
    [DataRow("false", false)]
    public async Task FileOfAFurtherProjectWrittenBetweenTheCompilersStopsTheBuild(string saves, bool stops)
    {
        var right = Right.Replace("Delivery", "Other", StringComparison.Ordinal);
        var other = Fixture.Create("Other", stops ? Wrong.Replace("Delivery", "Other", StringComparison.Ordinal) : right);
        File.SetLastWriteTimeUtc(other.SourcePath, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var saved = AddFile(other, "saved.txt", right);
        File.WriteAllText(other.ProjectPath, File.ReadAllText(other.ProjectPath).Replace("</Project>", $"""
            <Target Name="Save" AfterTargets="CoreCompile" Condition="{saves} and '$(SkipCompilerExecution)' != 'true'">
              <Copy SourceFiles="{saved}" DestinationFiles="{other.SourcePath}" />
              <Touch Files="{other.SourcePath}" Time="2001-01-01" />
            </Target></Project>
            """, StringComparison.Ordinal));
        var fixture = Create(Right);
        BuildTests.AddProperties(fixture, "", $"<SelvageProject Include=\"{other.ProjectPath}\" />");

        // The tool asks for the output of the project first, without the compiler; the file is only written once a compiler runs.
        var build = await BuildTests.BuildAsync(fixture);

        Assert.AreEqual(stops, build.ExitCode != 0, build.StandardOutput);
        Assert.AreEqual(stops, build.StandardOutput.Contains("SEL4027: Selvage: a file that the compiler reads was written while this build ran", StringComparison.Ordinal), build.StandardOutput);
    }

    /// <summary>A response file stands last and wins over the options of the optimised form, so the build says that it cannot be made.</summary>
    [TestMethod]
    public async Task ResponseFileThatDefinesDebugIsRefused()
    {
        var fixture = Create(Right, framework: "<TargetFramework>net11.0</TargetFramework><CompilerResponseFile>compiler.rsp</CompilerResponseFile>");
        AddFile(fixture, "compiler.rsp", "/define:DEBUG\n");
        var build = await BuildTests.BuildAsync(fixture);
        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, $"error {Codes.CatalogInvalid}: ");
        StringAssert.Contains(build.StandardOutput, "have a response file that defines the symbol DEBUG");

        AddFile(fixture, "compiler.rsp", "/checked+\n");
        await AssertBuildAsync(fixture, compilers: 2, proven: false, "The option of the response file is that of the second DLL too.");
    }
}
