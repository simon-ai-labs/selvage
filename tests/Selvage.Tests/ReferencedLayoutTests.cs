using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Selvage.Tests;

/// <summary>Types that a later version of a library makes too large, gives a layout .NET does not take, or that start its module initializer. As in the other cases, .NET is asked, too.</summary>
public sealed partial class ReferencedAssembliesTests
{
    private const string Layout = "System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.";
    private const string At = "System.Runtime.InteropServices.FieldOffset";
    private const string Inline = "System.Runtime.CompilerServices.InlineArray";
    private const string Node = "public struct Node { public int N; }";
    private const string High = "public class High : Low { }";

    [TestMethod]
    [DataRow("class K : Its.Has<Its.Node[]> { ", Node, "[" + Layout + "Sequential, Size = 100000)] " + Node, "Its.Node, which may be too large to load", DisplayName = "an array with entries that are too large")]
    [DataRow("struct G { Its.Node a, b, c; } public class K : Its.Has<G[]> { ", Node, "[" + Layout + "Sequential, Size = 30000)] " + Node, "G, which may be too large to load", DisplayName = "a struct of the DLL with three that fit")]
    [DataRow("class K : Its.Has<(Its.Node, Its.Node, Its.Node)[]> { ", Node, "[" + Layout + "Sequential, Size = 30000)] " + Node, "System.ValueTuple`3, which may be too large to load", DisplayName = "a tuple with three that fit")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Inline + "(300000000)] " + Node, "Its.Node, which may be too large to load", DisplayName = "an inline array that is too long")]
    [DataRow("class K { static Its.Node a; ", Node, "[" + Inline + "(300000000)] " + Node, "Its.Node, which may be too large to load", DisplayName = "the same in a static field")]
    [DataRow("class K { Its.Node a, b; ", Node, "[" + Layout + "Sequential, Size = 1000000000)] " + Node, "Its.Node, which may be too large to load", DisplayName = "two large structs in fields")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(int.MaxValue)] public int N; }", "Its.Node, which may be too large to load", DisplayName = "a field far behind")]
    [DataRow("class K : Its.High { public int a; ", High, "[" + Layout + "Sequential, Size = 200000000)] public class High { public int N; }", "Its.High, which may be too large to load", DisplayName = "a large base class")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public string S; [" + At + "(4)] public int N; }", "Its.Node, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "a number on an object")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public System.Guid G; [" + At + "(8)] public object O; }", "Its.Node, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "an object on the last bytes of a Guid")]
    [DataRow("class K { Its.Node a; ", Node, "public struct Two { public int A; public string S; } [" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public Two T; [" + At + "(8)] public object O; }", "Its.Node, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "an object on the number behind the object of a struct")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(4)] public string S; }", "Its.Node, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "an object beside its place")]
    [DataRow("class K : Its.High { ", High, "[" + Layout + "Explicit)] public class High { [" + At + "(0)] public int[] S; [" + At + "(0)] public byte N; }", "Its.High, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "the same in a class")]
    [DataRow("class K : Its.High { ", High, "[" + Layout + "Sequential)] public class Over { public int N; } [" + Layout + "Explicit)] public class High : Over { [" + At + "(0)] public string S; }", "Its.High, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "an object behind the fields of a base class")]
    [DataRow("class K : Its.High { ", High, "[" + Layout + "Sequential, Size = 4)] public class Over { } [" + Layout + "Explicit)] public class High : Over { [" + At + "(0)] public string S; }", "Its.High, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "an object behind the size of a base class")]
    [DataRow("class K { static Func<int> a; Its.Node b; ", Node, "[" + Inline + "(int.MaxValue)] public struct Node { public Large N; } [" + Layout + "Sequential, Size = int.MaxValue)] public struct Large { }", "Its.Large, which may be too large to load", DisplayName = "a long inline array of large entries")]
    [DataRow("class K { Its.Node a; ", Node, "public struct Two { public string S; public int N; } [" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public Two T; [" + At + "(0)] public int N; }", "Its.Node, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "a number on a struct with an object")]
    [DataRow("class K { static Action<Its.High> a; Its.Node b; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public System.ArraySegment<int> T; [" + At + "(8)] public System.IntPtr N; [" + At + "(0)] public System.IntPtr O; }", "Its.Node, whose fields lie on an object or beside its place in Lib.dll", DisplayName = "a number on a struct of .NET with an object")]
    public void ATypeThatALaterVersionLaysOutWrongIsRefused(string type, string from, string to, string reason)
    {
        IsNotLoaded(Loading("public " + type), Changed(from, to), reason);
    }

    /// <summary>The neighbours.</summary>
    [TestMethod]
    [DataRow("class K : Its.Has<Its.Node[]> { ", Node, "[" + Layout + "Sequential, Size = 30000)] " + Node, DisplayName = "an array with large entries")]
    [DataRow("class K : Its.Has<(Its.Node, Its.Node)[]> { ", Node, "[" + Layout + "Sequential, Size = 15000)] " + Node, DisplayName = "a tuple with two large ones")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Inline + "(700)] public struct Node { public System.Guid N; }", DisplayName = "an inline array")]
    [DataRow("class K { Its.Node a; ", Node, "public struct Ten { public System.DateTime? A, B, C, D, E, F, G, H, I, J; } public struct Node { public Ten A, B, C, D, E, F, G, H, I, J; }", DisplayName = "a struct with many others")]
    [DataRow("class K : Its.High { ", High, "[" + Layout + "Sequential, Size = 900000)] public class High { public int N; }", DisplayName = "a large object")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public System.Guid G; [" + At + "(16)] public object O; }", DisplayName = "an object behind a Guid")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public decimal D; [" + At + "(16)] public object O; [" + At + "(24)] public System.DateTimeOffset T; [" + At + "(40)] public object P; }", DisplayName = "objects behind a decimal and a date")]
    [DataRow("class K { Its.Node a; ", Node, "public struct Two { public int A, B; } [" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public Two G; [" + At + "(8)] public object O; [" + At + "(16)] public (int, int) H; [" + At + "(24)] public object P; [" + At + "(32)] public System.TimeSpan? T; [" + At + "(48)] public object Q; }", DisplayName = "objects behind two numbers, a tuple and a value that can be null")]
    [DataRow("class K { Its.Node a; ", Node, "public struct Three { public byte A, B, C; } [" + Inline + "(5000)] public struct Many { public Three N; } [" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public Many M; [" + At + "(15000)] public object O; }", DisplayName = "an object behind 5000 times three bytes")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Sequential, Pack = 1)] public struct Packed { public byte A; public long B; } [" + Layout + "Sequential, Size = 9)] public struct Sized { public long A; } [" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public Packed P; [" + At + "(9)] public byte B; [" + At + "(16)] public object O; [" + At + "(24)] public Sized S; [" + At + "(33)] public byte C; [" + At + "(40)] public object Q; }", DisplayName = "numbers right behind a struct with a packing and one with a size")]
    [DataRow("class K { Its.Node a; ", Node, "[" + Layout + "Auto)] public struct Sorted { public byte A; public long B; public byte C; public int D; } [" + Layout + "Explicit)] public struct Node { [" + At + "(0)] public Sorted S; [" + At + "(16)] public object O; }", DisplayName = "an object behind a struct that the runtime sorts")]
    [DataRow("class K { Its.Node a; ", Node, "public enum Two : byte { A } [" + Layout + "Explicit)] public unsafe struct Node { [" + At + "(0)] public System.Guid G; [" + At + "(1)] public Two E; [" + At + "(2)] public decimal D; [" + At + "(3)] public void* P; [" + At + "(4)] public delegate*<int> F; [" + At + "(5)] public bool B; }", DisplayName = "numbers and addresses that lie on each other")]
    [DataRow("class K { Its.Node a; ", Node, "public enum Two : byte { A } [" + Layout + "Explicit)] public struct Node { [" + At + "(8)] public string S; [" + At + "(8)] public int[] O; [" + At + "(7)] public Two E; [" + At + "(16)] public System.DateTime D; [" + At + "(0)] public int N; [" + At + "(24)] public System.ArraySegment<int> T; [" + At + "(24)] public System.ArraySegment<int> U; }", DisplayName = "objects with places of their own")]
    [DataRow("class K : Its.High { ", High, "[" + Layout + "Explicit)] public class Over { } [" + Layout + "Explicit)] public class High : Over { [" + At + "(0)] public string S; [" + At + "(8)] public int N; static string T; }", DisplayName = "a class whose base class has no field")]
    public void ATypeThatALaterVersionLaysOutWellIsAccepted(string type, string from, string to)
    {
        var (image, library) = (Loading("public " + type), Changed(from, to));

        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>The size of a struct is the one it has for the runtime, or a larger one: an inline array of it may take 32 000 bytes and not one entry more.</summary>
    [TestMethod]
    [DataRow("struct Of { }", 1, 1)]
    [DataRow("struct Of { public byte A; public long B; public short C; }", 24, 24)]
    [DataRow("[Sequential, Pack = 2)] struct Of { public byte A; public long B; public byte C; }", 12, 12)]
    [DataRow("[Sequential, Size = 12)] struct Of { public int A; }", 12, 12)]
    [DataRow("struct Of { public Odd A; public byte B; } [Sequential, Size = 13)] public struct Odd { public long A; }", 16, 16)]
    [DataRow("[Auto)] struct Of { public byte A; public long B; public short C; }", 16, 16)]
    [DataRow("[Auto)] struct Of { public byte A, B, C; }", 4, 4)]
    [DataRow("[Auto)] struct Of { public (byte, byte, byte) A; public (byte, short, byte) B; public byte C; }", 16, 16)]
    [DataRow("struct Of { public byte A; public string B; public System.DayOfWeek C; }", 16, 16)]
    [DataRow("struct Of { public byte A; public (string, byte) B; public byte C; }", 24, 24)]
    [DataRow("[Explicit, Size = 12)] struct Of { [" + At + "(0)] public string A; }", 16, 16)]
    [DataRow("[Explicit)] struct Of { [" + At + "(1)] public int A; [" + At + "(0)] public long B; }", 8, 8)]
    [DataRow("struct Of { public byte A; public decimal B; public System.Guid C; }", 40, 40)]
    [DataRow("struct Of { public byte A; public System.Int128 B; }", 32, 32)]
    [DataRow("struct Of { public byte A; public System.Runtime.Intrinsics.Vector256<int> B; }", 64, 64)]
    [DataRow("struct Of { public byte A; public System.Range B; }", 12, 16)]
    [DataRow("struct Of { public System.Numerics.Vector<int> A; }", null, 256)]
    [DataRow("unsafe struct Of { public byte A; public int* B; public delegate*<void> C; }", 24, 24)]
    public void TheSizeOfAStructIsNoneTooSmall(string of, int? bytes, int counted)
    {
        byte[] Library(int entries) => Changed(Node, $"[{Inline}({entries})] public struct Node {{ public Of N; }} {of.Replace("[Auto", $"[{Layout}Auto", StringComparison.Ordinal).Replace("[Sequential", $"[{Layout}Sequential", StringComparison.Ordinal).Replace("[Explicit", $"[{Layout}Explicit", StringComparison.Ordinal).Replace("struct Of", "public struct Of", StringComparison.Ordinal).Replace("unsafe public", "public unsafe", StringComparison.Ordinal)}");
        var image = Loading("public class K { Its.Node a; ");
        var most = Library(32_000 / counted);
        var entry = new AssemblyLoadContext("sizes", isCollectible: false).LoadFromStream(new MemoryStream(most)).GetType("Its.Of")!;
        var real = (int)typeof(Unsafe).GetMethod("SizeOf")!.MakeGenericMethod(entry).Invoke(null, null)!;

        Assert.AreEqual(bytes ?? real, real);
        Assert.IsLessThanOrEqualTo(counted, real);
        Assert.IsNull(Reason(image, most), Reason(image, most));
        Assert.AreEqual("T::M needs Its.Node, which may be too large to load; that is outside the profile.", Reason(image, Library((32_000 / counted) + 1)));
    }

    /// <summary>
    /// The end of a struct and the boundary it starts at decide where an object can be behind it. In the last pair it is a <c>ref struct</c> with an object, which the runtime sorts as well.
    /// </summary>
    [TestMethod]
    [DataRow("[" + Layout + "Auto)] public struct Of { public System.Runtime.Intrinsics.Vector256<int> V; public One I; } public struct One { public long L; }", "", 40, 64, DisplayName = "a sorted struct with a large boundary")]
    [DataRow("public struct Of { public byte B; public Own X; public One Y; } public struct One { public int N; } [" + Layout + "Explicit, Pack = 1)] public struct Own { [" + At + "(0)] public object O; [" + At + "(8)] public byte B; }", "", 24, 32, DisplayName = "a packed struct with an object")]
    [DataRow("[" + Layout + "Sequential, Pack = 1)] public ref struct Of { public object O; public System.Int128 I; }", "ref ", 24, 32, DisplayName = "a packed ref struct with an object")]
    public void AnObjectIsBehindTheEndOfTheStructBeforeIt(string of, string isRef, int inside, int behind)
    {
        byte[] Library(int at) => Changed(Node, $"{of} [{Layout}Explicit)] public {isRef}struct Node {{ [{At}(0)] public Of X; [{At}({at})] public object Y; }}");
        var image = TestAssemblies.Compile("App", $"using System; public {isRef}struct K {{ Its.Node a; public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: Library(behind));

        IsAnswered("Its.Node, whose fields lie on an object or beside its place in Lib.dll", "TypeLoadException", image, Library(inside));
        IsAnswered(null, "True", image, Library(behind));
    }

    /// <summary>With two of these attributes .NET 11.0.1 takes the first one. That is refused here, although it works: only a library that declares the attribute itself can write it twice.</summary>
    [TestMethod]
    [DataRow("[" + Inline + "(2)][" + Inline + "(30000)]", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there", "True")]
    [DataRow("[" + Inline + "(300000000)][" + Inline + "(2)]", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there", "TypeLoadException")]
    [DataRow("[" + Inline + "(2)]", null, "True")]
    public void AnInlineArrayHasOneLength(string attributes, string? reason, string runs)
    {
        var library = TestAssemblies.Compile("Lib", Base.Replace(Node, $"{attributes} public struct Node {{ public int N; }}", StringComparison.Ordinal)
            + " namespace System.Runtime.CompilerServices { [System.AttributeUsage(System.AttributeTargets.Struct, AllowMultiple = true)] public class InlineArrayAttribute(int a) : System.Attribute { } }");

        IsAnswered(reason, runs, Loading("public class K { Its.Node a; "), library);
    }

    /// <summary>The runtime goes by the name of the attribute, also if the library declares it itself, and C# has no rule for that one: for the length 0, for two fields, and for one with a place.</summary>
    [TestMethod]
    [DataRow("0L", "public int N;", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there")]
    [DataRow("2L", "public int N, O;", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there")]
    [DataRow("2L)][" + Layout + "Explicit", "[" + At + "(0)] public int N;", "Its.Node, whose fields have a layout in Lib.dll that .NET does not take there")]
    [DataRow("2L)][" + Layout + "Sequential", "public int N;", null)]
    [DataRow("2L", "public int N;", null)]
    public void AnInlineArrayHasOneFieldAndALength(string length, string fields, string? reason)
    {
        var library = TestAssemblies.Compile("Lib", Base.Replace(Node, $"[{Inline}({length})] public struct Node {{ {fields} }}", StringComparison.Ordinal)
            + " namespace System.Runtime.CompilerServices { public class InlineArrayAttribute(long a) : System.Attribute { } }");
        var image = Loading("public class K { Its.Node a; ");

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, library));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, library));
    }

    /// <summary>The runtime counts at most 65 535 fields or methods. Here a class with its base classes has 10 000 members at most, all of them counted: next to the fields the two methods of K and two constructors above.</summary>
    [TestMethod]
    [DataRow(9_996, null, "True")]
    [DataRow(9_997, "K, which has too many members", "True")]
    [DataRow(70_000, "K, which has too many members", "TypeLoadException")]
    public void ATypeHasOnlySoManyMembers(int fields, string? reason, string runs)
    {
        var (image, library) = (Loading("public class K : Its.High { "), Changed(High, $"public class High : Low {{ public int {string.Join(", ", Enumerable.Range(0, fields).Select(i => $"F{i}"))}; }}"));

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, library));
        Assert.AreEqual(runs, Run(image, library));
    }

    /// <summary>
    /// Structs in fields of each other, static ones too, are loaded one inside the other. With 3000 of them the stack of .NET 11.0.1 ended (code 134, tried by hand in a process of its own), 300 it loaded.
    /// </summary>
    [TestMethod]
    [DataRow("", 99, null)]
    [DataRow("", 100, "S0")]
    [DataRow("static", 199, null)]
    [DataRow("static", 200, "S0")]
    public void StructsHoldOnlySoManyOthers(string isStatic, int others, string? named)
    {
        var chain = string.Concat(Enumerable.Range(0, others).Select(i => $"public struct S{i} {{ {isStatic} S{i + 1} a; }} "));
        var (image, library) = (Loading("public class K : Its.High { "), Changed(High, $"public class High : Low {{ {isStatic} S0 a; }} {chain} public struct S{others} {{ }}"));

        Assert.AreEqual(named is null ? null : $"T::M needs Its.{named}, which belongs to a chain of more than {(isStatic.Length > 0 ? "200 structs or interfaces" : "100 structs")}; that is outside the profile.", Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>
    /// The longest way counts, whatever is loaded first: here the class names structs from the middle of the chain, too. .NET 11.0.1 loaded 2000 of them like that and ended with code 134 for 3000 (tried by hand in a process of its own).
    /// Structs that need each other all count.
    /// </summary>
    [TestMethod]
    [DataRow("S0 F0; static S50 F50; static S100 F100; static S150 F150;", 199, "", null)]
    [DataRow("S0 F0; static S50 F50; static S100 F100; static S150 F150;", 200, "", "S0")]
    [DataRow("S0 F0; static S90 F90; static S180 F180; static S270 F270;", 300, "", "S100")]
    [DataRow("S0 F0;", 199, "static S0 a;", null)]
    [DataRow("S0 F0;", 200, "static S0 a;", "S0")]
    public void AChainOfStructsCountsFromItsFirstOne(string fields, int others, string last, string? named)
    {
        var chain = string.Concat(Enumerable.Range(0, others).Select(i => $"public struct S{i} {{ static S{i + 1} a; }} "));
        var (image, library) = (Loading("public class K : Its.High { "), Changed(High, $"public class High : Low {{ static {fields} }} {chain} public struct S{others} {{ {last} }}"));

        Assert.AreEqual(named is null ? null : $"T::M needs Its.{named}, which belongs to a chain of more than 200 structs or interfaces; that is outside the profile.", Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>
    /// Interfaces that extend each other are loaded one inside the other as well. .NET 11.0.1 loaded 465 of them on a stack of 1 MB, and ended with code 134 for 480 (tried by hand in a process of its own). They count together with
    /// structs: in the last two rows with 100, and the generic interface between them.
    /// </summary>
    [TestMethod]
    [DataRow(199, 0, null)]
    [DataRow(200, 0, "I0")]
    [DataRow(98, 100, null)]
    [DataRow(99, 100, "I0")]
    public void InterfacesExtendOnlySoManyOthers(int others, int structs, string? named)
    {
        var chain = string.Concat(Enumerable.Range(0, others).Select(i => $"public interface I{i} : I{i + 1} {{ }} "));
        var held = string.Concat(Enumerable.Range(0, structs).Select(i => $"public struct S{i} {{ {(i + 1 < structs ? $"static S{i + 1} a;" : "")} }} "));
        var (image, library) = (Loading("public class K : Its.High { "), Changed(High, $"public class High : Low, I0 {{ }} {chain} public interface I{others} {(structs > 0 ? ": IOld<S0>" : "")} {{ }} {held}"));

        Assert.AreEqual(named is null ? null : $"T::M needs Its.{named}, which belongs to a chain of more than 200 structs or interfaces; that is outside the profile.", Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>
    /// The class in a type argument is loaded inside of the type with the argument. .NET 11.0.1 loaded 20 000 of them on a stack of 8 MB, and ended with code 134 for 3000 on one of 1 MB (tried by hand in a process of its own).
    /// Here a link counts for two types. The second row starts with a class whose way is known already, because the other one leads there.
    /// </summary>
    [TestMethod]
    [DataRow(498, 499, "K", null)]
    [DataRow(499, 499, "K", "C499")]
    [DataRow(500, 300, "Q", "Has`1")]
    public void TypesNeedOnlySoManyOthersInARow(int others, int low, string first, string? named)
    {
        var chain = string.Concat(Enumerable.Range(0, others).Select(i => $"public class C{i} : Has<C{i + 1}> {{ }} "));
        var library = Changed("public class Low { } " + High, $"public class Low{(low < others ? $" : C{low}" : "")} {{ }} public class High : C0 {{ }} {chain} public class C{others} {{ }}");
        var image = TestAssemblies.Compile("App", $"using System; public class K : Its.High {{ public static bool Has() => true; }} public class Q : Its.Low {{ public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if ({first}.Has()) if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: Changed());

        Assert.AreEqual(named is null ? null : $"T::M needs Its.{named}, which belongs to a chain of more than 1000 types; that is outside the profile.", Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>One generic type with many arguments is no type that needs itself with larger ones, also if the last argument is larger than all before.</summary>
    [TestMethod]
    [DataRow("public class C120 { }")]
    [DataRow("public class C120 : Has<System.Collections.Generic.List<int>> { }")]
    public void ALongWayThroughTypeArgumentsIsAccepted(string last)
    {
        var chain = string.Concat(Enumerable.Range(0, 120).Select(i => $"public class C{i} : Has<C{i + 1}> {{ }} "));
        var (image, library) = (Loading("public class K : Its.High { "), Changed(High, $"public class High : C0 {{ }} {chain} {last}"));

        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>
    /// The module initializer of a library runs before the first method that has to do with one of its classes, and an exception there ends every call. What it does is not looked at, and neither is what the type is there for:
    /// as a parameter, an interface or in a field it runs none.
    /// </summary>
    [TestMethod]
    [DataRow("class K : Its.High { ", "if (K.Has()) throw new Exception(\"\");", "Its.High", "TypeInitializationException", DisplayName = "a base class")]
    [DataRow("class K : List<Its.High> { ", "if (K.Has()) throw new Exception(\"\");", "Its.High", "TypeInitializationException", DisplayName = "a type argument of a base class")]
    [DataRow("class K { ", "throw new Exception(Its.Called.Text());", "Its.Called", "TypeInitializationException", DisplayName = "a method that no call comes to")]
    [DataRow("class K : Its.IFar { ", "if (K.Has()) throw new Exception(\"\");", "Its.IFar", "True", DisplayName = "an interface")]
    [DataRow("class K { Its.Node a; ", "if (K.Has()) throw new Exception(\"\");", "Its.Node", "True", DisplayName = "a struct in a field")]
    [DataRow("class K { Its.High a; ", "if (K.Has()) throw new Exception(\"\");", null, "True", DisplayName = "no type of the library")]
    public void TheModuleInitializerOfALibraryCanThrow(string type, string body, string? named, string runs)
    {
        const string called = "public class Called { public static string Text() => null; ";
        var before = TestAssemblies.Compile("Lib", Base.Replace(High, High + called + "}", StringComparison.Ordinal));
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public {type} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ {body} }} return true; }} }}", references: before);
        byte[] With(string code) => TestAssemblies.Compile("Lib", Base.Replace(High, High + called + $"[System.Runtime.CompilerServices.ModuleInitializer] internal static void First() {{ {code} }} }}", StringComparison.Ordinal));
        var reason = named is null ? null : $"T::M needs {named} in Lib.dll, which has a module initializer; it can run before the method and throw; that is outside the profile.";

        Assert.IsNull(Reason(image, before), Reason(image, before));
        Assert.AreEqual(reason, Reason(image, With("throw new System.Exception();")));
        Assert.AreEqual(runs, Run(image, With("throw new System.Exception();")));
        Assert.AreEqual(reason, Reason(image, With("")));
        Assert.AreEqual("True", Run(image, With("")));
    }

    /// <summary>The same for a further library that only the one next to the DLL knows, with a class behind its base class.</summary>
    [TestMethod]
    [DataRow("[System.Runtime.CompilerServices.ModuleInitializer] internal static void First() => throw new System.Exception();", "T::M needs Up in Far.dll, which has a module initializer; it can run before the method and throw; that is outside the profile.", "TypeInitializationException")]
    [DataRow("static Up() => throw new System.Exception();", null, "True")]
    public void TheModuleInitializerOfAFurtherLibraryCanThrow(string code, string? reason, string runs)
    {
        var library = TestAssemblies.Compile("Lib", Base.Replace(High, "public class High : Up { }", StringComparison.Ordinal), references: TestAssemblies.Compile("Far", "public class Up { }"));
        var image = TestAssemblies.Compile("App", "using System; public class K : Its.High { public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(\"\"); } return true; } }", references: [library, TestAssemblies.Compile("Far", "public class Up { }")]);
        var far = TestAssemblies.Compile("Far", $"public class Up {{ {code} }}");

        Assert.AreEqual(reason, Reason(image, library, far));
        Assert.AreEqual(runs, Run(image, library, far));
    }

    /// <summary>The class of an object in a field is loaded when somebody makes one, so it can be gone. The struct of a value cannot.</summary>
    [TestMethod]
    [DataRow("struct Node { public Gone A; public Gone[] B; public System.Collections.Generic.List<Gone> C; }", null)]
    [DataRow("struct Node { public System.ArraySegment<Gone> A; }", "Gone, which Far.dll does not have")]
    public void TheClassOfAnObjectInAFieldCanBeGone(string type, string? reason)
    {
        var library = TestAssemblies.Compile("Lib", Base.Replace("struct Node { public int N; }", type, StringComparison.Ordinal), references: TestAssemblies.Compile("Far", "public class Gone { }"));
        var (image, far) = (Loading("public class K { Its.Node a; "), TestAssemblies.Compile("Far", "public class Other { }"));

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason}; that is outside the profile.", Reason(image, library, far));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, library, far));
    }

    /// <summary>Flags of a method that contradict each other, its body or its type; no compiler writes them.</summary>
    [TestMethod]
    [DataRow("Top", "A", (MethodAttributes)0, MethodAttributes.Virtual | MethodAttributes.NewSlot, "is abstract and has a body, is not virtual or is in a class that is not abstract", DisplayName = "abstract and not virtual")]
    [DataRow("Top", "Kept", MethodAttributes.Abstract, (MethodAttributes)0, "is abstract and has a body, is not virtual or is in a class that is not abstract", DisplayName = "abstract with a body")]
    [DataRow("Top", ".ctor", MethodAttributes.Virtual, (MethodAttributes)0, "is a constructor with the flags or the signature of another method", DisplayName = "a virtual constructor")]
    [DataRow("High", "S", MethodAttributes.Virtual, (MethodAttributes)0, "is virtual and also static or native", DisplayName = "a static virtual method in a class")]
    [DataRow("High", "D", MethodAttributes.Virtual, (MethodAttributes)0, "is virtual and also static or native", DisplayName = "a static virtual native method")]
    [DataRow("Top", "Kept", MethodAttributes.PinvokeImpl, (MethodAttributes)0, "is virtual and also static or native", DisplayName = "a virtual native method")]
    [DataRow("High", "S", MethodAttributes.Final, (MethodAttributes)0, null, DisplayName = "a static method with a flag that says nothing there")]
    public void AMethodWhoseFlagsContradictEachOtherIsRefused(string type, string method, MethodAttributes added, MethodAttributes removed, string? reason)
    {
        var library = Changed(High, "public class High : Low { public static void S() { } [System.Runtime.InteropServices.DllImport(\"x\")] public static extern void D(); }");
        using var pe = new PEReader(new MemoryStream(library, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetMethodDefinition(m) is var row && md.StringComparer.Equals(row.Name, method) && md.StringComparer.Equals(md.GetTypeDefinition(row.GetDeclaringType()).Name, type)));
        var changed = TestAssemblies.WithMethodFlags(library, token, 0, added, removed);
        var image = Loading($"public abstract class K : Its.{type} {{ ");

        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual(reason is null ? null : $"T::M needs Its.{type}, whose {method} {reason} in Lib.dll, as no compiler writes it; that is outside the profile.", Reason(image, changed));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, changed));
    }

    /// <summary>A generic type has no native method. C# refuses to compile one, so an internal one gets the flag here.</summary>
    [TestMethod]
    [DataRow("Box<P> {", "Its.Box`1")]
    [DataRow("Top {", null)]
    public void AGenericTypeHasNoNativeMethod(string type, string? named)
    {
        var library = Changed($"class {type}", $"class {type} [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)] public static extern void Native();");
        using var pe = new PEReader(new MemoryStream(library, writable: false));
        var md = pe.GetMetadataReader();
        var changed = TestAssemblies.WithMethodFlags(library, MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "Native"))), MethodImplAttributes.PreserveSig, MethodAttributes.PinvokeImpl);
        var image = Loading($"public abstract class K : Its.{(named is null ? "Top" : "Box<int>")} {{ ");

        Assert.AreEqual(named is null ? null : $"T::M needs {named}, whose Native has flags in Lib.dll that .NET does not take there; that is outside the profile.", Reason(image, changed));
        Assert.AreEqual(named is null ? "True" : "TypeLoadException", Run(image, changed));
    }

    /// <summary>No type with type parameters is one of COM here. .NET takes a class like that nowhere; an interface it took on Linux, so that one is refused although it works.</summary>
    [TestMethod]
    [DataRow("interface IAny { int Any<P>(); }", "class K : Its.IAny { public int Any<P>() => 1; ", "Its.IAny, whose Any", "True")]
    [DataRow("interface IOf<P> { int Of(P a); }", "class K : Its.IOf<int> { public int Of(int a) => 1; ", "Its.IOf`1, whose Of", "True")]
    [DataRow("interface IOf { int Of(int a); }", "class K : Its.IOf { public int Of(int a) => 1; ", null, "True")]
    [DataRow("class Com<P> { }", "class K : List<Its.Com<int>> { ", "Its.Com`1, whose .ctor", "TypeLoadException")]
    public void AGenericTypeIsNoneOfCom(string declared, string type, string? named, string runs)
    {
        byte[] Library(string before) => TestAssemblies.Compile("Lib", $"namespace Its {{ {before} public {declared} }}");
        var library = Library("[System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid(\"00000000-0000-0000-0000-000000000002\")]");
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public {type} public static bool Has() => true; }} public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (K.Has()) throw new Exception(\"\"); }} return true; }} }}", references: library);

        Assert.IsNull(Reason(image, Library("")), Reason(image, Library("")));
        Assert.AreEqual(named is null ? null : $"T::M needs {named} has flags in Lib.dll that .NET does not take there; that is outside the profile.", Reason(image, library));
        Assert.AreEqual(runs, Run(image, library));
    }

    /// <summary>A reference is an address inside an object that the garbage collector follows, and the runtime asks the same of its place.</summary>
    [TestMethod]
    [DataRow("(0)] public ref int A; [" + At + "(0)] public int B;", false)]
    [DataRow("(0)] public ref int A; [" + At + "(0)] public object B;", false)]
    [DataRow("(4)] public ref int A;", false)]
    [DataRow("(0)] public ref int A; [" + At + "(0)] public ref byte B; [" + At + "(8)] public int C;", true)]
    [DataRow("(0)] public In A; [" + At + "(24)] public object B; public ref struct In { public byte A; public ref int B; public string C; }", true)]
    [DataRow("(0)] public In A; [" + At + "(16)] public object B; public ref struct In { public byte A; public ref int B; public byte C; }", false)]
    public void AReferenceHasAPlaceOfItsOwn(string fields, bool isAccepted)
    {
        var before = Changed(Node, "public ref struct Node { public int N; }");
        var library = Changed(Node, $"[{Layout}Explicit)] public ref struct Node {{ [{At}{fields} }}");
        var image = TestAssemblies.Compile("App", "using System; public ref struct K { Its.Node a; public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(\"\"); } return true; } }", references: before);

        Assert.IsNull(Reason(image, before), Reason(image, before));
        Assert.AreEqual(isAccepted ? null : "T::M needs Its.Node, whose fields lie on an object or beside its place in Lib.dll; that is outside the profile.", Reason(image, library));
        Assert.AreEqual(isAccepted ? "True" : "TypeLoadException", Run(image, library));
    }

    /// <summary>A type of COM has no code. C# refuses to compile one with a body.</summary>
    [TestMethod]
    [DataRow("", null)]
    [DataRow("int Text() => 1;", "T::M needs Its.ICom, whose Text has a body in a type of COM in Lib.dll, as no compiler writes it; that is outside the profile.")]
    public void ATypeOfComHasNoCode(string body, string? reason)
    {
        var library = Changed(High, $"{High} public interface ICom {{ {body} }}");
        var changed = TestAssemblies.WithTypeFlag(library, "ICom", TypeAttributes.Import);
        var image = TestAssemblies.Compile("App", "using System; public class K : Its.ICom { public static bool Has() => true; } public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new Exception(\"\"); } return true; } }", references: library);

        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual(reason, Reason(image, changed));
        Assert.AreEqual(reason is null ? "True" : "TypeLoadException", Run(image, changed));
    }
}
