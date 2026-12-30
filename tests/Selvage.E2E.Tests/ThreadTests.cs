namespace Selvage.E2E.Tests;

/// <summary>For each proven rule whether it holds although other threads write (ADR-47), with the theorem checked by Lean. Issue 352.</summary>
[TestClass]
public sealed class ThreadTests
{
    private const string Source = """
        using System;
        using Selvage;
        namespace Shared;
        public sealed class Account
        {
            public long Balance;
            public long Limit;
            private long Free() => Limit;

            [Verify]
            public bool MayWithdraw(long amount)
            {
                Spec.Requires(amount >= 0L && Limit >= 0L && Limit <= 1000L && Balance >= 0L && Balance <= 1000L);
                Spec.Ensures((bool r) => r == (amount <= Balance + Limit));
                return amount <= Balance + Free();
            }

            [Verify]
            public long Payout()
            {
                Spec.Ensures((long r) => r >= 0L);
                if (Balance < 0L)
                {
                    return 0L;
                }

                return Balance;
            }

            [Verify]
            public long PayoutOnce()
            {
                Spec.Throws<InvalidOperationException>(Limit < 0L);
                Spec.Ensures((long r) => r >= 0L);
                if (Limit < 0L)
                {
                    throw new InvalidOperationException("limit");
                }

                var balance = Balance;
                return balance < 0L ? 0L : balance;
            }

            [Verify]
            public long Deposit(long amount)
            {
                Spec.Requires(amount >= 0L && amount <= 1000L && Balance >= 0L && Balance <= 1000L);
                Spec.Ensures((long r) => r >= amount);
                Balance = Balance + amount;
                return Balance;
            }

            [Verify]
            public static long Larger(long a, long b)
            {
                Spec.Ensures((long r) => r >= a && r >= b);
                return a > b ? a : b;
            }

            [Verify]
            public static int Count(int n)
            {
                Spec.Requires(n >= 0 && n <= 5);
                Spec.Ensures((int r) => r == n);
                var s = 0;
                for (var i = 0; i < n; i++)
                {
                    s++;
                }

                return s;
            }
        }
        """;

    // issue 352
    [TestMethod]
    public async Task EachRuleSaysWhetherItNeedsThatNoOtherThreadWrites()
    {
        var fixture = Fixture.Create("Shared", Source);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--second-kernel");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        var verdicts = results.ToDictionary(r => r.Subject!.Signature.Split("::")[1].Split('(')[0], r => r.NeedsA14, StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(new[] { "MayWithdraw", "PayoutOnce", "Larger", "Count" }, verdicts.Where(v => v.Value == false).Select(v => v.Key).ToArray(), run.ToString());
        CollectionAssert.AreEquivalent(new[] { "Payout", "Deposit" }, verdicts.Where(v => v.Value == true).Select(v => v.Key).ToArray());
        Assert.IsTrue(results.All(r => r.Axioms!.All(a => a is "propext" or "Quot.sound" or "Classical.choice")), "The theorem about other threads rests on nothing else.");

        // Only the second read of the method that would hold without it is named, at its line.
        StringAssert.Contains(run.Out, fixture.SourcePath + "(27,9): message SEL5003: The method may read Balance here a second time.");
        Assert.AreEqual(1, run.Out.Split("message SEL5003").Length - 1, run.ToString());
        var report = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), "report.md"));
        Assert.AreEqual(4, report.Split("assumption A14 is not needed").Length - 1, report);
        Assert.AreEqual(2, report.Split("(assumption A14)").Length - 1, report);

        // The decision over the evidence says the same, and so does a proof that is kept.
        var check = await fixture.RunAsync("check", outDir);
        StringAssert.Contains(check.Out, "Hint SEL5003");
        CollectionAssert.AreEqual(results.Select(r => r.NeedsA14).ToList(), E2E.ReadResult(outDir).Results.Select(r => r.NeedsA14).ToList());
        var silentDir = fixture.NewOut("silent");
        var silent = await fixture.RunAsync("verify", silentDir, "--format", "msbuild", "--no-hints");
        Assert.AreEqual(0, silent.ExitCode, silent.ToString());
        Assert.DoesNotContain("SEL5003", silent.Out);
        CollectionAssert.AreEqual(results.Select(r => r.NeedsA14).ToList(), E2E.ReadResult(silentDir).Results.Select(r => r.NeedsA14).ToList());
    }

    // issue 352
    [TestMethod]
    public async Task AVerdictThatTheProofFileDoesNotStateIsRefused()
    {
        var fixture = Fixture.Create("Shared", Source);
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var evidence = Directory.GetFiles(outDir, "evidence.json", SearchOption.AllDirectories).Single(f => Path.GetDirectoryName(f)!.Contains("PAYOUT", StringComparison.Ordinal) && !f.Contains("PAYOUTON", StringComparison.Ordinal));
        var claimed = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(evidence))!;
        claimed["verifier"]!["independent"] = true;
        File.WriteAllText(evidence, claimed.ToJsonString());
        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(4, check.ExitCode, check.ToString());
        Assert.AreEqual(1, E2E.ReadResult(outDir).Results.Count(r => r.Code == Codes.EvidenceTampered), check.ToString());
    }
}
