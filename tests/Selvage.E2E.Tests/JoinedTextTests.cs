namespace Selvage.E2E.Tests;

/// <summary>
/// Rules about joined texts from the source to the release decision (ADR-31): what the clause writes like the code is proven, what differs is refuted with concrete texts, what the
/// model does not say stays open in both directions, and what is outside is refused.
/// </summary>
[TestClass]
public sealed class JoinedTextTests
{
    /// <summary>Verifies a class of static methods and returns the result of each by its name.</summary>
    private static async Task<(Dictionary<string, RuleResult> Results, CliResult Run)> VerifyAsync(IEnumerable<string> methods, string types = "")
    {
        var fixture = Fixture.Create("Texts", $$"""
            using System;
            using Selvage;

            namespace Texts;

            {{types}}

            public static class T
            {
                private const string Dot = ".";
                private static string? Same(string? text) => text;

            {{string.Join("\n", methods.Select(m => "    [Verify] public static " + m))}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        if (!Directory.EnumerateFiles(outDir, "result.json", SearchOption.AllDirectories).Any())
        {
            Assert.Fail(run.ToString());
        }

        return (E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), run);
    }

    [TestMethod]
    public async Task WhatTheClauseWritesLikeTheCodeIsProven()
    {
        // The compiler flattens, folds and drops parts of these in its own way; the clause has to name the same steps.
        string[] texts =
        [
            "a + b", "$\"{a}: {b}\"", "a + (b + c)", "string.Concat(a, b) + c", "a + string.Concat(b, c)", "string.Concat(a, string.Concat(b, c))", "string.Concat(a, \"x\", \"y\")",
            "a + \"x\" + \"y\" + b", "a + null + \"\" + b", "$\"{a}{$\"-{b}\"}\"", "a + 'c' + \"d\"", "a + Dot + null + \"z\"", "$\"{a}\"", "string.Concat(str1: a, str0: b)", "a + (b ?? \"n\") + \"!\"",
            "(a ?? b) + (c == null ? \"z\" : c)", "$\"{a ?? \"q\"}{Dot}\"", "string.Concat(b, a + (b ?? c))",
        ];

        var (results, run) = await VerifyAsync(texts.Select((t, i) => $"string S{i}(string? a, string? b, string? c) {{ Spec.Ensures((string r) => r == {t}); return {t}; }}"));

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(texts.Length, results);
    }

    [TestMethod]
    public async Task WhatFollowsFromLengthsAndTheFirstCharacterIsProvenAndTheRestStaysOpen()
    {
        var (results, run) = await VerifyAsync(
        [
            "string Steps(string? a, string? b) { Spec.Ensures((string r) => r == a + \"-\" + b + \"!\"); var t = a + \"-\" + b; return t + \"!\"; }",
            "string Early(string? a, string? b) { Spec.Ensures((string r) => r == a + b); if (string.IsNullOrEmpty(a)) return b ?? \"\"; return string.IsNullOrEmpty(b) ? a : a + b; }",
            "int Length(string a, string b) { Spec.Requires(a != null && b != null && a.Length < 1000 && b.Length < 1000); Spec.Ensures((int r) => r == a.Length + b.Length + 1); return (a + \"-\" + b).Length; }",
            "bool First(string? a) { Spec.Ensures((bool r) => r); return (\"x\" + a)[0] == 'x' && a + \"y\" != null; }",
            "string Pieces(string? a, string? b) { Spec.Requires(a + \"-\" + b == \"left-right\"); Spec.Ensures((string r) => r == \"left-right\"); return $\"{a}-{b}\"; }",
            "string Thrown(string? a) { Spec.Requires(a != null); Spec.Ensures((string r) => r == a + \"!\"); if (a == null) throw new ArgumentException(\"no \" + a); return a + \"!\"; }",
            // The same text joined in another way, in both directions.
            "bool Split(int n) { Spec.Ensures((bool r) => r); return string.Concat(\"a\", \"bc\") == string.Concat(\"ab\", \"c\"); }",
            "bool NotSplit(int n) { Spec.Ensures((bool r) => !r); return string.Concat(\"a\", \"bc\") == string.Concat(\"ab\", \"c\"); }",
            // The second character of a joined text, in both directions.
            "bool Zero(string a, string b) { Spec.Requires(a != null && b != null && a.Length == 1 && b.Length == 1); Spec.Ensures((bool r) => r); return (a + b)[1] == '\\0'; }",
            "bool NotZero(string a, string b) { Spec.Requires(a != null && b != null && a.Length == 1 && b.Length == 1); Spec.Ensures((bool r) => r); return (a + b)[1] != '\\0'; }",
            // No text ends in x and is y. The proof is found, but it would be about nothing.
            "bool Never(string? a) { Spec.Requires(a + \"x\" == \"y\"); Spec.Ensures((bool r) => r); return false; }",
        ]);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        foreach (var proven in new[] { "Steps", "Early", "Length", "First", "Pieces", "Thrown" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[proven].Status, proven + "\n" + run);
        }

        Assert.AreEqual(ResultStatus.Unknown, results["Split"].Status);
        Assert.AreEqual(ResultStatus.Refuted, results["NotSplit"].Status);
        Assert.AreEqual(ResultStatus.Refuted, results["Zero"].Status);
        Assert.AreEqual(ResultStatus.Unknown, results["NotZero"].Status);
        Assert.AreEqual(Codes.EmptyDomain, results["Never"].Code);
    }

    /// <summary>A clause that throws in C# is violated, also where its outcome does not depend on the part that throws.</summary>
    [TestMethod]
    public async Task ClauseThatThrowsInCSharpIsNeverProven()
    {
        string[] throwing =
        [
            "string? Unequal(Box? o) { Spec.Ensures((string? r) => r != o!.Name + \"x\"); return null; }",
            "string? NotNull(string? a, Box? o) { Spec.Ensures((string? r) => (o!.Name + \"x\") != null); return a; }",
            "string? Coalesced(string? a, Box? o) { Spec.Ensures((string? r) => ((o!.Name + \"x\") ?? a) != null); return a; }",
            "bool Called(string? a, Box? o) { Spec.Requires(a == null); Spec.Ensures((bool r) => r == string.Equals(o!.Name + \"x\", a)); return false; }",
            "bool NullLength(string? a) { Spec.Ensures((bool r) => r == ((a ?? null)!.Length == 0)); return string.IsNullOrEmpty(a); }",
            "int? Quotient(int x) { Spec.Ensures((int? r) => r != 10 / x); return null; }",
            "int? Field(Box? o) { Spec.Ensures((int? r) => r != o!.N); return null; }",
            "int? Both(int? a, int? b) { Spec.Ensures((int? r) => r != a / b); return null; }",
            "bool Less(int? a, int x) { Spec.Requires(a == null); Spec.Ensures((bool r) => r == (a < 10 / x)); return false; }",
            "int Otherwise(int? a, int x) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.GetValueOrDefault(10 / x)); return a!.Value; }",
            "string? Shown(Derived d) { Spec.Requires(d != null); Spec.Ensures((string? r) => r == d.Name); return ((Box)d).Name; }",
            "bool NullValue(int? x) { Spec.Ensures((bool r) => r == (((int?)null).Value == 0)); return true; }",
        ];
        string[] impossible =
        [
            "bool Joined(string? a, Box? o) { Spec.Requires(o == null && a == null); Spec.Requires(a != o!.Name + \"x\"); Spec.Ensures((bool r) => r); return true; }",
            "bool Divided(int? a, int x) { Spec.Requires(x == 0 && a != 10 / x); Spec.Ensures((bool r) => r); return true; }",
        ];
        string[] right =
        [
            "string? Guarded(string? a, Box? o) { Spec.Ensures((string? r) => o == null || r == a + o.Name); return o == null ? null : a + o.Name; }",
            "int? Sum(int? a, int? b) { Spec.Requires(a < 100 && b < 100 && a > 0 && b > 0); Spec.Ensures((int? r) => r == checked(a + b)); return a + b; }",
            "int? Divide(int a, int x) { Spec.Requires(x > 0); Spec.Ensures((int? r) => r == a / x); return a / x; }",
            "bool Surrogate(string? a) { Spec.Requires(a == \"\\uD800\"); Spec.Ensures((bool r) => r); return a == \"\\uD800\"; }",
            "string? Hidden(Derived d) { Spec.Requires(d != null); Spec.Ensures((string? r) => r == d.Base + d.Name); return ((Box)d).Name + d.Name; }",
        ];

        var (results, run) = await VerifyAsync([.. throwing, .. impossible, .. right],
            "public class Box { public string? Name; public int N; public string? Base { get => Name; } } public sealed class Derived : Box { public new string? Name; }");

        string Name(string method) => method[(method[..method.IndexOf('(', StringComparison.Ordinal)].LastIndexOf(' ') + 1)..method.IndexOf('(', StringComparison.Ordinal)];
        Assert.HasCount(throwing.Length + impossible.Length + right.Length, results);
        Assert.IsTrue(throwing.All(m => results[Name(m)].Status == ResultStatus.Refuted), run.ToString());
        Assert.Contains("d.Name (Texts.Box) = ", string.Join(", ", results["Shown"].Counterexample!.Args), "The hidden field carries its class.");
        Assert.IsTrue(impossible.All(m => results[Name(m)].Code == Codes.EmptyDomain), run.ToString());
        Assert.IsTrue(right.All(m => results[Name(m)].Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod]
    public async Task FiveAndMorePartsAreProvenAndWrongOnesRefuted()
    {
        string[] proven =
        [
            "string Path(string? a, string? b, string? c) { Spec.Ensures((string r) => r == a + \"-\" + b + \"-\" + c); return a + \"-\" + b + \"-\" + c; }",
            "string Interpolated(string? a, string? b, string? c) { Spec.Ensures((string r) => r == $\"{a}-{b}-{c}\"); return a + \"-\" + b + \"-\" + c; }",
            "string Eight(string? a, string? b, string? c, string? d) { Spec.Ensures((string r) => r == a + \".\" + b + \".\" + c + \".\" + d + \".\"); return a + \".\" + b + \".\" + c + \".\" + d + \".\"; }",
            "string Chosen(string? a, string? b, string? c) { Spec.Ensures((string r) => r == a + \"-\" + (b ?? \"none\") + \"-\" + c); return a + \"-\" + (b ?? \"none\") + \"-\" + c; }",
            "int Length(string a, string b, string c) { Spec.Requires(a != null && b != null && c != null && a.Length < 1000 && b.Length < 1000 && c.Length < 1000); Spec.Ensures((int r) => r == a.Length + b.Length + c.Length + 2); return (a + \"-\" + b + \"-\" + c).Length; }",
            "string Array(string? a, string? b) { Spec.Ensures((string r) => r == a + b); var parts = new[] { a, b }; var text = string.Concat(parts); parts[0] = \"x\"; return text; }",
            "string Nothing(int n) { Spec.Ensures((string r) => r == \"\"); return string.Concat(new string[0]); }",
        ];
        string[] refuted =
        [
            "string Swapped(string? a, string? b, string? c) { Spec.Ensures((string r) => r == a + \"-\" + b + \"-\" + c); return a + \"-\" + c + \"-\" + b; }",
            "string Forgotten(string? a, string? b, string? c) { Spec.Ensures((string r) => r == a + \"-\" + b + \"-\" + c); return a + \"-\" + b + c + \"\" + null; }",
            "string Late(string? a, string? b) { Spec.Ensures((string r) => r == \"x\" + b); var parts = new[] { a, b }; var text = string.Concat(parts); parts[0] = \"x\"; return text; }",
        ];

        var (results, run) = await VerifyAsync([.. proven, .. refuted, "string Given(string[] a) { Spec.Requires(a != null); Spec.Ensures((string r) => r != null); return string.Concat(a); }"]);

        Assert.HasCount(proven.Length + refuted.Length + 1, results);
        Assert.AreEqual(proven.Length, results.Values.Count(r => r.Status == ResultStatus.Proven), run.ToString());
        Assert.IsTrue(new[] { "Swapped", "Forgotten", "Late" }.All(m => results[m].Code == Codes.Refuted), run.ToString());
        Assert.AreEqual(Codes.ProofOpen, results["Given"].Code, "How many entries the array has is not known.");
    }

    /// <summary>C# builds a text of five and more parts piece by piece in a struct of .NET (ADR-40).</summary>
    [TestMethod]
    public async Task LongInterpolationsAreProvenAndWrongOnesRefuted()
    {
        const string three = "(string? a, string? b, string? c) { Spec.Ensures((string r) => r == ";
        const string path = "$\"{a}-{b}-{c}\"";
        string[] proven =
        [
            $"string Path{three}{path}); return {path}; }}",
            $"string Added{three}a + \"-\" + b + \"-\" + c); return {path}; }}",
            $"string Chosen{three}a + \"-\" + (b ?? \"none\") + \"-\" + c); return $\"{{a}}-{{b ?? \"none\"}}-{{c}}\"; }}",
            $"string Decided{three}a + \"-\" + (c == null ? \"x\" : c) + \"-\" + b); return $\"{{a}}-{{(c == null ? \"x\" : c)}}-{{b}}\"; }}",
            $"string Called{three}{path}); return $\"{{a}}-{{Same(b)}}-{{c}}\"; }}",
            $"string Kept{three}{path}); var text = $\"{{c}}+{{b}}+{{a}}\"; text = {path}; return text; }}",
            $"string Resumed{three}(c == null ? $\"{{b}}.{{a}}.{{b}}\" : {path})); try {{ return $\"{{a}}-{{b}}-{{c ?? throw new ArgumentException(\"c\")}}\"; }} catch (ArgumentException) {{ return $\"{{b}}.{{a}}.{{b}}\"; }} }}",
            $"string Thrown{three}{path}); Spec.Throws<ArgumentException>(a == null); if (a == null) throw new ArgumentException($\"{{b}} or {{c}} or {{b}}\"); return {path}; }}",
            "int Length(string a, string b, string c) { Spec.Requires(a != null && b != null && c != null && a.Length < 1000 && b.Length < 1000 && c.Length < 1000); Spec.Ensures((int r) => r == a.Length + b.Length + c.Length + 2); return $\"{a}-{b}-{c}\".Length; }",
            "bool Never(string? a, string? b, string? c) { Spec.Ensures((bool r) => !r); return $\"{a}-{b}-{c}\" == null; }",
        ];
        string[] refuted =
        [
            $"string Swapped{three}{path}); return $\"{{a}}-{{c}}-{{b}}\"; }}",
            $"string Forgotten{three}{path}); return $\"{{a}}-{{b}}{{c}}{{\"\"}}{{null}}\"; }}",
            $"string Other{three}{path}); return $\"{{a}}-{{b ?? \"x\"}}-{{c}}\"; }}",
            $"string Stale{three}{path}); try {{ return $\"{{a}}-{{b}}-{{c ?? throw new ArgumentException(\"c\")}}\"; }} catch (ArgumentException) {{ return $\"{{b}}-{{a}}-{{b}}\"; }} }}",
        ];

        var (results, run) = await VerifyAsync([.. proven, .. refuted], "public static class Helper { }");

        Assert.HasCount(proven.Length + refuted.Length, results);
        Assert.AreEqual(proven.Length, results.Values.Count(r => r.Status == ResultStatus.Proven), run.ToString());
        Assert.IsTrue(new[] { "Swapped", "Forgotten", "Other", "Stale" }.All(m => results[m].Code == Codes.Refuted), run.ToString());
    }

    /// <summary>The clause names the steps the compiler takes: which texts it builds piece by piece, which it joins at once, and what it does with constants and texts inside of others.</summary>
    [TestMethod]
    public async Task ClauseThatIsWrittenLikeALongInterpolationIsProven()
    {
        string[] texts =
        [
            "$\"{a}-{Dot}-{b}-{c}\"", "$\"{a}{Dot}{Dot}{b}{c}\"", "$\"{a}{b}{c}{\"\"}{null}\"", "$\"{a}{\"\"}{null}{b}\"", "$\"{a}{{{b}}}-{c}\"", "$\"x{Dot}y{Dot}z{Dot}\"",
            "$\"{a}: {$\"{b}: {c}: {a}\"}: {b}\"", "$\"{a}: {$\"{b}{c}\"}: {b}\"", "$\"{a}{$\"{b}{c}\"}{b}{c}\"", "$\"{a}{$\"{b}-{c}-{a}\"}\"", "$\"{a}-{b + c}-{c}\"", "$\"{(a + b)}-{c}-{a ?? b}\"",
            "\"x\" + $\"{a}-{b}-{c}\" + \"y\"", "$\"{a}-{b}-{c}\" + a + \"!\"", "($\"{a}-{b}-\" + c) + $\"{a}{b}{c}{a}{b}\"", "string.Concat($\"{a}-{b}-{c}\", $\"{a}-{b}\")",
            "$\"{a}-{b}\" + $\"-{c}\" + $\"{a}\"", "$\"{a}-{b}-{c}\" + $\"-{c}\"", "$\"{a}-{b}\" + $\"-{c}-{a}\" + c", "c + ($\"{a}-{b}\" + $\"-{c}-{a}\")", "$\"{a}\" + ($\"{b}-{c}\" + $\"-{a}\")",
            "$\"{a}\" + $\"{b}\" + $\"{c}\" + $\"{a}\"", "$\"{a}-{b}\" + \"-x-\" + $\"{c}-{a}\"", "$\"{a}-{b}\" + $\"yy\" + $\"{c}-{a}\"", "$\"{a}-\" + $\"\" + $\"{b}-\" + $\"{c}\"",
            "$\"{a}-{(c == null ? $\"{b}.{a}.{b}\" : c)}-{b}\"",
        ];

        var (results, run) = await VerifyAsync(texts.Select((t, i) => $"string L{i}(string? a, string? b, string? c) {{ Spec.Ensures((string r) => r == {t}); return {t}; }}"));

        Assert.HasCount(texts.Length, results);
        Assert.AreEqual(0, run.ExitCode, string.Join("\n", results.Where(r => r.Value.Status != ResultStatus.Proven).Select(r => r.Key + ": " + texts[int.Parse(r.Key[1..], CultureInfo.InvariantCulture)])) + run);
    }

    /// <summary>The constructor of the builder asks for memory. For such numbers .NET always throws, so a rule that the method returns is false; C# writes no such numbers.</summary>
    [TestMethod]
    public async Task BuilderThatAsksForTooMuchMemoryIsNeverProven()
    {
        string Asking(string name, string length, string holes)
            => $"string {name}(string? a) {{ Spec.Ensures((string r) => r == a + \"\"); var h = new System.Runtime.CompilerServices.DefaultInterpolatedStringHandler({length}, {holes}); h.AppendFormatted(a); return h.ToStringAndClear(); }}";
        var (results, run) = await VerifyAsync([Asking("Enough", "65535", "65535"), Asking("Huge", "-1", "int.MaxValue"), Asking("Long", "int.MaxValue", "0"), Asking("More", "65536", "0")]);

        Assert.AreEqual(ResultStatus.Proven, results["Enough"].Status, run.ToString());
        // issue 529: a better search may refute these rules, because they are false. An error says nothing about them.
        (ResultStatus, string)[] allowed = [(ResultStatus.Unknown, Codes.ProofOpen), (ResultStatus.Refuted, Codes.Refuted)];
        Assert.Contains(run.ExitCode, new[] { ExitCodes.Open, ExitCodes.Refuted }, run.ToString());
        foreach (var name in new[] { "Huge", "Long", "More" })
        {
            Assert.Contains((results[name].Status, results[name].Code), allowed, name + run);
        }
    }

    [TestMethod]
    public async Task NeighboursOfAJoinAreRefusedByTheirReason()
    {
        const string rule = "Spec.Ensures((string r) => r != null); ";
        const string hole = "builds a text with AppendFormatted (IL offset ";
        var (results, run) = await VerifyAsync(
        [
            $"string Character(string? a, string b) {{ Spec.Requires(b != null && b.Length > 0); {rule}return a + b[0]; }}",
            $"string Number(int n) {{ {rule}return $\"{{n}}\"; }}",
            $"string Aligned(string s) {{ {rule}return $\"{{s,5}}\"; }}",
            $"string Separated(string a, string b) {{ {rule}return string.Join(\"-\", a, b); }}",
            $"string Format(string a, int n) {{ {rule}return $\"x{{a}}y{{n:X}}z\"; }}",
            $"string Letter(string a) {{ {rule}return $\"x{{a}}y{{(a == null ? 'n' : 's')}}z\"; }}",
            $"string Span(string a, string b) {{ {rule}return $\"x{{a}}y{{b.AsSpan()}}z\"; }}",
            $"string Whole(string a) {{ {rule}var h = new System.Runtime.CompilerServices.DefaultInterpolatedStringHandler(1, 1); h.AppendFormatted(a); return h.ToString(); }}",
            $"string Copied(string a) {{ {rule}var h = new System.Runtime.CompilerServices.DefaultInterpolatedStringHandler(1, 1); h.AppendFormatted(a); var other = h; h.AppendLiteral(\"x\"); return other.ToStringAndClear(); }}",
        ]);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        foreach (var (name, reason) in new[] { ("Character", "uses System.ReadOnlySpan`1::.ctor, but its type is a struct in .NET"), ("Number", hole), ("Aligned", hole), ("Separated", "The opcode 0x51"),
            ("Format", hole), ("Letter", hole), ("Span", hole), ("Whole", "through its type (constrained."), ("Copied", "the instruction finds other values than it needs") })
        {
            Assert.AreEqual(ResultStatus.Unsupported, results[name].Status, name);
            Assert.AreEqual(Codes.UnsupportedExtraction, results[name].Code, name);
            StringAssert.Contains(results[name].Reason, reason, name);
        }
    }

    [TestMethod]
    public async Task ClassWithTheNameOfTheStringOfNetIsRefusedWithoutACrash()
    {
        var fixture = Fixture.Create("Texts", """
            using Selvage;

            namespace System { public class String { public int other; } }

            namespace Texts
            {
                public static class T
                {
                    [Verify] public static int Other(System.String o, string? a) { Spec.Requires(o != null); Spec.Ensures((int r) => r == o.other && a + "x" != null); return o.other; }
                }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        var other = E2E.ReadResult(outDir).Results.Single();

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.UnsupportedExtraction, other.Code, run.ToString());
        StringAssert.Contains(other.Reason, "a type System.String of its own");
    }
}
