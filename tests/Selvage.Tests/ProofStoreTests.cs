namespace Selvage.Tests;

/// <summary>The local proof store (issue 378): an entry counts only for exactly the proof it was made for, and only if nobody has changed it.</summary>
[TestClass]
public sealed class ProofStoreTests
{
    private const string Sha = "b284200316caec88a74e0c0d0dc8f1f13018c11af75249c7de17170187db2aa9";
    private static readonly string[] Axioms = ["propext", "Quot.sound"];
    private static readonly ProofContext Context = new("1", "lean", "library", "lock");
    private static readonly ExpectedProof Expected = new("SelvageGenerated.I01.required", new string('a', 64), Sha);
    private static readonly Observations Seen = new() { CandidatesTried = 3, InDomain = 2 };

    private static ProofStore Open(string home, ProofContext? context = null)
    {
        var (store, problem) = ProofStore.Open(home, context ?? Context, Axioms);
        Assert.IsNull(problem);
        return store!;
    }

    private static string Entry(string home) => Directory.GetFiles(ProofStore.DirectoryIn(home), "*.json").Single();

    private static string? Put(ProofStore store, ExpectedProof? expected = null, string? raw = null) => store.Put(expected ?? Expected, raw ?? EvidenceSamples.Raw(), "r1", new string('c', 64), 12, Seen);

