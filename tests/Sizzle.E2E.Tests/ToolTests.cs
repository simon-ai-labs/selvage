using Sizzle.Backend.LeanCil;
using Sizzle.Cli.Pipeline;
using Sizzle.Evidence;

namespace Sizzle.E2E.Tests;

/// <summary>The calls into the real tools below the pipeline: the prover client and the project build.</summary>
[TestClass]
public sealed class ToolTests
{
    private static LeanCilClient Client() => new("leancil", TimeSpan.FromMinutes(5));

    [TestMethod]
    public async Task ProverListsTheMethodsOfABuiltAssembly()
    {
        var sample = await Shared.SampleAsync();

        var listed = await Cli.InToolEnvironmentAsync(() => Client().ListAsync(sample.Fixture.AssemblyPath));
        var absent = await Cli.InToolEnvironmentAsync(() => Client().ListAsync(Path.Combine(sample.Fixture.Directory, "None.dll")));

        Assert.AreEqual(ToolOutcome.Ok, listed.Outcome, listed.Diagnostic);
        CollectionAssert.Contains(listed.Value!.ToList(), "System.Int64 Sample.Amounts::Pick(System.Boolean,System.Int64,System.Int64)");
        Assert.IsTrue(listed.Value!.All(l => l.Contains("::", StringComparison.Ordinal)));
        Assert.AreEqual(ToolOutcome.Failed, absent.Outcome);
        Assert.IsNull(absent.Value);
        StringAssert.Contains(absent.Diagnostic, "leancil list");
    }

    [TestMethod]
    public async Task ProverChecksAnExtractionAndRejectsADirectoryThatIsNone()
    {
        var sample = await Shared.SampleAsync();
        var rule = E2E.ReadResult(sample.OutDir).Results[0].Rule;
        var extraction = Path.Combine(E2E.ProfileDirectory(sample.OutDir), rule, "extraction");

        var good = await Cli.InToolEnvironmentAsync(() => Client().CheckAsync(extraction));
        var bad = await Cli.InToolEnvironmentAsync(() => Client().CheckAsync(E2E.NewDirectory("no-extraction")));

        Assert.AreEqual(ToolOutcome.Ok, good.Outcome, good.Diagnostic);
        Assert.IsTrue(good.Value);
        Assert.AreEqual(ToolOutcome.Failed, bad.Outcome);
        Assert.IsFalse(bad.Value);
        StringAssert.Contains(bad.Diagnostic, "leancil check");
    }

    [TestMethod]
    public async Task EditorWorkspaceOfAMissingAssemblyIsAFailedCall()
    {
        var directory = E2E.NewDirectory("workspace");

        var call = await Cli.InToolEnvironmentAsync(() => Client().WorkspaceAsync(
            Path.Combine(directory, "None.dll"), "System.Int64 None.Type::Method(System.Int64)", Path.Combine(directory, "Proof.lean"), directory, "None.obligation"));

        Assert.AreEqual(ToolOutcome.Failed, call.Outcome);
        Assert.IsNull(call.Value);
        StringAssert.Contains(call.Diagnostic, "leancil workspace");
    }

    [TestMethod]
    public async Task ProjectThatBuildsButNeedsCompilerSwitchesTheBinderDoesNotApplyIsReported()
    {
        var fixture = Fixture.Create("Raw", """
            using Sizzle;

            namespace Raw;

            public static class Memory
            {
                [Verify]
                public static long Twice(long x)
                {
                    Spec.Requires(x >= 0L && x <= 1000L);
                    Spec.Ensures((long result) => result == x + x);
                    return x + x;
                }

                public static unsafe long First(long* p) => *p;
            }
            """);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<Nullable>", "<AllowUnsafeBlocks>true</AllowUnsafeBlocks><Nullable>"));

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual("", run.Out);
        StringAssert.Contains(run.Error, "CS0227");
        StringAssert.Contains(run.Error, fixture.SourcePath + "(15,31)");
        Assert.IsTrue(File.Exists(fixture.AssemblyPath), "The build itself succeeded.");
    }

    [TestMethod]
    public async Task WithoutTheDotnetHostAProjectIsNeitherRestoredNorBuilt()
    {
        var sample = await Shared.SampleAsync();
        var saved = Environment.GetEnvironmentVariable("PATH");
        BoundContracts built, restored;
        try
        {
            Environment.SetEnvironmentVariable("PATH", E2E.NewDirectory("empty-path"));
            built = await ContractProject.BindAsync(sample.Fixture.ProjectPath, "Release");
            restored = await ContractProject.BindAsync(sample.Fixture.ProjectPath, "Release", "net11.0");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", saved);
        }

        foreach (var bound in new[] { built, restored })
        {
            Assert.HasCount(1, bound.Errors);
            Assert.IsEmpty(bound.Rules);
            Assert.IsEmpty(bound.CodeRules);
            Assert.IsNull(bound.TargetPath);
        }

        Assert.AreNotEqual(built.Errors[0], restored.Errors[0], "Restore and build fail with their own message.");
    }
}
