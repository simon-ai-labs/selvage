using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>A file of the user is replaced as a whole or not at all.</summary>
// issue 489
[TestClass]
public sealed class AtomicFileTests
{
    private readonly TempDirectory _directory = new();

    private string Target => Path.Combine(_directory.Path, "file.json");

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private void AssertOnly(params string[] files)
        => CollectionAssert.AreEquivalent(files, Directory.GetFiles(_directory.Path).Select(Path.GetFileName).ToArray());

    [TestMethod]
    public void AMissingFileIsCreated()
    {
        AtomicFile.Write(Target, "new ü\n");
        CollectionAssert.AreEqual("new ü\n"u8.ToArray(), File.ReadAllBytes(Target));
        AssertOnly("file.json");
    }

    /// <summary>UTF-8 cannot hold half a pair, so the write fails after a part of the text has reached the disk.</summary>
    [TestMethod]
    public void AfterAFailureInTheMiddleTheOldTextIsThere()
    {
        File.WriteAllText(Target, "old");
        Assert.ThrowsExactly<System.Text.EncoderFallbackException>(() => AtomicFile.Write(Target, new string('x', 1_000_000) + '\ud800'));
        Assert.AreEqual("old", File.ReadAllText(Target));
        AssertOnly("file.json");
    }

    [TestMethod]
    public void AFileThatIsSetReadOnlyIsRefused()
    {
        File.WriteAllText(Target, "old");
        File.SetAttributes(Target, FileAttributes.ReadOnly);
        try
        {
            if (Environment.IsPrivilegedProcess && !OperatingSystem.IsWindows())
            {
                // For the administrator of a Unix system no file is read-only.
                AtomicFile.Write(Target, "new");
                Assert.AreEqual("new", File.ReadAllText(Target));
            }
            else
            {
                Assert.ThrowsExactly<UnauthorizedAccessException>(() => AtomicFile.Write(Target, "new"));
                Assert.AreEqual("old", File.ReadAllText(Target));
            }

            AssertOnly("file.json");
        }
        finally
        {
            File.SetAttributes(Target, FileAttributes.Normal);
        }
    }

    [TestMethod]
    [DataRow(true, DisplayName = "the link names a file")]
    [DataRow(false, DisplayName = "the link names a file that is missing")]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ALinkStaysOne(bool exists)
    {
        var link = Path.Combine(_directory.Path, "link.json");
        File.CreateSymbolicLink(link, Target);
        if (exists)
        {
            File.WriteAllText(Target, "old");
        }

        AtomicFile.Write(link, "new");

        Assert.AreEqual(Target, new FileInfo(link).LinkTarget);
        Assert.AreEqual("new", File.ReadAllText(Target));
        AssertOnly("file.json", "link.json");
    }

    [TestMethod]
    [DataRow(UnixFileMode.UserRead | UnixFileMode.UserWrite, DisplayName = "0600")]
    [DataRow(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite, DisplayName = "0666, which the umask would cut")]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void TheRightsStay(UnixFileMode mode)
    {
        File.WriteAllText(Target, "old");
        File.SetUnixFileMode(Target, mode);
        AtomicFile.Write(Target, "new");
        Assert.AreEqual(mode, File.GetUnixFileMode(Target));
    }
}
