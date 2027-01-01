namespace Selvage.E2E.Tests;

/// <summary>The preparation of the end-to-end tests themselves: where their compiled Lean library comes from.</summary>
[TestClass]
public sealed class HarnessTests
{
    // issue 446
    [TestMethod]
    public void NamedDirectoryWithoutACompiledLibraryEndsTheRun()
    {
        var empty = E2E.NewDirectory("empty");
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => E2E.CheckedLibrary(empty));
        StringAssert.StartsWith(error.Message, $"{E2E.LibraryVariable} names '{empty}', which holds no compiled Lean library.");
        Assert.IsNull(E2E.CheckedLibrary(null));
        Assert.IsNull(E2E.CheckedLibrary(""));
    }

    /// <summary>With a library that is handed over the first verification compiles nothing, and a change to the copy stays in it.</summary>
    // issue 446
    [TestMethod]
    public async Task LibraryThatWasHandedOverIsNotCompiledAgain()
    {
        var sample = await Shared.SampleAsync();
        Assert.AreEqual(E2E.ProofRoot, E2E.CheckedLibrary(E2E.ProofRoot), "The first verification of this run needed it.");
        var proofs = E2E.NewProofRoot("handed-over", E2E.ProofRoot);
        var olean = Path.Combine(".lake", "build", "lib", "lean", "Selvage.olean");
        var compiled = File.GetLastWriteTimeUtc(Path.Combine(proofs, olean));

        var run = await Cli.RunAsync([.. sample.Fixture.Args("verify", sample.Fixture.NewOut("handed-over")).Select(a => a == E2E.ProofRoot ? proofs : a)]);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.DoesNotContain("Building the Lean library", run.All);
        Assert.AreEqual(compiled, File.GetLastWriteTimeUtc(Path.Combine(proofs, olean)));
    }
}
