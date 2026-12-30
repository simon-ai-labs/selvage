namespace Selvage.Tests;

/// <summary>What the clean-up of the evidence directory removes and what it leaves (issue 188).</summary>
[TestClass]
public sealed class EvidenceStoreTests
{
    private const string Gone = "GONE12345678";
    private const string Current = "KEPT12345678";

    private readonly TempDirectory _directory = new();

    [TestCleanup]
    public void Cleanup() => _directory.Dispose();

    private string Rule(string id, params string[] files)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_directory.Path, id)).FullName;
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(directory, file), "{}");
        }

        return directory;
    }

    [TestMethod]
    public void EvidenceOfARuleThatIsGoneIsRemovedAndThatOfACurrentOneStays()
    {
        var gone = Rule(Gone, JobFile.Evidence, JobFile.Hull);
        var current = Rule(Current, JobFile.Evidence, JobFile.Hull);
        EvidenceStore.DeleteStale(_directory.Path, [Current]);
        Assert.IsFalse(Directory.Exists(gone));
        Assert.IsTrue(File.Exists(Path.Combine(current, JobFile.Evidence)));
        Assert.IsTrue(File.Exists(Path.Combine(current, JobFile.Hull)));
    }

    [TestMethod]
    public void AFileOfTheUserInTheDirectoryOfAGoneRuleStays()
    {
        var gone = Rule(Gone, JobFile.Evidence, "notes.txt");
        EvidenceStore.DeleteStale(_directory.Path, []);
        CollectionAssert.AreEqual(new[] { "notes.txt" }, Directory.GetFiles(gone).Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    public void ADirectoryWithoutEvidenceIsLeftAlone()
    {
        var own = Rule("my results", "hull.txt");
        EvidenceStore.DeleteStale(_directory.Path, []);
        Assert.IsTrue(File.Exists(Path.Combine(own, "hull.txt")));
        EvidenceStore.DeleteStale(Path.Combine(_directory.Path, "missing"), []);
    }

    // issue 196
    [TestMethod]
    public async Task TimeOfAnEarlierRunIsKnownOnlyFromReadableEvidence()
    {
        File.WriteAllText(Path.Combine(Rule(Current), JobFile.Evidence), EvidenceJson.Write(EvaluatorTests.Bundle(change: e => e with { DurationMs = 1234 }).Evidence));
        File.WriteAllText(Path.Combine(Rule(Gone), JobFile.Evidence), "no JSON");
        var known = await EvidenceStore.DurationsAsync(_directory.Path, [Current, Gone, "NONE12345678"]);
        Assert.AreEqual((Current, 1234L), (known.Single().Key, known.Single().Value));
    }

    [TestMethod]
    public async Task EvidenceThatCannotBeReadIsAProblemAndADirectoryWithoutItIsNot()
    {
        Rule(Current, JobFile.Hull);
        Assert.AreEqual((0, 0), Counts(await EvidenceStore.ReadAsync(_directory.Path, _directory.Path)));

        File.WriteAllText(Path.Combine(Rule(Gone), JobFile.Evidence), "no JSON");
        var read = await EvidenceStore.ReadAsync(_directory.Path, _directory.Path);
        Assert.AreEqual((0, 1), Counts(read));
        StringAssert.StartsWith(read.Problems[0], $"{Codes.ReportInvalid}: {Gone}/{JobFile.Evidence} is invalid: ");
    }

    private static (int, int) Counts((List<EvidenceBundle> Bundles, List<string> Problems) read) => (read.Bundles.Count, read.Problems.Count);
}
