namespace Selvage.E2E.Tests;

/// <summary>Loops with <c>Spec.Invariant</c> and <c>Spec.Decreases</c>, with the real prover.</summary>
[TestClass]
public sealed class LoopRuleTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, Fixture Fixture, string Out)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Loops", $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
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

    /// <summary>The synthetic tokens for a foreach and an immutable array are distinct, also in a proof and a refutation.</summary>
    [TestMethod]
    public async Task ForeachAndAnImmutableArrayKeepTheirOwnMeanings()
    {
        var (run, results, _, _) = await VerifyAsync("""
            [Verify] public static int Good(List<int> xs, System.Collections.Immutable.ImmutableArray<int> frozen)
            {
                Spec.Requires(xs != null && !frozen.IsDefault);
                Spec.Ensures((int r) => r == frozen.Length);
                foreach (var x in xs) { Spec.Invariant((int passed) => passed >= 0); if (x < 0) return frozen.Length; }
                return frozen.Length;
            }
            [Verify] public static int Wrong(List<int> xs, System.Collections.Immutable.ImmutableArray<int> frozen)
            {
                Spec.Requires(xs != null && !frozen.IsDefault);
                Spec.Ensures((int r) => r == frozen.Length);
                foreach (var x in xs) { Spec.Invariant((int passed) => passed >= 0); if (x < 0) return frozen.Length + 1; }
                return frozen.Length + 1;
            }
            """);

        Assert.AreEqual(ResultStatus.Proven, results["Good"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Refuted, results["Wrong"].Status, run.ToString());
    }

    /// <summary>A query result cannot be assumed to have a fixed value across a later loop.</summary>
    [TestMethod]
    public async Task AQueryResultCarriedThroughALoopStaysOpen()
    {
        var (run, results, _, _) = await VerifyAsync("""
            [Verify] public static int QueryBeforeLoop(int[] xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r >= 0);
                var selected = xs.Where(x => x > 0).ToArray();
                var count = 0;
                for (var i = 0; i < selected.Length; i++)
                {
                    Spec.Invariant(() => i >= 0 && i <= selected.Length && count >= 0);
                    Spec.Decreases(() => selected.Length - i);
                    count++;
                }
                return count;
            }
            """);

        Assert.IsTrue(results["QueryBeforeLoop"].Status is ResultStatus.Unknown or ResultStatus.Unsupported, run.ToString());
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

    // Both and Sum have a limit for the number of rounds: the search for counterexamples runs them for many pairs of inputs, and with 2^31 rounds each it came close to
    // its time budget. The other loops have no limit.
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
                    Spec.Requires(price >= 0 && price <= 1_000 && count <= 1_000_000);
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

    private const string Orders = """
            public sealed class Order { public int Price; public bool Open; }

            public sealed class Basket { public System.Collections.Generic.List<Order> Lines = new(); public int[] Prices = new int[0]; }

            public sealed class Totals { public long Sum; public int Count; public Order? Last; }

        """;

    private const string Total = """
            [Verify] public static long Total(int[] xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((long r) => r >= int.MinValue * (long)xs.Length && r <= int.MaxValue * (long)xs.Length);
                long sum = 0;
                for (var i = 0; i < xs.Length; i++)
                {
                    Spec.Invariant(() => 0 <= i && i <= xs.Length && sum >= int.MinValue * (long)i && sum <= int.MaxValue * (long)i);
                    Spec.Decreases(() => (long)xs.Length - i);
                    sum += xs[i];
                }

                return sum;
            }

        """;

    // issue 580
    [TestMethod]
    public async Task ALoopReadsTheEntriesOfArraysAndLists()
    {
        var (run, results, _, _) = await VerifyAsync(Orders + Total + """
                [Verify] public static int Find(int[] xs, int key)
                {
                    Spec.Throws<ArgumentNullException>(xs == null);
                    Spec.Ensures((int r) => r >= -1 && r < xs.Length);
                    if (xs == null) throw new ArgumentNullException(nameof(xs));
                    for (var i = 0; i < xs.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.Length);
                        Spec.Decreases(() => (long)xs.Length - i);
                        if (xs[i] == key) return i;
                    }

                    return -1;
                }

                [Verify] public static int Backwards(byte[] xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r >= 0 && r <= 255);
                    var most = 0;
                    for (var i = xs.Length - 1; i >= 0; i--)
                    {
                        Spec.Invariant(() => i >= -1 && i < xs.Length && most >= 0 && most <= 255);
                        Spec.Decreases(() => i + 1L);
                        if (xs[i] > most) most = xs[i];
                    }

                    return most;
                }

                [Verify] public static int Open(System.Collections.Generic.List<Order?> orders)
                {
                    Spec.Requires(orders != null);
                    Spec.Ensures((int r) => 0 <= r && r <= orders.Count);
                    var open = 0;
                    for (var i = 0; i < orders.Count; i++)
                    {
                        Spec.Invariant(() => 0 <= open && open <= i && i <= orders.Count);
                        Spec.Decreases(() => (long)orders.Count - i);
                        var order = orders[i];
                        if (order != null && order.Open) open++;
                    }

                    return open;
                }

                [Verify] public static long Held(Basket basket)
                {
                    Spec.Requires(basket != null && basket.Prices != null);
                    Spec.Ensures((long r) => r >= 0 && r <= 100L * basket.Prices.Length);
                    var prices = basket.Prices;
                    long sum = 0;
                    for (var i = 0; i < prices.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= prices.Length && sum >= 0 && sum <= 100L * i);
                        Spec.Decreases(() => (long)prices.Length - i);
                        var price = prices[i];
                        if (price > 0) sum += price > 100 ? 100 : price;
                    }

                    return sum;
                }

                [Verify] public static Order? Dearest(Order?[] orders)
                {
                    Spec.Requires(orders != null);
                    Spec.Ensures((Order? r) => r == null || r.Price > 10);
                    Order? best = null;
                    for (var i = 0; i < orders.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= orders.Length && (best == null || best.Price > 10));
                        Spec.Decreases(() => (long)orders.Length - i);
                        var order = orders[i];
                        if (order != null && order.Price > 10 && (best == null || order.Price > best.Price)) best = order;
                    }

                    return best;
                }

                [Verify] public static long First(int[] xs, int n)
                {
                    Spec.Requires(xs != null && n >= 0);
                    Spec.Throws<IndexOutOfRangeException>(n > xs.Length);
                    Spec.Ensures((long r) => n > 0 || r == 0);
                    long sum = 0;
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n && i <= xs.Length && (n > 0 || sum == 0));
                        Spec.Decreases(() => (long)n - i);
                        sum += xs[i];
                    }

                    return sum;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(7, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    // issue 580
    [TestMethod]
    public async Task ALoopThatReadsOneEntryTooManyIsRefutedAndAWrongInvariantStaysOpen()
    {
        static string Variant(string name, params (string From, string To)[] changes)
            => changes.Aggregate(Total.Replace("long Total(", $"long {name}(", StringComparison.Ordinal), (text, c) => text.Contains(c.From, StringComparison.Ordinal)
                ? text.Replace(c.From, c.To, StringComparison.Ordinal) : throw new InvalidOperationException(c.From));
        var (run, results, _, _) = await VerifyAsync(Orders
            + Variant("TooFar", ("i < xs.Length; i++", "i <= xs.Length; i++"))
            + Variant("Wrong", ("r >= int.MinValue * (long)xs.Length &&", "r >= 0 &&"))
            + Variant("Negative", ("sum >= int.MinValue * (long)i", "sum >= 0"))
            + Variant("Short", ("i <= xs.Length &&", "i < xs.Length &&"))
            + """
                // Nothing says that the position is not negative.
                [Verify] public static int Outside(int[] xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r <= xs.Length);
                    for (var i = 0; i < xs.Length; i++)
                    {
                        Spec.Invariant(() => i <= xs.Length);
                        Spec.Decreases(() => (long)xs.Length - i);
                        if (xs[i] > 0) return i;
                    }

                    return 0;
                }

                // Every pass makes an object, so the heap has no shape that is the same in every pass.
                [Verify] public static int Fresh(int n)
                {
                    Spec.Requires(0 <= n && n <= 10);
                    Spec.Ensures((int r) => r == n);
                    var sum = 0;
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n && sum == i);
                        Spec.Decreases(() => (long)n - i);
                        var order = new Order { Price = 1 };
                        sum += order.Price;
                    }

                    return sum;
                }

                [Verify] public static bool Other(Order?[] orders)
                {
                    Spec.Requires(orders != null);
                    Spec.Ensures((bool r) => !r || orders.Length > 1);
                    Order? last = null;
                    for (var i = 0; i < orders.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= orders.Length && last == null);
                        Spec.Decreases(() => (long)orders.Length - i);
                        last = orders[i];
                    }

                    return last != null && orders.Length > 1;
                }
            """);

        Assert.AreEqual(Codes.Refuted, results["TooFar"].Code, run.ToString());
        StringAssert.Contains(run.Out, "IndexOutOfRangeException");
        Assert.AreEqual(Codes.Refuted, results["Wrong"].Code, run.ToString());
        foreach (var open in new[] { "Negative", "Outside", "Short", "Fresh", "Other" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
        }

        // The part of the loop is named as for a loop that only calculates.
        StringAssert.Contains(results["Negative"].Reason, " keeps 0 <= i && i <= xs.Length && sum >= 0 && ");
        StringAssert.Contains(results["Fresh"].Reason, " keeps 0 <= i && i <= n && sum == i ");
        StringAssert.Contains(results["Short"].Reason, " holds before the first pass of the loop in line ");
    }

    private const string Collect = """
            [Verify] public static Totals Collect(Order[] orders)
            {
                Spec.Requires(orders != null);
                Spec.Ensures((Totals r) => r != null && 0 <= r.Count && r.Count <= orders.Length && r.Sum <= 100L * r.Count);
                var totals = new Totals();
                for (var i = 0; i < orders.Length; i++)
                {
                    Spec.Invariant(() => 0 <= i && i <= orders.Length && 0 <= totals.Count && totals.Count <= i && -2147483648L * totals.Count <= totals.Sum && totals.Sum <= 100L * totals.Count);
                    Spec.Decreases(() => (long)orders.Length - i);
                    var order = orders[i];
                    if (order == null || order.Price > 100) continue;
                    totals.Sum += order.Price;
                    totals.Count++;
                    totals.Last = order;
                }

                return totals;
            }

        """;

    // issue 580
    [TestMethod]
    public async Task ALoopWritesToWhatTheMethodHasMadeAndNothingElseChanges()
    {
        var (run, results, _, _) = await VerifyAsync(Orders + Collect + """
                [Verify] public static int[] Signs(int[] xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int[] r) => r != null && r.Length == 2 && r[0] >= 0 && r[1] >= 0 && (long)r[0] + r[1] <= xs.Length);
                    var signs = new int[2];
                    for (var i = 0; i < xs.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.Length && signs[0] >= 0 && signs[1] >= 0 && (long)signs[0] + signs[1] <= i);
                        Spec.Decreases(() => (long)xs.Length - i);
                        if (xs[i] < 0) signs[0] = signs[0] + 1;
                        else if (xs[i] > 0) signs[1] = signs[1] + 1;
                    }

                    return signs;
                }

                [Verify] public static int Untouched(Order order, int n)
                {
                    Spec.Requires(order != null && 0 <= n && n <= 100);
                    Spec.Ensures((int r) => r == n && order.Price == Spec.Old(order.Price));
                    var totals = new Totals();
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n && totals.Count == i);
                        Spec.Decreases(() => (long)n - i);
                        totals.Count++;
                        totals.Last = order;
                    }

                    return totals.Count;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(3, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    // issue 580
    [TestMethod]
    public async Task ALoopThatChangesAnObjectOfTheCallerIsNotProven()
    {
        var (run, results, _, _) = await VerifyAsync(Orders + Collect.Replace("totals.Count++;", "totals.Count += 2;", StringComparison.Ordinal) + """
                [Verify] public static int Through(Order order, int n)
                {
                    Spec.Requires(order != null && 0 <= n && n <= 100);
                    Spec.Ensures((int r) => order.Price == Spec.Old(order.Price));
                    var totals = new Totals { Last = order };
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Decreases(() => (long)n - i);
                        totals.Last!.Price = 7;
                    }

                    return totals.Count;
                }

                [Verify] public static int Same(Order order, int n)
                {
                    Spec.Requires(order != null && 0 <= n && n <= 100);
                    Spec.Ensures((int r) => order.Price == Spec.Old(order.Price));
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Decreases(() => (long)n - i);
                        order.Price = order.Price;
                    }

                    return n;
                }
            """);

        Assert.AreEqual(Codes.Refuted, results["Collect"].Code, run.ToString());
        Assert.AreEqual(Codes.Refuted, results["Through"].Code, run.ToString());
        Assert.AreEqual(Codes.ProofOpen, results["Same"].Code, "Even a store that changes nothing is one the proof has no account of." + run);
    }

    /// <summary>The same method over an array and over a list.</summary>
    private static string OverBoth(string name, string method) => method.Replace("TYPE", "int[]", StringComparison.Ordinal).Replace("SIZE", "Length", StringComparison.Ordinal)
        + method.Replace($" {name}(", $" {name}OfList(", StringComparison.Ordinal).Replace("TYPE", "List<int>", StringComparison.Ordinal).Replace("SIZE", "Count", StringComparison.Ordinal);

    private const string Every = """
            [Verify] public static bool Every(TYPE xs, int most)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((bool r) => r == xs.All(x => x <= most));
                for (var i = 0; i < xs.SIZE; i++)
                {
                    Spec.Invariant(() => 0 <= i && i <= xs.SIZE && xs.Take(i).All(x => x <= most));
                    Spec.Decreases(() => (long)xs.SIZE - i);
                    if (xs[i] > most) return false;
                }

                return true;
            }
        """;

    private const string Largest = """
            [Verify] public static int Largest(TYPE xs)
            {
                Spec.Requires(xs != null && xs.SIZE > 0);
                Spec.Ensures((int r) => xs.All(x => x <= r) && xs.Any(x => x == r));
                var best = xs[0];
                for (var i = 1; i < xs.SIZE; i++)
                {
                    Spec.Invariant(() => 0 <= i && i <= xs.SIZE && xs.Take(i).All(x => x <= best) && xs.Take(i).Any(x => x == best));
                    Spec.Decreases(() => (long)xs.SIZE - i);
                    if (xs[i] > best) best = xs[i];
                }

                return best;
            }
        """;

    /// <summary>What "all entries so far" says helps in both directions: one more entry meets it, and so an entry before the bound does.</summary>
    [TestMethod] // issue 580
    public async Task ALoopComputesWhetherAllEntriesMeetACondition()
    {
        var (run, results, _, _) = await VerifyAsync(OverBoth("Every", Every) + OverBoth("Largest", Largest) + """
                public sealed class Line { public int Units; }
                public sealed class Limits { public int Max; }

                [Verify] public static bool AnyLine(Line[] lines, Limits limits)
                {
                    Spec.Requires(lines != null && limits != null);
                    Spec.Ensures((bool r) => r == lines.Any(x => x != null && x.Units > limits.Max));
                    var found = false;
                    for (var i = 0; i < lines.Length && !found; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= lines.Length && found == lines.Take(i).Any(x => x != null && x.Units > limits.Max));
                        Spec.Decreases(() => (long)lines.Length - i);
                        found = lines[i] != null && lines[i].Units > limits.Max;
                    }

                    return found;
                }

                [Verify] public static bool Backwards(int[] xs, int k)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((bool r) => r == xs.Any(x => x == k));
                    var n = xs.Length;
                    while (n > 0)
                    {
                        Spec.Invariant(() => 0 <= n && n <= xs.Length && xs.Any(x => x == k) == xs.Take(n).Any(x => x == k));
                        Spec.Decreases(() => n);
                        n--;
                        if (xs[n] == k) return true;
                    }

                    return false;
                }

                // What the precondition says about every entry is known in the loop and behind it.
                [Verify] public static int Last(int[] xs)
                {
                    Spec.Requires(xs != null && xs.All(x => x >= 0));
                    Spec.Ensures((int r) => r >= 0);
                    var last = 0;
                    for (var i = 0; i < xs.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && last >= 0);
                        Spec.Decreases(() => (long)xs.Length - i);
                        last = xs[i];
                    }

                    return last;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(7, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod] // issue 580
    public async Task AWrongRuleAboutAllEntriesIsRefutedAndAWrongInvariantLeavesItOpen()
    {
        var (run, results, _, _) = await VerifyAsync(
            OverBoth("SkipsFirst", Variant(Every, "SkipsFirst", "var i = 0", "var i = 1"))
            + OverBoth("SaysLess", Variant(Every, "SaysLess", "Take(i).All(x => x <= most)", "Take(i).All(x => x < most)"))
            + OverBoth("SaysNothing", Variant(Every, "SaysNothing", " && xs.Take(i).All(x => x <= most)", ""))
            + OverBoth("SaysAll", Variant(Every, "SaysAll", "Take(i).All", "All")));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "SkipsFirst", "SkipsFirstOfList" })
        {
            Assert.AreEqual(Codes.Refuted, results[name].Code, name + run);
            StringAssert.Contains(results[name].Reason, "xs = new");
            StringAssert.Contains(results[name].Reason, "r == xs.All(x => x <= most)");
        }

        foreach (var (name, said) in new[] { ("SaysLess", "keeps"), ("SaysNothing", "where the loop ends"), ("SaysAll", "before the first pass") })
        {
            foreach (var open in new[] { name, name + "OfList" })
            {
                Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
                StringAssert.Contains(results[open].Reason, said);
            }
        }
    }

    private const string Positive = """
            [Verify] public static int Positive(TYPE xs)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r == xs.Count(x => x > 0));
                var n = 0;
                for (var i = 0; i < xs.SIZE; i++)
                {
                    Spec.Invariant(() => 0 <= i && i <= xs.SIZE && n == xs.Take(i).Count(x => x > 0));
                    Spec.Decreases(() => (long)xs.SIZE - i);
                    if (xs[i] > 0) n++;
                }

                return n;
            }
        """;

    /// <summary>A loop that counts is the same as <c>Count</c>: the number of the entries so far grows by one exactly if the next one meets the condition, and at the end it is the number of all.</summary>
    [TestMethod] // issues 568 and 580
    public async Task ALoopCountsTheEntriesThatMeetACondition()
    {
        var (run, results, _, _) = await VerifyAsync(OverBoth("Positive", Positive) + """
                public sealed class Line { public int Units; }
                public sealed class Limits { public int Max; }

                [Verify] public static int Large(Line[] lines, Limits limits)
                {
                    Spec.Requires(lines != null && limits != null);
                    Spec.Ensures((int r) => r == lines.Count(x => x != null && x.Units > limits.Max));
                    var n = 0;
                    for (var i = 0; i < lines.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= lines.Length && n == lines.Take(i).Count(x => x != null && x.Units > limits.Max));
                        Spec.Decreases(() => (long)lines.Length - i);
                        var line = lines[i];
                        if (line != null && line.Units > limits.Max) n++;
                    }

                    return n;
                }

                [Verify] public static int Backwards(List<int> xs, int k)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r == xs.Count(x => x == k));
                    var (i, n) = (xs.Count, 0);
                    while (i > 0)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.Count && n + xs.Take(i).Count(x => x == k) == xs.Count(x => x == k));
                        Spec.Decreases(() => i);
                        i--;
                        if (xs[i] == k) n++;
                    }

                    return n;
                }

                // A limit for the number, and two numbers side by side.
                [Verify] public static int More(int[] xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0) - xs.Count(x => x < 0) && r <= xs.Length);
                    var (up, down) = (0, 0);
                    for (var i = 0; i < xs.Length; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.Length && up == xs.Take(i).Count(x => x > 0));
                        Spec.Invariant(() => down == xs.Take(i).Count(x => x < 0));
                        Spec.Decreases(() => (long)xs.Length - i);
                        if (xs[i] > 0) up++; else if (xs[i] < 0) down++;
                    }

                    return up - down;
                }

                // The same with foreach (issue 572).
                [Verify] public static int Each(int[] xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0));
                    var n = 0;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => n == xs.Take(passed).Count(y => y > 0));
                        if (x > 0) n++;
                    }

                    return n;
                }

                [Verify] public static int EachOfList(List<int> xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0));
                    var n = 0;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => n == xs.Take(passed).Count(y => y > 0));
                        if (x > 0) n++;
                    }

                    return n;
                }

                [Verify] public static int EachBehind(IReadOnlyList<int> xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0));
                    var n = 0;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => n == xs.Take(passed).Count(y => y > 0));
                        if (x > 0) n++;
                    }

                    return n;
                }

                // The first k entries, without a loop: what is known of a number is that it is between 0 and k.
                [Verify] public static int Bound(int[] xs, int k)
                {
                    Spec.Requires(xs != null && k >= 0);
                    Spec.Ensures((int r) => xs.Take(k).Count(x => x > 0) <= r && xs.Take(k).Count(x => x > 0) >= 0);
                    return k;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(9, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod] // issues 568 and 580
    public async Task AWrongNumberIsRefutedAndAWrongInvariantAboutItLeavesTheRuleOpen()
    {
        var (run, results, _, _) = await VerifyAsync(
            OverBoth("SkipsOne", Variant(Positive, "SkipsOne", "var i = 0", "var i = 1"))
            + OverBoth("CountsZero", Variant(Positive, "CountsZero", "if (xs[i] > 0)", "if (xs[i] >= 0)"))
            + OverBoth("StopsEarly", Variant(Positive, "StopsEarly", "return n;", "return n > 1 ? 1 : n;"))
            + OverBoth("SaysLess", Variant(Positive, "SaysLess", "Take(i).Count(x => x > 0)", "Take(i).Count(x => x > 1)"))
            + OverBoth("SaysNothing", Variant(Positive, "SaysNothing", " && n == xs.Take(i).Count(x => x > 0)", ""))
            + OverBoth("SaysAll", Variant(Positive, "SaysAll", "xs.Take(i).Count", "xs.Count")));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "SkipsOne", "CountsZero", "StopsEarly" })
        {
            foreach (var wrong in new[] { name, name + "OfList" })
            {
                Assert.AreEqual(Codes.Refuted, results[wrong].Code, wrong + run);
                StringAssert.Contains(results[wrong].Reason, "xs = new");
                StringAssert.Contains(results[wrong].Reason, "r == xs.Count(x => x > 0)");
            }
        }

        foreach (var (name, said) in new[] { ("SaysLess", "keeps"), ("SaysNothing", "where the loop ends"), ("SaysAll", "before the first pass") })
        {
            foreach (var open in new[] { name, name + "OfList" })
            {
                Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
                StringAssert.Contains(results[open].Reason, said);
            }
        }
    }

    /// <summary>The loop of a search has no invariant, and its theorem is for a rule without clauses at loops. So nothing is claimed here, and a wrong rule is refuted all the same.</summary>
    [TestMethod] // issues 568 and 580
    public async Task ASearchInAMethodWithAnInvariantLeavesTheRuleOpen()
    {
        const string search = """
                [Verify] public static int Before(int[] xs, int k)
                {
                    Spec.Requires(xs != null && k >= 0 && k <= 1000);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0));
                    var n = xs.Count(x => x > 0);
                    for (var i = 0; i < k; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= k);
                        Spec.Decreases(() => k - i);
                    }

                    return n;
                }

                [Verify] public static int Inside(int[] xs, int k)
                {
                    Spec.Requires(xs != null && k >= 0 && k <= 1000);
                    Spec.Ensures((int r) => r >= 0);
                    var n = 0;
                    for (var i = 0; i < k; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= k && n >= 0);
                        Spec.Decreases(() => k - i);
                        n = xs.Count(x => x > 0);
                    }

                    return n;
                }

                [Verify] public static int InsideEach(List<int> xs)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => r >= 0);
                    var n = 0;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => n >= 0);
                        n = xs.Count(y => y > 0);
                    }

                    return n;
                }

                [Verify] public static int FirstInside(List<int> xs, int k)
                {
                    Spec.Requires(xs != null && k >= 0 && k <= 1000);
                    Spec.Ensures((int r) => r >= 0);
                    var n = 0;
                    for (var i = 0; i < k; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= k && n >= 0);
                        Spec.Decreases(() => k - i);
                        n = xs.FirstOrDefault(x => x > 0);
                    }

                    return n;
                }
            """;
        var (run, results, _, _) = await VerifyAsync(search + search.Replace("Before(", "BeforeWrong(", StringComparison.Ordinal).Replace("Inside(", "InsideWrong(", StringComparison.Ordinal).Replace("Each(", "EachWrong(", StringComparison.Ordinal).Replace("return n;", "return n - 1;", StringComparison.Ordinal));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(8, results);
        foreach (var name in new[] { "Before", "Inside", "InsideEach", "FirstInside" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[name].Code, name + run);
            Assert.AreEqual(Codes.Refuted, results[name + "Wrong"].Code, name + run);
        }
    }

    /// <summary>An entry at a position beside a condition for all entries or their number. With a search in the method such a rule stays open.</summary>
    [TestMethod] // issues 568 and 580
    public async Task AnEntryAtAPositionStandsBesideANumberOfEntries()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Here(int[] xs, int i)
                {
                    Spec.Requires(xs != null && i >= 0 && i < xs.Length);
                    Spec.Ensures((int r) => r == xs[i] && xs.Count(x => x > 0) <= xs.Length);
                    return xs[i];
                }

                [Verify] public static int OneOfAll(List<int> xs, int i)
                {
                    Spec.Requires(xs != null && i >= 0 && i < xs.Count && xs.All(x => x > 0));
                    Spec.Ensures((int r) => r == xs[i] && r > 0);
                    return xs[i];
                }

                [Verify] public static int OneOfAllWrong(List<int> xs, int i)
                {
                    Spec.Requires(xs != null && i >= 0 && i < xs.Count && xs.All(x => x > 0));
                    Spec.Ensures((int r) => r == xs[i] && r > 1);
                    return xs[i];
                }

                [Verify] public static int Sought(int[] xs, int i)
                {
                    Spec.Requires(xs != null && i >= 0 && i < xs.Length && xs[i] > 0);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0) + xs[i]);
                    return unchecked(xs.Count(x => x > 0) + xs[i]);
                }

                [Verify] public static int SoughtWrong(int[] xs, int i)
                {
                    Spec.Requires(xs != null && i >= 0 && i < xs.Length && xs[i] > 0);
                    Spec.Ensures((int r) => r == xs.Count(x => x > 0) + xs[i]);
                    return unchecked(xs.Count(x => x >= 0) + xs[i]);
                }
            """);
        Assert.AreEqual(Codes.Refuted, results["SoughtWrong"].Code, run.ToString());
        Assert.AreEqual(Codes.Refuted, results["OneOfAllWrong"].Code, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["Here"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["OneOfAll"].Status, run.ToString());
        Assert.AreEqual(Codes.ProofOpen, results["Sought"].Code, run.ToString());
    }

    private const string First = """
            [Verify] public static int First(TYPE xs, int k)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r >= -1 && r < xs.SIZE);
                Spec.Ensures((int r) => r == -1 || xs[r] == k);
                Spec.Ensures((int r) => xs.Take(r).All(x => x != k));
                Spec.Ensures((int r) => r != -1 || xs.All(x => x != k));
                for (var i = 0; i < xs.SIZE; i++)
                {
                    Spec.Invariant(() => 0 <= i && i <= xs.SIZE && xs.Take(i).All(x => x != k));
                    Spec.Decreases(() => (long)xs.SIZE - i);
                    if (xs[i] == k) return i;
                }

                return -1;
            }
        """;

    /// <summary>None before it meets the condition, the entry returned does, and -1 only if none does; also with objects, and with the position in a variable.</summary>
    [TestMethod] // issue 580
    public async Task ASearchReturnsTheFirstEntryThatMeetsACondition()
    {
        const string line = """
                [Verify] public static int FirstLine(TYPE lines, int least)
                {
                    Spec.Requires(lines != null);
                    Spec.Ensures((int r) => r >= -1 && r < lines.SIZE);
                    Spec.Ensures((int r) => r == -1 || (lines[r] != null && lines[r].Units > least));
                    Spec.Ensures((int r) => lines.Take(r).All(x => x == null || x.Units <= least));
                    Spec.Ensures((int r) => r != -1 || lines.All(x => x == null || x.Units <= least));
                    for (var i = 0; i < lines.SIZE; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= lines.SIZE && lines.Take(i).All(x => x == null || x.Units <= least));
                        Spec.Decreases(() => (long)lines.SIZE - i);
                        var line = lines[i];
                        if (line != null && line.Units > least) return i;
                    }

                    return -1;
                }
            """;
        const string largest = """
                [Verify] public static int WhereLargest(TYPE xs)
                {
                    Spec.Requires(xs != null && xs.SIZE > 0);
                    Spec.Ensures((int r) => r >= 0 && r < xs.SIZE && xs[r] >= xs[0]);
                    var best = 0;
                    for (var i = 1; i < xs.SIZE; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.SIZE && 0 <= best && best < xs.SIZE && xs[best] >= xs[0]);
                        Spec.Decreases(() => (long)xs.SIZE - i);
                        if (xs[i] > xs[best]) best = i;
                    }

                    return best;
                }
            """;
        var (run, results, _, _) = await VerifyAsync("    public sealed class Line { public int Units; }\n" + OverBoth("First", First) + OverBoth("WhereLargest", largest)
            + OverBoth("FirstLine", line.Replace("TYPE", "Line[]", StringComparison.Ordinal)).Replace("FirstLineOfList(Line[]", "FirstLineOfList(List<Line>", StringComparison.Ordinal));

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(6, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod] // issue 580
    public async Task AWrongSearchIsRefutedAtTheClauseAndAWrongInvariantLeavesItOpen()
    {
        var (run, results, _, _) = await VerifyAsync(
            OverBoth("Another", Variant(First, "Another", "xs[i] == k", "xs[i] >= k"))
            + OverBoth("NotTheFirst", Variant(First, "NotTheFirst", "return i;", "return xs.SIZE > i + 1 && xs[i + 1] == k ? i + 1 : i;"))
            + OverBoth("GivesUp", Variant(First, "GivesUp", "if (xs[i] == k)", "if (i == 2) break;\n                    if (xs[i] == k)"))
            + OverBoth("SaysOther", Variant(First, "SaysOther", "Take(i).All(x => x != k)", "Take(i).All(x => x == k)")));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var (name, clause) in new[] { ("Another", "r == -1 || xs[r] == k"), ("NotTheFirst", "xs.Take(r).All(x => x != k)"), ("GivesUp", "r != -1 || xs.All(x => x != k)") })
        {
            foreach (var wrong in new[] { name, name + "OfList" })
            {
                Assert.AreEqual(Codes.Refuted, results[wrong].Code, wrong + run);
                StringAssert.Contains(results[wrong].Reason, "xs = new");
                StringAssert.Contains(results[wrong].Reason, "(int r) => " + clause);
            }
        }

        foreach (var open in new[] { "SaysOther", "SaysOtherOfList" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
            StringAssert.Contains(results[open].Reason, "xs.Take(i).All(x => x == k)");
        }
    }

    private static string Variant(string text, string name, string from, string to)
    {
        var own = text[(text.IndexOf("static ", StringComparison.Ordinal) + 7)..text.IndexOf('(', StringComparison.Ordinal)].Split(' ')[1];
        return text.Contains(from, StringComparison.Ordinal) ? text.Replace($" {own}(", $" {name}(", StringComparison.Ordinal).Replace(from, to, StringComparison.Ordinal) : throw new InvalidOperationException(from);
    }

    /// <summary>At a loop every object of the caller has to be as it was before the call, also for a clause that says nothing about it. One that the method made can be changed before.</summary>
    [TestMethod] // issue 580
    public async Task AChangeToAnObjectOfTheCallerBeforeALoopLeavesTheRuleOpen()
    {
        static string Every(string name, string parameters, string before, string after) => $$"""
                [Verify] public static bool {{name}}(int[] xs{{parameters}})
                {
                    Spec.Requires(xs != null{{(parameters == "" ? "" : " && box != null")}});
                    Spec.Ensures((bool r) => r == xs.All(x => x > 0));
                    {{before}}
                    var every = true;
                    for (var i = 0; i < xs.Length && every; i++)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.Length && every == xs.Take(i).All(x => x > 0));
                        Spec.Decreases(() => (long)xs.Length - i);
                        if (xs[i] <= 0) every = false;
                    }

                    {{after}}
                    return every;
                }
            """;
        // issue 572: the same with foreach.
        static string Each(string name, string before, string pass, string after) => $$"""
                [Verify] public static bool {{name}}(List<int> xs, Box box)
                {
                    Spec.Requires(xs != null && box != null);
                    Spec.Ensures((bool r) => r == xs.All(x => x > 0));
                    {{before}}
                    var every = true;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => every == xs.Take(passed).All(y => y > 0));
                        if (x <= 0) every = false;
                        {{pass}}
                    }

                    {{after}}
                    return every;
                }
            """;
        var (run, results, _, _) = await VerifyAsync("""
                public sealed class Box { public int N; }

                [Verify] public static int Counted(Box box, int n)
                {
                    Spec.Requires(box != null && n >= 0 && n <= 1000);
                    Spec.Ensures((int r) => r == n);
                    box.N = 1;
                    var i = 0;
                    while (i < n) { Spec.Invariant(() => 0 <= i && i <= n); Spec.Decreases(() => (long)n - i); i++; }
                    return i;
                }

                [Verify] public static int CountedFirst(Box box, int n)
                {
                    Spec.Requires(box != null && n >= 0 && n <= 1000);
                    Spec.Ensures((int r) => r == n && box.N == 1);
                    var i = 0;
                    while (i < n) { Spec.Invariant(() => 0 <= i && i <= n); Spec.Decreases(() => (long)n - i); i++; }
                    box.N = 1;
                    return i;
                }

            """ + Every("OfTheCaller", ", Box box", "box.N = 1;", "") + Every("OfItsOwn", "", "var box = new Box(); box.N = 1;", "")
            + Each("EachAfter", "box.N = 1;", "", "") + Each("EachInside", "", "box.N = x;", "") + Each("EachFirst", "", "", "box.N = 1;") + Each("EachOfItsOwn", "var own = new Box(); own.N = 1;", "own.N = x;", ""));

        foreach (var open in new[] { "Counted", "OfTheCaller", "EachAfter", "EachInside" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
        }

        foreach (var proven in new[] { "CountedFirst", "OfItsOwn" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[proven].Status, proven + run);
        }
    }

    /// <summary>A position that a parameter or a field says, also where the method changes the field: each clause says which one it means.</summary>
    [TestMethod] // issue 580
    public async Task AnEntryAtAPositionIsReadBeforeOrAfterTheCallAsTheClauseSays()
    {
        var (run, results, _, _) = await VerifyAsync("""
                public sealed class Cursor { public int At; }

                [Verify] public static int Read(List<int> xs, int k)
                {
                    Spec.Requires(xs != null && k >= 0 && k < xs.Count && xs[k] > 0);
                    Spec.Ensures((int r) => r == xs[k] && r > 0);
                    return xs[k];
                }

                [Verify] public static int Next(int[] xs, Cursor cursor)
                {
                    Spec.Requires(xs != null && cursor != null && cursor.At >= 0 && cursor.At < xs.Length - 1);
                    Spec.Ensures((int r) => r == xs[cursor.At] && xs[Spec.Old(cursor.At)] == Spec.Old(xs[cursor.At]));
                    cursor.At = cursor.At + 1;
                    return xs[cursor.At];
                }

                [Verify] public static int Stays(int[] xs, Cursor cursor)
                {
                    Spec.Requires(xs != null && cursor != null && cursor.At >= 0 && cursor.At < xs.Length - 1);
                    Spec.Ensures((int r) => r == Spec.Old(xs[cursor.At]));
                    cursor.At = cursor.At + 1;
                    return xs[cursor.At];
                }

                [Verify] public static int Beyond(int[] xs, int k)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((int r) => xs[k] == r);
                    return k >= 0 && k < xs.Length ? xs[k] : 0;
                }

                // A rule without a loop can count the entries before a number as well.
                [Verify] public static bool Head(int[] xs, int k)
                {
                    Spec.Requires(xs != null);
                    Spec.Ensures((bool r) => !r || xs.Take(k).All(x => x == 7));
                    return k <= 0 || (k == 1 && xs.Length >= 1 && xs[0] == 7);
                }

                [Verify] public static int Checked(int[] xs)
                {
                    Spec.Throws<ArgumentNullException>(xs == null);
                    Spec.Ensures((int r) => xs.Take(r).All(x => x != 0) && r >= 0);
                    if (xs == null) throw new ArgumentNullException(nameof(xs));
                    var i = 0;
                    while (i < xs.Length && xs[i] != 0)
                    {
                        Spec.Invariant(() => 0 <= i && i <= xs.Length && xs.Take(i).All(x => x != 0));
                        Spec.Decreases(() => (long)xs.Length - i);
                        i++;
                    }

                    return i;
                }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "Read", "Next", "Head", "Checked" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        Assert.AreEqual(Codes.Refuted, results["Stays"].Code, run.ToString());
        StringAssert.Contains(results["Stays"].Reason, "cursor.At = 0");
        Assert.AreEqual(Codes.Refuted, results["Beyond"].Code, "A clause without a value does not count as true." + run);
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
        new RuleEvidence(outDir, results["Up"].Rule).IsRejected(tampered, Codes.StatementMismatch);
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

    /// <summary>The same method with <c>foreach</c> over each of the three.</summary>
    private static string OverAll(string name, string method)
        => string.Concat(new[] { ("", "int[]", "Length"), ("OfList", "List<int>", "Count"), ("OfInterface", "IReadOnlyList<int>", "Count") }.Select(t => method
            .Replace($" {name}(", $" {name}{t.Item1}(", StringComparison.Ordinal).Replace("TYPE", t.Item2, StringComparison.Ordinal).Replace("SIZE", t.Item3, StringComparison.Ordinal)));

    private static string[] OfAll(string name) => [name, name + "OfList", name + "OfInterface"];

    private const string Each = """
            [Verify] public static bool Each(TYPE xs, int most)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((bool r) => r == xs.All(x => x <= most));
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => xs.Take(passed).All(y => y <= most));
                    if (x > most) return false;
                }

                return true;
            }

        """;

    private const string Some = """
            [Verify] public static bool Some(TYPE xs, int wanted)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((bool r) => r == xs.Any(x => x == wanted));
                var found = false;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => found == xs.Take(passed).Any(y => y == wanted));
                    if (x == wanted) found = true;
                }

                return found;
            }

        """;

    private const string Above = """
            [Verify] public static int Above(TYPE xs, int least, int other)
            {
                Spec.Requires(xs != null && other <= least);
                Spec.Ensures((int r) => r == other || (r > least && xs.Any(x => x == r)));
                Spec.Ensures((int r) => r != other || xs.All(x => x <= least));
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => xs.Take(passed).All(y => y <= least));
                    if (x > least) return x;
                }

                return other;
            }

        """;

    private const string Where = """
            [Verify] public static int Where(TYPE xs, int k)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r >= -1 && r < xs.SIZE);
                Spec.Ensures((int r) => r == -1 || xs[r] == k);
                Spec.Ensures((int r) => xs.Take(r).All(x => x != k));
                Spec.Ensures((int r) => r != -1 || xs.All(x => x != k));
                var at = 0;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => at == passed && xs.Take(passed).All(y => y != k));
                    if (x == k) return at;
                    at++;
                }

                return -1;
            }

        """;

    private const string Most = """
            [Verify] public static int Most(TYPE xs)
            {
                Spec.Requires(xs != null && xs.SIZE > 0);
                Spec.Ensures((int r) => xs.All(x => x <= r) && xs.Any(x => x == r));
                var best = xs[0];
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => xs.Take(passed).All(y => y <= best) && xs.Any(y => y == best));
                    if (x > best) best = x;
                }

                return best;
            }

        """;

    private const string Count = """
            [Verify] public static int Count(TYPE xs, int least)
            {
                Spec.Requires(xs != null);
                Spec.Ensures((int r) => r >= 0 && r <= xs.SIZE);
                Spec.Ensures((int r) => (r == 0) == xs.All(x => x <= least));
                var n = 0;
                foreach (var x in xs)
                {
                    Spec.Invariant((int passed) => n >= 0 && n <= passed && (n == 0) == xs.Take(passed).All(y => y <= least));
                    if (x > least) n++;
                }

                return n;
            }

        """;

    /// <summary>The number of entries gone through cuts the array or the list, and the entry of the pass is the next one.</summary>
    [TestMethod] // issue 572
    public async Task AForeachSaysWhatHoldsForTheEntriesGoneThrough()
    {
        var (run, results, _, _) = await VerifyAsync(OverAll("Each", Each) + OverAll("Some", Some) + OverAll("Above", Above) + OverAll("Where", Where) + OverAll("Most", Most) + OverAll("Count", Count));

        Assert.HasCount(18, results, run.ToString());
        foreach (var (name, result) in results)
        {
            Assert.AreEqual(ResultStatus.Proven, result.Status, name + run);
        }

        Assert.AreEqual(0, run.ExitCode, run.ToString());
    }

    [TestMethod] // issue 572
    public async Task AWrongRuleAboutTheEntriesOfAForeachIsRefutedAtItsLine()
    {
        var (run, results, fixture, _) = await VerifyAsync(
            OverAll("Loose", Variant(Each, "Loose", "if (x > most)", "if (x > most + 1L)"))
            + OverAll("Last", Variant(Some, "Last", "if (x == wanted) found = true", "found = x == wanted"))
            + OverAll("Equal", Variant(Above, "Equal", "if (x > least)", "if (x >= least)"))
            + OverAll("Later", Variant(Where, "Later", "if (x == k) return at", "if (x == k && at != 1) return at"))
            + OverAll("Least", Variant(Most, "Least", "if (x > best)", "if (x < best)"))
            + OverAll("Once", Variant(Count, "Once", "n++", "n += 2")));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var code = File.ReadAllLines(Path.Combine(fixture.Directory, "Code.cs"));
        foreach (var (name, clauses) in new[]
        {
            ("Loose", new[] { "r == xs.All(x => x <= most)" }), ("Last", ["r == xs.Any(x => x == wanted)"]), ("Equal", ["r == other || (r > least && xs.Any(x => x == r))", "r != other || xs.All(x => x <= least)"]),
            ("Later", ["r == -1 || xs[r] == k", "xs.Take(r).All(x => x != k)", "r != -1 || xs.All(x => x != k)"]), ("Least", ["xs.All(x => x <= r) && xs.Any(x => x == r)"]), ("Once", ["r >= 0 && r <= xs."]),
        })
        {
            foreach (var wrong in OfAll(name))
            {
                Assert.AreEqual(Codes.Refuted, results[wrong].Code, wrong + run);
                StringAssert.Contains(results[wrong].Reason, "xs = new");
                var head = Array.FindIndex(code, l => l.Contains($" {wrong}(", StringComparison.Ordinal));
                var lines = clauses.Select(c => Array.FindIndex(code, head, l => l.Contains("=> " + c, StringComparison.Ordinal)) + 1);
                var said = run.Out.Split('\n').Single(l => l.Contains($"Method {wrong} ", StringComparison.Ordinal));
                Assert.Contains(l => said.Contains(string.Create(CultureInfo.InvariantCulture, $"Code.cs({l},"), StringComparison.Ordinal), lines, said);
            }
        }
    }

    [TestMethod] // issue 572
    public async Task AWrongInvariantAboutTheEntriesOfAForeachStaysOpen()
    {
        var (run, results, _, _) = await VerifyAsync(
            OverAll("SaysLess", Variant(Each, "SaysLess", "All(y => y <= most)", "All(y => y < most)"))
            + OverAll("SaysAll", Variant(Each, "SaysAll", "xs.Take(passed).All", "xs.All"))
            + OverAll("SaysNothing", Variant(Each, "SaysNothing", "xs.Take(passed).All(y => y <= most)", "passed >= 0"))
            + OverAll("SaysOther", Variant(Where, "SaysOther", "All(y => y != k)", "All(y => y == k)"))
            + OverAll("SaysNoPosition", Variant(Where, "SaysNoPosition", "at == passed", "at >= 0 && at <= passed")));

        foreach (var (name, said) in new[] { ("SaysLess", "keeps"), ("SaysAll", "before the first pass"), ("SaysNothing", "where the loop ends"), ("SaysOther", "xs.Take(passed).All(y => y == k)"), ("SaysNoPosition", "where the loop ends") })
        {
            foreach (var open in OfAll(name))
            {
                Assert.AreEqual(Codes.ProofOpen, results[open].Code, open + run);
                StringAssert.Contains(results[open].Reason, said, open);
            }
        }
    }

    /// <summary>Entries that are objects and can be null, a list in a field, a condition that holds for every entry before the call, and a rule that follows an exception.</summary>
    [TestMethod] // issue 572
    public async Task AForeachSaysWhatHoldsForObjectsGoneThrough()
    {
        const string heavy = """
                [Verify] public static bool Heavy(TYPE lines, Limits limits)
                {
                    Spec.Requires(lines != null && limits != null);
                    Spec.Ensures((bool r) => r == lines.Any(x => x != null && x.Units > limits.Max));
                    foreach (var line in lines)
                    {
                        Spec.Invariant((int passed) => !lines.Take(passed).Any(x => x != null && x.Units > limits.Max));
                        if (line != null && line.Units > limits.Max) return true;
                    }

                    return false;
                }

            """;
        string Lines(string name, string type) => heavy.Replace(" Heavy(", $" {name}(", StringComparison.Ordinal).Replace("TYPE", type, StringComparison.Ordinal);
        var (run, results, _, _) = await VerifyAsync(Lines("Heavy", "Line[]") + Lines("HeavyOfList", "List<Line>") + Lines("HeavyOfInterface", "IReadOnlyList<Line>") + """
                public sealed class Line { public int Units; }
                public sealed class Limits { public int Max; }

                [Verify] public static int Last(IReadOnlyList<int> xs)
                {
                    Spec.Requires(xs != null && xs.All(x => x >= 0));
                    Spec.Ensures((int r) => r >= 0);
                    var last = 0;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => last >= 0);
                        last = x;
                    }

                    return last;
                }

                [Verify] public static void Check(List<int> xs)
                {
                    Spec.Throws<ArgumentException>(xs.Any(x => x < 0));
                    Spec.Requires(xs != null);
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => xs.Take(passed).All(y => y >= 0));
                        if (x < 0) throw new ArgumentException();
                    }
                }
            """);

        Assert.HasCount(5, results, run.ToString());
        foreach (var (name, result) in results)
        {
            Assert.AreEqual(ResultStatus.Proven, result.Status, name + run);
        }
    }

    // issue 572
    [TestMethod]
    public async Task ForeachGoesOverStringsAndObjectsAndAListInAField()
    {
        static string Loop(string name, string parameters, string list, string test, string bound = "passed") => $$"""
                [Verify] public static int {{name}}({{parameters}})
                {
                    Spec.Requires({{list}} != null);
                    Spec.Ensures((int r) => r >= 0 && r <= {{list}}.Count);
                    var n = 0;
                    foreach (var x in {{list}})
                    {
                        Spec.Invariant((int passed) => n >= 0 && n <= {{bound}});
                        if ({{test}}) n++;
                    }

                    return n;
                }

            """;
        var (run, results, _, _) = await VerifyAsync("public sealed class Item { public int V; }\n public sealed class Basket { public System.Collections.Generic.List<Item> Items; }\n"
            + Loop("Named", "System.Collections.Generic.List<string> xs, string wanted", "xs", "x == wanted")
            + Loop("NamedBehind", "System.Collections.Generic.IReadOnlyList<string> xs, string wanted", "xs", "x == wanted")
            + Loop("Heavy", "System.Collections.Generic.List<Item> xs", "xs", "x != null && x.V > 10")
            + Loop("Field", "Basket basket", "basket.Items", "x != null && x.V > 10").Replace("Spec.Requires(basket.Items", "Spec.Requires(basket != null && basket.Items", StringComparison.Ordinal)
            + Loop("Missing", "System.Collections.Generic.List<Item> xs", "xs", "x.V > 10")
            + """
                [Verify] public static int Pairs(System.Collections.Generic.List<int> xs, System.Collections.Generic.List<int> ys)
                {
                    Spec.Requires(xs != null && ys != null);
                    Spec.Ensures((int r) => r == xs.Count + ys.Count);
                    var n = 0;
                    foreach (var x in xs)
                    {
                        Spec.Invariant((int passed) => n == passed);
                        n++;
                    }

                    foreach (var y in ys)
                    {
                        Spec.Invariant((int passed) => n == xs.Count + passed);
                        n++;
                    }

                    return n;
                }

            """);
        foreach (var name in new[] { "Named", "NamedBehind", "Heavy", "Field", "Pairs" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        Assert.AreNotEqual(ResultStatus.Proven, results["Missing"].Status, "An entry can be null." + run);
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
            // The condition of a search makes the list longer (issue 568).
            + Changing("AddsInACondition", "_ = ys.Count(y => { xs.Add(y); return y > 0; });", "System.Collections.Generic.List<int> xs, int[] ys", "xs != null && xs.Count >= 1 && ys != null && ys.Length > 0")
            + Changing("AddsInItsOwnCondition", "_ = xs.FirstOrDefault(y => { xs.Add(y); return y > 0; });")
            + "    private static void Put(System.Collections.Generic.List<int> list) => list.Add(1);\n");

        Assert.AreEqual(ResultStatus.Proven, results["Kept"].Status, run.ToString());
        Assert.HasCount(9, results);
        foreach (var (name, result) in results.Where(r => r.Key != "Kept"))
        {
            Assert.IsTrue(result.Code is Codes.UnsupportedExtraction or Codes.Refuted, name + run);
        }
    }

    /// <summary>A loop with an invariant in a method that takes or returns a tuple, and one over a list of tuples, whose entries <c>foreach</c> can take apart. That a tuple is not null is known for a list about whose entries a clause of the rule says something.</summary>
    [TestMethod]
    public async Task TuplesGoThroughLoopsWithAnInvariant() // issues 572, 579 and 580
    {
        var (run, results, _, _) = await VerifyAsync("""
            [Verify] public static (int Sum, int Seen) Returned(int[] xs) { Spec.Requires(xs != null); Spec.Ensures(((int Sum, int Seen) r) => r.Seen == xs.Length && r.Sum >= 0); var n = 0; for (var i = 0; i < xs.Length; i++) { Spec.Invariant(() => 0 <= i && i <= xs.Length && n == i); Spec.Decreases(() => (long)xs.Length - i); n++; } return (0, n); }
            [Verify] public static int Taken((int From, int To) t) { Spec.Requires(t.From == 0 && t.To >= 0); Spec.Ensures((int r) => r == t.To); var n = 0; while (n < t.To) { Spec.Invariant(() => 0 <= n && n <= t.To); Spec.Decreases(() => (long)t.To - n); n++; } return n; }
            [Verify] public static (int Count, bool Any) EachReturned(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures(((int Count, bool Any) r) => r.Count == xs.Count(x => x > 0) && r.Any == (r.Count > 0)); var n = 0; foreach (var x in xs) { Spec.Invariant((int passed) => n == xs.Take(passed).Count(y => y > 0)); if (x > 0) n++; } return (n, n > 0); }
            [Verify] public static bool EachOf(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.N > 0)); foreach (var x in xs) { Spec.Invariant((int passed) => xs.Take(passed).All(y => y.N > 0)); if (x.N <= 0) return false; } return true; }
            [Verify] public static bool EachApart(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.N > 0)); foreach (var (n, b) in xs) { Spec.Invariant((int passed) => xs.Take(passed).All(y => y.N > 0)); if (n <= 0) return false; } return true; }
            [Verify] public static int EachCounted(IReadOnlyList<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x.B)); var c = 0; foreach (var (n, b) in xs) { Spec.Invariant((int passed) => c == xs.Take(passed).Count(y => y.B)); if (b) c++; } return c; }
            [Verify] public static int Search(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= -1 && r < xs.Count && (r == -1 || xs[r].N > 3)); for (var i = 0; i < xs.Count; i++) { Spec.Invariant(() => 0 <= i && i <= xs.Count); Spec.Decreases(() => (long)xs.Count - i); if (xs[i].N > 3) return i; } return -1; }
            [Verify] public static int At(List<(int N, bool B)> xs, int k) { Spec.Requires(xs != null && k >= 0 && k < xs.Count); Spec.Ensures((int r) => r == xs[k].N); return xs[k].N; }
            [Verify] public static (int Sum, int Seen) ReturnedWrong(int[] xs) { Spec.Requires(xs != null); Spec.Ensures(((int Sum, int Seen) r) => r.Seen == xs.Length + 1); var n = 0; for (var i = 0; i < xs.Length; i++) { Spec.Invariant(() => 0 <= i && i <= xs.Length && n == i); Spec.Decreases(() => (long)xs.Length - i); n++; } return (0, n); }
            [Verify] public static bool EachApartWrong(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.N > 0)); foreach (var (n, b) in xs) { Spec.Invariant((int passed) => xs.Take(passed).All(y => y.N > 0)); if (n < 0) return false; } return true; }
            [Verify] public static int AtWrong(List<(int N, bool B)> xs, int k) { Spec.Requires(xs != null && k >= 0 && k < xs.Count); Spec.Ensures((int r) => r == xs[k].N + 1); return xs[k].N; }
            [Verify] public static int EachUnnamed(List<(int N, bool B)> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0); var c = 0; foreach (var (n, b) in xs) { Spec.Invariant((int passed) => c >= 0 && c <= passed); if (b) c++; } return c; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(12, results);
        foreach (var (name, result) in results)
        {
            Assert.AreEqual(name == "EachUnnamed" ? ResultStatus.Unknown : name.EndsWith("Wrong", StringComparison.Ordinal) ? ResultStatus.Refuted : ResultStatus.Proven, result.Status, name + run);
        }
    }

    /// <summary>A variable that holds a tuple has no name in a clause at a loop, and the rule is refused where it stands there.</summary>
    [TestMethod]
    public async Task ATupleInALocalVariableIsRefusedInAnInvariant() // issues 579 and 580
    {
        var fixture = Fixture.Create("Loops", """
            using Selvage;
            public static class Rules
            {
                [Verify] public static int Local(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((int r) => r == n);
                    var t = (A: 0, B: 1);
                    while (t.A < n)
                    {
                        Spec.Invariant(() => t.A <= n);
                        Spec.Decreases(() => (long)n);
                        t = (t.A + 1, 1);
                    }

                    return t.A;
                }
            }
            """);
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");

        StringAssert.Contains(run.All, "(11,34): error SEL1001: Rule Local: 't' is outside the approved contract language");
    }

    /// <summary>
    /// A list as the result beside an entry at a position, the first entries and a loop with an invariant. A number of entries of the result, and an entry at a position in an array that the method made, stay open.
    /// </summary>
    [TestMethod]
    public async Task AReturnedListHasEntriesAtPositions() // issues 568, 570, 572 and 580
    {
        var (run, results, _, _) = await VerifyAsync("""
            [Verify] public static List<int> Same(List<int> xs, int k) { Spec.Requires(xs != null && k >= 0 && k < xs.Count); Spec.Ensures((List<int> r) => r[k] == xs[k] && r.Count == xs.Count); return xs; }
            [Verify] public static List<int> SameEntryAll(List<int> xs, int k) { Spec.Requires(xs != null && k >= 0 && k < xs.Count && xs.All(x => x > 0)); Spec.Ensures((List<int> r) => r[k] > 0 && r.All(x => x > 0)); return xs; }
            [Verify] public static List<int> SameTake(List<int> xs, int k) { Spec.Requires(xs != null && xs.Take(k).All(x => x > 0)); Spec.Ensures((List<int> r) => r.Take(k).All(x => x > 0)); return xs; }
            [Verify] public static List<int> AfterLoop(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); foreach (var x in xs) { Spec.Invariant((int passed) => xs.Take(passed).All(y => y > 0)); if (x <= 0) return null; } return xs; }
            [Verify] public static List<int> Dup(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.Count == xs.Count); foreach (var x in xs) { Spec.Invariant((int passed) => passed >= 0); } return xs; }
            [Verify] public static List<int> SameTakeWrong(List<int> xs, int k) { Spec.Requires(xs != null && xs.Take(k).All(x => x > 0)); Spec.Ensures((List<int> r) => r.All(x => x > 0) && r.Take(k).All(x => x > 0)); return xs; }
            [Verify] public static IReadOnlyList<int> MadeEntryWrong(int a, int k) { Spec.Requires(k == 1 && a > 9); Spec.Ensures((IReadOnlyList<int> r) => r[k] == a); return new[] { a, 7 }; }
            [Verify] public static List<int> AfterLoopWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); foreach (var x in xs) { Spec.Invariant((int passed) => xs.Take(passed).All(y => y >= 0)); if (x < 0) return null; } return xs; }
            [Verify] public static List<int> SameCount(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r.Count(x => x > 0) == xs.Count(x => x > 0)); return xs; }
            [Verify] public static IReadOnlyList<int> MadeEntry(int a, int k) { Spec.Requires(k == 0 && a > 0); Spec.Ensures((IReadOnlyList<int> r) => r[k] == a); return new[] { a, 7 }; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.HasCount(10, results);
        foreach (var (name, result) in results)
        {
            Assert.AreEqual(name is "SameCount" or "MadeEntry" ? ResultStatus.Unknown : name.EndsWith("Wrong", StringComparison.Ordinal) ? ResultStatus.Refuted : ResultStatus.Proven, result.Status, name + run);
        }
    }
}
