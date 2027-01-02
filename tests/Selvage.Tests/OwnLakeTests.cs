using Selvage.Cli;
using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>
/// <c>SELVAGE_LAKE</c> names the Lake of a caller who brings Lean. Every command reads it alike, an empty value counts as not set, and
/// <c>init</c> compiles nothing with another Lean than the pinned one. Lake is a stand-in (<see cref="FakeTool"/>) that prints a version.
/// </summary>
[TestClass]
public sealed class OwnLakeTests
{
    private const string FakeToolExit = "SELVAGE_FAKE_EXIT";

    private readonly TempDirectory _directory = new();

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private static readonly string Pinned = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json"))).LeanToolchain;

    private static string Version(string toolchain) => $"Lean (version {toolchain.Split(":v")[1]}, x86_64-unknown-linux-gnu, commit 0123456789ab, Release)\n";

    /// <summary>Runs a command on a machine without an installed Lean, whose search path holds only what is named.</summary>
    private (int Exit, string Out, string Error) Run(string? ownLake, string? onPath, params string[] args)
    {
        using var state = new ProcessState();
        try
        {
            Environment.SetEnvironmentVariable(FakeToolExit, "0");
            Environment.SetEnvironmentVariable("SELVAGE_HOME", Home);
            Environment.SetEnvironmentVariable("ELAN_HOME", Path.Combine(_directory.Path, "elan"));
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", ownLake);
            if (onPath is not null)
            {
                Environment.SetEnvironmentVariable("PATH", onPath + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
            }

            var exit = Selvage.Cli.Program.Main(args).GetAwaiter().GetResult();
            return (exit, state.Out, state.Error);
        }
        finally
        {
            Environment.SetEnvironmentVariable(FakeToolExit, null);
        }
    }

    private string Home => Path.Combine(_directory.Path, "home");

    private string Proofs => Path.Combine(_directory.Path, "proofs");

    private string[] Shared() => Directory.Exists(Home) ? Directory.GetFileSystemEntries(Home, "*", SearchOption.AllDirectories) : [];

    private string Library()
    {
        var library = Directory.CreateDirectory(Path.Combine(_directory.Path, "lean")).FullName;
        File.WriteAllText(Path.Combine(library, "Selvage.lean"), "-- library\n");
        return library;
    }

    private (int Exit, string Out, string Error) Init(string? ownLake, string? onPath)
    {
        var library = Library();
        return Run(ownLake, onPath, "init", "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--proofs", Proofs, "--name", "App", "--library", library);
    }

    [TestMethod]
    [DataRow(null, null, "lake", DisplayName = "missing")]
    [DataRow("", null, "lake", DisplayName = "empty")]
    [DataRow("/opt/lean/bin/lake", "/opt/lean/bin/lake", "/opt/lean/bin/lake", DisplayName = "set")]
    public void AnEmptyValueCountsAsNotSet(string? value, string? own, string used)
    {
        using var state = new ProcessState();
        Environment.SetEnvironmentVariable("SELVAGE_LAKE", value);

        Assert.AreEqual(own, Toolchain.OwnLake);
        Assert.AreEqual(used, Toolchain.Lake);
        Assert.AreEqual(used, new VerifyOptions { LockPath = "l", Profile = "p", ProofRoot = "r", OutDir = "o" }.Lake);
    }

    [TestMethod]
    [DataRow(null, DisplayName = "missing")]
    [DataRow("", DisplayName = "empty")]
    public void DoctorAsksTheLakeOnTheSearchPathIfNoneIsNamed(string? value)
    {
        using var tool = new FakeTool().Prints(Version(Pinned));

        var (exit, output, _) = Run(value, tool.Home, "doctor", "--lock", Repo.LockWithTheSdkOf(Environment.CurrentDirectory, _directory.Path));

        Assert.AreEqual(0, exit, output);
        StringAssert.Contains(output, $"  ok       Lean toolchain {Pinned} (pinned {Pinned})");
        Assert.IsTrue(tool.WasAsked);
    }

    /// <summary>The other Lake would be refused, so it is known which one was asked.</summary>
    [TestMethod]
    [DataRow(null, DisplayName = "missing")]
    [DataRow("", DisplayName = "empty")]
    [DataRow("set", DisplayName = "set")]
    public void InitCompilesWithTheLakeOfEveryCommand(string? value)
    {
        using var expected = new FakeTool().Prints(Version(Pinned)).Compiles();
        using var other = new FakeTool().Prints(Version("leanprover/lean4:v4.36.0"));

        var (exit, output, error) = value == "set" ? Init(expected.Executable, other.Home) : Init(value, expected.Home);

        Assert.AreEqual(0, exit, output + error);
        Assert.AreEqual("", error);
        Assert.AreEqual("build Selvage", expected.Arguments);
        Assert.AreEqual("proofs", Path.GetFileName(expected.WorkingDirectory));
        Assert.IsFalse(other.WasAsked);
    }

    /// <summary>Without a package of its own only the library of the machine is compiled, in the output if the home directory cannot be used.</summary>
    // issue 210
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InitWithoutAPackageCompilesTheLibraryOfTheMachine(bool blocked)
    {
        using var tool = new FakeTool().Prints(Version(Pinned)).Compiles();
        if (blocked)
        {
            File.WriteAllText(Home, "");
        }

        var library = Library();
        File.WriteAllText(Path.Combine(library, "lean-toolchain"), Pinned + "\n");
        var own = Path.Combine(_directory.Path, "out");
        string[] arguments = ["init", "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--library", library, "--out", own];

        var (exit, output, error) = Run(null, tool.Home, arguments);
        Assert.AreEqual(0, exit, output + error);
        var entry = Directory.GetDirectories(Path.Combine(blocked ? own : Home, "library")).Single();
        StringAssert.Contains(output, $"Selvage: the Lean library is ready in {entry}.");
        Assert.AreEqual(blocked, output.Contains("cannot be kept in", StringComparison.Ordinal), output);
        Assert.AreEqual(blocked, Directory.Exists(own));

        File.WriteAllText(Path.Combine(library, SharedLibrary.ReleaseList), $"{new string('0', 64)} .lake/build/lib/lean/Selvage.olean\n");
        (exit, output, error) = Run(null, tool.Home, arguments);
        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        StringAssert.StartsWith(error, "Error: SEL4010: '.lake/build/lib/lean/Selvage.olean' of the proof library");
        Assert.IsFalse(Directory.Exists(entry));
    }

    /// <summary>What Lake wrote stands in the output, and the message names the line of Lean that failed.</summary>
    [TestMethod] // issue 487
    [DataRow(false, DisplayName = "the library of the machine")]
    [DataRow(true, DisplayName = "the library of a package with a name of its own")]
    public void ALibraryThatLakeCannotCompileIsNamedWithItsCode(bool package)
    {
        const string why = "error: Selvage/Expr.lean:3:1: unknown identifier";
        using var tool = new FakeTool().Prints(Version(Pinned) + why + "\n").Complains("error: build failed\n");
        var library = Library();
        Environment.SetEnvironmentVariable(FakeTool.BuildExitVariable, "1");
        try
        {
            string[] place = package ? ["--proofs", Proofs, "--name", "App"] : ["--out", Path.Combine(_directory.Path, "out")];
            File.WriteAllText(Path.Combine(library, "lean-toolchain"), Pinned + "\n");

            var (exit, output, error) = Run(null, tool.Home, ["init", "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--library", library, .. place]);

            Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
            Assert.AreEqual($"Error: {Codes.ToolFailure}: lake build Selvage exited with code 1: {why} | error: build failed\n", error.ReplaceLineEndings("\n"));
            StringAssert.Contains(output, "\n" + why);
            Assert.AreEqual("build Selvage", tool.Arguments);
        }
        finally
        {
            Environment.SetEnvironmentVariable(FakeTool.BuildExitVariable, null);
        }
    }

    // issue 210
    [TestMethod]
    public void LibraryOfTheMachineIsNotCompiledWithAnotherLean()
    {
        using var tool = new FakeTool().Prints(Version("leanprover/lean4:v4.36.0")).Compiles();
        var (exit, output, error) = Run(null, tool.Home, "init", "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--library", Library());
        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        StringAssert.StartsWith(error, "Error: SEL4009: 'lake' runs leanprover/lean4:v4.36.0");
        Assert.AreEqual("--version", tool.Arguments, "Nothing was built.");
        Assert.IsEmpty(Directory.GetFiles(Home, "*.olean", SearchOption.AllDirectories));
    }

    /// <summary>The compiled library is shared under the version in the lock, so another Lean must not fill it, wherever it comes from.</summary>
    [TestMethod]
    [DataRow(true, DisplayName = "named by the variable")]
    [DataRow(false, DisplayName = "on the search path")]
    public void InitCompilesNothingWithAnotherLean(bool named)
    {
        using var tool = new FakeTool().Prints(Version("leanprover/lean4:v4.36.0"));

        var (exit, output, error) = Init(named ? tool.Executable : null, named ? null : tool.Home);

        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        Assert.AreEqual($"Error: SEL4009: '{(named ? tool.Executable : "lake")}' runs leanprover/lean4:v4.36.0 in '{Proofs}'; the toolchain lock pins {Pinned}. "
            + "Let SELVAGE_LAKE name the Lake of the pinned version, or unset it and run 'selvage setup'.\n", error);
        Assert.AreEqual("--version", tool.Arguments, "Nothing was built.");
        Assert.IsEmpty(Shared());
    }

    [TestMethod]
    public void InitCompilesNothingIfLeanIsMissingOrNamesNoVersion()
    {
        using var tool = new FakeTool().Prints("Lean\n");

        var missing = Init(Path.Combine(_directory.Path, "none", "lake"), null);
        var unknown = Init(tool.Executable, null);

        Assert.AreEqual(ExitCodes.TechnicalError, missing.Exit);
        StringAssert.StartsWith(missing.Error, "Error: SEL4001: lake build Selvage was not started. Lean was not found: ");
        Assert.AreEqual(ExitCodes.TechnicalError, unknown.Exit);
        Assert.AreEqual("Error: SEL4010: lake build Selvage was not started. The output of lean --version has an unknown format.\n", unknown.Error);
        Assert.AreEqual("--version", tool.Arguments, "Nothing was built.");
        Assert.IsEmpty(Shared());
    }
}
