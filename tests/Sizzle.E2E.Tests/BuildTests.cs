using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Sizzle.Backend.Lean;
using Sizzle.Evidence;

namespace Sizzle.E2E.Tests;

/// <summary>
/// dotnet build with the files of Sizzle.Sdk: the contract that the compiler of this very build saw is the
/// one that is proven, and a Release build cannot leave the verification out.
/// </summary>
[TestClass]
public sealed class BuildTests
{
    private const string Conditional = """
        using Sizzle;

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
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Sizzle.Sdk", "Sdk"), Path.Combine(sdk, "Sdk"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Sizzle.Build", "build"), Path.Combine(sdk, "targets"), _ => true);
        Directory.CreateDirectory(Path.Combine(sdk, "lib", "netstandard2.0"));
        File.Copy(E2E.ContractsDll, Path.Combine(sdk, "lib", "netstandard2.0", "Sizzle.Contracts.dll"));
        var fixture = Fixture.Create("Delivery", source);
        File.WriteAllText(fixture.ProjectPath, $"""
            <Project>
              <Import Project="{sdk}/Sdk/Sdk.props" />
              <PropertyGroup>
                <SizzleCommand>dotnet exec --roll-forward LatestMajor "{Path.Combine(AppContext.BaseDirectory, "sizzle.dll")}"</SizzleCommand>
                <SizzleLock>{E2E.LockPath}</SizzleLock>
                <SizzleProofs>{E2E.ProofRoot}</SizzleProofs>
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

    private static string OutDir(Fixture fixture) => Path.Combine(fixture.Directory, "obj", "sizzle");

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
                StringAssert.Contains(build.StandardOutput, "error SIZ2001");
                StringAssert.Contains(build.StandardOutput, "error SIZ2000");
                StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}({line},", "The violated clause is the active one.");
            }
        }

        Assert.HasCount(2, digests);
    }

    /// <summary>A handwritten rule next to the one a source generator adds.</summary>
    private const string First = """
        using Sizzle;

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
            using Sizzle;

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
        File.WriteAllText(fixture.ProjectPath, project.Replace("<ItemGroup>\n    <Compile", $"<Import Project=\"{sdk}/targets/Sizzle.Build.targets\" />\n  <ItemGroup>\n    <Compile"));
        StringAssert.Contains(File.ReadAllText(fixture.ProjectPath), "Sizzle.Build.targets");

        var build = await BuildAsync(fixture, "-c", "Release");

        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        Assert.HasCount(2, E2E.ReadResult(OutDir(fixture)).Results);
        Assert.IsEmpty(Directory.EnumerateFileSystemEntries(fixture.Directory, "sizzle-generated*").ToList());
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
                await Rejected("-p:SizzleTimeoutSeconds=" + value, value == "86401" ? "SIZ4000" : Codes.InvalidArguments);
            }

            await Rejected("-p:SizzleProfile=../x", Codes.InvalidArguments);
            // A command that ends with success and has checked nothing.
            await Rejected("-p:SizzleCommand=echo", "SIZ4022");
        }

        await AllRejected();
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(OutDir(fixture)), "result.json")));

        var valid = await BuildAsync(fixture, "-c", "Release", "-p:SizzleTimeoutSeconds=300");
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
            using Sizzle;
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
        StringAssert.Contains(plain.StandardOutput, "error SIZ3001");
        StringAssert.Contains(plain.StandardOutput, "error SIZ3000");
        Assert.AreEqual(0, strict.ExitCode, strict.StandardOutput);
        Assert.AreNotEqual(wrapping, File.ReadAllText(ir));
    }

    [TestMethod]
    public async Task ReleaseBuildWithoutVerificationFailsAndDebugStaysFree()
    {
        var fixture = Create(Conditional.Replace("RESULT", "5L", StringComparison.Ordinal));

        foreach (var property in new[] { "-p:SizzleVerifyOnBuild=false", "-p:SizzleTargetFramework=net10.0" })
        {
            var switchedOff = await BuildAsync(fixture, "-c", "Release", property);
            Assert.AreNotEqual(0, switchedOff.ExitCode, switchedOff.StandardOutput);
            StringAssert.Contains(switchedOff.StandardOutput, "error SIZ4020");
        }

        var formerGuard = await BuildAsync(fixture, "-c", "Release", "-p:SIZZLE_INNER=1");
        StringAssert.Contains(formerGuard.StandardOutput, "error SIZ2001", "No property makes the build believe that it is an inner one.");

        var debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);
    }

    [TestMethod]
    public async Task FrameworkWithoutEvidenceIsStated()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var other = await BuildAsync(fixture, "-c", "Debug", "-p:SizzleTargetFramework=net10.0");
        Assert.AreEqual(0, other.ExitCode, other.StandardOutput);
        StringAssert.Contains(other.StandardOutput, "warning SIZ1102");

        var debug = await BuildAsync(fixture, "-c", "Debug");
        Assert.IsFalse(debug.StandardOutput.Contains("SIZ1102", StringComparison.Ordinal), debug.StandardOutput);
    }

    [TestMethod]
    public async Task BuildWithoutLockOrProofsNamesTheMissingProperty()
    {
        var fixture = Create(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        foreach (var (property, code) in new[] { ("SizzleLock", Codes.ToolchainMismatch), ("SizzleProofs", Codes.ToolFailure) })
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
}
