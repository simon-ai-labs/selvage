using System.CodeDom.Compiler;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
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
    /// <summary>The release that proves the rules of this checkout.</summary>
    private const string Published = "1.1.2";

    private const string OfAStruct = "an instance member of a struct cannot carry a rule";
    private const string ReadsAList = $"reads a list in a field or behind an interface; version {Published}, which checks this build, does not describe that (ADR-61, issue 117)";
    private const string TakesAnImmutableArray = $"takes an ImmutableArray; version {Published}, which checks this build, does not describe that (ADR-77, issue 571)";
    private const string TakesAListOfStructs = $"takes a list whose entries are structs; version {Published}, which checks this build, does not describe that (ADR-77, issue 571)";
    private const string AsksASet = $"asks a set or a dictionary for a key; version {Published}, which checks this build, does not describe that (ADR-62, issue 117)";
    private const string AsksEveryEntry = $"asks a condition for every entry of a list; version {Published}, which checks this build, does not describe that (ADR-63, issue 118)";
    private const string SearchesAList = $"looks for the first entry of a list that meets a condition; version {Published}, which checks this build, does not describe that (ADR-74, issue 568)";
    private const string QueriesAList = $"goes through a list with Where or Select; version {Published}, which checks this build, does not describe that (ADR-75, issue 569)";
    private const string WritesANumber = $"makes a text of a number or an enum; version {Published}, which checks this build, does not describe that (ADR-64, issue 115)";
    private const string WritesALong = $"makes a text of a long; version {Published}, which checks this build, does not describe that (ADR-71, issue 574)";
    private const string SearchesStrings = $"uses StartsWith or EndsWith; version {Published}, which checks this build, does not describe them (ADR-60, issue 116)";

    private const string UsesATuple = $"takes or returns a tuple; version {Published}, which checks this build, does not describe that (ADR-78, issue 579)";

    /// <summary>Methods and accessors whose IL is accepted but that have no rule: none can describe or prove them, or it would say nothing.</summary>
    private static readonly Dictionary<string, string> WithoutRule = new(StringComparer.Ordinal)
    {
        ["IrCall.Entered/1"] = "takes a list of any objects",
        ["IrCall.Returned/3"] = "takes lists of any objects",
        ["SourceTrace.Outside/1"] = "chooses between two exception classes, and a clause cannot ask for the class of an object",
        ["PipelineOptions.Format/1"] = "throws an exception class of the assembly, which Spec.Throws cannot name (SEL1016)",
        ["ProgramKinds.IsActionOrFunc/1"] = SearchesStrings,
        ["VirtualCalls.IsOutside/1"] = SearchesStrings,
        ["ObjectProber.IsOptional/1"] = SearchesStrings,
        ["ObjectProber.IsText/1"] = SearchesStrings,
        ["ObjectProber.IsTuple/1"] = SearchesStrings,
        ["ProofPolicy.IsReviewedLibrary/1"] = SearchesStrings,
        ["ProofPolicy.IsProofSource/1"] = SearchesStrings,
        ["LeanEmitter.Asks/1"] = ReadsAList,
        ["ObjectTranslator.Throws/1"] = ReadsAList,
        ["CatalogLoadResult.get_Ok/0"] = ReadsAList,
        ["Arguments.Positional/1"] = ReadsAList,
        ["ProgramAddresses.IsCall/2"] = AsksASet,
        ["VirtualCalls.IsDispose/1"] = AsksASet, // issue 572
        ["IrTarget.get_IsScalar/0"] = AsksEveryEntry,
        ["IrTypeChecker.Floating/2"] = AsksEveryEntry,
        ["IrTypeChecker.Exact/2"] = AsksEveryEntry,
        ["IrArray.Entry/1"] = WritesANumber,
        ["IrNumbers.ClrName/1"] = WritesANumber,
        ["IrSlot.Of/2"] = WritesANumber,
        ["ProgramDecoder.Text/1"] = WritesANumber,
        ["ProgramFilters.Text/1"] = WritesANumber,
        ["ProgramOptional.Name/1"] = WritesANumber,
        ["ProgramPaths.Text/1"] = WritesANumber,
        ["LeanEmitter.Part/2"] = WritesANumber,
        ["LeanEmitter.PartName/1"] = WritesANumber,
        ["Reader.PartName/1"] = WritesANumber,
        ["LoopPlaces.Text/1"] = WritesANumber,
        ["ObjectProber.Index/1"] = WritesANumber,
        ["ObjectProber.Reference/1"] = WritesANumber,
        ["ObjectProber.NewArray/1"] = WritesANumber,
        ["NameProvider.GetGenericMethodParameter/2"] = WritesANumber,
        ["NameProvider.GetGenericTypeParameter/2"] = WritesANumber,
        ["CilPaths.Reason/2"] = WritesALong,
        ["ExtractedText.Constant/2"] = WritesALong,
        ["ExtractedText.Instruction/1"] = WritesALong,
        ["ThreadReads.IsSettled/1"] = "adds two kinds to what a method with a rule says, so a rule would repeat the body",
        ["ProgramTypes.IsClass/1"] = AsksASet,
        ["ProgramKinds.IsForeignEnum/1"] = AsksASet, // issue 497
        ["ProgramRegions.Own/1"] = UsesATuple,
        ["ProgramRegions.Nested/2"] = UsesATuple,
        ["ProofIndex.Names/1"] = AsksASet,
        ["PortableProgram.Of/1"] = AsksASet, // issue 565
        ["TokenLabels.Of/1"] = AsksASet,
        ["ThreadReads.IsFree/2"] = AsksEveryEntry,
        ["IrField.Equals/1"] = "the one for an IrField has a rule; the other takes any object, and a rule can only name classes of its own assembly (SEL1009)",
        ["IrArray.IsStep/1"] = "a rule would repeat the body",
        ["RunContext.get_Runner/0"] = "a rule would repeat the body",
        ["SharedProbes.get_Started/0"] = "a rule would repeat the body",
        ["Child.get_Process/0"] = "a rule would repeat the body",
        ["IrObservation.Items/7"] = ReadsAList,
        ["IrObservation.Entry/4"] = ReadsAList, // issue 580
        ["IrTypeChecker.IsListOf/2"] = "a rule would repeat the body",
        ["ObjectTranslator.Found/2"] = ReadsAList,
        ["ObjectTranslator.IsChosen/1"] = "a rule would repeat the body",
        ["ObjectTranslator.get_FirstRoot/0"] = "a rule would repeat the body",
        ["ObjectTranslator.get_IsCondition/0"] = "a rule would repeat the body",
        ["IrObservation.get_IsCount/0"] = "a rule would repeat the body", // issue 568
        ["IrTarget.get_Parameters/0"] = QueriesAList,
        ["IrRule.get_Inputs/0"] = QueriesAList,
        ["ProgramFilters.Between/3"] = QueriesAList,
        ["ProgramTypes.IsQuery/1"] = SearchesAList, // issue 569
        ["SyntheticTokens.IsOfQuery/1"] = "a rule would repeat the body", // issue 569
        ["Query.get_Where/0"] = "adds a number to a field, so a rule would repeat the body", // issue 569
        ["Query.get_Current/0"] = "adds a number to a field, so a rule would repeat the body", // issue 569
        ["Query.get_Length/0"] = "adds a number to a field, so a rule would repeat the body", // issue 569
        ["Query.get_Take/0"] = "adds a number to a field, so a rule would repeat the body", // issue 569
        ["Query.get_OfSource/0"] = "adds a number to a field, so a rule would repeat the body", // issue 569
        ["Query.get_OfWhere/0"] = "adds a number to a field, so a rule would repeat the body", // issue 569
        ["ProgramPaths.Field/2"] = SearchesAList,
        ["CallSite.Ahead/2"] = SearchesAList,
        ["CallSite.get_SecondBefore/0"] = SearchesAList,
        ["CallSite.get_After/0"] = SearchesAList,
        ["MethodBriefing.Summary/1"] = "chooses a sentence, so a rule would repeat the body",
        ["MethodBriefing.Next/1"] = "chooses a sentence, so a rule would repeat the body",
        ["ResultAnswer.NextFor/1"] = "chooses a sentence, so a rule would repeat the body",
        ["StatusAnswer.NextOf/2"] = "chooses a sentence, so a rule would repeat the body",
        ["IrValue.Of/1"] = OfAStruct,
        ["IrValue.Of/2"] = OfAStruct,
        ["IrValue.Equals/1"] = OfAStruct,
        ["IrValue.get_IsTrue/0"] = OfAStruct,
        ["IrValue.get_Overflow/0"] = OfAStruct,
        ["JobSlots.Enter/1"] = "makes an object and counts",
        ["LeanEmitter.Read/1"] = "returns a literal or what a method with a rule returns, so a rule would repeat the body",
        ["OutsideWords.Behind/1"] = "chooses a sentence, so a rule would repeat the body", // issue 473
        ["ProgramExtraction.get_Unsupported/0"] = "returns a field of a field, so a rule would repeat the body", // issue 473
        ["ProgramBigInteger.Comparison/1"] = "a table from one name to another, so a rule would repeat the body",
        ["ObjectTranslator.get_Observations/0"] = "returns a field, so a rule would repeat the body",
        ["ObjectTranslator.get_ReadsOld/0"] = "returns a field, so a rule would repeat the body",
        ["ProgramTables.AskForTexts/0"] = "sets a property and says whether a field is null, so a rule would repeat the body",
        ["Reader.get_ForeignEnums/0"] = "returns a field, so a rule would repeat the body",
        ["ProgramKinds.get_ForeignEnums/0"] = "returns a field, so a rule would repeat the body",
        ["ProgramKinds.get_Void/0"] = "returns a constant and has no parameter",
        ["ProgramKinds.get_OpenList/0"] = "returns a constant and has no parameter",
        ["ProgramKinds.get_OpenNullable/0"] = "returns a constant and has no parameter",
        ["ProgramStrings.Search/3"] = TakesAListOfStructs, // issue 571
        ["Structs.Holds/1"] = TakesAListOfStructs, // issue 571
        ["ProgramKinds.IsString/1"] = "a rule would repeat the body", // issue 571
        ["ObjectTranslator.Is/2"] = "a rule would repeat the body", // issue 571
        ["IrSlot.Immutable/1"] = "a rule would repeat the body", // issue 571
        ["ProgramKinds.get_OpenImmutable/0"] = "returns a constant and has no parameter", // issue 571
        ["ProgramImmutable.Load/1"] = "a table from one kind to a number, so a rule would repeat the body", // issue 571
        ["ObjectProber.IsImmutable/1"] = SearchesStrings, // issue 571
        ["ReferencedAssemblies.IsLoose/1"] = TakesAnImmutableArray, // issue 571
        ["Shapes.GetGenericTypeParameter/2"] = TakesAnImmutableArray, // issue 571
        ["ProgramKinds.get_Handler/0"] = "returns a constant and has no parameter",
        ["ProgramBuilder.get_Kind/0"] = "returns a constant and has no parameter",
        ["ProgramKinds.GetFunctionPointerType/1"] = "takes a struct of .NET",
        ["ProgramKinds.GetGenericMethodParameter/2"] = "takes a struct of .NET",
        ["ArgumentProvider.GetModifiedType/3"] = "takes a struct with a struct of .NET in it",
        ["Reader.get_Types/0"] = "returns a field, so a rule would repeat the body",
        ["ProgramKinds.get_Types/0"] = "returns a field, so a rule would repeat the body",
        ["ProgramTables.get_Methods/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Externals/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Fields/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Classes/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Statics/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Entries/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Literals/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_Spelled/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTables.get_HasTexts/0"] = "says whether a field is null, so a rule would repeat the body", // issue 497
        ["Reader.get_Tables/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["StaticFields.get_Puts/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["TypeLoading.get_Reached/0"] = "returns a field, so a rule would repeat the body", // issue 497
        ["ProgramTypes.get_Count/0"] = "returns the length of a list in a field, so a rule would repeat the body",
        ["ProgramTypes.Members/1"] = ReadsAList,
        ["ProgramTypes.TokenOf/1"] = ReadsAList,
        ["ProgramPaths.Exact/2"] = "a table from one number to another, so a rule would repeat the body",
        ["ProgramPaths.Plain/1"] = "a table from one number to another, so a rule would repeat the body",
        ["ProjectFinder.Forget/0"] = "sets a field to null, so a rule would repeat the body",
        ["LiveEnd.For/1"] = "copies five values into a new object, so a rule would repeat the body",
        ["ProgramKind.Equals/1"] = OfAStruct,
        ["ProgramKind.get_IsInteger/0"] = OfAStruct,
        ["ProgramKind.get_IsWide/0"] = OfAStruct,
        ["ProgramKind.get_Element/0"] = OfAStruct,
        ["Signed.IsSame/1"] = OfAStruct,
        ["ProofPlan.get_Asked/0"] = "returns the first of two fields that is there, so a rule would repeat the body",
        // issue 517
        ["ReleaseEvaluator.OriginOf/1"] = "a table from two fields to a name, so a rule would repeat the body",
        ["ReleaseEvaluator.LevelOf/1"] = "chooses between two levels by one comparison, so a rule would repeat the body",
        ["Case.get_Evidence/0"] = "returns a field of a field, so a rule would repeat the body",
        ["ContractComparison.Required/1"] = "takes and returns an object of .NET, and a rule can only name classes of its own assembly (SEL1009)",
    };

    public TestContext TestContext { get; set; } = null!;

    private static readonly string[] Assemblies = ["Selvage.Frontend", "Selvage.Evidence", "Selvage.Backend.Lean", "Selvage.Reporting", "Selvage.Cli"];

    private static string Key(string type, string method, int parameters) => $"{type}.{method}/{parameters}";

    private static HashSet<string> Accepted(string assembly)
    {
        // The output directory of the project itself: a run that measures coverage changes the copies next to the tests.
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var path = Path.Combine(output.Parent!.Parent!.FullName, assembly, output.Name, (assembly == "Selvage.Cli" ? "selvage" : assembly) + ".dll");
        var image = File.ReadAllBytes(path);
        var foreign = AssemblyInspector.Inspect(path).Enums.Where(e => e.Value.File is not null)
            .ToDictionary(e => e.Key, e => ProgramKind.Integer(e.Value.Underlying)!.Value, StringComparer.Ordinal);
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var accepted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            var name = md.GetString(method.Name);
            var type = md.GetString(md.GetTypeDefinition(method.GetDeclaringType()).Name);
            // A constructor cannot carry a rule; names with '<' come from the compiler.
            if (method.RelativeVirtualAddress == 0 || name.StartsWith('.') || name.Contains('<') || type.Contains('<'))
            {
                continue;
            }

            var extraction = ProgramExtractor.Extract(image, MetadataTokens.GetToken(handle), [], foreign, texts: Selvage.Frontend.Ir.IrText.Number, beside: Path.GetDirectoryName(path));
            if (extraction is { Unsupported: null, Uncovered: null })
            {
                accepted.Add(Key(type, name, method.GetParameters().Count(p => md.GetParameter(p).SequenceNumber > 0)));
            }
        }

        return accepted;
    }

    private static bool IsVerified(SyntaxList<AttributeListSyntax> attributes) => attributes.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() == "Verify");

    /// <summary>Everything that stands in the source of a project, without what a build has written there.</summary>
    private static IEnumerable<SyntaxNode> Source(string assembly)
        => Directory.EnumerateFiles(Path.Combine(Repo.Root, "src", assembly), "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(Repo.Root, file).Split(Path.DirectorySeparatorChar).Contains("obj"))
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes());

    /// <summary>The methods and the getters with code in the source, each with whether it carries <c>[Verify]</c>.</summary>
    private static ILookup<string, bool> Written(string assembly)
    {
        var types = Source(assembly).OfType<TypeDeclarationSyntax>().ToList();
        var methods = types.SelectMany(t => t.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Body is not null || m.ExpressionBody is not null),
            (t, m) => (Key: Key(t.Identifier.Text, m.Identifier.Text, m.ParameterList.Parameters.Count), Verified: IsVerified(m.AttributeLists)));
        var getters = types.SelectMany(t => t.Members.OfType<PropertyDeclarationSyntax>(), (t, p) => (Type: t, Property: p, Get: p.AccessorList?.Accessors.FirstOrDefault(a => a.Keyword.Text == "get")))
            .Where(g => g.Property.ExpressionBody is not null || g.Get is { Body: not null } or { ExpressionBody: not null })
            .Select(g => (Key: Key(g.Type.Identifier.Text, "get_" + g.Property.Identifier.Text, 0), Verified: g.Get is { } get && IsVerified(get.AttributeLists)));
        return methods.Concat(getters).ToLookup(m => m.Key, m => m.Verified, StringComparer.Ordinal);
    }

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
        CollectionAssert.AreEquivalent(WithoutRule.Keys.ToList(), excused.ToList(), "Every exception is still needed. No longer accepted: " + string.Join(", ", WithoutRule.Keys.Except(excused)));
    }

    /// <summary>A rule that nobody approved could be changed or dropped together with its method, and the build would stay green (<c>SEL4003</c>, <c>SEL4004</c>).</summary>
    // issue 163
    [TestMethod]
    public void EveryRuleIsApproved()
    {
        var problems = new List<string>();
        foreach (var assembly in Assemblies)
        {
            var written = Written(assembly).SelectMany(m => m.Where(verified => verified).Select(_ => m.Key)).ToList();
            var file = Path.Combine(Repo.Root, "src", assembly, "selvage.required.json");
            if (!File.Exists(file))
            {
                problems.Add($"{assembly}: selvage.required.json is missing");
                continue;
            }

            using var required = JsonDocument.Parse(File.ReadAllText(file));
            var approved = required.RootElement.GetProperty("rules").EnumerateArray().Select(r => KeyOf(r.GetProperty("signature").GetString()!)).ToList();
            problems.AddRange(Beyond(written, approved).Select(m => $"{assembly}: {m} is not approved"));
            problems.AddRange(Beyond(approved, written).Select(m => $"{assembly}: {m} is approved, but no such method carries [Verify]"));
        }

        Assert.IsEmpty(problems, "Run selvage approve as docs/adr/ADR-16-self-verification.md says: " + string.Join("; ", problems));
    }

    /// <summary>
    /// How many methods are secured, counted by their <c>[Verify]</c>. The source is read and not the DLL: the attribute is conditional, so the compiler writes it into none.
    /// That a rule is proven shows only the Release build.
    /// </summary>
    [TestMethod]
    public void TheDocumentationNamesHowManyMethodsCarryARule()
    {
        var rules = new Dictionary<string, int>(StringComparer.Ordinal);
        var methods = 0;
        foreach (var assembly in Assemblies)
        {
            var written = Written(assembly).SelectMany(m => m).ToList();
            rules[assembly] = written.Count(verified => verified);
            methods += written.Count;
            TestContext.WriteLine(Share(assembly, rules[assembly], written.Count));
            // Otherwise a rule at a place that is not counted, such as a constructor, would be missing without a word.
            var marked = Source(assembly).OfType<AttributeSyntax>().Count(a => a.Name.ToString().Split('.')[^1] is "Verify" or "VerifyAttribute");
            Assert.AreEqual(marked, rules[assembly], $"{assembly}: every [Verify] stands at a method or a getter that is counted.");
        }

        var all = rules.Values.Sum();
        TestContext.WriteLine(Share("Selvage", all, methods));
        Names("docs/adr/ADR-16-self-verification.md", $"{all} rules: {rules["Selvage.Frontend"]} in the frontend, {rules["Selvage.Evidence"]} in the evidence, {rules["Selvage.Backend.Lean"]} in the backend, "
            + $"{rules["Selvage.Reporting"]} in the reports and {rules["Selvage.Cli"]} in the command-line tool.");
        Names("README.md", $"proves {all} rules about its decisions");
        Names("README.de.md", $"beweist {all} Regeln ueber");

        static void Names(string file, string text)
            => Assert.Contains(text, File.ReadAllText(Path.Combine(Repo.Root, file)), $"{file} has to name the number of today: {text}");
    }

    /// <summary>
    /// The share without the methods that take or return an object of Roslyn or of the metadata reader (issue 547). Every other method counts, also one that Selvage cannot prove today,
    /// such as an async one (issue 546). The share is only printed. What fails is a method that stands in the source or in the DLL alone, because then the count is wrong.
    /// </summary>
    [TestMethod]
    public void TheShareWithoutRoslynCountsEveryMethodOfTheDll()
    {
        int secured = 0, methods = 0, roslyn = 0;
        foreach (var assembly in Assemblies)
        {
            var written = Written(assembly).SelectMany(m => m).ToList();
            var compiled = Compiled(assembly);
            Assert.HasCount(written.Count, compiled, $"{assembly}: the source and the DLL have to name the same methods.");
            secured += written.Count(verified => verified);
            methods += written.Count;
            roslyn += compiled.Count(NamesRoslyn);
        }

        TestContext.WriteLine($"Left out: {roslyn} of {methods} methods with a type of Roslyn or of the metadata reader in the signature");
        TestContext.WriteLine(Share("Without them", secured, methods - roslyn));
    }

    /// <summary>The methods with code in the DLL that somebody has written: no constructor, and nothing that the compiler or a generator of source code adds,
    /// also not the type with empty methods that stands for an <c>extension</c> block.</summary>
    private static List<MethodInfo> Compiled(string assembly)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return [.. Assembly.Load(assembly == "Selvage.Cli" ? "selvage" : assembly).GetTypes().Where(t => !IsGenerated(t) && t.Name[0] != '<').SelectMany(t => t.GetMethods(all))
            .Where(m => m.GetMethodBody() is not null && m.Name[0] != '<' && !IsGenerated(m))];

        static bool IsGenerated(MemberInfo member) => member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || member.IsDefined(typeof(GeneratedCodeAttribute), inherit: false)
            || member.DeclaringType is { } around && member is Type && IsGenerated(around);
    }

    /// <summary>An enum of Roslyn is only a number for a rule and does not count.</summary>
    private static bool NamesRoslyn(MethodInfo method) => method.GetParameters().Select(p => p.ParameterType).Append(method.ReturnType).Any(IsOfRoslyn);

    private static bool IsOfRoslyn(Type type)
        => type.HasElementType ? IsOfRoslyn(type.GetElementType()!)
            : type.GetGenericArguments().Any(IsOfRoslyn) || !type.IsEnum && (type.Assembly == typeof(MetadataReader).Assembly || type.Assembly.GetName().Name!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));

    private static string Share(string what, int secured, int of)
        => string.Create(CultureInfo.InvariantCulture, $"{what}: {100.0 * secured / of:F1} % of the methods carry a rule ({secured} of {of})");

    /// <summary>What the first list has more often than the second; overloads with as many parameters count one by one.</summary>
    private static IEnumerable<string> Beyond(IEnumerable<string> these, IEnumerable<string> those)
    {
        var left = those.ToList();
        return these.Where(m => !left.Remove(m)).ToList();
    }

    /// <summary>The key of a signature such as <c>System.Boolean A.B/C::M(System.Int32,A.D&lt;X,Y&gt;)</c>.</summary>
    private static string KeyOf(string signature)
    {
        var separator = signature.IndexOf("::", StringComparison.Ordinal);
        var open = signature.IndexOf('(', separator);
        var parameters = signature[(open + 1)..^1];
        var depth = 0;
        var count = parameters.Length == 0 ? 0 : 1;
        foreach (var c in parameters)
        {
            depth += c == '<' ? 1 : c == '>' ? -1 : 0;
            count += c == ',' && depth == 0 ? 1 : 0;
        }

        var type = signature[..separator].Split('.', '/', ' ').Last();
        return Key(type, signature[(separator + 2)..open], count);
    }

    /// <summary>
    /// The extraction asked above is the one of this checkout. What only the published version refuses gets a rule as soon as a later one is referenced.
    /// </summary>
    [TestMethod]
    public void WhatOnlyThePublishedVersionRefusesIsExcusedForThatVersionAlone()
    {
        var packages = File.ReadAllText(Path.Combine(Repo.Root, "Directory.Packages.props"));
        var waiting = WithoutRule.Where(m => m.Value is SearchesStrings or ReadsAList or AsksASet or AsksEveryEntry or SearchesAList or QueriesAList or WritesANumber or TakesAnImmutableArray or TakesAListOfStructs).Select(m => m.Key).ToList();

        Assert.IsTrue(waiting.Count == 0 || packages.Contains($"Include=\"Selvage.Build\" Version=\"{Published}\"", StringComparison.Ordinal),
            $"Selvage.Build is no longer {Published}. Give these a rule or another reason: " + string.Join(", ", waiting));
    }

    /// <summary>What MSBuild makes of one of the five projects, with <c>SelvageSelfVerification</c> as given or not given at all.</summary>
    private static async Task<(int Exit, string Output)> MsBuildAsync(string configuration, string? value, params string[] arguments)
    {
        var run = await ProcessRunner.RunAsync("dotnet", ["msbuild", Path.Combine(Repo.Root, "src", "Selvage.Evidence", "Selvage.Evidence.csproj"), "-nologo", "-p:Configuration=" + configuration, .. arguments],
            Repo.Root, TimeSpan.FromMinutes(5), new Dictionary<string, string?> { ["SelvageSelfVerification"] = value });
        return (run.ExitCode, run.StandardOutput + run.StandardError);
    }

    /// <summary>The published version verifies every build (ADR-41). The unit tests run in Debug and without the prover (AGENTS.md, section 7), so a Debug build leaves it out. A Release build must not.</summary>
    // issue 444
    [TestMethod]
    [DataRow("Release", null, true)]
    [DataRow("Release", "true", true)]
    [DataRow("Release", "false", false)]
    [DataRow("Debug", null, false)]
    [DataRow("Debug", "true", true)]
    public async Task OnlyTheSwitchAndADebugBuildLeaveThePublishedPackageOut(string configuration, string? value, bool proves)
    {
        // One project: all five import the same file, as the next test but one says.
        var (exit, output) = await MsBuildAsync(configuration, value, "-getItem:PackageReference", "-getItem:Reference");
        Assert.AreEqual(0, exit, output);
        using var evaluated = JsonDocument.Parse(output);
        var items = evaluated.RootElement.GetProperty("Items");
        var package = items.GetProperty("PackageReference").EnumerateArray().Single(p => p.GetProperty("Identity").GetString() == "Selvage.Build");
        // The package stays referenced, so its digest in packages.lock.json is checked in both cases.
        Assert.AreEqual(proves ? null : "none", package.TryGetProperty("IncludeAssets", out var assets) ? assets.GetString() : null);
        // Without its targets the attributes still have to come from it, or nothing compiles.
        // The targets of the package add the same reference; they are there or not depending on the last restore.
        var contracts = items.GetProperty("Reference").EnumerateArray().Where(r => r.GetProperty("DefiningProjectName").GetString() == "SelfVerification").ToList();
        Assert.HasCount(proves ? 0 : 1, contracts);
        Assert.IsTrue(contracts.All(c => c.GetProperty("HintPath").GetString()!.Replace('\\', '/').EndsWith("/contracts/Selvage.Contracts.dll", StringComparison.Ordinal)));
    }

    /// <summary>A value that is neither would otherwise turn the proof off or leave it on without a word.</summary>
    // issue 444
    [TestMethod]
    [DataRow("no", false)]
    [DataRow("off", false)]
    [DataRow("False", false)]
    [DataRow("1", false)]
    [DataRow("true", true)]
    [DataRow("false", true)]
    public async Task OtherValueOfTheSwitchIsRefusedByName(string value, bool known)
    {
        var (exit, output) = await MsBuildAsync("Release", value, "-t:_SelvageSelfVerificationValue");
        Assert.AreEqual(known, exit == 0, output);
        Assert.AreEqual(!known, output.Contains($"SelvageSelfVerification is '{value}'. It can only be 'true' or 'false'.", StringComparison.Ordinal), output);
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
