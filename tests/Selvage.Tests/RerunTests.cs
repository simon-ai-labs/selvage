namespace Selvage.Tests;

// issue 198
/// <summary>Why a proof is run although proofs are kept where they can be.</summary>
[TestClass]
public sealed class RerunTests
{
    private const string Hull = """
        -- System.Private.CoreLib, Version=11.0.0.0 SHA-256 {library}
        def proofSha256 : String := "{digest}"
          entry := 0x06000001
            -- A::One
            ⟨0x06000001, 0x02000002, [0x02, 0x28, 0x02, 0x00, 0x00, 0x06,
              0x1F, 0x64, 0x2A]⟩,
            -- A::Two
            ⟨0x06000002, 0x02000002, [0x2A]⟩]
          texts := [(0x0600000100000000, [65])]
        """;

    private static string File(string digest = "a", char library = '0') => Hull.Replace("{digest}", digest).Replace("{library}", new string(library, 64));

    private static JobEvidence Evidence(string contract = "c", string tree = "p", string sdk = "11.0.100", bool? fresh = true) => new()
    {
        Schema = JobEvidence.SchemaId, ContractSha256 = contract, ProofTreeSha256 = tree, FreshProof = fresh, Tool = new ToolIdentity { LeanToolchain = "l", SelvageVersion = "1", SdkVersion = sdk },
    };

    private static string Reason(JobEvidence? before, string? hull, bool found = true, bool named = true)
        => Rerun.Reason(new EarlierRun(found, before, hull), named, Evidence(), File());

    [TestMethod]
    public void FirstReasonThatAppliesIsNamed()
    {
        Assert.AreEqual(Rerun.New, Reason(null, null, found: false, named: false));
        Assert.AreEqual(Rerun.Unlisted, Reason(null, null, found: false), "Another copy of the project recorded a proof.");
        Assert.AreEqual(Rerun.Format, Reason(null, File()));
        Assert.AreEqual(Rerun.Format, Reason(Evidence() with { Schema = "selvage.evidence/1" }, File()));
        Assert.AreEqual(Rerun.NotProven, Reason(Evidence(contract: "other", fresh: null), File()));
        Assert.AreEqual(Rerun.Contract, Reason(Evidence(contract: "other", tree: "other"), File()));
        Assert.AreEqual(Rerun.Library, Reason(Evidence(tree: "other", sdk: "other"), File()));
        Assert.AreEqual(Rerun.Tools, Reason(Evidence(sdk: "other"), File("b")));
        Assert.AreEqual(Rerun.Tools, Reason(Evidence(), File(library: '1')));
        Assert.AreEqual(Rerun.Tokens, Reason(Evidence(fresh: false), File("b").Replace("0x06000002", "0x06000009").Replace("0x28, 0x02,", "0x28, 0x09,")));
        Assert.AreEqual(Rerun.Program, Reason(Evidence(), File("b").Replace("0x1F, 0x64", "0x1F, 0x65")));
        Assert.AreEqual(Rerun.Program, Reason(Evidence(), null), "Without the earlier proof file nobody knows better.");
        Assert.AreEqual(Rerun.Unlisted, Reason(Evidence(), File()));
    }

    // issue 168
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void KeptProofKnowsWhetherItsHintsWereSearched(bool searched)
    {
        var before = EvidenceJson.Read<JobEvidence>(EvidenceJson.Write(Evidence() with
        {
            Rule = "R", Profile = "p", CatalogVersion = "1", StatementKind = "k", ProofModule = "m", ProofTheorem = "t", HullSha256 = "h", Searched = searched, Unreached = searched ? [7] : null,
        }));
        var known = EarlierRun.Searched(before, "h");
        Assert.AreEqual(searched, known!.Searched);
        Assert.AreEqual(searched ? 7 : null, known.Unreached?.Single());
        Assert.IsNull(EarlierRun.Searched(before, "other"), "Another proof file has other branches.");
        Assert.IsNull(EarlierRun.Searched(before with { FreshProof = null }, "h"));
        Assert.IsNull(EarlierRun.Searched(before with { Schema = "selvage.evidence/7" }, "h"), "It could not say that a search was left out.");
        Assert.IsNull(EarlierRun.Searched(before with { HullSha256 = null }, null));
        Assert.IsNull(EarlierRun.Searched(null, "h"));
    }

