using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Selvage.Cli.Answers;
using Selvage.Frontend.Binding;

namespace Selvage.Tests;

/// <summary>What <c>selvage method</c> says to somebody who writes the first rule (issue 410).</summary>
[TestClass]
public sealed class MethodBriefingTests
{
    // issue 548: one parameter more than a rule can have
    private const string Seventeen = "int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12, int a13, int a14, int a15, int a16, int a17";

    private const string Values = "public static class T { public static int M(int a, bool b) { if (b) { return a; } return 0; } }";
    private const string Arrow = "public static class T { public static int M(int a) => a < 0 ? 0 : a; }";
    private const string Object = "public sealed class T { private long _balance; public int Count { get; private set; } public bool M(long amount) { if (amount > _balance) { return false; } _balance -= amount; Count++; return true; } }";
    private const string Void = "public sealed class T { private int _n; public void M(int a) { _n = a + 1; } }";
    private const string Setter = "public sealed class T { private int _n; public int M { set { _n = value + 1; } } }";
    private const string Each = "public static class T { public static long M(int[] a, System.Collections.Generic.List<int> b, System.Collections.Generic.IReadOnlyList<int> c) { long s = 0; foreach (var x in a) { s += x; } foreach (var x in b) { s += x; } foreach (var x in c) { s += x; } return s; } }"; // issue 572
    private const string Loop = "public static class T { public static long M(int n) { long s = 0; for (var i = 0; i < n; i++) { s += i; } while (s > 100) { s--; } return s; } }";
    private const string Workflow = "public static class T { [Transition(InitialState = 0, StateCount = 2, ActionCount = 1)] public static int M(int state, int action) { return state == 0 ? 1 : state; } }";
    private const string Throwing = "public static class T { public static int M(int a) { if (a < 0) { throw new ArgumentOutOfRangeException(nameof(a)); } return a; } }";

    private static MethodAnswer Ask(string source, string name = "M")
    {
        var compilation = ProjectForecastTests.Project("using System; using Selvage;\n" + source);
        var (methods, problem) = ProjectForecast.Of(compilation, null, "/work/Shop");
        Assert.IsNull(problem);
        return MethodBriefing.Of(compilation, methods.First(m => Regex.IsMatch(m.Method, @"\." + name + @"(\(|\.[sg]et|$)")), "/work/Shop");
    }

    /// <summary>The source with the frame put where it belongs.</summary>
    private static string Framed(string source, MethodAnswer answer, bool filled)
    {
        source = "using System; using Selvage;\n" + source;
        string Fill(string line) => filled ? Regex.Replace(Regex.Replace(line, "<<condition: [^>]*>>", "true"), "<<number: [^>]*>>", "1") : line;
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var frame = answer.Frame!;
        var changes = new SortedDictionary<int, string>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
        foreach (var loop in root.DescendantNodes().OfType<StatementSyntax>().Where(s => s is ForStatementSyntax or WhileStatementSyntax))
        {
            var line = loop.GetLocation().GetLineSpan().StartLinePosition;
            var lines = frame.Loops.Single(l => (l.Place.Line, l.Place.Column) == (line.Line + 1, line.Character + 1)).Lines;
            changes[loop.DescendantNodes().OfType<BlockSyntax>().First().OpenBraceToken.Span.End] = string.Concat(lines.Select(Fill));
        }

        SyntaxNode method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "M")
            ?? (SyntaxNode)root.DescendantNodes().OfType<AccessorDeclarationSyntax>().Single(a => a.Keyword.Text == "set");
        changes[method.ChildNodes().OfType<BlockSyntax>().Single().OpenBraceToken.Span.End] = string.Concat(frame.Lines.Select(Fill));
        changes[method.SpanStart] = frame.Attribute + " ";
        foreach (var (at, text) in changes)
        {
            source = source.Insert(at, text);
        }

