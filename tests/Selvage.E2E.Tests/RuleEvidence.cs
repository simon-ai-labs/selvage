namespace Selvage.E2E.Tests;

/// <summary>The evidence of one rule, in a directory that a test may alter.</summary>
internal sealed record RuleEvidence(string OutDir, string Rule)
{
    /// <summary>The directory with the files of this rule.</summary>
    public string Job => Path.Combine(E2E.ProfileDirectory(OutDir), Rule);

    public string Receipt => Path.Combine(E2E.ProfileDirectory(OutDir), EvidenceStore.ReceiptFile);

    public void Edit(Action<JsonObject> change)
    {
        var file = Path.Combine(Job, JobFile.Evidence);
        var json = E2E.ReadJson(file);
        change(json);
        File.WriteAllText(file, json.ToJsonString());
    }

    /// <summary>Another text in the proof file, and its new digest in the evidence. Fails if the text is not there.</summary>
    public void ReplaceInProof(string from, string to) => Replace(JobFile.Hull, "hullSha256", text => text.Replace(from, to, StringComparison.Ordinal));

    /// <summary>Another original report of Lean, and its new digest in the evidence. Fails if the change finds nothing.</summary>
    public void ReplaceInReport(Func<string, string> change) => Replace(JobFile.RawReport, "rawReportSha256", change);

    private void Replace(string name, string digest, Func<string, string> change)
    {
        var file = Path.Combine(Job, name);
        var original = File.ReadAllText(file);
        var altered = change(original);
        Assert.AreNotEqual(original, altered, name);
        File.WriteAllText(file, altered);
        Edit(e => e[digest] = Hashing.Sha256Hex(altered));
    }

    /// <summary>The rule is refused with this code, nothing is released, and nothing is left that a build could deliver.</summary>
    public void IsRejected(CliResult run, string code)
    {
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(OutDir);
        Assert.IsFalse(result.Released);
        var rejected = result.Results.Single(r => r.Rule == Rule);
        Assert.AreEqual(ResultStatus.Error, rejected.Status, rejected.Reason);
        Assert.AreEqual(code, rejected.Code, rejected.Reason);
        Assert.AreEqual(EvidenceLevel.None, rejected.Level);
        StringAssert.Contains(run.Out, code);
        Assert.IsFalse(File.Exists(Receipt), "What is refused here may not be delivered by a build either.");
    }
}
