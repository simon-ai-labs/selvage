using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Selvage.Reporting;

namespace Selvage.Tests;

/// <summary>References between the projects under src/ that a decision limits (docs/adr/ADR-07-shared-result-types.md).</summary>
[TestClass]
public sealed class ArchitectureTests
{
    private static HashSet<string> TypesUsedFrom(string assemblyPath, string reference)
    {
        using var pe = new PEReader(File.OpenRead(assemblyPath));
        var metadata = pe.GetMetadataReader();
        return metadata.TypeReferences.Select(metadata.GetTypeReference)
            .Where(t => t.ResolutionScope.Kind == HandleKind.AssemblyReference
                && metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope).Name) == reference)
            .Select(t => metadata.GetString(t.Name)).ToHashSet(StringComparer.Ordinal);
    }

    [TestMethod]
    public void ReportingReadsOnlyTheResult()
    {
        var used = TypesUsedFrom(typeof(Reports).Assembly.Location, "Selvage.Evidence");
        Assert.Contains("ResultDocument", used, "The search finds the references.");
        string[] allowed = ["ResultDocument", "RuleResult", "Counterexample", "SubjectIdentity", "ToolIdentity", "ResultStatus", "EvidenceLevel", "EvidenceJson", "ExitCodes", "Hint", "SourcePlace"];
        Assert.IsEmpty(used.Except(allowed), string.Join(", ", used.Except(allowed)));
    }
}
