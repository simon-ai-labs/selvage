namespace Selvage.E2E.Tests;

/// <summary>Where and Select over an array or a list with ToArray or ToList behind them, in a method with a rule (ADR-75), with the real prover.</summary>
[TestClass]
public sealed class QueryRuleTests // issue 569
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, string[] Source)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Queries", $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Queries;

            public sealed class Line { public int Units; public long Price; }
            public class Open { public int N; }
            public sealed class Order { public List<Line> Lines; public int[] Numbers; public IEnumerable<int> Kept; }

            public static class T
            {
            {{methods}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreNotEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), await File.ReadAllLinesAsync(fixture.SourcePath));
    }

    private static void AllAre(ResultStatus status, IEnumerable<RuleResult> results) => Assert.AreEqual("", string.Join("\n", results.Where(r => r.Status != status).Select(r => $"{r.Title}: {r.Status}, {r.Reason}")));

    [TestMethod]
    public async Task QueriesAreProvenForEveryLength()
    {
        var (run, results, _) = await VerifyAsync("""
            // Select keeps the length, and every entry is what the function makes.
            [Verify] public static int[] Doubled(int[] xs) { Spec.Requires(xs != null && xs.All(x => x >= 0 && x < 1000)); Spec.Ensures((int[] r) => r.Length == xs.Length && r.All(x => x >= 0 && x < 2000)); return xs.Select(x => x * 2).ToArray(); }
            [Verify] public static List<int> Same(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.Count == xs.Count && r != xs); return xs.Select(x => x).ToList(); }
            [Verify] public static List<long> Prices(List<Line> xs) { Spec.Requires(xs != null && xs.All(x => x != null && x.Price > 0)); Spec.Ensures((List<long> r) => r.Count == xs.Count && r.All(x => x > 0)); return xs.Select(x => x.Price).ToList(); }

            // Every entry of Where meets its condition, and there are as many as Count says.
            [Verify] public static List<int> Positive(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.All(x => x > 0) && r.Count == xs.Count(x => x > 0)); return xs.Where(x => x > 0).ToList(); }
            [Verify] public static int[] AtLeast(int[] xs, int least) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r != null && r.Length <= xs.Length && r.All(x => x >= least)); return xs.Where(x => x >= least).ToArray(); }
            [Verify] public static List<Line> There(IReadOnlyList<Line> xs) { Spec.Requires(xs != null); Spec.Ensures((List<Line> r) => r.All(x => x != null && x.Units > 2)); return xs.Where(x => x != null && x.Units > 2).ToList(); }

            // What the precondition says about the other parameters holds at every position.
            [Verify] public static int[] Bound(int[] xs, int k) { Spec.Requires(xs != null && k > 0); Spec.Ensures((int[] r) => r.All(x => x > 0)); return xs.Where(x => x > k).ToArray(); }
            [Verify] public static int[] Divided(int[] xs, int k) { Spec.Requires(xs != null && k > 1); Spec.Ensures((int[] r) => r.Length == xs.Length); return xs.Select(x => x / k).ToArray(); }

            // Chains, in a local variable, and the same query read twice.
            [Verify] public static int[] Chain(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.All(x => x > 1 && x <= 11)); return xs.Where(x => x > 0).Where(x => x < 11).Select(x => x + 1).ToArray(); }
            [Verify] public static List<int> After(int[] xs) { Spec.Requires(xs != null && xs.All(x => x < 100)); Spec.Ensures((List<int> r) => r.All(x => x > 5 && x < 101)); return xs.Select(x => x + 1).Where(x => x > 5).ToList(); }
            [Verify] public static int Twice(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == 0); var q = xs.Where(x => x > 0); return q.ToList().Count - q.ToArray().Length; }
            [Verify] public static int[] Chosen(int[] xs, bool all) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.All(x => all || x > 0)); IEnumerable<int> q = xs; if (!all) q = q.Where(x => x > 0); return q.ToArray(); }

            // Without a query: a new list or array with the same length.
            [Verify] public static List<int> Copy(int[] xs) { Spec.Requires(xs != null && xs.All(x => x > 0)); Spec.Ensures((List<int> r) => r.Count == xs.Length && r.All(x => x > 0)); return xs.ToList(); }
            [Verify] public static int[] Held(Order o) { Spec.Requires(o != null && o.Numbers != null); Spec.Ensures((int[] r) => r.Length == o.Numbers.Length); return o.Numbers.ToArray(); }

            // What the caller passes as IEnumerable, and entries of a class that is not sealed (ADR-77).
            [Verify] public static int[] Passed(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.All(x => x > 0) && r.Length == xs.Count(x => x > 0)); return xs.Where(x => x > 0).ToArray(); }
            [Verify] public static int[] Spread(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.Length == xs.Count()); return [.. xs]; }
            [Verify] public static int[] Opened(List<Open> xs) { Spec.Requires(xs != null && xs.All(x => x != null)); Spec.Ensures((int[] r) => r.Length == xs.Count); return xs.Select(x => x.N).ToArray(); }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(17, results);
        AllAre(ResultStatus.Proven, results.Values);
    }

    [TestMethod]
    public async Task WrongQueriesAreRefutedAtTheirLine()
    {
        var (run, results, source) = await VerifyAsync("""
            [Verify] public static int[] Shorter(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.Length == xs.Length); return xs.Where(x => x > 0).ToArray(); }
            [Verify] public static List<int> Zero(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.All(x => x > 0)); return xs.Where(x => x >= 0).ToList(); }
            [Verify] public static List<int> Number(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.Count == xs.Count(x => x > 0)); return xs.Where(x => x > 1).ToList(); }
            [Verify] public static int[] Wraps(int[] xs) { Spec.Requires(xs != null && xs.All(x => x > 0)); Spec.Ensures((int[] r) => r.All(x => x > 0)); return xs.Select(x => x * 2).ToArray(); }
            [Verify] public static int[] Order(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.All(x => x > 0)); return xs.Where(x => x > 0).Select(x => x - 1).ToArray(); }

            [Verify] public static int[] NoSource(int[] xs) { Spec.Ensures((int[] r) => r != null); return xs.Where(x => x > 0).ToArray(); }
            [Verify] public static List<int> NoEntry(List<Line> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.Count == xs.Count); return xs.Select(x => x.Units).ToList(); }
            [Verify] public static int[] Checked(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.Length == xs.Length); return xs.Select(x => checked(x * 2)).ToArray(); }
            [Verify] public static int[] Given(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.All(x => x > 0)); return xs.Where(x => x >= 0).ToArray(); }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(9, results);
        AllAre(ResultStatus.Refuted, results.Values);
        foreach (var name in new[] { "Shorter", "Zero", "Number", "Wraps", "Order", "Given" })
        {
            Assert.AreEqual(Array.FindIndex(source, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1, results[name].Counterexample!.Violated!.Line, name);
            Assert.Contains("xs", string.Join(", ", results[name].Counterexample!.Args), name);
        }

        foreach (var (name, exception) in new[] { ("NoSource", "ArgumentNullException"), ("NoEntry", "NullReferenceException"), ("Checked", "OverflowException") })
        {
            Assert.Contains(exception, results[name].Counterexample!.Actual, name);
        }
    }

    [TestMethod]
    public async Task WhatIsNotCoveredStaysOpenOrIsRefused()
    {
        var (run, results, _) = await VerifyAsync("""
            // Right, and no proof is found: the entries one by one, an array of the method itself, a function that changes something, an entry there has to be, a condition that only some of the results meet.
            [Verify] public static int[] Exact(int[] xs) { Spec.Requires(xs != null && xs.Length == 1); Spec.Ensures((int[] r) => r[0] == xs[0]); return xs.Select(x => x).ToArray(); }
            [Verify] public static int[] Made(int a) { Spec.Ensures((int[] r) => r.Length == 2); return new[] { a, 5 }.Select(x => x).ToArray(); }
            [Verify] public static int[] Counting(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => r.Length == xs.Length); var n = 0; return xs.Select(x => { n++; return x; }).ToArray(); }

            [Verify] public static int[] Some(int[] xs) { Spec.Requires(xs != null && xs.Any(x => x > 0)); Spec.Ensures((int[] r) => r.Any(x => x > 0)); return xs.Where(x => x > 0).ToArray(); }
            [Verify] public static int[] Either(int[] xs, bool all) { Spec.Requires(xs != null); Spec.Ensures((int[] r) => all || r.All(x => x > 0)); return all ? xs.ToArray() : xs.Where(x => x > 0).ToArray(); }

            // A query may not leave the method, and nobody else reads it.
            [Verify] public static int Stored(Order o, int[] xs) { Spec.Requires(o != null && xs != null); Spec.Ensures((int r) => r == 0); var h = new Order(); h.Kept = xs.Where(x => x > 0); return 0; }
            [Verify] public static int Passed(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == 0); return Nothing(xs.Where(x => x > 0)); }
            static int Nothing(IEnumerable<int> q) => 0;
            [Verify] public static int Captured(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0); var q = xs.Where(x => x > 0); Func<int> f = () => q.ToList().Count; return f(); }
            [Verify] public static bool Compared(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => !r); return xs.Where(x => x > 0) == (object)xs; }
            [Verify] public static bool Asked(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x > 0)); return xs.Where(x => x > 0).Any(); }
            """);

        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        string[] open = ["Exact", "Made", "Counting", "Some", "Either"];
        AllAre(ResultStatus.Unknown, results.Where(r => open.Contains(r.Key)).Select(r => r.Value));
        string[] refused = ["Stored", "Passed", "Captured", "Compared", "Asked"];
        AllAre(ResultStatus.Unsupported, results.Where(r => refused.Contains(r.Key)).Select(r => r.Value));
        Assert.HasCount(10, results);
        foreach (var name in refused)
        {
            Assert.Contains("uses a query of Where or Select", results[name].Reason, name);
        }
    }

    /// <summary>A rule about a sequence that nobody has read is refused where it is written, and a helper cannot hand out a query either.</summary>
    [TestMethod]
    public async Task AQueryIsNoResult()
    {
        var (run, results, _) = await VerifyAsync("""
            static IEnumerable<int> Positive(int[] xs) => xs.Where(x => x > 0);
            [Verify] public static int Helped(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0); return Positive(xs).ToArray().Length; }
            """);
        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unsupported, results["Helped"].Status);
        Assert.Contains("The method Queries.T::Positive uses a query of Where or Select", results["Helped"].Reason);

        var fixture = Fixture.Create("Handed", """
            using System.Collections.Generic; using System.Linq; using Selvage;
            public static class T { [Verify] public static IEnumerable<int> Out(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((IEnumerable<int> r) => r != null); return xs.Where(x => x > 0); } }
            """);
        var refused = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreNotEqual(0, refused.ExitCode, refused.ToString());
        Assert.Contains("SEL1009", refused.ToString());
    }
}
