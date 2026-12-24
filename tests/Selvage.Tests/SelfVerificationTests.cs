using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Selvage.Backend.Lean;

namespace Selvage.Tests;

/// <summary>
/// Selvage verifies itself with its last published version (docs/adr/ADR-16-self-verification.md). Every named method whose IL the
/// extraction accepts carries a rule or stands here with the reason why it has none.
/// </summary>
[TestClass]
public sealed class SelfVerificationTests
{
    /// <summary>Methods whose IL is accepted but that have no rule: none can describe the signature or kind, or it is not written yet.</summary>
    private static readonly Dictionary<string, string> WithoutRule = new(StringComparer.Ordinal)
    {
        ["IrNumbers.Of/1"] = "returns a Nullable; the rule is not written yet",
        ["IrField.Equals/1"] = "compares strings; the rule is not written yet",
        ["LeanEmitter.Ty/1"] = "returns a string; the rule is not written yet",
        ["LoopTranslator.IsLoopClause/1"] = "compares strings; the rule is not written yet",
        ["ProgramText.Flag/1"] = "returns a string; the rule is not written yet",
        ["IrSlot.Class/1"] = "takes a string; the rule is not written yet",
        ["IrCall.Entered/1"] = "takes a list of any objects",
        ["IrCall.Returned/3"] = "takes lists of any objects",
        ["NameProvider.GetPinnedType/1"] = "takes and returns a string; the rule is not written yet",
        ["NameProvider.GetModifiedType/3"] = "takes and returns a string; the rule is not written yet",
    };

    private static readonly string[] Assemblies = ["Selvage.Frontend", "Selvage.Evidence", "Selvage.Backend.Lean", "Selvage.Reporting", "Selvage.Cli"];

    private static string Key(string type, string method, int parameters) => $"{type}.{method}/{parameters}";

    private static HashSet<string> Accepted(string assembly)
    {
        // The output directory of the project itself: a run that measures coverage changes the copies next to the tests.
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var image = File.ReadAllBytes(Path.Combine(output.Parent!.Parent!.FullName, assembly, output.Name, (assembly == "Selvage.Cli" ? "selvage" : assembly) + ".dll"));
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var accepted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            var name = md.GetString(method.Name);
            var type = md.GetString(md.GetTypeDefinition(method.GetDeclaringType()).Name);
            // Constructors and operators cannot carry a rule, and rules for accessors are not written yet (ADR-16); names with '<' come from the compiler.
            if (method.RelativeVirtualAddress == 0 || (method.Attributes & System.Reflection.MethodAttributes.SpecialName) != 0 || name.Contains('<') || type.Contains('<'))
            {
                continue;
            }

            var extraction = ProgramExtractor.Extract(image, MetadataTokens.GetToken(handle), [], texts: Selvage.Frontend.Ir.IrText.Number);
            // Rules for methods with structs of the assembly are not written yet (ADR-16); 1.0.1, the verifier before, did not describe structs.
            if (extraction is { Unsupported: null, Uncovered: null, Image.Structs.Count: 0 })
            {
                accepted.Add(Key(type, name, method.GetParameters().Count(p => md.GetParameter(p).SequenceNumber > 0)));
            }
        }

        return accepted;
    }

    /// <summary>The methods in the source, each with whether it carries <c>[Verify]</c>.</summary>
    private static ILookup<string, bool> Written(string assembly)
        => Directory.EnumerateFiles(Path.Combine(Repo.Root, "src", assembly), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(m => m.Parent is TypeDeclarationSyntax)
            .ToLookup(m => Key(((TypeDeclarationSyntax)m.Parent!).Identifier.Text, m.Identifier.Text, m.ParameterList.Parameters.Count),
                m => m.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() == "Verify"), StringComparer.Ordinal);

    [TestMethod]
    public void EveryMethodTheExtractionAcceptsCarriesARule()
    {
        var missing = new List<string>();
        var excused = new HashSet<string>(StringComparer.Ordinal);
        var rules = 0;
        foreach (var assembly in Assemblies)
        {
            var written = Written(assembly);
            rules += written.Sum(m => m.Count(v => v));
            // A method that only the compiler wrote, such as a member of a record, is not in the source.
            foreach (var method in Accepted(assembly).Where(written.Contains))
            {
                if (WithoutRule.ContainsKey(method))
                {
                    excused.Add(method);
                }
                else if (!written[method].All(v => v))
                {
                    missing.Add($"{assembly}: {method}");
                }
            }
        }

        Assert.IsGreaterThan(40, rules, "The search found the rules.");
        Assert.IsEmpty(missing, "Accepted, but without [Verify]: " + string.Join(", ", missing));
        CollectionAssert.AreEquivalent(WithoutRule.Keys.ToList(), excused.ToList(), "Every exception is still needed.");
    }

    [TestMethod]
    public void EveryAssemblyWithRulesIsVerifiedByThePublishedPackage()
    {
        foreach (var assembly in Assemblies)
        {
            var project = File.ReadAllText(Path.Combine(Repo.Root, "src", assembly, assembly + ".csproj"));
            Assert.AreEqual(Written(assembly).Any(m => m.Any(v => v)), project.Contains("SelfVerification.props", StringComparison.Ordinal), assembly);
        }
    }
}
