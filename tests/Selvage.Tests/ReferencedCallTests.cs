namespace Selvage.Tests;

/// <summary>Methods of a library that are there and that .NET cannot call, or for which it needs something already when it compiles the call. As in the other cases, .NET is asked, too.</summary>
public sealed partial class ReferencedAssembliesTests
{
    private const string Named = "using System; using System.Runtime.CompilerServices; using System.Runtime.InteropServices; ";
    private const string Import = "[DllImport(\"selvage-has-no-such-library\")] ";
    private const string WithoutTransition = "[SuppressGCTransition] " + Import;
    private const string AsConvention = "[UnmanagedCallConv(CallConvs = new[] { typeof(CallConvSuppressGCTransition) })] " + Import;
    private const string Early = "has a native method with SuppressGCTransition, for which .NET looks before the call";
    private const string Asked = "if (Its.L.F(a) > 0) throw new Exception(\"\"); throw new Exception();";

    /// <param name="isOptimized">Whether .NET optimizes the method at its first call. Otherwise it does so later, and no short method becomes a part of it in this one.</param>
    private static byte[] Caller(string body, bool isOptimized, string types, params byte[][] references)
        => TestAssemblies.Compile("App", $"{Named} {types} public static class T {{ {(isOptimized ? "[MethodImpl(MethodImplOptions.AggressiveOptimization)] " : "")}public static bool M(int a) {{ if (a < 0) {{ {body} }} return true; }} }}", references: references);

    private static byte[] Called(string members, string name = "Lib", params byte[][] references) => TestAssemblies.Compile(name, $"{Named} namespace {(name == "Lib" ? "Its" : name)} {{ public class L {{ {members} }} }}", references: references);

    /// <summary>C# compiles a call with <c>__arglist</c>; .NET has it only on Windows. A type that only declares such a method loads.</summary>
    [TestMethod]
    [DataRow("public static string F(__arglist) => null;", "throw new Exception(Its.L.F(__arglist()));", "Its.L::F", DisplayName = "a static method")]
    [DataRow("public string F(__arglist) => null;", "Its.L x = null; throw new Exception(x.F(__arglist()));", "Its.L::F", DisplayName = "a method of an object")]
    [DataRow("public L(__arglist) { }", "throw new Exception(new Its.L(__arglist()).ToString());", "Its.L::.ctor", DisplayName = "a constructor")]
    [DataRow("public static string F(__arglist) => null; public static string F() => null;", "throw new Exception(Its.L.F());", null, DisplayName = "another method with the name")]
    [DataRow("public static string F() => G(__arglist()); static string G(__arglist) => null;", "throw new Exception(Its.L.F());", null, DisplayName = "a method that calls one")]
    [DataRow("public virtual string F(__arglist) => null; public static string F() => null;", "throw new Exception(K.F());", null, "public class K : Its.L { public override string F(__arglist) => null; }", DisplayName = "an override")]
    public void ACallWithAnyNumberOfArgumentsIsRefused(string members, string body, string? named, string types = "")
    {
        var library = Called(members);
        var image = Caller(body, isOptimized: false, types, library);
        var reason = Reason(image, library);

        if (named is null)
        {
            Assert.IsNull(reason, reason);
        }
        else
        {
            StringAssert.StartsWith(reason, $"T::M uses {named}, but it takes any number of arguments (__arglist), which .NET supports only on Windows (IL offset ");
            StringAssert.EndsWith(reason, "; that is outside the profile.");
        }

        Assert.AreEqual(named is not null && !OperatingSystem.IsWindows() ? "InvalidProgramException" : "True", Run(image, library));
    }

    /// <summary>
    /// A native method of a library is none the model knows, as one of the DLL. Some of them .NET refuses when it compiles the call, others when it does not find them then; the ordinary one it looks for only at the call.
    /// </summary>
    [TestMethod]
    [DataRow(WithoutTransition, "DllNotFoundException", DisplayName = "one that .NET looks for early")]
    [DataRow(AsConvention, "DllNotFoundException", DisplayName = "the same as a calling convention")]
    [DataRow("[DllImport(\"libc\"), SuppressGCTransition] ", "EntryPointNotFoundException", DisplayName = "a native library without the method")]
    [DataRow("[UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl), typeof(CallConvStdcall) })] " + Import, "TypeLoadException", DisplayName = "two calling conventions")]
    [DataRow(Import, "True", DisplayName = "an ordinary one")]
    public void ANativeMethodOfALibraryIsRefused(string attributes, string runs)
    {
        var library = Called(attributes + "public static extern int F(int a);");
        var image = Caller(Asked, isOptimized: false, "", library);

        Assert.AreEqual("T::M uses Its.L::F, but it is a native method in Lib.dll (IL offset 5); that is outside the profile.", Reason(image, library));
        Assert.AreEqual(runs, Run(image, library));
    }

    /// <summary><c>ThisCall</c> takes its first argument for the object, and .NET compiles no call without one.</summary>
    [TestMethod]
    public void ANativeMethodWithoutTheArgumentOfItsConventionIsRefused()
    {
        var library = Called("[DllImport(\"selvage-has-no-such-library\", CallingConvention = CallingConvention.ThisCall)] public static extern int F();");
        var image = Caller("throw new Exception(Its.L.F() > 0 ? \"\" : null);", isOptimized: false, "", library);

        Assert.AreEqual("T::M uses Its.L::F, but it is a native method in Lib.dll (IL offset 4); that is outside the profile.", Reason(image, library));
        Assert.AreEqual("InvalidProgramException", Run(image, library));
    }

