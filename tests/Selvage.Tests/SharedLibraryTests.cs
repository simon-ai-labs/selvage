using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>The compiled Lean library of a machine (issue 210, ADR-55). The build of it is a stand-in; the real one runs in the end-to-end tests.</summary>
[TestClass]
public sealed class SharedLibraryTests
{
    private const string Toolchain = "leanprover/lean4:v4.37.1";
    private const string Olean = ".lake/build/lib/lean/Selvage.olean";
    private const string Released = "compiled import Selvage.Expr\n";

    private readonly string _root = Directory.CreateTempSubdirectory("selvage-shared-").FullName;
    private readonly StringWriter _output = new();
    private int _builds;

    [TestCleanup]
    public void Remove() => Directory.Delete(_root, recursive: true);

    private string Home => Path.Combine(_root, "home");

    /// <param name="released">What the list of the release says about the compiled file. Null: this library is on no list.</param>
    private string Library(string content = "import Selvage.Expr\n", string? released = null)
    {
        var library = Directory.CreateDirectory(Path.Combine(_root, "lean")).FullName;
        Directory.CreateDirectory(Path.Combine(library, "Selvage"));
        File.WriteAllText(Path.Combine(library, "Selvage.lean"), content);
        File.WriteAllText(Path.Combine(library, "Selvage", "Expr.lean"), "-- expr\n");
        File.WriteAllText(Path.Combine(library, "lean-toolchain"), Toolchain + "\n");
        if (released is not null)
        {
            File.WriteAllText(Path.Combine(library, SharedLibrary.ReleaseList), $"{Hashing.Sha256Hex(Encoding.UTF8.GetBytes(released))} {Olean}\n");
        }

        return library;
    }

    private async Task<(string Directory, string? Problem)> ProvideAsync(string library, string? problem = null, string toolchain = Toolchain, string compiled = "compiled ")
    {
        var place = SharedLibrary.Place(Home, null, library, toolchain);
        return (place, await new SharedLibrary(toolchain, async (directory, ct) =>
        {
            _builds++;
            StringAssert.Contains(await File.ReadAllTextAsync(Path.Combine(directory, "lakefile.toml"), ct), "name = \"selvage_proofs\"");
            Assert.AreEqual(toolchain + "\n", await File.ReadAllTextAsync(Path.Combine(directory, "lean-toolchain"), ct));
            var olean = Path.Combine(directory, Olean);
            Directory.CreateDirectory(Path.GetDirectoryName(olean)!);
            await File.WriteAllTextAsync(olean, compiled + await File.ReadAllTextAsync(Path.Combine(directory, "Selvage.lean"), ct), ct);
            await File.WriteAllTextAsync(olean + ".hash", "1", ct);
            return problem;
        }, _output).ProvideAsync(place, library, CancellationToken.None));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow(Released)]
    public async Task LibraryIsCompiledOnceForAMachine(string? released)
    {
        var library = Library(released: released);
        var (first, problem) = await ProvideAsync(library);
        Assert.IsNull(problem);
        Assert.AreEqual((first, null), await ProvideAsync(library));

        Assert.AreEqual(1, _builds);
        Assert.AreEqual(Released, File.ReadAllText(Path.Combine(first, Olean)));
        Assert.HasCount(2, _output.ToString().Split("once for this machine"));
    }

    [TestMethod]
    public async Task AnotherContentOrAnotherLeanIsAnotherEntry()
    {
        await ProvideAsync(Library());
        var (changed, _) = await ProvideAsync(Library("-- changed\n"));
        await ProvideAsync(Library(), toolchain: "leanprover/lean4:v4.38.0");

        Assert.AreEqual(3, _builds);
        Assert.AreEqual("compiled -- changed\n", File.ReadAllText(Path.Combine(changed, Olean)));
        Assert.HasCount(3, Directory.GetDirectories(Path.Combine(Home, "library")));
    }