    [TestMethod]
    public void AnAcceptedProofIsFoundAgainWithItsOrigin()
    {
        using var home = new TempDirectory();
        Assert.AreEqual(StoreOutcome.Miss, Open(home.Path).Find(Expected).Outcome);
        Assert.IsNull(Put(Open(home.Path)));
        var (outcome, entry, problem) = Open(home.Path).Find(Expected);
        Assert.AreEqual((StoreOutcome.Hit, null), (outcome, problem));
        Assert.AreEqual(("r1", new string('c', 64), 12L, 3), (entry!.Run, entry.AssemblySha256, entry.DurationMs, entry.Observations!.CandidatesTried));
        Assert.AreEqual(EvidenceSamples.Raw(), entry.RawReport);
        Assert.AreEqual(ProofStore.CurrentRuntime, entry.Runtime);
        Assert.IsFalse(Directory.GetFiles(ProofStore.DirectoryIn(home.Path)).Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)));
        if (!OperatingSystem.IsWindows())
        {
            Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(home.Path, "proof-store-key")));
        }
    }

    [TestMethod]
    public void AReportThatShowsNoProofIsNeverKept()
    {
        using var home = new TempDirectory();
        var store = Open(home.Path);
        foreach (var (raw, why) in new[]
        {
            (EvidenceSamples.Raw(failureKind: "unsolved-goal"), "does not say that Lean accepted"), (EvidenceSamples.Raw(id: "I02"), "another theorem"), (EvidenceSamples.Raw(sha: new string('0', 64)), "another theorem"),
            (EvidenceSamples.Raw(satisfiable: false), "another theorem"), (EvidenceSamples.Raw(axioms: "propext, sorryAx"), "sorryAx"), ("{}", ""), ("not json", ""),
        })
        {
            StringAssert.Contains(Put(store, raw: raw), why);
        }

        Assert.IsFalse(Directory.Exists(ProofStore.DirectoryIn(home.Path)));
    }

    /// <summary>A proof says more than its theorem: whether the preconditions at calls hold and whether other threads may write. An entry counts only if it says exactly what is asked (issues 293, 352 and 378).</summary>
    [TestMethod]
    public void AProofCountsOnlyForAllThatIsAskedOfIt()
    {
        const string space = "SelvageGenerated.I01";
        var plain = EvidenceSamples.Raw();
        var free = System.Text.Json.Nodes.JsonNode.Parse(plain)!.AsObject();
        free["output"] = free["output"]!.GetValue<string>() + EvidenceSamples.Message("information", 45, $"{space}.independent : Selvage.Program.Independent {space}.Extracted.body") + "\n"
            + EvidenceSamples.Message("information", 46, $"'{space}.independent' does not depend on any axioms") + "\n";
        using var home = new TempDirectory();
        var store = Open(home.Path);
        StringAssert.Contains(Put(store, Expected with { Independent = true }), "another theorem");
        StringAssert.Contains(Put(store, Expected with { Calls = true }), "another theorem");
        StringAssert.Contains(Put(store, raw: free.ToJsonString()), "another theorem");

        Assert.IsNull(Put(store, Expected with { Independent = true }, free.ToJsonString()));
        Assert.AreEqual(StoreOutcome.Hit, store.Find(Expected with { Independent = true }).Outcome);
        Assert.AreEqual(StoreOutcome.Rejected, store.Find(Expected).Outcome);
    }

    /// <summary>Every field of an entry, one after another. The seal is the one of the entry that was not changed.</summary>
    [TestMethod]
    public void AChangedEntryIsRefusedAndDeleted()
    {
        Func<StoredProof, StoredProof>[] forgeries =
        [
            e => e with { Theorem = "SelvageGenerated.I02.required" }, e => e with { HullSha256 = new string('0', 64) }, e => e with { ProofSha256 = new string('0', 64) }, e => e with { Context = "x" },
            e => e with { RawReport = EvidenceSamples.Raw(axioms: "propext") }, e => e with { RawReport = e.RawReport[..^20] }, e => e with { Run = "r2" }, e => e with { AssemblySha256 = Sha }, e => e with { DurationMs = 0 },
            e => e with { Observations = new Observations() }, e => e with { Observations = null }, e => e with { Runtime = "another" }, e => e with { Seal = "" }, e => e with { Seal = new string('0', 64) },
        ];
        foreach (var forge in forgeries)
        {
            using var home = new TempDirectory();
            Put(Open(home.Path));
            var file = Entry(home.Path);
            File.WriteAllText(file, EvidenceJson.Write(forge(EvidenceJson.Read<StoredProof>(File.ReadAllText(file)))));
            var (outcome, entry, problem) = Open(home.Path).Find(Expected);
            Assert.AreEqual(StoreOutcome.Rejected, outcome);
            Assert.IsNull(entry);
            StringAssert.Contains(problem, "was changed");
            Assert.AreEqual(StoreOutcome.Miss, Open(home.Path).Find(Expected).Outcome, "The refused entry is gone.");
        }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("{}")]
    [DataRow("""{"schema":"selvage.proof-store/1","verified":true}""")]
    public void AnIncompleteEntryIsRefused(string text)
    {
        using var home = new TempDirectory();
        Put(Open(home.Path));
        File.WriteAllText(Entry(home.Path), text);
        var found = Open(home.Path).Find(Expected);
        Assert.AreEqual(StoreOutcome.Rejected, found.Outcome);
        StringAssert.StartsWith(found.Problem, "is incomplete");
    }

    [TestMethod]
    public void AnEntryOfAnotherSchemaIsLeftAloneAndNotUsed()
    {
        using var home = new TempDirectory();
        Put(Open(home.Path));
        File.WriteAllText(Entry(home.Path), File.ReadAllText(Entry(home.Path)).Replace("proof-store/1", "proof-store/2", StringComparison.Ordinal));
        Assert.AreEqual(StoreOutcome.Incompatible, Open(home.Path).Find(Expected).Outcome);
        Assert.IsTrue(File.Exists(Entry(home.Path)));
    }

    /// <summary>The attacker copies a complete store. The key stays behind, so nothing in the copy counts.</summary>
    [TestMethod]
    public void AStoreFromAnotherMachineIsRefused()
    {
        using var theirs = new TempDirectory();
        using var mine = new TempDirectory();
        Put(Open(theirs.Path));
        var store = Open(mine.Path);
        Directory.CreateDirectory(ProofStore.DirectoryIn(mine.Path));
        File.Copy(Entry(theirs.Path), Path.Combine(ProofStore.DirectoryIn(mine.Path), Path.GetFileName(Entry(theirs.Path))));
        Assert.AreEqual(StoreOutcome.Rejected, store.Find(Expected).Outcome);
    }

    /// <summary>A sealed entry under the name of another proof: the seal is right, what it is about is not.</summary>
    [TestMethod]
    public void ASealedEntryOfAnotherProofIsRefused()
    {
        using var home = new TempDirectory();
        var store = Open(home.Path);
        Put(store);
        var first = Entry(home.Path);
        var other = Expected with { ProofSha256 = new string('d', 64) };
        Put(store, other, EvidenceSamples.Raw(sha: new string('d', 64)));
        var second = Directory.GetFiles(ProofStore.DirectoryIn(home.Path)).Single(f => f != first);
        File.Copy(second, first, overwrite: true);
        var found = store.Find(Expected);
        Assert.AreEqual(StoreOutcome.Rejected, found.Outcome);
        StringAssert.Contains(found.Problem, "belongs to another proof file");
        Assert.AreEqual(StoreOutcome.Hit, store.Find(other).Outcome, "The neighbour is untouched.");
        Assert.AreEqual(StoreOutcome.Rejected, store.Find(other with { HullSha256 = new string('b', 64) }).Outcome);
    }

    [TestMethod]
    public void OtherToolsAskForAnotherEntry()
    {
        using var home = new TempDirectory();
        Put(Open(home.Path));
        foreach (var other in new[] { Context with { SelvageVersion = "2" }, Context with { LeanToolchain = "x" }, Context with { ProofLibrarySha256 = "x" }, Context with { LockSha256 = "x" } })
        {
            Assert.AreEqual(StoreOutcome.Miss, Open(home.Path, other).Find(Expected).Outcome);
        }
    }

    /// <summary>The lock no longer allows an axiom, and the caller knows it: the report is judged again on every use.</summary>
    [TestMethod]
    public void TheReportIsJudgedAgainWhenItIsRead()
    {
        using var home = new TempDirectory();
        Put(Open(home.Path));
        var (strict, _) = ProofStore.Open(home.Path, Context, ["propext"]);
        var found = strict!.Find(Expected);
        Assert.AreEqual(StoreOutcome.Rejected, found.Outcome);
        StringAssert.Contains(found.Problem, "Quot.sound");
    }

    [TestMethod]
    public void AKeyThatIsNoneClosesTheStore()
    {
        using var home = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(home.Path, "proof-store-key"));
        File.WriteAllText(Path.Combine(home.Path, "proof-store-key", "key"), "short");
        var (store, problem) = ProofStore.Open(home.Path, Context, Axioms);
        Assert.IsNull(store);
        StringAssert.Contains(problem, "is not a key of Selvage");
        File.WriteAllText(Path.Combine(home.Path, "file"), "");
        Assert.IsNotNull(ProofStore.Open(Path.Combine(home.Path, "file"), Context, Axioms).Problem);
    }

    [TestMethod]
    public void AnEntryThatIsADirectoryIsUnavailable()
    {
        using var home = new TempDirectory();
        var store = Open(home.Path);
        Put(store);
        var file = Entry(home.Path);
        File.Delete(file);
        Directory.CreateDirectory(file);
        Assert.AreEqual(StoreOutcome.Unavailable, store.Find(Expected).Outcome);
        Assert.IsNotNull(Put(store));
        Assert.AreEqual(0, Directory.GetFiles(ProofStore.DirectoryIn(home.Path), "*.json").Length);
    }

    [TestMethod]
    public async Task WritersAndReadersAtTheSameTimeSeeWholeEntriesOnly()
    {
        // All of them open a new store, so the key is made by several at once as well.
        using var home = new TempDirectory();
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            var store = Open(home.Path);
            for (var n = 0; n < 50; n++)
            {
                if (i % 2 == 0)
                {
                    _ = Put(store);
                }
                else
                {
                    var found = store.Find(Expected);
                    Assert.IsTrue(found.Outcome is StoreOutcome.Hit or StoreOutcome.Miss, found.Problem);
                }
            }
        }));
        await Task.WhenAll(tasks);
        Assert.AreEqual(StoreOutcome.Hit, Open(home.Path).Find(Expected).Outcome);
    }

    [TestMethod]
    public void TheOldestEntriesGoFirst()
    {
        using var home = new TempDirectory();
        Assert.AreEqual((0, 0L), ProofStore.Trim(home.Path, 100));
        var directory = Directory.CreateDirectory(ProofStore.DirectoryIn(home.Path)).FullName;
        foreach (var (name, age) in new[] { ("old.json", 3), ("middle.json", 2), ("new.json", 1), ("left.tmp", 5), ("at-work.tmp", 0) })
        {
            File.WriteAllText(Path.Combine(directory, name), new string('x', 10));
            File.SetLastWriteTimeUtc(Path.Combine(directory, name), DateTime.UtcNow.AddHours(-age));
        }

        Assert.AreEqual((2, 20L), ProofStore.Trim(home.Path, 25));
        CollectionAssert.AreEquivalent(new[] { "middle.json", "new.json", "at-work.tmp" }, Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
        Assert.AreEqual((0, 0L), ProofStore.Trim(home.Path, 0));
        Assert.IsEmpty(Directory.GetFiles(directory));
    }
}
