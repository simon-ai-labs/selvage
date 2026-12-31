namespace Selvage.E2E.Tests;

/// <summary>Loops with <c>Spec.Invariant</c> and <c>Spec.Decreases</c>, with the real prover.</summary>
[TestClass]
public sealed class LoopRuleTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, Fixture Fixture, string Out)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Loops", $$"""
            using System;
            using Selvage;

            namespace Loops;

            public static class Rules
            {
            {{methods}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), fixture, outDir);
    }

    private const string Up = """
            [Verify] public static int Up(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((int r) => r == n);
                int i = 0;
                while (i < n)
                {
                    Spec.Invariant(() => 0 <= i && i <= n);
                    Spec.Decreases(() => n - i);
                    i++;
                }

                return i;
            }
        """;

    [TestMethod]
    public async Task LoopsOfEveryFormAreProvenForAllInputs()
    {
        var (run, results, _, _) = await VerifyAsync(Up + """
                [Verify] public static long Twice(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((long r) => r == 2L * n);
                    long sum = 0;
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Invariant(() => sum == 2L * i);
                        Spec.Decreases(() => n - i);
                        if (i == 7) { sum += 2; continue; }
                        sum = checked(sum + 2L);
                    }

                    return sum;
                }

                [Verify] public static int Down(int n)
                {
                    Spec.Requires(n >= 1);
                    Spec.Ensures((int r) => r == n);
                    var steps = 0;
                    do
                    {
                        Spec.Invariant(() => n >= 1 && steps >= 0 && (long)n + steps == Spec.Old(n));
                        Spec.Decreases(() => n);
                        n--;
                        steps++;
                    }
                    while (n > 0);
                    return steps;
                }

                [Verify] public static int Both(int a, int b)
                {
                    Spec.Requires(a >= 0 && b >= 0 && a <= 1000000 && b <= 1000000);
                    Spec.Ensures((int r) => r == a + b);
                    var r = 0;
                    for (int i = 0; i < a; i++)
                    {
                        Spec.Invariant(() => i >= 0 && i <= a && r == i);
                        Spec.Decreases(() => (long)a - i);
                        r++;
                    }

                    for (int i = 0; i < b; i++)
                    {
                        Spec.Invariant(() => i >= 0 && i <= b && r == a + i);
                        Spec.Decreases(() => (long)b - i);
                        r++;
                    }

                    return r;
                }

                [Verify]
                public static long Sum(int count, int price)
                {
                    Spec.Requires(price >= 0 && price <= 1_000);
                    Spec.Throws<ArgumentOutOfRangeException>(count < 0);
                    Spec.Ensures((long r) => r >= count - 1L || price == 0);

                    if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
                    long sum = 0;
                    for (var i = 0; i < count; i++)
                    {
                        Spec.Invariant(() => i >= 0 && sum >= 0L && sum <= 1_000L * i && (price == 0 || sum >= i));
                        Spec.Decreases(() => (long)count - i);
                        sum += price;
                    }

                    return sum;
                }

                [Verify] public static int Limited(int n)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(n < 0);
                    Spec.Ensures((int r) => r == n);
                    if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
                    int i = 0;
                    while (true)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Decreases(() => (long)n - i);
                        if (i == n) break;
                        i++;
                    }

                    return i;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(6, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    private static string Series(string name, string start, string condition, string step, string invariant, string measure, string result, string add) => $$"""
            [Verify] public static int {{name}}(int n)
            {
                Spec.Requires(n >= 0 && n <= 1000);
                Spec.Ensures((int r) => r == {{result}});
                var sum = 0;
                for (var i = {{start}}; {{condition}}; {{step}})
                {
                    Spec.Invariant(() => {{invariant}});
                    Spec.Decreases(() => {{measure}});
                    sum += {{add}};
                }

                return sum;
            }

        """;

    // issue 428
    [TestMethod]
    public async Task SumsOfNumbersInARowAreProvenAgainstTheirFormula()
    {
        const string formula = "n * (n + 1) / 2";
        var (run, results, _, _) = await VerifyAsync(
            Series("Half", "1", "i <= n", "i++", "i >= 1 && i <= n + 1 && sum == (i - 1) * i / 2", "n - i + 1", formula, "i")
            + Series("Doubled", "1", "i <= n", "i++", "i >= 1 && i <= n + 1 && sum >= 0 && sum <= 1000000 && 2 * sum == (i - 1) * i", "n - i + 1", formula, "i")
            + Series("FromZero", "0", "i <= n", "i++", "i >= 0 && i <= n + 1 && sum == i * (i - 1) / 2", "n - i + 1", formula, "i")
            + Series("Down", "n", "i > 0", "i--", "i >= 0 && i <= n && sum == (n * (n + 1) - i * (i + 1)) / 2", "i", formula, "i")
            + Series("Odd", "0", "i < n", "i++", "i >= 0 && i <= n && sum == i * i", "n - i", "n * n", "2 * i + 1"));

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(5, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    // issue 428
    [TestMethod]
    public async Task ASumThatForgetsItsLastNumberIsRefuted()
    {
        var (run, results, _, _) = await VerifyAsync(
            Series("Short", "1", "i < n", "i++", "i >= 1 && i <= n + 1 && sum == (i - 1) * i / 2", "n - i + 1", "n * (n + 1) / 2", "i"));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.Refuted, results["Short"].Code, run.ToString());
        StringAssert.Contains(run.Out, "Input (n = 1): the DLL returns 0");
    }

    [TestMethod]
    public async Task WrongCodeIsRefutedAndWrongClausesProveNothing()
    {
        static string Loop(string name, string start, string condition, string invariant, string measure, string step) => $$"""
                [Verify] public static int {{name}}(int n)
                {
                    Spec.Requires(n >= 0 && n <= 1000);
                    Spec.Ensures((int r) => r == n);
                    int i = {{start}};
                    while ({{condition}})
                    {
                        Spec.Invariant(() => {{invariant}});
                        Spec.Decreases(() => {{measure}});
                        {{step}}
                    }

                    return i;
                }

            """;
        var (run, results, _, _) = await VerifyAsync(Loop("Far", "0", "i <= n", "0 <= i && i <= n", "n - i", "i++;")
            + Loop("Weak", "0", "i < n", "0 <= i", "n - i", "i++;")
            + Loop("Late", "0", "i < n", "0 <= i && i < n", "n - i", "i++;")
            + Loop("Grows", "0", "i < n", "0 <= i && i <= n", "i", "i++;")
            + Loop("False", "0", "i < n", "i == 5", "n - i", "i++;"));

        Assert.AreEqual(Codes.Refuted, results["Far"].Code, "The search does not care about the clauses." + run);
        StringAssert.Contains(run.Out, "Input (n = 0): the DLL returns 1");
        foreach (var open in new[] { "Late", "Grows", "False" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
        }

        StringAssert.Contains(run.Out, "and that every loop keeps its Spec.Invariant and lowers its Spec.Decreases");
        Assert.AreEqual(ResultStatus.Proven, results["Weak"].Status, "That n - i is never negative says the rest." + run);
    }

    [TestMethod]
    public async Task EvidenceIsCheckedWithoutThePdbAndAnotherPlaceIsRejected()
    {
        var (run, results, fixture, outDir) = await VerifyAsync(Up);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var file = Directory.GetFiles(outDir, "evidence.json", SearchOption.AllDirectories).Single(f => File.ReadAllText(f).Contains(results["Up"].Rule, StringComparison.Ordinal));
        var evidence = EvidenceJson.Read<JobEvidence>(File.ReadAllText(file));
        Assert.HasCount(1, evidence.Loops!);

        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        File.WriteAllText(file, EvidenceJson.Write(evidence with { Loops = [new LoopPlace(evidence.Loops![0].Head + 1, evidence.Loops[0].Slots)] }));
        var tampered = await fixture.RunAsync("check", outDir);
        Assert.AreNotEqual(0, tampered.ExitCode, tampered.ToString());
        StringAssert.Contains(tampered.Out + tampered.Error, Codes.StatementMismatch);
    }
}
