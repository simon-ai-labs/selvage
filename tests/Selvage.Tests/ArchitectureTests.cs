using System.Text.RegularExpressions;
using System.Xml.Linq;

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

    /// <summary>The converter of .NET also takes a number, and any number. A document that was changed would then read as something that nobody wrote.</summary>
    [TestMethod] // issue 482
    public void EveryEnumOfTheEvidenceIsReadByItsNameOnly()
    {
        var converters = typeof(ResultStatus).Assembly.GetTypes().Where(t => t.IsEnum)
            .Select(t => (t.Name, Converter: t.GetCustomAttribute<System.Text.Json.Serialization.JsonConverterAttribute>()?.ConverterType?.GetGenericTypeDefinition())).ToList();
        Assert.Contains((nameof(ResultStatus), (Type?)typeof(EnumNameConverter<>)), converters, "The search finds the converters.");
        Assert.IsEmpty(converters.Where(c => c.Converter is not null && c.Converter != typeof(EnumNameConverter<>)));
    }

    /// <summary>Only <see cref="AssemblyImage"/> opens a PDB, because .NET throws more for a damaged one than a caller expects.</summary>
    [TestMethod] // issue 480
    public void OnlyTheImageOpensAPdb()
    {
        static bool Opens(string assemblyPath)
        {
            using var pe = new PEReader(File.OpenRead(assemblyPath));
            var metadata = pe.GetMetadataReader();
            return metadata.MemberReferences.Any(m => metadata.GetString(metadata.GetMemberReference(m).Name) == nameof(PEReader.TryOpenAssociatedPortablePdb));
        }

        Assert.IsTrue(Opens(typeof(AssemblyImage).Assembly.Location), "The search finds the use.");
        Assert.IsFalse(Opens(typeof(Decision).Assembly.Location));
    }

    /// <summary>Whoever starts a process without ProcessRunner lets the system look for the program, also in the current directory (GHSA-f3mp-rgpq-v33g).</summary>
    [TestMethod]
    public void OnlyTheProcessRunnerStartsProcesses()
    {
        CollectionAssert.AreEqual(new[] { "ProcessRunner.cs" }, SourcesWith("ProcessStartInfo").Union(SourcesWith("Process.Start(")).ToArray());
    }

    /// <summary>A result that somebody invents says nothing about a tool, and a second way to compile the library has messages of its own.</summary>
    [TestMethod] // issue 487
    [DataRow("new ProcessResult(", "ProcessRunner.cs")]
    [DataRow("\"build\", \"Selvage\"", "LeanRunner.cs")]
    public void OnlyOnePlaceOfTheSource(string text, string file)
        => CollectionAssert.AreEqual(new[] { file }, SourcesWith(text));

    /// <summary>A second place that opens a lock would have to tell a held one from a broken one again.</summary>
    [TestMethod] // issue 488
    public void OnlyOnePlaceOpensALock()
        => CollectionAssert.AreEqual(new[] { "ExclusiveFile.cs" }, SourcesWith("FileMode.OpenOrCreate").Intersect(SourcesWith("FileShare.None")).ToArray());

    [TestMethod] // issue 489
    public void OnlyOnePlaceReplacesAFile()
        => CollectionAssert.AreEqual(new[] { "AtomicFile.cs" }, SourcesWith("File.Move(").Intersect(SourcesWith("overwrite: true")).ToArray());

    /// <summary>A second catch could go on without the file, and that the two types belong together is said once.</summary>
    [TestMethod] // issue 490
    public void AFileThatCannotBeUsedEndsTheCommand()
    {
        CollectionAssert.AreEquivalent(new[] { "CommandLine.cs", "BindCommand.cs" }, SourcesWith("catch (RunFileException"));
        var filters = SourcesWith("is IOException").Intersect(SourcesWith("or UnauthorizedAccessException")).ToArray();
        CollectionAssert.AreEqual(new[] { "FileFailures.cs" }, filters, string.Join(", ", filters));
    }

    private static string?[] SourcesWith(string text)
        => [.. Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains(text, StringComparison.Ordinal)).Select(Path.GetFileName)];

    /// <summary>With a default value a caller can forget the token, and its tool goes on when Selvage is stopped.</summary>
    [TestMethod] // issue 485
    public void NoTokenOfTheCommandLineToolHasADefaultValue()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var tokens = typeof(Decision).Assembly.GetTypes().SelectMany(t => t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)))
            .SelectMany(m => m.GetParameters().Where(p => p.ParameterType == typeof(CancellationToken)).Select(p => (Method: $"{m.DeclaringType!.Name}.{m.Name}", p.HasDefaultValue))).ToList();
        Assert.IsGreaterThan(50, tokens.Count, "The search finds the tokens.");
        var forgotten = tokens.Where(t => t.HasDefaultValue).Select(t => t.Method).ToArray();
        Assert.IsEmpty(forgotten, string.Join(", ", forgotten));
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

    /// <summary>
    /// issue 518: the rules for the source of Selvage are on in every build of src and tests, from a fixed release. They do not reach a sample or a project from the
    /// template, which are to look like the project of a user.
    /// </summary>
    [TestMethod]
    public void TheBuildChecksTheSourceOfSelvageAndNothingElse()
    {
        foreach (var directory in new[] { "src", "tests" })
        {
            var props = Path.Combine(Repo.Root, directory, "Directory.Build.props");
            Assert.IsTrue(File.Exists(props), props);
            var properties = XDocument.Load(props).Descendants("PropertyGroup").Elements().ToLookup(e => e.Name.LocalName, e => e.Value);
            CollectionAssert.AreEqual(new[] { "11.0-recommended" }, properties["AnalysisLevel"].ToArray(), directory);
            CollectionAssert.AreEqual(new[] { "true" }, properties["EnforceCodeStyleInBuild"].ToArray(), directory);
            CollectionAssert.AreEqual(new[] { "true" }, properties["EnableNETAnalyzers"].ToArray(), directory);
            var layout = File.ReadAllLines(Path.Combine(Repo.Root, directory, ".editorconfig"));
            Assert.AreEqual("root = true", layout[0], directory);
            // As .gitattributes has it. Without this line IDE0055 asks for the line ends of the system, and nothing compiles on Windows.
            Assert.Contains("end_of_line = lf", layout, directory);
        }

        Assert.IsFalse(File.Exists(Path.Combine(Repo.Root, ".editorconfig")));
        foreach (var directory in new[] { "samples", "pack" })
        {
            Assert.IsEmpty(Directory.GetFiles(Path.Combine(Repo.Root, directory), ".editorconfig", SearchOption.AllDirectories), directory);
        }
    }

    /// <summary>issue 518: a rule that is switched off has its reason beside it: in the comment on the line above, in an .editorconfig as well as at a NoWarn of a project.</summary>
    [TestMethod]
    public void EveryRuleThatIsSwitchedOffHasAReason()
    {
        var off = 0;
        foreach (var directory in new[] { "src", "tests" })
        {
            var root = Path.Combine(Repo.Root, directory);
            foreach (var file in (string[])[Path.Combine(root, ".editorconfig"), Path.Combine(root, "Directory.Build.props"), .. Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories)])
            {
                // A sample of an older version in tests/fixtures is a subject and not code of Selvage.
                if (file.Contains("fixtures", StringComparison.Ordinal))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!Regex.IsMatch(lines[i], @"severity\s*=\s*none|<NoWarn"))
                    {
                        continue;
                    }

                    off++;
                    var above = i > 0 ? lines[i - 1].Trim() : "";
                    Assert.IsTrue(above.StartsWith('#') || above.EndsWith("-->", StringComparison.Ordinal), $"{Path.GetRelativePath(Repo.Root, file)}({i + 1}): {lines[i].Trim()}");
                }
            }
        }

        Assert.AreNotEqual(0, off, "The search finds the rules.");
    }

    /// <summary>issue 518: the output of a run on one machine was committed by mistake.</summary>
    [TestMethod]
    public void TheRootHoldsNoLog()
    {
        var logs = Directory.GetFiles(Repo.Root, "*.log").Select(Path.GetFileName).ToArray();
        Assert.IsEmpty(logs, string.Join(", ", logs));
    }

    /// <summary>issue 518: an entry that no project names has no effect, and looks as if it had.</summary>
    [TestMethod]
    public void EveryPackageVersionIsUsed()
    {
        var used = new[] { "src", "tests", "samples", "pack", "eng" }.SelectMany(d => Directory.GetFiles(Path.Combine(Repo.Root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => Path.GetExtension(f) is ".csproj" or ".props" or ".targets").Select(File.ReadAllText).ToList();
        var packages = XDocument.Load(Path.Combine(Repo.Root, "Directory.Packages.props")).Descendants("PackageVersion").Select(p => p.Attribute("Include")!.Value).ToList();
        Assert.IsNotEmpty(packages);
        var unused = packages.Where(p => !used.Any(text => text.Contains($"PackageReference Include=\"{p}\"", StringComparison.Ordinal))).ToArray();
        Assert.IsEmpty(unused, string.Join(", ", unused));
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

    private static readonly IReadOnlyDictionary<ushort, OpCode> Opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));

    /// <summary>The members and types named by complete instructions of the method, at their real boundaries.</summary>
    private static IEnumerable<MemberInfo> Named(MethodBase method, Func<byte, bool> behind)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var offset = 0; offset < il.Length;)
        {
            var first = il[offset++];
            var value = first == 0xFE ? (ushort)(0xFE00 | il[offset++]) : first;
            var opcode = Opcodes[value];
            var size = opcode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => checked(4 + 4 * BitConverter.ToInt32(il, offset)),
                _ => 4,
            };
            if (size == 4 && behind(first) && opcode.OperandType is OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineType or OperandType.InlineTok)
            {
                var token = BitConverter.ToInt32(il, offset);
                MemberInfo? named = null;
                try
                {
                    named = method.Module.ResolveMember(token, method.DeclaringType!.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : []);
                }
                catch (ArgumentException)
                {
                    // A valid instruction can name a token that reflection cannot resolve.
                }

                if (named is not null)
                {
                    yield return named;
                }
            }

            offset += size;
        }
    }

}
