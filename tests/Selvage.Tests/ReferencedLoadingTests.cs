namespace Selvage.Tests;

/// <summary>
/// Types that a later version of a library keeps from loading, although it has every type and member that the DLL names. Each case also runs: what the extractor refuses, the runtime does not load, and what it accepts, the runtime does.
/// </summary>
public sealed partial class ReferencedAssembliesTests
{
    /// <summary>The library of the cases about loading; every case changes a part of it.</summary>
    private const string Base = """
        [assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
        [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Friend")]
        namespace Its
        {
            public interface IFar { int Far() => 1; }
            public interface I : IFar { int A(); }
            public interface INear : IFar { }
            public interface IGet<out P> { P Get() => default; }
            public interface ITake<in P> { void Take(P a) { } }
            public interface IAny { int Any<P>(); }
            public interface ISome { int Some<P>() where P : struct, IFar; }
            public interface IMake { static virtual int Made() => 1; }
            public abstract class Top { public virtual object Went() => ""; protected internal virtual int Kept() => 1; public abstract int A(); }
            public abstract class Mid : Top { public override int A() => 1; }
            public class Arg : IFar { int IFar.Far() => 1; }
            public class Box<P> { public virtual int Of(P a) => 1; }
            public class Kin<P> { protected virtual int Of(P a) => 1; }
            public abstract class Bare<P> { public abstract int Of(P a); }
            public class Fix<P> where P : IMake { }
            public class Has<P> { }
            public struct Val<P> { public int N; }
            public class Giver<P> { public virtual object Of() => null; }
            public class Give : Giver<string> { }
            public delegate P Give<out P>();
            public struct Node { public int N; }
            public interface IOld<P> { }
            public interface IBase<P> { }
            public class Low { } public class High : Low { }
        }
        """;

    private static byte[] Changed(string? from = null, string? to = null)
    {
        Assert.IsTrue(from is null || Base.Contains(from, StringComparison.Ordinal), from);
        return TestAssemblies.Compile("Lib", from is null ? Base : Base.Replace(from, to, StringComparison.Ordinal));
    }

    /// <param name="types">The type K, with its brace open, and those around it in front.</param>
    private static byte[] Loading(string types, string name = "App")
        => TestAssemblies.Compile(name, $$"""using System; using System.Collections.Generic; {{types}} public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(""); } return true; } }""", references: Changed());

    private static void IsNotLoaded(byte[] image, byte[] library, string reason)
    {
        Assert.IsNull(Reason(image, Changed()), Reason(image, Changed()));
        Assert.AreEqual("True", Run(image, Changed()));
        Assert.AreEqual($"T::M needs {reason}; that is outside the profile.", Reason(image, library));
        Assert.AreEqual("TypeLoadException", Run(image, library));
    }

