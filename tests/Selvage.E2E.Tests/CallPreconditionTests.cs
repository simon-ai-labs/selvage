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

    // issue 293
    [TestMethod]
    public async Task CaseProofsCheckBoolAndTransitionCalls()
    {
        var fixture = Fixture.Create("CaseCalls", """
            using Selvage;
            public static class Flow
            {
                [Verify] public static bool OnlyTrue(bool x)
                {
                    Spec.Requires(x);
                    Spec.Ensures((bool r) => r == x);
                    return x;
                }

                [Verify] public static bool SafeBool(bool x)
                {
                    Spec.Ensures((bool r) => r == x);
                    if (!x) return false;
                    return OnlyTrue(x);
                }

                [Verify] public static bool BadBool(bool x)
                {
                    Spec.Ensures((bool r) => r == x);
                    return OnlyTrue(x);
                }

                [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1)]
                public static int Stay(int state, int action)
                {
                    Spec.State((int s) => s != 1);
                    Spec.Step(state);
                    return state;
                }

                [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1)]
                public static int SafeStep(int state, int action)
                {
                    Spec.Step(state);
                    if (state == 1) return state;
                    return Stay(state, action);
                }

                [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1)]
                public static int BadStep(int state, int action)
                {
                    Spec.Step(state);
                    return Stay(state, action);
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(6, results, run.All);
        void Check(string name, string strategy, ResultStatus status)
        {
            var rule = results.Single(r => r.Rule.StartsWith(name, StringComparison.Ordinal));
            Assert.AreEqual(strategy, rule.Strategy, run.All);
            Assert.AreEqual(status, rule.Status, run.All);
        }

        Check("SAFEBOOL", "bool-cases", ResultStatus.Proven);
        Check("SAFESTEP", "transition-cases", ResultStatus.Proven);
        Check("BADBOOL", "bool-cases", ResultStatus.Refuted);
        Check("BADSTEP", "transition-cases", ResultStatus.Refuted);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.All);
    }

    // issue 293
    [TestMethod]
    public async Task AnExpectedExceptionDoesNotExcuseAnInvalidCall()
    {
        var fixture = Fixture.Create("Division", """
            using System;
            using Selvage;
            public static class Arithmetic
            {
                [Verify] public static int Divide(int divisor)
                {
                    Spec.Requires(divisor > 0);
                    Spec.Ensures((int r) => r == 100 / divisor);
                    return 100 / divisor;
                }

                [Verify] public static int Safe(int divisor)
                {
                    Spec.Requires(divisor > 0);
                    Spec.Ensures((int r) => r == 100 / divisor);
                    return Divide(divisor);
                }

                [Verify] public static int Calculate(int divisor)
                {
                    Spec.Requires(divisor >= 0);
                    Spec.Ensures((int r) => r == 100 / divisor);
                    return Divide(divisor);
                }

                [Verify] public static int Expected(int divisor)
                {
                    Spec.Requires(divisor >= 0);
                    Spec.Throws<DivideByZeroException>(divisor == 0);
                    Spec.Ensures((int r) => r == 100 / divisor);
                    return Divide(divisor);
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(4, results, run.All);
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r.Rule.StartsWith("SAFE", StringComparison.Ordinal)).Status, run.All);
        foreach (var name in new[] { "CALCULAT", "EXPECTED" })
        {
            var rule = results.Single(r => r.Rule.StartsWith(name, StringComparison.Ordinal));
            Assert.AreEqual(ResultStatus.Refuted, rule.Status, run.All);
            Assert.AreEqual("SEL2003", rule.Code);
            Assert.AreEqual("0", rule.Counterexample!.Args.Single());
            StringAssert.Contains(rule.Reason, "Divide");
        }
    }

    // issue 293
    [TestMethod]
    public async Task CallsObserveTheHeapAfterTheWrite()
    {
        var fixture = Fixture.Create("Balances", """
            using Selvage;
            public sealed class Account
            {
                public int Balance;
                [Verify] public int Read()
                {
                    Spec.Requires(Balance >= 0);
                    Spec.Ensures((int r) => r == Balance);
                    return Balance;
                }

                [Verify] public int Restore()
                {
                    Spec.Requires(Balance < 0);
                    Spec.Ensures((int r) => r == 1);
                    Balance = 1;
                    return Read();
                }

                [Verify] public int Break()
                {
                    Spec.Requires(Balance >= 0);
                    Spec.Ensures((int r) => r == -1);
                    Balance = -1;
                    return Read();
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(3, results, run.All);
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r.Rule.StartsWith("RESTORE", StringComparison.Ordinal)).Status, run.All);
        var broken = results.Single(r => r.Rule.StartsWith("BREAK", StringComparison.Ordinal));
        Assert.AreEqual(ResultStatus.Refuted, broken.Status, run.All);
        Assert.AreEqual("SEL2003", broken.Code);
        StringAssert.Contains(broken.Reason, "Balance >= 0");
    }

    private static string Indirect(int max) => $$"""
        using Selvage;
        public static class Rates
        {
            [Verify] public static int Percent(int x)
            {
                Spec.Requires(x >= 0 && x <= {{max}});
                Spec.Ensures((int r) => r == x);
                return x;
            }
            private static int Forward(int x) => Percent(x);

            [Verify] public static int Apply(int x)
            {
                Spec.Requires(x >= 0 && x <= 101);
                Spec.Ensures((int r) => r == x);
                return Forward(x);
            }
        }
        """;

    // issue 293
    [TestMethod]
    public async Task ReuseRechecksTheCallerThroughAnUnmarkedMethod()
    {
        var fixture = Fixture.Create("Indirect", Indirect(101));
        var output = fixture.NewOut();
        var first = await fixture.RunAsync("verify", output, "--reuse");
        Assert.AreEqual(0, first.ExitCode, first.All);
        var previous = E2E.ReadResult(output).Results.Single(r => r.Rule.StartsWith("APPLY", StringComparison.Ordinal));
        fixture.WriteSource(Indirect(100));
        var second = await fixture.RunAsync("verify", output, "--reuse");
        var caller = E2E.ReadResult(output).Results.Single(r => r.Rule == previous.Rule);
        Assert.AreEqual(ExitCodes.Refuted, second.ExitCode, second.All);
        Assert.AreEqual(ResultStatus.Refuted, caller.Status);
        Assert.AreEqual("SEL2003", caller.Code);
        Assert.AreEqual("101", caller.Counterexample!.Args.Single());
        StringAssert.Contains(caller.Reason, "Percent");
    }

    // issue 293
    [TestMethod]
    public async Task WithoutAConfirmedCounterexampleTheCallStaysOpen()
    {
        var fixture = Fixture.Create("Unconfirmed", """
            using Selvage;
            public static class Rates
            {
                [Verify] public static long Percent(long x)
                {
                    Spec.Requires(x >= 0L && x <= 100L);
                    Spec.Ensures((long r) => r == x);
                    return x;
                }

                [Verify] public static long Apply(long n)
                {
                    Spec.Requires(n >= 0L && n <= 1000L);
                    Spec.Ensures((long r) => r == 0L);
                    for (long i = 0; i <= n; i++)
                    {
                        Percent(i % 101L);
                    }
                    return 0L;
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output, "--format", "msbuild");
        var caller = E2E.ReadResult(output).Results.Single(r => r.Rule.StartsWith("APPLY", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.All);
        Assert.AreEqual(ResultStatus.Unknown, caller.Status);
        Assert.AreEqual("SEL3003", caller.Code);
        Assert.IsNull(caller.Counterexample);
        StringAssert.Contains(caller.Reason, "Percent");
        var text = File.ReadAllLines(fixture.SourcePath);
        var line = Array.FindIndex(text, s => s.Contains("Percent(i", StringComparison.Ordinal));
        var column = text[line].IndexOf("Percent", StringComparison.Ordinal) + 1;
        StringAssert.Contains(run.All, $"{fixture.SourcePath}({line + 1},{column}): error SEL3003");
    }

    // issue 293
    [TestMethod]
    public async Task CheckRejectsAProofWithTheCallObligationRemoved()
    {
        var fixture = Fixture.Create("CallEvidence", Indirect(101));
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        Assert.AreEqual(0, run.ExitCode, run.All);
        var caller = E2E.ReadResult(output).Results.Single(r => r.Rule.StartsWith("APPLY", StringComparison.Ordinal));
        var job = Path.Combine(E2E.ProfileDirectory(output), caller.Rule);
        var file = Path.Combine(job, "hull.lean");
        var original = File.ReadAllText(file);
        var altered = original.Replace("contract.ObligationWithCalls calls ", "contract.Obligation ", StringComparison.Ordinal);
        Assert.AreNotEqual(original, altered);
        File.WriteAllText(file, altered);
        var evidence = Path.Combine(job, "evidence.json");
        var data = E2E.ReadJson(evidence);
        data["hullSha256"] = Hashing.Sha256Hex(altered);
        File.WriteAllText(evidence, data.ToJsonString());
        var check = await fixture.RunAsync("check", output);
        Assert.AreNotEqual(0, check.ExitCode);
        Assert.AreEqual("SEL4012", E2E.ReadResult(output).Results.Single(r => r.Rule == caller.Rule).Code, check.All);
    }
}