    [TestMethod]
    [DataRow(Olean, "altered", Olean, DisplayName = "a changed file")]
    [DataRow(Olean, null, Olean, DisplayName = "a missing file")]
    [DataRow(".lake/build/lib/lean/Init.olean", "x", ".lake/build/lib/lean/Init.olean", DisplayName = "a module more, which Lean would find before its own")]
    [DataRow(".lake/build/lib/lean/Selvage.olean.private", "x", ".lake/build/lib/lean/Selvage.olean.private", DisplayName = "a part of a module more")]
    [DataRow("Selvage/Expr.lean", "x", "Selvage/Expr.lean", DisplayName = "a changed source")]
    [DataRow("lakefile.toml", "x", "lakefile.toml", DisplayName = "a changed lakefile")]
    [DataRow("notes.txt", "x", null, DisplayName = "a file more that Lean does not load")]
    [DataRow(".lake/build/lib/lean/Selvage.olean.hash", "x", null, DisplayName = "a note of Lake")]
    public async Task OnlyAFileThatLeanLoadsOrASourceMakesAnotherLibrary(string file, string? content, string? named)
    {
        foreach (var released in new[] { null, Released })
        {
            (_builds, var library) = (0, Library(released: released));
            var (directory, _) = await ProvideAsync(library);
            var before = _builds;
            var path = Path.Combine(directory, file);
            if (content is null)
            {
                File.Delete(path);
            }
            else
            {
                // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - names given by the rows of the test
                File.WriteAllText(path, content);
            }

            Assert.AreEqual(named, SharedLibrary.Difference(directory, library)?.Replace('\\', '/'));
            Assert.IsNull((await ProvideAsync(library)).Problem);
            Assert.AreEqual(named is null ? 0 : 1, _builds - before);
            Assert.AreEqual(Released, File.ReadAllText(Path.Combine(directory, Olean)));
            Assert.AreEqual(named is not null, _output.ToString().Contains("is not the file that belongs there; the library is compiled again.", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("x\n")]
    [DataRow("")]
    public async Task WithoutAReadableListTheLibraryIsCompiledAgain(string? list)
    {
        var library = Library();
        var (directory, _) = await ProvideAsync(library);
        var own = Path.Combine(directory, "files.sha256");
        if (list is null)
        {
            File.Delete(own);
        }
        else
        {
            File.WriteAllText(own, list);
        }

        Assert.AreEqual("files.sha256", SharedLibrary.Difference(directory, library));
        Assert.IsNull((await ProvideAsync(library)).Problem);
        Assert.AreEqual(2, _builds);
    }

    /// <summary>What this machine compiles is not what was released. Nothing is ever checked against it.</summary>
    [TestMethod]
    public async Task LibraryThatIsNotOnTheListOfTheReleaseIsRefusedWithItsFile()
    {
        var library = Library(released: "something else");
        for (var i = 1; i <= 2; i++)
        {
            var (directory, problem) = await ProvideAsync(library);
            StringAssert.StartsWith(problem, $"{Codes.ToolFailure}: '{Olean}' of the proof library");
            Assert.IsFalse(Directory.Exists(directory));
            Assert.AreEqual(i, _builds);
        }

        Library(released: Released);
        Assert.IsNull((await ProvideAsync(library)).Problem);
    }

    [TestMethod]
    public async Task FailedBuildIsReportedAndLeavesNoLibrary()
    {
        var library = Library();
        var (directory, problem) = await ProvideAsync(library, problem: "SEL4010: Timeout after 7200 s in lake build Selvage; the process tree was terminated."); // issue 487
        Assert.AreEqual("SEL4010: Timeout after 7200 s in lake build Selvage; the process tree was terminated.", problem);
        Assert.IsFalse(Directory.Exists(directory));

        // What the failed run left behind is not taken for a library.
        Assert.IsNull((await ProvideAsync(library)).Problem);
        Assert.AreEqual(2, _builds);
    }

    /// <summary>Without a writable home directory every project has the library in its own output. One that is already in the home directory serves even if nothing can be written there.</summary>
    [TestMethod]
    public void WithoutAHomeDirectoryTheLibraryGoesIntoTheOutput()
    {
        var library = Library();
        var blocked = Path.Combine(_root, "file");
        File.WriteAllText(blocked, "");
        var own = Path.Combine(_root, "out");

        var name = Path.GetFileName(SharedLibrary.Place(Home, own, library, Toolchain));
        Assert.AreEqual(Path.Combine(Home, "library", name), SharedLibrary.Place(Home, own, library, Toolchain));
        Assert.AreEqual(Path.Combine(own, "library", name), SharedLibrary.Place(blocked, own, library, Toolchain));
        Assert.AreEqual(Path.Combine(blocked, "library", name), SharedLibrary.Place(blocked, null, library, Toolchain));
        Assert.IsEmpty(Directory.GetFiles(Path.Combine(Home, "library")));
    }

    /// <summary>A machine that only checks evidence computes the digest that a run with the compiled library writes into it.</summary>
    [TestMethod]
    public async Task DigestOfTheSourcesNeedsNoCompilation()
    {
        var library = Library();
        var (directory, _) = await ProvideAsync(library);
        Assert.AreEqual(ProofDirectory.ProofTreeDigest(directory), await SharedLibrary.SourcesDigestAsync(library, Toolchain, CancellationToken.None));
        Library("-- changed\n");
        Assert.AreNotEqual(ProofDirectory.ProofTreeDigest(directory), await SharedLibrary.SourcesDigestAsync(library, Toolchain, CancellationToken.None));
    }

    [TestMethod]
    public async Task PackageOfItsOwnGetsACopy()
    {
        var (directory, _) = await ProvideAsync(Library());
        await SharedLibrary.CopyAsync(directory, Path.Combine(_root, "own"), CancellationToken.None);
        Assert.AreEqual(Released, File.ReadAllText(Path.Combine(_root, "own", Olean)));
    }

    // issue 210
    [TestMethod]
    public void OnlyTheDirectoryItselfIsTheSamePlace()
    {
        var real = Directory.CreateDirectory(Path.Combine(_root, "real", "lib")).FullName;
        Assert.IsTrue(SharedLibrary.IsSamePlace(real, real + Path.DirectorySeparatorChar));
        Assert.IsFalse(SharedLibrary.IsSamePlace(real, Path.Combine(_root, "real")));
        Assert.IsFalse(SharedLibrary.IsSamePlace(real, Path.Combine(_root, "missing", "lib")));
    }

    /// <summary>On a Mac the directory for temporary files is a link, and Lake names the place behind it. On Windows a link needs a right that a user does not have.</summary>
    // issue 210
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void PlaceBehindALinkIsTheSamePlace()
    {
        var real = Directory.CreateDirectory(Path.Combine(_root, "real", "lib")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(_root, "first"), Path.Combine(_root, "real"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "second"), "first");
        Assert.IsTrue(SharedLibrary.IsSamePlace(real, Path.Combine(_root, "first", "lib")));
        Assert.IsTrue(SharedLibrary.IsSamePlace(Path.Combine(_root, "second", "lib"), real));
        Directory.CreateSymbolicLink(Path.Combine(_root, "elsewhere"), _root);
        Assert.IsFalse(SharedLibrary.IsSamePlace(real, Path.Combine(_root, "elsewhere", "lib")));
    }
}
