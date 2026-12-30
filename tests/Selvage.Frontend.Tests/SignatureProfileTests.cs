namespace Selvage.Frontend.Tests;

/// <summary>What is said about a method without a rule is what the binder says once it has one (issue 408).</summary>
[TestClass]
public sealed class SignatureProfileTests
{
    /// <summary>
    /// The place of the attribute is <c>@</c>, that of the clauses <c>#</c>; the method is the one behind the attribute. First the refused one with a part
    /// of its reason, then its neighbour that is allowed.
    /// </summary>
    private static IEnumerable<object[]> Refused =>
    [
        ["operator", "public class C { @public static bool operator !(C c) { #return true; } }", "only an ordinary method or an accessor", "public class C { @public static bool Not(C c) { #return true; } }"],
        ["event accessor", "public class C { public event System.Action E { @add { #} remove { } } }", "only an ordinary method or an accessor", "public class C { public int E { @get { #return 1; } } }"],
        ["generic method", "public class C { @public static int M<T>(int a) { #return a; } }", "only non-generic methods of non-generic types", "public class C { @public static int M(int a) { #return a; } }"],
        ["generic type", "public class C<T> { @public static int M(int a) { #return a; } }", "only non-generic methods of non-generic types", "public class C { @public static int M(int a) { #return a; } }"],
        ["extension block", "public static class C { extension(int x) { @public int M(int a) { #return a; } } }", "a member of an extension block", "public static class C { @public static int M(this int x, int a) { #return a; } }"],
        ["ref struct", "public ref struct C { @public static int M(int a) { #return a; } }", "is a ref struct", "public struct C { @public static int M(int a) { #return a; } }"],
        ["instance member of a struct", "public struct C { @public int M(int a) { #return a; } }", "in a struct no lambda can read 'this'", "public class C { @public int M(int a) { #return a; } }"],
        ["instance member of an interface", "public interface C { @public int M(int a) { #return a; } }", "is not a class", "public interface C { @public static int M(int a) { #return a; } }"],
        ["six parameters", "public class C { @public static int M(int a, int b, int c, int d, int e, int f) { #return a; } }", "it has 6 parameters; a rule supports at most five", "public class C { @public static int M(int a, int b, int c, int d, int e) { #return a; } }"],
        ["static without parameters", "public class C { @public static int M() { #return 1; } }", "it is static and has no parameters", "public class C { public static int M { @get { #return 1; } } }"],
        ["private on values", "public class C { @private static int M(int a) { #return a; } }", "must be visible within the assembly", "public class C { @internal static int M(int a) { #return a; } }"],
        ["class of one file", "file class C { @public static int M(int a) { #return a; } }", "must be visible within the assembly", "class C { @public static int M(int a) { #return a; } }"],
        ["async", "public class C { @public async void M(int a) { #await System.Threading.Tasks.Task.Yield(); } }", "extern and async are not allowed", "public class C { @public void M(int a) { #} }"],
        ["ref parameter", "public class C { @public static int M(ref int a) { #return a; } }", "ref, out and in parameters are not allowed", "public class C { @public static int M(int a) { #return a; } }"],
        ["parameter type", "public class C { @public static int M(decimal a) { #return 1; } }", "parameter type decimal is outside the profile", "public class C { @public static int M(double a) { #return 1; } }"],
        ["return type", "public class C { @public static decimal M(int a) { #return 1; } }", "return type decimal is outside the profile", "public class C { @public static float M(int a) { #return 1; } }"],
        ["return type of an object", "public class C { @public decimal M(int a) { #return 1; } }", "return type decimal is outside the profile", "public class C { @public string M(int a) { #return \"\"; } }"],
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
        Assert.IsFalse(Bind(allowed).Any(d => d.Id == "SEL1009"), TestSources.Show(Bind(allowed)));
    }

    [TestMethod]
    public void AMethodOnObjectsMayBePrivate()
    {
        const string source = "public class C { @private static bool M(C c) { #return true; } }";
        Assert.IsNull(Reason(source));
        Assert.IsFalse(Bind(source).Any(d => d.Id == "SEL1009"));
    }

    /// <summary>Only the outer form can be changed; a type that is outside stays outside (issue 409).</summary>
    [TestMethod]
    [DataRow("public class C { @public static bool operator !(C c) { #return true; } }", "ordinary method")]
    [DataRow("public struct C { @public int M(int a) { #return a; } }", "static method")]
    [DataRow("public class C { @public static int M(int a, int b, int c, int d, int e, int f) { #return a; } }", "at most five parameters")]
    [DataRow("public class C { @private static int M(int a) { #return a; } }", "at least internal")]
    [DataRow("public class C { @private static int M(decimal a) { #return 1; } }", null)]
    [DataRow("public class C { @public static int M(decimal a, int b, int c, int d, int e, int f) { #return b; } }", null)]
    [DataRow("public class C { @public static int M<T>(int a) { #return a; } }", null)]
    [DataRow("public ref struct C { @public int M(int a) { #return a; } }", null)]
    [DataRow("public class C { @public static int M() { #return 1; } }", null)]
    [DataRow("public class C { @internal static int M(int a) { #return a; } }", null)]
    public void AChangeIsNamedOnlyWhereItIsEnough(string source, string? part)
    {
        var (compilation, method) = Marked(source);
        var change = SignatureProfile.Change(compilation, method);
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
            ContractBinder.Bind(TestSources.Compile("using Selvage;\n" + source.Replace("@", "[Verify] ").Replace("#", "Spec.Ensures((int r) => r == 1); ")), default, floatingPoint: true).Diagnostics);
    }

    private static IEnumerable<Diagnostic> Bind(string source)
    {
        var (_, method) = Marked(source);
        var clause = method.ReturnsVoid ? "Spec.Ensures(() => true); " : $"Spec.Ensures(({method.ReturnType.ToDisplayString()} r) => true); ";
        return ContractBinder.Bind(TestSources.Compile("using Selvage;\n" + source.Replace("@", "[Verify] ").Replace("#", clause)), default, floatingPoint: true).Diagnostics;
    }

    private static string? Reason(string source)
    {
        var (compilation, method) = Marked(source);
        return SignatureProfile.Reason(compilation, method);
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
