namespace Selvage.E2E.Tests;

/// <summary>New arrays and clauses about the length and the entries of an array (ADR-29), with the real prover.</summary>
[TestClass]
public sealed class NewArrayTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Arrays", $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Arrays;

            public enum Way { Road, Rail }
            public class Open { public int Value; }
            public sealed class Leaf : Open { }
            public sealed class Box { public int[] Ints; public uint[] Large; public string[] Names; public Leaf[] Leaves; public Open[] Opens; }
            public sealed class Holder { public Holder(string title, IReadOnlyList<string> items) { Title = title; Items = items; } public readonly string Title; public readonly IReadOnlyList<string> Items; }

            public static class T
            {
            {{methods}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal));
    }

    [TestMethod]
    public async Task EntriesOfEveryKindAreProven()
    {
        var (run, results) = await VerifyAsync("""
            [Verify] public static bool[] Flags(bool a) { Spec.Ensures((bool[] r) => r.Length == 2 && r[0] == a && r[1] != a); return new[] { a, !a }; }
            [Verify] public static byte[] Bytes(byte a) { Spec.Ensures((byte[] r) => r.Length == 3 && r[0] == a && r[1] == 0 && r[2] == 255); return new byte[] { a, 0, 255 }; }
            [Verify] public static uint[] Large(uint a) { Spec.Ensures((uint[] r) => r[0] == a && r[1] == 4000000000); return new[] { a, 4000000000 }; }
            [Verify] public static ulong[] Widest(ulong a) { Spec.Ensures((ulong[] r) => r[0] == a); return new[] { a }; }
            [Verify] public static Way[] Ways(Way a) { Spec.Ensures((Way[] r) => r[0] == a && r[1] == Way.Rail); return new[] { a, Way.Rail }; }
            [Verify] public static int Signed(sbyte a, short b) { Spec.Ensures((int r) => r == a + b); var x = new[] { a }; var y = new[] { b }; return x[0] + y[0]; }
            [Verify] public static int Letter(ushort a) { Spec.Ensures((int r) => r == a); var x = new[] { 'x', (char)a }; return x[1]; }
            [Verify] public static string[] Names(string a) { Spec.Ensures((string[] r) => r.Length == 2 && r[0] == a && r[1] == "b"); return new[] { a, "b" }; }
            [Verify] public static bool SameEmpty(bool a) { Spec.Ensures((bool r) => r); return ReferenceEquals(Array.Empty<int>(), Array.Empty<int>()); }
            [Verify] public static bool NewEmpty(bool a) { Spec.Ensures((bool r) => !r); return ReferenceEquals(Array.Empty<int>(), new int[0]); }
            [Verify] public static bool Opens(Open a) { Spec.Ensures((bool r) => r); return Row(a)[0] == a; }
            static Open[] Row(Open a) => new[] { a, null };
            [Verify] public static int FromField(Box b) { Spec.Requires(b != null && b.Ints != null && b.Ints.Length > 1); Spec.Ensures((int r) => r == b.Ints[1]); return b.Ints[1]; }
            [Verify] public static int FirstOr(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == (xs.Length == 0 ? 0 : xs[0])); return xs.Length < 1 ? 0 : xs[0]; }
            [Verify] public static int[] Kept(Box b) { Spec.Requires(b != null && b.Ints != null); Spec.Ensures((int[] r) => r.Length == Spec.Old(b.Ints.Length)); return b.Ints; }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(14, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven));
    }

    /// <summary>
    /// An array of strings handed on as another type, and two compared by reference. The published 1.1.0 proves the first three as well, so a build that rests on them goes on.
    /// </summary>
    [TestMethod]
    public async Task ArraysOfStringsAreHandedOnAndCompared()
    {
        var (run, results) = await VerifyAsync("""
            [Verify] public static Holder Held(Box b, string a) { Spec.Requires(b != null); Spec.Ensures((Holder r) => r.Title == a); return new Holder(a, b.Names); }
            [Verify] public static Holder Titled(Box b) { Spec.Requires(b != null); Spec.Ensures((Holder r) => r.Title == "x"); return new Holder("x", b.Names); }
            [Verify] public static bool Alike(Box a, Box b, string s, string t) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => !r || s == t); return ReferenceEquals(a.Names, b.Names) && s == t; }
            [Verify] public static bool Itself(Box b, string s) { Spec.Requires(b != null); Spec.Ensures((bool r) => r == (s == "a")); object x = b.Names; object y = b.Names; return x == y && s == "a"; }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(4, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven));

        // The array of the caller can be the one of Array.Empty, and it can be null.
        (run, results) = await VerifyAsync("""
            [Verify] public static bool Shared(Box b, string s) { Spec.Requires(b != null); Spec.Ensures((bool r) => !r || s != "a"); return ReferenceEquals(b.Names, Array.Empty<string>()) && s == "a"; }
            """);
        // issue 529: a better search may refute this rule, because it is false. An error says nothing about it.
        Assert.Contains(run.ExitCode, new[] { ExitCodes.Open, ExitCodes.Refuted }, run.ToString());
        Assert.Contains((results["Shared"].Status, results["Shared"].Code), new[] { (ResultStatus.Unknown, Codes.ProofOpen), (ResultStatus.Refuted, Codes.Refuted) }, run.ToString());
    }

    [TestMethod]
    public async Task WrongArraysAreRefutedWithTheirInputs()
    {
        var (run, _) = await VerifyAsync("""
            [Verify] public static int[] Swapped(int a, int b) { Spec.Ensures((int[] r) => r.Length == 2 && r[0] == a); return new[] { b, a }; }
            [Verify] public static int[] TooFar(int a) { Spec.Ensures((int[] r) => r.Length == 2); var x = new int[2]; x[2] = a; return x; }
            [Verify] public static int[] Longer(int a) { Spec.Ensures((int[] r) => r.Length == 1); return new[] { a, 1 }; }
            [Verify] public static bool Shared(bool a) { Spec.Ensures((bool r) => r); return ReferenceEquals(Array.Empty<int>(), new int[0]); }
            [Verify] public static ulong[] Widest(ulong a) { Spec.Ensures((ulong[] r) => r[0] < 9223372036854775808); return new[] { a }; }
            [Verify] public static bool Named(Box b) { Spec.Requires(b != null && b.Names != null && b.Names.Length > 0); Spec.Ensures((bool r) => !r); return b.Names[0] == "abc"; }
            [Verify] public static uint FromField(Box b) { Spec.Requires(b != null && b.Large != null && b.Large.Length > 0); Spec.Ensures((uint r) => r < 2000000000); return b.Large[0]; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var part in new[]
        {
            "Method Swapped is refuted. Input (a = 0, b = 1): the DLL returns [1, 0].",
            "Method TooFar is refuted. Input (a = 0): the DLL throws System.IndexOutOfRangeException.",
            "Method Longer is refuted. Input (a = 0): the DLL returns [0, 1].",
            "Method Shared is refuted. Input (a = false): the DLL returns false, expected true.",
            "Method Widest is refuted. Input (a = 9223372036854775808): the DLL returns [9223372036854775808].",
            "Method Named is refuted. Input (b = new, b.Names = new[3], b.Names[0] = \"abc\"",
            "Method FromField is refuted. Input (b = new, b.Large = new[3], b.Large[0] = 2000000000",
        })
        {
            StringAssert.Contains(run.All, part);
        }
    }

    /// <summary>
    /// What stays open: a store into an array of the caller, which others may see or which holds objects of a class derived from the one named, an entry whose class the
    /// runtime checks and refuses, an array that is read after it was stored into, an exception of an instruction that stores an entry, and SequenceEqual on new arrays.
    /// </summary>
    [TestMethod]
    public async Task WhatIsNotShownStaysOpen()
    {
        var (run, results) = await VerifyAsync("""
            [Verify] public static int Caller(int[] xs) { Spec.Requires(xs != null && xs.Length > 0); Spec.Ensures((int r) => r == 1); xs[0] = 1; return xs[0]; }
            static int[] AfterStore(int[] x, int[] y) { x[0] = 9; return y; }
            [Verify] public static int Lazy(int a) { Spec.Ensures((int r) => r == 1); var x = new[] { 1, 2 }; return Enumerable.SequenceEqual(Enumerable.Reverse(x), Enumerable.Reverse(AfterStore(x, new[] { 9, 2 }))) ? 1 : 2; }
            [Verify] public static int Behind(int a) { Spec.Throws<IndexOutOfRangeException>(true); var x = new int[1]; x[1] = a; return 1; }
            [Verify] public static int Read(int a) { Spec.Throws<IndexOutOfRangeException>(a == 0); Spec.Ensures((int r) => r == a); var x = a == 0 ? new int[1] : new[] { 0, a }; return x[1]; }
            [Verify] public static int Null(int a) { Spec.Throws<NullReferenceException>(true); int[] x = null; return x[0]; }
            static bool Same(int a, int b) => a == b;
            [Verify] public static bool Sequence(int a) { Spec.Ensures((bool r) => r); return Enumerable.SequenceEqual(new[] { a }, new[] { a }, EqualityComparer<int>.Create(Same)); }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.HasCount(6, results);
        // Reading an entry can end in an exception that is proven (issue 117); storing one cannot.
        CollectionAssert.AreEquivalent(new[] { "Read", "Null" }, results.Where(r => r.Value.Status == ResultStatus.Proven).Select(r => r.Key).ToArray(), run.ToString());
        Assert.IsTrue(results.Where(r => r.Key is not ("Read" or "Null")).All(r => r.Value.Status == ResultStatus.Unknown), run.ToString());
    }
    /// <summary>An entry at a position that is no constant, without a loop: it is there where the position is not negative and below the length, and an exception otherwise.</summary>
    [TestMethod]
    public async Task EntriesAtAPositionThatIsNoConstantAreRead() // issue 580
    {
        var (run, results) = await VerifyAsync("""
            public sealed class Order { public int Price; }
            [Verify] public static int At(int[] xs, int i) { Spec.Requires(xs != null && 0 <= i && i < xs.Length); Spec.Ensures((int r) => r >= 0); var x = xs[i]; return x < 0 ? 0 : x; }
            [Verify] public static int Price(Order[] xs, int i) { Spec.Requires(xs != null && 0 <= i && i < xs.Length); Spec.Ensures((int r) => r <= 100); return xs[i] == null || xs[i].Price > 100 ? 0 : xs[i].Price; }
            [Verify] public static int Middle(byte[] xs) { Spec.Requires(xs != null && xs.Length > 0); Spec.Ensures((int r) => 0 <= r && r <= 255); return xs[xs.Length / 2]; }
            [Verify] public static bool Final(List<int> xs) { Spec.Requires(xs != null && xs.Count > 0); Spec.Ensures((bool r) => !r || xs.Count > 0); return xs[xs.Count - 1] > 0; }
            [Verify] public static int Refuses(int[] xs, int i) { Spec.Requires(xs != null); Spec.Throws<IndexOutOfRangeException>(i < 0 || i >= xs.Length); Spec.Ensures((int r) => r <= 9); return Math.Min(xs[i], 9); }
            [Verify] public static int Over(int[] xs, int i) { Spec.Requires(xs != null && 0 <= i && i <= xs.Length); Spec.Ensures((int r) => r <= 9); return Math.Min(xs[i], 9); }
            [Verify] public static bool Apart(int[] xs, int i, int j) { Spec.Requires(xs != null && 0 <= i && i < xs.Length && j == i); Spec.Ensures((bool r) => r); return xs[i] == xs[j]; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(7, results);
        StringAssert.Contains(run.All, "Method Over is refuted.");
        StringAssert.Contains(run.All, "the DLL throws System.IndexOutOfRangeException.");
        // That two positions are the same number is not used to conclude that the entries are.
        Assert.AreEqual(ResultStatus.Unknown, results["Apart"].Status, run.ToString());
        Assert.IsTrue(results.Where(r => r.Key is not ("Over" or "Apart")).All(r => r.Value.Status == ResultStatus.Proven), run.ToString());
    }
}
