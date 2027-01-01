namespace Selvage.Tests;

/// <summary>
/// Every diagnostic is documented and has a test that produces it: the codes in the source and in the build
/// files, docs/diagnostics.md and the table in docs/diagnostics-tests.md must name the same set.
/// </summary>
[TestClass]
public sealed partial class DiagnosticInventoryTests
{
    /// <summary>The code of a proven rule; it is no diagnostic.</summary>
    private const string Proven = "SEL0000";

    [GeneratedRegex(@"SEL\d{4}")]
    private static partial Regex Code();

    [GeneratedRegex(@"^\| (SEL\d{4}) \| `(\w+)\.(\w+)` \| `(\w+)\.(\w+)` \| ([^|]+) \|\r?$", RegexOptions.Multiline)]
    private static partial Regex Row();

    [GeneratedRegex(@"^### (SEL\d{4})$\n(.*?)(?=^##|\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Section();

    [GeneratedRegex("""Code="(SEL\d{4})"(?: HelpLink="([^"]*)")?""")]
    private static partial Regex OfATarget();

    [GeneratedRegex(@"^https://github\.com/simon-ai-labs/selvage/blob/(?:main|v[^/]+)/([^#]+)#(.+)$")]
    private static partial Regex HelpLink();

    [GeneratedRegex(@"class (\w+)|public (?:async )?(?:static )?(?:void|Task) (\w+)\(")]
    private static partial Regex Declaration();

    internal static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Selvage.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    internal static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));

    internal static SortedSet<string> InSource()
    {
        var codes = typeof(Codes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!)
            .Concat(typeof(SelDiagnostics).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.GetValue(null)).OfType<DiagnosticDescriptor>().Select(d => d.Id));
        var pack = Directory.EnumerateFiles(Path.Combine(Root, "pack"), "*.*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".targets" or ".props" && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        // Also codes that a source file writes as text instead of taking the constant.
        var sources = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories);
        var all = new SortedSet<string>(codes.Concat(pack.Concat(sources).SelectMany(f => Code().Matches(File.ReadAllText(f)).Select(m => m.Value))), StringComparer.Ordinal);
        all.Remove(Proven);
        return all;
    }

    [TestMethod]
    public void EveryCodeIsDocumentedAndHasItsTests()
    {
        var source = InSource().ToList();
        Assert.IsGreaterThan(30, source.Count, "The search found the codes.");

        var documentation = Read("docs", "diagnostics.md");
        var sections = Section().Matches(documentation.ReplaceLineEndings("\n"));
        var documented = sections.Select(m => m.Groups[1].Value).ToList();
        CollectionAssert.AreEqual(source, documented.Order(StringComparer.Ordinal).ToList(), "docs/diagnostics.md");
        // issue 212
        foreach (var section in sections.AsEnumerable())
        {
            var parts = section.Groups[2].Value.Split("**What to do.** ");
            Assert.HasCount(2, parts, section.Groups[1].Value);
            StringAssert.Matches(parts[0].TrimStart(), new Regex(@"\A[A-Z`][^\n]{10,150}[.:][^\n]*\n"), section.Groups[1].Value + " begins with one short sentence.");
            Assert.IsGreaterThan(10, parts[1].Trim().Length, section.Groups[1].Value);
        }

        var tested = Row().Matches(Read("docs", "diagnostics-tests.md")).Select(m => m.Groups[1].Value).ToList();
        CollectionAssert.AreEqual(source, tested, "docs/diagnostics-tests.md");
    }

    /// <summary>The anchor of a code is its name in small letters and stands where the code is explained. Installed packages link to it.</summary>
    [TestMethod]
    public void EveryDocumentedCodeHasOneAnchorAtItsPlace()
    {
        var documentation = Read("docs", "diagnostics.md");
        var anchors = DocumentationLinkTests.Anchors(documentation);
        foreach (var code in InSource())
        {
            var anchor = code.ToLowerInvariant();
            Assert.AreEqual(1, anchors.Count(a => a == anchor), code);
        }
    }

    /// <summary>MSBuild hands the link of an error on to whatever shows it (issue 212).</summary>
    [TestMethod]
    public void EveryErrorOfTheBuildTargetsLinksToItsSection()
    {
        var found = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "pack", "Selvage.Build", "build"), "*.targets"))
        {
            foreach (Match error in OfATarget().Matches(File.ReadAllText(file)))
            {
                Assert.AreEqual($"$(_SelvageHelp)#{error.Groups[1].Value.ToLowerInvariant()}", error.Groups[2].Value, $"{Path.GetFileName(file)}: {error.Value}");
                found++;
            }
        }

        Assert.IsGreaterThan(20, found, "The search found the errors.");
        StringAssert.Contains(Read("pack", "Selvage.Build", "build", "Selvage.Help.props"), "https://github.com/simon-ai-labs/selvage/blob/$(_SelvageHelpState)/docs/diagnostics.md");
    }

    [TestMethod]
    public void EveryHelpLinkLeadsToAnAnchorOfThePage()
    {
        var descriptors = typeof(SelDiagnostics).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.GetValue(null)).OfType<DiagnosticDescriptor>().ToList();
        Assert.IsGreaterThan(10, descriptors.Count, "The search found the descriptors.");
        foreach (var descriptor in descriptors)
        {
            Assert.AreEqual(SelDiagnostics.HelpLink(descriptor.Id), descriptor.HelpLinkUri);
            var link = HelpLink().Match(descriptor.HelpLinkUri);
            Assert.IsTrue(link.Success, descriptor.HelpLinkUri);
            var page = Path.Combine(Root, link.Groups[1].Value);
            Assert.IsTrue(File.Exists(page), descriptor.HelpLinkUri);
            Assert.Contains(link.Groups[2].Value, DocumentationLinkTests.Anchors(File.ReadAllText(page)), descriptor.HelpLinkUri);
        }
    }

    /// <summary>Only a release has a tag; the commit after the plus is not part of it.</summary>
    [TestMethod]
    [DataRow("1.2.0", "v1.2.0")]
    [DataRow("1.2.0+0123abc", "v1.2.0")]
    [DataRow("1.2.0+topic-dev", "v1.2.0")]
    [DataRow("0.1.0-pilot.3+0123abc", "v0.1.0-pilot.3")]
    [DataRow("1.2.1-dev", "main")]
    [DataRow("1.2.1-dev+0123abc", "main")]
    [DataRow(null, "main")]
    public void HelpLinkNamesTheTagOfTheVersion(string? version, string state)
        => Assert.AreEqual($"https://github.com/simon-ai-labs/selvage/blob/{state}/docs/diagnostics.md#sel1013", SelDiagnostics.HelpLink("SEL1013", version));

    [TestMethod]
    public void EveryTestNamedInTheTableExists()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "tests"), "*.cs", SearchOption.AllDirectories))
        {
            var type = "";
            foreach (Match match in Declaration().Matches(File.ReadAllText(file)))
            {
                if (match.Groups[1].Success)
                {
                    // Classes inside the sources of a test do not end the test class.
                    type = match.Groups[1].Value.EndsWith("Tests", StringComparison.Ordinal) ? match.Groups[1].Value : type;
                }
                else
                {
                    existing.Add(type + "." + match.Groups[2].Value);
                }
            }
        }

        foreach (Match row in Row().Matches(Read("docs", "diagnostics-tests.md")))
        {
            foreach (var test in new[] { row.Groups[2].Value + "." + row.Groups[3].Value, row.Groups[4].Value + "." + row.Groups[5].Value })
            {
                Assert.Contains(test, existing, $"{row.Groups[1].Value}: {test}");
            }
        }
    }
}
