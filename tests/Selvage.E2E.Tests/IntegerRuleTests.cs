using Selvage.Evidence;

namespace Selvage.E2E.Tests;

/// <summary>Integers of every width and sign, bits, products of two variables and division, with the real prover (issues 25 and 45).</summary>
[TestClass]
public sealed class IntegerRuleTests
{
    private static string Class(string members) => "using Selvage;\nnamespace Numbers;\n[System.Flags] public enum Color : byte { Red = 1, Green = 2, Blue = 4 }\n" + members;

    private static async Task<(CliResult Run, Dictionary<string, RuleResult> Results)> VerifyAsync(string name, string members)
    {
        var fixture = Fixture.Create(name, Class(members));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        var result = E2E.ReadResult(outDir);
        return (run, result.Results.ToDictionary(r => new string(r.Rule.TakeWhile(c => !char.IsDigit(c)).ToArray()), StringComparer.Ordinal));
    }

    private static async Task ProvenAsync(string name, string members)
    {
        var (run, results) = await VerifyAsync(name, members);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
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
        Assert.IsTrue(uint.Parse(results["HALF"].Counterexample!.Args[0]) >= 4294967294u);
        Assert.IsTrue(byte.Parse(results["CUT"].Counterexample!.Args[0]) >= 128);
        Assert.AreEqual("0", results["SHARE"].Counterexample!.Args[1]);
        StringAssert.Contains(results["SHARE"].Counterexample!.Actual, "System.DivideByZeroException");
        Assert.IsTrue(int.Parse(results["SIGNED"].Counterexample!.Args[0]) < 0);
        Assert.AreEqual("18446744073709551615", results["TOP"].Counterexample!.Args[0]);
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
