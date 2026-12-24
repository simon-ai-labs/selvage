namespace Selvage.E2E.Tests;

/// <summary>
/// Rules about joined texts from the source to the release decision (ADR-31): what the clause writes like the code is proven, what differs is refuted with concrete texts, what the
/// model does not say stays open in both directions, and what is outside is refused.
/// </summary>
[TestClass]
public sealed class JoinedTextTests
{
    /// <summary>Verifies a class of static methods and returns the result of each by its name.</summary>
    private static async Task<(Dictionary<string, RuleResult> Results, CliResult Run)> VerifyAsync(IEnumerable<string> methods)
    {
        var fixture = Fixture.Create("Texts", $$"""
            using System;
            using Selvage;

            namespace Texts;

            public static class T
            {
                private const string Dot = ".";

            {{string.Join("\n", methods.Select(m => "    [Verify] public static " + m))}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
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

    [TestMethod]
    public async Task NeighboursOfAJoinAreRefusedByTheirReason()
    {
        const string rule = "Spec.Ensures((string r) => r != null); ";
        var (results, run) = await VerifyAsync(
        [
            $"string Character(string? a, string b) {{ Spec.Requires(b != null && b.Length > 0); {rule}return a + b[0]; }}",
            $"string Number(int n) {{ {rule}return $\"{{n}}\"; }}",
            $"string Aligned(string s) {{ {rule}return $\"{{s,5}}\"; }}",
            $"string Separated(string a, string b) {{ {rule}return string.Join(\"-\", a, b); }}",
            $"string Five(string a, string b) {{ {rule}return \"x\" + a + \"y\" + b + \"z\"; }}",
        ]);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        foreach (var (name, reason) in new[] { ("Character", "the address of a variable"), ("Number", "a generic method"), ("Aligned", "a generic method"), ("Separated", "The opcode 0x51"), ("Five", "The opcode 0x8D") })
        {
            Assert.AreEqual(ResultStatus.Unsupported, results[name].Status, name);
            Assert.AreEqual(Codes.UnsupportedExtraction, results[name].Code, name);
            StringAssert.Contains(results[name].Reason, reason, name);
        }
    }
}
