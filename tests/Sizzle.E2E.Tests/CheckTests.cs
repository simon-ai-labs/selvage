using System.Text.Json.Nodes;
using Sizzle.Evidence;

namespace Sizzle.E2E.Tests;

/// <summary>
/// check decides on existing evidence and proves nothing anew. The evidence of the proven sample
/// is copied and tampered with; every manipulation must be rejected with its specific code.
/// </summary>
[TestClass]
public sealed class CheckTests
{
    private static async Task<(ProvenProject Sample, string OutDir, string Job, string Rule)> EvidenceCopyAsync(string name)
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence(name);
        var rule = E2E.ReadResult(sample.OutDir).Results.Single(r => r.Title == "Outstanding").Rule;
        return (sample, outDir, Path.Combine(E2E.ProfileDirectory(outDir), rule), rule);
    }

    private static void Edit(string file, Action<JsonObject> change)
    {
        var json = E2E.ReadJson(file);
        change(json);
        File.WriteAllText(file, json.ToJsonString());
    }

    private static void AssertRejected(CliResult run, string outDir, string rule, string code)
    {
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.IsFalse(result.Released);
        var rejected = result.Results.Single(r => r.Rule == rule);
        Assert.AreEqual(ResultStatus.Error, rejected.Status, rejected.Reason);
        Assert.AreEqual(code, rejected.Code, rejected.Reason);
        Assert.AreEqual(EvidenceLevel.None, rejected.Level);
        StringAssert.Contains(run.Out, code);
    }

    [TestMethod]
    public async Task ExistingEvidenceIsAcceptedWithoutANewProof()
    {
        var (sample, outDir, job, _) = await EvidenceCopyAsync("check");
        var raw = Path.Combine(job, "lean.raw.json");
        var written = File.GetLastWriteTimeUtc(raw);
        File.Delete(Path.Combine(E2E.ProfileDirectory(outDir), "result.json"));

        var text = await sample.Fixture.RunAsync("check", outDir);
        var build = await sample.Fixture.RunAsync("check", outDir, "--format", "msbuild");

        Assert.AreEqual(0, text.ExitCode, text.ToString());
        Assert.AreEqual(0, build.ExitCode, build.ToString());
        Assert.AreEqual("", build.Out.Trim(), "Proven rules produce no build diagnostic.");
        var result = E2E.ReadResult(outDir);
        Assert.IsTrue(result.Released);
        Assert.IsTrue(result.Results.All(r => r.Status == ResultStatus.Proven));
        Assert.AreEqual(written, File.GetLastWriteTimeUtc(raw), "check does not run the prover.");
        Assert.IsFalse(text.Out.Contains('['), "check does not start a job per rule.");
    }

    [TestMethod]
    public async Task WithoutEvidenceEveryRequiredRuleIsMissing()
    {
        var sample = await Shared.SampleAsync();
        var outDir = Path.Combine(E2E.NewDirectory("no-evidence"), "out");

        var run = await sample.Fixture.RunAsync("check", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.HasCount(2, result.Results);
        Assert.IsTrue(result.Results.All(r => r.Code == Codes.MissingResult && r.Status == ResultStatus.Error));
    }

    [TestMethod]
    public async Task AlteredRawReportIsRejectedAsTampered()
    {
        var (sample, outDir, job, rule) = await EvidenceCopyAsync("raw");
        File.AppendAllText(Path.Combine(job, "lean.raw.json"), " ");

        var run = await sample.Fixture.RunAsync("check", outDir);

        AssertRejected(run, outDir, rule, Codes.EvidenceTampered);
    }

    [TestMethod]
    public async Task ReportOfAProofOfAnotherStatementIsRejected()
    {
        // The attacker adapts the digest as well; the report itself no longer states the obligation.
        var (sample, outDir, job, rule) = await EvidenceCopyAsync("statement");
        var raw = Path.Combine(job, "lean.raw.json");
        File.WriteAllText(raw, File.ReadAllText(raw).Replace(".contract.Obligation", ".contract.Satisfiable", StringComparison.Ordinal));
        Edit(Path.Combine(job, "evidence.json"), e => e["rawReportSha256"] = Hashing.Sha256Hex(File.ReadAllText(raw)));

        var run = await sample.Fixture.RunAsync("check", outDir);

        AssertRejected(run, outDir, rule, Codes.ReportInvalid);
    }

    [TestMethod]
    public async Task AlteredNormalizedEvidenceIsRejectedAsTampered()
    {
        var (sample, outDir, job, rule) = await EvidenceCopyAsync("normalized");
        Edit(Path.Combine(job, "evidence.json"), e => e["verifier"]!["axioms"] = new JsonArray());

        var run = await sample.Fixture.RunAsync("check", outDir);

        AssertRejected(run, outDir, rule, Codes.EvidenceTampered);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "raw report deleted")]
    [DataRow(false, DisplayName = "raw report referenced outside the evidence directory")]
    public async Task EvidenceWithoutItsRawReportIsAMissingResult(bool delete)
    {
        var (sample, outDir, job, rule) = await EvidenceCopyAsync("no-raw");
        if (delete)
        {
            File.Delete(Path.Combine(job, "lean.raw.json"));
        }
        else
        {
            Edit(Path.Combine(job, "evidence.json"), e => e["rawReport"] = "../" + rule + "/lean.raw.json");
        }

        var run = await sample.Fixture.RunAsync("check", outDir);

        AssertRejected(run, outDir, rule, Codes.MissingResult);
    }

    [TestMethod]
    public async Task UnreadableAndStrayEvidenceAreReportedAsProblems()
    {
        var (sample, outDir, job, rule) = await EvidenceCopyAsync("unreadable");
        var profile = E2E.ProfileDirectory(outDir);
        var stray = Path.Combine(profile, "STRAY01");
        E2E.CopyTree(job, stray, _ => true);
        Edit(Path.Combine(stray, "evidence.json"), e => e["rule"] = "STRAY01");
        File.WriteAllText(Path.Combine(job, "evidence.json"), "{ \"schema\": ");
        Directory.CreateDirectory(Path.Combine(profile, "empty"));

        var run = await sample.Fixture.RunAsync("check", outDir, "--format", "msbuild");

        AssertRejected(run, outDir, rule, Codes.MissingResult);
        var problems = E2E.ReadResult(outDir).Problems;
        Assert.HasCount(2, problems, string.Join("\n", problems));
        Assert.IsTrue(problems.Any(p => p.Contains("STRAY01", StringComparison.Ordinal)));
        Assert.IsTrue(problems.Any(p => p.StartsWith(Codes.ReportInvalid, StringComparison.Ordinal) && p.Contains(rule + "/evidence.json", StringComparison.Ordinal)));
        var lines = run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(2, lines.Count(l => l.StartsWith("Sizzle: error " + Codes.ToolFailure + ":", StringComparison.Ordinal)), run.Out);
        Assert.IsTrue(lines.Any(l => l.StartsWith(sample.Fixture.SourcePath + "(", StringComparison.Ordinal) && l.Contains(Codes.MissingResult, StringComparison.Ordinal)), run.Out);
    }

    [TestMethod]
    public async Task SwappedDeliveredAssemblyIsRejected()
    {
        var (sample, outDir, _, rule) = await EvidenceCopyAsync("swapped");
        var other = Path.Combine(E2E.NewDirectory("delivered"), "Sample.dll");
        File.WriteAllBytes(other, [.. File.ReadAllBytes(sample.Fixture.AssemblyPath), 0]);

        var same = await sample.Fixture.RunAsync("check", outDir, "--delivered", "Sample=" + sample.Fixture.AssemblyPath);
        var swapped = await sample.Fixture.RunAsync("check", outDir, "--delivered", "Sample=" + other);

        Assert.AreEqual(0, same.ExitCode, same.ToString());
        AssertRejected(swapped, outDir, rule, Codes.SubjectMismatch);
    }

    [TestMethod]
    public async Task MissingDeliveredAssemblyIsRejected()
    {
        var (sample, outDir, _, rule) = await EvidenceCopyAsync("undelivered");
        var absent = Path.Combine(E2E.NewDirectory("delivered"), "Sample.dll");

        var run = await sample.Fixture.RunAsync("check", outDir, "--delivered", "Sample=" + absent);

        AssertRejected(run, outDir, rule, Codes.SubjectMismatch);
        Assert.IsTrue(E2E.ReadResult(outDir).Problems.Any(p => p.Contains(absent, StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task EvidenceFromAnotherToolchainThanTheLockIsRejected()
    {
        var (sample, outDir, _, rule) = await EvidenceCopyAsync("lock");
        var otherLock = E2E.LockWith(l => l["leanToolchain"] = "leanprover/lean4:v0.0.1");

        var run = await Cli.RunAsync("check", "--project", sample.Fixture.ProjectPath, "--lock", otherLock, "--proofs", E2E.ProofRoot, "--out", outDir);

        AssertRejected(run, outDir, rule, Codes.ToolchainMismatch);
    }

    [TestMethod]
    public async Task AxiomOutsideTheLockIsRejected()
    {
        var (sample, outDir, _, rule) = await EvidenceCopyAsync("axioms");
        var strict = E2E.LockWith(l => l["allowedAxioms"] = new JsonArray());

        var run = await Cli.RunAsync("check", "--project", sample.Fixture.ProjectPath, "--lock", strict, "--proofs", E2E.ProofRoot, "--out", outDir);

        AssertRejected(run, outDir, rule, Codes.AxiomNotAllowed);
    }

    [TestMethod]
    public async Task ProofPackageChangedAfterTheProofIsRejected()
    {
        var (sample, outDir, _, rule) = await EvidenceCopyAsync("tree");
        var added = Path.Combine(E2E.ProofRoot, "Sizzle", "Later.lean");
        try
        {
            File.WriteAllText(added, "theorem later : True := trivial\n");

            var run = await sample.Fixture.RunAsync("check", outDir);

            AssertRejected(run, outDir, rule, Codes.EvidenceTampered);
        }
        finally
        {
            File.Delete(added);
        }
    }
}
