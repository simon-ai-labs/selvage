namespace Selvage.Frontend.Tests;

/// <summary>What is said about a method without a rule is what the binder says once it has one (issue 408).</summary>
[TestClass]
public sealed class SignatureProfileTests
{
    // issue 548: as many parameters as a rule can have, and one more
    private const string Sixteen = "int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12, int a13, int a14, int a15, int a16";
    private const string Seventeen = Sixteen + ", int a17";

    /// <summary>
    /// The place of the attribute is <c>@</c>, that of the clauses <c>#</c>; the method is the one behind the attribute. First the refused one with a part
    /// of its reason, then its neighbour that is allowed.
    /// </summary>
    private static IEnumerable<object[]> Refused =>
    [
        ["operator", "public class C { @public static bool operator !(C c) { #return true; } }", "only an ordinary method, an accessor", "public class C { @public static bool Not(C c) { #return true; } }"],
        ["event accessor", "public class C { public event System.Action E { @add { #} remove { } } }", "only an ordinary method, an accessor", "public class C { public int E { @get { #return 1; } } }"],
        ["generic method", "public class C { @public static int M<T>(int a) { #return a; } }", "only non-generic methods of non-generic types", "public class C { @public static int M(int a) { #return a; } }"],
        ["generic type", "public class C<T> { @public static int M(int a) { #return a; } }", "only non-generic methods of non-generic types", "public class C { @public static int M(int a) { #return a; } }"],
        ["extension block", "public static class C { extension(int x) { @public int M(int a) { #return a; } } }", "a member of an extension block", "public static class C { @public static int M(this int x, int a) { #return a; } }"],
        ["ref struct", "public ref struct C { @public static int M(int a) { #return a; } }", "is a ref struct", "public struct C { @public static int M(int a) { #return a; } }"],
        ["instance member of a struct", "public struct C { @public int M(int a) { #return a; } }", "in a struct no lambda can read 'this'", "public class C { @public int M(int a) { #return a; } }"],
        ["instance member of an interface", "public interface C { @public int M(int a) { #return a; } }", "is not a class", "public interface C { @public static int M(int a) { #return a; } }"],
        // issue 548
        ["seventeen parameters", "public class C { @public static int M(" + Seventeen + ") { #return a1; } }", "it has 17 parameters; a rule supports at most 16",
            "public class C { @public static int M(" + Sixteen + ") { #return a1; } }"],
        ["static without parameters", "public class C { @public static int M() { #return 1; } }", "it is static and has no parameters", "public class C { public static int M { @get { #return 1; } } }"],
        ["async", "public class C { @public async void M(int a) { #await System.Threading.Tasks.Task.Yield(); } }", "extern and async are not allowed", "public class C { @public void M(int a) { #} }"],
        ["ref parameter", "public class C { @public static int M(ref int a) { #return a; } }", "ref, out and in parameters are not allowed", "public class C { @public static int M(int a) { #return a; } }"],
        ["parameter type", "public class C { @public static int M(System.Guid a) { #return 1; } }", "parameter type System.Guid is outside the profile", "public class C { @public static int M(double a) { #return 1; } }"],
        ["return type", "public class C { @public static System.Guid M(int a) { #return default; } }", "return type System.Guid is outside the profile", "public class C { @public static float M(int a) { #return 1; } }"],
        ["return type of an object", "public class C { @public System.Guid M(int a) { #return default; } }", "return type System.Guid is outside the profile", "public class C { @public string M(int a) { #return \"\"; } }"],
        ["enum of .NET", "public class C { @public static int M(System.DayOfWeek a) { #return 1; } }", "is an enum of .NET itself", "public enum D { A } public class C { @public static int M(D a) { #return 1; } }"],
    ];

    [TestMethod]
    [DynamicData(nameof(Refused))]
    public void TheReasonIsTheOneOfTheBinder(string what, string refused, string part, string allowed)
    {
        var reason = Reason(refused);
        Assert.IsNotNull(reason, what);
        StringAssert.Contains(reason, part);
        StringAssert.EndsWith(TestSources.Single(Bind(refused), "SEL1009").GetMessage(System.Globalization.CultureInfo.InvariantCulture), reason);

        Assert.IsNull(Reason(allowed), what);
        Assert.DoesNotContain(d => d.Id == "SEL1009", Bind(allowed), TestSources.Show(Bind(allowed)));
    }

    /// <summary>A clause at a loop is read with the types of the signature, and a refused signature was then reported by nobody.</summary>
    [TestMethod]
    [DynamicData(nameof(Refused))]
    public void TheReasonIsTheSameBesideALoopWithClauses(string what, string refused, string part, string allowed) // issue 470
    {
        const string Loop = "int i = 0; while (i < 3) { Spec.Invariant(() => i <= 3); Spec.Decreases(() => 3 - i); i++; } ";
        StringAssert.Contains(Reason(refused), part, what);
        StringAssert.EndsWith(TestSources.Single(Bind(refused, Loop), "SEL1009").GetMessage(System.Globalization.CultureInfo.InvariantCulture), Reason(refused), what);
        Assert.DoesNotContain(d => d.Id == "SEL1009", Bind(allowed, Loop), TestSources.Show(Bind(allowed, Loop)));
    }

