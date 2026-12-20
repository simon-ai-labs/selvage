using Sizzle.Cli;

namespace Sizzle.Tests;

[TestClass]
public sealed class ToolchainTests
{
    [TestMethod]
    [DataRow(28, 32L, 8, DisplayName = "viele Kerne, 32 GB: Speicher begrenzt")]
    [DataRow(4, 64L, 4, DisplayName = "wenige Kerne: Kerne begrenzen")]
    [DataRow(8, 2L, 1, DisplayName = "sehr wenig Speicher: mindestens ein Arbeiter")]
    [DataRow(1, 16L, 1, DisplayName = "ein Kern")]
    public void LeanWorkersFollowMemoryAndCores(int processors, long gigabytes, int expected)
        => Assert.AreEqual(expected, Toolchain.LeanWorkers(processors, gigabytes << 30));
}

[TestClass]
public sealed class ProofPolicyScopeTests
{
    [TestMethod]
    public void ViolationsOnlyCountForFilesTheProofImports()
    {
        var root = Directory.CreateTempSubdirectory("sizzle-policy").FullName;
        Directory.CreateDirectory(Path.Combine(root, "App"));
        File.WriteAllText(Path.Combine(root, "App", "Done.lean"), "import App.Helper\ntheorem a : True := trivial\n");
        File.WriteAllText(Path.Combine(root, "App", "Helper.lean"), "theorem h : True := trivial\n");
        File.WriteAllText(Path.Combine(root, "App", "Open.lean"), "theorem b : True := by\n  sorry\n");
        var all = Sizzle.Cli.Pipeline.ProofPolicy.Check(root);
        Assert.HasCount(1, all);
        Assert.IsEmpty(Sizzle.Cli.Pipeline.ProofPolicy.Relevant(all, root, ["App.Done", null]));
        Assert.HasCount(1, Sizzle.Cli.Pipeline.ProofPolicy.Relevant(all, root, ["App.Open"]));
        File.WriteAllText(Path.Combine(root, "App", "Helper.lean"), "theorem h : True := by\n  sorry\n");
        Assert.HasCount(1, Sizzle.Cli.Pipeline.ProofPolicy.Relevant(Sizzle.Cli.Pipeline.ProofPolicy.Check(root), root, ["App.Done"]),
            "Ein sorry in einer importierten Datei betrifft die Regel.");
        Directory.Delete(root, recursive: true);
    }
}
