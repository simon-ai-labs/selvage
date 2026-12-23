using Selvage.Evidence;

namespace Selvage.E2E.Tests;

[TestClass]
public sealed class ComparisonTests
{
    private const string Header = """
        using System.Collections.Generic;
        using System.Linq;
        using Selvage;
        public sealed class Item
        {
            public int Key;
            public int Price;
            public override bool Equals(object? other) => other is Item item && Key == item.Key;
            public override int GetHashCode() => Key;
        }
        public static class Checks
        {
            static bool Same(Item? a, Item? b) => a is null ? b is null : b is not null && a.Key == b.Key && a.Price == b.Price;
            static bool KeyOnly(Item? a, Item? b) => a is null ? b is null : b is not null && a.Key == b.Key;

        """;

    [TestMethod]
    public async Task ArraysUseTheSuppliedComparerAndBindStorageAndRuntimeToReuse()
    {
        const string source = Header + """
                [Verify]
                public static bool Ordered(Item?[] a, Item?[] b)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool same) => same == Spec.SameValues(a, b));
                    return Enumerable.SequenceEqual(a, b, EqualityComparer<Item?>.Create(Same));
                }
            }
            """;
        var fixture = Fixture.Create("Compared", source);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(output).Results.Single();
        var job = Path.Combine(E2E.ProfileDirectory(output), rule.Rule);
        var hull = File.ReadAllText(Path.Combine(job, "hull.lean"));
        StringAssert.Contains(hull, "System.Linq, Version=");
        var stale = hull.Replace(" SHA-256 ", " stale ", StringComparison.Ordinal);
        var evidence = E2E.ReadJson(Path.Combine(job, "evidence.json"));
        evidence["hullSha256"] = Hashing.Sha256Hex(stale);
        File.WriteAllText(Path.Combine(job, "hull.lean"), stale);
        File.WriteAllText(Path.Combine(job, "evidence.json"), evidence.ToJsonString());
        var check = await fixture.RunAsync("check", output);
        Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, check.ToString());
        Assert.AreEqual(Codes.StatementMismatch, E2E.ReadResult(output).Results.Single().Code);

        var again = await fixture.RunAsync("verify", output, "--reuse");
        Assert.AreEqual(0, again.ExitCode, again.ToString());
        Assert.IsTrue(E2E.ReadResult(output).Results.Single().FreshProof);
        fixture.WriteSource(source.Replace("public int Price;", "public int Price; private int tax;", StringComparison.Ordinal));
        var after = await fixture.RunAsync("verify", output, "--reuse");
        Assert.AreEqual(ExitCodes.Refuted, after.ExitCode, after.ToString());
        var changed = E2E.ReadResult(output).Results.Single();
        Assert.AreNotEqual(rule.ContractSha256, changed.ContractSha256);
        Assert.AreEqual(ResultStatus.Refuted, changed.Status);
    }

    [TestMethod]
    public async Task WrongBoundsSourcesAndKeysHaveConcreteCounterexamples()
    {
        static string Method(string name, string body, bool any = false) => $$"""
                [Verify]
                public static bool {{name}}(List<Item?> a, List<Item?> b)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool same) => same == Spec.{{(any ? "SameValuesInAnyOrder" : "SameValues")}}(a, b));
                    {{body}}
                }

            """;
        var source = Header
            + Method("Last", "if (a.Count != b.Count) return false; for (int i = 0; i < a.Count - 1; i++) if (!Same(a[i], b[i])) return false; return true;")
            + Method("Length", "if (a.Count > b.Count) return false; for (int i = 0; i < a.Count; i++) if (!Same(a[i], b[i])) return false; return true;")
            + Method("Self", "if (a.Count != b.Count) return false; for (int i = 0; i < a.Count; i++) if (!Same(a[i], a[i])) return false; return true;")
            + Method("SameSource", "return a.SequenceEqual(a, EqualityComparer<Item?>.Create(Same));")
            + Method("Key", "return a.SequenceEqual(b, EqualityComparer<Item?>.Create(KeyOnly));")
            + Method("MissingPrice", "if (a.Count != b.Count) return false; for (int i = 0; i < a.Count; i++) if (Count(a, a[i]) != Count(b, a[i])) return false; return true;", true)
            + Method("Dropped", "return a.Count == 0;", true)
            + "static int Count(List<Item?> a, Item? x) { int n = 0; for (int i = 0; i < a.Count; i++) if (KeyOnly(a[i], x)) n++; return n; } }";
        var fixture = Fixture.Create("Wrong", source);
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(7, results);
        foreach (var result in results)
        {
            Assert.AreEqual(ResultStatus.Refuted, result.Status, run.ToString());
            Assert.IsNotNull(result.Counterexample);
        }
    }
}
