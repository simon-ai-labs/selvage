extern alias analyzers;

namespace Selvage.Frontend.Tests;

/// <summary>Compiles a single file like a user project with [Verify] methods and locates diagnostics by the text they point at.</summary>
internal static class TestSources
{
    private static readonly Lazy<MetadataReference[]> Platform = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => !string.Equals(Path.GetFileName(p), "Selvage.Contracts.dll", StringComparison.OrdinalIgnoreCase))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(Selvage.Spec).Assembly.Location))
            .ToArray());

    /// <summary>
    /// With <paramref name="valid"/> the source must compile without errors; otherwise it stands for code that is still being typed.
    /// The <paramref name="symbols"/> are the preprocessor symbols of the project.
    /// </summary>
    public static CSharpCompilation Compile(string source, string path = "Code.cs", bool valid = true, bool contracts = true, string[]? symbols = null,
        LanguageVersion language = LanguageVersion.Default, params MetadataReference[] references)
    {
        var platform = contracts ? Platform.Value : Platform.Value.Take(Platform.Value.Length - 1);
        var compilation = CSharpCompilation.Create("Sample", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(language, preprocessorSymbols: symbols), path)], platform.Concat(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        if (valid)
        {
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsEmpty(errors, "The test source must compile: " + string.Join("\n", errors.Select(e => e.ToString())));
        }

        return compilation;
    }

    public static IMethodSymbol Method(Compilation compilation, string type, string name)
        => (IMethodSymbol)compilation.GetTypeByMetadataName(type)!.GetMembers(name).Single();

    public static string Show(IEnumerable<Diagnostic> diagnostics)
        => string.Join("\n", diagnostics.Select(d => d.ToString()));

    /// <summary>
    /// What the editor shows for this source is what the build says: the analyzer reports the codes of Selvage that the binder reports, at the same places.
    /// The errors of the compiler come from the compiler itself in the editor.
    /// </summary>
    public static void AssertEditorAgrees(Compilation compilation, BindingResult result) // issue 471
    {
        static string[] Places(IEnumerable<Diagnostic> diagnostics)
            => [.. diagnostics.Where(d => !d.Id.StartsWith("CS", StringComparison.Ordinal)).Select(d => d.Id + " at " + d.Location.SourceSpan).Order(StringComparer.Ordinal)];

        var editor = compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        CollectionAssert.AreEqual(Places(result.Diagnostics), Places(editor), "The build says:\n" + Show(result.Diagnostics) + "\nThe editor says:\n" + Show(editor));
    }

    /// <summary>The only diagnostic with this code.</summary>
    public static Diagnostic Single(IEnumerable<Diagnostic> diagnostics, string id)
    {
        var all = diagnostics.ToList();
        var matching = all.Where(d => d.Id == id).ToList();
        Assert.HasCount(1, matching, "Expected exactly one " + id + ", got:\n" + Show(all));
        return matching[0];
    }

    /// <summary>
    /// The diagnostic covers exactly the given occurrence of <paramref name="snippet"/> in its file:
    /// same line, same column and same extent.
    /// </summary>
    public static void AssertAt(Diagnostic diagnostic, string snippet, int occurrence = 0)
        => AssertAt(diagnostic.Location, snippet, occurrence, diagnostic.ToString());

    public static void AssertAt(Location location, string snippet, int occurrence = 0, string? what = null)
    {
        Assert.IsTrue(location.IsInSource, "The location must be in source: " + what);
        var text = location.SourceTree!.GetText();
        var source = text.ToString();
        var index = -1;
        for (var i = 0; i <= occurrence; i++)
        {
            index = source.IndexOf(snippet, index + 1, StringComparison.Ordinal);
            Assert.IsGreaterThanOrEqualTo(0, index, "The test source does not contain occurrence " + occurrence + " of '" + snippet + "'.");
        }

        var expected = text.Lines.GetLinePosition(index);
        var actual = location.GetLineSpan().StartLinePosition;
        Assert.AreEqual(expected, actual, "Line and column of '" + snippet + "': " + what);
        Assert.AreEqual(snippet, source.Substring(location.SourceSpan.Start, location.SourceSpan.Length), "Extent: " + what);
    }
}
