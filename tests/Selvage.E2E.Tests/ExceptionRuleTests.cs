using Selvage.Evidence;

namespace Selvage.E2E.Tests;

/// <summary>Rules that say when a method throws (<c>Spec.Throws</c>), with the real prover.</summary>
[TestClass]
public sealed class ExceptionRuleTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, Fixture Fixture, string Out)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Guards", $$"""
            using System;
            using Selvage;

            namespace Guards;

            public sealed class Account
            {
                private long _balance;

                public Account(long balance) => _balance = balance;

                [Verify] public void Withdraw(long amount)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(amount <= 0L);
                    Spec.Throws<InvalidOperationException>(amount > 0L && amount > _balance);
                    Spec.Ensures(() => _balance == Spec.Old(_balance) - amount);
                    if (amount <= 0L) throw new ArgumentOutOfRangeException(nameof(amount), "not positive");
                    if (amount > _balance) throw new InvalidOperationException("too little");
                    _balance -= amount;
                }

                public long Balance => _balance;
            }

            public static class Rules
            {
            {{methods}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), fixture, outDir);
    }

    [TestMethod]
    public async Task GuardsOverflowDivisionAndNullAreProven()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Guard(int a)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(a < 0);
                    Spec.Ensures((int r) => r == a);
                    if (a < 0) throw new ArgumentOutOfRangeException(nameof(a));
                    return a;
                }

                [Verify] public static int Next(int a) { Spec.Throws<OverflowException>(a == int.MaxValue); Spec.Ensures((int r) => r > a); return checked(a + 1); }

                [Verify] public static int Share(int total, int parts)
                {
                    Spec.Throws<DivideByZeroException>(parts == 0);
                    Spec.Throws<OverflowException>(total == int.MinValue && parts == -1);
                    return total / parts;
                }

                [Verify] public static long Read(Account account)
                {
                    Spec.Throws<NullReferenceException>(account == null);
                    Spec.Ensures((long r) => r == account.Balance);
                    return account.Balance;
                }

                [Verify] public static byte Small(byte a) { Spec.Throws<ArgumentException>(a > 9); Spec.Ensures((byte r) => r == a); if (a > 9) throw new ArgumentException("no digit"); return a; }

                private static void Positive(int a) { if (a <= 0) throw new ArgumentOutOfRangeException(nameof(a)); }

                [Verify] public static int Called(int a) { Spec.Throws<ArgumentOutOfRangeException>(a <= 0); Spec.Ensures((int r) => r == a); Positive(a); return a; }

                [Verify] public static int Never(int a) { Spec.Requires(a > 5); Spec.Throws<NotSupportedException>(true); throw new NotSupportedException(); }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(8, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
        StringAssert.Contains(results["Guard"].Statement, ".contract.Throwing");
        Assert.DoesNotContain("SEL5002", run.Out, "Next and Share do overflow.");
    }

    [TestMethod]
    public async Task EveryDeviationFromTheNamedExceptionIsRefutedAtItsClause()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Missing(int a) { Spec.Throws<ArgumentOutOfRangeException>(a < 0); Spec.Ensures((int r) => r == a); return a; }
                [Verify] public static int Always(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a); throw new ArgumentException("x"); }
                [Verify] public static int Derived(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a); if (a < 0) throw new ArgumentOutOfRangeException(); return a; }
                [Verify] public static int Edge(int a) { Spec.Throws<ArgumentException>(a <= 0); Spec.Ensures((int r) => r == a); if (a < 0) throw new ArgumentException("x"); return a; }
                [Verify] public static int Both(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Throws<FormatException>(a < 5); if (a < 0) throw new ArgumentException("x"); return a < 5 ? throw new FormatException() : a; }
                [Verify] public static int Clause(int a) { Spec.Throws<OverflowException>(checked(a + 1) < a); return a; }
                [Verify] public static long Unguarded(Account account) { Spec.Throws<ArgumentNullException>(account == null); return account.Balance; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "Missing", "Always", "Derived", "Edge", "Both", "Clause", "Unguarded" })
        {
            Assert.AreEqual(Codes.Refuted, results[name].Code, name + run);
        }

        StringAssert.Contains(run.Out, "the DLL returns -2147483648, expected the exception System.ArgumentOutOfRangeException. Violated: a < 0 in ");
        StringAssert.Contains(run.Out, "Input (a = 0): the DLL throws System.ArgumentException.");
        StringAssert.Contains(run.Out, "the DLL throws System.ArgumentOutOfRangeException, expected the exception System.ArgumentException.");
        StringAssert.Contains(run.Out, "Input (a = 0): the DLL returns 0, expected the exception System.ArgumentException.");
        StringAssert.Contains(run.Out, "expected the exception System.ArgumentException and System.FormatException. Violated: a < 5 in ");
        StringAssert.Contains(run.Out, "The clause checked(a + 1) < a in ");
        StringAssert.Contains(run.Out, "Input (account = null): the DLL throws System.NullReferenceException, expected the exception System.ArgumentNullException.");
        Assert.AreEqual(ResultStatus.Proven, results["Withdraw"].Status, run.ToString());
    }

    [TestMethod]
    public async Task AnExceptionBehindANumberTheSearchDoesNotTryStaysOpen()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Hidden(int a, int b)
                {
                    Spec.Throws<ArgumentException>(a < 0);
                    if (a < 0) throw new ArgumentException("x");
                    if (a / 7 == 12345 && b / 11 == 54321) throw new ArgumentException("y");
                    return a;
                }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.ProofOpen, results["Hidden"].Code);
        StringAssert.Contains(run.Out, "not shown is that the method throws exactly the exceptions that Spec.Throws names and returns for every other admitted input");
    }

    [TestMethod]
    public async Task TheReportOfAWeakerStatementIsRejected()
    {
        var (run, results, fixture, outDir) = await VerifyAsync("""
                [Verify] public static int Guard(int a) { Spec.Throws<ArgumentException>(a < 0); if (a < 0) throw new ArgumentException("x"); return a; }
            """);
        Assert.AreEqual(0, run.ExitCode, run.ToString());

        // The same evidence, but Lean is said to have checked the statement without exceptions.
        var id = results["Guard"].Rule;
        var job = Directory.GetFiles(outDir, "lean.raw.json", SearchOption.AllDirectories).Single(f => File.ReadAllText(f).Contains(id, StringComparison.Ordinal));
        var raw = File.ReadAllText(job);
        var weaker = raw.Replace("Throwing", "Obligation", StringComparison.Ordinal).Replace($" SelvageGenerated.{id}.asked", "", StringComparison.Ordinal);
        Assert.AreNotEqual(raw, weaker);
        File.WriteAllText(job, weaker);
        var evidence = Path.Combine(Path.GetDirectoryName(job)!, "evidence.json");
        File.WriteAllText(evidence, File.ReadAllText(evidence).Replace(Hashing.Sha256Hex(raw), Hashing.Sha256Hex(weaker), StringComparison.Ordinal));

        var check = await fixture.RunAsync("check", outDir);
        Assert.AreNotEqual(0, check.ExitCode, check.ToString());
        StringAssert.Contains(check.Out + check.Error, Codes.StatementMismatch);
    }
}
