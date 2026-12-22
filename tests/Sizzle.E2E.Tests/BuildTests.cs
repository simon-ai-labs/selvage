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
                StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}({line},", "The violated clause is the active one.");
            }
        }

        Assert.HasCount(2, digests);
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
