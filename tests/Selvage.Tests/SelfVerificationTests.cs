using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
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
    private const string OfAStruct = "an instance member of a struct cannot carry a rule";
    private const string GetterOfAStruct = "a static getter; version 1.1.0, which checks this build, still refuses it (issue 111)";
    private const string StaticOfAStruct = "static in a struct and possible now; follows together with the static getters of ProgramKind (issue 111)";
    private const string MakesAnArray = "makes an array (ADR-29), which the published verifier does not prove yet";

    private const string MakesAnOwnException = "makes an exception of the assembly, which the published verifier refuses (issue 234)";
    private const string IntegerMath = "uses Math.Max, which the published 1.1.0 does not describe (ADR-44)";
    private const string JoinsStrings = "joins strings; version 1.1.0, which checks this build, does not describe that (ADR-31)";
    private const string ReadsAList = "reads a list in a field or behind an interface; version 1.1.0, which checks this build, does not describe that (ADR-61, issue 117)";
    private const string AsksASet = "asks a set or a dictionary for a key; version 1.1.0, which checks this build, does not describe that (ADR-62, issue 117)";
    private const string AsksEveryEntry = "asks a condition for every entry of a list; version 1.1.0, which checks this build, does not describe that (ADR-63, issue 118)";
    private const string WritesANumber = "makes a text of a number or an enum; version 1.1.0, which checks this build, does not describe that (ADR-64, issue 115)";
    private const string SearchesStrings = "uses StartsWith or EndsWith; version 1.1.0, which checks this build, does not describe them (ADR-60, issue 116)";

    /// <summary>Methods and accessors whose IL is accepted but that have no rule: none can describe or prove them, or it would say nothing.</summary>
    private static readonly Dictionary<string, string> WithoutRule = new(StringComparer.Ordinal)
    {
        ["IrCall.Entered/1"] = "takes a list of any objects",
        ["IrCall.Returned/3"] = "takes lists of any objects",
        ["SourceTrace.Outside/1"] = MakesAnOwnException,
        ["PipelineOptions.Format/1"] = MakesAnOwnException,
        ["AttributeContracts.IsClauseName/1"] = "has too many paths for the published package that verifies this project; the next one joins them (ADR-38)",
        ["Reader.IsActionOrFunc/1"] = SearchesStrings,
        ["Reader.IsOutside/1"] = SearchesStrings,
        ["ObjectProber.IsOptional/1"] = SearchesStrings,
        ["ObjectProber.IsText/1"] = SearchesStrings,
        ["ProofPolicy.IsReviewedLibrary/1"] = SearchesStrings,
        ["ProofPolicy.IsProofSource/1"] = SearchesStrings,
        ["LeanEmitter.Asks/1"] = ReadsAList,
        ["ObjectTranslator.Throws/1"] = ReadsAList,
        ["CatalogLoadResult.get_Ok/0"] = ReadsAList,
        ["Arguments.Positional/1"] = ReadsAList,
        ["ProgramAddresses.IsCall/2"] = AsksASet,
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
        ["LoopPlaces.Text/1"] = WritesANumber,
        ["ObjectProber.Index/1"] = WritesANumber,
        ["ObjectProber.Reference/1"] = WritesANumber,
        ["ObjectProber.NewArray/1"] = WritesANumber,
        ["NameProvider.GetGenericMethodParameter/2"] = WritesANumber,
        ["NameProvider.GetGenericTypeParameter/2"] = WritesANumber,
        ["ProgramTypes.IsClass/1"] = AsksASet,
        ["ProofIndex.Names/1"] = AsksASet,
        ["ThreadReads.IsFree/2"] = AsksEveryEntry,
        ["IrObservation.Asked/3"] = MakesAnArray,
        ["IrArray.IsStep/1"] = "a rule would repeat the body",
        ["RunContext.get_Runner/0"] = "a rule would repeat the body",
        ["SharedProbes.get_Started/0"] = "a rule would repeat the body",
        ["Child.get_Process/0"] = "a rule would repeat the body",
        ["IrExpr.Unary/4"] = MakesAnArray,
        ["IrExpr.Binary/5"] = MakesAnArray,
        ["IrExpr.Cond/4"] = MakesAnArray,
        ["IrExpr.Widen/1"] = MakesAnArray,
        ["IrExpr.WidenUn/1"] = MakesAnArray,
        ["IrExpr.WidenBig/1"] = MakesAnArray,
        ["IrExpr.WidenDec/1"] = MakesAnArray,
        ["IrObservation.Value/2"] = MakesAnArray,
        ["IrObservation.IsNull/1"] = MakesAnArray,
        ["IrObservation.Same/2"] = MakesAnArray,
        ["IrObservation.Items/5"] = MakesAnArray,
        ["SourcePath.Restrict/2"] = MakesAnArray,
        ["SourcePath.Not/1"] = MakesAnArray,
        ["SourcePath.And/2"] = MakesAnArray,
        ["SourcePath.Or/2"] = MakesAnArray,
        ["ObjectTranslator.Not/1"] = MakesAnArray,
        ["ObjectTranslator.Either/3"] = MakesAnArray,
        ["MethodBriefing.Summary/1"] = "chooses a sentence, so a rule would repeat the body",
        ["MethodBriefing.Next/1"] = "chooses a sentence, so a rule would repeat the body",
        ["ResultAnswer.NextFor/1"] = "chooses a sentence, so a rule would repeat the body",
        ["StatusAnswer.NextOf/2"] = "chooses a sentence, so a rule would repeat the body",
        ["IrField.Equals/1"] = "compares strings; the proof becomes too large for the prover",
        ["IrTarget.get_Returns/0"] = "throws where there is no value; the proof stays open",
        ["IrValue.Of/1"] = OfAStruct,
        ["IrValue.Of/2"] = OfAStruct,
        ["IrValue.Equals/1"] = OfAStruct,
        ["IrValue.get_IsTrue/0"] = OfAStruct,
        ["IrValue.get_Overflow/0"] = OfAStruct,
        ["JobSlots.Enter/1"] = "makes an object and counts",
        ["LeanEmitter.Read/1"] = "returns a literal or what a method with a rule returns, so a rule would repeat the body",
        ["ProgramBigInteger.Comparison/1"] = "a table from one name to another, so a rule would repeat the body",
        ["ObjectTranslator.get_Observations/0"] = "returns a field, so a rule would repeat the body",
        ["ObjectTranslator.get_ReadsOld/0"] = "returns a field, so a rule would repeat the body",
        ["Reader.get_ForeignEnums/0"] = "returns a field, so a rule would repeat the body",
        ["KindProvider.get_ForeignEnums/0"] = "returns a field, so a rule would repeat the body",
        ["KindProvider.get_Void/0"] = "returns a constant and has no parameter",
        ["KindProvider.get_OpenList/0"] = "returns a constant and has no parameter",
        ["KindProvider.get_OpenNullable/0"] = "returns a constant and has no parameter",
        ["KindProvider.get_Handler/0"] = "returns a constant and has no parameter",
        ["ProgramBuilder.get_Kind/0"] = "returns a constant and has no parameter",
        ["KindProvider.GetFunctionPointerType/1"] = "takes a struct of .NET",
        ["KindProvider.GetGenericMethodParameter/2"] = "takes a struct of .NET",
        ["ArgumentProvider.GetModifiedType/3"] = "takes a struct with a struct of .NET in it",
        ["Reader.get_Types/0"] = "returns a field, so a rule would repeat the body",
        ["KindProvider.get_Types/0"] = "returns a field, so a rule would repeat the body",
        ["ProgramTypes.get_Count/0"] = "returns the length of a list in a field, so a rule would repeat the body",
        ["ProgramTypes.Members/1"] = MakesAnArray,
        ["ProgramTypes.TokenOf/1"] = IntegerMath,
        ["ProgramPaths.Exact/2"] = "a table from one number to another, so a rule would repeat the body",
        ["ProgramPaths.Plain/1"] = "a table from one number to another, so a rule would repeat the body",
        ["ProjectFinder.Forget/0"] = "sets a field to null, so a rule would repeat the body",
        ["LiveScheduler.Ended/2"] = "copies four values into a new object, so a rule would repeat the body",
        ["ProgramKind.Of/1"] = StaticOfAStruct,
        ["ProgramKind.ArrayOf/1"] = StaticOfAStruct,
        ["ProgramKind.ListOf/1"] = StaticOfAStruct,
        ["ProgramKind.get_Bool/0"] = GetterOfAStruct,
        ["ProgramKind.get_Int32/0"] = GetterOfAStruct,
        ["ProgramKind.get_Int64/0"] = GetterOfAStruct,
        ["ProgramKind.Equals/1"] = OfAStruct,
        ["ProgramKind.get_IsInteger/0"] = OfAStruct,
        ["ProgramKind.get_IsWide/0"] = OfAStruct,
        ["ProgramKind.get_Other/0"] = GetterOfAStruct,
        ["ProgramKind.get_Object/0"] = GetterOfAStruct,
        ["ProgramKind.get_Element/0"] = OfAStruct,
        ["Signed.IsSame/1"] = OfAStruct,
        ["IrSlot.Array/1"] = JoinsStrings,
        ["IrField.ToString/0"] = JoinsStrings,
        ["LeanEmitter.HullTheorem/1"] = JoinsStrings,
        ["LeanEmitter.CarriedTheorem/1"] = JoinsStrings,
        ["LeanEmitter.PortableText/3"] = JoinsStrings,
        ["ProofPlan.get_Asked/0"] = "returns the first of two fields that is there, so a rule would repeat the body",
        ["KindProvider.Qualified/2"] = JoinsStrings,
        ["Hints.Space/1"] = JoinsStrings,
        ["LoopQuestions.Space/1"] = JoinsStrings,
        ["ToolchainLockFile.get_Message/0"] = JoinsStrings,
        ["NameProvider.GetSZArrayType/1"] = JoinsStrings,
        ["NameProvider.GetByReferenceType/1"] = JoinsStrings,
        ["NameProvider.GetPointerType/1"] = JoinsStrings,
        ["TypeTexts.GetSZArrayType/1"] = JoinsStrings,
        ["TypeTexts.GetByReferenceType/1"] = JoinsStrings,
        ["TypeTexts.GetPointerType/1"] = JoinsStrings,
        ["TypeTexts.GetPinnedType/1"] = JoinsStrings,
        ["LeanRunner.Asking/2"] = JoinsStrings,
        ["ProofWorkspace.OwnLibrary/2"] = JoinsStrings,
        ["ProofWorkspace.Lakefile/3"] = JoinsStrings,
        ["SignatureTexts.GetSZArrayType/1"] = JoinsStrings,
        ["SignatureTexts.GetByReferenceType/1"] = JoinsStrings,
        ["SignatureTexts.GetPointerType/1"] = JoinsStrings,
        ["SignatureTexts.GetPinnedType/1"] = JoinsStrings,
        ["SignatureTexts.GetModifiedType/3"] = JoinsStrings,
        ["ContractComparison.Required/1"] = "takes and returns an object of .NET, and a rule can only name classes of its own assembly (SEL1009)",
    };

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

    /// <summary>The methods and the getters with code in the source, each with whether it carries <c>[Verify]</c>.</summary>
    private static ILookup<string, bool> Written(string assembly)
    {
        var types = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src", assembly), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()).ToList();
        var methods = types.SelectMany(t => t.Members.OfType<MethodDeclarationSyntax>(),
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
        var waiting = WithoutRule.Where(m => m.Value is IntegerMath or JoinsStrings or SearchesStrings or ReadsAList or AsksASet or AsksEveryEntry or WritesANumber or MakesAnArray or GetterOfAStruct or StaticOfAStruct or MakesAnOwnException).Select(m => m.Key).ToList();

        Assert.IsTrue(waiting.Count == 0 || packages.Contains("Include=\"Selvage.Build\" Version=\"1.1.0\"", StringComparison.Ordinal),
            "Selvage.Build is no longer 1.1.0. Give these a rule or another reason: " + string.Join(", ", waiting));
    }

    /// <summary>What MSBuild makes of one of the five projects, with <c>SelvageSelfVerification</c> as given or not given at all.</summary>
    private static async Task<(int Exit, string Output)> MsBuildAsync(string? value, params string[] arguments)
    {
        var run = await ProcessRunner.RunAsync("dotnet", ["msbuild", Path.Combine(Repo.Root, "src", "Selvage.Evidence", "Selvage.Evidence.csproj"), "-nologo", "-p:Configuration=Release", .. arguments],
            Repo.Root, TimeSpan.FromMinutes(5), new Dictionary<string, string?> { ["SelvageSelfVerification"] = value });
        return (run.ExitCode, run.StandardOutput + run.StandardError);
    }

    // issue 444
    [TestMethod]
    [DataRow(null, true)]
    [DataRow("true", true)]
    [DataRow("false", false)]
    public async Task OnlyTheSwitchLeavesThePublishedPackageOutOfTheBuild(string? value, bool proves)
    {
        // One project: all five import the same file, as the next test but one says.
        var (exit, output) = await MsBuildAsync(value, "-getItem:PackageReference", "-getItem:Reference");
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
        var (exit, output) = await MsBuildAsync(value, "-t:_SelvageSelfVerificationValue");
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
