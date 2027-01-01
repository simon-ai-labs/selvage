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

    /// <summary>Whoever starts a process without ProcessRunner lets the system look for the program, also in the current directory (GHSA-f3mp-rgpq-v33g).</summary>
    [TestMethod]
    public void OnlyTheProcessRunnerStartsProcesses()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f) is var text && (text.Contains("ProcessStartInfo", StringComparison.Ordinal) || text.Contains("Process.Start(", StringComparison.Ordinal))).Select(Path.GetFileName).ToArray();
        CollectionAssert.AreEqual(new[] { "ProcessRunner.cs" }, files);
    }
}
