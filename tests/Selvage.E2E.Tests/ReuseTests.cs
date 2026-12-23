using System.Text.Json.Nodes;
using Selvage.Evidence;

namespace Selvage.E2E.Tests;

/// <summary>
/// A proof of an earlier run is kept only on request and only if its evidence would be released as it is (ADR-09).
/// Everything else is proven again, or refuted, as if nothing had been stored.
/// </summary>
[TestClass]
public sealed class ReuseTests
{
    private static async Task<IReadOnlyList<RuleResult>> VerifyAsync(Fixture fixture, string outDir, int kept, params string[] extra)
    {
        var run = await fixture.RunAsync("verify", outDir, ["--reuse", .. extra]);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.AreEqual(kept, result.Results.Count(r => r.FreshProof == false), run.ToString());
        Assert.AreEqual(kept > 0, result.Notes.Any(n => n.StartsWith($"{kept} of {result.Results.Count} proofs were not run again", StringComparison.Ordinal)), run.ToString());
        return result.Results;
    }

    [TestMethod]
    public async Task UnchangedRulesKeepTheirProofAndNameTheRunItComesFrom()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence("kept");
        var origin = E2E.ReadResult(outDir).Results[0].Run;

        await VerifyAsync(sample.Fixture, outDir, kept: 2, "--run", "second");
        var third = await VerifyAsync(sample.Fixture, outDir, kept: 2, "--run", "third");

        Assert.IsTrue(third.All(r => r.ProvenIn == origin && r.Run == "third"), $"A chain of runs names the one in which Lean ran: {origin}, {string.Join(", ", third.Select(r => $"{r.ProvenIn} {r.Run}"))}.");
        var check = await sample.Fixture.RunAsync("check", outDir);
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        var fresh = await sample.Fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, fresh.ExitCode, fresh.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.FreshProof == true && r.ProvenIn is null), "Without the option every proof runs.");
    }

    [TestMethod]
    public async Task EvidenceThatWouldNotBeReleasedIsProvenAgain()
    {
        var sample = await Shared.SampleAsync();
        foreach (var change in new Action<JsonObject>[]
        {
            e => e["schema"] = "selvage.evidence/3",
            e => e["contractSha256"] = new string('0', 64),
            e => e["hullSha256"] = new string('0', 64),
            e => e["proofTreeSha256"] = new string('0', 64),
            e => e["tool"]!["selvageVersion"] = "0.0.1",
            e => e["freshProof"] = false,
        })
        {
            var outDir = sample.CopyEvidence("altered");
            var path = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule, "evidence.json");
            var evidence = E2E.ReadJson(path);
            change(evidence);
            File.WriteAllText(path, evidence.ToJsonString());

            await VerifyAsync(sample.Fixture, outDir, kept: 1);
        }
    }

    [TestMethod]
    public async Task ChangedMethodIsRefutedAndNotCoveredByTheEarlierProof()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);
        await VerifyAsync(fixture, outDir, kept: 1);

        fixture.WriteSource(Sources.Ledger(Sources.LedgerCorrectOtherBody));
        await VerifyAsync(fixture, outDir, kept: 0);
        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken));
        var broken = await fixture.RunAsync("verify", outDir, "--reuse");
        Assert.AreEqual(ExitCodes.Refuted, broken.ExitCode, broken.ToString());
    }

    [TestMethod]
    public async Task AcceptNeverKeepsAProof()
    {
        var sample = await Shared.SampleAsync();
        var run = await sample.Fixture.RunAsync("accept", sample.Fixture.NewOut("accept"), "--reuse");
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, Codes.InvalidArguments);
    }

    [TestMethod]
    public async Task MissingRequiredSetIsMentionedOnlyWhileThereIsNone()
    {
        const string Hint = "No approved rules are recorded";
        var sample = await Shared.SampleAsync();
        StringAssert.Contains(sample.Run.All, Hint);

        var required = Path.Combine(E2E.NewDirectory("required"), "selvage.required.json");
        Assert.AreEqual(0, (await sample.Fixture.RunAsync("approve", sample.CopyEvidence("approve"), "--required", required)).ExitCode);
        var approved = await sample.Fixture.RunAsync("check", sample.CopyEvidence("approved"), "--required", required, "--format", "msbuild");

        Assert.AreEqual(0, approved.ExitCode, approved.ToString());
        Assert.DoesNotContain(Hint, approved.All);
        StringAssert.Contains(approved.Out, "2 rules proven, all approved in selvage.required.json.");
    }

    [TestMethod]
    public async Task SecondKernelIsAskedOnlyOnRequestAndDemandedByTheDecision()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence("kernel");
        var missing = await sample.Fixture.RunAsync("check", outDir, "--second-kernel");
        Assert.AreEqual(4, missing.ExitCode, missing.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.Code == Codes.SecondKernel && r.SecondKernel is null), missing.ToString());

        // A proof that only Lean has seen is not kept where both kernels are demanded.
        Assert.IsTrue((await VerifyAsync(sample.Fixture, outDir, kept: 0, "--second-kernel")).All(r => r.SecondKernel!.StartsWith("nanoda ", StringComparison.Ordinal)));
        var directory = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule);
        Assert.IsFalse(Directory.EnumerateFiles(directory).Any(f => Path.GetFileName(f) is "hull.olean" or "kernel.export" or "kernel.json"));
        var check = await sample.Fixture.RunAsync("check", outDir, "--second-kernel");
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        var evidence = E2E.ReadJson(Path.Combine(directory, "evidence.json"));
        evidence["secondKernel"]!["exitCode"] = 1;
        File.WriteAllText(Path.Combine(directory, "evidence.json"), evidence.ToJsonString());
        Assert.AreEqual(4, (await sample.Fixture.RunAsync("check", outDir)).ExitCode);
        Assert.AreEqual(Codes.SecondKernel, E2E.ReadResult(outDir).Results[0].Code);
    }
}
