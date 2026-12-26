namespace Selvage.Tests;

/// <summary>Static methods without code that a class or a type argument has code for, and names that a later version of a library gives another meaning. As in the other cases, .NET is asked, too.</summary>
public sealed partial class ReferencedAssembliesTests
{
    private const string OpenStatic = "public interface I { static abstract int G(); } ";
    private const string Moved = "namespace N { public class X { } }";
    private const string Forward = "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(N.X))]";

    private static byte[] App(string types, params byte[][] references)
        => TestAssemblies.Compile("App", $"extern alias La; extern alias Lb; using System; {types} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: [TestAssemblies.Compile("La", Moved), TestAssemblies.Compile("Lb", Moved), .. references]);

    private static void IsAnswered(string? reason, string runs, byte[] image, params byte[][] libraries)
    {
        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, libraries));
        Assert.AreEqual(runs, Run(image, libraries));
    }

    /// <summary>
    /// The runtime looks for the code of a static method already when it loads a type with an interface or an abstract class as type argument (<c>TypeVarTypeDesc::SatisfiesConstraints</c>). C# compiles all of these in one DLL without a warning.
    /// </summary>
    [TestMethod]
    [DataRow("interface IAgain : I { static abstract int I.G(); } public interface Q : IAgain { static int I.G() => 1; } public class C<T> where T : IAgain { }", "TypeLoadException", DisplayName = "an interface that takes the code away is asked for")]
    [DataRow("interface IAgain : I { static abstract int I.G(); } public abstract class Q : IAgain { public static int G() => 1; } public class C<T> where T : IAgain { }", "TypeLoadException", DisplayName = "the same with an abstract class")]
    [DataRow("interface IAgain : I { static abstract int I.G(); } public class Q : IAgain { public static int G() => 1; } public class C<T> where T : IAgain { }", null, DisplayName = "the same with a class")]
    [DataRow("interface IAgain : I { static abstract int I.G(); } public interface Q : IAgain { static int I.G() => 1; } public class C<T> where T : I { }", null, DisplayName = "the interface above is asked for")]
    [DataRow("interface IAgain : I { static abstract int I.G(); } public interface ILow : IAgain { static int I.G() => 1; } public class Q : ILow { } public class D<T> : C<T> where T : ILow { } public class E : D<Q> { } public class C<T> where T : IAgain { }", null, DisplayName = "a type parameter below it")]
    [DataRow("interface IA : I { static int I.G() => 2; } public interface IB : IA { static int I.G() => 3; } public abstract class Q : IA, IB { } public class C<T> where T : I { }", null, DisplayName = "one with code below the other")]
    [DataRow("interface IA : I { static int I.G() => 2; } public interface IB : I { static int I.G() => 3; } public interface Q : IA, IB { static int I.G() => 4; } public class C<T> where T : I { }", null, DisplayName = "code in the type argument itself")]
    [DataRow("interface IA : I { static int I.G() => 2; } public interface IB : I { static int I.G() => 3; } public abstract class P : IA, IB { public static int G() => 4; } public abstract class Q : P { } public class C<T> where T : I { }", null, DisplayName = "code in its base class")]
    public void ATypeArgumentHasOneMethodForAStaticOneWithoutCode(string types, string? thrown)
        => IsAnswered(thrown is null ? null : "C`1, whose type parameter T does not take Q in the assembly", thrown ?? "True", App($"{OpenStatic} public {types} public class K : C<Q> {{ "));

    /// <summary>
    /// The runtime also takes the code for the same interface with other type arguments, by way of <c>in</c> and <c>out</c>. That is refused here, although it works; the neighbours ask for the interface with the type arguments it has.
    /// </summary>
    [TestMethod]
    [DataRow("interface IIn<in P> { static abstract int S(P a); } public abstract class Q : IIn<object> { static int IIn<object>.S(object a) => 1; } public class C<T> where T : IIn<", "string", "object", DisplayName = "in")]
    [DataRow("interface IIn<in P> { static abstract int S(P a); } public interface Q : IIn<object> { static int IIn<object>.S(object a) => 1; } public class C<T> where T : IIn<", "string", "object", DisplayName = "in, with an interface")]
    [DataRow("interface IOut<out P> { static abstract P S(); } public abstract class Q : IOut<string> { static string IOut<string>.S() => null; } public class C<T> where T : IOut<", "object", "string", DisplayName = "out")]
    public void TheCodeOfAStaticMethodForOtherTypeArgumentsIsNotFound(string types, string other, string same)
    {
        IsAnswered("C`1, whose type parameter T does not take Q in the assembly", "True", App($"public {types}{other}> {{ }} public class K : C<Q> {{ "));
        IsAnswered(null, "True", App($"public {types}{same}> {{ }} public class K : C<Q> {{ "));
    }

    /// <summary>
    /// Two interfaces that a type argument has can both have code for the method, or say that there is none. If none of them is below the other, the runtime throws. C# refuses that in one DLL, but a later version of a library can bring the
    /// second one. For a class that is not abstract, and for a method with code of its own, the runtime asks only at a call.
    /// </summary>
    [TestMethod]
    [DataRow("abstract class Q : A, B", "B : I { }", "B : I { static int I.G() => 3; }", "AmbiguousImplementationException", DisplayName = "an abstract class")]
    [DataRow("interface Q : A, B", "B : I { }", "B : I { static int I.G() => 3; }", "AmbiguousImplementationException", DisplayName = "an interface")]
    [DataRow("abstract class P : B { } public abstract class Q : P, A", "B { }", "B : I { static int I.G() => 3; }", "AmbiguousImplementationException", DisplayName = "one of them above the base class")]
    [DataRow("abstract class Q : A, B", "B : I { }", "B : I { static abstract int I.G(); }", "AmbiguousImplementationException", DisplayName = "one that takes the code away")]
    [DataRow("abstract class Q : A, B", "B : I { }", "B : A { static int I.G() => 3; }", null, DisplayName = "one below the other")]
    [DataRow("class Q : A, B", "B : I { }", "B : I { static int I.G() => 3; }", null, DisplayName = "a class")]
    [DataRow("struct Q : A, B", "B : I { }", "B : I { static int I.G() => 3; }", null, DisplayName = "a struct")]
    [DataRow("abstract class P : A, B { public static int G() => 4; } public abstract class Q : P", "B : I { }", "B : I { static int I.G() => 3; }", null, DisplayName = "a base class with a method for it")]
    [DataRow("abstract class Q : B", "B : I { static int I.G() => 1; }", "B : I { static abstract int I.G(); }", null, DisplayName = "no code, and an interface that says so")]
    [DataRow("abstract class Q : A, B", "B : I { }", "B : I { static int I.H() => 3; }", null, DisplayName = "a method with code of its own")]
    public void ALaterVersionAddsASecondDefault(string argument, string before, string later, string? thrown)
    {
        byte[] Library(string b) => TestAssemblies.Compile("Li", $"public interface I {{ static abstract int G(); static virtual int H() => 1; }} public interface A : I {{ static int I.G() => 2; static int I.H() => 2; }} public interface {b} public class C<T> where T : I {{ }}");
        var image = App($"public {argument} {{ }} public class K : C<Q> {{ ", Library(before));

        IsAnswered(null, "True", image, Library(before));
        IsAnswered(thrown is null ? null : "C`1, whose type parameter T does not take Q in Li.dll", thrown ?? "True", image, Library(later));
    }

    /// <summary>
    /// Two interfaces that became one leave two rows for its static method. The runtime takes none of them where it needs one (<c>TryResolveVirtualStaticMethodOnThisType</c>). An abstract class alone still loads, but no class below it: it
    /// is refused, although it works.
    /// </summary>
    [TestMethod]
    [DataRow("abstract", "class K : I<La::N.X>, I<Lb::N.X> { static void I<La::N.X>.F(La::N.X a) { } static void I<Lb::N.X>.F(Lb::N.X a) { } ", "K", "TypeLoadException", DisplayName = "two rows")]
    [DataRow("abstract", "struct K : I<La::N.X>, I<Lb::N.X> { public static void F(La::N.X a) { } public static void F(Lb::N.X a) { } ", "K", "TypeLoadException", DisplayName = "two public methods of a struct")]
    [DataRow("abstract", "abstract class B : I<La::N.X>, I<Lb::N.X> { public static void F(La::N.X a) { } public static void F(Lb::N.X a) { } } public class K : B { ", "B", "TypeLoadException", DisplayName = "a class below")]
    [DataRow("abstract", "abstract class K : I<La::N.X>, I<Lb::N.X> { public static void F(La::N.X a) { } public static void F(Lb::N.X a) { } ", "K", "True", DisplayName = "an abstract class")]
    [DataRow("abstract", "abstract class B : I<La::N.X> { public static void F(La::N.X a) { } } public class K : B, I<Lb::N.X> { public static void F(Lb::N.X a) { } ", null, "True", DisplayName = "one row in the base class")]
    [DataRow("virtual", "class K : I<La::N.X>, I<Lb::N.X> { public static void F(La::N.X a) { } public static void F(Lb::N.X a) { } ", null, "True", DisplayName = "a method with code of its own")]
    public void AStaticMethodOfAnInterfaceThatBecameAnotherHasOneRow(string kind, string type, string? named, string runs)
    {
        var library = TestAssemblies.Compile("Li", $"public interface I<A> {{ static {kind} void F(A a){(kind == "virtual" ? " { }" : ";")} }}");
        var (image, la, lb) = (App($"public {type}", library), TestAssemblies.Compile("La", Moved), TestAssemblies.Compile("Lb", Moved));

        IsAnswered(null, "True", image, library, la, lb);
        IsAnswered(named is null ? null : $"{named}, which overrides I`1::F in Li.dll more than once", runs, image, library, la, TestAssemblies.Compile("Lb", Forward, references: la));
    }

    /// <summary>The same for an interface that is a type argument.</summary>
    [TestMethod]
    [DataRow("Q", "TypeLoadException")]
    [DataRow("QBelow", null)]
    public void ATypeArgumentHasOneRowForAStaticMethod(string argument, string? thrown)
    {
        var library = TestAssemblies.Compile("Li", "public interface I<A> { static abstract void F(A a); } public class C<T> where T : I<string> { }");
        var (la, lb) = (TestAssemblies.Compile("La", Moved), TestAssemblies.Compile("Lb", Moved));
        const string rows = "static void I<La::N.X>.F(La::N.X a) { } static void I<Lb::N.X>.F(Lb::N.X a) { } static void I<string>.F(string a) { }";
        var image = App($"public interface Q : I<La::N.X>, I<Lb::N.X>, I<string> {{ {rows} }} public interface QBelow : Q {{ }} public class C<T> where T : I<La::N.X> {{ }} public class K : C<{argument}> {{ ", library);

        IsAnswered(null, "True", image, library, la, lb);
        IsAnswered(thrown is null ? null : "C`1, whose type parameter T does not take Q in the assembly", thrown ?? "True", image, library, la, TestAssemblies.Compile("Lb", Forward, references: la));
    }

    /// <summary>
    /// Two methods of an interface that became the same: a row goes to the first one, but to the last one if they are static. That is refused in either order; without a row, or with one for a method of an object, nothing is wrong.
    /// </summary>
    [TestMethod]
    [DataRow("static abstract void F(La::N.X a); static virtual void F(Lb::N.X a) { }", "static void I.F(La::N.X a) { } ", true, "TypeLoadException", DisplayName = "the one without code first")]
    [DataRow("static virtual void F(Lb::N.X a) { } static abstract void F(La::N.X a);", "static void I.F(La::N.X a) { } ", true, "True", DisplayName = "the one without code last")]
    [DataRow("static virtual void F(Lb::N.X a) { } static virtual void F(La::N.X a) { }", "", false, "True", DisplayName = "no row")]
    [DataRow("void F(La::N.X a); void F(Lb::N.X a) { }", "void I.F(La::N.X a) { } ", false, "True", DisplayName = "methods of an object")]
    public void ARowForOneOfTwoStaticMethodsThatBecameTheSameIsRefused(string methods, string row, bool isRefused, string runs)
    {
        var (la, lb) = (TestAssemblies.Compile("La", Moved), TestAssemblies.Compile("Lb", Moved));
        var library = TestAssemblies.Compile("Li", $"extern alias La; extern alias Lb; public interface I {{ {methods} }}", references: [la, lb]);
        var image = App($"public class K : I {{ {row}", library);

        IsAnswered(null, "True", image, library, la, lb);
        IsAnswered(isRefused ? "K, which overrides I::F, of which there are two with these types in Li.dll" : null, runs, image, library, la, TestAssemblies.Compile("Lb", Forward, references: la));
    }

    /// <summary>
    /// A library can say that a type is in the DLL itself now. That is the DLL that is looked at, whatever lies next to it, so its types are the same ones, in whatever order they are asked for.
    /// </summary>
    [TestMethod]
    [DataRow("if (K.Has()) if (Z.Has()) throw new Exception(\"\");", "public interface I<T> : J<T> { }", "B`1, which implements J`1 twice with these type arguments")]
    [DataRow("if (Z.Has()) if (K.Has()) throw new Exception(\"\");", "public interface I<T> : J<T> { }", "B`1, which implements J`1 twice with these type arguments")]
    [DataRow("if (K.Has()) if (Z.Has()) throw new Exception(\"\");", "public interface I<T> { }", null)]
    public void ALibraryCanNameTheAssemblyItself(string code, string later, string? reason)
    {
        const string interfaces = "public interface I<T> { } public interface J<T> { }";
        var (li, before) = (TestAssemblies.Compile("Li", interfaces), TestAssemblies.Compile("La", "public class G<T> { }"));
        var image = TestAssemblies.Compile("App", $"extern alias La; using System; public class B<T> : I<T>, J<string> {{ }} public class G<T> : B<T> {{ }} public class Z : G<int> {{ public static bool Has() => true; }} public class K : La::G<string> {{ public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ {code} }} return true; }} }}", references: [li, before]);
        var forwards = TestAssemblies.Compile("La", "extern alias App; [assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(App::G<>))]", references: [image, li]);
        var now = TestAssemblies.Compile("Li", interfaces.Replace("public interface I<T> { }", later, StringComparison.Ordinal));

        IsAnswered(null, "True", image, li, before);
        IsAnswered(reason, reason is null ? "True" : "TypeLoadException", image, now, forwards);
        IsAnswered(reason, reason is null ? "True" : "TypeLoadException", image, now, forwards, image);
    }

    /// <summary>If .NET has a file with the name of the DLL, a library that names it does not get what only the file of .NET has: here a class that .NET has under this name, and the DLL has not.</summary>
    [TestMethod]
    [DataRow("public class XDocument { }", null)]
    [DataRow("public class Other { }", "XDocument, which the assembly does not have")]
    public void ALibraryThatNamesTheAssemblyDoesNotGetTheFileOfNet(string type, string? reason)
    {
        const string name = "System.Xml.XDocument";
        var before = TestAssemblies.Compile("La", "public class G { }");
        var image = TestAssemblies.Compile(name, $"extern alias La; using System; namespace System.Xml.Linq {{ {type} }} public class K : La::G {{ public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: before);
        var later = TestAssemblies.Compile("La", "public class G : System.Xml.Linq.XDocument { }", references: TestAssemblies.Compile(name, "namespace System.Xml.Linq { public class XDocument { } }"));

        IsAnswered(null, "True", image, before);
        IsAnswered(reason, reason is null ? "True" : "TypeLoadException", image, later);
    }

    /// <summary>A nested type that is <c>private protected</c> is open to a class below in a friend of its assembly, and to no other one.</summary>
    [TestMethod]
    [DataRow("Lib", "Der : Outer", null)]
    [DataRow("Other", "Der : Outer", "Der, which needs Outer/In without access to it")]
    [DataRow("Lib", "Der", "Der, which needs Outer/In without access to it")]
    public void ANestedTypeCanBeOpenToFriendsBelowOnly(string friend, string later, string? reason)
    {
        byte[] Far(string name, string access) => TestAssemblies.Compile("Far", $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{name}\")] public class Outer {{ {access} struct In {{ }} }}");
        var library = TestAssemblies.Compile("Lib", $"public class {later} {{ Outer.In a; }}", references: Far("Lib", later == "Der" ? "public" : "private protected"));
        var image = App("public class K : Der { ", library, Far("Lib", "public"));

        IsAnswered(null, "True", image, library, Far("Lib", "public"));
        IsAnswered(reason, reason is null ? "True" : "TypeLoadException", image, library, Far(friend, "private protected"));
    }
}
