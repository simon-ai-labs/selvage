using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Selvage.Backend.Lean;
using Selvage.Evidence;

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
    private static Fixture Create(string source)
    {
        var sdk = E2E.NewDirectory("sdk");
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Sdk", "Sdk"), Path.Combine(sdk, "Sdk"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "build"), Path.Combine(sdk, "targets"), _ => true);
        Directory.CreateDirectory(Path.Combine(sdk, "contracts"));
        File.Copy(E2E.ContractsDll, Path.Combine(sdk, "contracts", "Selvage.Contracts.dll"));
        var fixture = Fixture.Create("Delivery", source);
        File.WriteAllText(fixture.ProjectPath, $"""
            <Project>
              <Import Project="{sdk}/Sdk/Sdk.props" />
              <PropertyGroup>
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

    private static Task<ProcessResult> BuildAsync(Fixture fixture, params string[] extra)
        => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["build", fixture.ProjectPath, "-nologo", "-v:m", .. extra], fixture.Directory, TimeSpan.FromMinutes(10)));

    private static string OutDir(Fixture fixture) => Path.Combine(fixture.Directory, "obj", "selvage");

    [TestMethod]
    public async Task ContractOfTheActiveBuildIsProvenAboutTheDllOfThisBuild()
    {
        var digests = new HashSet<string>();
        foreach (var (strict, value, line) in new[] { (true, "1L", 0), (true, "0L", 9), (false, "0L", 0), (false, "1L", 11) })
        {
            var fixture = Create(Conditional.Replace("RESULT", value, StringComparison.Ordinal));

            var build = await BuildAsync(fixture, strict ? ["-c", "Release", "-p:DefineConstants=STRICT"] : ["-c", "Release"]);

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

    /// <summary>A handwritten rule next to the one a source generator adds.</summary>
    private const string First = """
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
    private static string Generator(string returns)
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
        var source = $$"""
            [Microsoft.CodeAnalysis.Generator]
            public sealed class Rules : Microsoft.CodeAnalysis.IIncrementalGenerator
            {
                public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context)
                    => context.RegisterPostInitializationOutput(c => c.AddSource("Second.g.cs", {{SymbolDisplay.FormatLiteral(generated, quote: true)}}));
            }
            """;
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { typeof(object).Assembly.Location, Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "netstandard.dll"), typeof(ISymbol).Assembly.Location };
        var file = Path.Combine(E2E.NewDirectory("generator"), "Rules.dll");
        var emit = CSharpCompilation.Create("Rules", [CSharpSyntaxTree.ParseText(source)], references.Select(r => MetadataReference.CreateFromFile(r)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(file);
        Assert.IsTrue(emit.Success, string.Join("\n", emit.Diagnostics));
        return file;
    }

    private static Fixture WithGenerator(string returns)
    {
        var fixture = Create(First);
        SetGenerator(fixture, returns);
        return fixture;
    }

    private static void SetGenerator(Fixture fixture, string returns)
    {
        var project = File.ReadAllText(fixture.ProjectPath);
        var start = project.IndexOf("<ItemGroup Label=\"generator\">", StringComparison.Ordinal);
        project = start < 0 ? project[..project.LastIndexOf("</Project>", StringComparison.Ordinal)] : project[..start];
        File.WriteAllText(fixture.ProjectPath, project + $"<ItemGroup Label=\"generator\"><Analyzer Include=\"{Generator(returns)}\" /></ItemGroup></Project>");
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

        // x + x is only proven where the build checks it; both the DLL and the contract follow the property.
        StringAssert.Contains(plain.StandardOutput, "error SEL3001");
        StringAssert.Contains(plain.StandardOutput, "error SEL3000");
        Assert.AreEqual(0, strict.ExitCode, strict.StandardOutput);
        Assert.AreNotEqual(wrapping, File.ReadAllText(ir));
    }

    [TestMethod]
    public async Task ReleaseBuildWithoutVerificationFailsAndDebugStaysFree()
    {
        var fixture = Create(Conditional.Replace("RESULT", "5L", StringComparison.Ordinal));

        foreach (var property in new[] { "-p:SelvageVerifyOnBuild=false", "-p:SelvageTargetFramework=net10.0" })
        {
            var switchedOff = await BuildAsync(fixture, "-c", "Release", property);
            Assert.AreNotEqual(0, switchedOff.ExitCode, switchedOff.StandardOutput);
            StringAssert.Contains(switchedOff.StandardOutput, "error SEL4020");
        }

        var formerGuard = await BuildAsync(fixture, "-c", "Release", "-p:SELVAGE_INNER=1");
        StringAssert.Contains(formerGuard.StandardOutput, "error SEL2001", "No property makes the build believe that it is an inner one.");

        var debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
    }

    [TestMethod]
    public async Task FrameworkWithoutEvidenceIsStated()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var other = await BuildAsync(fixture, "-c", "Debug", "-p:SelvageTargetFramework=net10.0");
        Assert.AreEqual(0, other.ExitCode, other.StandardOutput);
        StringAssert.Contains(other.StandardOutput, "warning SEL1102");

        var debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.IsFalse(debug.StandardOutput.Contains("SEL1102", StringComparison.Ordinal), debug.StandardOutput);
    }

    [TestMethod]
    public async Task BuildWithoutLockOrProofsNamesTheMissingProperty()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        foreach (var (property, code) in new[] { ("SelvageLock", Codes.ToolchainMismatch), ("SelvageProofs", Codes.ToolFailure) })
        {
            var build = await BuildAsync(fixture, "-c", "Release", $"-p:{property}=");
            Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, $"error {code}: {property} is not set");
        }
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

    /// <summary>
    /// A project as 'dotnet add package Selvage.Build' leaves it: its own SDK, and the two files that NuGet imports
    /// from the package before and after the project file.
    /// </summary>
    private static Fixture CreateWithPackage(string source, string sdk = "Microsoft.NET.Sdk", string framework = "<TargetFramework>net11.0</TargetFramework>")
    {
        var package = E2E.NewDirectory("package");
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "nuget"), Path.Combine(package, "build"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Selvage.Build", "build"), Path.Combine(package, "targets"), _ => true);
        Directory.CreateDirectory(Path.Combine(package, "contracts"));
        File.Copy(E2E.ContractsDll, Path.Combine(package, "contracts", "Selvage.Contracts.dll"));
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
            Assert.IsFalse(Directory.EnumerateFiles(Path.Combine(fixture.Directory, "bin"), "Selvage.Contracts.dll", SearchOption.AllDirectories).Any(), "Nothing of Selvage is delivered.");
        }
    }

    [TestMethod]
    public async Task PackageRefusesAReleaseBuildInWhichNothingCanBeProven()
    {
        var source = Conditional.Replace("RESULT", "5L", StringComparison.Ordinal);
        var other = CreateWithPackage(source, framework: "<TargetFramework>net10.0</TargetFramework>");
        var both = CreateWithPackage(source, framework: "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>");
        var current = CreateWithPackage(source);

        var unproven = await BuildAsync(other, "-c", "Release");
        Assert.AreNotEqual(0, unproven.ExitCode);
        StringAssert.Contains(unproven.StandardOutput, "error SEL4021");
        var debug = await BuildAsync(other, "-c", "Debug");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);

        var refuted = await BuildAsync(both, "-c", "Release");
        StringAssert.Contains(refuted.StandardOutput, "error SEL2001", "One of the frameworks is net11.0 and is verified.");
        Assert.IsFalse(refuted.StandardOutput.Contains("SEL4021", StringComparison.Ordinal), refuted.StandardOutput);

        var switchedOff = await BuildAsync(current, "-c", "Release", "-p:SelvageVerifyOnBuild=false");
        Assert.AreNotEqual(0, switchedOff.ExitCode);
        StringAssert.Contains(switchedOff.StandardOutput, "error SEL4020");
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

    [TestMethod]
    public async Task BuildWithoutLeanStopsBeforeTheVerification()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var absent = Path.Combine(fixture.Directory, "absent.zip");
        var empty = E2E.NewDirectory("home");
        var saved = new[] { "SELVAGE_HOME", "ELAN_HOME" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in saved.Keys)
            {
                Environment.SetEnvironmentVariable(name, empty);
            }

            var build = await BuildAsync(fixture, "-c", "Release", "-p:SelvageLeanArchive=" + absent);

            Assert.AreNotEqual(0, build.ExitCode);
            StringAssert.Contains(build.StandardOutput, "error SEL4001: Lean could not be installed");
            StringAssert.Contains(build.StandardOutput, "error SEL4000");
            Assert.IsFalse(Directory.Exists(E2E.ProfileDirectory(OutDir(fixture))), "The verification did not start.");
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}