        return source;
    }

    [TestMethod]
    [DataRow(Values)]
    [DataRow(Object)]
    [DataRow(Void)]
    [DataRow(Setter)]
    [DataRow(Loop)]
    [DataRow(Each)]
    [DataRow(Workflow)]
    [DataRow(Throwing)]
    public void AFilledFrameBindsAndOneWithHolesDoesNotCompile(string source)
    {
        var answer = Ask(source);
        Assert.IsNotNull(answer.Frame);

        var filled = ProjectForecastTests.Project(Framed(source, answer, filled: true));
        Assert.IsEmpty(filled.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), string.Join("\n", filled.GetDiagnostics()));
        var bound = ContractBinder.Bind(filled, default, floatingPoint: true);
        Assert.IsEmpty(bound.Diagnostics.Where(d => d.Id.StartsWith("SEL10", StringComparison.Ordinal)), string.Join("\n", bound.Diagnostics));
        Assert.AreEqual(1, bound.Rules.Length);

        Assert.Contains(d => d.Severity == DiagnosticSeverity.Error, ProjectForecastTests.Project(Framed(source, answer, filled: false)).GetDiagnostics());
    }

    /// <summary>Between the names of the calls and the holes there is nothing that says something.</summary>
    [TestMethod]
    [DataRow(Values)]
    [DataRow(Arrow)]
    [DataRow(Object)]
    [DataRow(Void)]
    [DataRow(Loop)]
    [DataRow(Each)]
    [DataRow(Workflow)]
    [DataRow(Throwing)]
    public void AFrameHasNoConditionAndTheAnswerNoStatus(string source)
    {
        var answer = Ask(source);
        foreach (var line in answer.Frame!.Lines.Concat(answer.Frame.Loops.SelectMany(l => l.Lines)))
        {
            StringAssert.Matches(line, new Regex(@"^Spec\.(Requires|Step|Throws<[\w.]+>)\(<<[^<>]+>>\);$|^Spec\.(Ensures|Invariant|Decreases)\(\(([\w.?\[\]]+ result|int passed)?\) => <<[^<>]+>>\);$"));
        }

        var json = EvidenceJson.Write(answer);
        Assert.IsFalse(json.Contains("\"status\"", StringComparison.OrdinalIgnoreCase) || json.Contains("proven", StringComparison.OrdinalIgnoreCase), json);
        Assert.IsNotEmpty(answer.AskUser);
        Assert.IsNotEmpty(answer.Assumed);
        Assert.AreEqual(NextKind.AskUser, answer.Next!.Kind);
    }

    [TestMethod]
    public void AnArrowBodyIsToBecomeABlock()
    {
        StringAssert.Contains(Ask(Arrow).Frame!.Note, "block");
        Assert.IsNull(Ask(Values).Frame!.Note);
    }

    [TestMethod]
    [DataRow("public static class T { public static int M(System.Guid a) => 1; }", CandidateVerdict.Outside)]
    [DataRow("public static class T { [Verify] public static int M(int a) { Spec.Ensures((int r) => r == a); return a; } }", CandidateVerdict.HasRule)]
    [DataRow("public static class T { private static int n; public static int M => n; }", CandidateVerdict.NotUseful)]
    public void WhereNoRuleIsToBeWrittenThereIsNoFrame(string source, CandidateVerdict verdict)
    {
        var answer = Ask(source);
        Assert.AreEqual(verdict, answer.Verdict);
        Assert.IsNull(answer.Frame);
        Assert.IsNull(answer.Strategy);
        Assert.AreEqual(verdict == CandidateVerdict.Outside, answer.Reason is not null && answer.ReasonPlace is not null);
        Assert.AreNotEqual(NextKind.WriteRule, answer.Next?.Kind);
    }

    [TestMethod]
    public void ASmallChangeIsNamedBesideTheFrame()
    {
        var answer = Ask("public static class T { public static int M(" + Seventeen + ") { return a1; } }");
        Assert.AreEqual(CandidateVerdict.SmallChange, answer.Verdict);
        Assert.IsNotNull(answer.Change);
        Assert.IsNotNull(answer.Frame);
        Assert.AreEqual(NextKind.CorrectCode, answer.Next!.Kind);
    }

    /// <summary>What is named may really stand in a clause, and its neighbours may not.</summary>
    [TestMethod]
    public void EachNameCanStandInAClause()
    {
        const string Types = "public sealed class Item { public int Price; private int hidden; public string? Name { get; } public decimal Weight; public int Twice => Price * 2; public static int Shared; public int[]? Codes; public DateTime At; } public enum E { A } ";
        var source = Types + "public sealed class T { private long _sum; private readonly object _gate = new(); private Item? _last; public E Kind { get; set; } public int? Limit; public int M(Item item, int? n, string s, int[] xs, E e) { _sum += n ?? 1; return 1; } }";
        var names = Ask(source).MayName;
        CollectionAssert.IsSubsetOf(new[] { "item", "item.Price", "item.Name", "item.Weight", "item.Codes", "n", "s", "xs", "e", "_sum", "_gate", "_last", "Kind", "Limit", "result" }, names.Select(n => n.Text).ToArray());
        foreach (var absent in new[] { "item.hidden", "item.Twice", "item.Shared", "item.At" })
        {
            Assert.DoesNotContain(n => n.Text == absent, names);
        }

        foreach (var name in names.Where(n => n.Text != "result"))
        {
            var isObject = name.Type.TrimEnd('?') is "Item" or "object" or "string" or "int[]";
            var clause = isObject ? $"{name.Text} == null || {name.Text} != null" : $"{name.Text} == {name.Text}";
            var guard = name.Text.Contains('.', StringComparison.Ordinal) ? "item == null || " : "";
            var ruled = ProjectForecastTests.Project("using System; using Selvage;\n" + source.Replace("public int M(", "[Verify] public int M(", StringComparison.Ordinal)
                .Replace("{ _sum += n", $"{{ Spec.Ensures((int result) => {guard}({clause})); _sum += n", StringComparison.Ordinal));
            var bound = ContractBinder.Bind(ruled, default, floatingPoint: true);
            Assert.IsTrue(bound.Rules.Length == 1 && bound.Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error), name + "\n" + string.Join("\n", bound.Diagnostics));
        }

        Assert.IsTrue(names.Single(n => n.Text == "_sum").ChangesInTheCall);
        Assert.IsFalse(names.Single(n => n.Text == "n").ChangesInTheCall);
    }

    [TestMethod]
    [DataRow("public static class T { public static bool M(bool a, bool b) { return a && b; } }", "cases")]
    [DataRow("public static class T { public static int M(byte a) { return a; } }", "cases")]
    [DataRow("public static class T { public static int M(byte a, bool b) { return a; } }", "paths")]
    [DataRow(Values, "paths")]
    [DataRow(Workflow, "cases")]
    [DataRow(Loop, "loop")]
    [DataRow(Each, "loop")]
    public void TheLikelyStrategyFollowsFromTheSignatureAndTheBody(string source, string expected)
    {
        var strategy = Ask(source).Strategy!;
        Assert.AreEqual(expected, strategy.Name);
        Assert.AreNotEqual("", strategy.Why);
    }

    /// <summary>A question stands there only where the method gives cause for it.</summary>
    [TestMethod]
    [DataRow("overflow", "public static int M(int a) { return a + 1; }", "public static int M(int a) { return checked(a + 1); }")]
    [DataRow("be null", "public static int M(string a) { return a == null ? 0 : 1; }", "public static int M(int a) { return a; }")]
    [DataRow("NaN", "public static bool M(double a) { return a > 0; }", "public static bool M(long a) { return a > 0; }")]
    [DataRow("limits", "public static bool M(long a, long b) { return a > 50; }", "public static bool M(long a, long b) { return a > b; }")]
    [DataRow("ArgumentException", "public static int M(int a) { if (a < 0) throw new ArgumentException(\"a\"); return a; }", "public static int M(int a) { return a; }")]
    [DataRow("workflow", "public static int M(int state, int action) { return state; }", "public static int M(int state, long action) { return state; }")]
    public void AQuestionIsAskedOnlyWithCause(string part, string member, string neighbour)
    {
        Assert.Contains(q => q.Contains(part, StringComparison.Ordinal), Ask($"public static class T {{ {member} }}").AskUser);
        Assert.DoesNotContain(q => q.Contains(part, StringComparison.Ordinal), Ask($"public static class T {{ {neighbour} }}").AskUser);
    }

    [TestMethod]
    public void EachFieldThatIsWrittenIsAsked()
    {
        var questions = Ask(Object).AskUser;
        Assert.Contains(q => q.Contains("_balance", StringComparison.Ordinal), questions);
        Assert.Contains(q => q.Contains("Count", StringComparison.Ordinal), questions);
    }

    [TestMethod]
    [DataRow("method expects the name of a method.", "--project", "none.csproj")]
    [DataRow("--format expects text or json: 'xml'.", "M", "--project", "none.csproj", "--format", "xml")]
    [DataRow("Unknown option: --bogus", "M", "--project", "none.csproj", "--bogus", "1")]
    public void AnUnusableArgumentIsRefused(string expected, params string[] arguments)
    {
        var run = ProcessState.Run(["method", .. arguments]);
        Assert.AreEqual((ExitCodes.TechnicalError, "", $"Error: {Codes.InvalidArguments}: {expected}\n"), (run.Exit, run.Out, run.Error.ReplaceLineEndings("\n")));
    }

    [TestMethod]
    public void AMissingProjectIsAProblem()
    {
        var run = ProcessState.Run("method", "M", "--project", "none.csproj", "--format", "json");
        Assert.AreEqual((ExitCodes.TechnicalError, ""), (run.Exit, run.Error));
        StringAssert.Contains(run.Out, "\"tool\": \"selvage_method\"");
        StringAssert.Contains(run.Out, Codes.CatalogInvalid);
    }

    [TestMethod]
    [DataRow(Values, "Spec.Ensures((int result) =>")]
    [DataRow(Arrow, "Rewrite the body")]
    [DataRow(Loop, "Spec.Invariant(() =>")]
    [DataRow(Each, "Spec.Invariant((int passed) =>")]
    [DataRow("public static class T { public static int M(" + Seventeen + ") { return a1; } }", "Change: take at most 16 parameters")]
    [DataRow("public static class T { public static int M(System.Guid a) => 1; }", "Code.cs(2,43): parameter type System.Guid")]
    public void TheTextSaysTheSame(string source, string part) => StringAssert.Contains(Selvage.Cli.Commands.MethodCommand.Text(Ask(source)), part);

    private const string Many = "namespace N { public static class A { public static int M(int a) => a; public static int M(long a) => 1; public static int Only(int a) => a; } public static class B { public static int M(int a) => a; public static int P { get { return 1; } } } }";

    [TestMethod]
    [DataRow("N.A.Only", "N.A.Only(int)")]
    [DataRow("A.Only", "N.A.Only(int)")]
    [DataRow("Only", "N.A.Only(int)")]
    [DataRow("N.A.M(int)", "N.A.M(int)")]
    [DataRow("A.M( long )", "N.A.M(long)")]
    [DataRow("B.M", "N.B.M(int)")]
    [DataRow("B.P", "N.B.P.get")]
    public void AMethodIsFoundByItsName(string name, string expected)
        => Assert.AreEqual(expected, MethodBriefing.Find(ProjectForecastTests.Forecast(Many), name).Method?.Method);

    [TestMethod]
    [DataRow("nly", Codes.TargetNotFound, "'nly'")]
    [DataRow("N.C.M", Codes.TargetNotFound, "'N.C.M'")]
    [DataRow("A.M", Codes.TargetAmbiguous, "N.A.M(int), N.A.M(long)")]
    [DataRow("M", Codes.TargetAmbiguous, "N.B.M(int)")]
    public void AnUnknownAndAnAmbiguousNameEndAsADiagnostic(string name, string code, string part)
    {
        var found = MethodBriefing.Find(ProjectForecastTests.Forecast(Many), name);
        Assert.IsNull(found.Method);
        Assert.AreEqual(code, found.Code);
        StringAssert.Contains(found.Problem, part);
    }
}
