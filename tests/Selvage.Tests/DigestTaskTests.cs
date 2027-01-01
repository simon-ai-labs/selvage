using System.Xml.Linq;

namespace Selvage.Tests;

/// <summary>
/// The task of MSBuild that takes digests blocks a thread for each file of a call and waits for another thread to read it. With a list of files and little free memory a build waited for seconds (issue 459).
/// </summary>
[TestClass]
public sealed class DigestTaskTests
{
    private static readonly List<(string File, XElement Task)> Tasks =
        [.. Directory.EnumerateFiles(Path.Combine(Repo.Root, "pack"), "*.targets", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => XDocument.Load(f, LoadOptions.SetLineInfo).Descendants("GetFileHash").Select(task => (f, task)))];

    // issue 459
    [TestMethod]
    public void EveryListOfFilesIsHashedOneByOne()
    {
        var lists = Tasks.Where(t => t.Task.Attribute("Files")!.Value.Contains("@(", StringComparison.Ordinal)).ToList();
        Assert.IsNotEmpty(lists);

        // The metadata in the condition makes MSBuild call the task once for each file. The items stay whole, with all that they carry.
        var together = lists.Where(t => t.Task.Attribute("Condition")?.Value.StartsWith("'%(FullPath)' != ''", StringComparison.Ordinal) != true)
            .Select(t => $"{Path.GetFileName(t.File)}({((System.Xml.IXmlLineInfo)t.Task).LineNumber}): {t.Task.Attribute("Files")!.Value}").ToList();

        Assert.IsEmpty(together, string.Join('\n', together));
    }

    /// <summary>After a call for each file, the result of the last task says nothing about the files before it.</summary>
    // issue 459
    [TestMethod]
    public void NothingAsksForTheResultOfTheLastFileOnly()
    {
        foreach (var (file, task) in Tasks)
        {
            var next = task.ElementsAfterSelf().TakeWhile(e => e.Name.LocalName is "PropertyGroup" or "ItemGroup" or "Error" or "Message" or "Warning");
            Assert.DoesNotContain("MSBuildLastTaskResult", string.Concat(next.Select(e => e.ToString())), $"{Path.GetFileName(file)}({((System.Xml.IXmlLineInfo)task).LineNumber})");
        }
    }
}
