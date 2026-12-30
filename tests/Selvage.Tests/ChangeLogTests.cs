namespace Selvage.Tests;

/// <summary>The change log of the versions: a chapter for the version of this checkout, and one complete entry for each issue.</summary>
[TestClass]
public sealed partial class ChangeLogTests
{
    private static string Source { get; } = Path.Combine(DiagnosticInventoryTests.Root, "docs", "datasheet", "Selvage-Changelog-EN.tex");

    [GeneratedRegex(@"^\\section\{Version (\d+\.\d+\.\d+)[^\r\n]*\}", RegexOptions.Multiline)]
    private static partial Regex Chapter();

    /// <summary>An entry: the number of the issue and the header on one line, the text on the next ones.</summary>
    [GeneratedRegex(@"^\\change\{(\d+)\}\{([^\r\n]+)\}\r?\n\{(.+?)\}\r?$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Entry();

    [GeneratedRegex(@"^\\change\b", RegexOptions.Multiline)]
    private static partial Regex Start();

    [GeneratedRegex(@"<Version>(\d+\.\d+\.\d+)[^<]*</Version>")]
    private static partial Regex Checkout();

    // issue 414
    [TestMethod]
    public void VersionOfTheCheckoutHasAChapter()
    {
        var version = Checkout().Match(File.ReadAllText(Path.Combine(DiagnosticInventoryTests.Root, "Directory.Build.props"))).Groups[1].Value;
        var found = Chapter().Matches(File.ReadAllText(Source));
        var chapters = found.Select(m => m.Groups[1].Value).ToList();

        // Work for a later version, on a branch dev/<version>, has its chapter before the version is raised (issue 407).
        var newest = found.SkipWhile(m => Version.Parse(m.Groups[1].Value) > Version.Parse(version) && m.Value.EndsWith(" (in development)}", StringComparison.Ordinal)).FirstOrDefault();
        Assert.AreEqual(version, newest?.Groups[1].Value, "The newest version stands first.");
        CollectionAssert.AreEqual(chapters.Distinct(StringComparer.Ordinal).OrderByDescending(Version.Parse).ToList(), chapters);
    }

    // issue 414
    [TestMethod]
    public void EveryIssueStandsOnceWithAHeaderAndAText()
    {
        var source = File.ReadAllText(Source);
        var entries = Entry().Matches(source);

        Assert.IsNotEmpty(entries);
        Assert.HasCount(Start().Count(source), entries, "Every entry has a header on one line and a text.");
        var twice = entries.GroupBy(m => m.Groups[1].Value, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.IsEmpty(twice, string.Join(", ", twice));
        foreach (Match entry in entries)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(entry.Groups[2].Value) || string.IsNullOrWhiteSpace(entry.Groups[3].Value), entry.Groups[1].Value);
        }
    }
}