    /// <summary>
    /// A short method becomes a part of the one that calls it, if .NET optimizes that at once: with the mark at the method, or in every process without tiered compilation. Then .NET looks for the native method in it before the first run. The
    /// neighbours are an ordinary native method and one with another convention.
    /// </summary>
    [TestMethod]
    [DataRow(WithoutTransition, true, DisplayName = "one that .NET looks for early")]
    [DataRow(AsConvention, true, DisplayName = "the same as a calling convention")]
    [DataRow(Import, false, DisplayName = "an ordinary one")]
    [DataRow("[UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })] " + Import, false, DisplayName = "another calling convention")]
    public void AMethodOfALibraryBringsItsNativeMethodAlong(string attributes, bool isEarly)
    {
        var library = Called($"{attributes}static extern int G(int a); public static int F(int a) => G(a);");
        foreach (var isOptimized in new[] { false, true })
        {
            var image = Caller(Asked, isOptimized, "", library);
            Assert.AreEqual(isEarly ? $"T::M uses Its.L::F, but Lib.dll {Early} (IL offset 5); that is outside the profile." : null, Reason(image, library));
            Assert.AreEqual(isEarly && isOptimized ? "DllNotFoundException" : "True", Run(image, library));
        }
    }

    /// <summary>An explicit implementation names a method of the library and calls none, so neither a native method there nor one with any number of arguments matters.</summary>
    [TestMethod]
    public void AnExplicitImplementationCallsNothingOfTheLibrary()
    {
        var library = Called($"{WithoutTransition}static extern int G(int a); public interface I {{ string Go(); string All(__arglist); }}");
        var image = Caller("throw new Exception(K.Of());", isOptimized: false, "public class K : Its.L.I { string Its.L.I.Go() => null; string Its.L.I.All(__arglist) => null; public static string Of() => null; }", library);

        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
    }

    /// <summary>The same through a further library. One that is not there is never compiled, and one that nothing leads to does not count.</summary>
    [TestMethod]
    public void AFurtherLibraryBringsItsNativeMethodAlong()
    {
        var (early, plain) = (Called($"{WithoutTransition}static extern int H(int a); public static int G(int a) => H(a);", "Far"), Called("public static int G(int a) => a;", "Far"));
        var library = Called("public static int F(int a) => Far.L.G(a);", references: early);
        var alone = Called("public static int F(int a) => a;");
        var image = Caller(Asked, isOptimized: true, "", library);

        Assert.AreEqual($"T::M uses Its.L::F, but Far.dll {Early} (IL offset 5); that is outside the profile.", Reason(image, library, early));
        Assert.AreEqual("DllNotFoundException", Run(image, library, early));
        Assert.IsNull(Reason(image, library, plain), Reason(image, library, plain));
        Assert.AreEqual("True", Run(image, library, plain));
        Assert.IsNull(Reason(image, library), Reason(image, library));
        Assert.AreEqual("True", Run(image, library));
        Assert.IsNull(Reason(image, alone, early), Reason(image, alone, early));
        Assert.AreEqual("True", Run(image, alone, early));
    }

    /// <summary>
    /// .NET itself calls the methods of a struct of the DLL, of which the program knows nothing. In a method that is optimized at once these become a part of it, too. Without the mark, in one that names nothing of another assembly, and
    /// without such a native method, nothing speaks against it.
    /// </summary>
    [TestMethod]
    [DataRow(WithoutTransition, true, "if (System.Collections.Generic.EqualityComparer<S>.Default.Equals(default, default)) throw new Exception(\"\"); throw new Exception();", true, "DllNotFoundException", DisplayName = "the mark")]
    [DataRow(WithoutTransition, false, "if (System.Collections.Generic.EqualityComparer<S>.Default.Equals(default, default)) throw new Exception(\"\"); throw new Exception();", false, "True", DisplayName = "no mark")]
    [DataRow(Import, true, "if (System.Collections.Generic.EqualityComparer<S>.Default.Equals(default, default)) throw new Exception(\"\"); throw new Exception();", false, "True", DisplayName = "an ordinary native method")]
    [DataRow(WithoutTransition, true, "return N.Of(a);", false, "True", DisplayName = "nothing of another assembly")]
    public void AnOptimizedMethodBringsTheNativeMethodsOfTheAssemblyAlong(string attributes, bool isOptimized, string body, bool isRefused, string runs)
    {
        var image = Caller(body, isOptimized, $"public static class N {{ public static bool Of(int a) => a < 5; }} public struct S : IEquatable<S> {{ {attributes}static extern int G(int a); public bool Equals(S o) => G(1) > 0; }}");

        Assert.AreEqual(isRefused ? $"T::M is marked AggressiveOptimization, and the assembly {Early.Replace("looks", "can look", StringComparison.Ordinal)}; that is outside the profile." : null, Reason(image));
        Assert.AreEqual(runs, Run(image));
    }
}
