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
        string[] allowed = ["ResultDocument", "RuleResult", "Counterexample", "SubjectIdentity", "ToolIdentity", "ResultStatus", "EvidenceLevel", "EvidenceJson", "ExitCodes", "Hint", "SourcePlace", "OpenCause"];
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

    /// <summary>The decision judges what lies on the disk. A run must not be able to hand it a result (issue 188).</summary>
    [TestMethod]
    public void TheDecisionKnowsNothingOfTheRunAndItsJobs()
    {
        using var pe = new PEReader(File.OpenRead(typeof(Decision).Assembly.Location));
        var metadata = pe.GetMetadataReader();
        var names = metadata.TypeDefinitions.ToDictionary(h => h, h => metadata.GetString(metadata.GetTypeDefinition(h).Name));
        HashSet<string> run = ["RunContext", "RuleJob", "OpenQuestions", "PlannedRule"];
        Assert.IsTrue(run.IsSubsetOf(names.Values), "The types have these names.");

        // Every type the compiler made for an asynchronous method lies in the class of the method.
        HashSet<string> Used(string type) => metadata.TypeDefinitions.Where(h => names[h] == type || Owner(h) == type)
            .SelectMany(h => metadata.GetTypeDefinition(h).GetMethods()).SelectMany(m => Referenced(pe, metadata, m)).ToHashSet(StringComparer.Ordinal);
        string? Owner(TypeDefinitionHandle h) => metadata.GetTypeDefinition(h).GetDeclaringType() is { IsNil: false } owner ? names[owner] : null;

        Assert.IsTrue(Used("VerifyPipeline").Overlaps(run), "The search finds a use.");
        Assert.IsFalse(Used("Decision").Overlaps(run), string.Join(", ", Used("Decision").Intersect(run)));
    }

    /// <summary>The types whose members the body of a method names, read as every four bytes that form a token. Too many are no harm: a foreign one would have to be one of the run.</summary>
    private static IEnumerable<string> Referenced(PEReader pe, MetadataReader metadata, MethodDefinitionHandle handle)
    {
        var method = metadata.GetMethodDefinition(handle);
        if (method.RelativeVirtualAddress == 0)
        {
            yield break;
        }

        var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!;
        for (var i = 0; i + 4 < il.Length; i++)
        {
            // call, callvirt, newobj, ldfld and stfld are followed by the token of the member.
            if (il[i] is not (0x28 or 0x6F or 0x73 or 0x7B or 0x7D))
            {
                continue;
            }

            var token = BitConverter.ToInt32(il, i + 1);
            var row = token & 0xFFFFFF;
            TypeDefinitionHandle? owner = (token >> 24) switch
            {
                0x06 when row > 0 && row <= metadata.MethodDefinitions.Count => metadata.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(row)).GetDeclaringType(),
                0x04 when row > 0 && row <= metadata.FieldDefinitions.Count => metadata.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(row)).GetDeclaringType(),
                _ => null,
            };
            if (owner is { } type)
            {
                yield return metadata.GetString(metadata.GetTypeDefinition(type).Name);
            }
        }
    }
}
