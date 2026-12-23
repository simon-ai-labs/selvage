using Selvage.Evidence;

namespace Selvage.E2E.Tests;

/// <summary>Everyday rules that version 1.0.0 left open or explained badly, with the real prover.</summary>
[TestClass]
public sealed class OrdinaryRuleTests
{
    private static string Class(string methods) => $$"""
        using Selvage;

        namespace Ordinary;

        public static class Rules
        {
            private const int Floor = -10;

        {{methods}}
        }
        """;

    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Ordinary", Class(methods));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal));
    }

    [TestMethod]
    public async Task NegativeBoundsMixedConditionsAndLargeConstantsAreProven()
    {
        var (run, results) = await VerifyAsync("""
                [Verify] public static int NextFrom(int a) { Spec.Requires(a >= -5 && a <= 5); Spec.Ensures((int r) => r >= -4); return checked(a + 1); }
                [Verify] public static int FromFloor(int a) { Spec.Requires(a >= Floor && a <= 5); Spec.Ensures((int r) => r >= -9); return checked(a + 1); }
                [Verify] public static long Lower(long a) { Spec.Requires(a >= 0L && a <= 5L); Spec.Ensures((long r) => r >= -4L); return checked(a - 4L); }
                [Verify] public static int Abs(int a) { Spec.Requires(a != int.MinValue); Spec.Ensures((int r) => r >= 0); return a < 0 ? checked(0 - a) : a; }

                [Verify] public static bool MaySignIn(int status, bool passwordMatches, int failures)
                {
                    Spec.Ensures((bool r) => r == (status == 1 && passwordMatches && failures < 5));
                    return status == 1 && passwordMatches && failures < 5;
                }

                [Verify] public static bool Four(int n, bool a, bool b, bool c, bool d) { Spec.Ensures((bool r) => r == (n > 0 && a && b && c && d)); return n > 0 && a && b && c && d; }

                [Verify] public static bool Early(bool x, bool y, long a, long b, long c)
                {
                    Spec.Ensures((bool r) => r == (x && !y && a >= b && c > 0L));
                    if (!x || y) return false;
                    return a >= b && c > 0L;
                }

                [Verify] public static int Owners(int owners, bool wasOwner, bool isOwner)
                {
                    Spec.Requires(owners >= 1 && owners <= 1_000_000);
                    Spec.Ensures((int r) => r >= 0);
                    Spec.Ensures((int r) => wasOwner && !isOwner ? r == checked(owners - 1) : !wasOwner && isOwner ? r == checked(owners + 1) : r == owners);
                    if (wasOwner && !isOwner) return checked(owners - 1);
                    return !wasOwner && isOwner ? checked(owners + 1) : owners;
                }

                [Verify] public static long Deadline(long at)
                {
                    Spec.Requires(at >= 0L && at <= 1_000_000_000L);
                    Spec.Ensures((long r) => checked(r - at) == 2_592_000L);
                    return checked(at + 2_592_000L);
                }

                [Verify] public static long Tax(long net)
                {
                    Spec.Requires(net >= 0L && net <= 1_000_000_000L);
                    Spec.Ensures((long r) => r == checked(net * 19L));
                    return checked(net * 19L);
                }

                [Verify] public static long LineTotal(int quantity, int price) { Spec.Ensures((long r) => r == (long)quantity * price); return (long)quantity * price; }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(11, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod]
    public async Task DefectsBehindAConstantOfTheCodeAndOverflowsAreNamed()
    {
        var (run, results) = await VerifyAsync("""
                [Verify] public static bool Rare(long a) { Spec.Ensures((bool r) => r); return a != 7_777_777L; }
                [Verify] public static bool Clause(int a) { Spec.Ensures((bool r) => checked(a + 1) > a); return true; }
                [Verify] public static int Throws(int a) { Spec.Ensures((int r) => r == checked(a + 1)); return checked(a + 1); }
                [Verify] public static long Tax(long net) { Spec.Requires(net >= 0L && net <= 1000L); Spec.Ensures((long r) => r == checked(net * 19L)); return checked(net * 18L); }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Code == Codes.Refuted), run.ToString());
        StringAssert.Contains(run.Out, "Input (a = 7777777): the DLL returns false");
        StringAssert.Contains(run.Out, "Input (a = 2147483647): the DLL returns true.");
        StringAssert.Contains(run.Out, "(bool r) => checked(a + 1) > a");
        StringAssert.Contains(run.Out, "overflows for this input");
        StringAssert.Contains(run.Out, "the DLL throws System.OverflowException");
    }

    [TestMethod]
    public async Task OpenProofNamesTheClauseOfTheSourceAndNothingOfTheProver()
    {
        var (run, _) = await VerifyAsync("""
                [Verify] public static long Area(int a, int b)
                {
                    Spec.Requires(a >= 0 && b >= 0);
                    Spec.Ensures((long r) => r == (long)a * b);
                    Spec.Ensures((long r) => r >= 0L);
                    return (long)a * b;
                }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var line = run.Out.Split('\n').Single(l => l.Contains("SEL3001", StringComparison.Ordinal));
        StringAssert.Contains(line, "not shown is (long r) => r >= 0L in ");
        Assert.DoesNotContain("(long r) => r == (long)a * b", line, "The clause that was shown is not named.");
        StringAssert.Contains(line, "inputs tried violates the rule, which proves nothing.");
        foreach (var inner in new[] { "omega", "hull", "Lean", "simp" })
        {
            Assert.DoesNotContain(inner, line);
        }
    }
}
