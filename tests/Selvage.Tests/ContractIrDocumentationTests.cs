namespace Selvage.Tests;

[TestClass]
public sealed class ContractIrDocumentationTests
{
    // issue 147
    [TestMethod]
    public void SpecificationMatchesTheBoundRulesAndNamesEveryNode()
    {
        const string source = """
            using Selvage;
            public static class Examples
            {
                [Verify]
                public static bool IsOpen(string s)
                {
                    Spec.Ensures((bool r) => r == (s == "open"));
                    return s == "open";
                }

                [Verify]
                public static int Read(int? n)
                {
                    Spec.Requires(n.HasValue);
                    Spec.Ensures((int r) => r == n.Value);
                    return n.Value;
                }
            }
            """;
        var compilation = CSharpCompilation.Create("Sample", [CSharpSyntaxTree.ParseText(source, path: "Examples.cs")],
            [.. TestAssemblies.Runtime, MetadataReference.CreateFromFile(typeof(VerifyAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "netstandard.dll"))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var contracts = ContractBinder.Bind(compilation);
        Assert.IsEmpty(contracts.Diagnostics, string.Join("\n", contracts.Diagnostics));
        Assert.HasCount(2, contracts.Rules);

        var document = File.ReadAllText(Path.Combine(Repo.Root, "spec", "contract-ir-v1.md")).ReplaceLineEndings("\n");
        foreach (var contract in contracts.Rules)
        {
            var json = IrJsonWriter.WriteRule(contract.Rule).ReplaceLineEndings("\n").TrimEnd();
            StringAssert.Contains(document, $"```json\n{json}\n```");
        }

        foreach (var name in Enum.GetNames<IrKind>().Concat(Enum.GetNames<IrOp>()).Concat(Enum.GetNames<IrObservationKind>()))
        {
            StringAssert.Contains(document, $"`{name.ToLowerInvariant()}`");
        }
    }
}
