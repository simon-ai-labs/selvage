namespace Selvage.E2E.Tests;

/// <summary>SEL5001 and SEL5002: information about a proven method, at the line, and nothing else.</summary>
[TestClass]
public sealed class HintTests
{
    private static string Source(string requires) => $$"""
        using Selvage;
        namespace Fees;
        public static class Fee
        {
            [Verify]
            public static long Of(long amount)
            {
                Spec.Requires({{requires}});
                Spec.Ensures((long r) => r >= 0L);
                if (amount <= 0L)
                {
                    return 0L;
                }

                return checked(amount + 1L);
            }

            [Verify]
            public static int Quarter(int month)
            {
                Spec.Requires(month >= 1 && month <= 6);
                Spec.Ensures((int r) => r >= 1 && r <= 2);
                if (month > 9)
                {
                    return 4;
                }

                return month > 3 ? 2 : 1;
            }
        }
        """;

    [TestMethod]
    public async Task UnreachedBranchIsNamedAtItsLineAndOnlyThere()
    {
        var fixture = Fixture.Create("Fees", Source("amount > 0L && amount < 1000L"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, fixture.SourcePath + "(12,13): message SEL5001: This statement is never reached under Spec.Requires.");
        StringAssert.Contains(run.Out, fixture.SourcePath + "(15,9): message SEL5002: ");
        StringAssert.Contains(run.Out, fixture.SourcePath + "(25,13): message SEL5001: ");
        Assert.AreEqual(3, run.Out.Split("message SEL500").Length - 1, run.ToString());

        // The decision over the evidence repeats them; they can be switched off and change nothing.
        StringAssert.Contains((await fixture.RunAsync("check", outDir)).Out, "Hint SEL5001");
        var silent = await fixture.RunAsync("verify", fixture.NewOut("silent"), "--format", "msbuild", "--no-hints");
        Assert.AreEqual(0, silent.ExitCode, silent.ToString());
        Assert.IsFalse(silent.Out.Contains("SEL500", StringComparison.Ordinal), silent.Out);

        // The neighbouring case: the branch is taken for amount = 0.
        fixture.WriteSource(Source("amount >= 0L && amount < 1000L"));
        var reached = await fixture.RunAsync("verify", fixture.NewOut("reached"), "--format", "msbuild");
        Assert.AreEqual(0, reached.ExitCode, reached.ToString());
        Assert.IsFalse(reached.Out.Contains("(12,13)", StringComparison.Ordinal), reached.Out);
    }

    [TestMethod]
    public async Task RulesSideBySideGiveTheSameAsOneAfterTheOther()
    {
        // Two proven rules with hints, and between them in the catalog one that is refuted.
        var source = Source("amount > 0L && amount < 1000L").Replace("return month > 3 ? 2 : 1;", """
            return month > 3 ? 2 : 1;
                }

                [Verify]
                public static int Half(int month)
                {
                    Spec.Requires(month >= 1 && month <= 12);
                    Spec.Ensures((int r) => r >= 1 && r <= 2);
                    return month > 6 ? 3 : 1;
            """, StringComparison.Ordinal);
        var fixture = Fixture.Create("Fees", source);
        async Task<string> Run(string workers, string name)
        {
            var run = await Cli.RunAsync(new Dictionary<string, string?> { ["LEAN_NUM_THREADS"] = workers }, fixture.Args("verify", fixture.NewOut(name)));
            Assert.AreEqual(2, run.ExitCode, run.ToString());
            return run.Out.Replace(name, "", StringComparison.Ordinal);
        }

        var single = await Run("1", "single");
        StringAssert.Contains(single, "SEL2001");
        StringAssert.Contains(single, "SEL5001");
        Assert.AreEqual(single, await Run("3", "beside"));
    }
}
