namespace Selvage.E2E.Tests;

/// <summary>Rules about <c>decimal</c> with the real prover (ADR-48): proven, refuted with an input the DLL confirms, and never proven with an exact sum where .NET rounds. Issue 350.</summary>
[TestClass]
public sealed class DecimalRuleTests
{
    private static string Bills(string may) => $$"""
        using Selvage;
        namespace Bills;
        public sealed class Bill
        {
            private decimal _paid;

            [Verify]
            public static bool MayPay(decimal total, decimal paid, decimal amount)
            {
                Spec.Requires(total >= 0m && total <= 9_999.99m && paid >= 0m && paid <= total && amount <= 9_999.99m);
                Spec.Ensures((bool may) => may == (amount > 0m && paid + amount <= total));
                return {{may}};
            }

            [Verify]
            public bool Pay(decimal amount)
            {
                Spec.Requires(_paid >= 0m && _paid <= 1_000m);
                Spec.Ensures((bool taken) => _paid == (taken ? Spec.Old(_paid) + amount : Spec.Old(_paid)));
                if (amount <= 0m || amount > 1_000m) { return false; }
                _paid += amount;
                return true;
            }

            [Verify]
            public static decimal Cents(long amount)
            {
                Spec.Ensures((decimal r) => r == amount - 0.01m);
                return amount - 0.010m;
            }

            // A sum keeps the order and the limits of the exact one, although it is rounded.
            [Verify]
            public static decimal Added(decimal paid, decimal amount)
            {
                Spec.Requires(paid <= 1_000m && amount >= 0m && amount <= 500m);
                Spec.Ensures((decimal r) => r >= paid && r <= 1_500m);
                return paid + amount;
            }

            // Every decimal can be reduced to zero, also the largest one.
            [Verify]
            public static decimal Reduced(decimal price, decimal discount)
            {
                Spec.Requires(discount >= 0m);
                Spec.Ensures((decimal r) => price < 0m || (r >= 0m && r <= price));
                return discount > price ? 0m : price - discount;
            }

            [Verify]
            public static bool SameOrder(decimal a, decimal b)
            {
                Spec.Requires(a >= -1_000m && a <= b && b <= 1_000m);
                Spec.Ensures((bool r) => r);
                return a - 0.005m <= b - 0.005m;
            }

            [Verify]
            public static decimal Largest(bool low)
            {
                Spec.Ensures((decimal r) => r == (low ? decimal.MinValue : decimal.MaxValue));
                var r = decimal.MaxValue;
                return low ? -r : r;
            }
        }
        """;

    // issue 350
    [TestMethod]
    public async Task LimitOnAPaymentIsProven()
    {
        var fixture = Fixture.Create("Bills", Bills("amount > 0m && paid + amount <= total"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--second-kernel");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        Assert.HasCount(7, results);
        Assert.IsTrue(results.All(r => r.Axioms!.All(a => a is "propext" or "Quot.sound" or "Classical.choice")), run.ToString());
    }

    // issue 350
    [TestMethod]
    public async Task BrokenLimitIsRefutedWithAnInputOfTheDll()
    {
        var fixture = Fixture.Create("Bills", Bills("amount > 0m && paid + amount < total"));
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, fixture.SourcePath + "(12,9): error SEL2001");
        StringAssert.Contains(run.Out, "the DLL returns false, expected true");
        StringAssert.Contains(run.Out, "m, paid = 0m, amount = ");
        Assert.AreEqual(1, run.Out.Split("error SEL").Length - 1, run.ToString());
    }

    /// <summary>What holds for exact sums only is not proven: .NET rounds, and the search has the numbers for it.</summary>
    // issue 350
    [TestMethod]
    [DataRow("a + b - b == a", "true", DisplayName = "a small amount is lost")]
    [DataRow("a + b == b + a", "true", DisplayName = "an overflow")]
    [DataRow("a <= 0m || a > 1000m || b < 0m || b > 1000m || a + b > b", "true", DisplayName = "a tiny amount that rounding takes away")]
    public async Task RuleThatForgetsRoundingOrOverflowIsNotProven(string claim, string returns)
    {
        var fixture = Fixture.Create("Sums", $$"""
            using Selvage;
            namespace Sums;
            public static class Sum
            {
                [Verify]
                public static bool M(decimal a, decimal b)
                {
                    Spec.Ensures((bool r) => r == ({{claim}}));
                    return {{returns}};
                }
            }
            """);
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "error SEL2001");
    }
}
