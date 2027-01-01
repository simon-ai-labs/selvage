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
}
