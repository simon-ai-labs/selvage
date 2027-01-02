namespace Selvage.E2E.Tests;

/// <summary>Rules about methods that take or return a tuple (ADR-78), with the real prover: what is proven, and what an input at its line refutes.</summary>
[TestClass]
public sealed class TupleRuleTests // issue 579
{
    private static string Source(string members) => """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Numerics;
        using Selvage;

        namespace Pairs;

        public enum Tone { Low, High }
        public readonly record struct Money(long Cents, bool Paid);
        public sealed class Box { public int N; }
        public sealed class Shelf
        {
            private List<(int A, int B)> _xs = new();

            [Verify]
            public int First()
            {
                Spec.Requires(_xs != null && _xs.Count > 0);
                Spec.Ensures((int r) => r == _xs[0].A);
                return _xs[0].A;
            }
        }

        public static class T
        {

        """ + members + "\n}\n";

    private const string Right = """
            [Verify]
            public static (int Count, string? Problem) Read(int n)
            {
                Spec.Ensures(((int Count, string? Problem) r) => n > 0 ? r.Count == n && r.Problem == null : r.Item1 == 0 && r.Item2 == "none");
                return n > 0 ? (n, null) : (0, "none");
            }

            [Verify]
            public static (int A, int B) Turn((int A, int B) t)
            {
                Spec.Ensures(((int A, int B) r) => r.A == t.B && r.B == t.A);
                return (t.B, t.A);
            }

            [Verify]
            public static (int Smaller, int Larger) Ordered(int a, int b)
            {
                Spec.Ensures(((int Smaller, int Larger) r) => r.Smaller <= r.Larger && (r == (a, b) || r == (b, a)));
                var pair = (a, b);
                if (pair.a > pair.b) pair = (pair.b, pair.a);
                return pair;
            }

            [Verify]
            public static long Deep((int N, (bool Open, long Sum) Inner) t)
            {
                Spec.Ensures((long r) => r == (t.Inner.Open ? t.Inner.Sum : t.N));
                var (n, (open, sum)) = t;
                return open ? sum : n;
            }

            [Verify]
            public static bool Same((int, string?, decimal, int?) a, (int, string?, decimal, int?) b)
            {
                Spec.Ensures((bool r) => r == (a == b));
                return a == b;
            }

            [Verify]
            public static bool Other((int, (Tone, bool)) a, (int, (Tone, bool)) b)
            {
                Spec.Ensures((bool r) => r == !(a.Item1 == b.Item1 && a.Item2.Item1 == b.Item2.Item1 && a.Item2.Item2 == b.Item2.Item2));
                return a != b;
            }

            [Verify]
            public static (int, (bool, string?)) Empty(bool full)
            {
                Spec.Ensures(((int, (bool, string?)) r) => full ? r == (1, (true, "x")) : r == (0, (false, null)));
                (int, (bool, string?)) t = default;
                if (full) t = (1, (true, "x"));
                return t;
            }

            [Verify]
            public static (Money Left, Box? Who) Hold((Money Left, Box? Who) t, Money m)
            {
                Spec.Ensures(((Money Left, Box? Who) r) => r.Left.Cents == m.Cents && ReferenceEquals(r.Who, t.Who));
                return (m, t.Who);
            }

            [Verify]
            public static (int, int, int, int, int, int, int) Seven(int a, int b)
            {
                Spec.Ensures(((int, int, int, int, int, int, int) r) => r.Item1 == a && r.Item7 == b);
                return (a, 2, 3, 4, 5, 6, b);
            }

            [Verify]
            public static int First(List<(int N, string? Name)> xs)
            {
                Spec.Requires(xs != null && xs.Count > 0);
                Spec.Ensures((int r) => r == xs[0].N);
                return xs[0].N;
            }

            [Verify]
            public static (int N, long Sum) Second(IReadOnlyList<(int N, long Sum)> xs)
            {
                Spec.Requires(xs != null && xs.Count >= 2);
                Spec.Ensures(((int N, long Sum) r) => r == xs[1]);
                return xs[1];
            }

            [Verify]
            public static (BigInteger A, decimal B, int[] C) Values(BigInteger a, decimal b, int c)
            {
                Spec.Ensures(((BigInteger A, decimal B, int[] C) r) => r.A == a && r.B == b && r.C.Length == 2 && r.C[0] == c);
                return (a, b, new[] { c, 2 });
            }

            [Verify]
            public static bool Asked((HashSet<string> Keys, List<int> Numbers, string Key) t)
            {
                Spec.Requires(t.Keys != null && t.Key != null && t.Numbers != null && t.Numbers.Count > 0);
                Spec.Ensures((bool r) => r == (t.Keys.Contains(t.Key) && t.Numbers[0] == 1));
                return t.Keys.Contains(t.Key) && t.Numbers[0] == 1;
            }

            [Verify]
            public static int Limited((int N, int? Limit) t)
            {
                Spec.Ensures((int r) => r == (t.Limit == null || t.Limit.Value > t.N ? t.N : t.Limit.Value));
                return t.Limit.HasValue && t.Limit.Value <= t.N ? t.Limit.Value : t.N;
            }

            [Verify]
            public static (int A, int B) Called(int x)
            {
                Spec.Ensures(((int A, int B) r) => r == (x, x > 0 ? 1 : 2));
                var (a, b) = Help((x, x > 0 ? 1 : 2));
                return (a, b);
            }

            private static (int, int) Help((int P, int Q) t) => t.P > 5 ? t : (t.P, t.Q);

            [Verify]
            public static string Matched((int A, string? B) t)
            {
                Spec.Ensures((string r) => r == (t.A == 1 && t.B == null ? "one" : "other"));
                return t switch { (1, null) => "one", _ => "other" };
            }

            [Verify]
            public static (int Count, string? Problem) Thrown(int n)
            {
                Spec.Throws<ArgumentException>(n < 0);
                Spec.Ensures(((int Count, string? Problem) r) => r.Count == n);
                if (n < 0) throw new ArgumentException();
                return (n, null);
            }

            [Verify]
            public static bool Repeated(List<(int A, Money B)> xs)
            {
                Spec.Requires(xs != null && xs.Count > 1);
                Spec.Ensures((bool r) => r == (xs[0].A == xs[1].A && xs[0].B.Cents == xs[1].B.Cents));
                var (first, second) = (xs[0], xs[1]);
                var (m, n) = (first.B, second.B);
                return first.A == second.A && m.Cents == n.Cents;
            }
        """;

