using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Selvage.CodeFixes;

namespace Selvage.Frontend.Tests;

/// <summary>What the editor offers for a contract error, on a real document (issue 213). The decisions are in docs/adr/ADR-46-code-fixes.md.</summary>
[TestClass]
public sealed class CodeFixTests
{
    private static readonly CodeFixProvider[] Providers = [new CertainContractFix(), new SingleContractFix()];

    private static string Class(string members) => "using Selvage;\npublic static class C\n{\n" + members + "\n}\n";

    private static Document Open(AdhocWorkspace workspace, string source)
    {
        var compilation = TestSources.Compile(source);
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Default, "P", "P", LanguageNames.CSharp,
            compilationOptions: compilation.Options, metadataReferences: compilation.References));
        return project.AddDocument("Code.cs", source);
    }

    private static async Task<ImmutableArray<Diagnostic>> Find(Document document)
        => ContractBinder.Bind((CSharpCompilation)(await document.Project.GetCompilationAsync())!).Diagnostics.ToImmutableArray();

    private static async Task<List<(CodeAction Action, Diagnostic Diagnostic, CodeFixProvider Provider)>> Offers(Document document)
    {
        var offers = new List<(CodeAction, Diagnostic, CodeFixProvider)>();
        foreach (var diagnostic in await Find(document))
        {
            foreach (var provider in Providers.Where(p => p.FixableDiagnosticIds.Contains(diagnostic.Id)))
            {
                await provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => offers.Add((action, diagnostic, provider)), CancellationToken.None));
            }
        }

        return offers;
    }

    private static async Task<string> TextAfter(CodeAction action, DocumentId id)
        => (await ((ApplyChangesOperation)(await action.GetOperationsAsync(CancellationToken.None)).Single()).ChangedSolution.GetDocument(id)!.GetTextAsync()).ToString();

    private static readonly (string Name, string Code, string Before, string After)[] Rows =
    [
        ("attribute", "SEL1013",
            Class("    /// <summary>Half.</summary>\n    public static int Half(int x) // short\n    {\n        Spec.Ensures((int r) => r <= x || x < 0);\n\n        return x / 2;\n    }"),
            Class("    /// <summary>Half.</summary>\n    [Verify]\n    public static int Half(int x) // short\n    {\n        Spec.Ensures((int r) => r <= x || x < 0);\n\n        return x / 2;\n    }")),
        ("attribute before another", "SEL1013",
            Class("\t[System.Obsolete]\n\tpublic static int Half(int x)\n\t{\n\t\tSpec.Ensures((int r) => r <= x || x < 0);\n\t\treturn x / 2;\n\t}"),
            Class("\t[Verify]\n\t[System.Obsolete]\n\tpublic static int Half(int x)\n\t{\n\t\tSpec.Ensures((int r) => r <= x || x < 0);\n\t\treturn x / 2;\n\t}")),
        ("attribute without the using", "SEL1013",
            "public static class C\n{\n    public static int Same(int x) { Selvage.Spec.Ensures((int r) => r == x); return x; }\n}\n",
            "public static class C\n{\n    [global::Selvage.Verify]\n    public static int Same(int x) { Selvage.Spec.Ensures((int r) => r == x); return x; }\n}\n"),
        ("attribute at an accessor on the line of its property", "SEL1013",
            "using Selvage;\npublic class C\n{\n    public int One { get { Spec.Ensures((int r) => r == 1); return 1; } }\n}\n",
            "using Selvage;\npublic class C\n{\n    public int One { [Verify] get { Spec.Ensures((int r) => r == 1); return 1; } }\n}\n"),
        ("result type", "SEL1006",
            Class("    [Verify]\n    public static int Same(int x)\n    {\n        Spec.Ensures((long /* cents */ r) => r == x); // exact\n        return x;\n    }"),
            Class("    [Verify]\n    public static int Same(int x)\n    {\n        Spec.Ensures((int /* cents */ r) => r == x); // exact\n        return x;\n    }")),
        ("result type of another namespace", "SEL1006",
            "using Selvage;\nusing Other;\nnamespace Other { public enum Day { A } }\npublic class C\n{\n    [Verify]\n    public static Day Same(Day x) { Spec.Ensures((int r) => r == 0 || r != 0); return x; }\n}\n",
            "using Selvage;\nusing Other;\nnamespace Other { public enum Day { A } }\npublic class C\n{\n    [Verify]\n    public static Day Same(Day x) { Spec.Ensures((Day r) => r == 0 || r != 0); return x; }\n}\n"),
        ("name of the result", "SEL1005",
            Class("    [Verify]\n    public static int Same(int x)\n    {\n        Spec.Ensures((int r) => r >= x);\n        Spec.Ensures((int result) => result <= x && result == x); // result\n        return x;\n    }"),
            Class("    [Verify]\n    public static int Same(int x)\n    {\n        Spec.Ensures((int r) => r >= x);\n        Spec.Ensures((int r) => r <= x && r == x); // result\n        return x;\n    }")),
        ("name of the result behind a dot", "SEL1005",
            "using Selvage;\npublic class C\n{\n    public int r;\n    [Verify]\n    public static C Same(C x)\n    {\n        Spec.Ensures((C r) => r == x);\n        Spec.Ensures((C @new) => @new == null || @new.r == x.r);\n        return x;\n    }\n}\n",
            "using Selvage;\npublic class C\n{\n    public int r;\n    [Verify]\n    public static C Same(C x)\n    {\n        Spec.Ensures((C r) => r == x);\n        Spec.Ensures((C r) => r == null || r.r == x.r);\n        return x;\n    }\n}\n"),
        ("private becomes internal", "SEL1009",
            Class("    [Verify]\n    private static int Same(int x) { Spec.Ensures((int r) => r == x); return x; }"),
            Class("    [Verify]\n    internal static int Same(int x) { Spec.Ensures((int r) => r == x); return x; }")),
        ("internal is added", "SEL1009",
            Class("    /// <summary>Same.</summary>\n    [Verify]\n    static int Same(int x) { Spec.Ensures((int r) => r == x); return x; }"),
            Class("    /// <summary>Same.</summary>\n    [Verify]\n    internal static int Same(int x) { Spec.Ensures((int r) => r == x); return x; }")),
        ("clause behind the clauses", "SEL1012",
            Class("    [Verify]\n    public static int Limit(int x)\n    {\n        Spec.Requires(x < 100);\n        const int Zero = 0;\n\n        if (x < Zero) return 0;\n\n        // Never below zero.\n        Spec.Ensures((int r) => r >= 0); // see above\n\n        return x;\n    }"),
            Class("    [Verify]\n    public static int Limit(int x)\n    {\n        Spec.Requires(x < 100);\n        // Never below zero.\n        Spec.Ensures((int r) => r >= 0); // see above\n        const int Zero = 0;\n\n        if (x < Zero) return 0;\n\n        return x;\n    }")),
        ("clause as the first statement", "SEL1012",
            Class("    [Verify]\n    public static int Limit(int x)\n    {\n        if (x < 0) return 0;\n        Spec.Ensures((int r) => r >= 0 && (x < 0 || r == System.Math.Max(x, int.MinValue)));\n        return x;\n    }"),
            Class("    [Verify]\n    public static int Limit(int x)\n    {\n        Spec.Ensures((int r) => r >= 0 && (x < 0 || r == System.Math.Max(x, int.MinValue)));\n        if (x < 0) return 0;\n        return x;\n    }")),
    ];

    public static IEnumerable<object[]> Cases() => from row in Rows from lines in new[] { "\n", "\r\n" } select new object[] { row.Name, lines };

    // issue 213
    [TestMethod]
    [DynamicData(nameof(Cases))]
    public async Task FixCorrectsTheErrorAndLeavesTheRestAsItIs(string name, string lines)
    {
        var (_, code, before, after) = Rows.Single(r => r.Name == name);
        using var workspace = new AdhocWorkspace();
        var document = Open(workspace, before.ReplaceLineEndings(lines));
        var (action, diagnostic, _) = (await Offers(document)).Single();
        Assert.AreEqual(code, diagnostic.Id);

        var text = await TextAfter(action, document.Id);
        Assert.AreEqual(after.ReplaceLineEndings(lines), text);
        var result = ContractBinder.Bind(TestSources.Compile(text));
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.AreEqual(1, result.Rules.Count());
    }

    // issue 213
    [TestMethod]
    [DataRow("SEL1013", "public C(int x) { Spec.Ensures(() => x == x); }", DisplayName = "a constructor cannot carry a rule")]
    [DataRow("SEL1013", "public static int M<T>(int x) { Spec.Ensures((int r) => r == x); return x; }", DisplayName = "nor can a generic method")]
    [DataRow("SEL1013", "public static int M(int x) { if (x > 0) return x; Spec.Ensures((int r) => r == x); return x; }", DisplayName = "the attribute alone does not correct a clause at the wrong place")]
    [DataRow("SEL1009", "[Verify] private static int M<T>(int x) { Spec.Ensures((int r) => r == x); return x; }", DisplayName = "private is not what is in the way of a generic method")]
    [DataRow("SEL1009", "private static class D { [Verify] public static int M(int x) { Spec.Ensures((int r) => r == x); return x; } }", DisplayName = "the class is private")]
    [DataRow("SEL1009", "private static class D { [Verify] private static int M(int x) { Spec.Ensures((int r) => r == x); return x; } }", DisplayName = "the class is private as well")]
    [DataRow("SEL1009", "private enum E { A } [Verify] private static int M(E x) { Spec.Ensures((int r) => r == (int)x); return (int)x; }", DisplayName = "the type of a parameter is private")]
    [DataRow("SEL1012", "[Verify] public static int M(int x) { var y = x; Spec.Ensures((int r) => r == y); return x; }", DisplayName = "a local variable does not exist yet")]
    [DataRow("SEL1012", "[Verify] public static int M(int x) { const int K = 1; if (x > 0) return x; const int L = 1; Spec.Ensures((int r) => r == x || L == K); return x; }", DisplayName = "nor does a local constant")]
    [DataRow("SEL1012", "[Verify] public static int M(int x) { x++; Spec.Ensures((int r) => r == x); return x; }", DisplayName = "the parameter is assigned")]
    [DataRow("SEL1012", "[Verify] public static int M(int x) { Set(ref x); Spec.Ensures((int r) => r == x); return x; } static void Set(ref int x) => x = 1;", DisplayName = "the parameter is assigned by another method")]
    [DataRow("SEL1012", "[Verify] public static int M(ref int x) { if (x > 0) return x; Spec.Requires(x > 0); return x; }", DisplayName = "the parameter is a reference")]
    [DataRow("SEL1012", "int f; [Verify] public int M(int x) { f = x; Spec.Ensures((int r) => r == f); return x; }", DisplayName = "a field")]
    [DataRow("SEL1012", "int f; [Verify] public int M(int x) { f = x; Spec.Ensures((int r) => this != null); return x; }", DisplayName = "the object")]
    [DataRow("SEL1012", "[Verify] public static int M(int[] x) { x[0] = 1; Spec.Ensures((int r) => r == x[0]); return 1; }", DisplayName = "an element")]
    [DataRow("SEL1012", "[Verify] public static int M(string x) { if (x == null) return 0; Spec.Requires(x.Length > 1); return 1; }", DisplayName = "a member")]
    [DataRow("SEL1012", "[Verify] public static int M(int x) { if (x > 0) { Spec.Ensures((int r) => r == x); } return x; }", DisplayName = "the clause belongs to a branch")]
    [DataRow("SEL1012", "[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)] public static int M(int s, int a) { if (s > 1) return s; Spec.Step(s); return s; }", DisplayName = "a clause of a workflow")]
    [DataRow("SEL1012", "[Verify] public static int M(int x) { if (x > 0) return x;\n#if !NO\nSpec.Ensures((int r) => r == x);\n#endif\nreturn x; }", DisplayName = "a directive stands at the clause")]
    [DataRow("SEL1005", "[Verify] public static int M(int x) { return x; }", DisplayName = "no clause can be made up")]
    [DataRow("SEL1005", "[Verify] public static int M(int x) { Spec.Requires(x > 0); return x; }", DisplayName = "nor from a precondition")]
    [DataRow("SEL1005", "const int r = 1; [Verify] public static int M(int x) { Spec.Ensures((int r) => r == x); Spec.Ensures((int q) => q >= r); return x; }", DisplayName = "the name means a constant in the clause")]
    [DataRow("SEL1006", "[Verify] public static int M(int x) { Spec.Ensures((int r) => r == (decimal)new Money()); return x; } public class Money { public static explicit operator decimal(Money m) => 1; }", DisplayName = "a conversion the user defined")]
    [DataRow("SEL1006", "[Verify] public static int M(int x) { Spec.Ensures((int r) => (short)r == x); return x; }", DisplayName = "a conversion in the clause")]
    [DataRow("SEL1006", "[Verify] public static int M(int x) { Spec.Ensures<long>((long r) => r == x); return x; }", DisplayName = "the type is stated twice")]
    [DataRow("SEL1006", "[Verify] public static int M(int x) { Spec.Ensures<long>(r => r == x); return x; }", DisplayName = "the parameter has no type")]
    public async Task NothingIsOfferedWhereTheCorrectionIsNotObvious(string code, string members)
    {
        using var workspace = new AdhocWorkspace();
        var document = Open(workspace, "using Selvage;\npublic partial class C\n{\n" + members + "\n}\n");
        var found = await Find(document);
        CollectionAssert.Contains(found.Select(d => d.Id).ToArray(), code, TestSources.Show(found));
        Assert.IsEmpty((await Offers(document)).Select(o => o.Action.Title).ToArray());
    }

    /// <summary>The complete list. What is on it never makes a rule say less.</summary>
    // issue 213
    [TestMethod]
    public async Task EveryFixIsListedAndOnlyTheCertainOnesHaveAFixForAll()
    {
        var titles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in Rows)
        {
            using var workspace = new AdhocWorkspace();
            var (action, diagnostic, provider) = (await Offers(Open(workspace, row.Before))).Single();
            titles.Add(diagnostic.Id + ": " + action.Title + (provider.GetFixAllProvider() is null ? "" : ", everywhere"));
            Assert.IsNotNull(action.EquivalenceKey);
        }

        CollectionAssert.AreEqual(new[]
        {
            "SEL1005: Name the return value as in the first Spec.Ensures, everywhere",
            "SEL1006: Write the return type of the method, everywhere",
            "SEL1009: Make the method internal",
            "SEL1012: Move the clause to the start of the method",
            "SEL1013: Add [Verify], everywhere",
        }, titles.ToArray());
        CollectionAssert.AreEqual(new[] { "SEL1005", "SEL1006", "SEL1013" }, Providers[0].FixableDiagnosticIds.ToArray());
        CollectionAssert.AreEqual(new[] { "SEL1009", "SEL1012" }, Providers[1].FixableDiagnosticIds.ToArray());
    }

    private sealed class Known(ImmutableArray<Diagnostic> all) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(all);

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(all);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>([]);
    }

    // issue 213
    [TestMethod]
    public async Task FixForAllAddsOneAttributeForEveryMethodWithClauses()
    {
        using var workspace = new AdhocWorkspace();
        var document = Open(workspace, Class("""
                public static int A(int x)
                {
                    Spec.Requires(x > 0);
                    Spec.Ensures((int r) => r == x);
                    return x;
                }

                public static int B(int x)
                {
                    Spec.Ensures((int r) => r == x);
                    return x;
                }

                [Verify]
                public static int C1(int x)
                {
                    Spec.Ensures((long r) => r == x);
                    return x;
                }
            """));
        var context = new FixAllContext(document, Providers[0], FixAllScope.Project, "verify", ["SEL1013"], new Known((await Find(document)).Where(d => d.Id == "SEL1013").ToImmutableArray()), CancellationToken.None);
        var text = await TextAfter((await Providers[0].GetFixAllProvider()!.GetFixAsync(context))!, document.Id);
        Assert.AreEqual(3, text.Split("[Verify]").Length - 1, text);
        Assert.AreEqual("SEL1006", ContractBinder.Bind(TestSources.Compile(text)).Diagnostics.Single().Id, "The error of another kind is not touched.");
    }
}
