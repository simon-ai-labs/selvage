using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Selvage.Backend.Lean;

namespace Selvage.Shapes;

/// <summary>
/// The tests of Roslyn have C# code next to the IL the compiler has to emit for it. This compiles the code of every test that calls
/// <c>VerifyIL</c> and says for each method whether Selvage accepts its IL, and why not. What the IL should be is not compared: that is the
/// business of Roslyn.
/// </summary>
public static class Shapes
{
    private static readonly CSharpParseOptions Parsing = new(LanguageVersion.Preview, DocumentationMode.None);

    private static readonly Lazy<MetadataReference[]> Platform = new(() => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray());

    /// <summary>The C# programs in the string literals of every test that calls VerifyIL: the name of the test, a number, and the text.</summary>
    public static IEnumerable<(string Test, int Number, string Code)> Programs(string file)
    {
        foreach (var test in CSharpSyntaxTree.ParseText(file, Parsing).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (!test.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "VerifyIL" }))
            {
                continue;
            }

            var number = 0;
            foreach (var literal in test.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)))
            {
                var tree = CSharpSyntaxTree.ParseText(literal.Token.ValueText, Parsing);
                if (!tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error) && tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Any())
                {
                    yield return (test.Identifier.Text, number++, literal.Token.ValueText);
                }
            }
        }
    }

    /// <summary>One line for each method of the program: accepted, outside the automation or outside the model. <c>null</c> if it does not compile alone.</summary>
    public static IReadOnlyList<string>? Methods(string code)
    {
        var compilation = CSharpCompilation.Create("Shapes", [CSharpSyntaxTree.ParseText(code, Parsing)], Platform.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: true));
        using var stream = new MemoryStream();
        try
        {
            if (!compilation.Emit(stream).Success)
            {
                return null;
            }
        }
        catch (InvalidOperationException e)
        {
            // A defect of the compiler, not of the code: some tests are there because an older version failed.
            return ["the compiler failed\t" + e.Message.ReplaceLineEndings(" ")];
        }

        var image = stream.ToArray();
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var lines = new List<string>();
        foreach (var handle in md.MethodDefinitions.Where(m => md.GetMethodDefinition(m).RelativeVirtualAddress != 0))
        {
            var method = md.GetMethodDefinition(handle);
            var type = md.GetTypeDefinition(method.GetDeclaringType());
            var token = MetadataTokens.GetToken(handle);
            var extraction = ProgramExtractor.Extract(image, token, []);
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{md.GetString(type.Name)}::{md.GetString(method.Name)}#{token & 0xFFFFFF}\t")
                + (extraction.Unsupported ?? extraction.Uncovered ?? "accepted").ReplaceLineEndings(" "));
        }

        return lines;
    }
}
