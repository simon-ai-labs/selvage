namespace Selvage.Tests;

// issue 180
[TestClass]
[DoNotParallelize]
public sealed class PreparationTests
{
    private static readonly string Lock = Path.Combine(Repo.Root, "eng", "toolchain.lock.json");

    private readonly TempDirectory _directory = new();
    private readonly ProcessState _state = new();

    private string Proofs => Path.Combine(_directory.Path, "proofs");

    private string Library => Path.Combine(_directory.Path, "library");

    [TestInitialize]
    public void Start()
    {
        Environment.SetEnvironmentVariable("SELVAGE_HOME", Path.Combine(_directory.Path, "home"));
        Environment.SetEnvironmentVariable("ELAN_HOME", Path.Combine(_directory.Path, "elan"));
        Environment.SetEnvironmentVariable("SELVAGE_LAKE", Path.Combine(_directory.Path, "own-lake"));
        foreach (var root in new[] { Library, Proofs })
        {
            Directory.CreateDirectory(Path.Combine(root, "Selvage"));
            File.WriteAllText(Path.Combine(root, "Selvage.lean"), "import Selvage.A\n");
            File.WriteAllText(Path.Combine(root, "Selvage", "A.lean"), "-- a\n");
        }

        File.WriteAllText(Path.Combine(Proofs, "lakefile.toml"), "anything\n");
        File.WriteAllText(Path.Combine(Proofs, "Own.lean"), "-- of the project\n");
    }

    [TestCleanup]
    public void End()
    {
        _state.Dispose();
        _directory.Dispose();
    }

    private Dictionary<string, string> Files() => Directory.EnumerateFiles(Proofs, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);

    private int? Missing()
        => Preparation.Missing(new VerifyOptions { LockPath = Lock, Profile = "net11-release", ProofRoot = Proofs, OutDir = Path.Combine(_directory.Path, "out"), Library = Library }, EvidenceJson.Read<ToolchainLock>(File.ReadAllText(Lock)));

    private (int Exit, string Out, string Error) Build(string sdk, string lockPath)
        => ProcessState.Run("build-verify", "debug", "--if-prepared", "--sdk", sdk, "--project", "p.csproj", "--format", "msbuild", "--lock", lockPath, "--proofs", Proofs, "--out", Path.Combine(_directory.Path, "out"));

    [TestMethod]
    [DataRow("nothing", null)]
    [DataRow("line endings", null)]
    [DataRow("file of the project", null)]
    [DataRow("changed", 7)]
    [DataRow("missing", 7)]
    [DataRow("root", 7)]
    [DataRow("lakefile", 7)]
    [DataRow("lean", 6)]
    [DataRow("lean and changed", 6)]
    public void TheFirstMissingPartIsNamedAndNothingIsChanged(string change, int? expected)
    {
        var module = Path.Combine(Proofs, "Selvage", "A.lean");
        switch (change)
        {
            case "line endings": File.WriteAllText(module, "-- a\r\n"); break;
            case "file of the project": File.WriteAllText(Path.Combine(Proofs, "Selvage", "Mine.lean"), "-- mine\n"); break;
            case "changed" or "lean and changed": File.WriteAllText(module, "-- b\n"); break;
            case "missing": File.Delete(module); break;
            case "root": File.Delete(Path.Combine(Proofs, "Selvage.lean")); break;
            case "lakefile": File.Delete(Path.Combine(Proofs, "lakefile.toml")); break;
        }

        if (change.StartsWith("lean", StringComparison.Ordinal))
        {
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", null);
        }

        var before = Files();
        Assert.AreEqual(expected, Missing());
        CollectionAssert.AreEquivalent(before, Files());
        Assert.AreEqual("", _state.Out);
    }

    /// <summary>Said before the project is read and before anything is fetched, also if something is missing.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RefusedSdkComesFirst(bool missing)
    {
        if (missing)
        {
            Directory.Delete(Proofs, recursive: true);
        }

        var (exit, output, _) = Build("9.0.100", Lock);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.StartsWith(output, "Selvage: error SEL4009: This build runs with the .NET SDK 9.0.100;");
    }

    [TestMethod]
    public void UnreadableLockIsAnError()
    {
        var (exit, output, _) = Build("11.0.100", Path.Combine(_directory.Path, "none.json"));
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.StartsWith(output, "Selvage: error SEL4009: ");
    }

    // issue 265
    [TestMethod]
    public void TheBuildNamesTheRuleThatNeedsLean()
    {
        Assert.AreEqual("Selvage: Lean is needed to prove A.", Preparation.Reason(["A"]));
        Assert.AreEqual("Selvage: Lean is needed to prove A and 2 more.", Preparation.Reason(["A", "B", "C"]));
    }

    /// <summary>The build is the only one that asks. Everybody else gets an error about an old library, and it stays as it is.</summary>
    [TestMethod]
    public void VerifyNeitherAsksNorRenews()
    {
        File.WriteAllText(Path.Combine(Proofs, "Selvage", "A.lean"), "-- b\n");
        var before = Files();
        var (exit, _, error) = ProcessState.Run("verify", "--if-prepared", "--project", "p.csproj", "--lock", Lock, "--proofs", Proofs, "--out", Path.Combine(_directory.Path, "out"));
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.Contains(error, "Unknown option: --if-prepared");
        CollectionAssert.AreEquivalent(before, Files());
    }
}
