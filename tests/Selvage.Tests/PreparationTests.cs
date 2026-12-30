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

    private Task<int?> MissingAsync(string? sdk = null, string? lockPath = null)
        => Preparation.MissingAsync(new VerifyOptions { LockPath = lockPath ?? Lock, Profile = "net11-release", ProofRoot = Proofs, OutDir = Path.Combine(_directory.Path, "out"), Library = Library, Format = "msbuild" }, sdk);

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
    public async Task TheFirstMissingPartIsNamedAndNothingIsChanged(string change, int? expected)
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
        Assert.AreEqual(expected, await MissingAsync());
        CollectionAssert.AreEquivalent(before, Files());
        Assert.AreEqual("", _state.Out);
    }

    /// <summary>Said before anything is fetched, also if something is missing.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RefusedSdkComesFirst(bool missing)
    {
        if (missing)
        {
            Directory.Delete(Proofs, recursive: true);
        }

        Assert.AreEqual(ExitCodes.TechnicalError, await MissingAsync("9.0.100"));
        StringAssert.StartsWith(_state.Out, "Selvage: error SEL4009: This build runs with the .NET SDK 9.0.100;");
    }

    [TestMethod]
    public async Task UnreadableLockIsAnError()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await MissingAsync(lockPath: Path.Combine(_directory.Path, "none.json")));
        StringAssert.StartsWith(_state.Out, "Selvage: error SEL4009: ");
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
