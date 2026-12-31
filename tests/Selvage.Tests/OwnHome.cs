namespace Selvage.Tests;

/// <summary>
/// The home directory of Selvage for these tests. They run without the prover and without a network (AGENTS.md, section 7), but a command that needs Lean fetches it: a test that does not say
/// that its caller provides Lean would download 3.6 GB into the home directory of whoever runs it, and fail on a machine without a network. So the tests have an empty directory for it, and the
/// run fails if Lean is there afterwards. Such a test sets <c>SELVAGE_LAKE</c>, as <see cref="PreparationTests"/> does.
/// </summary>
[TestClass]
public static class OwnHome
{
    private const string Variable = "SELVAGE_HOME";

    private static TempDirectory? _directory;

    [AssemblyInitialize]
    public static void Start(TestContext context)
    {
        _directory = new TempDirectory();
        Environment.SetEnvironmentVariable(Variable, _directory.Path);
    }

    // issue 452
    [AssemblyCleanup]
    public static void End()
    {
        using (_directory)
        {
            Assert.IsFalse(Directory.Exists(Path.Combine(_directory!.Path, "lean")),
                "A unit test has installed Lean. It has to set SELVAGE_LAKE: unit tests run without the prover and without a network (AGENTS.md, section 7).");
        }
    }
}
