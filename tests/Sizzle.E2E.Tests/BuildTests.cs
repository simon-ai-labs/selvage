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
        Directory.CreateDirectory(Path.Combine(sdk, "contracts"));
        File.Copy(E2E.ContractsDll, Path.Combine(sdk, "contracts", "Sizzle.Contracts.dll"));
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

    /// <summary>
    /// A project as 'dotnet add package Sizzle.Build' leaves it: its own SDK, and the two files that NuGet imports
    /// from the package before and after the project file.
    /// </summary>
    private static Fixture CreateWithPackage(string source, string sdk = "Microsoft.NET.Sdk", string framework = "<TargetFramework>net11.0</TargetFramework>")
    {
        var package = E2E.NewDirectory("package");
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Sizzle.Build", "nuget"), Path.Combine(package, "build"), _ => true);
        E2E.CopyTree(Path.Combine(E2E.RepoRoot, "pack", "Sizzle.Build", "build"), Path.Combine(package, "targets"), _ => true);
        Directory.CreateDirectory(Path.Combine(package, "contracts"));
        File.Copy(E2E.ContractsDll, Path.Combine(package, "contracts", "Sizzle.Contracts.dll"));
        var fixture = Fixture.Create("Delivery", source);
        File.WriteAllText(fixture.ProjectPath, $"""
            <Project>
              <Import Project="Sdk.props" Sdk="{sdk}" />
              <Import Project="{package}/build/Sizzle.Build.props" />
              <PropertyGroup>
                {framework}
                <ImplicitUsings>enable</ImplicitUsings>
                <SizzleCommand>dotnet exec --roll-forward LatestMajor "{Path.Combine(AppContext.BaseDirectory, "sizzle.dll")}"</SizzleCommand>
                <SizzleLock>{E2E.LockPath}</SizzleLock>
                <SizzleProofs>{E2E.ProofRoot}</SizzleProofs>
              </PropertyGroup>
              <Import Project="Sdk.targets" Sdk="{sdk}" />
              <Import Project="{package}/build/Sizzle.Build.targets" />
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
            StringAssert.Contains(build.StandardOutput, proven ? "Sizzle: all rules of Delivery are proven" : "error SIZ2001");
            Assert.IsFalse(Directory.EnumerateFiles(Path.Combine(fixture.Directory, "bin"), "Sizzle.Contracts.dll", SearchOption.AllDirectories).Any(), "Nothing of Sizzle is delivered.");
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
        StringAssert.Contains(unproven.StandardOutput, "error SIZ4021");
        var debug = await BuildAsync(other, "-c", "Debug");
        Assert.AreEqual(0, debug.ExitCode, debug.StandardOutput);

        var refuted = await BuildAsync(both, "-c", "Release");
        StringAssert.Contains(refuted.StandardOutput, "error SIZ2001", "One of the frameworks is net11.0 and is verified.");
        Assert.IsFalse(refuted.StandardOutput.Contains("SIZ4021", StringComparison.Ordinal), refuted.StandardOutput);

        var switchedOff = await BuildAsync(current, "-c", "Release", "-p:SizzleVerifyOnBuild=false");
        Assert.AreNotEqual(0, switchedOff.ExitCode);
        StringAssert.Contains(switchedOff.StandardOutput, "error SIZ4020");
    }

    [TestMethod]
    public async Task PackageNeedsTheSdk11InEveryConfiguration()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));

        var old = await BuildAsync(fixture, "-c", "Debug", "-p:NETCoreSdkVersion=10.0.400");

        Assert.AreNotEqual(0, old.ExitCode);
        StringAssert.Contains(old.StandardOutput, "error SIZ4001: Sizzle needs the .NET SDK 11; this build runs with 10.0.400");
    }

    [TestMethod]
    public async Task BuildWithoutLeanStopsBeforeTheVerification()
    {
        var fixture = CreateWithPackage(Conditional.Replace("RESULT", "0L", StringComparison.Ordinal));
        var absent = Path.Combine(fixture.Directory, "absent.zip");
        var empty = E2E.NewDirectory("home");
        var saved = new[] { "SIZZLE_HOME", "ELAN_HOME" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in saved.Keys)
            {
                Environment.SetEnvironmentVariable(name, empty);
            }

            var build = await BuildAsync(fixture, "-c", "Release", "-p:SizzleLeanArchive=" + absent);

            Assert.AreNotEqual(0, build.ExitCode);
            StringAssert.Contains(build.StandardOutput, "error SIZ4001: Lean could not be installed");
            StringAssert.Contains(build.StandardOutput, "error SIZ4000");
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