    /// <summary>What is wrong with the other clauses is still said first; a mistake in a clause at a loop waits for the signature.</summary>
    [TestMethod]
    [DataRow("Spec.Ensures((long r) => r == 1);", "() => 3 - i", "SEL1006")]
    [DataRow("Spec.Ensures((int r) => r == 1);", "() => a.ToString().Length - i", "SEL1009")]
    public void OneMessageAtATime(string ensures, string measure, string code) // issue 470
    {
        var source = "using Selvage; public class C { [Verify] public static int M(System.Guid a) { " + ensures + " int i = 0; while (i < 3) { Spec.Decreases(" + measure + "); i++; } return 1; } }";
        TestSources.Single(ContractBinder.Bind(TestSources.Compile(source)).Diagnostics, code);
        Assert.HasCount(1, ContractBinder.Bind(TestSources.Compile(source)).Diagnostics);
    }

    /// <summary>A rule is translated where it stands, so the method and its class need not be visible (issue 145).</summary>
    [TestMethod]
    [DataRow("public class C { @private static bool M(C c) { #return true; } }")]
    [DataRow("public class C { @private static int M(int a) { #return a; } }")]
    [DataRow("file class C { @public static int M(int a) { #return a; } }")]
    public void AMethodMayBePrivate(string source)
    {
        Assert.IsNull(Reason(source));
        Assert.DoesNotContain(d => d.Id == "SEL1009", Bind(source));
    }

    /// <summary>Only the outer form can be changed; a type that is outside stays outside (issue 409).</summary>
    [TestMethod]
    [DataRow("public class C { @public static bool operator !(C c) { #return true; } }", "ordinary method")]
    [DataRow("public struct C { @public int M(int a) { #return a; } }", "static method")]
    [DataRow("public class C { @public static int M(" + Seventeen + ") { #return a1; } }", "at most 16 parameters")]
    [DataRow("public class C { @private static int M(System.Guid a) { #return 1; } }", null)]
    [DataRow("public class C { @public static int M(System.Guid a, " + Sixteen + ") { #return a1; } }", null)]
    [DataRow("public class C { @public static int M<T>(int a) { #return a; } }", null)]
    [DataRow("public ref struct C { @public int M(int a) { #return a; } }", null)]
    [DataRow("public class C { @public static int M() { #return 1; } }", null)]
    [DataRow("public class C { @private static int M(int a) { #return a; } }", null)]
    public void AChangeIsNamedOnlyWhereItIsEnough(string source, string? part)
    {
        var (_, method) = Marked(source);
        var change = SignatureProfile.Change(method);
        if (part is null)
        {
            Assert.IsNull(change);
        }
        else
        {
            StringAssert.Contains(change, part);
        }
    }

    /// <summary>A pointer has no base type, which ended the binder with an exception (issue 409).</summary>
    [TestMethod]
    [DataRow("public unsafe class C { @public static int M(int* a) { #return 1; } }", "parameter type int*")]
    [DataRow("public unsafe class C { @public static int M(int a, delegate*<void> b) { #return 1; } }", "parameter type delegate*")]
    [DataRow("public unsafe class C { @public static int M(void** a) { #return 1; } }", "parameter type void**")]
    public void APointerIsOutsideAndNoCrash(string source, string part)
    {
        StringAssert.Contains(Reason(source), part);
        Assert.Contains(d => d.Id == "SEL1009" && d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains(part, StringComparison.Ordinal),
            ContractBinder.Bind(TestSources.Compile("using Selvage;\n" + source.Replace("@", "[Verify] ").Replace("#", "Spec.Ensures((int r) => r == 1); ")), floatingPoint: true).Diagnostics);
    }

    private static IEnumerable<Diagnostic> Bind(string source, string loop = "")
    {
        var (_, method) = Marked(source);
        var clause = method.ReturnsVoid ? "Spec.Ensures(() => true); " : $"Spec.Ensures(({method.ReturnType.ToDisplayString()} r) => true); ";
        return ContractBinder.Bind(TestSources.Compile("using Selvage;\n" + source.Replace("@", "[Verify] ").Replace("#", clause + loop)), floatingPoint: true).Diagnostics;
    }

    private static string? Reason(string source)
    {
        var (_, method) = Marked(source);
        return SignatureProfile.Reason(method);
    }

    /// <summary>The method behind the place of the attribute, in the source text without a rule.</summary>
    private static (Compilation Compilation, IMethodSymbol Method) Marked(string source)
    {
        var compilation = TestSources.Compile(source.Replace("@", "/*here*/").Replace("#", ""));
        var tree = compilation.SyntaxTrees[0];
        var at = tree.ToString().IndexOf("/*here*/", StringComparison.Ordinal) + "/*here*/".Length;
        var model = compilation.GetSemanticModel(tree);
        return (compilation, tree.GetRoot().FindToken(at).Parent!.AncestorsAndSelf().Select(n => model.GetDeclaredSymbol(n)).OfType<IMethodSymbol>().First());
    }
}
