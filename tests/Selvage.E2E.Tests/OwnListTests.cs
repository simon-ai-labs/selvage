namespace Selvage.E2E.Tests;

/// <summary>Lists a method makes itself and fills with Add, without a loop (issue 573, ADR-81), with the real prover.</summary>
[TestClass]
public sealed class OwnListTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, string[] Lines)> VerifyAsync(string methods)
    {
        var source = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Lists;

            public enum Way { Road, Rail }
            public sealed class Item { public int Value; }
            public sealed class Box { public List<int> Row; public List<Item> Items; }

            public static class T
            {
            {{methods}}
            }
            """;
        var fixture = Fixture.Create("Lists", source);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), source.ReplaceLineEndings("\n").Split('\n'));
    }

    [TestMethod] // issue 573
    public async Task NumbersReadFromAnOwnListAreProven()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int FirstAndCount(int a, int b) { Spec.Requires(a < 1000); Spec.Ensures((int r) => r == a + 2); var list = new List<int>(); list.Add(a); list.Add(b); return list[0] + list.Count; }
            [Verify] public static int Larger(int a, int b) { Spec.Ensures((int r) => r >= a && r >= b && (r == a || r == b)); var list = new List<int> { a, b }; if (list[0] < list[1]) list[0] = list[1]; return list[0]; }
            [Verify] public static int Aliased(int a, int b) { Spec.Ensures((int r) => r == b); var list = new List<int>(); var other = list; list.Add(a); other.Add(b); other[0] = b; return list[0]; }
            [Verify] public static int Sometimes(bool add, int a) { Spec.Ensures((int r) => r == (add ? 2 : 1)); var list = new List<int> { a }; if (add) list.Add(a); return list.Count; }
            [Verify] public static int Grown(int a) { Spec.Ensures((int r) => r == a); var list = new List<int>(2) { 0, 1, 2, 3, 4, 5 }; list.Add(a); return list[6]; }
            [Verify] public static int Sized(int n) { Spec.Throws<ArgumentOutOfRangeException>(n < 0); Spec.Requires(n < 100); Spec.Ensures((int r) => r == 0); var list = new List<int>(n); return list.Count; }
            [Verify] public static int At(int i) { Spec.Requires(i < 0 || i > 1); Spec.Throws<ArgumentOutOfRangeException>(true); var list = new List<int> { 5, 6 }; return list[i]; }
            [Verify] public static int Put(int i, int v) { Spec.Requires(i != 0); Spec.Throws<ArgumentOutOfRangeException>(true); var list = new List<int> { 5 }; list[i] = v; return list[0]; }
            [Verify] public static int Missing(bool none, int a) { Spec.Throws<NullReferenceException>(none); Spec.Ensures((int r) => r == 1); var list = none ? null : new List<int>(); list!.Add(a); return list.Count; }
            [Verify] public static long Longs(long a) { Spec.Requires(a < 5); Spec.Ensures((long r) => r == a + 1); var list = new List<long> { 1, a }; return list[0] + list[1]; }
            [Verify] public static Way Ways(Way a) { Spec.Ensures((Way r) => r == a); var list = new List<Way> { Way.Rail }; list.Add(a); return list[1]; }
            [Verify] public static string Texts(string a) { Spec.Ensures((string r) => r == a); var list = new List<string> { "x", null }; list[1] = a; return list[1]; }
            [Verify] public static bool Nulls(Item a) { Spec.Ensures((bool r) => r == (a == null)); var list = new List<Item> { null, a }; return list[0] == list[1]; }
            [Verify] public static int Kept(int a) { Spec.Ensures((int r) => r == a); var box = new Box { Row = new List<int>() }; var list = box.Row; list.Add(a); box.Row.Add(1); return box.Row.Count == 2 ? list[0] : box.Row[1]; }
            static void Push(List<int> list, int a) => list.Add(a);
            [Verify] public static int Passed(int a) { Spec.Ensures((int r) => r == a); var list = new List<int>(); Push(list, a); Push(list, 2); return list[0]; }
            [Verify] public static int Captured(int a) { Spec.Ensures((int r) => r == a); var list = new List<int>(); Func<int, int> push = v => { list.Add(v); return list.Count; }; push(a); list.Add(1); return push(2) == 3 ? list[0] : 0; }
            [Verify] public static int Beside(List<long> seen, int a) { Spec.Requires(seen != null && seen.Count > 0); Spec.Ensures((int r) => r == seen.Count + 1); var list = new List<int> { a }; return seen.Count < 100 ? seen.Count + list.Count : checked(seen.Count + 1); }
            [Verify] public static int BesideTheSame(List<int> seen, int a) { Spec.Requires(seen != null && seen.Count > 0); Spec.Ensures((int r) => r == seen[0]); var list = new List<int> { a }; list[0] = seen[0]; return list[0]; }
            """);

        var open = string.Join(", ", results.Values.Where(r => r.Status != ResultStatus.Proven).Select(r => r.Title + " " + r.Status));
        Assert.AreEqual("", open, run.ToString());
        Assert.HasCount(18, results);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
    }

    [TestMethod] // issue 573
    public async Task WrongRulesAboutOwnListsAreRefutedWithTheirInputs()
    {
        var (run, results, lines) = await VerifyAsync("""
            [Verify] public static int FirstAndCount(int a, int b) { Spec.Requires(a < 1000); Spec.Ensures((int r) => r == a + 1); var list = new List<int>(); list.Add(a); list.Add(b); return list[0] + list.Count; }
            [Verify] public static int Aliased(int a) { Spec.Ensures((int r) => r == 1); var list = new List<int> { 1 }; var other = list; other[0] = a; return list[0]; }
            [Verify] public static int TooFar(int i) { Spec.Ensures((int r) => r == 5); var list = new List<int> { 5 }; return list[i]; }
            [Verify] public static int Stored(int i) { Spec.Ensures((int r) => r == 1); var list = new List<int> { 5 }; list[i] = 1; return list[0]; }
            [Verify] public static int Sized(int n) { Spec.Requires(n < 100); Spec.Ensures((int r) => r == 0); var list = new List<int>(n); return list.Count; }
            [Verify] public static bool Nulls(Item a) { Spec.Ensures((bool r) => r); var list = new List<Item> { null, a }; return list[0] == list[1]; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(6, results);
        foreach (var (name, part) in new[]
        {
            ("FirstAndCount", "the DLL returns"),
            ("Aliased", "the DLL returns"),
            ("TooFar", "the DLL throws System.ArgumentOutOfRangeException."),
            ("Stored", "the DLL throws System.ArgumentOutOfRangeException."),
            ("Sized", "the DLL throws System.ArgumentOutOfRangeException."),
            ("Nulls", "the DLL returns false."),
        })
        {
            var line = Array.FindIndex(lines, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1;
            Assert.AreEqual(ResultStatus.Refuted, results[name].Status, run.ToString());
            Assert.Contains(l => l.Contains($"Method {name} is refuted. Input (", StringComparison.Ordinal) && l.Contains(part, StringComparison.Ordinal) && l.Contains($"({line},", StringComparison.Ordinal),
                run.All.ReplaceLineEndings("\n").Split('\n'), run.ToString());
        }
    }

    /// <summary>A list of the caller that the method changes, and a list that goes where nothing is described, are never proven.</summary>
    [TestMethod] // issue 573
    public async Task ListsOfTheCallerAndListsThatLeaveAreNotProven()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int Caller(List<int> list, int a) { Spec.Requires(list != null && list.Count < 9); Spec.Ensures((int r) => r == Spec.Old(list.Count) + 1); list.Add(a); return list.Count; }
            [Verify] public static int CallersEntry(List<int> list, int a) { Spec.Requires(list != null && list.Count > 0); Spec.Ensures((int r) => r == a); list[0] = a; return list[0]; }
            [Verify] public static int FromField(Box box, int a) { Spec.Requires(box != null && box.Row != null && box.Row.Count > 0); Spec.Ensures((int r) => r == a); box.Row[0] = a; return box.Row[0]; }
            [Verify] public static int Sorted(int a) { Spec.Ensures((int r) => r == a); var list = new List<int> { a }; list.Sort(); return list[0]; }
            [Verify] public static int Asked(int a) { Spec.Ensures((int r) => r == 0); var list = new List<int>(); var before = list.Contains(a); list.Add(a); return before == list.Contains(a) ? 1 : 0; }
            """);

        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(5, results);
        Assert.IsTrue(results.Values.All(r => r.Status != ResultStatus.Proven), run.ToString());
        foreach (var name in new[] { "Sorted", "Asked" })
        {
            Assert.AreEqual(ResultStatus.Unsupported, results[name].Status, run.ToString());
        }
    }

    /// <summary>A list that a loop fills has another length in each round; a clause at the loop names its length and its first entries.</summary>
    [TestMethod] // issue 573
    public async Task ListsThatALoopFillsAreProven()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int Filled(int n) { Spec.Requires(n >= 0 && n <= 1000000); Spec.Ensures((int r) => r == n); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); list.Add(i); } return list.Count; }
            [Verify] public static int FirstStays(int a, int n) { Spec.Requires(n >= 1 && n <= 1000000); Spec.Ensures((int r) => r == a); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i == 0 || list[0] == a)); Spec.Decreases(() => n - i); list.Add(i == 0 ? a : i); } return list[0]; }
            [Verify] public static int SecondStays(int a, int n) { Spec.Requires(n >= 2 && n <= 1000000); Spec.Ensures((int r) => r == a + 1); Spec.Requires(a < 5); var list = new List<int> { a }; for (var i = 1; i < n; i++) { Spec.Invariant(() => i >= 1 && i <= n && list.Count == i && list[0] == a && (i == 1 || list[1] == a + 1)); Spec.Decreases(() => n - i); list.Add(list[0] + 1); } return list[1]; }
            [Verify] public static int Some(int[] values) { Spec.Requires(values != null && values.Length <= 1000000); Spec.Ensures((int r) => r >= 0 && r <= values.Length); var list = new List<int>(values.Length); for (var i = 0; i < values.Length; i++) { Spec.Invariant(() => i >= 0 && i <= values.Length && list.Count <= i); Spec.Decreases(() => values.Length - i); if (values[i] > 0) list.Add(values[i]); } return list.Count; }
            [Verify] public static int TwoNames(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == 2 * n); var list = new List<int>(); var other = list; for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && other.Count == 2 * i); Spec.Decreases(() => n - i); list.Add(i); other.Add(i); } return list.Count; }
            [Verify] public static int TwoLists(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); var other = new List<long>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count + other.Count == i); Spec.Decreases(() => n - i); if (i % 2 == 0) list.Add(i); else other.Add(i); } return list.Count + other.Count; }
            [Verify] public static int TwoLoops(int n, int m) { Spec.Requires(n >= 0 && n <= 1000 && m >= 0 && m <= 1000); Spec.Ensures((int r) => r == n + m); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); list.Add(i); } for (var j = 0; j < m; j++) { Spec.Invariant(() => j >= 0 && j <= m && list.Count == n + j); Spec.Decreases(() => m - j); list.Add(j); } return list.Count; }
            [Verify] public static int Put(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int> { 0, 7 }; for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list[0] == i); Spec.Decreases(() => n - i); list[0] = i + 1; } return list[1] == 7 ? list[0] : -1; }
            [Verify] public static int PutLast(int a, int n) { Spec.Requires(n >= 1 && n <= 1000); Spec.Ensures((int r) => r == a); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i == 0 || list[0] == a)); Spec.Decreases(() => n - i); list.Add(-1); list[i] = i == 0 ? a : 3; } return list[0]; }
            [Verify] public static string Texts(string a, int n) { Spec.Requires(n >= 1 && n <= 1000); Spec.Ensures((string r) => r == a); var list = new List<string>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i == 0 || list[0] == a)); Spec.Decreases(() => n - i); list.Add(i == 0 ? a : null); } return list[0]; }
            [Verify] public static int InField(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var box = new Box { Row = new List<int>() }; var list = box.Row; for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); box.Row.Add(i); } return list.Count; }
            [Verify] public static int Behind(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Throws<ArgumentOutOfRangeException>(true); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); list.Add(i); } return list[n]; }
            static void Push(List<int> list, int a) => list.Add(a);
            [Verify] public static int Helper(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); for (var i = 0; i < n; i++) { INV Push(list, i); } return list.Count; }
            [Verify] public static int Sized(int n) { Spec.Requires(n <= 1000); Spec.Throws<ArgumentOutOfRangeException>(n < 0); Spec.Ensures((int r) => r == n); var list = new List<int>(n); for (var i = 0; i < n; i++) { INV list.Add(i); } return list.Count; }
            [Verify] public static int OfCaller(List<Item> items) { Spec.Requires(items != null && items.Count <= 1000); Spec.Ensures((int r) => r <= items.Count); var list = new List<Item>(); for (var i = 0; i < items.Count; i++) { Spec.Invariant(() => i >= 0 && i <= items.Count && list.Count <= i); Spec.Decreases(() => items.Count - i); var x = items[i]; if (x != null && x.Value > 3) list.Add(x); } return list.Count; }
            [Verify] public static int ByCount(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); while (list.Count < n) { Spec.Invariant(() => list.Count <= n); Spec.Decreases(() => n - list.Count); list.Add(7); } return list.Count; }
            [Verify] public static int Fourth(int n) { Spec.Requires(n >= 4 && n <= 1000); Spec.Ensures((int r) => r == 3); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i <= 3 || list[3] == 3)); Spec.Decreases(() => n - i); list.Add(i); } return list[3]; }
            """.Replace("INV", "Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i);", StringComparison.Ordinal));

        var open = string.Join(", ", results.Values.Where(r => r.Status != ResultStatus.Proven).Select(r => r.Title + " " + r.Status));
        Assert.AreEqual("", open, run.ToString());
        Assert.HasCount(17, results);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
    }

    [TestMethod] // issue 573
    public async Task WrongRulesAboutListsThatALoopFillsAreRefutedWithTheirInputs()
    {
        var (run, results, lines) = await VerifyAsync("""
            [Verify] public static int OneMore(int n) { Spec.Requires(n >= 0 && n <= 1000000); Spec.Ensures((int r) => r == n + 1); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); list.Add(i); } return list.Count; }
            [Verify] public static int First(int a, int n) { Spec.Requires(n >= 1 && n <= 1000000); Spec.Ensures((int r) => r == 0); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i == 0 || list[0] == a)); Spec.Decreases(() => n - i); list.Add(i == 0 ? a : i); } return list[0]; }
            [Verify] public static int Empty(int a, int n) { Spec.Requires(n >= 0 && n <= 1000000); Spec.Ensures((int r) => r == a); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i == 0 || list[0] == a)); Spec.Decreases(() => n - i); list.Add(i == 0 ? a : i); } return list[0]; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(3, results);
        foreach (var (name, part) in new[] { ("OneMore", "the DLL returns"), ("First", "the DLL returns"), ("Empty", "the DLL throws System.ArgumentOutOfRangeException.") })
        {
            var line = Array.FindIndex(lines, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1;
            Assert.AreEqual(ResultStatus.Refuted, results[name].Status, run.ToString());
            Assert.Contains(l => l.Contains($"Method {name} is refuted. Input (", StringComparison.Ordinal) && l.Contains(part, StringComparison.Ordinal) && l.Contains($"({line},", StringComparison.Ordinal),
                run.All.ReplaceLineEndings("\n").Split('\n'), run.ToString());
        }
    }

    /// <summary>The results are right, and a clause is wrong, misses what the next round needs, or leaves room for a list that is full: the rule stays open.</summary>
    [TestMethod] // issue 573
    public async Task AClauseThatDoesNotHoldForTheListLeavesTheRuleOpen()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int TooMany(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i + 1); Spec.Decreases(() => n - i); list.Add(i); } return list.Count; }
            [Verify] public static int NotKept(int a, int n) { Spec.Requires(n >= 1 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int> { a }; for (var i = 1; i < n; i++) { Spec.Invariant(() => i >= 1 && i <= n && list.Count == i && list[0] == a); Spec.Decreases(() => n - i); list.Add(i); if (i == 900) list[0] = 1; } return list.Count; }
            [Verify] public static int Unsaid(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n); Spec.Decreases(() => n - i); list.Add(i); } return list.Count; }
            [Verify] public static int UnsaidEntry(int n) { Spec.Requires(n >= 2 && n <= 1000); Spec.Ensures((int r) => r == 1); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); list.Add(i); } return list[1]; }
            [Verify] public static int Full(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); list.Add(i); } return list.Count; }
            """);

        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(5, results);
        Assert.AreEqual("", string.Join(", ", results.Values.Where(r => r.Status != ResultStatus.Unknown).Select(r => r.Title + " " + r.Status)), run.ToString());
    }

    /// <summary>The condition of <c>All</c> or <c>Any</c> makes the list longer that is being gone through. Both rules hold in .NET, and still nothing is proven about them.</summary>
    [TestMethod] // issue 573
    public async Task AConditionThatAddsToTheListItIsAskedAboutProvesNothing()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static bool Every(int a) { Spec.Requires(a > 0); Spec.Ensures((bool r) => r); var list = new List<int> { a }; return list.All(v => { list.Add(v); return v > 0; }); }
            [Verify] public static bool None(int a) { Spec.Requires(a > 0); Spec.Ensures((bool r) => !r); var list = new List<int> { a }; return list.Any(v => { list.Add(v); return v < 0; }); }
            """);

        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results["Every"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results["None"].Status, run.ToString());
    }

    /// <summary>What the clauses at a loop cannot say yet: an entry at a position that is no constant, a new object in each round, and more than the first eight entries.</summary>
    [TestMethod] // issue 573
    public async Task WhatTheShapeOfAListThatALoopFillsDoesNotHoldStaysOpen()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int LastOne(int n) { Spec.Requires(n >= 1 && n <= 1000); Spec.Ensures((int r) => r == n - 1); var list = new List<int>(); for (var i = 0; i < n; i++) { INV list.Add(i); } return list[list.Count - 1]; }
            [Verify] public static int ReadsAny(int n) { Spec.Requires(n >= 1 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); var seen = 0; for (var i = 0; i < n; i++) { INV list.Add(i); if (list[i] > 3) seen = 1; } return list.Count; }
            [Verify] public static int NewItems(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<Item>(); for (var i = 0; i < n; i++) { INV list.Add(new Item { Value = i }); } return list.Count; }
            [Verify] public static int Tenth(int n) { Spec.Requires(n >= 10 && n <= 1000); Spec.Ensures((int r) => r == 9); var list = new List<int>(); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i && (i <= 9 || list[9] == 9)); Spec.Decreases(() => n - i); list.Add(i); } return list[9]; }
            """.Replace("INV", "Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i);", StringComparison.Ordinal));

        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(4, results);
        Assert.AreEqual("", string.Join(", ", results.Values.Where(r => r.Status != ResultStatus.Unknown).Select(r => r.Title + " " + r.Status)), run.ToString());
    }

    /// <summary>The usual way to fill a list: one more entry in each pass of a <c>foreach</c> over what the caller hands over.</summary>
    [TestMethod] // issue 573
    [DataRow("int[]", "Length", DisplayName = "array")]
    [DataRow("List<int>", "Count", DisplayName = "List")]
    [DataRow("IReadOnlyList<int>", "Count", DisplayName = "IReadOnlyList")]
    public async Task ListsThatForeachFillsAreProvenAndWrongRulesAreNot(string type, string length)
    {
        static string Filling(string name, string ensures, string invariant, string pass, string result = "ys.Count") => $$"""
            [Verify] public static int {{name}}(TYPE xs, int limit) { Spec.Requires(xs != null && xs.LENGTH >= 1 && xs.LENGTH <= 1000000); Spec.Ensures((int r) => {{ensures}}); var ys = new List<int>(); foreach (var x in xs) { Spec.Invariant((int passed) => {{invariant}}); {{pass}} } return {{result}}; }

            """;
        var (run, results, lines) = await VerifyAsync(string.Concat(
            Filling("Copied", "r == xs.LENGTH", "ys.Count == passed", "ys.Add(x);"),
            Filling("Selected", "r >= 0 && r <= xs.LENGTH", "ys.Count <= passed", "if (x > limit) ys.Add(x);"),
            Filling("Started", "r == limit", "ys.Count == passed && (passed == 0 || ys[0] == limit)", "ys.Add(ys.Count == 0 ? limit : x);", "ys[0]"),
            Filling("FirstOne", "r == xs[0]", "ys.Count == passed && (passed == 0 || ys[0] == xs[0])", "ys.Add(x);", "ys[0]"),
            Filling("Wrong", "r == xs.LENGTH + 1", "ys.Count == passed", "ys.Add(x);"),
            Filling("Early", "r == xs.LENGTH", "ys.Count == passed + 1", "ys.Add(x);"),
            Filling("Unsaid", "r == xs.LENGTH", "passed >= 0", "ys.Add(x);")).Replace("TYPE", type, StringComparison.Ordinal).Replace("LENGTH", length, StringComparison.Ordinal));

        foreach (var name in new[] { "Copied", "Selected", "Started" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        var line = Array.FindIndex(lines, l => l.Contains(" Wrong(", StringComparison.Ordinal)) + 1;
        Assert.AreEqual(ResultStatus.Refuted, results["Wrong"].Status, run.ToString());
        Assert.Contains(l => l.Contains("Method Wrong is refuted. Input (xs = new", StringComparison.Ordinal) && l.Contains($"({line},", StringComparison.Ordinal), run.All.ReplaceLineEndings("\n").Split('\n'), run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results["Early"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results["Unsaid"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results["FirstOne"].Status, "True, but that the entry at position 0 of the loop is xs[0] is not known." + run);
    }

    /// <summary>A <c>foreach</c> that makes its own list longer ends in .NET in an exception. No method is proven to return where .NET throws, and a list the method made is not gone through yet.</summary>
    [TestMethod] // issue 573
    public async Task ForeachOverAListThatGetsLongerIsNotProvenToReturn()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int Itself(int a) { Spec.Ensures((int r) => r == 2); var list = new List<int> { a }; foreach (var x in list) { Spec.Invariant((int passed) => list.Count == 1 + passed); list.Add(x); } return list.Count; }
            [Verify] public static int OfCaller(List<int> xs) { Spec.Requires(xs != null && xs.Count == 1); Spec.Ensures((int r) => r == 2); foreach (var x in xs) { Spec.Invariant((int passed) => passed >= 0); xs.Add(x); } return xs.Count; }
            [Verify] public static int OverItsOwn(int a) { Spec.Ensures((int r) => r == 2); var list = new List<int> { a, 1 }; var n = 0; foreach (var x in list) { Spec.Invariant((int passed) => n == passed && list.Count == 2); n++; } return n; }
            """);

        Assert.AreEqual(ResultStatus.Refuted, results["Itself"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Refuted, results["OfCaller"].Status, run.ToString());
        Assert.HasCount(2, run.All.ReplaceLineEndings("\n").Split('\n').Where(l => l.Contains("the DLL throws System.InvalidOperationException", StringComparison.Ordinal)).ToList(), run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results["OverItsOwn"].Status, run.ToString());
    }

    /// <summary>A lambda that captures the list moves it out of the variable of the method, so a clause at a loop cannot name it.</summary>
    [TestMethod] // issue 573
    public async Task AListThatALambdaCapturesIsNotNamedInAnInvariant()
    {
        var (run, results, _) = await VerifyAsync("""
            [Verify] public static int Captured(int n) { Spec.Requires(n >= 0 && n <= 1000); Spec.Ensures((int r) => r == n); var list = new List<int>(); Action<int> push = v => list.Add(v); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && list.Count == i); Spec.Decreases(() => n - i); push(i); } return list.Count; }
            """);

        Assert.AreEqual(ResultStatus.Unknown, results["Captured"].Status, run.ToString());
        StringAssert.Contains(run.All, "the DLL does not keep the variable list that Spec.Invariant or Spec.Decreases names");
    }
}
