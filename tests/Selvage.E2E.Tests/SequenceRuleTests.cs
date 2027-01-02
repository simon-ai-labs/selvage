namespace Selvage.E2E.Tests;

/// <summary>Rules about more sequences and more entries (ADR-77), with the real prover: what is proven, what an input at its line refutes, and what is not supported.</summary>
[TestClass]
public sealed class SequenceRuleTests // issue 571
{
    private static string Source(string members) => """
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Linq;
        using Selvage;

        namespace Rows;

        public class Open { public int Units; public virtual int Of() => 1; }
        public readonly struct Money(int cents) { public readonly int Cents = cents; public readonly bool IsFree => Cents == 0; }
        public sealed class Cart { public ImmutableArray<Open> Lines { get; } public Cart(ImmutableArray<Open> lines) { Lines = lines; } }

        public static class T
        {

        """ + members + "\n}\n";

    private const string Right = """
        [Verify] public static List<Money> Checked(List<Money> xs) { Spec.Requires(xs != null); Spec.Ensures((List<Money> r) => (r != null) == xs.All(x => x.Cents > 0) && (r == null || r == xs)); Spec.Ensures((List<Money> r) => r == null || r.All(x => x.Cents > 0)); return xs.All(x => x.Cents > 0) ? xs : null; }
        [Verify] public static bool Passed(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x > 0); }
        [Verify] public static int Counted(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); return xs.Count(x => x > 0); }
        [Verify] public static int Number(IEnumerable<Open> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count()); return xs.Count(); }
        [Verify] public static bool Twice(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (xs.All(x => x > 0) && xs.Any(x => x > 5))); return xs.All(x => x > 0) && xs.Any(x => x > 5); }
        [Verify] public static bool Objects(IEnumerable<Open> xs) { Spec.Requires(xs != null && xs.All(x => x != null)); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Units > 0)); return xs.Any(x => x.Units > 0); }
        [Verify] public static bool Listed(List<Open> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Units > 0)); return xs.Any(x => x != null && x.Units > 0); }
        [Verify] public static int Length(ImmutableArray<int> xs) { Spec.Throws<NullReferenceException>(xs.IsDefault); Spec.Ensures((int r) => r == xs.Length); return xs.Length; }
        [Verify] public static int First(ImmutableArray<int> xs) { Spec.Requires(!xs.IsDefault); Spec.Throws<IndexOutOfRangeException>(xs.IsEmpty); Spec.Ensures((int r) => r == xs[0]); return xs[0]; }
        [Verify] public static bool Frozen(ImmutableArray<int> xs) { Spec.Requires(!xs.IsDefault); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x > 0); }
        [Verify] public static bool Loop(ImmutableArray<int> xs) { Spec.Requires(!xs.IsDefault); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); for (var i = 0; i < xs.Length; i++) { if (xs[i] <= 0) return false; } return true; }
        [Verify] public static int Field(Cart c) { Spec.Requires(c != null && !c.Lines.IsDefaultOrEmpty && c.Lines[0] != null); Spec.Ensures((int r) => r == c.Lines[0].Units); return c.Lines[0].Units; }
        [Verify] public static bool Same(ImmutableArray<int> xs, ImmutableArray<int> ys) { Spec.Requires(xs.IsDefault && !ys.IsDefault); Spec.Ensures((bool r) => !r); return xs == ys; }
        [Verify] public static bool Structs(List<Money> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.Cents > 0)); return xs.All(x => x.Cents > 0); }
        [Verify] public static bool FrozenStructs(ImmutableArray<Money> xs) { Spec.Requires(!xs.IsDefault); Spec.Ensures((bool r) => r == xs.Any(x => x.Cents > 0)); return xs.Any(x => x.Cents > 0); }
        [Verify] public static bool Tuples(IEnumerable<(int N, Money M)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.M.Cents > x.N)); return xs.All(x => x.M.Cents > x.N); }
        [Verify] public static bool NoNull(List<string> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x != null)); for (var i = 0; i < xs.Count; i++) { if (xs[i] == null) return false; } return true; }
        [Verify] public static bool Has(string[] xs, string name) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x == name)); for (var i = 0; i < xs.Length; i++) { if (xs[i] == name) return true; } return false; }
        """;

