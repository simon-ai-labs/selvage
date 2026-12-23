using Selvage.Evidence;

namespace Selvage.E2E.Tests;

/// <summary>A violation that needs a relation between two inputs: the search does not find it, the solver names it and the DLL confirms it.</summary>
[TestClass]
public sealed class OracleTests
{
    private static string Source(string requires = "a >= 0L && a <= 1_000_000_000L && b >= 0L && b <= 1_000_000_000L", string body = "checked(a - b) != 4_321L || b < 100_000L") => $$"""
        using Selvage;
        namespace Rare;
        public static class Pair
        {
            [Verify]
            public static bool Rare(long a, long b)
            {
                Spec.Requires({{requires}});
                Spec.Ensures((bool r) => r);
                return {{body}};
            }
        }
        """;

    [TestMethod]
    public async Task InputsThatDependOnEachOtherAreFoundAndRunOnTheDll()
    {
        var fixture = Fixture.Create("Rare", Source());
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "SEL2001");
        var found = E2E.ReadResult(outDir).Results.Single().Counterexample!;
        Assert.AreEqual("sat-solver", found.Source);
        Assert.AreEqual("false", found.Actual);
        var (a, b) = (long.Parse(found.Args[0]), long.Parse(found.Args[1]));
        Assert.IsTrue(a - b == 4_321L && b >= 100_000L, run.ToString());
    }

    [TestMethod]
    public async Task NoAnswerOfTheSolverLeavesTheRuleOpen()
    {
        // True, but a square is not known to be positive; that the solver finds nothing is not said and proves nothing.
        var fixture = Fixture.Create("Rare", Source("a >= 0L && a <= 1000L && b >= 0L && b <= 1000L", "checked((a - b) * (a - b)) >= 0L"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, E2E.ReadResult(outDir).Results.Single().Status);
    }
}
