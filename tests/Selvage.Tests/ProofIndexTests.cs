namespace Selvage.Tests;

[TestClass]
public sealed class ProofIndexTests
{
    private static readonly ProofContext Context = new("1", "lean", "library", "lock");

    [TestMethod]
    public async Task RowsBindEveryHeaderFieldAndSurviveIndependentWrites()
    {
        using var root = new TempDirectory();
        var path = Path.Join(root.Path, ProofIndex.FileName);
        using var log = new StringWriter();
        ProofIndex Read() => new(path, Context, log, true);
        var first = Read();
        var second = Read();
        await Task.WhenAll(first.UpdateAsync(new Dictionary<string, string?> { ["Z"] = "proof" }, default),
            second.UpdateAsync(new Dictionary<string, string?> { ["A"] = "other" }, default));
        var both = Read();
        Assert.IsTrue(both.Matches("Z", "proof"));
        Assert.IsTrue(both.Matches("A", "other"));
        Assert.IsFalse(both.Matches("A", "proof"));
        Assert.IsFalse(new ProofIndex(path, Context, log, false).Matches("Z", "proof"));
        var text = File.ReadAllText(path);
        StringAssert.StartsWith(text, "{\n  \"schema\": \"selvage.proofs/1\"");
        Assert.IsFalse(text.Contains('\r'));
        Assert.IsTrue(text.IndexOf("\"A\"", StringComparison.Ordinal) < text.IndexOf("\"Z\"", StringComparison.Ordinal));
        Assert.IsTrue(log.ToString().Trim() is "" or "Selvage: waiting for another build to finish updating the proof file.", log.ToString());

        foreach (var header in new[] { "selvageVersion", "leanToolchain", "proofLibrarySha256", "lockSha256" })
        {
            var json = JsonNode.Parse(text)!;
            json[header] = "changed";
            File.WriteAllText(path, json.ToJsonString());
            var updated = header switch
            {
                "selvageVersion" => Context with { SelvageVersion = "changed" },
                "leanToolchain" => Context with { LeanToolchain = "changed" },
                "proofLibrarySha256" => Context with { ProofLibrarySha256 = "changed" },
                _ => Context with { LockSha256 = "changed" },
            };
            Assert.IsFalse(new ProofIndex(path, updated, log, true).Matches("Z", "proof"), header);
            Assert.IsFalse(Read().Matches("Z", "proof"));
        }

        File.WriteAllText(path, text);
        await both.UpdateAsync(new Dictionary<string, string?> { ["A"] = null }, default);
        Assert.IsEmpty(JsonNode.Parse(File.ReadAllText(path))!["proofs"]!.AsObject());
    }

    [TestMethod]
    public async Task InvalidIndexWarnsAndIsReplaced()
    {
        using var root = new TempDirectory();
        var path = Path.Join(root.Path, ProofIndex.FileName);
        foreach (var broken in new[] { "<<<<<<< HEAD", """{"schema":"future"}""", """{"schema":"selvage.proofs/1","proofs":{"A":null}}""" })
        {
            using var log = new StringWriter();
            File.WriteAllText(path, broken);
            var index = new ProofIndex(path, Context, log, true);
            Assert.IsFalse(index.Matches("A", "proof"));
            StringAssert.Contains(log.ToString(), "warning SEL1103");
            await index.UpdateAsync(new Dictionary<string, string?> { ["A"] = "proof" }, default);
            Assert.IsTrue(new ProofIndex(path, Context, log, true).Matches("A", "proof"));
            Assert.IsFalse(log.ToString().Contains("SEL1104", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public async Task FailedWriteWarnsAndCancellationPropagates()
    {
        using var root = new TempDirectory();
        using var log = new StringWriter();
        var path = Directory.CreateDirectory(Path.Join(root.Path, ProofIndex.FileName)).FullName;
        var index = new ProofIndex(path, Context, log, true);
        var decisions = new Dictionary<string, string?> { ["A"] = "proof" };
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => index.UpdateAsync(decisions, new CancellationToken(true)));
        await index.UpdateAsync(decisions, default);
        StringAssert.Contains(log.ToString(), "warning SEL1104");
        Assert.IsEmpty(Directory.GetFiles(root.Path, "*.tmp"));
    }

    [TestMethod]
    public void LibraryUsesPortableNamesAndLineEndings()
    {
        using var root = new TempDirectory();
        File.WriteAllText(Path.Join(root.Path, "Selvage.lean"), "import Selvage.A\n");
        var module = Path.Join(Directory.CreateDirectory(Path.Join(root.Path, "Selvage")).FullName, "A.lean");
        File.WriteAllText(module, "one\r\ntwo\r\n");
        var before = ProofContext.LibraryDigest(root.Path);
        File.WriteAllText(module, "one\ntwo\n");
        File.WriteAllText(Path.Join(root.Path, "lakefile.toml"), "local");
        Assert.AreEqual(before, ProofContext.LibraryDigest(root.Path));
        File.Move(module, Path.Join(root.Path, "Selvage", "B.lean"));
        Assert.AreNotEqual(before, ProofContext.LibraryDigest(root.Path));
    }

    [TestMethod]
    public async Task GitMergesIndependentMethodsAndCannotTransferApprovalToAnotherLibrary()
    {
        using var root = new TempDirectory();
        using var log = new StringWriter();
        async Task<string> Write(string file, string first, string last)
        {
            var path = Path.Join(root.Path, file);
            var index = new ProofIndex(path, Context, log, true);
            await index.UpdateAsync(new Dictionary<string, string?> { ["A"] = first, ["B"] = "b", ["C"] = last }, default);
            return path;
        }

        var common = await Write("base.json", "a", "c");
        var right = await Write("right.json", "a", "changed");
        async Task Merge(string left)
        {
            using var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git")
            {
                ArgumentList = { "merge-file", left, common, right },
                UseShellExecute = false,
            })!;
            await git.WaitForExitAsync();
            Assert.AreEqual(0, git.ExitCode);
        }

        var methods = await Write("methods.json", "new", "c");
        await Merge(methods);
        var merged = new ProofIndex(methods, Context, log, true);
        Assert.IsTrue(merged.Matches("A", "new"));
        Assert.IsTrue(merged.Matches("C", "changed"));

        // A branch updates only the header before reproving. Git can silently import a line below it.
        var library = Path.Join(root.Path, "library.json");
        var document = JsonNode.Parse(File.ReadAllText(common))!;
        document["proofLibrarySha256"] = "next";
        File.WriteAllText(library, EvidenceJson.Write(document));
        await Merge(library);
        var next = Context with { ProofLibrarySha256 = "next" };
        var updated = new ProofIndex(library, next, log, true);
        Assert.IsFalse(updated.Matches("C", "changed"));
        await updated.UpdateAsync(new Dictionary<string, string?> { ["C"] = "changed" }, default);
        Assert.IsTrue(new ProofIndex(library, next, log, true).Matches("C", "changed"));
    }
}
