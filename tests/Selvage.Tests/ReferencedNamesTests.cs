namespace Selvage.Tests;

/// <summary>
/// The name of an assembly can hold any character. Two types stay two whatever their assemblies are called (GHSA-fwhr-q2vv-5v9r). Each case stands beside the same one with ordinary names.
/// </summary>
public sealed partial class ReferencedAssembliesTests
{
    private const string OfK = "public class K : X { Its.Pair<int, int> a; public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { return K.Has(); } return true; } }";

    /// <summary>A class that C# compiles and .NET does not load: an object and a number in one place.</summary>
    private const string Overlap = "using System.Runtime.InteropServices; [StructLayout(LayoutKind.Explicit)] public class X { [FieldOffset(0)] object O; [FieldOffset(0)] int N; }";

    /// <summary>The type parameter P of Pair has the row in Lib that the class X has in the other library.</summary>
    private static string Pairs(string more = "") => $"namespace Its {{ public interface I {{ int A(); {more} }} public struct Val<P> {{ public int N; }} public struct Pair<P, Q> {{ public Val<P> N; }} }}";

    private static void IsAccepted(byte[] image, params byte[][] libraries)
    {
        Assert.IsNull(Reason(image, libraries), Reason(image, libraries));
        Assert.AreEqual("True", Run(image, libraries));
    }

    private static void IsRefused(string part, string thrown, byte[] image, params byte[][] libraries)
    {
        StringAssert.Contains(Reason(image, libraries) ?? "accepted", part);
        Assert.AreEqual(thrown, Run(image, libraries));
    }

    [TestMethod]
    [DataRow("Two")]
    [DataRow("!Lib")]
    public void AClassIsNoTypeParameterOfAnotherLibrary(string name)
    {
        var (before, after) = (TestAssemblies.Compile("Lib", Pairs()), TestAssemblies.Compile("Lib", Pairs("int More();")));
        var other = TestAssemblies.Compile(name, "public class X : Its.I { public int A() => 1; }", references: before);
        IsAccepted(TestAssemblies.Compile("App", OfK, references: [before, other]), before, other);
        IsRefused("X, which has no code for Its.I::More in Lib.dll", "TypeLoadException", TestAssemblies.Compile("App", OfK, references: [after, other]), after, other);
    }

    [TestMethod]
    [DataRow("Two")]
    [DataRow("!Lib")]
    public void OneVersionOfALibraryIsEnough(string name)
    {
        var (library, other) = (TestAssemblies.Compile("Lib", Pairs()), TestAssemblies.Compile(name, Overlap));
        IsRefused($"X, whose fields lie on an object or beside its place in {name}.dll", "TypeLoadException", TestAssemblies.Compile("App", OfK, references: [library, other]), library, other);
    }

    /// <summary>The DLL of the project can be the one with the type parameter, or the one with the unusual name.</summary>
    [TestMethod]
    [DataRow("Two")]
    [DataRow("!App")]
    public void ALibraryCannotTakeATypeForOneOfTheDll(string name)
    {
        var other = TestAssemblies.Compile(name, Overlap);
        IsRefused($"X, whose fields lie on an object or beside its place in {name}.dll", "TypeLoadException", TestAssemblies.Compile("App", Pairs() + OfK, references: other), other);
    }

    [TestMethod]
    [DataRow("Two")]
    [DataRow("!Lib")]
    public void TheDllItselfCanHaveTheName(string name)
    {
        var (before, after) = (TestAssemblies.Compile("Lib", Pairs()), TestAssemblies.Compile("Lib", Pairs("int More();")));
        var own = TestAssemblies.Compile(name, "public class X : Its.I { public int A() => 1; } " + OfK, references: before);
        IsAccepted(own, before);
        IsRefused("X, which has no code for Its.I::More in Lib.dll", "TypeLoadException", own, after);
    }

    /// <summary>One parameter in an assembly with a comma in its name is no two parameters.</summary>
    [TestMethod]
    [DataRow("C")]
    [DataRow("A#2, 18 B")]
    public void ASignatureWithOneParameterIsNoneWithTwo(string name)
    {
        var (one, two, both) = (TestAssemblies.Compile("A", "public class Y { }"), TestAssemblies.Compile("B", "public class Z { }"), TestAssemblies.Compile(name, "public class W { }"));
        var before = TestAssemblies.Compile("Lib", "public static class L { public static string F(W a) => null; }", references: both);
        var after = TestAssemblies.Compile("Lib", "public static class L { public static string F(Y a, Z b) => null; }", references: [one, two]);
        var image = TestAssemblies.Compile("App", "public static class T { public static bool M(int a) { if (a < 0) { throw new System.Exception(L.F(null)); } return true; } }", references: [before, both]);
        IsAccepted(image, before, both, one, two);
        IsRefused("T::M uses L::F with parameters or a result that Lib.dll does not have there", "MissingMethodException", image, after, both, one, two);
    }

