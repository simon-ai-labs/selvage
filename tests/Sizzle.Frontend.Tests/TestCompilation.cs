using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sizzle.Frontend.Tests;

/// <summary>Baut eine Compilation aus Quelltext, wie sie die CLI aus einem Vertragsprojekt bildet.</summary>
internal static class TestCompilation
{
    public const string Product = """
        namespace Shop
        {
            public static class Calc
            {
                public static long Diff(long a, long b) => a - b;
                public static int Diff(int a, int b) => a - b;
                public static long Sum(long a, long b) => a + b;
                public static bool Positive(long a) => a > 0;
                public static long Widen(int a) => a;
                public static long Scale(long a, int b) => a;
                public static long Generic<T>(long a) => a;
                public static decimal Money(decimal a) => a;
                public static long ByRef(ref long a) => a;
            }
            public class Service
            {
                public long Instance(long a) => a;
            }
        }
        namespace Other
        {
            public static class Calc
            {
                public static long Diff(long a, long b) => b - a;
            }
        }
        """;

    private static readonly Lazy<MetadataReference[]> Platform = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "System.Linq.Expressions.dll" or "netstandard.dll" or "System.Core.dll" or "Microsoft.CSharp.dll" or "System.Collections.dll")
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(Sizzle.Contracts.Verify).Assembly.Location))
            .ToArray());

    public static Compilation Create(string contracts, string path = "Rules.cs", string product = Product)
    {
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        var productCompilation = CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText(product, path: "Product.cs")], Platform.Value, options);
        var errors = productCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join("\n", errors.Select(e => e.ToString())));
        return CSharpCompilation.Create("Shop.Contracts", [CSharpSyntaxTree.ParseText(contracts, path: path)],
            Platform.Value.Append(productCompilation.ToMetadataReference()), options);
    }

    /// <summary>Verpackt eine einzelne Regel in eine uebersetzbare Datei.</summary>
    public static string Wrap(string rule, string usings = "") => $$"""
        using Sizzle.Contracts;
        using Shop;
        {{usings}}
        public static class Rules
        {
            public static readonly IRule R = {{rule}};
        }
        """;
}