    [TestMethod]
    public async Task RightRulesAboutSequencesAreProven()
    {
        var fixture = Fixture.Create("Rows", Source(Right));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.Status == ResultStatus.Proven));
    }

    /// <summary>Each of these differs from a right one in one place. The set is not what was passed, so the rule about it must not be taken for one about the other.</summary>
    private const string Wrong = """
        [Verify] public static List<Money> Checked(List<Money> xs) { Spec.Requires(xs != null); Spec.Ensures((List<Money> r) => r == null || r.All(x => x.Cents > 0)); return xs.All(x => x.Cents >= 0) ? xs : null; }
        [Verify] public static bool Passed(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x >= 0); }
        [Verify] public static int Counted(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); return xs.Count(x => x >= 0); }
        [Verify] public static bool Null(IEnumerable<int> xs) { Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x > 0); }
        [Verify] public static bool Objects(IEnumerable<Open> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Units > 0)); return xs.Any(x => x.Units > 0); }
        [Verify] public static int Length(ImmutableArray<int> xs) { Spec.Ensures((int r) => r >= 0); return xs.Length; }
        [Verify] public static bool Empty(ImmutableArray<int> xs) { Spec.Ensures((bool r) => r == xs.IsDefaultOrEmpty); return xs.IsDefault; }
        [Verify] public static bool Frozen(ImmutableArray<int> xs) { Spec.Throws<ArgumentNullException>(xs.IsDefault); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x > 0); }
        [Verify] public static bool Structs(List<Money> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.Cents > 0)); return xs.All(x => x.Cents >= 0); }
        [Verify] public static bool Tuples(IEnumerable<(int N, int M)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.N > x.M)); return xs.All(x => x.M > x.N); }
        [Verify] public static bool Has(List<string> xs, string name) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x == name)); for (var i = 1; i < xs.Count; i++) { if (xs[i] == name) return true; } return false; }
        [Verify] public static bool Other(HashSet<int> s, IEnumerable<int> xs) { Spec.Requires(s != null && xs != null); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); xs = s; return xs.All(x => x > 0); }
        """;

    [TestMethod]
    public async Task WrongRulesAboutSequencesAreRefutedWithAnInput()
    {
        var fixture = Fixture.Create("Rows", Source(Wrong));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var lines = Source(Wrong).Split('\n');
        var results = E2E.ReadResult(outDir).Results;
        foreach (var result in results)
        {
            Assert.AreEqual(ResultStatus.Refuted, result.Status, run.ToString());
            Assert.IsNotEmpty(result.Counterexample!.Args);
        }

        void Refuted(string title, string argument, string actual)
        {
            var found = results.Single(r => r.Title == title).Counterexample!;
            Assert.Contains(argument, found.Args);
            StringAssert.Contains(found.Actual, actual);
            if (found.Violated is { } violated)
            {
                StringAssert.Contains(lines[violated.Line - 1], " " + title + "(");
            }
        }

        Refuted("Passed", "xs[0] = 0", "true");
        Refuted("Checked", "xs[0].Cents = 0", "Money { Cents = 0 }");
        Refuted("Counted", "xs[0] = 0", "3");
        Refuted("Null", "xs = null", "System.ArgumentNullException");
        Refuted("Objects", "xs[0] = null", "System.NullReferenceException");
        Refuted("Length", "xs = default", "System.NullReferenceException");
        Refuted("Frozen", "xs = default", "System.NullReferenceException");
        Refuted("Structs", "xs[0].Cents = 0", "true");
    }

    /// <summary>What cannot be described exactly is not supported.</summary>
    [TestMethod]
    [DataRow("bool Virtual(List<Open> xs) { Spec.Requires(xs != null && xs.All(x => x != null)); Spec.Ensures((bool r) => r); return xs.All(x => x.Of() == 1); }")]
    [DataRow("bool Lazy(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r); return xs.Where(x => x > 0).All(x => x > 0); }")]
    [DataRow("bool Each(IEnumerable<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r); foreach (var x in xs) { if (x != x) return false; } return true; }")]
    [DataRow("bool Strings(List<string> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x != null)); return xs.All(x => x != null); }")]
    [DataRow("int Count(List<Money> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x.Cents > 0)); return xs.Count(x => x.Cents > 0); }")]
    [DataRow("int Entry(ImmutableArray<Money> xs) { Spec.Requires(!xs.IsDefaultOrEmpty); Spec.Ensures((int r) => r == xs[0].Cents); return xs[0].Cents; }")]
    public async Task WhatIsNotDescribedIsNeverProven(string method)
    {
        var fixture = Fixture.Create("Rows", Source("[Verify] public static " + method));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreNotEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unsupported, E2E.ReadResult(outDir).Results.Single().Status, run.ToString());
    }

    /// <summary>A class of the assembly that is an <c>IEnumerable&lt;int&gt;</c> can yield what it likes, also one the compiler makes for <c>yield</c>.</summary>
    [TestMethod]
    [DataRow("public static IEnumerable<int> Made() { yield return 1; }")]
    [DataRow("public sealed class Odd : List<int>, IEnumerable<int> { IEnumerator<int> IEnumerable<int>.GetEnumerator() => throw new InvalidOperationException(); }")]
    public async Task ASequenceOfTheAssemblyIsRefused(string member)
    {
        var fixture = Fixture.Create("Rows", Source(Right.Split('\n')[1] + "\n" + member));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);

        var result = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unsupported, result.Status, run.ToString());
        StringAssert.Contains(run.ToString(), "of the assembly is one of it");
    }
}
