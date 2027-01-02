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
        Assert.IsGreaterThan(long.Parse(args[0], CultureInfo.InvariantCulture), long.Parse(args[1], CultureInfo.InvariantCulture));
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

    // issue 293
    [TestMethod]
    public async Task ACallerThatEndsInAnExceptionIsCheckedOnEveryPath()
    {
        var fixture = Fixture.Create("Guards", """
            using System;
            using Selvage;
            public static class Account
            {
                [Verify] public static long Remaining(long limit, long used)
                {
                    Spec.Requires(used >= 0L && used <= limit);
                    Spec.Ensures((long r) => r <= limit);
                    return limit - used;
                }

                [Verify] public static long Inverse(long x)
                {
                    Spec.Requires(x >= 0L);
                    Spec.Throws<DivideByZeroException>(x == 0L);
                    Spec.Ensures((long r) => x == 0L || r == 100L / x);
                    return 100L / x;
                }

                [Verify] public static long Guarded(long limit, long used)
                {
                    Spec.Requires(used >= 0L);
                    Spec.Throws<ArgumentException>(used > limit);
                    Spec.Ensures((long r) => r <= limit);
                    if (used > limit) throw new ArgumentException("used");
                    return Remaining(limit, used);
                }

                [Verify] public static long Recovered(long x)
                {
                    Spec.Requires(x >= 0L && x <= 1000000L);
                    Spec.Ensures((long r) => r >= 0L);
                    try { return Inverse(x); }
                    catch (DivideByZeroException) { return Remaining(1L, x); }
                }

                [Verify] public static long Unguarded(long limit, long used)
                {
                    Spec.Requires(limit >= 0L && limit <= 1000L && used >= 0L && used <= 1000L);
                    Spec.Throws<ArgumentException>(used > limit + 1L);
                    Spec.Ensures((long r) => r <= limit);
                    if (used > limit + 1L) throw new ArgumentException("used");
                    return Remaining(limit, used);
                }

                [Verify] public static long Misdirected(long x)
                {
                    Spec.Requires(x >= 0L && x <= 1000000L);
                    Spec.Ensures((long r) => r >= 0L || r == -1L);
                    try { return Inverse(x); }
                    catch (DivideByZeroException) { return Remaining(x, 1L); }
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(6, results, run.All);
        foreach (var name in new[] { "REMAININ", "INVERSE", "GUARDED", "RECOVERE" })
        {
            var rule = results.Single(r => r.Rule.StartsWith(name, StringComparison.Ordinal));
            Assert.AreEqual(ResultStatus.Proven, rule.Status, run.All);
            Assert.AreEqual("program", rule.Strategy);
        }

        foreach (var name in new[] { "UNGUARDE", "MISDIREC" })
        {
            var rule = results.Single(r => r.Rule.StartsWith(name, StringComparison.Ordinal));
            Assert.AreEqual(ResultStatus.Refuted, rule.Status, run.All);
            Assert.AreEqual("SEL2003", rule.Code);
            StringAssert.Contains(rule.Reason, "Remaining");
        }
    }

    // issue 293
    [TestMethod]
    public async Task ACallThatNoAdmittedInputReachesDoesNotBlock()
    {
        var fixture = Fixture.Create("Unreached", """
            using Selvage;
            public static class Rates
            {
                [Verify] public static long Percent(long x)
                {
                    Spec.Requires(x >= 0L && x <= 100L);
                    Spec.Ensures((long r) => r == x);
                    return x;
                }

                [Verify] public static long Apply(long x)
                {
                    Spec.Requires(x >= 0L);
                    Spec.Ensures((long r) => r == 0L);
                    if (x < 0L) return Percent(x);
                    return 0L;
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        Assert.AreEqual(0, run.ExitCode, run.All);
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(2, results, run.All);
        Assert.IsTrue(results.All(r => r.Status == ResultStatus.Proven), run.All);
    }

    // issue 293
    [TestMethod]
    [DataRow(100_000L, true)]
    [DataRow(1_000_001L, false)]
    public async Task ACallOnANewObjectIsCheckedAfterItsConstructorRan(long most, bool valid)
    {
        // The constructor calls the one of object, which has no body in the program: that call enters nothing and has no precondition to show.
        var fixture = Fixture.Create("NewObject", $$"""
            using Selvage;
            public sealed class Sum
            {
                public Sum(long cents) { Cents = cents; }
                public long Cents { get; }

                [Verify] public Sum Twice()
                {
                    Spec.Requires(Cents >= 0L && Cents <= 1_000_000L);
                    Spec.Ensures((Sum r) => r != null && r.Cents == checked(Cents + Cents));
                    return new Sum(checked(Cents + Cents));
                }

                [Verify] public static long Double(long cents)
                {
                    Spec.Requires(cents >= 0L && cents <= {{most}}L);
                    Spec.Ensures((long r) => r == checked(cents + cents));
                    return new Sum(cents).Twice().Cents;
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        Assert.AreEqual(valid ? 0 : 2, run.ExitCode, run.All);
        var rule = E2E.ReadResult(output).Results.Single(r => r.Rule.StartsWith("DOUBLE", StringComparison.Ordinal));
        Assert.AreEqual(valid ? ResultStatus.Proven : ResultStatus.Refuted, rule.Status, run.All);
        Assert.AreEqual(valid ? null : "SEL2003", valid ? null : rule.Code, run.All);
    }

    // issue 293
    [TestMethod]
    [DataRow("Spec.Requires(x <= 100L);", "", true)]
    [DataRow("", "Spec.Requires(x <= 100L);", false)]
    public async Task ThePreconditionOfTheOverrideThatRunsApplies(string onBase, string onOverride, bool valid)
    {
        var fixture = Fixture.Create("Overrides", $$"""
            using Selvage;
            public class Fee
            {
                [Verify] public virtual long Of(long x)
                {
                    {{onBase}}
                    Spec.Ensures((long r) => r == 0L);
                    return 0L;
                }
            }

            public sealed class Flat : Fee
            {
                [Verify] public override long Of(long x)
                {
                    {{onOverride}}
                    Spec.Ensures((long r) => r == x);
                    return x;
                }

                [Verify] public long Twice(long x)
                {
                    Spec.Requires(x >= 0L && x <= 101L);
                    Spec.Ensures((long r) => r == x);
                    return Of(x);
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(3, results, run.All);
        var caller = results.Single(r => r.Rule.StartsWith("TWICE", StringComparison.Ordinal));
        Assert.AreEqual(valid ? ResultStatus.Proven : ResultStatus.Refuted, caller.Status, run.All);
        Assert.AreEqual(valid ? null : "SEL2003", caller.Status == ResultStatus.Proven ? null : caller.Code);
        Assert.IsTrue(results.Where(r => r != caller).All(r => r.Status == ResultStatus.Proven), run.All);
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
    public async Task ASecondKernelAcceptsTheStatementAboutTheCalls()
    {
        var fixture = Fixture.Create("Kernel", """
            using System;
            using Selvage;
            public static class Stock
            {
                [Verify] public static int Half(int amount)
                {
                    Spec.Requires(amount >= 0 && amount <= 100);
                    Spec.Ensures((int r) => r <= amount);
                    return amount - 1 < 0 ? 0 : amount - 1;
                }

                [Verify] public static int Take(int amount)
                {
                    Spec.Requires(amount >= 0 && amount <= 100);
                    Spec.Ensures((int r) => r <= amount);
                    return Half(amount);
                }

                [Verify] public static int TakeOrThrow(int amount)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(amount < 0 || amount > 100);
                    Spec.Ensures((int r) => r <= amount);
                    if (amount < 0 || amount > 100) throw new ArgumentOutOfRangeException();
                    return Half(amount);
                }
            }
            """);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output, "--second-kernel");
        Assert.AreEqual(0, run.ExitCode, run.All);
        var results = E2E.ReadResult(output).Results;
        Assert.IsTrue(results.All(r => r.SecondKernel is not null), run.All);
        Assert.AreEqual(2, results.Count(r => r.Statement!.Contains("WithCalls", StringComparison.Ordinal)), run.All);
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
