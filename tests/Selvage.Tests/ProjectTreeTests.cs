namespace Selvage.Tests;

/// <summary>Which files and projects below a directory count (issue 510).</summary>
[TestClass]
public sealed class ProjectTreeTests
{
    private TempDirectory _directory = null!;

    [TestInitialize]
    public void Create() => _directory = new TempDirectory();

    [TestCleanup]
    public void Delete() => _directory.Dispose();

    private string Home => Path.Combine(_directory.Path, "app");

    private void Write(params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.GetFullPath(Path.Combine(Home, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
    }

    private void Link(string from, string to)
    {
        var path = Path.Combine(Home, from);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Directory.CreateSymbolicLink(path, to);
    }

    private string[] Sources() => [.. ProjectTree.Sources(Home, CancellationToken.None).Select(f => Path.GetRelativePath(Home, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    // issue 510
    [TestMethod]
    public void OnlyTheOutputOfTheProjectAndDirectoriesWithADotAreLeftOut()
    {
        Write("A.cs", "B.txt", ".C.cs", "bin/D.cs", "obj/E.cs", ".git/F.cs", "src/.x/G.cs", "src/bin/H.cs", "src/obj/I.cs", "node_modules/J.cs", "src/K.CS");
        string[] expected = [".C.cs", "A.cs", "node_modules/J.cs", "src/K.CS", "src/bin/H.cs", "src/obj/I.cs"];
        CollectionAssert.AreEqual(expected, Sources());

        // The rule for one path says the same about each of them.
        var all = Directory.GetFiles(Home, "*", SearchOption.AllDirectories);
        CollectionAssert.AreEqual(expected, all.Where(f => ProjectTree.IsSource(Home, f)).Select(f => Path.GetRelativePath(Home, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray());
        Assert.IsFalse(ProjectTree.IsSource(Home, Path.Combine(_directory.Path, "Beside.cs")));
    }

    // issue 510
    [TestMethod]
    public void PackagesThatLinkToEachOtherAreWalkedOnce()
    {
        Write("web/a/A.cs", "web/b/B.cs");
        Link("web/a/node_modules/b", Path.Combine("..", "..", "b"));
        Link("web/b/node_modules/a", Path.Combine("..", "..", "a"));
        CollectionAssert.AreEqual(new[] { "web/a/A.cs", "web/b/B.cs" }, Sources());
    }

    // issue 510
    [TestMethod]
    public void ALinkIsFollowedWhereTheWalkDoesNotGetToItsTarget()
    {
        Write("A.cs", "obj/gen/G.cs", "../shared/S.cs", "../shared/sub/T.cs", "src/B.cs");
        Link("Gen", Path.Combine("obj", "gen"));
        Link("Shared", Path.Combine("..", "shared"));
        Link("Twice", Path.Combine("..", "shared"));
        Link("../shared/self", Path.Combine("..", "shared"));
        Link("src/up", "..");
        Link("src/above", Path.Combine("..", ".."));
        Link("src/gone", "nowhere");
        var found = Sources();
        CollectionAssert.AreEqual(new[] { "A.cs", "Gen/G.cs", "src/B.cs" }, found.Where(f => !f.EndsWith("S.cs", StringComparison.Ordinal) && !f.EndsWith("T.cs", StringComparison.Ordinal)).ToArray());

        // The order of two links to the same place belongs to the file system.
        Assert.HasCount(1, found.Where(f => f is "Shared/S.cs" or "Twice/S.cs"));
        Assert.HasCount(1, found.Where(f => f is "Shared/sub/T.cs" or "Twice/sub/T.cs"));
        Assert.HasCount(5, found);
    }

    // issue 510
    [TestMethod]
    public void ACancelledWalkEnds()
    {
        Write("A.cs");
        Assert.ThrowsExactly<OperationCanceledException>(() => ProjectTree.Sources(Home, new CancellationToken(canceled: true)).Count());
    }

    /// <summary>A directory that cannot be read is no empty one. The administrator can read each of them, so there the file is found.</summary>
    // issue 510
    [TestMethod]
    public void ADirectoryThatCannotBeReadIsNoSilentGap()
    {
        Write("closed/A.cs");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Path.Combine(Home, "closed"), UnixFileMode.None);
        }

        try
        {
            if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
            {
                CollectionAssert.AreEqual(new[] { "closed/A.cs" }, Sources());
            }
            else
            {
                Assert.ThrowsExactly<UnauthorizedAccessException>(Sources);
            }
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.Combine(Home, "closed"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Assert.ThrowsExactly<DirectoryNotFoundException>(() => ProjectTree.Sources(Path.Combine(Home, "none"), CancellationToken.None).Count());
    }

    // issue 510
    [TestMethod]
    public void ProjectsAreThoseSomebodyCanMean()
    {
        Write("A.csproj", "src/B.csproj", "bin/C.csproj", "src/obj/D.csproj", "node_modules/E.csproj", ".x/F.csproj", "G.cs");
        Link("src/up", "..");
        CollectionAssert.AreEqual(new[] { "A.csproj", "src/B.csproj" }, ProjectTree.Projects(Home).Select(f => Path.GetRelativePath(Home, f).Replace('\\', '/')).ToArray());
    }

    // issue 510
    [TestMethod]
    public void ALinkIsFollowedFromWhereItReallyLies()
    {
        Write("../far/deep/A.cs", "../far/B.cs");
        Link("near", Path.Combine("..", "far", "deep"));
        Link("next", Path.Combine("near", "..", "B.cs"));
        var real = ProjectTree.Real(_directory.Path);
        Assert.AreEqual(Path.Combine(real, "far", "deep", "A.cs"), ProjectTree.Real(Path.Combine(Home, "near", "A.cs")));
        Assert.AreEqual(Path.Combine(real, "app", "none", "x"), ProjectTree.Real(Path.Combine(Home, "none", "x")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.AreEqual(Path.Combine(real, "far", "B.cs"), ProjectTree.Real(Path.Combine(Home, "next")));
        }

        Link("a", "b");
        Link("b", "a");
        StringAssert.Contains(Assert.ThrowsExactly<IOException>(() => ProjectTree.Real(Path.Combine(Home, "a"))).Message, "lead in a circle");
    }

    /// <summary>Every other walk would have a rule of its own again.</summary>
    // issue 510
    [TestMethod]
    public void NobodyElseWalksThroughAProject()
    {
        var wrong = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src", "Selvage.Cli"), "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != "ProjectTree.cs")
            .SelectMany(f => File.ReadLines(f).Where(l => (l.Contains("SearchOption.AllDirectories", StringComparison.Ordinal) || l.Contains("RecurseSubdirectories", StringComparison.Ordinal))
                && (l.Contains("*.cs", StringComparison.Ordinal) || l.Contains(", pattern", StringComparison.Ordinal))).Select(l => Path.GetFileName(f) + ": " + l.Trim())).ToList();
        Assert.IsEmpty(wrong, string.Join('\n', wrong));
    }
}
