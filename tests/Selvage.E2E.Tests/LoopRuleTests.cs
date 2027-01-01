namespace Selvage.E2E.Tests;

/// <summary>Loops with <c>Spec.Invariant</c> and <c>Spec.Decreases</c>, with the real prover.</summary>
[TestClass]
public sealed class LoopRuleTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, Fixture Fixture, string Out)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Loops", $$"""
            using System;
            using Selvage;

            namespace Loops;

            public static class Rules
            {
            {{methods}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), fixture, outDir);
    }

    private const string Up = """
            [Verify] public static int Up(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((int r) => r == n);
                int i = 0;
                while (i < n)
                {
                    Spec.Invariant(() => 0 <= i && i <= n);
                    Spec.Decreases(() => n - i);
                    i++;
                }

                return i;
            }
        """;

    [TestMethod]
    public async Task LoopsOfEveryFormAreProvenForAllInputs()
    {
        var (run, results, _, _) = await VerifyAsync(Up + """
                [Verify] public static long Twice(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((long r) => r == 2L * n);
                    long sum = 0;
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Invariant(() => sum == 2L * i);
                        Spec.Decreases(() => n - i);
                        if (i == 7) { sum += 2; continue; }
                        sum = checked(sum + 2L);
                    }

                    return sum;
                }

                [Verify] public static int Down(int n)
                {
                    Spec.Requires(n >= 1);
                    Spec.Ensures((int r) => r == n);
                    var steps = 0;
                    do
                    {
                        Spec.Invariant(() => n >= 1 && steps >= 0 && (long)n + steps == Spec.Old(n));
                        Spec.Decreases(() => n);
                        n--;
                        steps++;
                    }
                    while (n > 0);
                    return steps;
                }

                [Verify] public static int Both(int a, int b)
                {
                    Spec.Requires(a >= 0 && b >= 0 && a <= 1000000 && b <= 1000000);
                    Spec.Ensures((int r) => r == a + b);
                    var r = 0;
                    for (int i = 0; i < a; i++)
                    {
                        Spec.Invariant(() => i >= 0 && i <= a && r == i);
                        Spec.Decreases(() => (long)a - i);
                        r++;
                    }

                    for (int i = 0; i < b; i++)
                    {
                        Spec.Invariant(() => i >= 0 && i <= b && r == a + i);
                        Spec.Decreases(() => (long)b - i);
                        r++;
                    }

                    return r;
                }

                [Verify]
                public static long Sum(int count, int price)
                {
                    Spec.Requires(price >= 0 && price <= 1_000);
                    Spec.Throws<ArgumentOutOfRangeException>(count < 0);
                    Spec.Ensures((long r) => r >= count - 1L || price == 0);

                    if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
                    long sum = 0;
                    for (var i = 0; i < count; i++)
                    {
                        Spec.Invariant(() => i >= 0 && sum >= 0L && sum <= 1_000L * i && (price == 0 || sum >= i));
                        Spec.Decreases(() => (long)count - i);
                        sum += price;
                    }

                    return sum;
                }

                [Verify] public static int Limited(int n)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(n < 0);
                    Spec.Ensures((int r) => r == n);
                    if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
                    int i = 0;
                    while (true)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Decreases(() => (long)n - i);
                        if (i == n) break;
                        i++;
                    }

                    return i;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(6, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    private static string Series(string name, string start, string condition, string step, string invariant, string measure, string result, string add) => $$"""
            [Verify] public static int {{name}}(int n)
            {
                Spec.Requires(n >= 0 && n <= 1000);
                Spec.Ensures((int r) => r == {{result}});
                var sum = 0;
                for (var i = {{start}}; {{condition}}; {{step}})
                {
                    Spec.Invariant(() => {{invariant}});
                    Spec.Decreases(() => {{measure}});
                    sum += {{add}};
                }

                return sum;
            }

        """;

    // issue 428
    [TestMethod]
    public async Task SumsOfNumbersInARowAreProvenAgainstTheirFormula()
    {
        const string formula = "n * (n + 1) / 2";
        var (run, results, _, _) = await VerifyAsync(
            Series("Half", "1", "i <= n", "i++", "i >= 1 && i <= n + 1 && sum == (i - 1) * i / 2", "n - i + 1", formula, "i")
            + Series("Doubled", "1", "i <= n", "i++", "i >= 1 && i <= n + 1 && sum >= 0 && sum <= 1000000 && 2 * sum == (i - 1) * i", "n - i + 1", formula, "i")
            + Series("FromZero", "0", "i <= n", "i++", "i >= 0 && i <= n + 1 && sum == i * (i - 1) / 2", "n - i + 1", formula, "i")
            + Series("Down", "n", "i > 0", "i--", "i >= 0 && i <= n && sum == (n * (n + 1) - i * (i + 1)) / 2", "i", formula, "i")
            + Series("Odd", "0", "i < n", "i++", "i >= 0 && i <= n && sum == i * i", "n - i", "n * n", "2 * i + 1"));

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(5, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    // issue 428
    [TestMethod]
    public async Task ASumThatForgetsItsLastNumberIsRefuted()
    {
        var (run, results, _, _) = await VerifyAsync(
            Series("Short", "1", "i < n", "i++", "i >= 1 && i <= n + 1 && sum == (i - 1) * i / 2", "n - i + 1", "n * (n + 1) / 2", "i"));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.Refuted, results["Short"].Code, run.ToString());
        StringAssert.Contains(run.Out, "Input (n = 1): the DLL returns 0");
    }

    [TestMethod]
    public async Task WrongCodeIsRefutedAndWrongClausesProveNothing()
    {
        static string Loop(string name, string start, string condition, string invariant, string measure, string step) => $$"""
                [Verify] public static int {{name}}(int n)
                {
                    Spec.Requires(n >= 0 && n <= 1000);
                    Spec.Ensures((int r) => r == n);
                    int i = {{start}};
                    while ({{condition}})
                    {
                        Spec.Invariant(() => {{invariant}});
                        Spec.Decreases(() => {{measure}});
                        {{step}}
                    }

                    return i;
                }

            """;
        var (run, results, _, _) = await VerifyAsync(Loop("Far", "0", "i <= n", "0 <= i && i <= n", "n - i", "i++;")
            + Loop("Weak", "0", "i < n", "0 <= i", "n - i", "i++;")
            + Loop("Late", "0", "i < n", "0 <= i && i < n", "n - i", "i++;")
            + Loop("Grows", "0", "i < n", "0 <= i && i <= n", "i", "i++;")
            + Loop("False", "0", "i < n", "i == 5", "n - i", "i++;"));

        Assert.AreEqual(Codes.Refuted, results["Far"].Code, "The search does not care about the clauses." + run);
        StringAssert.Contains(run.Out, "Input (n = 0): the DLL returns 1");
        foreach (var open in new[] { "Late", "Grows", "False" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
        }

        // issue 215
        StringAssert.Contains(results["False"].Reason, "not shown is that i == 5 in ");
        StringAssert.Contains(results["False"].Reason, " holds before the first pass of the loop in line ");
        StringAssert.Contains(results["Grows"].Reason, "not shown is that i in ");
        StringAssert.Contains(results["Grows"].Reason, " is smaller after each pass of the loop in line ");
        // issue 214
        var lines = run.Out.Split('\n').Select(l => l.TrimEnd()).ToList();
        StringAssert.EndsWith(lines.Single(l => l.Contains("Method False ", StringComparison.Ordinal)), " Both only help the proof; they do not change the rule.");
        Assert.DoesNotContain("Next step", lines.Single(l => l.Contains("Method Far ", StringComparison.Ordinal)), "The input is the next step.");
        Assert.AreEqual(ResultStatus.Proven, results["Weak"].Status, "That n - i is never negative says the rest." + run);
    }

    // issue 215
    [TestMethod]
    public async Task OpenConditionOfALoopIsNamedWithItsPlace()
    {
        static string Method(string name, string requires, string before, string invariant, string measure, string step, string ensures = "r == n", string parameters = "int n") => $$"""
                [Verify] public static int {{name}}({{parameters}})
                {
                    Spec.Requires(n >= 0 && n <= 1000 && {{requires}});
                    Spec.Ensures((int r) => {{ensures}});
                    int i = 0, sum = 0; {{before}}
                    while (i < n)
                    {
                        Spec.Invariant(() => {{invariant}});
                        Spec.Decreases(() => {{measure}});
                        {{step}}
                    }

                    return i + 0 * sum;
                }

            """;
        const string Range = "i >= 0 && i <= n";
        // The product is at most 46340 * 46340 and its quotient 46339. The automation knows no bound for the remainder of a square by 4, which is never 2.
        const string Hard = "if (a % 7 == 3) i = checked((int)((long)a * a % 4 / 2) * int.MaxValue + (int)((long)a * a % 4 / 2)); i = 0;";
        var source = Method("Start", "true", "", "i >= 1 && i <= n", "n - i", "i++;")
            + Method("Kept", "n % 2 == 0", "", Range, "n + 2 - i", "i += 2;")
            + Method("Falls", "true", "", Range, "n", "i++;")
            + Method("Bound", "n >= 1", "", Range, "n - i - 1", "i++;")
            + Method("Body", "n <= 100", "", Range, "n - i", "i++; sum = checked(sum + i);")
            + Method("Before", "a >= 0 && a <= 46340", Hard, Range, "n - i", "i++;", parameters: "int n, int a")
            + Method("Behind", "true", "", "i >= 0", "2 * n - i", "i++;")
            + Method("Good", "true", "", Range, "n - i", "i++;")
            + """
                [Verify] public static int Second(int n)
                {
                    Spec.Requires(n >= 0 && n <= 1000);
                    Spec.Ensures((int r) => r == n);
                    int i = 0;
                    while (i < n)
                    {
                        Spec.Invariant(() => i >= 0 && i <= n);
                        Spec.Decreases(() => n - i);
                        i++;
                    }

                    int j = 0;
                    while (j < n)
                    {
                        Spec.Invariant(() => j >= 0 && j <= n);
                        Spec.Decreases(() => j);
                        j++;
                    }

                    return j;
                }

            """;
        var (run, results, fixture, outDir) = await VerifyAsync(source);
        var code = File.ReadAllLines(Path.Combine(fixture.Directory, "Code.cs"));

        // The text, and the line in the source: that of the clause, or of the loop.
        void Names(string name, LoopPart part, string marker, string text)
        {
            var result = results[name];
            Assert.AreEqual(Codes.ProofOpen, result.Code, name + run);
            StringAssert.Contains(result.Reason, text, name);
            var head = Array.FindIndex(code, l => l.Contains(" " + name + "(", StringComparison.Ordinal));
            Assert.AreEqual(Array.FindLastIndex(code, Array.FindIndex(code, head, l => l.TrimEnd() == "    }"), l => l.Contains(marker, StringComparison.Ordinal)) + 1, result.SourceLine, name);
            var evidence = Directory.GetFiles(outDir, "evidence.json", SearchOption.AllDirectories).Select(f => EvidenceJson.Read<JobEvidence>(File.ReadAllText(f))).Single(e => e.Rule == result.Rule);
            Assert.AreEqual(part, evidence.Open!.OpenLoops!.Single().Part, name);
        }

        Names("Start", LoopPart.Start, "Spec.Invariant", "not shown is that i >= 1 && i <= n in ");
        Names("Kept", LoopPart.Kept, "Spec.Invariant", " keeps i >= 0 && i <= n in ");
        Names("Falls", LoopPart.Falls, "Spec.Decreases", "is smaller after each pass of the loop in line ");
        Names("Bound", LoopPart.Bound, "Spec.Decreases", "not shown is that n - i - 1 in ");
        Names("Body", LoopPart.Body, "while (", "the proof knows about the variables only what Spec.Invariant says");
        Names("Before", LoopPart.Before, "while (", "not shown is that the code before the loop in line ");
        Names("Second", LoopPart.Falls, "Spec.Decreases", "not shown is that j in ");

        Assert.AreEqual(Codes.ProofOpen, results["Behind"].Code, run.ToString());
        StringAssert.Contains(results["Behind"].Reason, "(int r) => r == n in ");
        StringAssert.Contains(results["Behind"].Reason, " from what Spec.Invariant says where the loop ends.");

        Assert.AreEqual(ResultStatus.Proven, results["Good"].Status, run.ToString());
        Assert.IsNull(Directory.GetFiles(outDir, "evidence.json", SearchOption.AllDirectories).Select(f => EvidenceJson.Read<JobEvidence>(File.ReadAllText(f))).Single(e => e.Rule == results["Good"].Rule).Open,
            "Nothing is asked about a proven rule.");
    }

    [TestMethod]
    public async Task EvidenceIsCheckedWithoutThePdbAndAnotherPlaceIsRejected()
    {
        var (run, results, fixture, outDir) = await VerifyAsync(Up);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var file = Directory.GetFiles(outDir, "evidence.json", SearchOption.AllDirectories).Single(f => File.ReadAllText(f).Contains(results["Up"].Rule, StringComparison.Ordinal));
        var evidence = EvidenceJson.Read<JobEvidence>(File.ReadAllText(file));
        Assert.HasCount(1, evidence.Loops!);

        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        File.WriteAllText(file, EvidenceJson.Write(evidence with { Loops = [new LoopPlace(evidence.Loops![0].Head + 1, evidence.Loops[0].Slots)] }));
        var tampered = await fixture.RunAsync("check", outDir);
        Assert.AreNotEqual(0, tampered.ExitCode, tampered.ToString());
        StringAssert.Contains(tampered.Out + tampered.Error, Codes.StatementMismatch);
    }

    /// <summary>The same methods over an array, a list and a list behind the interface.</summary>
    private static string Over(string type, string length, string name) => $$"""
            [Verify] public static long Sum{{name}}({{type}} xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((long r) => r >= 0L && r <= 10L * xs.{{length}});
                var sum = 0L;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => sum >= 0L && sum <= 10L * passed);
                    if (x >= 0 && x <= 10) sum += x;
                }

                return sum;
            }

            [Verify] public static int Find{{name}}({{type}} xs, int wanted)
            {
                Spec.Throws<NullReferenceException>(xs == null);
                Spec.Ensures((int r) => r >= -1 && r < xs.{{length}});
                var at = 0;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => at == passed);
                    if (x == wanted) return at;
                    at++;
                }

                return -1;
            }

            [Verify] public static int Counted{{name}}({{type}} xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r == xs.{{length}});
                var n = 0;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => n == passed);
                    Spec.Decreases((int passed) => (long)xs.{{length}} - passed);
                    n++;
                }

                return n;
            }

            [Verify] public static long Above{{name}}({{type}} xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((long r) => r >= 0L && r <= 10L * xs.{{length}});
                var sum = 0L;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => sum >= 0L && sum <= 10L * passed);
                    if (x >= 0 && x <= 11) sum += x;
                }

                return sum;
            }

            [Verify] public static int Early{{name}}({{type}} xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r == xs.{{length}});
                var n = 0;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => n == passed + 1);
                    n++;
                }

                return n;
            }

        """;

    // issue 572
    [TestMethod]
    [DataRow("int[]", "Length", DisplayName = "array")]
    [DataRow("System.Collections.Generic.List<int>", "Count", DisplayName = "List")]
    [DataRow("System.Collections.Generic.IReadOnlyList<int>", "Count", DisplayName = "IReadOnlyList")]
    public async Task ForeachWithAnInvariantIsProvenAndAWrongRuleIsRefutedAtItsLine(string type, string length)
    {
        var (run, results, fixture, _) = await VerifyAsync(Over(type, length, ""));
        Assert.AreEqual(Codes.Refuted, results["Above"].Code, run.ToString());
        StringAssert.Contains(run.Out, "Input (xs = new", "The input has an entry of 11.");
        var code = File.ReadAllLines(Path.Combine(fixture.Directory, "Code.cs"));
        var head = Array.FindIndex(code, l => l.Contains(" Above(", StringComparison.Ordinal));
        var clause = Array.FindIndex(code, head, l => l.Contains("Spec.Ensures", StringComparison.Ordinal)) + 1;
        StringAssert.Contains(run.Out.Split('\n').Single(l => l.Contains("Method Above ", StringComparison.Ordinal)), string.Create(CultureInfo.InvariantCulture, $"Code.cs({clause},"));

        foreach (var name in new[] { "Sum", "Find", "Counted" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        Assert.AreEqual(Codes.ProofOpen, results["Early"].Code, "A wrong invariant proves nothing." + run);
        StringAssert.Contains(results["Early"].Reason, "not shown is that n == passed + 1 in ");
        StringAssert.Contains(results["Early"].Reason, " holds before the first pass of the loop in line ");
    }

    /// <summary>The first method shows that it is the change that is refused and not every foreach. No method may be proven to return: .NET throws.</summary>
    // issue 572
    [TestMethod]
    public async Task AListThatIsChangedInsideOfForeachIsNeverProvenToReturn()
    {
        static string Changing(string name, string change, string parameters = "System.Collections.Generic.List<int> xs", string requires = "xs != null && xs.Count >= 1") => $$"""
                [Verify] public static int {{name}}({{parameters}})
                {
                    Spec.Requires({{requires}});
                    Spec.Ensures((int r) => r == 0);
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => passed >= 0);
                        {{change}}
                    }

                    return 0;
                }

            """;
        var (run, results, _, _) = await VerifyAsync(Changing("Kept", "")
            + Changing("Adds", "xs.Add(x);")
            + Changing("Sets", "xs[0] = x;")
            + Changing("Clears", "xs.Clear();")
            + Changing("AddsAndRemoves", "xs.Add(x); xs.RemoveAt(xs.Count - 1);")
            + Changing("Calls", "Put(xs);")
            + Changing("UnderAnotherName", "ys.Add(x);", "System.Collections.Generic.List<int> xs, System.Collections.Generic.List<int> ys", "xs != null && xs.Count >= 1 && xs == ys")
            + "    private static void Put(System.Collections.Generic.List<int> list) => list.Add(1);\n");

        Assert.AreEqual(ResultStatus.Proven, results["Kept"].Status, run.ToString());
        foreach (var (name, result) in results.Where(r => r.Key != "Kept"))
        {
            Assert.IsTrue(result.Code is Codes.UnsupportedExtraction or Codes.Refuted, name + run);
        }
    }
}