    /// <summary>Two&lt;V, Z&gt; and Two&lt;Y, W&gt; are two types, and both are looked at.</summary>
    [TestMethod]
    [DataRow("D", "E")]
    [DataRow("A#2, B", "B#2, C")]
    public void TypeArgumentsAreNotOneText(string first, string second)
    {
        var (one, two) = (TestAssemblies.Compile("A", "public class Y { }"), TestAssemblies.Compile("C", "public class Z { }"));
        var (left, right) = (TestAssemblies.Compile(first, "public class V { }"), TestAssemblies.Compile(second, "public class W { }"));
        var before = TestAssemblies.Compile("Lib", "namespace Its { public class Two<P, Q> { } }");
        var after = TestAssemblies.Compile("Lib", "namespace Its { public class Two<P, Q> where P : V { } }", references: left);
        // Whichever of the two comes first.
        foreach (var parameters in new[] { "Its.Two<V, Z> a, Its.Two<Y, W> b", "Its.Two<Y, W> a, Its.Two<V, Z> b" })
        {
            var image = TestAssemblies.Compile("App", $"public static class T {{ public static bool M(int a) {{ if (a < 0) {{ return S(null, null); }} return true; }} static bool S({parameters}) => true; }}", references: [before, one, two, left, right]);
            IsAccepted(image, before, one, two, left, right);
            StringAssert.Contains(Reason(image, after, one, two, left, right) ?? "accepted", "Its.Two`2, whose type parameter P does not take Y in Lib.dll", parameters);
        }
    }

    /// <summary>.NET reads quotes and backslashes in the name of a friend in another way than they stand there. Such a name opens nothing.</summary>
    [TestMethod]
    [DataRow("My-App_1.x", "My-App_1.x", true)]
    [DataRow("\"Two\"", "\\\"Two\\\"", false)]
    [DataRow("A=B", "A=B", false)]
    public void AnUnusualNameIsNoFriend(string name, string written, bool isFriend)
    {
        var library = TestAssemblies.Compile("Lib", $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{written}\")] {Library.Replace("public static string F()", "internal static string F()", StringComparison.Ordinal)}");
        var reason = Reason(Subject("throw new Exception(Its.L.F());", name: name), library);
        Assert.AreEqual(isFriend ? null : "T::M uses Its.L::F, to which Lib.dll gives no access (IL offset 4); the runtime throws there.", reason);
    }

    /// <summary>A message names the types and not the keys by which they are told apart.</summary>
    [TestMethod]
    public void AMessageShowsNoKey()
    {
        var (before, after) = (TestAssemblies.Compile("Lib", "namespace Its { public class Box<P> { } }"), TestAssemblies.Compile("Lib", "namespace Its { public class Box<P> where P : struct { } }"));
        var image = TestAssemblies.Compile("App", "public static class T { public static unsafe bool M(int a) { if (a < 0) { return S(null); } return true; } static unsafe bool S(Its.Box<int*[]> b) => true; }", references: before);
        StringAssert.Contains(Reason(image, after) ?? "accepted", "Its.Box`1, whose type parameter P does not take *<System.Int32>[] in Lib.dll");
    }

    /// <summary>Bytes that are no UTF-8 all read as one character, so that two names look the same and are not.</summary>
    [TestMethod]
    public void ALibraryWithANameThatIsNoTextIsRefused()
    {
        var library = TestAssemblies.Compile("Lib", "namespace Its { public interface I { int A(); int B\u00e4\u00e4(); } }");
        var other = TestAssemblies.Compile("Two", "public class X : Its.I { public int A() => 1; public int B\u00e4\u00e4() => 1; }", references: library);
        var image = TestAssemblies.Compile("App", "public class K : X { public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { return K.Has(); } return true; } }", references: [library, other]);
        IsAccepted(image, library, other);
        byte[] one = [0xFF, 0xFE, 0xFF, 0xFE], another = [0xFE, 0xFF, 0xFE, 0xFF];
        IsRefused("has a name that is no valid text", "TypeLoadException", image, Renamed(library, one), Renamed(other, another));
    }

    /// <summary>The same for the name of a type, of a field and of the assembly.</summary>
    [TestMethod]
    [DataRow("Lib", "namespace Its { public class C { } public class \u00e4\u00e4 { } }", DisplayName = "a type")]
    [DataRow("Lib", "namespace \u00e4\u00e4 { public class D { } } namespace Its { public class C { } }", DisplayName = "a namespace")]
    [DataRow("Lib", "namespace Its { public class C { public int \u00e4\u00e4; } }", DisplayName = "a field")]
    public void EveryNameThatIsLookedForHasToBeText(string name, string source)
    {
        var library = TestAssemblies.Compile(name, source);
        var image = TestAssemblies.Compile("App", "public static class T { public static bool M(int a) { if (a < 0) { return S(null); } return true; } static bool S(Its.C c) => true; }", references: library);
        IsAccepted(image, library);
        StringAssert.Contains(Reason(image, Renamed(library, [0xFF, 0xFE, 0xFF, 0xFE])) ?? "accepted", "has a name that is no valid text");
    }

    private static byte[] Renamed(byte[] image, byte[] name)
    {
        var at = image.AsSpan().IndexOf<byte>([0xC3, 0xA4, 0xC3, 0xA4]);
        Assert.IsGreaterThan(0, at);
        var changed = (byte[])image.Clone();
        name.CopyTo(changed, at);
        return changed;
    }
}