    [TestMethod]
    [DataRow("class K : Its.I { public int A() => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More(); }", "K, which has no code for Its.I::More in Lib.dll", DisplayName = "an interface with one more method")]
    [DataRow("class K : Its.I { public int A() => 1; ", "int Far() => 1;", "int Far();", "K, which has no code for Its.IFar::Far in Lib.dll", DisplayName = "an interface of an interface whose method has no body now")]
    [DataRow("struct K : Its.I { public int A() => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More { get; } }", "K, which has no code for Its.I::get_More in Lib.dll", DisplayName = "a struct and a property")]
    [DataRow("class K : Its.I { public int A() => 1; protected int More() => 1; public static int More(int a) => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More(); }", "K, which has no code for Its.I::More in Lib.dll", DisplayName = "methods with the name that do not count")]
    [DataRow("class K : Its.IMake { ", "static virtual int Made() => 1;", "static abstract int Made();", "K, which has no code for Its.IMake::Made in Lib.dll", DisplayName = "a static method without a body")]
    [DataRow("class K : Its.IMake { public static int Made() => 1; public static int More() => 1; ", "static virtual int Made() => 1;", "static virtual int Made() => 1; static abstract int More();", "K, which has no code for Its.IMake::More in Lib.dll", DisplayName = "a static method that nothing says to be the one of the interface")]
    [DataRow("class K : Its.Top { public override int A() => 1; ", "public abstract int A();", "public abstract int A(); public abstract int More();", "K, which has no code for Its.Top::More in Lib.dll", DisplayName = "an abstract class with one more method")]
    [DataRow("class K : Its.Top { public override int A() => 1; ", "public abstract int A();", "public abstract int A(); internal abstract int More();", "K, which has no code for Its.Top::More in Lib.dll", DisplayName = "an abstract class with an internal method")]
    [DataRow("class K : Its.Mid { public new virtual int A() => 1; ", "Mid : Top { public override int A() => 1;", "Mid : Top { public abstract override int A();", "K, which has no code for Its.Mid::A in Lib.dll", DisplayName = "a method that hides the one without a body")]
    [DataRow("class K : Its.Mid { public override object Went() => null; ", "Mid : Top { ", "Mid : Top { public sealed override object Went() => null; ", "K, which overrides Its.Mid::Went, sealed in Lib.dll", DisplayName = "a method that is sealed now")]
    [DataRow("class K : Its.Mid { public override string Went() => null; ", "Mid : Top { ", "Mid : Top { public override Its.Arg Went() => null; ", "K, whose Went overrides Its.Mid::Went in Lib.dll with another result", DisplayName = "a result that is none of the class between")]
    [DataRow("class K : Its.Mid { public override object Went() => null; ", "Mid : Top { ", "Mid : Top { public override string Went() => null; ", "K, whose Went overrides Its.Mid::Went in Lib.dll with another result", DisplayName = "a result that a class between makes narrower")]
    [DataRow("class K : Its.Mid { protected override int Kept() => 1; ", "protected internal virtual int Kept", "public virtual int Kept", "K, which overrides Its.Top::Kept in Lib.dll without the access for that", DisplayName = "a method that is public now")]
    [DataRow("class K : Its.Mid { protected override int Kept() => 1; ", "protected internal virtual int Kept", "internal virtual int Kept", "K, which overrides Its.Top::Kept in Lib.dll without the access for that", DisplayName = "a method that is internal now")]
    [DataRow("class K : Its.Mid { protected override int Kept() => 1; ", "protected internal virtual int Kept", "private protected virtual int Kept", "K, which overrides Its.Top::Kept in Lib.dll without the access for that", DisplayName = "a method that is private protected now")]
    [DataRow("class K : Its.Mid { public override string Went() => null; ", "Mid : Top { public override", "Mid { public virtual", "K, which overrides Its.Top::Went, although it is no Its.Top in Lib.dll", DisplayName = "a base class that another one no longer has")]
    [DataRow("class K : Its.IAny { public int Any<P>() => 1; ", "int Any<P>();", "int Any<P>() where P : allows ref struct;", "K, whose Any asks more of its type arguments than Its.IAny::Any in Lib.dll", DisplayName = "a generic method that takes a ref struct now")]
    [DataRow("class K : Its.Box<string> { ", "class Box<P>", "class Box<P> where P : struct", "Its.Box`1, whose type parameter P does not take System.String in Lib.dll", DisplayName = "the constraint struct")]
    [DataRow("class K : Its.Box<int?> { ", "class Box<P>", "class Box<P> where P : struct", "Its.Box`1, whose type parameter P does not take System.Nullable`1 in Lib.dll", DisplayName = "the constraint struct and a nullable value")]
    [DataRow("class K : Its.Box<int> { ", "class Box<P>", "class Box<P> where P : class", "Its.Box`1, whose type parameter P does not take System.Int32 in Lib.dll", DisplayName = "the constraint class")]
    [DataRow("class K : Its.Box<K> { private K() { } ", "class Box<P>", "class Box<P> where P : new()", "Its.Box`1, whose type parameter P does not take K in Lib.dll", DisplayName = "the constraint new() and a private constructor")]
    [DataRow("class K : Its.Box<Its.Top> { ", "class Box<P>", "class Box<P> where P : new()", "Its.Box`1, whose type parameter P does not take Its.Top in Lib.dll", DisplayName = "the constraint new() and an abstract class")]
    [DataRow("class K : Its.Box<int[]> { ", "class Box<P>", "class Box<P> where P : new()", "Its.Box`1, whose type parameter P does not take System.Int32[] in Lib.dll", DisplayName = "the constraint new() and an array")]
    [DataRow("class K : Its.Box<K> { ", "class Box<P>", "class Box<P> where P : IFar", "Its.Box`1, whose type parameter P does not take K in Lib.dll", DisplayName = "an interface as the constraint")]
    [DataRow("class K : Its.Box<K> { ", "class Box<P>", "class Box<P> where P : Top", "Its.Box`1, whose type parameter P does not take K in Lib.dll", DisplayName = "a class as the constraint")]
    [DataRow("class K : Its.Box<int[]> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IList<string>", "Its.Box`1, whose type parameter P does not take System.Int32[] in Lib.dll", DisplayName = "an array with other entries")]
    [DataRow("class K : Its.Box<Its.IGet<object>> { ", "class Box<P>", "class Box<P> where P : IGet<string>", "Its.Box`1, whose type parameter P does not take Its.IGet`1 in Lib.dll", DisplayName = "a type argument that goes the other way")]
    [DataRow("class K : Its.Box<Its.IGet<int>> { ", "class Box<P>", "class Box<P> where P : IGet<object>", "Its.Box`1, whose type parameter P does not take Its.IGet`1 in Lib.dll", DisplayName = "a value that does not go out as an object")]
    [DataRow("class K { Its.Val<string> a; ", "struct Val<P>", "struct Val<P> where P : struct", "Its.Val`1, whose type parameter P does not take System.String in Lib.dll", DisplayName = "the struct in a field")]
    [DataRow("class G<P> where P : Its.IFar { } public class K : G<Its.Arg> { ", "class Arg : IFar { int IFar.Far() => 1; }", "class Arg { }", "G`1, whose type parameter P does not take Its.Arg in the assembly", DisplayName = "a constraint in the DLL")]
    [DataRow("class G<P> : Its.Box<P> { } public class K : G<string> { ", "class Box<P>", "class Box<P> where P : class", "Its.Box`1, whose type parameter P does not take P in Lib.dll", DisplayName = "a constraint that a type parameter of the DLL does not have")]
    [DataRow("class G<P> : Its.Box<P> where P : IEnumerable<int> { } public class K : G<int[]> { ", "class Box<P>", "class Box<P> where P : class", "Its.Box`1, whose type parameter P does not take P in Lib.dll", DisplayName = "a type parameter that an interface does not make a class")]
    [DataRow("class K : Its.Fix<Its.IMake> { ", "static virtual int Made() => 1;", "static abstract int Made();", "Its.Fix`1, whose type parameter P does not take Its.IMake in Lib.dll", DisplayName = "an interface that leaves a static method open")]
    [DataRow("interface IOut<out P> { Its.IGet<P> A(); } public class K : IOut<int> { public Its.IGet<int> A() => null; ", "IGet<out P>", "IGet<P>", "IOut`1, whose in and out do not go with Its.IGet`1", DisplayName = "a result that does not go out now")]
    [DataRow("interface IIn<in P> { void A(Its.IGet<P>[] a); } public class K : IIn<int> { public void A(Its.IGet<int>[] a) { } ", "IGet<out P>", "IGet<P>", "IIn`1, whose in and out do not go with Its.IGet`1[]", DisplayName = "a parameter that does not go in now")]
    [DataRow("interface IOut<out P> : Its.IGet<P> { } public class K : IOut<int> { ", "IGet<out P>", "IGet<P>", "IOut`1, whose in and out do not go with Its.IGet`1", DisplayName = "an interface that does not go out now")]
    [DataRow("class K : Its.ISome { public int Some<P>() where P : struct, Its.IFar => 1; ", "struct, IFar", "struct", "K, whose Some asks more of its type arguments than Its.ISome::Some in Lib.dll", DisplayName = "a generic method that no longer asks for an interface")]
    [DataRow("class K : Its.ISome { public int Some<P>() where P : struct, Its.IFar => 1; ", "struct, IFar", "IFar", "K, whose Some asks more of its type arguments than Its.ISome::Some in Lib.dll", DisplayName = "a generic method that no longer asks for a struct")]
    [DataRow("class K : Its.Box<int[,]> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IList<int>", "Its.Box`1, whose type parameter P does not take System.Int32[,] in Lib.dll", DisplayName = "an array with two dimensions")]
    [DataRow("class G<P> : Its.Box<P> where P : Enum { } public class K : G<DayOfWeek> { ", "class Box<P>", "class Box<P> where P : class", "Its.Box`1, whose type parameter P does not take P in Lib.dll", DisplayName = "a type parameter for an enum")]
    [DataRow("interface IOut<out P> { void A(Action<Its.IGet<P>> a); } public class K : IOut<int> { public void A(Action<Its.IGet<int>> a) { } ", "IGet<out P>", "IGet<P>", "IOut`1, whose in and out do not go with System.Action`1", DisplayName = "a type argument that does not go out now")]
    [DataRow("interface IIn<in P> { void A<Q>() where Q : Its.IGet<P>; } public class K : IIn<int> { public void A<Q>() where Q : Its.IGet<int> { } ", "IGet<out P>", "IGet<P>", "IIn`1, whose in and out do not go with Its.IGet`1", DisplayName = "the constraint of a method that does not go in now")]
    [DataRow("class K : Its.Kin<string> { protected override int Of(string a) => 1; ", "class Kin<P> { protected virtual int Of(P a) => 1; }", "class Kin<P> { protected virtual int Of(P a) => 1; public virtual int Of(string a) => 2; }", "K, which overrides Its.Kin`1::Of in Lib.dll without the access for that", DisplayName = "a type argument that makes two signatures the same, the last one public")]
    [DataRow("class K : Its.Box<string> { public override int Of(string a) => 1; ", "class Box<P> { public virtual int Of(P a) => 1; }", "class Low<P> { public virtual int Of(string a) => 1; public virtual int Of(P a) => 1; } public class Box<P> : Low<P> { public override int Of(string a) => 1; public sealed override int Of(P a) => 1; }", "K, which overrides Its.Box`1::Of, sealed in Lib.dll", DisplayName = "a type argument that makes two signatures the same, the last one sealed")]
    [DataRow("class K : Its.Bare<string> { public override int Of(string a) => 1; ", "class Bare<P> { public abstract int Of(P a); }", "class Bare<P> { public abstract int Of(P a); public virtual int Of(string a) => 2; }", "K, which has no code for Its.Bare`1::Of in Lib.dll", DisplayName = "a type argument that makes two signatures the same, the first one without a body")]
    [DataRow("class U<P> : Its.Bare<P> { public override int Of(P a) => 1; } public class K : U<string> { public override int Of(string a) => 1; ", "class Bare<P> { public abstract int Of(P a); }", "class Bare<P> { public abstract int Of(P a); public abstract int Of(string a); }", "U`1, which has no code for Its.Bare`1::Of in Lib.dll", DisplayName = "two signatures that only a type argument of the class below makes the same")]
    [DataRow("class K : Its.Has<Its.Val<int>[]> { ", "struct Val<P>", "ref struct Val<P>", "Its.Val`1, which is a ref struct in Lib.dll", DisplayName = "an array of a struct that is a ref struct now")]
    [DataRow("class K : IEquatable<Its.Val<int>[,]> { public bool Equals(Its.Val<int>[,] a) => true; ", "struct Val<P>", "ref struct Val<P>", "Its.Val`1, which is a ref struct in Lib.dll", DisplayName = "an array with two dimensions of a struct that is a ref struct now")]
    [DataRow("class U { public virtual object Of() => null; } public class K : U { public override Its.Val<int>[] Of() => null; ", "struct Val<P>", "ref struct Val<P>", "Its.Val`1, which is a ref struct in Lib.dll", DisplayName = "an array of a ref struct as a result in the place of another one")]
    [DataRow("class K : Its.Give { public override string Of() => null; ", "class Give : Giver<string>", "class Give : Giver<int>", "K, which overrides Its.Giver`1::Of, although it is no Its.Giver`1 in Lib.dll", DisplayName = "a base class with another type argument than the row names")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.ArraySegment<(string, Node)> N; }", "Its.Node, which holds itself in a field of System.ValueTuple`2 in .NET", DisplayName = "a struct in a tuple in an array of itself")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.ReadOnlyMemory<Node?> N; }", "Its.Node, which holds itself in a field of System.Nullable`1 in .NET", DisplayName = "a struct in a nullable value in memory of itself")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.Collections.Generic.KeyValuePair<string, System.ArraySegment<Node?>> N; }", "Its.Node, which holds itself in a field of System.Nullable`1 in .NET", DisplayName = "a struct in a nullable value that is deeper in")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.ArraySegment<Twig> N; } public struct Twig { public System.ArraySegment<Node> N; }", "Its.Node, which holds itself in a field of Its.Twig in Lib.dll", DisplayName = "two structs that are type arguments in each other")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public Val<Twig<Node>> N; } public struct Twig<P> { public P N; }", "Its.Node, which holds itself in a field of Its.Twig`1 in Lib.dll", DisplayName = "a struct in the type argument of a type argument")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public Twig<Node> N; } public struct Twig<P> { public Kept<(int, P)> N; } public struct Kept<P> { public P[] N; }", "Its.Node, which holds itself in a field of System.ValueTuple`2 in .NET", DisplayName = "a struct that the definition of its type argument needs")]
    [DataRow("class K { Its.Val<int> a; ", "struct Val<P> { public int N; }", "struct Val<P> { public System.ArraySegment<Val<string>> N; }", "Its.Val`1, which holds itself in a field of Its.Val`1 in Lib.dll", DisplayName = "a generic struct with another type argument")]
    [DataRow("class K { Its.Val<int> a; ", "struct Val<P> { public int N; }", "struct Val<P> { public System.ArraySegment<Val<P[]>> N; }", "Its.Val`1, which holds itself in a field of Its.Val`1 in Lib.dll", DisplayName = "a generic struct with ever larger type arguments")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High : More<High> { } public class More<P> : Has<More<P[]>> { }", "Its.More`1, which needs itself with ever larger type arguments", DisplayName = "a class that needs itself with ever larger type arguments")]
    [DataRow("class G<P> : Its.IOld<P>, Its.IBase<string> { } public class K : G<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", "G`1, which implements Its.IBase`1 twice with these type arguments", DisplayName = "two interfaces that a type argument makes the same")]
    [DataRow("class G<P> : Its.IOld<P>, Its.IBase<string> { } public class U<P> : G<P> { } public class K : U<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", "G`1, which implements Its.IBase`1 twice with these type arguments", DisplayName = "the same in a class above")]
    [DataRow("class G<P> : Its.IOld<P>, Its.IBase<string> { } public class K : List<G<string>> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", "G`1, which implements Its.IBase`1 twice with these type arguments", DisplayName = "the same in a type argument")]
    [DataRow("struct G<P> : Its.IOld<P>, Its.IBase<string> { } public class U<P> { static G<P> a; } public class K : U<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", "G`1, which implements Its.IBase`1 twice with these type arguments", DisplayName = "the same in the struct of a static field")]
    [DataRow("class U<P> : Its.IOld<P> { } public class G<P> : U<P>, Its.IOld<P>, Its.IBase<string> { } public class K : G<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", "G`1, which implements Its.IBase`1 twice with these type arguments", DisplayName = "an interface that the class names again")]
    [DataRow("interface IOwn<P> : Its.IOld<P>, Its.IBase<string> { } public class K : IOwn<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", "IOwn`1, which implements Its.IBase`1 twice with these type arguments", DisplayName = "the same in an interface")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public static void M() { } }", "Its.Node, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "a synchronized method of a struct")]
    [DataRow("class K : Its.Box<int> { ", "class Box<P> {", "class Box<P> { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)] public static extern void M();", "Its.Box`1, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "a method of the runtime in a generic class")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)] public static extern void M<P>(); }", "Its.High, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "a generic method of the runtime")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)4096)] public static void M() { } }", "Its.High, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "a method of the runtime with a body")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Unmanaged)] public static void M() { } }", "Its.High, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "an unmanaged method")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.CompilerServices.MethodImpl(MethodCodeType = System.Runtime.CompilerServices.MethodCodeType.Runtime)] public static extern void M(); }", "Its.High, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "a method that the runtime writes")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall, MethodCodeType = System.Runtime.CompilerServices.MethodCodeType.Native)] public static extern void M(); }", "Its.High, whose M has flags in Lib.dll that .NET does not take there", DisplayName = "a method of the runtime in machine code")]
    [DataRow("class K : Its.Box<int> { ", "public class Box<P> { public virtual int Of(P a) => 1; }", "[System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid(\"00000000-0000-0000-0000-000000000001\")] public class Box<P> { }", "Its.Box`1, whose .ctor has flags in Lib.dll that .NET does not take there", DisplayName = "a generic class of COM")]
    [DataRow("class K : Its.Box<int> { ", "public class Box<P> {", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public class Box<P> {", "Its.Box`1, whose fields have a layout in Lib.dll that .NET does not take there", DisplayName = "a generic class whose fields have places")]
    [DataRow("class K { Its.Node a; ", "public struct Node { public int N; }", "[System.Runtime.CompilerServices.InlineArray(4), System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 16)] public struct Node { public int N; }", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there", DisplayName = "an inline array with a size")]
    [DataRow("class K { Its.Node a; ", "public struct Node { public int N; }", "[System.Runtime.InteropServices.ExtendedLayout(System.Runtime.InteropServices.ExtendedLayoutKind.CStruct)] public struct Node { public string N; }", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there", DisplayName = "a struct with the layout of C and an object")]
    [DataRow("class K : Its.High { ", "public class High : Low { }", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class High : Low { }", "Its.High, whose fields have a layout in Lib.dll, and those of its base class Its.Low have none", DisplayName = "a class with a layout over one without")]
    [DataRow("class K : Its.High { ", "public class High : Low { }", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public class High : Low { }", "Its.High, whose fields have a layout in Lib.dll, and those of its base class Its.Low have none", DisplayName = "a class whose fields have places over one without a layout")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High : System.Collections.Generic.List<int[,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,]> { }", "an array with more than 32 dimensions", DisplayName = "an array with too many dimensions")]
    public void ATypeWithoutWhatALaterVersionAsksForIsRefused(string type, string from, string to, string reason)
    {
        IsNotLoaded(Loading("public " + type), Changed(from, to), reason);
    }

    /// <summary>The neighbours: the library changed as much, and the type loads.</summary>
    [TestMethod]
    [DataRow("class K : Its.I { public int A() => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More() => 1; }", DisplayName = "an interface with one more method that has a body")]
    [DataRow("class K : Its.I { public int A() => 1; public virtual int More() => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More(); }", DisplayName = "one more method that the class has already")]
    [DataRow("class U { public virtual int More() => 1; } public class K : U, Its.I { public int A() => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More(); }", DisplayName = "one more method that a base class has already")]
    [DataRow("class U : Its.I { public int A() => 1; int Its.IFar.Far() => 2; } public class K : U { ", "int Far() => 1;", "int Far();", DisplayName = "an explicit implementation in a base class")]
    [DataRow("class U : Its.I { public int A() => 1; } public class K : U, Its.I { ", "I : IFar { int A(); }", "I : IFar { int A(); int More() => 1; }", DisplayName = "an interface that a class names again")]
    [DataRow("abstract class U : Its.I { public abstract int A(); } public class K { ", "I : IFar { int A(); }", "I : IFar { int A(); int More(); }", DisplayName = "an abstract class that no method makes")]
    [DataRow("abstract class K : Its.I { public abstract int A(); ", "I : IFar { int A(); }", "I : IFar { int A(); int More(); }", DisplayName = "an abstract class")]
    [DataRow("class K : Its.INear { ", "INear : IFar { }", "INear : IFar { abstract int IFar.Far(); }", DisplayName = "an interface that takes the code of another one away, which only a call finds")]
    [DataRow("class K : Its.INear { ", "INear : IFar { }", "INear : IFar { int IFar.Far() => 2; }", DisplayName = "an interface with the code for another one")]
    [DataRow("class K : Its.I { public int A() => 1; int Its.IFar.Far() => 2; ", "I : IFar", "I", DisplayName = "an interface that only another one no longer has")]
    [DataRow("class K : Its.IMake { static int Its.IMake.Made() => 2; ", "static virtual int Made() => 1;", "static abstract int Made();", DisplayName = "a static method that the class says to be the one of the interface")]
    [DataRow("class K : Its.Top { public override int A() => 1; ", "public abstract int A();", "public abstract int A(); public virtual int More() => 1;", DisplayName = "a base class with one more method that has a body")]
    [DataRow("class K : Its.Mid { public override int A() => 1; ", "Mid : Top { public override int A() => 1;", "Mid : Top { public abstract override int A();", DisplayName = "a method without a body that the class overrides")]
    [DataRow("class U : Its.Mid { public override int A() => 1; } public class K : U { ", "Mid : Top { public override int A() => 1;", "Mid : Top { public abstract override int A();", DisplayName = "a method without a body that a base class overrides")]
    [DataRow("class K : Its.Mid { public new object Went() => null; ", "Mid : Top { ", "Mid : Top { public sealed override object Went() => null; ", DisplayName = "a sealed method that the class hides")]
    [DataRow("class K : Its.Mid { public override string Went() => null; ", "Mid : Top { ", "Mid : Top { public override System.IComparable Went() => null; ", DisplayName = "a result that is one of the class between")]
    [DataRow("class U : Its.Mid { public override IEnumerable<string> Went() => null; } public class K : U { public override string[] Went() => null; ", "Mid : Top { ", "Mid : Top { public override System.Collections.Generic.IEnumerable<object> Went() => null; ", DisplayName = "results that get narrower over three classes")]
    [DataRow("class K : Its.Mid { public override object Went() => null; ", "Mid : Top { ", "Mid : Top { public new virtual string Went() => null; ", DisplayName = "a method with another result that hides the one above")]
    [DataRow("class K : Its.Mid { protected override int Kept() => 1; ", "protected internal virtual int Kept", "protected virtual int Kept", DisplayName = "a method with less access")]
    [DataRow("class K : Its.IAny { public int Any<P>() => 1; ", "int Any<P>();", "int Any<P>() where P : class, new();", DisplayName = "a generic method that asks more than its code")]
    [DataRow("class K : Its.Box<K> { ", "class Box<P>", "class Box<P> where P : class, new()", DisplayName = "the constraints class and new()")]
    [DataRow("class K : Its.Box<int?> { ", "class Box<P>", "class Box<P> where P : new()", DisplayName = "the constraint new() and a nullable value")]
    [DataRow("class K : Its.Box<int> { ", "class Box<P>", "class Box<P> where P : unmanaged, System.IComparable<P>", DisplayName = "the constraint unmanaged")]
    [DataRow("class K : Its.Box<string> { ", "class Box<P>", "class Box<P> where P : notnull", DisplayName = "the constraint notnull, which only the compiler knows")]
    [DataRow("class K : Its.Box<string> { ", "class Box<P>", "class Box<P> where P : allows ref struct", DisplayName = "the constraint that allows more")]
    [DataRow("class K : Its.Box<DayOfWeek> { ", "class Box<P>", "class Box<P> where P : struct, System.Enum", DisplayName = "an enum")]
    [DataRow("class K : Its.Box<string[]> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IReadOnlyList<object>, System.ICloneable", DisplayName = "an array")]
    [DataRow("class Sub<P, Q> where P : Q { } public class K : Sub<string[], object[]> { ", "int Far() => 1;", "int Far() => 2;", DisplayName = "an array of another array")]
    [DataRow("class K : Its.Box<Its.ITake<object>> { ", "class Box<P>", "class Box<P> where P : ITake<string>", DisplayName = "a type argument that goes in")]
    [DataRow("class K : Its.Box<Its.IGet<string>> { ", "class Box<P>", "class Box<P> where P : IGet<object>", DisplayName = "a type argument that goes out")]
    [DataRow("class G<P> : Its.Box<P> where P : class { } public class K : G<string> { ", "class Box<P>", "class Box<P> where P : class", DisplayName = "a type parameter with the constraint")]
    [DataRow("class G<P> : Its.Box<P> where P : struct { } public class K : G<int> { ", "class Box<P>", "class Box<P> where P : struct", DisplayName = "a type parameter for a struct")]
    [DataRow("class G<P, Q> : Its.Box<P> where P : Q where Q : Its.Mid { } public class K : G<Its.Mid, Its.Mid> { ", "class Box<P>", "class Box<P> where P : Top", DisplayName = "a type parameter that another one makes a class")]
    [DataRow("class G<P> : Its.Box<P> where P : new() { } public class K : G<K> { ", "class Box<P>", "class Box<P> where P : new()", DisplayName = "a type parameter with a constructor")]
    [DataRow("interface IOut<out P> { Its.IGet<P> A(); void B(Its.ITake<P> a); static void C(P a) { } } public class K : IOut<int> { public Its.IGet<int> A() => null; public void B(Its.ITake<int> a) { } ", "IGet<out P> { P Get() => default; }", "IGet<out P> { }", DisplayName = "in and out of an interface")]
    [DataRow("class K { Its.Val<string> a; static Its.Val<K> b; ", "struct Val<P>", "struct Val<P> where P : class", DisplayName = "the struct in a field")]
    [DataRow("class K : Its.ISome { public int Some<P>() where P : struct, Its.IFar => 1; ", "struct, IFar", "struct, IFar, System.IDisposable", DisplayName = "a generic method that asks for one more interface than its code")]
    [DataRow("class G<P> : Its.Box<P> where P : Its.Top { } public class K : G<Its.Mid> { ", "class Box<P>", "class Box<P> where P : class", DisplayName = "a type parameter that its base class makes a class")]
    [DataRow("interface IOwn : Its.IMake { static int Its.IMake.Made() => 2; } public class K : IOwn { ", "static virtual int Made() => 1;", "static abstract int Made();", DisplayName = "a static method that another interface has code for")]
    [DataRow("unsafe class U { public virtual int* Of(delegate*<int, void> a, in int b) => null; } public unsafe class K : U { public override int* Of(delegate*<int, void> a, in int b) => null; ", "int Far() => 1;", "int Far() => 2;", DisplayName = "a method with addresses")]
    [DataRow("enum E { A } public class K { E a; ", "int Far() => 1;", "int Far() => 2;", DisplayName = "an enum in a field")]
    [DataRow("class K : Its.Kin<string> { protected override int Of(string a) => 1; ", "class Kin<P> { protected virtual int Of(P a) => 1; }", "class Kin<P> { public virtual int Of(string a) => 2; protected virtual int Of(P a) => 1; }", DisplayName = "a type argument that makes two signatures the same, the first one public")]
    [DataRow("class K : Its.Box<string> { public override int Of(string a) => 1; ", "class Box<P> { public virtual int Of(P a) => 1; }", "class Low<P> { public virtual int Of(P a) => 1; public virtual int Of(string a) => 1; } public class Box<P> : Low<P> { public override int Of(string a) => 1; public sealed override int Of(P a) => 1; }", DisplayName = "a type argument that makes two signatures the same, the first one sealed")]
    [DataRow("class K : Its.Bare<string> { public override int Of(string a) => 1; ", "class Bare<P> { public abstract int Of(P a); }", "class Bare<P> { public virtual int Of(string a) => 2; public abstract int Of(P a); }", DisplayName = "a type argument that makes two signatures the same, the last one without a body")]
    [DataRow("class K : Its.Bare<int> { public override int Of(int a) => 1; ", "class Bare<P> { public abstract int Of(P a); }", "class Bare<P> { public abstract int Of(P a); public virtual int Of(string a) => 2; }", DisplayName = "a type argument that keeps two signatures apart")]
    [DataRow("class U<P> : Its.Bare<P> { public override int Of(P a) => 1; } public class K : U<string> { public override int Of(string a) => 1; ", "class Bare<P> { public abstract int Of(P a); }", "class Bare<P> { public abstract int Of(P a); public virtual int Of(string a) => 2; }", DisplayName = "two signatures that only a type argument of the class below makes the same")]
    [DataRow("class K : Its.Mid { public override string Went() => null; ", "Mid : Top {", "Mid : Top { public object Went(int a) => null;", DisplayName = "another method that is not virtual")]
    [DataRow("class K { static Its.Val<int>[] a; Its.Val<int>[] b; static Its.Val<int> Of(Its.Val<int> a) => a; ", "struct Val<P>", "ref struct Val<P>", DisplayName = "a ref struct behind an array in a field, which only a use loads, and as a parameter")]
    [DataRow("class K { Its.Val<Its.Val<Its.Val<int>>> a; ", "struct Val<P> {", "struct Val<P> { public P Any;", DisplayName = "a struct that holds others of the same generic one")]
    [DataRow("class K : Its.Has<Its.Arg[]> { ", "class Arg", "sealed class Arg", DisplayName = "an array of a class")]
    [DataRow("abstract class U : Its.Mid { public abstract override string Went(); } public class K : U { public override string Went() => null; ", "int Far() => 1;", "int Far() => 2;", DisplayName = "a result in a place of its own without a body")]
    [DataRow("abstract class U : Its.I { public abstract int A(); } public class K : U { public override int A() => 1; ", "I : IFar { int A(); }", "I : IFar { int A(); int More() => 1; }", DisplayName = "an abstract method that an abstract class has for an interface")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.ArraySegment<Node> N; }", DisplayName = "a struct in an array of itself")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.ArraySegment<System.ArraySegment<Node>> N; }", DisplayName = "a struct in an array of arrays of itself")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public System.ArraySegment<Node?[]> N; public System.Collections.Generic.List<Node?> M; }", DisplayName = "a struct in a nullable value behind an array or a class")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public static System.ArraySegment<(string, Node)> N; public static Node? M; }", DisplayName = "a struct in a tuple in a static field")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { public Twig<Node> N; } public struct Twig<P> { public System.ArraySegment<System.ArraySegment<P>> N; }", DisplayName = "a struct that the definition of its type argument does not need")]
    [DataRow("class K { Its.Val<int> a; Its.Val<Its.Val<string>> b; ", "struct Val<P> { public int N; }", "struct Val<P> { public System.ArraySegment<Val<P>> N; }", DisplayName = "a generic struct with its own type parameter")]
    [DataRow("class G<P> : Its.IOld<P>, Its.IBase<string> { } public class K : G<int> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", DisplayName = "two interfaces that the type argument keeps apart")]
    [DataRow("class U<P> : Its.IOld<P> { } public class G<P> : U<P>, Its.IBase<string> { } public class K : G<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", DisplayName = "an interface that only the base class names")]
    [DataRow("class G<P> : Its.IOld<P>, Its.IBase<P> { } public class K : G<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", DisplayName = "two interfaces that are the same for every type argument")]
    [DataRow("class K : Its.IOld<string>, Its.IBase<string> { ", "interface IOld<P> { }", "interface IOld<P> : IBase<P> { }", DisplayName = "the same in a class without type parameters")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public static void M() { } }", DisplayName = "a synchronized method of a class")]
    [DataRow("class K { Its.Node a; ", "struct Node { public int N; }", "struct Node { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)] public static extern void M(); [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall, MethodCodeType = System.Runtime.CompilerServices.MethodCodeType.Runtime)] public static extern void N(); }", DisplayName = "methods of the runtime")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { [System.Runtime.InteropServices.DllImport(\"x\")] public static extern void M(); [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.PreserveSig)] public static void N<P>() { } }", DisplayName = "a method of another library")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High { public Give<int> A; public Give B; public delegate void In<P>(P a); }", DisplayName = "delegates")]
    [DataRow("class K : Its.High { ", "public class High : Low { }", "[System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid(\"00000000-0000-0000-0000-000000000001\")] public class Com { } public class High : Low { public Com A; }", DisplayName = "a class of COM")]
    [DataRow("class K : Its.High { ", "public class Low { } public class High : Low { }", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class Low { } [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class High : Low { }", DisplayName = "a class with a layout over another one")]
    [DataRow("class K : Its.High { ", "public class Low { } public class High : Low { }", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public class Low { } [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class High : Low { }", DisplayName = "a class with a layout over one whose fields have places")]
    [DataRow("class K : Its.High { ", "public class High : Low { }", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class High { int a; }", DisplayName = "a class with a layout and no base class")]
    [DataRow("class K { Its.Node a; ", "public struct Node { public int N; }", "[System.Runtime.CompilerServices.InlineArray(4)] public struct Node { public int N; }", DisplayName = "an inline array")]
    [DataRow("class K : Its.High { ", "class High : Low { }", "class High : System.Collections.Generic.List<int[,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,]> { }", DisplayName = "an array with 32 dimensions")]
    [DataRow("class U { public virtual object Of() => null; } public class G<P, Q> : U where P : Q where Q : Its.Low { public override P Of() => null; } public class K : G<Its.High, Its.Low> { ", "int Far() => 1;", "int Far() => 2;", DisplayName = "a type parameter as the result that another one makes a class")]
    [DataRow("class G<P, Q> : Its.Box<P[]> where P : class, Q where Q : Its.Low { } public class K : G<Its.High, Its.Low> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IEnumerable<Low>", DisplayName = "entries whose type parameter is a class itself")]
    [DataRow("class G<P, Q> : Its.Box<P[]> where P : Its.Low, Q { } public class K : G<Its.High, Its.Low> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IEnumerable<Low>", DisplayName = "entries whose type parameter names a class itself")]
    public void ATypeThatLoadsWithTheLaterVersionIsAccepted(string type, string from, string to)
    {
        var (image, library) = (Loading("public " + type), Changed(from, to));

        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>
    /// What ends the process of the runtime or fills its memory, and so runs in no test: entries whose type parameter is a class only by way of another one, and a type that a static field needs with ever larger type arguments.
    /// Tried by hand in a process of its own, .NET 11.0.1 ended with code 139 for the first three, took more and more memory for the fourth and ended with code 134 for the last.
    /// </summary>
    [TestMethod]
    [DataRow("class G<P, Q> : Its.Box<P[]> where P : Q where Q : Its.Low { } public class K : G<Its.High, Its.Low> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IEnumerable<Low>", "Its.Box`1, whose type parameter P does not take P[] in Lib.dll", DisplayName = "the entries of an array")]
    [DataRow("class G<P, Q> : Its.Box<List<P>> where P : Its.IFar, Q where Q : Its.Low { } public class Both : Its.Low, Its.IFar { } public class K : G<Both, Its.Low> { ", "class Box<P>", "class Box<P> where P : System.Collections.Generic.IEnumerable<Low>", "Its.Box`1, whose type parameter P does not take System.Collections.Generic.List`1 in Lib.dll", DisplayName = "the type argument of an interface")]
    [DataRow("class G<P, Q> : Its.High where P : Q where Q : Its.Low { public override P[] Of() => null; } public class K : G<Its.High, Its.Low> { ", "class High : Low { }", "class High : Low { public virtual Low[] Of() => null; }", "G`2, whose Of overrides Its.High::Of in Lib.dll with another result", DisplayName = "a result")]
    [DataRow("class K { static Its.Val<int> a; ", "struct Val<P> {", "struct Val<P> { public static Val<P[]>? Any;", "Its.Val`1, which needs itself with ever larger type arguments", DisplayName = "a static field with an array")]
    [DataRow("class K { static Its.Val<int> a; ", "struct Val<P> {", "struct Val<P> { public static System.ArraySegment<Val<System.Collections.Generic.List<P>>> Any;", "Its.Val`1, which needs itself with ever larger type arguments", DisplayName = "a static field with a list")]
    public void ATypeThatEndsTheRuntimeIsRefused(string type, string from, string to, string reason)
    {
        var library = Changed(from, to);
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public {type} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: library);

        Assert.AreEqual($"T::M needs {reason}; that is outside the profile.", Reason(image, library));
    }

    /// <summary>A type of the DLL itself over a class without a layout; C# compiles it.</summary>
    [TestMethod]
    [DataRow("[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class L : U { } public class K : L { ", "L, a type that may not load")]
    [DataRow("[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)] public class L : U { } public class K : L { ", null)]
    public void ALayoutNeedsOneInTheBaseClass(string type, string? reason)
    {
        var image = Loading("public class U { } " + type);

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, Changed()));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, Changed()));
    }

    /// <summary>The type of a constant is not looked for, that of a static field is.</summary>
    [TestMethod]
    [DataRow("const Its.Two N = Its.Two.B;", null)]
    [DataRow("static Its.Two N;", "Two, which Lib.dll does not have")]
    public void TheTypeOfAConstantCanBeGone(string field, string? reason)
    {
        var library = Changed("public struct Node", "public enum Two { A, B } public struct Node");
        var image = TestAssemblies.Compile("App", $"using System; public class K {{ {field} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (!K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: library);

        Assert.IsNull(Reason(image, library));
        Assert.AreEqual(reason is null ? null : $"T::M needs Its.{reason}; that is outside the profile.", Reason(image, Changed()));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, Changed()));
    }

    /// <summary>A library that says another one has a type now needs a note for each type nested in it. A compiler writes those that it finds in the other library.</summary>
    [TestMethod]
    [DataRow("Out.In", "public class In { public class De { } }", "Out/In, which Lib.dll does not have")]
    [DataRow("Out.In.De", "public class In { public class De { } }", "Out/In/De, which Lib.dll does not have")]
    [DataRow("Out.In.De", "public class De { }", "Out/In/De, which Lib.dll does not have")]
    [DataRow("Out.In", "public class De { }", null)]
    public void ANestedTypeNeedsItsOwnNote(string named, string missing, string? reason)
    {
        const string full = "public class Out { public class In { public class De { } } }";
        const string forwards = "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Out))]";
        var image = TestAssemblies.Compile("App", $"using System; public class K : {named} {{ public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: TestAssemblies.Compile("Lib", full));
        var now = TestAssemblies.Compile("Real", full);
        var less = TestAssemblies.Compile("Lib", forwards, references: TestAssemblies.Compile("Real", full.Replace(missing, "", StringComparison.Ordinal)));
        var first = TestAssemblies.Compile("Lib", forwards, references: TestAssemblies.Compile("Mid", full));
        var second = TestAssemblies.Compile("Mid", forwards, references: TestAssemblies.Compile("Real", full.Replace(missing, "", StringComparison.Ordinal)));

        Assert.IsNull(Reason(image, TestAssemblies.Compile("Lib", forwards, references: now), now));
        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, less, now));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, less, now));
        Assert.IsNull(Reason(image, first, TestAssemblies.Compile("Mid", forwards, references: now), now));
        Assert.AreEqual(reason is null ? null : $"T::M needs {reason.Replace("Lib", "Mid", StringComparison.Ordinal)}; that is outside the profile.", Reason(image, first, second, now));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, first, second, now));
    }

    /// <summary>Two methods whose parameters have the same type since it moved from one library to the other: two rows for one of them are too many. Methods without a row keep their places.</summary>
    [TestMethod]
    [DataRow("class K : Up { public override string F(La::N.X a) => null; public override string F(Lb::N.X a) => null; ", "Up::F")]
    [DataRow("class K : Up { public override string F(La::N.X a) => null; public override object F(Lb::N.X a) => null; ", null)]
    [DataRow("class K : Up { public override object F(La::N.X a) => null; public override object F(Lb::N.X a) => null; ", null)]
    [DataRow("class K : IUp { void IUp.F(La::N.X a) { } void IUp.F(Lb::N.X a) { } ", "IUp::F")]
    [DataRow("class K : IUp { public void F(La::N.X a) { } public void F(Lb::N.X a) { } ", null)]
    [DataRow("class K : IOther { object IOther.F(La::N.X a) => null; string IOther.F(Lb::N.X a) => null; ", null)]
    [DataRow("class K : IStatic { static void IStatic.F(La::N.X a) { } static void IStatic.F(Lb::N.X a) { } ", null)]
    [DataRow("interface IK : IUp { void IUp.F(La::N.X a) { } void IUp.F(Lb::N.X a) { } } public abstract class K : IK { ", null)]
    public void TwoMethodsThatBecameOneAreNotBothOverridden(string type, string? twice)
    {
        const string moved = "namespace N { public class X { } }";
        var (first, second) = (TestAssemblies.Compile("La", moved), TestAssemblies.Compile("Lb", moved));
        const string above = "public class Up { public virtual object F(La::N.X a) => null; public virtual object F(Lb::N.X a) => null; } public interface IUp { void F(La::N.X a); void F(Lb::N.X a); } public interface IOther { object F(La::N.X a); string F(Lb::N.X a); } public interface IStatic { static virtual void F(La::N.X a) { } static virtual void F(Lb::N.X a) { } }";
        var image = TestAssemblies.Compile("App", $"extern alias La; extern alias Lb; using System; {above} public {type} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: [first, second]);
        var later = TestAssemblies.Compile("Lb", "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(N.X))]", references: first);

        Assert.IsNull(Reason(image, first, second), Reason(image, first, second));
        Assert.AreEqual("True", Run(image, first, second));
        Assert.AreEqual(twice is null ? null : $"T::M needs K, which overrides {twice} in the assembly with more than one method; that is outside the profile.", Reason(image, first, later));
        Assert.AreEqual(twice is null ? "True" : "TypeLoadException", Run(image, first, later));
    }

    /// <summary>What a method names is asked the same: its variables, its casts, its calls.</summary>
    [TestMethod]
    [DataRow("var b = new Its.Has<Its.Val<string>>(); if (a < -1) b = null; throw new Exception(b.ToString() + b);", "TypeLoadException", DisplayName = "a variable")]
    [DataRow("throw new Exception(new List<Its.Val<string>>().ToString());", "TypeLoadException", DisplayName = "a type argument")]
    [DataRow("throw new Exception(new Its.Has<Its.Val<string>>().ToString());", "TypeLoadException", DisplayName = "a new object")]
    [DataRow("if (new K().F == null) throw new Exception(\"\");", "TypeLoadException", DisplayName = "a field")]
    [DataRow("if (K.G(null)) throw new Exception(\"\");", "True", DisplayName = "a parameter, for which the runtime did not need the type here")]
    public void ATypeThatAMethodNamesHasToMeetTheConstraints(string code, string thrown)
    {
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public class K {{ public List<Its.Val<string>> F; public static bool G(List<Its.Val<string>> a) => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ {code} }} return true; }} }}", references: Changed());

        Assert.IsNull(Reason(image, Changed("struct Val<P>", "struct Val<P> where P : class")), Reason(image, Changed()));
        Assert.AreEqual("T::M needs Its.Val`1, whose type parameter P does not take System.String in Lib.dll; that is outside the profile.", Reason(image, Changed("struct Val<P>", "struct Val<P> where P : struct")));
        Assert.AreEqual(thrown, Run(image, Changed("struct Val<P>", "struct Val<P> where P : struct")));
    }

    /// <summary>A call of a static method loads the type around it, also where the method needs nothing else and the smaller model covers it.</summary>
    [TestMethod]
    public void TheTypeAroundAMethodHasToLoad()
    {
        var image = TestAssemblies.Compile("App", "public class T : Its.I { public int A() => 1; public static bool M(int a) => a > 0; }", references: Changed());
        const string from = "I : IFar { int A(); ";
        using var good = TestAssemblies.Beside(Changed(from, from + "int More() => 1; "));
        using var bad = TestAssemblies.Beside(Changed(from, from + "int More(); "));
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "M")));

        Assert.IsNull(Reason(image, good.Path));
        Assert.IsNotNull(CilExtractor.Extract(image, token, good.Path).Extraction?.Decoding.Method);
        Assert.AreEqual("True", Run(image, Changed(from, from + "int More() => 1; ")));
        Assert.AreEqual("T::M needs T, which has no code for Its.I::More in Lib.dll; that is outside the profile.", Reason(image, bad.Path));
        var (extraction, reason) = CilExtractor.Extract(image, token, bad.Path);
        Assert.IsNull(extraction?.Decoding.Method);
        StringAssert.Contains(reason ?? extraction?.Decoding.Reason, "T, which has no code for Its.I::More in Lib.dll");
        Assert.ThrowsExactly<TypeLoadException>(() => Run(image, Changed(from, from + "int More(); ")));
    }

    /// <summary>A type of a library that a further library keeps from loading.</summary>
    [TestMethod]
    [DataRow("class Thing : Far.I { public int A() => 1; }", "int A(); }", "int A(); int More() => 1; }", "int A(); int More(); }", "which has no code for Far.I::More in Further.dll", DisplayName = "an interface with one more method")]
    [DataRow("class Thing : Far.Mid { }", "int B() => 1;", "int B() => 2;", "int B() => 1; public abstract int More();", "which has no code for Far.Mid::More in Further.dll", DisplayName = "an abstract class with one more method")]
    [DataRow("class Thing : Far.I { int Far.I.A() => 1; }", "int A(); }", "int A(); int B() => 1; }", "long A(); }", "which overrides Far.I::A, no virtual method with these types", "MissingMethodException", DisplayName = "a method with another result")]
    [DataRow("class Thing : Far.I { public int A() => 1; }", "public interface I {", "public partial interface I {", "internal interface I {", "which needs Far.I without access to it", DisplayName = "an interface that is internal now")]
    [DataRow("class Thing : Far.I { public int A() => 1; }", "public interface I { int A(); }", "public interface I { int A(); int B() => 1; }", "public class I { }", "which implements Far.I, no interface or one of too many", DisplayName = "an interface that is a class now")]
    [DataRow("class Thing : Far.Open { public struct In { Kept a; } public In A; }", "protected struct Kept", "protected internal struct Kept", "internal struct Kept", null, DisplayName = "a protected struct that is internal now")]
    [DataRow("class Thing : Far.Open { }", "class Open", "partial class Open", "sealed class Open", "whose base class Far.Open is sealed or none", DisplayName = "a base class that is sealed now")]
    [DataRow("class Thing : System.Collections.Generic.List<Far.Val> { }", "struct Val", "record struct Val", "class Val", null, DisplayName = "a struct that is a class now")]
    [DataRow("class Thing : Far.Open { }", "class Open", "partial class Open", "class Gone", null, DisplayName = "a base class that is gone")]
    [DataRow("class Thing { public Far.Val V; }", "struct Val", "record struct Val", "ref struct Val", "Its.Thing, whose field V holds Far.Val, a ref struct in Further.dll", DisplayName = "a ref struct in a field")]
    [DataRow("class Thing { public static Far.Val V; }", "struct Val", "record struct Val", "ref struct Val", "Its.Thing, whose field V holds Far.Val, a ref struct in Further.dll", DisplayName = "a ref struct in a static field")]
    [DataRow("class Thing { public Wrap<int> W; } public struct Wrap<P> { public Far.Val V; }", "struct Val", "record struct Val", "ref struct Val", "Its.Wrap`1, whose field V holds Far.Val, a ref struct in Further.dll", DisplayName = "a ref struct in a field of a generic struct")]
    [DataRow("class Thing { public static Wrap W; } public struct Wrap { public Far.Val V; }", "struct Val", "record struct Val", "ref struct Val", "Its.Wrap, whose field V holds Far.Val, a ref struct in Further.dll", DisplayName = "a ref struct in a struct in a static field")]
    [DataRow("class Thing : Gen<Far.Val[]> { } public class Gen<P> { }", "struct Val", "record struct Val", "ref struct Val", "Far.Val[], an array of Far.Val, which is a ref struct in Further.dll", DisplayName = "an array of a ref struct in a type argument")]
    [DataRow("class Thing : IGen<Far.Val[,]> { } public interface IGen<P> { }", "struct Val", "record struct Val", "ref struct Val", "Far.Val[,], an array of Far.Val, which is a ref struct in Further.dll", DisplayName = "an array with two dimensions of a ref struct in an interface")]
    [DataRow("class Thing : Up { public override Far.Val[] Of() => null; } public class Up { public virtual object Of() => null; }", "struct Val", "record struct Val", "ref struct Val", "Far.Val[], an array of Far.Val, which is a ref struct in Further.dll", DisplayName = "an array of a ref struct as a result in the place of another one")]
    [DataRow("class Thing { public void Of<Q>() where Q : Kept { } } public class Kept { public Far.Val V; }", "struct Val", "record struct Val", "ref struct Val", "Its.Kept, whose field V holds Far.Val, a ref struct in Further.dll", DisplayName = "a ref struct in the class that a method asks for")]
    [DataRow("class Thing : Far.Cov { public override string C() => null; }", "class Cov { public virtual object C()", "partial class Cov { public virtual object C()", "class Cov { public object C()", "which overrides Far.Cov::C in Further.dll, although one of the two is not virtual", DisplayName = "a method that is not virtual now")]
    [DataRow("class Thing : Far.Cov { public override string C() => null; }", "class Cov { public virtual object C()", "partial class Cov { public virtual object C()", "class Cup { public virtual object C() => null; } public class Cov : Cup { public new object C()", "which overrides Far.Cov::C in Further.dll, although one of the two is not virtual", DisplayName = "a method that is not virtual now and hides one that is")]
    [DataRow("class Thing { public Far.Of<In> V; public struct In { public Far.Of<In> V; } }", "struct Of<P> { ", "struct Of<P> { public static P Any; ", "struct Of<P> { public P Any; ", "Far.Of`1, which holds itself in a field of Its.Thing/In in Lib.dll", DisplayName = "a struct that holds itself behind one of another library")]
    [DataRow("class Thing : Far.Low { public override string D() => null; }", "class Low : Mean", "partial class Low : Mean", "class Low : High", "which overrides Far.Mean::D, although it is no Far.Mean in Further.dll", DisplayName = "a base class that another one no longer has, with the method above both")]
    public void ATypeOfALibraryIsAskedTheSame(string thing, string from, string good, string bad, string? reason, string thrown = "TypeLoadException")
    {
        const string further = "namespace Far { public interface I { int A(); } public abstract class Mid { public virtual int B() => 1; } public class Open { protected struct Kept { } } public struct Val { } public class Cov { public virtual object C() => null; } public struct Of<P> { public int N; } public class High { public virtual object D() => null; } public class Mean : High { public override object D() => null; } public class Low : Mean { } }";
        StringAssert.Contains(further, from);
        byte[] Further(string? to) => TestAssemblies.Compile("Further", to is null ? further : further.Replace(from, to, StringComparison.Ordinal));
        var library = TestAssemblies.Compile("Lib", $"[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")] namespace Its {{ public {thing} }}", references: Further(null));
        var image = TestAssemblies.Compile("App", "using System; public class K : Its.Thing { public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(\"\"); } return true; } }", references: [library, Further(null)]);

        Assert.IsNull(Reason(image, library, Further(good)), Reason(image, library, Further(good)));
        Assert.AreEqual("True", Run(image, library, Further(good)));
        var needed = reason is not null ? (reason.StartsWith("wh", StringComparison.Ordinal) ? "Its.Thing, " : "") + reason : bad.EndsWith("Kept", StringComparison.Ordinal) ? "Its.Thing/In, which needs Far.Open/Kept without access to it" : bad == "class Gone" ? "Open, which Further.dll does not have" : "Far.Val, which is written as another kind of type than it is in Further.dll";
        Assert.AreEqual($"T::M needs {needed}; that is outside the profile.", Reason(image, library, Further(bad)));
        Assert.AreEqual(thrown, Run(image, library, Further(bad)));
    }

    /// <summary>
    /// An interface needs an interface above it as a class does, wherever a method needs it, and none that is a class or a struct in a later version of another library. That one gets another member in its place, too, which changes nothing
    /// for an interface.
    /// </summary>
    [TestMethod]
    [DataRow("throw new Exception(new List<Its.IService>().ToString());", "Its.IService", DisplayName = "a type argument")]
    [DataRow("throw new Exception(new Box<Its.IService>().ToString());", "Its.IService", DisplayName = "a type argument of a class of the DLL")]
    [DataRow("throw new Exception(new List<Its.ILow>().ToString());", "Its.ILow", DisplayName = "an interface below it")]
    [DataRow("throw new Exception(new List<IOwn>().ToString());", "IOwn, a type that may not load", DisplayName = "one of the DLL below it")]
    [DataRow("throw new Exception(new List<Its.Low>().ToString());", "Its.IService", DisplayName = "a class with it as a type argument")]
    [DataRow("throw new Exception(new K().ToString());", "Its.IService", DisplayName = "a class of the DLL with it as a type argument")]
    [DataRow("Its.IService x = null; throw new Exception(x.ToString() + x);", "Its.IService", DisplayName = "a variable")]
    [DataRow("throw new Exception(new Func<Its.IService, int>(b => 1).ToString());", "Its.IService", DisplayName = "a delegate")]
    public void AnInterfaceExtendsOnlyInterfaces(string code, string named)
    {
        static byte[] Further(string type) => TestAssemblies.Compile("Further", $"namespace Far {{ public {type} }}");
        var (before, more) = (Further("interface IBase { }"), Further("interface IBase { int More() => 1; }"));
        var library = TestAssemblies.Compile("Lib", "namespace Its { public interface IService : Far.IBase { } public interface ILow : IService { } public class Low : System.IEquatable<IService> { public bool Equals(IService a) => true; } }", references: before);
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public interface IOwn : Its.IService {{ }} public class Box<P> {{ }} public class K : IEquatable<Its.IService> {{ public bool Equals(Its.IService a) => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ {code} }} return true; }} }}", references: [library, before]);
        var moved = TestAssemblies.Compile("Real", "namespace Far { public class IBase { } }");
        var forwards = TestAssemblies.Compile("Further", "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Far.IBase))]", references: moved);
        var reason = named.Contains(',', StringComparison.Ordinal) ? named : $"{named}, which implements Far.IBase, no interface or one of too many";

        IsAnswered(null, "True", image, library, before);
        IsAnswered(null, "True", image, library, more);
        IsAnswered(reason, "TypeLoadException", image, library, Further("abstract class IBase { }"));
        IsAnswered(reason, "TypeLoadException", image, library, Further("struct IBase { }"));
        IsAnswered(reason, "TypeLoadException", image, library, forwards, moved);
    }

    /// <summary>
    /// Two libraries, each in a version that was compiled against one of the other whose interface had no base interface yet: C# sees no circle, .NET does. Each of them alone does no harm, and neither does a circle by way of type arguments
    /// or of a type nested in the other one.
    /// </summary>
    [TestMethod]
    [DataRow("interface A", "interface B", "interface A : B", "interface B : A", "class K : A", "A", DisplayName = "two interfaces")]
    [DataRow("interface A", "interface B", "interface A : B", "interface B : A", "class K : List<A>", "A", DisplayName = "a type argument")]
    [DataRow("interface A", "interface B", "interface A : B", "interface B : A", "struct K : IOwn", "B", "public interface IOwn : B { } ", DisplayName = "an interface of the DLL below them")]
    [DataRow("interface A<T>", "interface B<T>", "interface A<T> : B<int>", "interface B<T> : A<string>", "class K : A<long>", "A`1", DisplayName = "other type arguments")]
    [DataRow("interface A<T>", "interface B<T>", "interface A<T> : B<T>", "interface B<T> : A<T>", "class K : B<long>", "B`1", DisplayName = "the same type arguments")]
    [DataRow("interface A", "interface B<T>", "interface A : B<A>", "interface B<T> : IEnumerable<A>", "abstract class K : A", null, DisplayName = "type arguments")]
    [DataRow("class A { public interface In { } } public interface C", "interface B", "class A : B { public interface In { } } public interface C", "interface B : A.In", "class K : A", null, DisplayName = "a nested interface")]
    public void NoInterfaceIsAboveItself(string first, string second, string laterFirst, string laterSecond, string type, string? named, string own = "")
    {
        static byte[] Library(string name, string type, params byte[][] references) => TestAssemblies.Compile(name, $"using System.Collections.Generic; public {type} {{ }}", references: references);
        var (la, lb) = (Library("La", first), Library("Lb", second));
        var (laterLa, laterLb) = (Library("La", laterFirst, lb), Library("Lb", laterSecond, la));
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; {own}public {type} {{ public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: [la, lb]);

        IsAnswered(null, "True", image, la, lb);
        IsAnswered(null, "True", image, laterLa, lb);
        IsAnswered(null, "True", image, la, laterLb);
        IsAnswered(named is null ? null : $"{named}, an interface that is above itself", named is null ? "True" : "TypeLoadException", image, laterLa, laterLb);
    }

    /// <summary>The same with the DLL itself as one of the two, and with an interface that moved: the later library has the note where it is now, and that leads back to the interface itself.</summary>
    [TestMethod]
    public void NoInterfaceIsAboveItselfByWayOfTheDllOrANote()
    {
        const string has = "public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new System.Exception(\"\"); } return true; } }";
        var plain = TestAssemblies.Compile("La", "public interface A { }");
        var image = TestAssemblies.Compile("App", "public interface IOwn : A { } public class K : IOwn { " + has, references: plain);
        var later = TestAssemblies.Compile("La", "public interface A : IOwn { }", references: TestAssemblies.Compile("App", "public interface IOwn { }"));
        IsAnswered(null, "True", image, plain);
        IsAnswered("A, an interface that is above itself", "TypeLoadException", image, later);

        var before = TestAssemblies.Compile("La", "public interface Up { } public interface Low : Up { }");
        var moved = TestAssemblies.Compile("Lc", "extern alias La; public interface Up : La::Low { }", references: before);
        var note = TestAssemblies.Compile("La", "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Up))] public interface Low { }", references: TestAssemblies.Compile("Lc", "public interface Up { }"));
        var user = TestAssemblies.Compile("App", "public class K : System.Collections.Generic.List<Up> { " + has, references: before);
        IsAnswered(null, "True", user, before);
        IsAnswered("Up, an interface that is above itself", "TypeLoadException", user, note, moved);
    }

    /// <summary>
    /// A generic base class says once for all type arguments which of its methods stand in the place of those of an interface. One that has the signature only with the type argument of a class below, as <c>Of(int)</c> has for
    /// <c>I&lt;T&gt;.Of(T)</c>, is none of them.
    /// </summary>
    [TestMethod]
    [DataRow("K : Its.A<int> { ", true, DisplayName = "a class below")]
    [DataRow("K : Its.B<int> { ", true, DisplayName = "a class below another one")]
    [DataRow("K : Its.A<int>, Far.I<int> { ", true, DisplayName = "a class that names the interface again")]
    [DataRow("K : Its.A<int> { public override void Of(int a) { } ", false, DisplayName = "a class with a method of its own")]
    public void AMethodWithTheSignatureOnlyForATypeArgumentIsNoneOfAnInterface(string type, bool isRefused)
    {
        static byte[] Further(string member) => TestAssemblies.Compile("Further", $"namespace Far {{ public interface I<T> {{ {member} }} }}");
        var library = TestAssemblies.Compile("Lib", "namespace Its { public abstract class A<T> : Far.I<T> { public virtual void Of(int a) { } } public abstract class B<T> : A<T> { } }", references: Further(""));
        var image = TestAssemblies.Compile("App", $"using System; public class {type} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: [library, Further("")]);

        IsAnswered(null, "True", image, library, Further(""));
        IsAnswered(isRefused ? "K, which has no code for Far.I`1::Of in Further.dll" : null, isRefused ? "TypeLoadException" : "True", image, library, Further("void Of(T a);"));
    }

    /// <summary>A method that is internal in the library can be overridden by a friend, with no less access.</summary>
    [TestMethod]
    [DataRow("protected internal", "internal", true)]
    [DataRow("protected internal", "private protected", true)]
    [DataRow("protected internal", "public", false)]
    [DataRow("internal", "private protected", true)]
    [DataRow("internal", "protected internal", false)]
    [DataRow("private protected", "private protected", true)]
    [DataRow("private protected", "internal", false)]
    [DataRow("private protected", "protected", false)]
    public void AFriendOverridesWithNoLessAccess(string compiled, string later, bool isLoaded)
    {
        const string kept = "protected internal virtual int Kept";
        var image = TestAssemblies.Compile("Friend", $$"""using System; public class K : Its.Mid { {{compiled}} override int Kept() => 1; public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(""); } return true; } }""", references: Changed(kept, compiled + " virtual int Kept"));
        var library = Changed(kept, later + " virtual int Kept");

        Assert.AreEqual(isLoaded ? null : "T::M needs K, which overrides Its.Top::Kept in Lib.dll without the access for that; that is outside the profile.", Reason(image, library));
        Assert.AreEqual(isLoaded ? "True" : "TypeLoadException", Run(image, library));
    }

    /// <summary>A struct that is a ref struct now can still be in a field of a ref struct, and behind an array in any field.</summary>
    [TestMethod]
    public void ARefStructCanHoldAnother()
    {
        const string further = "namespace Far { public struct Val { } }";
        var library = TestAssemblies.Compile("Lib", "public class Thing { public Far.Val[] A; public static Far.Val[] B; public ref struct In { public Far.Val V; } public static In Of(In a) => a; }", references: TestAssemblies.Compile("Further", further));
        var image = TestAssemblies.Compile("App", "using System; public ref struct K { Thing.In a; public static bool Has() => true; } public class H : Thing { public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has() || H.Has()) throw new Exception(\"\"); } return true; } }", references: [library, TestAssemblies.Compile("Further", further)]);
        var later = TestAssemblies.Compile("Further", further.Replace("struct", "ref struct", StringComparison.Ordinal));

        Assert.IsNull(Reason(image, library, later), Reason(image, library, later));
        Assert.AreEqual("True", Run(image, library, later));
    }

    /// <summary>What a type parameter of a method asks for loads with the type. The runtime looks only later at whether it meets what others ask.</summary>
    [TestMethod]
    [DataRow("Its.Arg", null)]
    [DataRow("Its.Top", "Its.Box`1, whose type parameter P does not take R in Lib.dll")]
    public void ATypeParameterOfAMethodIsAskedAsOneOfAType(string asked, string? reason)
    {
        var image = Loading($"public class K {{ static void Of<Q, R>() where Q : Its.Box<R> where R : {asked} {{ }} ");
        var library = Changed("class Box<P>", "class Box<P> where P : IFar");

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>With ever larger type arguments, a struct that holds itself never comes back to the same type.</summary>
    [TestMethod]
    public void AStructThatHoldsItselfWithLargerTypeArgumentsIsRefused()
    {
        var library = TestAssemblies.Compile("Lib", "public struct In<P> { public Of<In<In<P>>> V; }", references: TestAssemblies.Compile("Further", "public struct Of<P> { }"));
        var further = TestAssemblies.Compile("Further", "public struct Of<P> { public P Any; }");
        var image = TestAssemblies.Compile("App", "using System; public class K { In<int> a; public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(\"\"); } return true; } }", references: library);

        Assert.AreEqual("T::M needs In`1, which holds itself in a field of Of`1 in Further.dll; that is outside the profile.", Reason(image, library, further));
        Assert.AreEqual("TypeLoadException", Run(image, library, further));
    }

    /// <summary>The runtime cannot read the constraint of a generic interface behind an array with several dimensions, also with the version the DLL was compiled against.</summary>
    [TestMethod]
    [DataRow("where P : IEnumerable<int[,]>", "List<int[,]>", "IEnumerable`1")]
    [DataRow("where P : IDictionary<List<string[,,]>, int>", "Dictionary<List<string[,,]>, int>", "IDictionary`2")]
    [DataRow("where P : IEnumerable<int[][]>", "List<int[][]>", null)]
    [DataRow("where P : List<int[,]>", "List<int[,]>", null)]
    public void AnArrayInTheConstraintKeepsATypeFromLoading(string constraint, string argument, string? named)
    {
        var library = TestAssemblies.Compile("Lib", $"using System.Collections.Generic; public class G<P> {constraint} {{ }}");
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public class K : G<{argument}> {{ public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: library);

        Assert.AreEqual(named is null ? null : $"T::M needs System.Collections.Generic.{named} as a constraint with an array of several dimensions, which .NET cannot read; that is outside the profile.", Reason(image, library));
        Assert.AreEqual(named is null ? "True" : "BadImageFormatException", Run(image, library));
    }

    /// <summary>In a row, the method and the one in whose place it stands are both virtual, but for a static one of an interface. No compiler writes others.</summary>
    [TestMethod]
    [DataRow("Its.I { int Its.I.A() => 1; ", "Its.I.A", MethodAttributes.Virtual, "K, which overrides Its.I::A in Lib.dll, although one of the two is not virtual")]
    [DataRow("Its.Mid { public override string Went() => null; ", "Went", MethodAttributes.Virtual, "K, which overrides Its.Top::Went in Lib.dll, although one of the two is not virtual")]
    [DataRow("Its.I { int Its.I.A() => 1; ", "Its.I.A", MethodAttributes.CheckAccessOnOverride, null)]
    public void AMethodInThePlaceOfAnotherIsVirtual(string type, string method, MethodAttributes removed, string? reason)
    {
        var image = Loading("public class K : " + type);
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, method)));
        var changed = TestAssemblies.WithMethodFlags(image, token, 0, removed: removed);

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(changed, Changed()));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(changed, Changed()));
    }
}
