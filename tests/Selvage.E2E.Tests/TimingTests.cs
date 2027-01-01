namespace Selvage.E2E.Tests;

// issue 191
/// <summary>The file with the times of a run. What stands in it is checked, never how long something took.</summary>
[TestClass]
public sealed class TimingTests
{
    private static JsonObject Read(string outDir) => E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName));

    private static string[] Phases(JsonNode of) => [.. of["phases"]!.AsArray().Select(p => (string)p!["name"]!)];

    [TestMethod]
    public async Task RunNamesItsPhasesAndThoseOfEveryRule()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--timings", "--format", "msbuild", "--reuse");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "Selvage: Time: ");
        StringAssert.Contains(run.Out, "Selvage:   Details: ");
        var document = Read(outDir);
        CollectionAssert.AreEqual(new[] { "load", "reuse", "toolchain", "library", "policy", "rules", "search", "decide" }, Phases(document), document.ToJsonString());
        var rule = document["rules"]!.AsArray().Single()!;
        CollectionAssert.IsSubsetOf(new[] { "extract", "probe", "probe-optimised", "lean" }, Phases(rule), rule.ToJsonString());
        Assert.AreEqual("fresh", (string?)rule["proof"]);
        Assert.AreEqual(1, (int)rule["phases"]!.AsArray().Single(p => (string?)p!["name"] == "lean")!["processes"]!);

        // The same DLL again: nothing was done for the rule.
        var again = await fixture.RunAsync("verify", outDir, "--reuse");
        Assert.AreEqual(0, again.ExitCode, again.ToString());
        Assert.DoesNotContain("Time: ", again.Out);
        rule = Read(outDir)["rules"]!.AsArray().Single()!;
        Assert.AreEqual("kept", (string?)rule["proof"]);
        Assert.IsEmpty(Phases(rule));

        // Nothing reads the file.
        var path = Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName);
        var results = new List<CliResult>();
        foreach (var change in new Action[] { () => { }, () => File.WriteAllText(path, "{"), () => File.Delete(path) })
        {
            change();
            results.Add(await fixture.RunAsync("check", outDir, "--reuse"));
            CollectionAssert.AreEqual(new[] { "load", "decide" }, Phases(Read(outDir)));
        }

        Assert.IsTrue(results.TrueForAll(r => r.ExitCode == 0 && r.Out == results[0].Out), string.Join('\n', results));
    }

    // issue 196
    [TestMethod]
    public async Task RulesAreHandedOutByTheirEarlierTimeAndReportedInTheOrderOfTheCatalog()
    {
        var fixture = Fixture.Create("Ledger", """
            using Selvage;
            public static class Three
            {
                [Verify] public static int A(int x) { Spec.Ensures((int r) => r == x); return x; }
                [Verify] public static int B(int x) { Spec.Ensures((int r) => r == 1); return 1; }
                [Verify] public static int C(int x) { Spec.Ensures((int r) => r == 2); return 2; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var ids = E2E.ReadResult(outDir).Results.ConvertAll(r => r.Rule);
        CollectionAssert.AreEqual(ids, Announced(run), "Nothing is known yet.");

        foreach (var (id, ms) in ids.Zip([10L, 30L, 20L]))
        {
            var file = Path.Combine(E2E.ProfileDirectory(outDir), id, JobFile.Evidence);
            var evidence = E2E.ReadJson(file);
            evidence["durationMs"] = ms;
            File.WriteAllText(file, evidence.ToJsonString());
        }

        run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        CollectionAssert.AreEqual(new[] { ids[1], ids[2], ids[0] }, Announced(run));
        CollectionAssert.AreEqual(ids, E2E.ReadResult(outDir).Results.ConvertAll(r => r.Rule));

        static List<string> Announced(CliResult run) => [.. Regex.Matches(run.Out, @"(?m)^\[([A-Z0-9]+)\] ").Select(m => m.Groups[1].Value)];
    }

    [TestMethod]
    public async Task PhasesThatDidNotRunAreNotNamed()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();
        var refuted = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        var rule = Read(outDir)["rules"]!.AsArray().Single()!;
        Assert.AreEqual("none", (string?)rule["proof"]);
        CollectionAssert.Contains(Phases(rule), "probe");
        CollectionAssert.DoesNotContain(Phases(rule), "lean");
        CollectionAssert.DoesNotContain(Phases(Read(outDir)), "reuse");

        fixture.WriteSource(Sources.Ledger());
        var silent = await fixture.RunAsync("verify", outDir, "--no-hints");
        Assert.AreEqual(0, silent.ExitCode, silent.ToString());
        CollectionAssert.DoesNotContain(Phases(Read(outDir)["rules"]!.AsArray().Single()!), "hints");
    }

    // issue 185
    [TestMethod]
    public async Task SearchProcessesAreSharedExceptInAReleaseRunAndNeverByAMethodThatEndsThem()
    {
        static string Rule(string name, string body = "") => $"    [Verify] public static int {name}(int a) {{ Spec.Ensures((int r) => r == a); {body}return a; }}\n";
        static string Project(params string[] rules) => "using Selvage;\npublic static class Many\n{\n" + string.Concat(rules) + "}\n";
        // issue 450: two more than cores, because fewer rules would not have to share. Six, because the last part of the test takes three before and three after the one that ends the process.
        var names = Enumerable.Range(0, Math.Max(6, Environment.ProcessorCount + 2)).Select(i => "Same" + i).ToArray();
        var fixture = Fixture.Create("Many", Project([.. names.Select(n => Rule(n))]));
        async Task<List<int>> Processes(string command, string outDir, string written, int code)
        {
            var run = await fixture.RunAsync(command, outDir);
            Assert.AreEqual(code, run.ExitCode, run.ToString());
            return E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(written), Timings.FileName))["rules"]!.AsArray()
                .SelectMany(r => r!["phases"]!.AsArray()).Where(p => ((string)p!["name"]!).StartsWith("probe", StringComparison.Ordinal)).Select(p => (int?)p!["processes"] ?? 0).ToList();
        }

        var outDir = fixture.NewOut();
        var shared = await Processes("verify", outDir, outDir, 0);
        Assert.HasCount(2 * names.Length, shared);
        Assert.IsLessThanOrEqualTo(2 * Environment.ProcessorCount, shared.Sum(), "At most one for each mode and rule at work.");
        Assert.IsLessThan(2 * names.Length, shared.Sum());

        var release = fixture.NewOut("accept");
        Assert.IsTrue((await Processes("accept", release, Path.Combine(release, "run-1"), 0)).TrueForAll(p => p == 1), "Each rule alone.");

        fixture.WriteSource(Project([.. names.Take(3).Select(n => Rule(n)), Rule("Ends", "System.Environment.Exit(0); "), .. names.Skip(3).Take(3).Select(n => Rule(n))]));
        await fixture.RunAsync("verify", outDir);
        var results = E2E.ReadResult(outDir).Results;
        Assert.AreEqual(6, results.Count(r => r.Status == ResultStatus.Proven));
        StringAssert.Contains(results.Single(r => r.Status != ResultStatus.Proven).Reason, "The probe process returned 0 instead of");
    }
}
