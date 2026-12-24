namespace Selvage.Tests;

[TestClass]
public sealed class ToolchainTests
{
    [TestMethod]
    [DataRow(28, 32L, 8, DisplayName = "many cores, 32 GB: memory is the limit")]
    [DataRow(4, 64L, 4, DisplayName = "few cores: cores are the limit")]
    [DataRow(8, 2L, 1, DisplayName = "very little memory: at least one worker")]
    [DataRow(1, 16L, 1, DisplayName = "one core")]
    public void LeanWorkersFollowMemoryAndCores(int processors, long gigabytes, int expected)
        => Assert.AreEqual(expected, Toolchain.LeanWorkers(processors, gigabytes << 30));

    [TestMethod]
    public void WorkersStayBetweenOneAndTheCoresAtEveryLimit()
    {
        const long four = 4L << 30;
        foreach (var processors in new[] { int.MinValue, -1, 0, 1, 2, 8, int.MaxValue })
        {
            foreach (var memory in new[] { long.MinValue, -four, -1, 0, four - 1, four, (2 * four) - 1, 2 * four, 9 * four, long.MaxValue })
            {
                var expected = (int)Math.Clamp(memory / four, 1, Math.Max(1, processors));
                Assert.AreEqual(expected, Toolchain.LeanWorkers(processors, memory), $"{processors} cores, {memory} bytes");
                Assert.AreEqual(expected, Toolchain.Workers(null, processors, memory), $"{processors} cores, {memory} bytes, nothing set");
            }

            foreach (var set in new[] { int.MinValue, -1, 0, 1, 2, 7, 8, 9, int.MaxValue })
            {
                Assert.AreEqual(Math.Clamp(set, 1, Math.Max(1, processors)), Toolchain.Workers(set, processors, 2 * four), $"{processors} cores, {set} set");
            }
        }
    }
}

[TestClass]
public sealed class ProofPolicyScopeTests
{
    [TestMethod]
    public void ViolationsOnlyCountForFilesTheProofImports()
    {
        var root = Directory.CreateTempSubdirectory("selvage-policy").FullName;
        Directory.CreateDirectory(Path.Combine(root, "App"));
        File.WriteAllText(Path.Combine(root, "App", "Done.lean"), "import App.Helper\ntheorem a : True := trivial\n");
        File.WriteAllText(Path.Combine(root, "App", "Helper.lean"), "theorem h : True := trivial\n");
        File.WriteAllText(Path.Combine(root, "App", "Open.lean"), "theorem b : True := by\n  sorry\n");
        var all = Selvage.Cli.Pipeline.ProofPolicy.Check(root);
        Assert.HasCount(1, all);
        Assert.IsEmpty(Selvage.Cli.Pipeline.ProofPolicy.Relevant(all, root, ["App.Done", null]));
        Assert.HasCount(1, Selvage.Cli.Pipeline.ProofPolicy.Relevant(all, root, ["App.Open"]));
        File.WriteAllText(Path.Combine(root, "App", "Helper.lean"), "theorem h : True := by\n  sorry\n");
        Assert.HasCount(1, Selvage.Cli.Pipeline.ProofPolicy.Relevant(Selvage.Cli.Pipeline.ProofPolicy.Check(root), root, ["App.Done"]),
            "A sorry in an imported file affects the rule.");
        Directory.Delete(root, recursive: true);
    }
}
