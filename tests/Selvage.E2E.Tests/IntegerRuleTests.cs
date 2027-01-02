namespace Selvage.E2E.Tests;

/// <summary>Integers of every width and sign, bits, products of two variables and division, with the real prover (issues 25 and 45).</summary>
[TestClass]
public sealed class IntegerRuleTests
{
    private static string Class(string members) => "using Selvage;\nnamespace Numbers;\n[System.Flags] public enum Color : byte { Red = 1, Green = 2, Blue = 4 }\n" + members;

    private static async Task<(CliResult Run, Dictionary<string, RuleResult> Results)> VerifyAsync(string name, string members, params string[] extra)
    {
        var fixture = Fixture.Create(name, Class(members));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, extra);
        var result = E2E.ReadResult(outDir);
        return (run, result.Results.ToDictionary(r => new string(r.Rule.TakeWhile(c => !char.IsDigit(c)).ToArray()), StringComparer.Ordinal));
    }

    private static async Task ProvenAsync(string name, string members)
    {
        var (run, results) = await VerifyAsync(name, members);
        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
        // issue 529: a method without a result would go unnoticed.
        Assert.HasCount(Regex.Count(members, Regex.Escape("[Verify]")), results, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod]
    public Task RulesAboutUnsignedAndNarrowIntegersAreProven() => ProvenAsync("Integers", """
        public static class M
        {
            [Verify] public static uint Id(uint a) { Spec.Ensures((uint r) => r == a); return a; }
            [Verify] public static byte Nibble(byte b) { Spec.Ensures((byte r) => r <= 15 && r == b % 16); return (byte)(b & 0x0F); }
            [Verify] public static ulong High(uint hi, uint lo) { Spec.Ensures((ulong r) => r == (ulong)hi * 4294967296UL + lo); return ((ulong)hi << 32) | lo; }
            [Verify] public static uint Half(uint a) { Spec.Ensures((uint r) => r == a / 2 && a - r - r <= 1); return a >> 1; }
            [Verify] public static int Sar(int a) { Spec.Ensures((int r) => 8L * r <= a && a < 8L * r + 8); return a >> 3; }
            [Verify] public static uint Common(uint a, uint b) { Spec.Ensures((uint r) => r <= a && r <= b); return a & b; }
            [Verify] public static bool Has(Color c) { Spec.Ensures((bool r) => r == ((c & Color.Green) != 0)); return (c & Color.Green) == Color.Green; }
            /* the bounds check of Span.Slice */
            [Verify] public static bool Slice(int start, int length, int size)
            {
                Spec.Requires(size >= 0);
                Spec.Ensures((bool r) => r == (start >= 0 && length >= 0 && start <= size && length <= size - start));
                if ((uint)start > (uint)size || (uint)length > (uint)(size - start)) return false;
                return true;
            }
        }
        public sealed class Meter
        {
            private uint _count;
            private byte _level;
            [Verify] public void Raise(byte by)
            {
                Spec.Requires(_level <= 100 && by <= 100);
                Spec.Ensures(() => _level == Spec.Old(_level) + by && _count == Spec.Old(_count));
                _level += by;
            }
        }
        """);

    [TestMethod]
    public Task RulesAboutProductsAndQuotientsAreProven() => ProvenAsync("Products", """
        public static class M
        {
            [Verify] public static long Total(int quantity, long price)
            {
                Spec.Requires(quantity >= 0 && quantity <= 1000 && price >= 0 && price <= 1_000_000L);
                Spec.Ensures((long r) => r >= 0 && r <= 1_000_000_000L && (quantity != 0 || r == 0) && (quantity < 1 || r >= price));
                return checked(quantity * price);
            }
            [Verify] public static long Discounted(long price, int percent)
            {
                Spec.Requires(price >= 0 && price <= 1_000_000_000L && percent >= 0 && percent <= 100);
                Spec.Ensures((long r) => r >= 0 && r <= price);
                return price - price * percent / 100;
            }
            [Verify] public static long Line(int quantity, long price, long fee)
            {
                Spec.Requires(quantity >= 0 && quantity <= 1000 && price >= 0 && price <= 1_000_000L && fee >= 0 && fee <= 1000L);
                Spec.Ensures((long r) => r == quantity * price + quantity * fee);
                return quantity * (price + fee);
            }
            [Verify] public static int Pages(int items, int size)
            {
                Spec.Requires(items >= 0 && items <= 1_000_000 && size >= 1 && size <= 1000);
                Spec.Ensures((int r) => r * size >= items && (r - 1) * size < items);
                return (items + size - 1) / size;
            }
            [Verify] public static int Rest(int a, int b)
            {
                Spec.Requires(a >= 0 && b > 0);
                Spec.Ensures((int r) => r == a % b && r >= 0 && r < b);
                return a - a / b * b;
            }
            [Verify] public static long Gross(long net, int rate)
            {
                Spec.Requires(net >= 0 && net <= 1_000_000_000_000L && rate >= 0 && rate <= 100);
                Spec.Ensures((long r) => r >= net && 100 * (r - net) <= net * rate + 50 && 100 * (r - net) > net * rate - 50);
                return net + (net * rate + 50) / 100;
            }
        }
        """);

    /// <summary>A number times itself is not negative, also as the difference of two (issue 175).</summary>
    [TestMethod]
    public Task RulesAboutSquaresAreProven() => ProvenAsync("Squares", """
        public static class M
        {
            [Verify] public static int Square(int x) { Spec.Requires(x >= -1000 && x <= 1000); Spec.Ensures((int r) => r >= 0); return x * x; }
            [Verify] public static long Wide(int x) { Spec.Ensures((long r) => r >= 0); return (long)x * x; }
            [Verify] public static int Checked(int x) { Spec.Requires(x >= -46340 && x <= 46340); Spec.Ensures((int r) => r >= 0); return checked(x * x); }
            [Verify] public static int Sum(int x, int y)
            {
                Spec.Requires(x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000);
                Spec.Ensures((int r) => r >= 0);
                return x * x + y * y;
            }
            [Verify] public static int Apart(int x, int y)
            {
                Spec.Requires(x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000);
                Spec.Ensures((int r) => r >= 0);
                return (x - y) * (x - y);
            }
            [Verify] public static int Distance(int x, int y)
            {
                Spec.Requires(x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000);
                Spec.Ensures((int r) => r >= 0);
                return x * x - 2 * x * y + y * y;
            }
        }
        """);

    /// <summary>A square that wraps around can be negative, and that of zero is not positive (issue 175).</summary>
    [TestMethod]
    public async Task WrongRulesAboutSquaresAreRefuted()
    {
        var (run, byRule) = await VerifyAsync("WrongSquares", """
            public static class M
            {
                [Verify] public static int Wraps(int x) { Spec.Ensures((int r) => r >= 0); return unchecked(x * x); }
                [Verify] public static int Positive(int x) { Spec.Requires(x >= -1000 && x <= 1000); Spec.Ensures((int r) => r >= 1); return x * x; }
                [Verify] public static int Distance(int x, int y)
                {
                    Spec.Requires(x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000);
                    Spec.Ensures((int r) => r >= 1);
                    return x * x - 2 * x * y + y * y;
                }
            }
            """);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = byRule.Values.ToDictionary(r => r.Title!, StringComparer.Ordinal);
        Assert.HasCount(3, results, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Refuted), run.ToString());
        var wraps = int.Parse(results["Wraps"].Counterexample!.Args[0]);
        Assert.IsLessThan(0, unchecked(wraps * wraps));
        Assert.AreEqual("0", results["Positive"].Counterexample!.Args[0]);
        var distance = results["Distance"].Counterexample!.Args;
        Assert.AreEqual(distance[0], distance[1]);
    }

    [TestMethod]
    public async Task BrokenVariantsAreRefutedWithTheirInput()
    {
        var (run, results) = await VerifyAsync("Broken", """
            public static class M
            {
                [Verify] public static uint Half(uint a) { Spec.Ensures((uint r) => r <= 2147483646u); return a >> 1; }
                [Verify] public static byte Cut(byte b) { Spec.Ensures((byte r) => r == b); return (byte)(b & 0x7F); }
                [Verify] public static int Share(int a, int b) { Spec.Requires(a >= 0); Spec.Ensures((int r) => r <= a); return a / b; }
                [Verify] public static bool Signed(int start, int size) { Spec.Requires(size >= 0); Spec.Ensures((bool r) => r == (start >= 0 && start <= size)); return !(start > size); }
                [Verify] public static ulong Top(ulong a) { Spec.Ensures((ulong r) => r >= a); return a + 1; }
            }
            """);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Refuted), run.ToString());
        Assert.IsGreaterThanOrEqualTo(4294967294u, uint.Parse(results["HALF"].Counterexample!.Args[0]));
        Assert.IsGreaterThanOrEqualTo(128, byte.Parse(results["CUT"].Counterexample!.Args[0]));
        Assert.AreEqual("0", results["SHARE"].Counterexample!.Args[1]);
        StringAssert.Contains(results["SHARE"].Counterexample!.Actual, "System.DivideByZeroException");
        Assert.IsLessThan(0, int.Parse(results["SIGNED"].Counterexample!.Args[0]));
        Assert.AreEqual("18446744073709551615", results["TOP"].Counterexample!.Args[0]);
    }

    [TestMethod]
    public async Task ClauseWithANarrowSignedConstantIsTheOneOfCSharp()
    {
        // uint and a constant of type short or sbyte meet in long: below the constant the difference is negative, it does not wrap around (issue 131).
        const string members = """
            public static class M
            {
                private const short Step = 1;
                private const sbyte Three = 3;
                private const short Fee = 5;

                [Verify] public static uint Down(uint x)
                {
                    Spec.Ensures((uint r) => r - Step >= 0);

                    return x; // Down
                }
                [Verify] public static uint Tiny(uint x) { Spec.Ensures((uint r) => r - Three >= 0); return x; }
                [Verify] public static uint Platform(uint x) { Spec.Ensures((uint r) => r - short.MaxValue >= 0); return x; }
                [Verify] public static uint Net(uint gross) { Spec.Ensures((uint r) => r == gross - Fee); return unchecked(gross - 5u); }
                [Verify] public static uint Low(uint x) { Spec.Requires(x - Step < 5); Spec.Ensures((uint r) => r >= 1u); return x; }
            }
            """;
        var (run, results) = await VerifyAsync("Narrow", members, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(5, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Refuted), run.ToString());
        // The hash behind the name can start with a letter, so only the start of the key is known.
        uint Input(string name) => uint.Parse(results.Single(r => r.Key.StartsWith(name, StringComparison.Ordinal)).Value.Counterexample!.Args.Single());
        Assert.AreEqual(0u, Input("DOWN"));
        Assert.IsLessThan(3u, Input("TINY"));
        Assert.IsLessThan(32767u, Input("PLATFORM"));
        Assert.IsLessThan(5u, Input("NET"));
        Assert.AreEqual(0u, Input("LOW"), "The only input that satisfies the precondition and not the postcondition.");
        var before = Class(members).Split("return x; // Down")[0].Split('\n');
        StringAssert.Contains(run.Out, $"Code.cs({before.Length},{before[^1].Length + 1}): error SEL2001: Method Down is refuted. Input (x = 0)");
    }

    [TestMethod]
    public Task ClauseWithANarrowSignedConstantIsProvenWhereItHolds()
        => ProvenAsync("NarrowKept", """
            public static class M
            {
                private const short Step = 1;
                private const short Fee = 5;
                [Verify] public static uint Down(uint x) { Spec.Requires(x >= 1); Spec.Ensures((uint r) => r - Step >= 0); return x; }
                [Verify] public static uint Net(uint gross) { Spec.Requires(gross >= 5); Spec.Ensures((uint r) => r == gross - Fee); return unchecked(gross - 5u); }
            }
            """);

    [TestMethod]
    public async Task ApprovalOfTheOldReadingIsRejectedWithoutBlamingAnotherValue()
    {
        // 1.1.0 read "short Step = 1" as the literal 1, so its approval has the contract that a constant of type int has here (issue 131).
        static string Quotient(string type) => Class($"public static class M {{ private const {type} Step = 1; [Verify] public static uint Whole(uint x) {{ Spec.Ensures((uint r) => r / Step == x); return x; }} }}");
        var fixture = Fixture.Create("NarrowApproved", Quotient("int"));
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        var approve = await fixture.RunAsync("approve", fixture.NewOut(), "--required", required);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());

        fixture.WriteSource(Quotient("short"));
        var changed = await fixture.RunAsync("check", fixture.NewOut("changed"), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, changed.ExitCode, changed.ToString());
        StringAssert.Contains(changed.Out, Codes.ContractMismatch + ": The contract of Whole");
        StringAssert.Contains(changed.Out, "or the way this version of Selvage reads them. It is equivalent: Lean proved");
        Assert.DoesNotContain("another value", changed.Out);
    }

    // issue 427
    [TestMethod]
    public Task RulesAboutTheBitsOfTwoVariablesAreProven() => ProvenAsync("Bits", """
        public static class M
        {
            [Verify] public static int Or(int a, int b) { Spec.Ensures((int r) => r == (a | b)); return a | b; }
            [Verify] public static int And(int a, int b) { Spec.Ensures((int r) => r == (a & b)); return b & a; }
            [Verify] public static int Xor(int a, int b) { Spec.Ensures((int r) => r == (a ^ b)); return a ^ b; }
            [Verify] public static bool Has(int a, int n) { Spec.Ensures((bool r) => r == ((a & n) == n)); return (a & n) == n; }
            [Verify] public static int Join(int a, int b) { Spec.Ensures((int r) => r == (a | b)); return (a ^ b) + (a & b); }
            [Verify] public static uint OrUInt(uint a, uint b) { Spec.Ensures((uint r) => r == (a | b)); return b | a; }
            [Verify] public static uint XorUInt(uint a, uint b) { Spec.Ensures((uint r) => r == (a ^ b)); return b ^ a; }
            [Verify] public static long OrLong(long a, long b) { Spec.Ensures((long r) => r == (a | b)); return b | a; }
            [Verify] public static ulong OrULong(ulong a, ulong b) { Spec.Ensures((ulong r) => r == (a | b)); return b | a; }
            [Verify] public static int Constant(int a) { Spec.Ensures((int r) => r == (a | 4)); return a | 4; }
            [Verify] public static Color Paint(Color c) { Spec.Ensures((Color r) => r == (c | Color.Green)); return c | Color.Green; }
            [Verify] public static Color Mix(Color c, Color d) { Spec.Ensures((Color r) => r == (c | d) && (r & c) == c && (r & d) == d); return c | d; }
            [Verify] public static Color Without(Color c, Color d) { Spec.Ensures((Color r) => r == (c & ~d)); return c & ~d; }
        }
        """);

    // issue 427
    [TestMethod]
    public async Task WrongCodeAboutTheBitsOfTwoVariablesIsRefuted()
    {
        var (run, results) = await VerifyAsync("WrongBits", """
            public static class M
            {
                [Verify] public static int Sum(int a, int b) { Spec.Ensures((int r) => r == (a | b)); return a + b; }
                [Verify] public static int Either(int a, int b) { Spec.Ensures((int r) => r == (a | b)); return a ^ b; }
                [Verify] public static bool Any(int a, int n) { Spec.Ensures((bool r) => r == ((a & n) == n)); return (a & n) != 0; }
            }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(3, results);
        foreach (var (rule, result) in results)
        {
            Assert.AreEqual(Codes.Refuted, result.Code, rule + run);
        }
    }

    [TestMethod]
    public async Task WhatNoFactCoversStaysOpen()
    {
        // The two bytes of a number change places: true, and nothing is claimed about it.
        var (run, results) = await VerifyAsync("Opened", "public static class M { [Verify] public static ushort Swap(ushort v) { Spec.Ensures((ushort r) => r / 256 == v % 256 && r % 256 == v / 256); return (ushort)((v << 8) | (v >> 8)); } }");
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results.Values.Single().Status);
    }
}
