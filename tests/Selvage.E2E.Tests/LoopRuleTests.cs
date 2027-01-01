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

    /// <summary>
    /// The first method shows that it is the change that matters and not every foreach. No method may be proven to return where .NET throws. An <c>Add</c> is part of the model and ends in the exception
    /// (ADR-81), also in the last pass; every other change is refused. Before <c>break</c> .NET notices nothing, and only the proof about a list of the caller is missing.
    /// </summary>
    // issue 572, issue 573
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
            + Changing("AddsInTheLastPass", "xs.Add(x);", requires: "xs != null && xs.Count == 1")
            + Changing("AddsAndLeaves", "xs.Add(x); break;")
            + Changing("Sets", "xs[0] = x;")
            + Changing("Clears", "xs.Clear();")
            + Changing("AddsAndRemoves", "xs.Add(x); xs.RemoveAt(xs.Count - 1);")
            + Changing("Calls", "Put(xs);")
            + Changing("UnderAnotherName", "ys.Add(x);", "System.Collections.Generic.List<int> xs, System.Collections.Generic.List<int> ys", "xs != null && xs.Count >= 1 && xs == ys")
            + "    private static void Put(System.Collections.Generic.List<int> list) => list.Add(1);\n");

        Assert.AreEqual(ResultStatus.Proven, results["Kept"].Status, run.ToString());
        Assert.AreEqual(Codes.ProofOpen, results["AddsAndLeaves"].Code, run.ToString());
        foreach (var name in new[] { "Adds", "AddsInTheLastPass", "Calls", "UnderAnotherName" })
        {
            Assert.AreEqual(Codes.Refuted, results[name].Code, name + run);
        }

        foreach (var name in new[] { "Sets", "Clears", "AddsAndRemoves" })
        {
            Assert.AreEqual(Codes.UnsupportedExtraction, results[name].Code, name + run);
        }
    }
}
