namespace Selvage.Tests;

/// <summary>
/// Every link in the documents that leads into this repository names a file or directory that exists and, with an anchor, a place
/// in it. Links to other sites are not followed: the tests run without network access.
/// </summary>
[TestClass]
public sealed partial class DocumentationLinkTests
{
    /// <summary>Text between fences or backticks shows a link and is none.</summary>
    [GeneratedRegex(@"^\s*(```|~~~).*?^\s*\1[^\n]*$|(`+)(?!`).+?(?<!`)\2(?!`)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fenced();

    [GeneratedRegex("""\]\(<?([^)>\s]+)|^\[[^\]]+\]:\s*(\S+)|(?:href|src)="([^"]+)"|\\repodoc\{([^}#]+)\}|\\href\{([^}#]+)\}""", RegexOptions.Multiline)]
    private static partial Regex Link();

    [GeneratedRegex(@"^https://github\.com/simon-ai-labs/selvage/(?:blob|tree)/main/")]
    private static partial Regex OfThisRepository();

    [GeneratedRegex(@"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex("""^#{1,6}\s+(.*?)[\s#]*$|<a (?:id|name)="([^"]+)"></a>""", RegexOptions.Multiline)]
    private static partial Regex Place();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkInHeading();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex NotInAnchor();

    /// <summary>
    /// The anchors GitHub gives a page: those written in it, and one for each heading, in small letters, without punctuation, with
    /// hyphens for spaces and a number from the second heading of the same text on.
    /// </summary>
    internal static List<string> Anchors(string page)
    {
        var anchors = new List<string>();
        var headings = new Dictionary<string, int>(StringComparer.Ordinal);
        // The backticks of a heading go, their text stays.
        foreach (Match place in Place().Matches(Fenced().Replace(page, m => m.Groups[1].Success ? "" : m.Value.Replace("`", "", StringComparison.Ordinal))))
        {
            if (place.Groups[2].Success)
            {
                anchors.Add(place.Groups[2].Value);
                continue;
            }

            var text = LinkInHeading().Replace(place.Groups[1].Value, "$1").ToLowerInvariant();
            var anchor = NotInAnchor().Replace(text, "").Replace(' ', '-');
            var earlier = headings.GetValueOrDefault(anchor);
            headings[anchor] = earlier + 1;
            anchors.Add(earlier == 0 ? anchor : $"{anchor}-{earlier}");
        }

        return anchors;
    }

    /// <summary>What a reader opens: the pages at the root and below these directories, and the sources of the data sheet and the change log.</summary>
    private static List<string> Pages()
    {
        var root = DiagnosticInventoryTests.Root;
        string[] directories = ["docs", "pack", "spec"];
        return
        [
            .. Directory.EnumerateFiles(root, "*.md"),
            .. directories.SelectMany(d => Directory.EnumerateFiles(Path.GetFullPath(d, root), "*.md", SearchOption.AllDirectories)),
            Path.Combine(root, "docs", "datasheet", "Selvage-EN.tex"),
            Path.Combine(root, "docs", "datasheet", "Selvage-Changelog-EN.tex"),
        ];
    }

    /// <summary>The links of a page into this repository: as written, the file they lead to, and the anchor or nothing.</summary>
    private static List<(string Written, string Target, string Anchor)> Links(string page)
    {
        var links = new List<(string, string, string)>();
        foreach (Match match in Link().Matches(Fenced().Replace(File.ReadAllText(page), "")))
        {
            var group = match.Groups.Values.Skip(1).Single(g => g.Success);
            var written = group.Value;
            // A document named in the data sheet, or an address of this repository, counts from its root.
            var fromRoot = group.Name == "4" ? "docs/" + written : OfThisRepository().Replace(written, "");
            var absolute = fromRoot != written;
            if (!absolute && Scheme().IsMatch(written))
            {
                continue;
            }

            var parts = fromRoot.Split('#', 2);
            var directory = absolute ? DiagnosticInventoryTests.Root : Path.GetDirectoryName(page)!;
            links.Add((written, parts[0].Length == 0 ? page : Path.GetFullPath(parts[0], directory), parts.Length == 2 ? parts[1] : ""));
        }

        return links;
    }

    [TestMethod]
    public void EveryLinkIntoTheRepositoryLeadsSomewhere()
    {
        var broken = new List<string>();
        var count = 0;
        foreach (var page in Pages())
        {
            foreach (var (written, target, anchor) in Links(page))
            {
                count++;
                if (!Path.Exists(target) || (anchor.Length > 0 && !Anchors(File.ReadAllText(target)).Contains(anchor)))
                {
                    broken.Add($"{Path.GetRelativePath(DiagnosticInventoryTests.Root, page)}: {written}");
                }
            }
        }

        Assert.IsGreaterThan(100, count, "The search found the links.");
        Assert.IsEmpty(broken, string.Join("\n", broken));
    }

    /// <summary>The documents of the package are read on nuget.org or in the repository of the user, where this one is not around them.</summary>
    [TestMethod]
    public void DocumentsOfThePackageLinkOnlyToAddresses()
    {
        var pack = Pages().Where(p => p.StartsWith(Path.Combine(DiagnosticInventoryTests.Root, "pack") + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToList();
        Assert.IsNotEmpty(pack);
        foreach (var page in pack)
        {
            Assert.IsEmpty(Links(page).Where(l => !Scheme().IsMatch(l.Written)).Select(l => l.Written).ToList(), page);
        }
    }

    [TestMethod]
    public void NoAnchorOccursTwiceInAPage()
    {
        foreach (var page in Pages())
        {
            var twice = Anchors(File.ReadAllText(page)).GroupBy(a => a, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.IsEmpty(twice, $"{page}: {string.Join(", ", twice)}");
        }
    }

    [TestMethod]
    public void AnchorsAreThoseOfGitHub()
        => CollectionAssert.AreEqual(
            new[] { "a-heading-with-code-and-a-link", "the-same", "the-same-1", "own" },
            Anchors("""
                # A heading, with `code` and [a link](page.md)
                ## The same
                ## The same
                ```bash
                # a comment
                ```
                | X | <a name="own"></a>text |
                """));
}
