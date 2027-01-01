namespace Selvage.E2E.Tests;

/// <summary>Rules whose precondition leaves few inputs: every case is run by the kernel, also through a loop and a product.</summary>
[TestClass]
public sealed class SmallRangeTests
{
    private static string Source(string step = "sum += i", int limit = 12) => $$"""
        using Selvage;
        namespace Small;
        public static class Table
        {
            [Verify]
            public static int Days(int month)
            {
                Spec.Requires(month >= 1 && month <= 12);
                Spec.Ensures((int r) => r >= 28 && r <= 31);
                return month switch { 2 => 28, 4 or 6 or 9 or 11 => 30, _ => 31 };
            }

            [Verify]
            public static int Area(int a, int b)
            {
                Spec.Requires(a >= 0 && a < 8 && b >= 0 && b < 8);
                Spec.Ensures((int r) => r >= 0 && r <= 49);
                return Product(a, b);
            }

            private static int Product(int a, int b) => checked(a * b);

            [Verify]
            public static int Sum(int n)
            {
                Spec.Requires(n >= 0 && n <= {{limit}});
                Spec.Ensures((int r) => 2 * r == n * (n + 1));
                var sum = 0;
                for (var i = 1; i <= n; i++)
                {
                    {{step}};
                }

                return sum;
            }
        }
        """;

    private static RuleResult Sum(string outDir) => E2E.ReadResult(outDir).Results.Single(r => r.Rule.StartsWith("SUM", StringComparison.Ordinal));

    [TestMethod]
    public async Task EveryCaseIsProvenAndASingleWrongOneRefuted()
    {
        var fixture = Fixture.Create("Small", Source());
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        foreach (var rule in E2E.ReadResult(outDir).Results)
        {
            StringAssert.Contains(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "hull.lean")), "sel_cases ");
            Assert.AreEqual("small-range", E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "evidence.json"))["strategy"]!.GetValue<string>());
        }

        // Wrong for the single input 11, which no constant of the rule or the code names a neighbour of besides the range itself.
        fixture.WriteSource(Source("sum += i == 11 ? 12 : i"));
        var wrong = await fixture.RunAsync("verify", fixture.NewOut("wrong"), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, wrong.ExitCode, wrong.ToString());
        StringAssert.Contains(wrong.Out, "SEL2001");
        StringAssert.Contains(wrong.Out, "n = 11");
    }

    [TestMethod]
    public async Task ALoopOverMoreCasesStaysOpen()
    {
        var fixture = Fixture.Create("Small", Source(limit: 1000));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, Sum(outDir).Status);
        StringAssert.Contains(run.Out, "loop");
    }

    private static string Fees(string body) => $$"""
        using Selvage;
        namespace Small;
        public static class Fees
        {
            [Verify]
            public static int Fee(bool express)
            {
                Spec.Ensures((int r) => r == (express ? 9 : 5));
                return Of(express);
            }

            private static int Of(bool express, int? limit = null) => limit.HasValue ? 0 : express ? {{body}} : 5;

            [Verify]
            public static int Base(bool express)
            {
                Spec.Ensures((int r) => r == (express ? 1 : 0));
                return Len(null) + (express ? 1 : 0);
            }

            private static int Len(int[]? x) => x == null ? 0 : x.Length;

            [Verify]
            public static int Twice(int days)
            {
                Spec.Requires(days >= 0 && days <= 10);
                Spec.Ensures((int r) => r == 2 * days);
                return Sum(days);
            }

            private static int Sum(int days, int? limit = null)
            {
                var sum = limit ?? 0;
                for (var i = 0; i < days; i++)
                {
                    sum += 2;
                }

                return sum;
            }
        }
        """;

    // issue 465
    /// <summary>The library runs every case only without objects, arrays and Nullable. Such a method gets the ordinary proof, which has none for a loop in a called method.</summary>
    [TestMethod]
    public async Task AnEmptyNullableAndAnArrayGetTheOrdinaryProof()
    {
        var fixture = Fixture.Create("Fees", Fees("9"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        foreach (var name in new[] { "FEE", "BASE" })
        {
            var rule = E2E.ReadResult(outDir).Results.Single(r => r.Rule.StartsWith(name, StringComparison.Ordinal));
            Assert.AreEqual(ResultStatus.Proven, rule.Status, run.ToString());
            Assert.AreEqual("program", E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "evidence.json"))["strategy"]!.GetValue<string>());
        }

        var open = E2E.ReadResult(outDir).Results.Single(r => r.Rule.StartsWith("TWICE", StringComparison.Ordinal));
        Assert.AreEqual(ResultStatus.Unknown, open.Status);
        StringAssert.Contains(open.Reason, "loop");

        fixture.WriteSource(Fees("8"));
        var wrong = await fixture.RunAsync("verify", fixture.NewOut("wrong"), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, wrong.ExitCode, wrong.ToString());
        StringAssert.Contains(wrong.Out, "express = true");
    }
}
