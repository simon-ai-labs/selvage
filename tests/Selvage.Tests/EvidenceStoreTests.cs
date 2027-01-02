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
        File.WriteAllText(Path.Combine(Rule(Current), JobFile.Evidence), EvidenceJson.Write(EvidenceSamples.Bundle(change: e => e with { DurationMs = 1234 }).Evidence));
        File.WriteAllText(Path.Combine(Rule(Gone), JobFile.Evidence), "no JSON");
        var known = await EvidenceStore.DurationsAsync(_directory.Path, [Current, Gone, "NONE12345678"], CancellationToken.None);
        Assert.AreEqual((Current, 1234L), (known.Single().Key, known.Single().Value));
    }

    [TestMethod]
    public async Task EvidenceThatCannotBeReadIsAProblemAndADirectoryWithoutItIsNot()
    {
        Rule(Current, JobFile.Hull);
        Assert.AreEqual((0, 0), Counts(await EvidenceStore.ReadAsync(_directory.Path, _directory.Path, CancellationToken.None)));

        File.WriteAllText(Path.Combine(Rule(Gone), JobFile.Evidence), "no JSON");
        var read = await EvidenceStore.ReadAsync(_directory.Path, _directory.Path, CancellationToken.None);
        Assert.AreEqual((0, 1), Counts(read));
        StringAssert.StartsWith(read.Problems[0], $"{Codes.ReportInvalid}: {Gone}/{JobFile.Evidence} is invalid: ");
    }

    /// <summary>It is a problem of its rule like evidence that is no JSON. The times and the reason for a new proof are left out.</summary>
    [TestMethod] // issue 490
    public async Task EvidenceThatCannotBeOpenedIsAProblemOfItsRule()
    {
        using var evidence = new UnusableFile(Path.Combine(Rule(Gone), JobFile.Evidence));
        var read = await EvidenceStore.ReadAsync(_directory.Path, _directory.Path, CancellationToken.None);
        Assert.AreEqual((0, 1), Counts(read));
        StringAssert.StartsWith(read.Problems[0], $"{Codes.ReportInvalid}: {Gone}/{JobFile.Evidence} or what it names cannot be read: ");
        Assert.IsEmpty(await EvidenceStore.DurationsAsync(_directory.Path, [Gone], CancellationToken.None));
        Assert.AreEqual(new EarlierRun(true, null, null), await EarlierRun.ReadAsync(Rule(Gone), CancellationToken.None));
    }

    /// <summary>The answer of the second kernel lies in a file named after the digest in the evidence. Whether it is the right one is a matter of the decision; here it is only found, or not.</summary>
    // issue 460
    [TestMethod]
    public async Task AnswerOfTheSecondKernelIsReadFromTheFileNamedAfterItsDigest()
    {
        var (kernel, definitions) = (Hashing.Sha256Hex("the kernel says"), Hashing.Sha256Hex("the comparison says"));
        async Task<EvidenceBundle> ReadAsync(string kernelDigest)
        {
            var evidence = EvidenceSamples.Bundle(change: e => e with { SecondKernel = new() { AnswerSha256 = kernelDigest }, Definitions = new() { AnswerSha256 = definitions } }).Evidence;
            File.WriteAllText(Path.Combine(Rule(Current), JobFile.Evidence), EvidenceJson.Write(evidence));
            var (bundles, problems) = await EvidenceStore.ReadAsync(_directory.Path, _directory.Path, CancellationToken.None);
            Assert.IsEmpty(problems);
            return bundles.Single();
        }

        var none = await ReadAsync(kernel);
        Assert.AreEqual((null, null), (none.KernelAnswer, none.DefinitionsAnswer));

        var answers = Directory.CreateDirectory(Path.Combine(_directory.Path, EvidenceStore.AnswerDirectory)).FullName;
        File.WriteAllText(Path.Combine(answers, kernel + ".txt"), "the kernel says");
        File.WriteAllText(Path.Combine(answers, definitions + ".txt"), "changed");
        var both = await ReadAsync(kernel);
        Assert.AreEqual(("the kernel says", "changed"), (both.KernelAnswer, both.DefinitionsAnswer));

        // Only a digest becomes a path.
        File.WriteAllText(Path.Combine(_directory.Path, "elsewhere.txt"), "x");
        foreach (var name in new[] { "../elsewhere", kernel.ToUpperInvariant(), kernel[1..], "" })
        {
            Assert.IsNull((await ReadAsync(name)).KernelAnswer, name);
        }
    }

    private static (int, int) Counts((List<EvidenceBundle> Bundles, List<string> Problems) read) => (read.Bundles.Count, read.Problems.Count);
}
