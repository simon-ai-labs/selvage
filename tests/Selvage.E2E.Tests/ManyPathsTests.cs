namespace Selvage.E2E.Tests;

/// <summary>
/// Rules whose work would double with every condition (ADR-15): what makes them fast must neither open a rule that holds nor close one that does not.
/// </summary>
[TestClass]
public sealed class ManyPathsTests
{
    private const string Letters = "ABCDEFGHIJKLMNOP";

    private static string Choices(int count) => string.Join(" + ", Enumerable.Range(0, count).Select(i => $"(o.{Letters[i]} > 0 ? {1 << i} : 0)"));

    private static RuleResult Result(string outDir, string title) => E2E.ReadResult(outDir).Results.Single(r => r.Title == title);

    /// <summary>The postcondition of <c>TooSmall</c> is on line 25.</summary>
    private static readonly string Sums = $$"""
        using Selvage;

        public sealed class Options
        {
            public int {{string.Join(", ", Letters.ToCharArray())}};
        }

        public static class Sums
        {
            // issue 362
            [Verify]
            public static int Sixteen(Options o)
            {
                Spec.Requires(o != null);
                Spec.Ensures((int r) => r >= {{Choices(16)}});
                return 65535;
            }

            [Verify]
            public static int TooSmall(Options o)
            {
                Spec.Requires(o != null);
                Spec.Requires(o.A > 0 && o.B > 0 && o.C > 0 && o.D > 0 && o.E > 0 && o.F > 0);

                Spec.Ensures((int r) => r >= {{Choices(12)}});
                return 4094;
            }

            [Verify]
            public static int Shared(Options o)
            {
                Spec.Requires(o != null);
                Spec.Ensures((int r) => r == (o.A > 0 ? 1 : 0) + (o.A > 0 ? 0 : 1) + (o.B > 0 ? 0 : 2) + (o.B > 0 ? 2 : 0) + (o.C > 0 ? 4 : 0) + (o.C > 0 ? 0 : 4) + (o.D > 0 ? 8 : 8));
                return 15;
            }
        }
        """;

    // issue 362
    [TestMethod]
    public async Task AChoiceIsReplacedByItsBoundsOnlyWhereTheyAreEnough()
    {
        var fixture = Fixture.Create("Sums", Sums);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Sixteen").Status, "Sixteen independent choices, of which only the bounds matter.");
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Shared").Status, "Two choices with one condition are answered alike; their bounds would not prove it.");
        var refuted = Result(outDir, "TooSmall");
        Assert.AreEqual(ResultStatus.Refuted, refuted.Status, refuted.Reason);
        Assert.AreEqual("SEL2001", refuted.Code);
        StringAssert.Contains(run.Out, "o.L = 1)");
        StringAssert.Contains(run.Out, "Code.cs(25,22)", "At the clause that is too strong by one.");
    }

    /// <summary>Each postcondition is missed by one input only, and on a path that the conditions before it nearly rule out.</summary>
    private const string Borders = """
        using Selvage;

        public static class Borders
        {
            // issue 171
            [Verify]
            public static int Width(int number)
            {
                Spec.Requires(number >= 0 && number <= 999);
                Spec.Ensures((int r) => r >= 8 && r <= 64);
                return 8 << (number / 250);
            }

            [Verify]
            public static int WidthOfOneMore(int number)
            {
                Spec.Requires(number >= 0 && number <= 1000);
                Spec.Ensures((int r) => r >= 8 && r <= 64);
                return 8 << (number / 250);
            }

            [Verify]
            public static int LastOfFour(int number)
            {
                Spec.Requires(number >= 0 && number <= 3);
                Spec.Ensures((int r) => r <= 2);
                if (number == 0) return 0;
                if (number == 1) return 1;
                if (number == 2) return 2;
                if (number == 3) return 3;
                return 0;
            }

            [Verify]
            public static int Behind(int number)
            {
                Spec.Ensures((int r) => r == 0);
                if (number <= 7) return 0;
                if (number > 8) return 0;
                return number == 8 ? 1 : 0;
            }

            [Verify]
            public static int Smallest(int number)
            {
                Spec.Ensures((int r) => r == 0);
                unchecked
                {
                    if (number - 1 < 0) return 0;
                    return number < 0 ? 1 : 0;
                }
            }
        }
        """;

    // issue 171
    [TestMethod]
    public async Task APathIsLeftOutOnlyIfNoInputTakesIt()
    {
        var fixture = Fixture.Create("Borders", Borders);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Width").Status);
        foreach (var (title, input) in new[] { ("WidthOfOneMore", "number = 1000"), ("LastOfFour", "number = 3"), ("Behind", "number = 8"), ("Smallest", "number = -2147483648") })
        {
            var refuted = Result(outDir, title);
            Assert.AreEqual(ResultStatus.Refuted, refuted.Status, title + ": " + refuted.Reason);
            StringAssert.Contains(run.Out, input, title);
        }
    }
}
