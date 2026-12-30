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
        CollectionAssert.AreEqual(new[] { "load", "toolchain", "library", "policy", "reuse", "rules", "decide" }, Phases(document), document.ToJsonString());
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
}
