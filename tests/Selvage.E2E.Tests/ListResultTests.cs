namespace Selvage.E2E.Tests;

/// <summary>A list as the result of a method with a rule (ADR-76), with the real prover.</summary>
[TestClass]
public sealed class ListResultTests // issue 570
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, string[] Source)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Lists", $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Lists;

            public enum Way { Road, Rail }
            public sealed class Line { public int Units; public string Name; }
            public sealed class Basket
            {
                public List<int> Numbers; public IReadOnlyList<Line> Lines;
                [Verify] public List<int> Given() { Spec.Ensures((List<int> r) => r == Numbers && (r == null || r.Count == Spec.Old(Numbers.Count))); return Numbers; }
            }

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
    public async Task ReturnedListsAreProven()
    {
        var (run, results, _) = await VerifyAsync("""
            // The list of the caller comes back: the same object, read after the call.
            [Verify] public static List<int> Same(List<int> xs) { Spec.Requires(xs != null && xs.Count > 0); Spec.Ensures((List<int> r) => r == xs && r.Count == Spec.Old(xs.Count) && r[0] == Spec.Old(xs[0])); return xs; }
            [Verify] public static IReadOnlyList<Line> Read(Basket b) { Spec.Requires(b != null && b.Lines != null); Spec.Ensures((IReadOnlyList<Line> r) => r != null && r.Count == b.Lines.Count); return b.Lines; }
            [Verify] public static List<string> Chosen(List<string> a, List<string> b, bool first) { Spec.Ensures((List<string> r) => first ? r == a : r == b); return first ? a : b; }

            // Null, and no entries.
            [Verify] public static List<int> Nothing(int a) { Spec.Ensures((List<int> r) => r == null); return null; }
            [Verify] public static IReadOnlyList<int> Empty(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Count == 0 && r.All(x => x > 0) && !r.Any(x => x > 0)); return Array.Empty<int>(); }

            // An array behind an interface is read with Count and the index, as a list is.
            [Verify] public static IReadOnlyList<int> Pair(int a, int b) { Spec.Ensures((IReadOnlyList<int> r) => r.Count == 2 && r[0] == a && r[1] == b); return new[] { a, b }; }
            [Verify] public static IReadOnlyCollection<long> Three(long a) { Spec.Ensures((IReadOnlyCollection<long> r) => r.Count == 3); return new[] { a, a, a }; }
            [Verify] public static IReadOnlyList<Line> Lines(Line a) { Spec.Ensures((IReadOnlyList<Line> r) => r[0] == a && r[1] == null && r[2].Units == 5); return new[] { a, null, new Line { Units = 5 } }; }
            [Verify] public static IReadOnlyList<string> Names(string a) { Spec.Ensures((IReadOnlyList<string> r) => r[0] == a && r[1] == "b"); return new[] { a, "b" }; }
            [Verify] public static IReadOnlyList<Way> Ways(Way a) { Spec.Ensures((IReadOnlyList<Way> r) => r[0] == a && r[1] == Way.Rail); return new[] { a, Way.Rail }; }

            [Verify] public static IReadOnlyList<Line> Bare(Basket b) { Spec.Requires(b != null && b.Lines != null && b.Lines.Count == 0); Spec.Ensures((IReadOnlyList<Line> r) => r.All(x => x != null)); return b.Lines; }
            [Verify] public static IReadOnlyList<int> Asked(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Any() && r.Count() == 2); return new[] { a, a }; }

            // The number of entries of a parameter, beside a condition for the result, which is followed about the same parameter.
            [Verify] public static List<int> Beside(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null ? xs.Count(x => x > 0) < xs.Count : r.All(x => x > 0)); return xs.All(x => x > 0) ? xs : null; }

            // Tuples as entries (ADR-78).
            [Verify] public static List<(int N, bool B)> Tuples(List<(int N, bool B)> xs) { Spec.Requires(xs != null && xs.Count > 0); Spec.Ensures((List<(int N, bool B)> r) => r == xs && r[0].N == xs[0].N); return xs; }
            [Verify] public static IReadOnlyList<(int N, bool B)> TuplesKept(IReadOnlyList<(int N, bool B)> xs) { Spec.Requires(xs != null && xs.All(x => x.N > 1)); Spec.Ensures((IReadOnlyList<(int N, bool B)> r) => r.All(x => x.N > 0)); return xs; }

            // A condition for the entries of a new array.
            [Verify] public static IReadOnlyList<int> Above(int a) { Spec.Requires(a > 0); Spec.Ensures((IReadOnlyList<int> r) => r.Count == 2 && r.All(x => x > 0)); return new[] { a, 7 }; }
            [Verify] public static int[] AnyOf(int a) { Spec.Ensures((int[] r) => r.Any(x => x == a) && r.All(x => x == a || x == 1)); return new[] { 1, a }; }
            [Verify] public static IReadOnlyList<Line> There(int a) { Spec.Ensures((IReadOnlyList<Line> r) => r.All(x => x != null && x.Units == a)); return new[] { new Line { Units = a }, new Line { Units = a } }; }

            // A condition for the entries of a list that was passed, decided by a call, by the precondition and by a loop.
            [Verify] public static List<int> Checked(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); return xs.All(x => x > 0) ? xs : null; }
            [Verify] public static IReadOnlyList<Line> Kept(IReadOnlyList<Line> xs, int k) { Spec.Requires(xs != null && xs.All(x => x != null && x.Units > k) && k > 0); Spec.Ensures((IReadOnlyList<Line> r) => r.All(x => x != null && x.Units > 0)); return xs; }
            [Verify] public static List<int> Either(List<int> xs, List<int> ys) { Spec.Requires(xs != null && ys != null && ys.All(x => x > 0)); Spec.Ensures((List<int> r) => r.All(x => x > 0)); return xs.All(x => x > 0) ? xs : ys; }
            [Verify] public static List<int> Looped(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); for (var i = 0; i < xs.Count; i++) { if (xs[i] <= 0) return null; } return xs; }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(23, results);
        AllAre(ResultStatus.Proven, results.Values);
    }

    [TestMethod]
    public async Task WrongListsAreRefutedWithWhatTheDllReturns()
    {
        var (run, results, source) = await VerifyAsync("""
            [Verify] public static IReadOnlyList<int> Swapped(int a, int b) { Spec.Ensures((IReadOnlyList<int> r) => r.Count == 2 && r[0] == a); return new[] { b, a }; }
            [Verify] public static List<int> SameWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.All(x => x > 0)); return xs; }
            [Verify] public static List<int> CheckedWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); return xs.All(x => x >= 0) ? xs : null; }
            [Verify] public static List<int> LoopedWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); for (var i = 0; i < xs.Count; i++) { if (xs[i] < 0) return null; } return xs; }
            [Verify] public static IReadOnlyList<int> Empty(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Any(x => x > 0)); return Array.Empty<int>(); }
            [Verify] public static List<int> Nothing(int a) { Spec.Ensures((List<int> r) => r.Count == 0); return null; }
            [Verify] public static List<int> NothingAll(int a) { Spec.Ensures((List<int> r) => !r.All(x => x > 0)); return null; }
            [Verify] public static IReadOnlyList<Line> Lines(Line a) { Spec.Ensures((IReadOnlyList<Line> r) => r.All(x => x != null && x.Units == 5)); return new[] { new Line { Units = 5 }, a }; }
            [Verify] public static IReadOnlyList<Way> Ways(Way a) { Spec.Ensures((IReadOnlyList<Way> r) => r[1] == Way.Road); return new[] { a, Way.Rail }; }
            [Verify] public static IReadOnlyList<string> Names(string a) { Spec.Ensures((IReadOnlyList<string> r) => r[0] != null); return new[] { a, "b" }; }
            [Verify] public static IReadOnlyList<int> Long(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Count < 12); return new int[12]; }
            [Verify] public static List<int> Other(List<int> xs, List<int> ys) { Spec.Ensures((List<int> r) => r == xs); return ys; }
            [Verify] public static List<(int N, bool B)> Tuples(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((List<(int N, bool B)> r) => r.All(x => x.N > 0)); return xs; }
            [Verify] public static IReadOnlyList<int> Number(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Count(x => x == 1) == 2); return new[] { 1, a }; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        results = results.Where(r => r.Key != "Given").ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
        Assert.HasCount(14, results);
        AllAre(ResultStatus.Refuted, results.Values);
        foreach (var (name, result) in results)
        {
            Assert.AreEqual(Array.FindIndex(source, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1, result.Counterexample!.Violated!.Line, name);
        }

        foreach (var (name, returned) in new[]
        {
            ("Swapped", "[1, 0]"), ("SameWrong", "[0, 0, 0]"), ("CheckedWrong", "[0, 0, 0]"), ("LoopedWrong", "[0, 0, 0]"), ("Empty", "[]"), ("Nothing", "null"), ("NothingAll", "null"),
            ("Lines", "[Line { Units = 5 }, Line { Units = 0 }]"), ("Ways", "[Road (0), Rail (1)]"), ("Number", "[1, 0]"), ("Tuples", "[(0, false), (0, false), (0, false)]"), ("Names", "[null, \"b\"]"), ("Long", "[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, ...] with 12 entries"),
        })
        {
            Assert.AreEqual(returned, results[name].Counterexample!.Actual, name);
        }

        StringAssert.Contains(run.All, "Method Swapped is refuted. Input (a = 0, b = 1): the DLL returns [1, 0].");
    }

    /// <summary>What no proof is found for: a list the rule knows nothing about, a list beside changed objects, and the number of entries that meet a condition (ADR-74) of a list that is the result, and a loop over something else than a parameter. A class of its own behind the interface is no list.</summary>
    [TestMethod]
    public async Task WhatIsNotShownStaysOpen()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static IReadOnlyList<Line> Held(Basket b) { Spec.Requires(b != null && b.Lines != null && b.Lines.Count == 1 && b.Lines[0] != null); Spec.Ensures((IReadOnlyList<Line> r) => r.All(x => x != null)); return b.Lines; }
            [Verify] public static IReadOnlyList<int> Counted(Basket b) { Spec.Requires(b != null); Spec.Ensures((IReadOnlyList<int> r) => r.All(x => x == 1)); b.Numbers = null; return new[] { 1 }; }
            [Verify] public static IReadOnlyList<int> Number(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Count(x => x == a) == 2); return new[] { a, a }; }
            [Verify] public static IReadOnlyList<int> Alone(List<int> xs, int a) { Spec.Requires(xs != null && a > 0); Spec.Ensures((IReadOnlyList<int> r) => r.All(x => x > 0)); foreach (var x in new[] { a }) { if (x < 0) return null; } return new[] { a }; }
            [Verify] public static List<(int N, bool B)> Tuples(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((List<(int N, bool B)> r) => r == null || r.All(x => x.N > 0)); for (var i = 0; i < xs.Count; i++) { if (xs[i].N <= 0) return null; } return xs; }
            [Verify] public static IReadOnlyCollection<int> Set(HashSet<int> a) { Spec.Requires(a != null); Spec.Ensures((IReadOnlyCollection<int> r) => r.Count >= 0); return a; }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        AllAre(ResultStatus.Unknown, results.Where(r => r.Key != "Given").Select(r => r.Value));
    }
}
