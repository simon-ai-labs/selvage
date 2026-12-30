namespace Selvage.E2E.Tests;

[TestClass]
public sealed class CallPreconditionTests
{
    // issue 293
    [TestMethod]
    [DataRow("", false)]
    [DataRow("Spec.Requires(used <= limit);", true)]
    [DataRow("if (used > limit) return 0L;", true)]
    public async Task BookMustEnterRemainingInsideItsDomain(string restriction, bool valid)
    {
        var fixture = Fixture.Create("Booking", $$"""
            using Selvage;
            public static class Account
            {
                [Verify] public static long Remaining(long limit, long used)
                {
                    Spec.Requires(used >= 0L && used <= limit);
                    Spec.Ensures((long r) => r <= limit);
                    return limit - used;
                }

                [Verify] public static long Book(long limit, long used)
                {
                    Spec.Requires(limit >= 0L && limit <= 1000000L && used >= 0L && used <= 1000000L);
                    {{(restriction.StartsWith("Spec.", StringComparison.Ordinal) ? restriction : "")}}
                    Spec.Ensures((long r) => r <= limit);
                    {{(restriction.StartsWith("if", StringComparison.Ordinal) ? restriction : "")}}
                    return Remaining(limit, used);
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output, "--format", "msbuild");
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(2, results, run.All);
        var book = results.Single(r => r.Rule.StartsWith("BOOK", StringComparison.Ordinal));
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r != book).Status, run.All);
        Assert.AreEqual("program", book.Strategy);
        if (valid)
        {
            Assert.AreEqual(0, run.ExitCode, run.All);
            Assert.AreEqual(ResultStatus.Proven, book.Status, run.All);
            return;
        }

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.All);
        Assert.AreEqual(ResultStatus.Refuted, book.Status);
        Assert.AreEqual("SEL2003", book.Code);
        var args = book.Counterexample!.Args;
        Assert.IsTrue(long.Parse(args[1], CultureInfo.InvariantCulture) > long.Parse(args[0], CultureInfo.InvariantCulture));
        var (line, text) = (await File.ReadAllLinesAsync(fixture.SourcePath)).Index().Single(l => l.Item.Contains("return Remaining", StringComparison.Ordinal));
        StringAssert.Contains(run.All, $"{fixture.SourcePath}({line + 1},{text.IndexOf("Remaining", StringComparison.Ordinal) + 1}): error SEL2003");
        StringAssert.Contains(book.Reason, "Remaining");
        StringAssert.Contains(book.Reason, "used <= limit");
    }

    // issue 293
    [TestMethod]
    [DataRow(100)]
    [DataRow(101)]
    public async Task OnlyTheSecondCallCanExceedThePercentageLimit(int max)
    {
        var fixture = Fixture.Create("Percentage", $$"""
            using Selvage;
            public static class Rates
            {
                [Verify] public static int Percent(int x)
                {
                    Spec.Requires(x >= 0 && x <= 100);
                    Spec.Ensures((int r) => r == x);
                    return x;
                }

                [Verify] public static int Apply(int x)
                {
                    Spec.Requires(x >= 0 && x <= {{max}});
                    Spec.Ensures((int r) => r == x);
                    int zero = Percent(0);
                    return zero + Percent(x);
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output, "--format", "msbuild");
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(2, results, run.All);
        var apply = results.Single(r => r.Rule.StartsWith("APPLY", StringComparison.Ordinal));
        Assert.AreEqual("small-range", apply.Strategy);
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r != apply).Status, run.All);
        if (max == 100)
        {
            Assert.AreEqual(0, run.ExitCode, run.All);
            Assert.AreEqual(ResultStatus.Proven, apply.Status);
            return;
        }

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.All);
        Assert.AreEqual(ResultStatus.Refuted, apply.Status);
        Assert.AreEqual("SEL2003", apply.Code);
        Assert.AreEqual("101", apply.Counterexample!.Args.Single());
        var (line, text) = (await File.ReadAllLinesAsync(fixture.SourcePath)).Index().Single(l => l.Item.Contains("Percent(x)", StringComparison.Ordinal));
        StringAssert.Contains(run.All, $"{fixture.SourcePath}({line + 1},{text.IndexOf("Percent", StringComparison.Ordinal) + 1}): error SEL2003");
        StringAssert.Contains(apply.Reason, "Percent");
        StringAssert.Contains(apply.Reason, "x <= 100");
    }
}
