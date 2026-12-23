using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Selvage.Evidence;
using Selvage.Frontend.Binding;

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

    [GeneratedRegex(@"^\| (SEL\d{4}) \|", RegexOptions.Multiline)]
    private static partial Regex DocumentedRow();

    [GeneratedRegex(@"^(?:The summary diagnostics .*)$", RegexOptions.Multiline)]
    private static partial Regex SummaryLine();

    [GeneratedRegex(@"class (\w+)|public (?:async )?(?:static )?(?:void|Task) (\w+)\(")]
    private static partial Regex Declaration();

    private static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Selvage.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));

    private static SortedSet<string> InSource()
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
        var documented = DocumentedRow().Matches(documentation).Select(m => m.Groups[1].Value)
            .Concat(SummaryLine().Matches(documentation).SelectMany(m => Code().Matches(m.Value).Select(c => c.Value))).ToList();
        CollectionAssert.AreEqual(source, documented.Order(StringComparer.Ordinal).ToList(), "docs/diagnostics.md");

        var tested = Row().Matches(Read("docs", "diagnostics-tests.md")).Select(m => m.Groups[1].Value).ToList();
        CollectionAssert.AreEqual(source, tested, "docs/diagnostics-tests.md");
    }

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
