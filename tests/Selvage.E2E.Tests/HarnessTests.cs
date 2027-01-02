namespace Selvage.E2E.Tests;

/// <summary>The preparation of the end-to-end tests themselves: where their compiled Lean library comes from.</summary>
[TestClass]
public sealed class HarnessTests
{
    // issue 446
    [TestMethod]
    public void NamedDirectoryWithoutACompiledLibraryEndsTheRun()
    {
        var empty = E2E.NewDirectory("empty");
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => E2E.CheckedLibrary(empty));
        StringAssert.StartsWith(error.Message, $"{E2E.LibraryVariable} names '{empty}', which holds no compiled Lean library.");
        Assert.IsNull(E2E.CheckedLibrary(null));
        Assert.IsNull(E2E.CheckedLibrary(""));
    }

    /// <summary>With a library that is handed over the first verification compiles nothing, and a change to the copy stays in it.</summary>
    // issue 446
    [TestMethod]
    public async Task LibraryThatWasHandedOverIsNotCompiledAgain()
    {
        var sample = await Shared.SampleAsync();
        Assert.AreEqual(E2E.ProofRoot, E2E.CheckedLibrary(E2E.ProofRoot), "The first verification of this run needed it.");
        var proofs = E2E.NewProofRoot("handed-over", E2E.ProofRoot);
        var olean = Path.Combine(".lake", "build", "lib", "lean", "Selvage.olean");
        var compiled = File.GetLastWriteTimeUtc(Path.Combine(proofs, olean));

        var run = await Cli.RunAsync([.. sample.Fixture.Args("verify", sample.Fixture.NewOut("handed-over")).Select(a => a == E2E.ProofRoot ? proofs : a)]);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.DoesNotContain("Building the Lean library", run.All);
        Assert.AreEqual(compiled, File.GetLastWriteTimeUtc(Path.Combine(proofs, olean)));
    }

    /// <summary>The tool that the tests start has the compiler of the packages, with native code. The one of an ordinary build holds IL only, and every start of the tool compiles it anew.</summary>
    // issue 564
    [TestMethod]
    public void PreparedRunHasTheCompilerOfThePackages()
    {
        if (E2E.CompiledLibrary is null || !E2E.IsPrecompiledHere)
        {
            return; // A plain 'dotnet test' is not prepared, and the packages have native code for two systems only.
        }

        foreach (var name in new[] { "Microsoft.CodeAnalysis.dll", "Microsoft.CodeAnalysis.CSharp.dll" })
        {
            using var file = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory, name)));
            Assert.AreNotEqual(0, file.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.Size, name);
        }
    }

    /// <summary>Most tests call the tool in their own process. It has the settings of the runtime that the tool has (docs/adr/ADR-15-build-time.md).</summary>
    // issue 564
    [TestMethod]
    public void TestsRunWithTheRuntimeSettingsOfTheTool()
    {
        static JsonObject Settings(string name) => E2E.ReadJson(Path.Combine(AppContext.BaseDirectory, name + ".runtimeconfig.json"))["runtimeOptions"]!["configProperties"]!.AsObject();
        var tests = Settings("Selvage.E2E.Tests");
        // A switch of the test host (Microsoft.TestPlatform.TestHost.targets) and none of the runtime. Every other difference counts.
        tests.Remove("MSTest.EnableParentProcessQuery");
        Assert.AreEqual(Settings("selvage").ToJsonString(), tests.ToJsonString());
    }

    /// <summary>One process restores the project and reads it. The target framework is for reading: a library for another one that the project refers to would be restored for the wrong one.</summary>
    // issue 564
    [TestMethod]
    public async Task ProjectIsRestoredAndReadInOneProcess()
    {
        var library = Fixture.Create("Domain", "namespace Domain { public static class Limits { public const long Max = 0; } }");
        File.WriteAllText(library.ProjectPath, """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup></Project>""");
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        BuildTests.AddProperties(fixture, "", $"<ProjectReference Include=\"{library.ProjectPath}\" />");
        var before = ProcessRunner.Starts("dotnet");

        var bound = await BindAsync(fixture);

        Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
        Assert.AreEqual(1, ProcessRunner.Starts("dotnet") - before);
        var restored = E2E.ReadJson(Path.Combine(library.Directory, "obj", "project.assets.json"))["targets"]!.AsObject();
        CollectionAssert.AreEqual(new[] { "netstandard2.0" }, restored.Select(t => t.Key).ToArray());
    }

    /// <summary>What failed is named: the restore, or in the neighbouring case the build.</summary>
    // issue 564
    [TestMethod]
    public async Task FailedRestoreIsNotTakenForAFailedBuild()
    {
        var unknown = Fixture.Create("Ledger", Sources.Ledger());
        BuildTests.AddProperties(unknown, $"<RestoreSources>{E2E.NewDirectory("no-packages")}</RestoreSources>", "<PackageReference Include=\"Selvage.Of.Nobody\" Version=\"1.0.0\" />");
        var broken = Fixture.Create("Uncompilable", Sources.Uncompilable);

        var restore = (await BindAsync(unknown)).Errors.Single();
        var build = (await BindAsync(broken)).Errors.Single();

        StringAssert.Contains(restore, "The project cannot be restored: ");
        StringAssert.Contains(restore, "NU1101");
        StringAssert.Contains(build, "The contract project cannot be built: ");
        StringAssert.Contains(build, "CS0103");
    }

    private static Task<BoundContracts> BindAsync(Fixture fixture)
        => Cli.InToolEnvironmentAsync(() => ContractProject.BindAsync(fixture.ProjectPath, "Release", "net11.0", null, ProjectAccess.Build, CancellationToken.None));
}
