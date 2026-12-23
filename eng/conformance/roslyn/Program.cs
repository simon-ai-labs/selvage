using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Selvage.Backend.Lean;

// Which methods does Selvage accept, as another version of the compiler writes them?
//
//   dotnet run -c Release --project eng/conformance/roslyn -- <checkout of dotnet/roslyn> before.tsv
//   dotnet run -c Release --project eng/conformance/roslyn -p:RoslynVersion=5.13.0 -- <checkout of dotnet/roslyn> after.tsv
//   diff before.tsv after.tsv
//
// Sources: every string in a test method that calls VerifyIL, below src/Compilers/CSharp/Test, if it compiles on its own; in Release and Debug.
// A line is the test, the configuration, the method and the verdict: accepted, open (the model describes it, the automation does not
// cover it) or refused, with the reason. A method that was accepted before and is refused now needs a look before the update.

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: CompilerShapes <checkout of dotnet/roslyn> <result.tsv>");
    return 4;
}

var tests = Path.Combine(args[0], "src", "Compilers", "CSharp", "Test");
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is var f && (f.StartsWith("System.", StringComparison.Ordinal) || f is "netstandard.dll" or "mscorlib.dll" or "Microsoft.CSharp.dll"))
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var lines = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).AsParallel().AsOrdered()
    .SelectMany(file => Sources(file).SelectMany(s => Verdicts(s.Name, s.Text))).ToList();
File.WriteAllLines(args[1], lines);

Console.WriteLine($"Compiler {typeof(CSharpCompilation).Assembly.GetName().Version}: {lines.Count} methods");
foreach (var group in lines.GroupBy(l => l.Split('\t')[3]).OrderByDescending(g => g.Count()))
{
    Console.WriteLine($"  {group.Key}: {group.Count()}");
}

return lines.Count > 0 ? 0 : 1;

IEnumerable<(string Name, string Text)> Sources(string file)
{
    var text = File.ReadAllText(file);
    if (!text.Contains("VerifyIL(", StringComparison.Ordinal))
    {
        yield break;
    }

    var name = Path.GetRelativePath(tests, file).Replace('\\', '/');
    foreach (var method in CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
    {
        if (!method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(IsVerifyIL))
        {
            continue;
        }

        var number = 0;
        foreach (var literal in method.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression) && !l.Ancestors().OfType<InvocationExpressionSyntax>().Any(IsVerifyIL)))
        {
            // Names and expected outputs are strings as well; a program has a body.
            if (literal.Token.ValueText.Contains('{', StringComparison.Ordinal))
            {
                yield return ($"{name}\t{method.Identifier.ValueText}#{++number}", literal.Token.ValueText);
            }
        }
    }
}

static bool IsVerifyIL(InvocationExpressionSyntax call) => call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "VerifyIL" };

IEnumerable<string> Verdicts(string name, string source)
{
    foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
    {
        if (Compile(source, optimization) is not { } image)
        {
            continue;
        }

        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        foreach (var handle in md.MethodDefinitions.Where(h => md.GetMethodDefinition(h).RelativeVirtualAddress != 0))
        {
            var method = md.GetMethodDefinition(handle);
            var extraction = ProgramExtractor.Extract(image, MetadataTokens.GetToken(handle), []);
            var (verdict, reason) = extraction.Unsupported is { } unsupported ? ("refused", unsupported) : extraction.Uncovered is { } uncovered ? ("open", uncovered) : ("accepted", "");
            // The token tells overloads apart.
            yield return $"{name}\t{optimization} {md.GetString(md.GetTypeDefinition(method.GetDeclaringType()).Name)}::{md.GetString(method.Name)} {MetadataTokens.GetToken(handle):x8}\t{verdict}\t{reason.ReplaceLineEndings(" ")}";
        }
    }
}

byte[]? Compile(string source, OptimizationLevel optimization)
{
    var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview));
    var program = tree.GetCompilationUnitRoot().Members.Any(m => m is GlobalStatementSyntax);
    using var image = new MemoryStream();
    var result = CSharpCompilation.Create("Shapes", [tree], references,
        new CSharpCompilationOptions(program ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization, allowUnsafe: true)).Emit(image);
    return result.Success ? image.ToArray() : null;
}