    [TestMethod]
    public async Task RightRulesAboutTuplesAreProven()
    {
        var fixture = Fixture.Create("Pairs", Source(Right));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.Status == ResultStatus.Proven));
    }

    /// <summary>A clause with a condition for the entries brings along that none of them is null, as .NET has it. The code is a loop.</summary>
    [TestMethod]
    public async Task LoopsOverAListOfTuplesAreProvenAndRefuted()
    {
        static string Loop(string name, string clause, string body) => $$"""
            [Verify]
            public static bool {{name}}(List<(int N, int M)> xs, int most)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((bool r) => r == {{clause}});
                {{body}}
            }

            """;
        static string Every(string condition) => $"for (var i = 0; i < xs.Count; i++) if (!({condition})) return false; return true;";
        var fixture = Fixture.Create("Pairs", Source(
            Loop("AllPositive", "xs.All(x => x.N > 0)", Every("xs[i].N > 0"))
            + Loop("AnyEqual", "xs.Any(x => x == (1, 2))", "for (var i = 0; i < xs.Count; i++) if (xs[i] == (1, 2)) return true; return false;")
            + Loop("Called", "xs.All(x => x.N <= most)", "return xs.All(x => x.N <= most);")
            + Loop("Exchanged", "xs.All(x => x.N > 0)", Every("xs[i].M > 0"))
            + Loop("ExchangedInAny", "xs.Any(x => x == (1, 2))", "for (var i = 0; i < xs.Count; i++) if (xs[i] == (2, 1)) return true; return false;")));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal);
        foreach (var right in new[] { "AllPositive", "AnyEqual" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[right].Status, right + run);
        }

        foreach (var wrong in new[] { "Exchanged", "ExchangedInAny" })
        {
            Assert.AreEqual(ResultStatus.Refuted, results[wrong].Status, wrong + run);
            Assert.IsNotNull(results[wrong].Counterexample);
        }

        // The call itself is described for other entries only (issue 571).
        Assert.AreEqual(ResultStatus.Unsupported, results["Called"].Status, run.ToString());
    }

    /// <summary>Of an entry that no clause names nothing is assumed: the model knows entries that are null there, and the rule stays open.</summary>
    [TestMethod]
    public async Task AnEntryThatNoClauseNamesStaysOpen()
    {
        var fixture = Fixture.Create("Pairs", Source("""
            [Verify]
            public static bool Second(List<(int N, bool Open)> xs)
            {
                Spec.Requires(xs != null && xs.Count > 1);
                Spec.Ensures((bool r) => r || !r);
                return xs[1].Open;
            }
            """));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var second = E2E.ReadResult(outDir).Results.Single(r => r.Title == "Second");
        Assert.AreEqual(ResultStatus.Unknown, second.Status, run.ToString());
        Assert.IsNull(second.Counterexample);
    }

    private const string Wrong = """
            [Verify]
            public static (int A, int B) Turn((int A, int B) t)
            {
                Spec.Ensures(((int A, int B) r) => r.A == t.B && r.B == t.A);
                return (t.A, t.B);
            }

            [Verify]
            public static (int Down, int Up) Renamed((int Up, int Down) t)
            {
                Spec.Ensures(((int Down, int Up) r) => r.Up == t.Up);
                return t;
            }

            [Verify]
            public static (string? Name, (Tone Tone, int? Limit) More) Nested(string? name, int limit)
            {
                Spec.Ensures(((string? Name, (Tone Tone, int? Limit) More) r) => r == (name, (Tone.High, limit)));
                return (name, (Tone.High, limit == 7 ? null : limit));
            }

            [Verify]
            public static bool Same((int, string?) a, (int, string?) b)
            {
                Spec.Ensures((bool r) => r == (a == b));
                return a.Item2 == b.Item2;
            }

            [Verify]
            public static int First(List<(int N, int M)> xs)
            {
                Spec.Requires(xs != null && xs.Count > 0);
                Spec.Ensures((int r) => r == xs[0].N);
                return xs[0].M;
            }
        """;

    [TestMethod]
    public async Task ExchangedPartsAreRefutedWithAnInput()
    {
        var fixture = Fixture.Create("Pairs", Source(Wrong));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var lines = Source(Wrong).Split('\n');
        var results = E2E.ReadResult(outDir).Results;
        void Refuted(string title, string clause, string[] arguments, string returned)
        {
            var found = results.Single(r => r.Title == title).Counterexample!;
            CollectionAssert.AreEqual(arguments, found.Args.ToArray());
            Assert.AreEqual(returned, found.Actual);
            StringAssert.Contains(lines[found.Violated!.Line - 1], clause);
        }

        Refuted("Turn", "r.A == t.B && r.B == t.A", ["t = new", "t.Item1 = 0", "t.Item2 = 1"], "(0, 1)");
        Refuted("Renamed", "r.Up == t.Up", ["t = new", "t.Item1 = 0", "t.Item2 = 1"], "(0, 1)");
        Refuted("Nested", "r == (name, (Tone.High, limit))", ["name = \"\"", "limit = 7"], "(\"\", (High (1), null))");
        StringAssert.Contains(run.Out, "the DLL returns (0, 1).");
        Assert.IsTrue(results.Where(r => r.Subject!.Signature.Contains("Pairs.T::")).All(r => r.Status == ResultStatus.Refuted && r.Counterexample is not null), run.ToString());
    }
}