    // issue 168
    [TestMethod]
    public void HintsAreSearchedOnlyIfNothingStandsAgainstARule()
    {
        Assert.IsTrue(RunDecisions.IsClear(Evidence()));
        Assert.IsTrue(RunDecisions.IsClear(Evidence(fresh: false) with { Observations = new Observations() }));
        Assert.IsFalse(RunDecisions.IsClear(Evidence(fresh: null)));
        Assert.IsFalse(RunDecisions.IsClear(Evidence() with { Failure = new PipelineFailure(ResultStatus.Error, "SEL4010", "m") }));
        Assert.IsFalse(RunDecisions.IsClear(Evidence() with { Observations = new Observations { Counterexample = new Counterexample() } }));
        Assert.IsFalse(RunDecisions.IsClear(Evidence() with { Observations = new Observations { ExampleConflict = "x" } }));
        Assert.IsFalse(RunDecisions.IsClear(Evidence() with { Observations = new Observations { ProbeError = "x" } }));
    }

    [TestMethod]
    public void OnlyTokensAreEqualAfterTheyMoved()
    {
        static string Moved(string from, string to) => Rerun.Normalised(File("b").Replace(from, to));
        var normal = Rerun.Normalised(File());
        Assert.AreEqual(normal, Rerun.Normalised(File("b")), "The digest follows from the rest.");
        Assert.AreEqual(normal, Moved("0x02000002", "0x02000007"), "a token in the tables");
        Assert.AreNotEqual(normal, Moved("0x06000002", "0x06000001"), "two tokens became one");
        Assert.AreNotEqual(normal, Moved("0x06000002", "0x06000009"), "the bytes still name the old one");
        Assert.AreNotEqual(normal, Moved("0x1F, 0x64", "0x1F, 0x65"), "a constant");
        Assert.AreNotEqual(normal, Moved("0x0600000100000000", "0x0600000200000000"), "the number of a text is no token");
        Assert.AreNotEqual(normal, Moved("A::Two", "A::Three"), "a name");
        Assert.DoesNotContain("0x06000001,", normal);
    }

    [TestMethod]
    public void SummaryCountsTheReasonsAndIsSilentIfAllRulesAreNew()
    {
        Assert.IsNull(Rerun.Summary([]));
        Assert.IsNull(Rerun.Summary([Rerun.New, Rerun.New]));
        Assert.AreEqual("1 proof was run: 1 because the contract changed.", Rerun.Summary([Rerun.Contract]));
        Assert.AreEqual("4 proofs were run: 2 because only metadata tokens moved, 1 because the rule is new, 1 because the method or something it uses changed.",
            Rerun.Summary([Rerun.Program, Rerun.Tokens, Rerun.New, Rerun.Tokens]));
        foreach (var reason in new[] { Rerun.New, Rerun.Format, Rerun.NotProven, Rerun.Contract, Rerun.Library, Rerun.Tools, Rerun.Tokens, Rerun.Program, Rerun.Unlisted })
        {
            Assert.AreNotEqual("", Rerun.Text(reason));
        }
    }

    [TestMethod]
    public async Task EarlierRunIsReadFromItsDirectory()
    {
        using var directory = new TempDirectory();
        Assert.AreEqual(new EarlierRun(false, null, null), await EarlierRun.ReadAsync(directory.Path, default));
        var evidence = Path.Combine(directory.Path, JobFile.Evidence);
        System.IO.File.WriteAllText(evidence, "{");
        Assert.AreEqual(new EarlierRun(true, null, null), await EarlierRun.ReadAsync(directory.Path, default));
        System.IO.File.WriteAllText(evidence, EvidenceJson.Write(Evidence()));
        System.IO.File.WriteAllText(Path.Combine(directory.Path, JobFile.Hull), "hull");
        var read = await EarlierRun.ReadAsync(directory.Path, default);
        Assert.AreEqual("hull", read.Hull);
        Assert.AreEqual("c", read.Evidence!.ContractSha256);
        await Assert.ThrowsAsync<OperationCanceledException>(() => EarlierRun.ReadAsync(directory.Path, new CancellationToken(canceled: true)));
    }
}
