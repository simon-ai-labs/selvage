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
    public async Task AccessorsAreProvenAndAWrongOneIsRefuted()
    {
        const string Correct = """
            public sealed class Account
            {
                private int _limit;
                private int _used;
                public int Free
                {
                    [Verify] get { Spec.Requires(_used >= 0 && _limit >= _used); Spec.Ensures((int r) => r >= 0 && r == _limit - _used); return _limit - _used; }
                }
                public int Limit
                {
                    get => _limit;
                    [Verify] set { Spec.Ensures(() => _limit == value && _used == Spec.Old(_used)); _limit = value; }
                }
            }
            """;
        var (proven, results) = await VerifyAsync(Correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        CollectionAssert.AreEquivalent(new[] { "get_Free", "set_Limit" }, results.Keys.ToArray());

        var (refuted, _) = await VerifyAsync(Correct.Replace("_limit >= _used", "_limit >= 0", StringComparison.Ordinal).Replace("_limit = value; }", "_limit = value + 1; }", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.All, "error SEL2001: Method get_Free is refuted. Input (this = new, this._limit = 0, this._used = 1): the DLL returns -1.");
        StringAssert.Contains(refuted.All, "error SEL2001: Method set_Limit is refuted.");
    }

    /// <summary>A quotient as the width of a shift, compared with every pair of two enums: over a hundred goals, more than the default limit of Lean for one theorem.</summary>
    [TestMethod]
    public async Task ManyPathsOverTwoEnumsAreProven()
    {
        var (run, results) = await VerifyAsync("""
                public enum N { SByte, Byte, Int16, UInt16, Int32, UInt32, Int64, UInt64 }
                public enum T { Bool, Int32, Int64, UInt32, UInt64 }
                internal static int Bits(N n) => 8 << ((int)n / 2);
                internal static T Type(N n) => n switch { N.UInt32 => T.UInt32, N.Int64 => T.Int64, N.UInt64 => T.UInt64, _ => T.Int32 };

                [Verify] public static bool Computes(N number, T type)
                {
                    Spec.Requires(number >= N.SByte && number <= N.UInt64);
                    Spec.Ensures((bool r) => r == ((number == N.Int32 && type == T.Int32) || (number == N.UInt32 && type == T.UInt32) || (number == N.Int64 && type == T.Int64) || (number == N.UInt64 && type == T.UInt64)));
                    return Bits(number) >= 32 && Type(number) == type;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["Computes"].Status);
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
                    Spec.Ensures((long r) => r == (long)(a - b) * (a - b));
                    Spec.Ensures((long r) => r >= 0L);
                    return (long)(a - b) * (a - b);
                }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var line = run.Out.Split('\n').Single(l => l.Contains("SEL3001", StringComparison.Ordinal));
        StringAssert.Contains(line, "not shown is (long r) => r >= 0L in ");
        Assert.DoesNotContain("(long r) => r == (long)(a - b) * (a - b)", line, "The clause that was shown is not named.");
        StringAssert.Contains(line, "inputs tried violates the rule, which proves nothing.");
        foreach (var inner in new[] { "omega", "hull", "Lean", "simp" })
        {
            Assert.DoesNotContain(inner, line);
        }
    }

    private const string OpenOnAPath = """
            [Verify] public static long Area(int a, int b)
            {
                Spec.Ensures((long r) => r >= 0L);
                Spec.Ensures((long r) => r == 0L || a > 0);
                if (a <= 0)
                    return 0L;
                var least = 1;
                if (b < least)
                {
                    return 0L;
                }

                return (long)(a - b) * (a - b);
            }

            [Verify] public static long Choice(int kind, int a, int b)
            {
                Spec.Requires(a >= 0 && b >= 0);
                Spec.Ensures((long r) => r >= 0L);
                switch (kind)
                {
                    case 1: return a;
                    case 2: return (long)(a - b) * (a - b);
                    default: return b;
                }
            }

            [Verify] public static int Returns(bool scale, int a, int b)
            {
                Spec.Requires(a >= 0 && a <= 60000 && b >= 0 && b <= 60000 - a);
                Spec.Ensures((int r) => true);
                return scale ? checked(a * b) : a;
            }

            [Verify] public static long Straight(int a, int b)
            {
                Spec.Requires(a >= 0 && b >= 0);
                Spec.Ensures((long r) => r >= 0L);
                return (long)(a - b) * (a - b);
            }
        """;

    [TestMethod]
    public async Task OpenProofNamesThePathOnWhichItIsOpen()
    {
        var (run, results) = await VerifyAsync(OpenOnAPath);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Code == Codes.ProofOpen), run.ToString());
        var lines = Class(OpenOnAPath).Split('\n').ToList();
        int Line(string text) => lines.FindIndex(l => l.Contains(text, StringComparison.Ordinal)) + 1;

        var area = results["Area"].Reason;
        StringAssert.Contains(area, $"({Line("r >= 0L")},22) on the path where a <= 0 is false (line {Line("a <= 0")}) and b < least is false (line {Line("b < least")}), up to line {Line("return (long)(a - b) * (a - b);")}. None of the ");
        Assert.DoesNotContain("r == 0L || a > 0", area, "The clause that was shown is not named.");
        StringAssert.Contains(results["Choice"].Reason, $" on the path where case 2: is matched (line {Line("case 2:")}), up to line {Line("case 2:")}. ");
        StringAssert.Contains(results["Returns"].Reason, $"another exception on the path where scale is true (line {Line("scale ?")}), up to line {Line("scale ?")}. ");
        Assert.DoesNotContain("on the path", results["Straight"].Reason, "A method without a decision has one path.");
        foreach (var inner in new[] { "omega", "hull", "Lean", "simp" })
        {
            Assert.DoesNotContain(inner, run.Out);
        }
    }

    [TestMethod]
    public async Task PathOfARuleAboutObjectsReadsFieldsTheRuleDoesNotName()
    {
        const string source = """
            using Selvage;

            namespace Ordinary;

            public sealed class Order
            {
                private bool _closed;
                private long _total;
                public Order? Previous;

                [Verify] public void Add(int count, int price)
                {
                    Spec.Requires(count >= 0 && price >= 0);
                    Spec.Ensures(() => _total >= 0L || Spec.Old(_total) != 0L);
                    if (_closed) return;
                    if (Previous != null) { _total = 1L; return; }
                    if (_total != 0L) return;
                    _total = (long)(count - price) * (count - price);
                }
            }
            """;
        var fixture = Fixture.Create("Ordinary", source);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        StringAssert.Contains(E2E.ReadResult(outDir).Results.Single().Reason,
            "on the path where _closed is false (line 15) and Previous != null is false (line 16) and _total != 0L is false (line 17). None of the ");
    }
}
