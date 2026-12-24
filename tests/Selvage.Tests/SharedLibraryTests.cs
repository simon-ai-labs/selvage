using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>The compiled Lean library that the projects of a machine share. The build of it is a stand-in; the real one runs in the end-to-end tests.</summary>
[TestClass]
public sealed class SharedLibraryTests
{
    private const string Toolchain = "leanprover/lean4:v4.37.1";
    private const string Olean = ".lake/build/lib/lean/Selvage.olean";

    private readonly string _root = Directory.CreateTempSubdirectory("selvage-shared-").FullName;
    private readonly StringWriter _output = new();
    private int _builds;

    [TestCleanup]
    public void Remove() => Directory.Delete(_root, recursive: true);

    private string Home => Path.Combine(_root, "home");

    private string Library(string content = "import Selvage.Expr\n")
    {
        var library = Directory.CreateDirectory(Path.Combine(_root, "lean")).FullName;
        Directory.CreateDirectory(Path.Combine(library, "Selvage"));
        File.WriteAllText(Path.Combine(library, "Selvage.lean"), content);
        File.WriteAllText(Path.Combine(library, "Selvage", "Expr.lean"), "-- expr\n");
        return library;
    }

    private static ProcessResult Ended(int code) => new(code, "", "", false, TimeSpan.Zero, "lake build Selvage");

    private async Task<ProcessResult?> ProvideAsync(string project, string library, int exitCode = 0, string toolchain = Toolchain)
        => await new SharedLibrary(Home, toolchain, async directory =>
        {
            _builds++;
            StringAssert.Contains(await File.ReadAllTextAsync(Path.Combine(directory, "lakefile.toml")), "name = \"selvage_proofs\"");
            Assert.AreEqual(toolchain + "\n", await File.ReadAllTextAsync(Path.Combine(directory, "lean-toolchain")));
            var olean = Path.Combine(directory, Olean);
            Directory.CreateDirectory(Path.GetDirectoryName(olean)!);
            await File.WriteAllTextAsync(olean, "compiled " + await File.ReadAllTextAsync(Path.Combine(directory, "Selvage.lean")));
            return Ended(exitCode);
        }, _output).ProvideAsync(Path.Combine(_root, project), library);

    private string Compiled(string project) => File.ReadAllText(Path.Combine(_root, project, Olean));

    private string Entry() => Directory.GetDirectories(Path.Combine(Home, "library")).Single();

    [TestMethod]
    public async Task TheSecondProjectGetsACopyWithoutABuild()
    {
        var library = Library();
        Assert.IsNull(await ProvideAsync("a", library));
        Assert.IsNull(await ProvideAsync("b", library));

        Assert.AreEqual(1, _builds);
        Assert.AreEqual("compiled import Selvage.Expr\n", Compiled("a"));
        Assert.AreEqual(Compiled("a"), Compiled("b"));
        Assert.HasCount(2, _output.ToString().Split("once for this machine"));
    }

    [TestMethod]
    public async Task AnotherContentOrAnotherLeanIsAnotherEntry()
    {
        await ProvideAsync("a", Library());
        await ProvideAsync("b", Library("-- changed\n"));
        await ProvideAsync("c", Library(), toolchain: "leanprover/lean4:v4.38.0");

        Assert.AreEqual(3, _builds);
        Assert.AreEqual("compiled -- changed\n", Compiled("b"));
        Assert.HasCount(3, Directory.GetDirectories(Path.Combine(Home, "library")));
    }

    [TestMethod]
    [DataRow("file", DisplayName = "a changed file")]
    [DataRow("missing", DisplayName = "a missing file")]
    [DataRow("manifest", DisplayName = "no list of digests")]
    [DataRow("outside", DisplayName = "a path outside the build directory")]
    [DataRow("line", DisplayName = "a line that is none")]
    public async Task AnEntryThatIsNotWhatWasBuiltIsReportedAndBuiltAgain(string change)
    {
        var library = Library();
        await ProvideAsync("a", library);
        var manifest = Path.Combine(Entry(), "files.sha256");
        switch (change)
        {
            case "file": File.AppendAllText(Path.Combine(Entry(), Olean), "altered"); break;
            case "missing": File.Delete(Path.Combine(Entry(), Olean)); break;
            case "manifest": File.Delete(manifest); break;
            case "outside": File.WriteAllText(manifest, File.ReadAllText(manifest).Replace(Olean, ".lake/build/../../Selvage.lean", StringComparison.Ordinal)); break;
            default: File.WriteAllText(manifest, "x\n"); break;
        }

        Assert.IsNull(await ProvideAsync("b", library));

        Assert.AreEqual(2, _builds);
        Assert.AreEqual(Compiled("a"), Compiled("b"));
        StringAssert.Contains(_output.ToString(), "is not the one that was built there; it is built again.");
    }

    [TestMethod]
    public async Task AFailedBuildIsReturnedAndLeavesNoEntry()
    {
        var library = Library();
        Assert.AreEqual(1, (await ProvideAsync("a", library, exitCode: 1))!.ExitCode);
        Assert.IsFalse(File.Exists(Path.Combine(_root, "a", Olean)));

        // What the failed run left behind is not taken for a library.
        Assert.IsNull(await ProvideAsync("a", library));
        Assert.AreEqual(2, _builds);
        Assert.AreEqual("compiled import Selvage.Expr\n", Compiled("a"));
    }
}
