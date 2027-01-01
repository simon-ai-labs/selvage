namespace Selvage.Tests;

// issue 185
[TestClass]
[DoNotParallelize]
public sealed class SharedProbesTests
{
    private const string Source = """
        public static class Subject
        {
            private static int _calls;
            public static int Count(int a) => a + _calls++;
            public static int Same(int a) => a;
            public static int Leaves(int a) { System.Environment.Exit(0); return a; }
            public static int Writes(int a)
            {
                using var output = new System.IO.StreamWriter(System.Console.OpenStandardOutput());
                output.WriteLine("ok 77");
                return a;
            }
            public static int Greets(int a) { System.Console.WriteLine("ok 78"); return a; }
            public static int German(int a)
            {
                var german = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
                german.NumberFormat.NumberDecimalSeparator = ",";
                System.Globalization.CultureInfo.CurrentCulture = german;
                return a;
            }
            public static int Comma(int a) => (a / 2.0).ToString().Contains(',') ? 1 : 0;
            public static int Exhausts(int a) => throw new System.OutOfMemoryException();
        }
        """;

    private readonly TempDirectory _directory = new();
    private readonly SharedProbes _shared = new();
    private static string _dll = "";

    [ClassInitialize]
    public static void Compile(TestContext context)
    {
        // One test loads it into this process, so it cannot lie in a directory that is deleted.
        _dll = Path.Combine(Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "shared-probes")).FullName, "Subject.dll");
        File.WriteAllBytes(_dll, TestAssemblies.Compile("Subject", Source));
    }

    [TestCleanup]
    public void End()
    {
        _shared.Dispose();
        _directory.Dispose();
    }

    /// <summary>The results of the inputs 1 and 2, and how often they were asked for.</summary>
    private async Task<(string Text, int Asked)> ObserveAsync(string method, string? expected = null, IReadOnlyDictionary<string, string?>? mode = null, CancellationToken ct = default)
    {
        var work = Directory.CreateDirectory(Path.Combine(_directory.Path, method)).FullName;
        var asked = 0;
        var text = await _shared.ObserveAsync(async children =>
        {
            asked++;
            var (outcomes, error, _) = await Prober.ExecuteAsync(_dll, "Subject", method, ["Int32"], [["1"], ["2"]], work, TimeSpan.FromMinutes(1), ct, mode, children: children);
            return outcomes is null ? "! " + error : string.Join(' ', outcomes.Select(o => o.Text));
        }, t => t[0] != '!' && (expected is null || t == expected));
        return (text, asked);
    }

    [TestMethod]
    public async Task EveryJobStartsWithTheFirstValuesOfTheStaticFieldsInOneChild()
    {
        Assert.AreEqual(("1 3", 1), await ObserveAsync("Count"));
        Assert.AreEqual(("1 3", 1), await ObserveAsync("Count"));
        Assert.AreEqual(1, _shared.Started);
        Assert.AreEqual(("1 3", 1), await ObserveAsync("Count", mode: Prober.Optimised));
        Assert.AreEqual(2, _shared.Started, "The JIT mode is fixed when a process starts.");
    }

    /// <summary>A method that ends the process, or writes to its output, is observed again alone, and the ones around it get their results.</summary>
    [TestMethod]
    [DataRow("Leaves", "! The probe process returned 0 instead of 2 results.")]
    [DataRow("Writes", "! The probe process returned 4 instead of 2 results.")]
    [DataRow("Exhausts", "throw System.OutOfMemoryException throw System.OutOfMemoryException")]
    public async Task WhatIsNotCleanIsObservedAgainAlone(string method, string alone)
    {
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        Assert.AreEqual((alone, 2), await ObserveAsync(method));
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        Assert.AreEqual(2, _shared.Started, "The child is not used any more.");
    }

    [TestMethod]
    public async Task ConsoleOfTheMethodDoesNotReachTheResults()
    {
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Greets"));
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        Assert.AreEqual(1, _shared.Started);
    }

    /// <summary>What the rule before left in the base library can change a result. A finding that rests on it is not confirmed.</summary>
    [TestMethod]
    public async Task FindingThatOnlyTheRuleBeforeCausedIsNotReported()
    {
        Assert.AreEqual(("0 0", 1), await ObserveAsync("Comma", expected: "0 0"));
        Assert.AreEqual(("1 2", 1), await ObserveAsync("German"));
        Assert.AreEqual(("0 0", 2), await ObserveAsync("Comma", expected: "0 0"), "The shared child said 1 for the first input.");
    }

    [TestMethod]
    public async Task ChildIsReplacedAfterItsLastJob()
    {
        for (var i = 0; i < SharedProbes.MostJobs; i++)
        {
            Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        }

        Assert.AreEqual(1, _shared.Started);
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        Assert.AreEqual(2, _shared.Started);
    }

    [TestMethod]
    public async Task CancellationIsPassedOnAndEndsTheChildren()
    {
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ObserveAsync("Same", ct: new CancellationToken(true)));
        Assert.AreEqual(("1 2", 1), await ObserveAsync("Same"));
        Assert.AreEqual(2, _shared.Started);
    }

    [TestMethod]
    public void ServerAnswersEachJobWithItsMarkUntilItsInputEnds()
    {
        var input = Path.Combine(_directory.Path, "input.txt");
        File.WriteAllText(input, "5\n");
        var good = JsonSerializer.Serialize(new { Mark = "a:", Arguments = new[] { _dll, "Subject", "Same", "Int32", input } });
        var bad = JsonSerializer.Serialize(new { Mark = "b:", Arguments = new[] { _dll } });
        using var state = new ProcessState();
        using var answers = new StringWriter { NewLine = "\n" };
        Assert.AreEqual(0, Prober.Serve(new StringReader(good + "\n" + bad + "\n"), answers));
        Assert.AreEqual("a:ok 5\na:end 0\nb:end 4\n", answers.ToString());
    }
}
