extern alias analyzers;


namespace Selvage.Frontend.Tests;

/// <summary>
/// A clause counts only as a statement at the start of a method marked with [Verify] and about its own
/// return type. Everywhere else it is reported at its position; it never changes meaning or disappears.
/// </summary>
[TestClass]
public sealed class ClausePlacementTests
{
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Append(typeof(Spec).Assembly.Location).Distinct()
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

    private static CSharpCompilation Compile(string members)
    {
        var source = "using Selvage;\npublic static class C\n{\n" + members.ReplaceLineEndings("\n") + "\n}\n";
        var compilation = CSharpCompilation.Create("Clauses", [CSharpSyntaxTree.ParseText(source, path: "C.cs")], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList());
        return compilation;
    }

    private static List<(string Id, int Line, string Text)> Places(IEnumerable<Diagnostic> diagnostics)
        => diagnostics.Select(d => (d.Id, d.Location.GetLineSpan().StartLinePosition.Line + 1,
            d.Location.SourceTree!.ToString().Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length))).Order().ToList();

    /// <summary>The diagnostics of the build; the analyzer in the editor must report the same ones.</summary>
    private static List<(string Id, int Line, string Text)> Diagnose(string members)
    {
        var compilation = Compile(members);
        var build = Places(ContractBinder.Bind(compilation).Diagnostics);
        var editor = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new analyzers::Selvage.Analyzers.ContractAnalyzer()))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        CollectionAssert.AreEqual(build, Places(editor), "Editor and build report the same diagnostics.");
        return build;
    }

    [TestMethod]
    [DataRow("if (x > 0L) { Spec.Requires(x > 0L); }", "Spec.Requires(x > 0L)", DisplayName = "in a branch")]
    [DataRow("while (x < 0L) { Spec.Requires(x > 0L); }", "Spec.Requires(x > 0L)", DisplayName = "in a loop")]
    [DataRow("{ Spec.Requires(x > 0L); }", "Spec.Requires(x > 0L)", DisplayName = "in a nested block")]
    [DataRow("void Local() { Spec.Requires(x > 0L); }", "Spec.Requires(x > 0L)", DisplayName = "in a local function")]
    [DataRow("System.Action f = () => Spec.Requires(x > 0L);", "Spec.Requires(x > 0L)", DisplayName = "in a lambda")]
    [DataRow("if (x < 0L) return 0L; Spec.Requires(x > 0L);", "Spec.Requires(x > 0L)", DisplayName = "after an early return")]
    [DataRow("x = 5L; Spec.Requires(x > 0L);", "Spec.Requires(x > 0L)", DisplayName = "after an assignment to the parameter")]
    [DataRow("if (x < 0L) return 0L; Spec.Ensures((long r) => r == x);", "Spec.Ensures((long r) => r == x)", DisplayName = "a late postcondition")]
    public void ClauseOutsideTheContractBlockIsReportedAtItsPosition(string statement, string clause)
    {
        var diagnostics = Diagnose("[Verify] public static long M(long x)\n{\nSpec.Ensures((long r) => r >= 0L);\n" + statement + "\nreturn 0L; }");

        CollectionAssert.AreEqual(new[] { ("SEL1012", 7, clause) }, diagnostics);
    }

    [TestMethod]
    public void ClausesAtTheStartOfTheBodyAreBoundAlsoAroundConstants()
    {
        var compilation = Compile("""
            [Verify] public static long M(long x)
            {
                const long low = 1L;
                Spec.Requires(x >= low);
                const long high = 9L;
                Spec.Requires(x <= high);
                Spec.Ensures((long r) => r == x);
                if (x < 0L) { return 0L; }
                return x;
            }
            """);
        var result = ContractBinder.Bind(compilation);

        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
        Assert.HasCount(1, result.Rules);
    }

    [TestMethod]
    [DataRow("long", "int", "0")]
    [DataRow("int", "long", "0L")]
    [DataRow("bool", "int", "0")]
    public void PostconditionAboutAnotherTypeThanTheReturnTypeIsReported(string returns, string written, string zero)
    {
        var diagnostics = Diagnose($"[Verify] public static {returns} M(long x)\n{{\nSpec.Ensures(({written} r) => r == {zero});\nreturn default; }}");

        CollectionAssert.AreEqual(new[] { ("SEL1006", 6, written + " r") }, diagnostics);
    }

    [TestMethod]
    [DataRow("long", "0L")]
    [DataRow("int", "0")]
    public void PostconditionAboutTheReturnTypeIsBound(string type, string zero)
        => Assert.IsEmpty(Diagnose($"[Verify] public static {type} M(long x) {{ Spec.Ensures(({type} r) => r == {zero}); return default; }}"));

    [TestMethod]
    public void ClauseWithoutVerifyIsReportedInEveryKindOfMember()
    {
        var diagnostics = Diagnose("""
            public static long Forgotten(long x) { Spec.Ensures((long r) => r == 1L); return 0L; }
            public static long Property { get { Spec.Requires(true); return 0L; } }
            public static readonly System.Action Field = () => Spec.Requires(false);
            """);

        CollectionAssert.AreEqual(new[]
        {
            ("SEL1013", 4, "Spec.Ensures((long r) => r == 1L)"),
            ("SEL1013", 5, "Spec.Requires(true)"),
            ("SEL1013", 6, "Spec.Requires(false)"),
        }, diagnostics);
    }

    [TestMethod]
    public void AccessorsWithVerifyCarryARuleAndTheOneBesideItDoesNot()
    {
        const string Members = """
            public sealed class Box
            {
                private int _size;
                public int Size
                {
                    [Verify] get { Spec.Ensures((int r) => r == _size); return _size; }
                    [Verify] set { Spec.Requires(value >= 0); Spec.Ensures(() => _size == value); _size = value; }
                }
                public int this[int i] { [Verify] get { Spec.Ensures((int r) => r == i); return i; } }
            }
            """;
        Assert.IsEmpty(Diagnose(Members));
        CollectionAssert.AreEquivalent(new[] { "get_Size", "set_Size", "get_Item" },
            ContractBinder.Bind(Compile(Members)).Rules.Select(r => r.TargetSymbol.Name).ToArray());

        CollectionAssert.AreEqual(new[] { ("SEL1013", 10, "Spec.Ensures(() => _size == value)") },
            Diagnose(Members.Replace("[Verify] set { Spec.Requires(value >= 0);", "set {", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow("public sealed class N { [Verify] public static bool operator !(N n) => false; }", "!", DisplayName = "operator")]
    [DataRow("public sealed class N { [Verify] public static explicit operator int(N n) => 0; }", "operator", DisplayName = "conversion")]
    [DataRow("public sealed class N { [Verify] ~N() { } }", "N", DisplayName = "finalizer")]
    [DataRow("public static event System.Action E { [Verify] add { } remove { } }", "add", DisplayName = "event")]
    [DataRow("public static int M(int x) { [Verify] static int Local(int a) => a; return Local(x); }", "Local", DisplayName = "local function")]
    [DataRow("public static readonly System.Func<int, int> F = [Verify] (int a) => a;", "=>", DisplayName = "lambda")]
    public void VerifyWhereNoRuleIsPossibleIsReportedAndNotIgnored(string member, string place)
        => CollectionAssert.AreEqual(new[] { ("SEL1009", 4, place) }, Diagnose(member));

    /// <summary>The compiler takes all of these, some with the warning CS0657 that it ignores the attribute.</summary>
    [TestMethod]
    [DataRow("[method: Verify] public sealed class P(int a) { public int A => a; }", "P", DisplayName = "primary constructor of a class")]
    [DataRow("[method: Verify] public struct P(int a) { public int A => a; }", "P", DisplayName = "primary constructor of a struct")]
    [DataRow("[method: Verify] public sealed record P(int A);", "P", DisplayName = "primary constructor of a record")]
    [DataRow("[method: Verify] public record struct P(int A);", "P", DisplayName = "primary constructor of a record struct")]
    [DataRow("[method: Verify] public static event System.Action? E; public static void Raise() => E?.Invoke();", "Verify", DisplayName = "event without accessors")]
    [DataRow("[method: Verify] public static int Size => 1;", "Verify", DisplayName = "property")]
    [DataRow("[method: Verify] public delegate int F(int a);", "Verify", DisplayName = "delegate")]
    [DataRow("[method: Verify] public sealed class P { }", "Verify", DisplayName = "class without a primary constructor")]
    [DataRow("[property: Verify] public static int M(int a) => a;", "Verify", DisplayName = "method, but another target")]
    public void VerifyWhereNothingReadsItIsReported(string member, string place) // issue 470
        => CollectionAssert.AreEqual(new[] { ("SEL1009", 4, place) }, Diagnose(member));

    [TestMethod]
    public void AnAttributeOfAnotherAssemblyWithTheSameNameIsNotReported() // issue 470
        => Assert.IsEmpty(Diagnose("""
            public sealed class VerifyAttribute : System.Attribute { }
            [C.Verify] public sealed class P(int a) { public int A => a; }
            """));

    [TestMethod]
    public void TheMessageSaysWhyAPrimaryConstructorHasNoRule() // issue 470
        => StringAssert.EndsWith(ContractBinder.Bind(Compile("[method: Verify] public sealed class P(int a) { public int A => a; }")).Diagnostics.Single().GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            "a primary constructor has no body in which a clause could stand");

    [TestMethod]
    public void MethodsOfAnotherSpecClassAreNotClauses()
        => Assert.IsEmpty(Diagnose("""
            public static class Other { public static class Spec { public static void Requires(bool c) { } public static void Ensures(long c) { } } }
            public static long Free(long x) { if (x > 0L) { Other.Spec.Requires(x > 0L); } Other.Spec.Ensures(x); return x; }
            [Verify] public static long M(long x) { Spec.Ensures((long r) => r == x); Other.Spec.Requires(x > 0L); return x; }
            """));
}
