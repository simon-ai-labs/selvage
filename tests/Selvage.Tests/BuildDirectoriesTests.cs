namespace Selvage.Tests;

/// <summary>Each build has directories of its own. The last ones stay for the builds that still read them.</summary>
[TestClass]
public sealed class BuildDirectoriesTests
{
    private static string Name(int number) => number.ToString("x32", CultureInfo.InvariantCulture);

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(BuildDirectories.Kept, BuildDirectories.Kept)]
    [DataRow(BuildDirectories.Kept + 3, BuildDirectories.Kept)]
    public void OnlyTheLastOnesStay(int others, int stay)
    {
        var root = Directory.CreateTempSubdirectory("selvage-builds").FullName;
        try
        {
            foreach (var number in Enumerable.Range(0, others + 1))
            {
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root, Name(number))).FullName, "file"), "");
            }

            string[] foreign = ["generated", Name(1)[1..], Name(1).ToUpperInvariant() + "0", new string('g', 32)];
            foreach (var name in foreign)
            {
                Directory.CreateDirectory(Path.Combine(root, name));
            }

            BuildDirectories.Clean(Path.Combine(root, Name(0)));

            var left = Directory.GetDirectories(root).Select(d => Path.GetFileName(d)!).ToHashSet();
            Assert.IsTrue(left.Contains(Name(0)), "its own");
            Assert.IsTrue(foreign.All(left.Contains), "names that no build made up");
            Assert.HasCount(1 + foreign.Length + stay, left);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void BesideAnyOtherDirectoryNothingIsDeleted()
    {
        var root = Directory.CreateTempSubdirectory("selvage-builds").FullName;
        try
        {
            foreach (var number in Enumerable.Range(0, BuildDirectories.Kept + 3))
            {
                Directory.CreateDirectory(Path.Combine(root, Name(number)));
            }

            BuildDirectories.Clean(Path.Combine(root, "by hand"));

            Assert.HasCount(BuildDirectories.Kept + 3, Directory.GetDirectories(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
