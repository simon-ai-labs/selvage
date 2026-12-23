using Selvage.Backend.Lean;
using Selvage.Cli.Pipeline;
using Selvage.Evidence;

namespace Selvage.E2E.Tests;

/// <summary>The calls into the real tools below the pipeline: the Lean runner and the project build.</summary>
[TestClass]
public sealed class ToolTests
{
    private static async Task<LeanCheck> CheckAsync(string name, string text)
    {
        var file = Path.Combine(E2E.NewDirectory("hull"), "hull.lean");
        await File.WriteAllTextAsync(file, text);
        try
        {
            var runner = new LeanRunner("lake", TimeSpan.FromMinutes(5));
            var library = await Cli.InToolEnvironmentAsync(() => runner.BuildLibraryAsync(E2E.ProofRoot));
            Assert.IsTrue(library.Value, library.Diagnostic);
            var call = await Cli.InToolEnvironmentAsync(() => runner.CheckAsync(E2E.ProofRoot, file, "SelvageGenerated." + name + ".required"));
            Assert.AreEqual(ToolOutcome.Ok, call.Outcome, call.Diagnostic);
            return call.Value!;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>The generated proof file of a proven rule, moved to another rule name and changed.</summary>
    private static async Task<string> HullAsync(string name, string from, string to)
    {
        var sample = await Shared.SampleAsync();
        var rule = E2E.ReadResult(sample.OutDir).Results.Single(r => r.Title == "Outstanding").Rule;
        var hull = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(sample.OutDir), rule, "hull.lean")).Replace(rule, name, StringComparison.Ordinal);
        Assert.IsTrue(from.Length == 0 || hull.Contains(from, StringComparison.Ordinal), hull);
        return from.Length == 0 ? hull : hull.Replace(from, to, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task UnchangedProofFileIsVerifiedAgain()
        => Assert.IsTrue((await CheckAsync("SAME01", await HullAsync("SAME01", "", ""))).Report.Verified);

    [TestMethod]
    public async Task LeanRejectsAMethodThatDoesNotDecodeFromTheBytes()
    {
        // The readable method loses its overflow check, the bytes keep it: the decoding theorem fails.
        var check = await CheckAsync("DECODE01", await HullAsync("DECODE01", ".binop .subOvf", ".binop .sub"));
        Assert.IsFalse(check.Report.Verified);
        Assert.AreEqual("elaboration-error", check.Report.FailureKind);
    }

    [TestMethod]
    public async Task ProofWithSorryNamesTheForbiddenAxiom()
    {
        var hull = await HullAsync("SORRY01", "", "");
        var start = hull.IndexOf("theorem required", StringComparison.Ordinal);
        var end = hull.IndexOf("end SelvageGenerated.SORRY01", start, StringComparison.Ordinal);
        var check = await CheckAsync("SORRY01", hull[..start] + "theorem required : contract.Obligation Extracted.body := by\n  sorry\n\n" + hull[end..]);
        CollectionAssert.Contains(check.Report.Axioms.ToList(), "sorryAx", "The release decision rejects this axiom.");
    }

    [TestMethod]
    public async Task UnsafeCodeNextToARuleIsLeftToTheCompiler()
    {
        var fixture = Fixture.Create("Raw", """
            using Selvage;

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

        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "Raw.Memory::Twice");
    }

    [TestMethod]
    public async Task ProjectThatBuildsButNeedsCompilerSwitchesTheBinderDoesNotApplyIsReported()
    {
        // An alias of a reference is not recorded with the compiler inputs.
        var fixture = Fixture.Create("Raw", """
            extern alias terminal;
            using Selvage;

            namespace Raw
            {
                public static class Numbers
                {
                    [Verify]
                    public static long Twice(long x)
                    {
                        Spec.Requires(x >= 0L && x <= 1000L);
                        Spec.Ensures((long result) => result == x + x);
                        return x + x;
                    }
                }
            }
            """);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", """
              <Target Name="Alias" BeforeTargets="CoreCompile">
                <ItemGroup>
                  <ReferencePathWithRefAssemblies Condition="'%(Filename)' == 'System.Console'" Aliases="global,terminal" />
                </ItemGroup>
              </Target>
            </Project>
            """));

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual("", run.Out);
        StringAssert.Contains(run.Error, "CS0430");
        StringAssert.Contains(run.Error, fixture.SourcePath + "(1,14)");
        Assert.IsTrue(File.Exists(fixture.AssemblyPath), "The build itself succeeded.");
    }

    [TestMethod]
    public async Task RuleInAProgramWithTopLevelStatementsIsFound()
    {
        // Statements outside a type need an executable; the rules next to them are bound all the same.
        var fixture = Fixture.Create("Raw", """
            using Selvage;

            System.Console.WriteLine(Raw.Numbers.Twice(2L));

            namespace Raw
            {
                public static class Numbers
                {
                    [Verify]
                    public static long Twice(long x)
                    {
                        Spec.Requires(x >= 0L && x <= 1000L);
                        Spec.Ensures((long result) => result == x + x);
                        return x + x;
                    }
                }
            }
            """);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<Nullable>", "<OutputType>Exe</OutputType><Nullable>"));

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "System.Int64 Raw.Numbers::Twice(System.Int64)");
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
