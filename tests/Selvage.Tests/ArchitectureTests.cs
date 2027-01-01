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

    private const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const string Reader = "Selvage.Backend.Lean.ProgramExtractor+Reader";
    private const string Tables = "Selvage.Backend.Lean.ProgramTables";

    /// <summary>Lean believes the tables, and the reader fills them. Nobody else gets one to ask it something (issue 497).</summary>
    [TestMethod]
    public void OnlyTheExtractionMakesAReader()
    {
        var makers = typeof(ProgramExtractor).Assembly.GetTypes().SelectMany(Methods)
            .Where(m => Named(m, static opcode => opcode == 0x73).Any(made => made.DeclaringType?.FullName == Reader)).ToList();
        Assert.IsNotEmpty(makers, "The search finds the place.");
        // The function inside of Extract is a method of the class, or of one the compiler makes for its variables.
        var others = makers.Where(m => !(m.Name.StartsWith("<Extract>", StringComparison.Ordinal) && (m.DeclaringType == typeof(ProgramExtractor) || m.DeclaringType!.DeclaringType == typeof(ProgramExtractor))))
            .Select(m => $"{m.DeclaringType}::{m.Name}").ToList();
        Assert.IsEmpty(others, string.Join(", ", others));
    }

    /// <summary>Access and loading are questions about the metadata. What they answer does not depend on what the program has read so far (issue 497).</summary>
    [TestMethod]
    public void AccessAndLoadingKnowNothingOfTheTables()
    {
        string[] trusted = [Reader, Tables];
        Assert.Contains(Tables, Uses(typeof(ProgramExtractor).Assembly.GetType("Selvage.Backend.Lean.VirtualCalls", throwOnError: true)!, trusted), "The search finds a use.");
        Assert.Contains(Reader, Uses(typeof(ProgramExtractor), trusted), "The search finds a use.");
        Assert.IsEmpty(Uses(typeof(MemberAccess), trusted));
        Assert.IsEmpty(Uses(typeof(TypeLoading), trusted));
    }

    /// <summary>Which of the types stand in the fields, the signatures or the code of a class and of those inside of it.</summary>
    private static List<string> Uses(Type type, string[] of)
    {
        var names = type.GetNestedTypes(Own).Where(t => !of.Contains(t.FullName)).Prepend(type).SelectMany(t => t.GetFields(Own).Select(f => f.ToString()!)
            .Concat(Methods(t).SelectMany(m => Named(m, static _ => true).Prepend(m).Select(n => $"{n.DeclaringType} {n}").Concat(m.GetMethodBody()?.LocalVariables.Select(l => l.ToString()!) ?? [])))).ToList();
        return [.. of.Where(o => names.Exists(n => Regex.IsMatch(n, Regex.Escape(o) + @"(?!\w)")))];
    }

    private static IEnumerable<MethodBase> Methods(Type type) => type.GetMethods(Own).Concat<MethodBase>(type.GetConstructors(Own));

    /// <summary>The members and types whose token stands behind such a byte of the code of a method. Too many are no harm, as in <see cref="Referenced"/>.</summary>
    private static IEnumerable<MemberInfo> Named(MethodBase method, Func<byte, bool> behind)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var i = 0; i + 4 < il.Length; i++)
        {
            var token = BitConverter.ToInt32(il, i + 1);
            if (!behind(il[i]) || (token >> 24) is not (0x01 or 0x02 or 0x04 or 0x06 or 0x0A or 0x1B or 0x2B))
            {
                continue;
            }

            MemberInfo? named = null;
            try
            {
                named = method.Module.ResolveMember(token, method.DeclaringType!.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : []);
            }
            catch (ArgumentException)
            {
                // Four bytes that only look like a token.
            }

            if (named is not null)
            {
                yield return named;
            }
        }
    }
}
