using System.Runtime.Loader;

namespace Selvage.Tests;

/// <summary>
/// The types and members of other assemblies that a method names. The runtime looks for them when it compiles the method, also where the code never comes to them, so one that is not there breaks every call.
/// Each case with another library also runs, so that the answer of the extractor stands next to that of the runtime.
/// </summary>
[TestClass]
public sealed partial class ReferencedAssembliesTests
{
    /// <summary>What the subjects use; every case changes a part of it.</summary>
    private const string Library = """
        [assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
        namespace Its
        {
            public class Up { public string Above() => ""; }
            public class Up<P> { public string Take(P a, System.Collections.Generic.List<P> b) => ""; }
            public class L : Up
            {
                public L() { }
                public L(int a) { }
                public static string F() => "";
                public string G(int a, Arg b) => "";
                public int Set { get; init; }
                public string Name => "";
                protected internal static string Kept() => "";
                public static string Field = "";
            }
            public class Arg { }
            public class Low : Up<int> { }
            public class Box<P> { public static string Of(P a, P[] b) => ""; public string Text => ""; }
            public struct S { public int N; }
            public interface I { string Go(); }
            public class Open { public virtual object Went() => ""; }
            public class Out { public class In { public static string F() => ""; } }
        }
        """;

    private static byte[] Lib(string? from = null, string? to = null, params byte[][] references)
    {
        Assert.IsTrue(from is null || Library.Contains(from, StringComparison.Ordinal), from);
        return TestAssemblies.Compile("Lib", from is null ? Library : Library.Replace(from, to, StringComparison.Ordinal), references: references);
    }

    private static byte[] Subject(string code, string types = "", string name = "App")
        => TestAssemblies.Compile(name, $"using System; public static class T {{ public static bool M(int a) {{ if (a < 0) {{ {code} }} return true; }} }} {types}", references: Lib());

    private static string? Reason(byte[] image, params byte[][] libraries)
    {
        using var directory = TestAssemblies.Beside(libraries);
        return Reason(image, directory.Path);
    }

    private static string? Reason(byte[] image, string? beside)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "M")));
        return ProgramExtractor.Extract(image, token, [], beside: beside).Unsupported;
    }

    /// <summary>What a call does that does not come to the reference: the name of the exception, or the result.</summary>
    private static string Run(byte[] image, params byte[][] libraries)
    {
        // Never unloaded, see ProgramExtractorTests.
        var context = new AssemblyLoadContext("subject", isCollectible: false);
        context.Resolving += (c, name) => libraries.Where(l => NameOf(l) == name.Name).Select(l => c.LoadFromStream(new MemoryStream(l))).FirstOrDefault();
        try
        {
            return context.LoadFromStream(new MemoryStream(image)).GetType("T")!.GetMethod("M")!.Invoke(null, [5])!.ToString()!;
        }
        catch (TargetInvocationException e)
        {
            return e.InnerException!.GetType().Name;
        }
    }

    private static string NameOf(byte[] library)
    {
        using var pe = new PEReader(new MemoryStream(library, writable: false));
        var md = pe.GetMetadataReader();
        return md.GetString(md.GetAssemblyDefinition().Name);
    }

    [TestMethod]
    [DataRow("throw new Exception(Its.L.F());", "public static string F() => \"\";", "", "T::M uses Its.L::F, which Lib.dll does not have (IL offset 4); the runtime throws there.", "MissingMethodException", DisplayName = "a static method that is gone")]
    [DataRow("throw new Exception(Its.L.F());", "public static string F() => \"\";", "public static object F() => \"\";", "T::M uses Its.L::F with parameters or a result that Lib.dll does not have there (IL offset 4); the runtime throws there.", "MissingMethodException", DisplayName = "a static method with another result")]
    [DataRow("throw new Exception(Its.L.F());", "public static string F() => \"\";", "public string F() => \"\";", "T::M uses Its.L::F with parameters or a result that Lib.dll does not have there (IL offset 4); the runtime throws there.", "MissingMethodException", DisplayName = "a static method that needs an object now")]
    [DataRow("throw new Exception(Its.L.F());", "public static string F() => \"\";", "public static string F<P>() => \"\";", "T::M uses Its.L::F with parameters or a result that Lib.dll does not have there (IL offset 4); the runtime throws there.", "MissingMethodException", DisplayName = "a method that is generic now")]
    [DataRow("throw new Exception(new Its.L(3).ToString());", "public L(int a) { }", "", "T::M uses Its.L::.ctor with parameters or a result that Lib.dll does not have there (IL offset 5); the runtime throws there.", "MissingMethodException", DisplayName = "a constructor")]
    [DataRow("throw new Exception(new Its.L().ToString());", "public class L : Up", "public abstract class L : Up", "T::M uses Its.L::.ctor, an abstract class in Lib.dll (IL offset 4); the runtime throws there.", "InvalidOperationException", DisplayName = "a class that is abstract now")]
    [DataRow("throw new Exception(new Its.L().Name);", "public string Name => \"\";", "public object Name => \"\";", "T::M uses Its.L::get_Name with parameters or a result that Lib.dll does not have there (IL offset 9); the runtime throws there.", "MissingMethodException", DisplayName = "a property")]
    [DataRow("throw new Exception(new Its.L().G(1, null));", "G(int a, Arg b)", "G(int a, L b)", "T::M uses Its.L::G with parameters or a result that Lib.dll does not have there (IL offset 11); the runtime throws there.", "MissingMethodException", DisplayName = "a parameter of another type")]
    [DataRow("throw new Exception(new Its.L().G(1, null));", "Arg", "Arc", "T::M uses Its.L::G, which needs Arg, which Lib.dll does not have (IL offset 11); the runtime throws there.", "MissingMethodException", DisplayName = "the type of a parameter")]
    [DataRow("throw new Exception(new Its.L { Set = 1 }.Name);", "init;", "set;", "T::M uses Its.L::set_Set with parameters or a result that Lib.dll does not have there (IL offset 11); the runtime throws there.", "MissingMethodException", DisplayName = "a modifier")]
    [DataRow("throw new Exception(new Its.L().Above());", "public string Above() => \"\";", "", "T::M uses Its.Up::Above, which Lib.dll does not have (IL offset 9); the runtime throws there.", "MissingMethodException", DisplayName = "a method of a base class")]
    [DataRow("throw new Exception(Its.Box<int>.Of(1, null));", "Of(P a, P[] b)", "Of(P a, P[][] b)", "T::M uses Its.Box`1::Of with parameters or a result that Lib.dll does not have there (IL offset 6); the runtime throws there.", "MissingMethodException", DisplayName = "a method of a generic class")]
    [DataRow("throw new Exception(new Its.Low().Take(1, null));", "Take(P a, System.Collections.Generic.List<P> b)", "Take(P a, System.Collections.Generic.IList<P> b)", "T::M uses Its.Up`1::Take with parameters or a result that Lib.dll does not have there (IL offset 11); the runtime throws there.", "MissingMethodException", DisplayName = "a method of a generic base class")]
    [DataRow("throw new Exception(Its.Out.In.F());", "public class In {", "public class Inner {", "T::M uses Its.Out/In::F, which Lib.dll does not have (IL offset 4); the runtime throws there.", "TypeLoadException", DisplayName = "a nested type")]
    [DataRow("throw new Exception(Its.Out.In.F());", "public class Out {", "public class Outer {", "T::M uses Its.Out/In::F, which Lib.dll does not have (IL offset 4); the runtime throws there.", "TypeLoadException", DisplayName = "the type around it")]
    [DataRow("throw new Exception(new System.Collections.Generic.List<Its.S>().ToString());", "public struct S {", "public class S {", "T::M needs Its.S, which is no struct in Lib.dll; that is outside the profile.", "TypeLoadException", DisplayName = "a struct that is a class now")]
    [DataRow("throw new Exception(string.Concat(new Its.Arg(), \"x\"));", "public class Arg { }", "public struct Arg { public Arg() { } }", "T::M uses Its.Arg::.ctor, but its type is a struct in Lib.dll (IL offset 4); that is outside the profile.", "InvalidProgramException", DisplayName = "a new object that is a struct now")]
    [DataRow("throw new Exception(new System.Collections.Generic.List<Its.S>().ToString());", "public struct S {", "public ref struct S {", "T::M needs Its.S, which is a ref struct in Lib.dll; that is outside the profile.", "TypeLoadException", DisplayName = "a type argument that is a ref struct now")]
    [DataRow("Its.L x = null; throw new Exception(x.ToString() + x);", "public class L : Up", "public struct L", "T::M needs Its.L, which is a struct in Lib.dll; that is outside the profile.", "TypeLoadException", DisplayName = "a class that is a struct now")]
    public void ALibraryWithoutWhatTheMethodNamesIsRefused(string code, string from, string to, string reason, string thrown)
    {
        var library = to != "public struct L" ? Lib(from, to) : TestAssemblies.Compile("Lib", "namespace Its { public struct L { } }".Insert(0, "[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")] "));
        // The offset is that of the instruction in the DLL of the test.
        var image = Subject(code);

        Assert.IsNull(Reason(image, Lib()), Reason(image, Lib()));
        Assert.AreEqual("True", Run(image, Lib()));
        Assert.AreEqual(reason, Reason(image, library));
        Assert.AreEqual(thrown, Run(image, library));
    }

    /// <summary>A type of the DLL that the runtime cannot load any more, because a type of the library is another one now.</summary>
    [TestMethod]
    [DataRow("K : Its.I { string Its.I.Go() => null; ", "string Go();", "sealed string Go() => null;", "K, a type that may not load", "MissingMethodException", DisplayName = "an explicit implementation of a method that is not virtual now")]
    [DataRow("K : Its.Open { public override string Went() => null; ", "public class Open {", "public class Top { public virtual object Went() => \"\"; } public class Open : Top { public sealed override object Went() => \"\"; } public class Shut {", "K, a type that may not load", "TypeLoadException", DisplayName = "an override with another result of a method that is sealed now")]
    [DataRow("K : Its.I { public string Go() => null; ", "public interface I { string Go(); }", "public class I { }", "K, a type that may not load", "TypeLoadException", DisplayName = "an interface that is a class now")]
    [DataRow("K : Its.Arg { ", "public class Arg { }", "public interface Arg { }", "K, a type that may not load", "TypeLoadException", DisplayName = "a base class that is an interface now")]
    [DataRow("K : Its.Arg { ", "public class Arg { }", "public sealed class Arg { }", "K, a type that may not load", "TypeLoadException", DisplayName = "a base class that is sealed now")]
    [DataRow("K : Its.Arg { ", "public class Arg { }", "public struct Arg { }", "K, a type that may not load", "TypeLoadException", DisplayName = "a base class that is a struct now")]
    [DataRow("K { Its.S s; ", "public struct S {", "public ref struct S {", "K, a type that may not load", "TypeLoadException", DisplayName = "a field that is a ref struct now")]
    [DataRow("K { public static bool Of(Box<Its.S> a) => true; ", "public struct S {", "public ref struct S {", "Its.S, which is a ref struct in Lib.dll", null, DisplayName = "a type argument of a type of the DLL that is a ref struct now")]
    [DataRow("K { public static bool Of(Its.S[] a) => true; ", "public struct S {", "public ref struct S {", "Its.S, which is a ref struct in Lib.dll", null, DisplayName = "an entry of an array that is a ref struct now")]
    public void ATypeThatTheLibraryKeepsFromLoadingIsRefused(string type, string from, string to, string reason, string? thrown)
    {
        // Has makes the runtime load K; Of only names a type, and whether the runtime loads that is its own affair.
        var call = thrown is null ? "if (K.Of(null)) throw new Exception(\"\");" : "if (K.Has()) throw new Exception(\"\");";
        var image = Subject(call, $"public class {type} public static bool Has() => true; }} public class Box<P> {{ }}");

        Assert.IsNull(Reason(image, Lib()), Reason(image, Lib()));
        Assert.AreEqual("True", Run(image, Lib()));
        Assert.AreEqual($"T::M needs {reason}; that is outside the profile.", Reason(image, Lib(from, to)));
        Assert.AreEqual(thrown ?? "True", Run(image, Lib(from, to)));
    }

    /// <summary>A ref struct can be the argument of a type that says so (<c>allows ref struct</c>) and a field of another one.</summary>
    [TestMethod]
    [DataRow("T.Of((Func<Its.S, int>)null)", DisplayName = "a delegate of .NET")]
    [DataRow("T.Of((Box<Its.S>)null)", DisplayName = "a type of the DLL")]
    [DataRow("T.Of((Its.Any<Its.S>)null)", DisplayName = "a type of the library")]
    [DataRow("Held.Of()", DisplayName = "a field of a ref struct")]
    public void ARefStructOfALibraryIsAcceptedWhereOneCanStand(string call)
    {
        const string before = "public struct S {";
        const string any = "public class Any<P> where P : allows ref struct { } ";
        var image = TestAssemblies.Compile("App", $$"""
            using System;
            public static class T
            {
                public static bool M(int a) { if (a < 0 && {{call}}) throw new Exception(""); return true; }
                public static bool Of(Func<Its.S, int> a) => true;
                public static bool Of(Box<Its.S> a) => true;
                public static bool Of(Its.Any<Its.S> a) => true;
            }
            public class Box<P> where P : allows ref struct { }
            public ref struct Held { Its.S s; public static bool Of() => true; }
            """, references: Lib(before, any + before));
        Assert.IsNull(Reason(image, Lib(before, any + before)), Reason(image, Lib(before, any + before)));
        Assert.IsNull(Reason(image, Lib(before, any + "public ref struct S {")), Reason(image, Lib(before, any + "public ref struct S {")));
        Assert.AreEqual("True", Run(image, Lib(before, any + "public ref struct S {")));
    }

    /// <summary>A new value of a struct is no object. A compiler writes it so only for a value that nobody uses.</summary>
    [TestMethod]
    public void ANewValueOfAStructOfNetIsRefused()
    {
        Assert.AreEqual("T::M uses System.TimeSpan::.ctor, but its type is a struct in .NET (IL offset 6); that is outside the profile.", Reason(Subject("_ = new TimeSpan(5); throw new Exception(\"\");")));
        var described = Subject("K.Of(a);", "public static class K { public static void Of(int? a) { if (a.HasValue) throw new Exception(\"\"); } }");
        Assert.IsNull(Reason(described), "The model describes Nullable: " + Reason(described));
    }

    /// <summary>The runtime finds all of these.</summary>
    [TestMethod]
    [DataRow("throw new Exception(new Its.L().G(1, null));", "public string Name => \"\";", "", DisplayName = "another member is gone")]
    [DataRow("throw new Exception(new Its.L().G(1, null));", "public string G(int a, Arg b) => \"\";", "public string G(int a, L b) => \"\"; public string G<P>(P a, P b) => \"\"; public unsafe string G(int* a, delegate*<int[,], void> b) => \"\"; public string G(int a, Arg b) => \"\";", DisplayName = "more overloads")]
    [DataRow("throw new Exception(new Its.L().Name);", "public class Up { public string Above() => \"\"; }", "public class Top { public string Above() => \"\"; } public class Up : Top { }", DisplayName = "another base class")]
    [DataRow("throw new Exception(new Its.L().Above());", "public class Up { public string Above() => \"\"; }", "public class Top { public string Above() => \"\"; } public class Up : Top { }", DisplayName = "a method that a base class has now")]
    [DataRow("throw new Exception(new Its.Low().Take(1, null));", "public class Up<P> { public string Take(P a, System.Collections.Generic.List<P> b) => \"\"; }", "public class Top<O, P> { public string Take(P a, System.Collections.Generic.List<P> b) => \"\"; } public class Up<P> : Top<string, P> { }", DisplayName = "the same with other type parameters")]
    [DataRow("throw new Exception(Its.L.F());", "AssemblyVersion(\"2.0.0.0\")", "AssemblyVersion(\"2.1.0.0\")", DisplayName = "a later version")]
    [DataRow("throw new Exception(((Its.I)null).Go());", "public class Up {", "public class Upper { } public class Up {", DisplayName = "a method of an interface")]
    [DataRow("throw new Exception(Its.Out.In.F() + new Its.Box<Its.S>().Text);", "public class Low :", "public class Lower { } public class Low :", DisplayName = "types in each other")]
    public void ALibraryThatHasItInAnotherPlaceIsAccepted(string code, string from, string to)
    {
        var image = Subject(code);
        Assert.IsNull(Reason(image, Lib(from, to)), Reason(image, Lib(from, to)));
        Assert.AreEqual("True", Run(image, Lib(from, to)));
    }

    /// <summary>A field of another assembly is outside the profile, also one that is there.</summary>
    [TestMethod]
    public void AFieldOfALibraryIsRefusedInEveryCase()
    {
        var image = Subject("throw new Exception(Its.L.Field);");
        var gone = Lib("public static string Field = \"\";", "");
        Assert.AreEqual("T::M uses a static field of a generic type or of another assembly; that is outside the profile.", Reason(image, Lib()));
        Assert.AreEqual(Reason(image, Lib()), Reason(image, gone));
        Assert.AreEqual("MissingFieldException", Run(image, gone));
    }

    /// <summary>
    /// A generic method that the model describes has to be there as well. A reference with another signature is none of those described, so here the file lacks it. One of a library is outside the profile, also one that is there.
    /// </summary>
    [TestMethod]
    public void AGenericMethodHasToBeThere()
    {
        var described = TestAssemblies.Compile("App", "using System.Linq; public static class T { public static bool M(int[] a) => Enumerable.SequenceEqual(Enumerable.Reverse(a), Enumerable.Reverse(a)); }");
        Assert.IsNull(Reason(described), Reason(described));
        Assert.AreEqual("T::M uses System.Linq.Enumerable::Reverse, which System.Linq.dll does not have (IL offset 1); the runtime throws there.",
            Reason(described, TestAssemblies.Compile("System.Linq", "[assembly: System.Reflection.AssemblyVersion(\"99.0.0.0\")] namespace System.Linq { public static class Enumerable { } }")));

        const string source = "namespace Its { public class Own { public static string Of<P>(P a) => \"\"; } }";
        var library = TestAssemblies.Compile("Lib", source);
        var gone = TestAssemblies.Compile("Lib", source.Replace("Of<P>(P a)", "Of<P>(P[] a)", StringComparison.Ordinal));
        var image = TestAssemblies.Compile("App", "using System; public static class T { public static bool M(int a) { if (a < 0) throw new Exception(Its.Own.Of(a)); return true; } }", references: library);
        StringAssert.StartsWith(Reason(image, library), "T::M uses a generic method outside the profile (IL offset 5).");
        Assert.AreEqual(Reason(image, library), Reason(image, gone));
        Assert.AreEqual("True", Run(image, library));
        Assert.AreEqual("MissingMethodException", Run(image, gone));
    }

    /* Which file it is */

    [TestMethod]
    public void ALibraryThatIsNotThereIsRefused()
    {
        const string code = "throw new Exception(Its.L.F());";
        var image = Subject(code);
        const string missing = "T::M uses Its.L::F, but Lib.dll is neither next to the DLL nor part of .NET (IL offset 4); that is outside the profile.";
        Assert.AreEqual(missing, Reason(image, (string?)null));
        Assert.AreEqual(missing, Reason(image));
        Assert.AreEqual("FileNotFoundException", Run(image));
        Assert.AreEqual("T::M uses Its.L::F, but Lib has the version 1.0.0.0 in Lib.dll and not 2.0.0.0 (IL offset 4); that is outside the profile.", Reason(image, Lib("2.0.0.0", "1.0.0.0")));
    }

    [TestMethod]
    public void AFileThatIsNotTheLibraryIsRefused()
    {
        var image = Subject("throw new Exception(Its.L.F());");
        using var directory = new TempDirectory();
        var file = Path.Combine(directory.Path, "lib.dll");
        File.WriteAllBytes(file, Lib());
        Assert.IsNull(Reason(image, directory.Path), "The name counts without upper and lower case.");

        File.WriteAllBytes(file, TestAssemblies.Compile("Other", Library));
        Assert.AreEqual("T::M uses Its.L::F, but Lib.dll is the assembly Other (IL offset 4); that is outside the profile.", Reason(image, directory.Path));
        File.WriteAllText(file, "no assembly");
        StringAssert.StartsWith(Reason(image, directory.Path), "T::M uses Its.L::F, but lib.dll cannot be read: ");
        File.WriteAllBytes(file, TestAssemblies.WithDamagedMetadata(Lib())); // issue 480
        StringAssert.StartsWith(Reason(image, directory.Path), "T::M uses Its.L::F, but lib.dll cannot be read: The file is damaged. ");
        File.WriteAllBytes(file, Native(Lib()));
        Assert.AreEqual("T::M uses Its.L::F, but lib.dll is no .NET assembly (IL offset 4); that is outside the profile.", Reason(image, directory.Path));
    }

    /// <summary>The file without the entry for its CLI header, as a native DLL has none (ECMA-335 II.25.2.3.3).</summary>
    private static byte[] Native(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var directories = pe.PEHeaders.PEHeaderStartOffset + (pe.PEHeaders.PEHeader!.Magic == PEMagic.PE32Plus ? 112 : 96);
        image.AsSpan(directories + (14 * 8), 8).Clear();
        return image;
    }

    /* Whether the runtime loads the file */

    /// <summary>What a process does that has the library as a file. From memory the runtime also takes a file for another architecture.</summary>
    private static string RunFromFile(byte[] image, byte[] library)
    {
        using var directory = TestAssemblies.Beside(library);
        var context = new AssemblyLoadContext("subject", isCollectible: false);
        context.Resolving += (c, name) => name.Name == "Lib" ? c.LoadFromAssemblyPath(Path.Combine(directory.Path, "Lib.dll")) : null;
        try
        {
            return context.LoadFromStream(new MemoryStream(image)).GetType("T")!.GetMethod("M")!.Invoke(null, [5])!.ToString()!;
        }
        catch (TargetInvocationException e)
        {
            return e.InnerException!.GetType().Name;
        }
    }

    private static (Platform Own, Platform Other) Platforms
        => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? (Platform.Arm64, Platform.X64) : (Platform.X64, Platform.Arm64);

    [TestMethod]
    public void ALibraryForAnotherPlatformIsRefused()
    {
        const string code = "using System; public static class T { public static bool M(int a) { if (a < 0) throw new Exception(Its.L.F()); return true; } }";
        const string foreign = "T::M uses Its.L::F, but Lib.dll is built for another platform (IL offset 4); that is outside the profile.";
        byte[] Built(Platform platform) => TestAssemblies.Compile("Lib", Library, platform);
        var (own, other) = Platforms;
        var image = TestAssemblies.Compile("App", code, references: Lib());
        foreach (var (platform, accepted) in new[] { (Platform.AnyCpu, true), (own, true), (other, false), (Platform.X86, false) })
        {
            Assert.AreEqual(accepted ? null : foreign, Reason(image, Built(platform)), platform.ToString());
            Assert.AreEqual(accepted ? "True" : "FileLoadException", RunFromFile(image, Built(platform)), platform.ToString());
        }

        // If the DLL itself is built for a platform, the process is one of that.
        var foreigner = TestAssemblies.Compile("App", code, other, references: Lib());
        Assert.IsNull(Reason(foreigner, Built(other)), Reason(foreigner, Built(other)));
        Assert.IsNull(Reason(foreigner, Lib()));
        Assert.AreEqual(foreign, Reason(foreigner, Built(own)));
    }

    [TestMethod]
    public void AFileThatIsMoreThanItsILIsLookedAt()
    {
        var image = Subject("throw new Exception(Its.L.F());");
        string? Marked(byte[] library, CorFlags flags, int machine = 0)
            => Reason(image, TestAssemblies.WithCliHeader(machine == 0 ? library : TestAssemblies.WithMachine(library, machine), flags, 0));
        Assert.AreEqual("T::M uses Its.L::F, but Lib.dll is no pure IL (IL offset 4); that is outside the profile.", Marked(Lib(), 0));
        Assert.IsNull(Marked(Lib(), CorFlags.ILOnly | CorFlags.Requires32Bit | CorFlags.Prefers32Bit), "A preference for 32 bits.");
        Assert.AreEqual("T::M uses Its.L::F, but Lib.dll is built for another platform (IL offset 4); that is outside the profile.", Marked(Lib(), CorFlags.ILOnly | CorFlags.Requires32Bit));

        // A ReadyToRun file has the mark of the operating system, as the core library of .NET has.
        using var core = new PEReader(File.OpenRead(typeof(object).Assembly.Location));
        var machine = (int)core.PEHeaders.CoffHeader.Machine;
        var native = TestAssemblies.Compile("Lib", Library, Platforms.Own);
        Assert.IsNull(Marked(native, CorFlags.ILLibrary, machine));
        Assert.AreEqual("T::M uses Its.L::F, but Lib.dll is built for another platform (IL offset 4); that is outside the profile.", Marked(native, CorFlags.ILLibrary, machine ^ 0x1234));
    }

    /// <summary>A reference assembly has the members but no code.</summary>
    [TestMethod]
    public void AReferenceAssemblyIsRefused()
    {
        var image = Subject("throw new Exception(Its.L.F());");
        var reference = Lib("[assembly:", "[assembly: System.Runtime.CompilerServices.ReferenceAssembly] [assembly:");
        Assert.AreEqual("T::M uses Its.L::F, but Lib.dll is a reference assembly, which has no code (IL offset 4); that is outside the profile.", Reason(image, reference));
        Assert.AreEqual("BadImageFormatException", RunFromFile(image, reference));
    }

    /// <summary>A file with the resources for a language is not the library, although it has its name.</summary>
    [TestMethod]
    public void AnAssemblyForALanguageIsRefused()
        => Assert.AreEqual("T::M uses Its.L::F, but Lib.dll is the assembly Lib, Culture=de (IL offset 4); that is outside the profile.",
            Reason(Subject("throw new Exception(Its.L.F());"), Lib("[assembly:", "[assembly: System.Reflection.AssemblyCulture(\"de\")] [assembly:")));

    /// <summary>The library says that another assembly has the type now.</summary>
    [TestMethod]
    public void AForwardedTypeIsLookedForWhereItIsNow()
    {
        const string version = "[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")] ";
        var image = Subject("throw new Exception(Its.L.F());");
        var there = TestAssemblies.Compile("There", version + "namespace Its { public class L { public static string F() => \"\"; } }");
        var forwarding = TestAssemblies.Compile("Lib", version.Replace("]", "][assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Its.L))]", StringComparison.Ordinal), references: there);
        Assert.IsNull(Reason(image, forwarding, there));
        Assert.AreEqual("True", Run(image, forwarding, there));

        var without = TestAssemblies.Compile("There", version + "namespace Its { public class L { } }");
        Assert.AreEqual("T::M uses Its.L::F, which There.dll does not have (IL offset 4); the runtime throws there.", Reason(image, forwarding, without));
        Assert.AreEqual("MissingMethodException", Run(image, forwarding, without));
        Assert.AreEqual("T::M uses Its.L::F, but There.dll is neither next to the DLL nor part of .NET (IL offset 4); that is outside the profile.", Reason(image, forwarding));

        // Both say that the other one has it.
        var back = TestAssemblies.Compile("There", version.Replace("]", "][assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Its.L))]", StringComparison.Ordinal), references: Lib());
        Assert.AreEqual("T::M uses Its.L::F, which is forwarded without an end (IL offset 4); the runtime throws there.", Reason(image, forwarding, back));
    }

    /// <summary>A base class of the library can be in a further one.</summary>
    [TestMethod]
    public void ABaseClassInAFurtherLibraryHasToBeThere()
    {
        const string source = "namespace Its { public class Up { public string Above() => \"\"; } }";
        var further = TestAssemblies.Compile("Further", source);
        var library = TestAssemblies.Compile("Lib", "[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")] namespace Its { public class L : Up { } }", references: further);
        var image = TestAssemblies.Compile("App", "using System; public static class T { public static bool M(int a) { if (a < 0) throw new Exception(new Its.L().Name); return true; } }", references: Lib());
        Assert.AreEqual("T::M uses Its.L::get_Name, which Lib.dll does not have (IL offset 9); the runtime throws there.", Reason(image, library, further));
        Assert.AreEqual("T::M uses Its.L::get_Name, but Further.dll is neither next to the DLL nor part of .NET (IL offset 9); that is outside the profile.", Reason(image, library));
    }

    private const string Immutable = "System.Collections.Immutable";

    /// <summary>A file next to the DLL with the name of one of .NET, and in the comments what an application did that lists it in its .deps.json with these versions.</summary>
    private static byte[] OwnImmutable(string version, string file, string member = "")
        => TestAssemblies.Compile(Immutable, $"[assembly: System.Reflection.AssemblyVersion(\"{version}\")] [assembly: System.Reflection.AssemblyFileVersion(\"{file}\")] namespace {Immutable} {{ public class ImmutableList<T> {{ {member} }} }}");

    /// <summary>If .NET and the directory of the DLL have a file of the name, the runtime takes that of .NET, unless the other one has a higher version: that of the assembly, and if they are the same that of the file.</summary>
    [TestMethod]
    public void OfTwoFilesTheHigherVersionCounts()
    {
        var installed = typeof(System.Collections.Immutable.ImmutableArray).Assembly;
        var file = System.Diagnostics.FileVersionInfo.GetVersionInfo(installed.Location).FileVersion!;
        var version = installed.GetName().Version!.ToString();
        var image = TestAssemblies.Compile("App", $"using System; using {Immutable}; public static class T {{ public static bool M(int a) {{ if (a < 0) throw new Exception(((ImmutableList<int>)null).Clear().ToString()); return true; }} }}",
            references: File.ReadAllBytes(installed.Location));
        Assert.IsNull(Reason(image));
        const string gone = $"T::M uses {Immutable}.ImmutableList`1::Clear, which {Immutable}.dll does not have (IL offset 5); the runtime throws there.";
        Assert.AreEqual(gone, Reason(image, OwnImmutable("99.0.0.0", "1.0.0.0")));
        Assert.AreEqual(gone, Reason(image, OwnImmutable(version, "99.0.0.0")), "The same version of the assembly, a higher one of the file.");
        Assert.IsNull(Reason(image, OwnImmutable(version, file)), "Both are the same.");
        Assert.IsNull(Reason(image, OwnImmutable(version, "1.0.0.0")));
        Assert.IsNull(Reason(image, OwnImmutable("1.0.0.0", "99.0.0.0")));

        using var directory = new TempDirectory();
        File.WriteAllText(Path.Combine(directory.Path, Immutable + ".dll"), "no assembly");
        StringAssert.StartsWith(Reason(image, directory.Path), $"T::M uses {Immutable}.ImmutableList`1::Clear, which needs ImmutableList`1, but {Immutable}.dll cannot be read: ", "What it is, is not known.");
    }

    /// <summary>
    /// An application that does not list the file with its versions gets that of .NET, although the other one is higher. So both have to have the member, unless that of .NET is too low for the reference.
    /// </summary>
    [TestMethod]
    public void BothFilesHaveToHaveTheMember()
    {
        byte[] App(string asked) => TestAssemblies.Compile("App", $"using System; using {Immutable}; public static class T {{ public static bool M(int a) {{ if (a < 0) throw new Exception(ImmutableList<int>.New()); return true; }} }}",
            references: OwnImmutable(asked, asked, "public static string New() => null;"));
        var beside = OwnImmutable("99.0.0.0", "99.0.0.0", "public static string New() => null;");
        Assert.AreEqual($"T::M uses {Immutable}.ImmutableList`1::New, which .NET does not have (IL offset 4); the runtime throws there.", Reason(App("1.0.0.0"), beside));
        Assert.IsNull(Reason(App("99.0.0.0"), beside), Reason(App("99.0.0.0"), beside));
    }

    /// <summary>ASP.NET Core comes with .NET, but in a directory of its own. Whether it or a file of the name next to the DLL runs is up to the application, so both have to have the member.</summary>
    [TestMethod]
    public void AnAssemblyOfAnotherSharedFrameworkIsFound()
    {
        const string name = "Microsoft.AspNetCore.WebUtilities";
        var core = new DirectoryInfo(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
        var file = Path.Combine(core.Parent!.Parent!.FullName, "Microsoft.AspNetCore.App", core.Name, name + ".dll");
        var image = TestAssemblies.Compile("App", $"using System; public static class T {{ public static bool M(int a) {{ if (a < 0) throw new Exception({name}.ReasonPhrases.GetReasonPhrase(a)); return true; }} }}", references: File.ReadAllBytes(file));
        Assert.IsNull(Reason(image));
        Assert.AreEqual($"T::M uses {name}.ReasonPhrases::GetReasonPhrase, which {name}.dll does not have (IL offset 5); the runtime throws there.",
            Reason(image, TestAssemblies.Compile(name, "[assembly: System.Reflection.AssemblyVersion(\"99.0.0.0\")] public class Other { }")));
    }

    /* Access */

    [TestMethod]
    [DataRow("throw new Exception(Its.L.F());", "public static string F() => \"\";", "internal static string F() => \"\";", "T::M uses Its.L::F, to which Lib.dll gives no access (IL offset 4); the runtime throws there.")]
    [DataRow("throw new Exception(Its.L.F());", "public class L : Up", "class L : Up", "T::M needs Its.L, to which Lib.dll gives no access; that is outside the profile.")]
    [DataRow("throw new Exception(Its.Out.In.F());", "public class In {", "internal class In {", "T::M needs Its.Out/In, to which Lib.dll gives no access; that is outside the profile.")]
    [DataRow("throw new Exception(Its.Out.In.F());", "public class In {", "protected internal class In {", "T::M needs Its.Out/In, to which Lib.dll gives no access; that is outside the profile.")]
    public void WhatIsInternalNeedsAFriend(string code, string from, string to, string reason)
    {
        var image = Subject(code);
        Assert.AreEqual(reason, Reason(image, Lib(from, to)));
        foreach (var (friend, accepted) in new[] { ("App", true), ("app", true), ("Apple", false), ("App, PublicKey=00240000", false), ("", false) })
        {
            var library = TestAssemblies.Compile("Lib", $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{friend}\")] {Library.Replace(from, to, StringComparison.Ordinal)}");
            Assert.AreEqual(accepted ? null : reason, Reason(image, library), friend);
        }
    }

    /// <summary>A friend can be named with its key. Then only the DLL with this key is one, as for the runtime.</summary>
    [TestMethod]
    public void AFriendWithAKeyHasToHaveThisKey()
    {
        var key = typeof(TestMethodAttribute).Assembly.GetName().GetPublicKey()!;
        var image = Signed("App", "using System; public static class T { public static bool M(int a) { if (a < 0) throw new Exception(Its.L.F()); return true; } }", key, Lib());
        byte[] Friend(string of) => TestAssemblies.Compile("Lib", $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{of}\")] {Library.Replace("public static string F()", "internal static string F()", StringComparison.Ordinal)}");
        var own = "App, PublicKey=" + Convert.ToHexString(key);
        Assert.IsNull(Reason(image, Friend(own)), Reason(image, Friend(own)));
        Assert.AreEqual("True", Run(image, Friend(own)));

        const string closed = "T::M uses Its.L::F, to which Lib.dll gives no access (IL offset 4); the runtime throws there.";
        var other = "App, PublicKey=" + Convert.ToHexString(typeof(object).Assembly.GetName().GetPublicKey()!);
        Assert.AreEqual(closed, Reason(image, Friend(other)));
        Assert.AreEqual(closed, Reason(Subject("throw new Exception(Its.L.F());"), Friend(own)), "The DLL without a key.");
    }

    private static byte[] Signed(string name, string source, byte[] key, byte[] library)
    {
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], [.. TestAssemblies.Runtime, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, publicSign: true, cryptoPublicKey: [.. key]));
        using var stream = new MemoryStream();
        Assert.IsTrue(compilation.Emit(stream).Success);
        return stream.ToArray();
    }

    [TestMethod]
    public void WhatIsPrivateIsRefusedAndWhatIsProtectedIsNot()
    {
        const string friend = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")] ";
        var image = Subject("throw new Exception(Its.L.F());");
        Assert.AreEqual("T::M uses Its.L::F, to which Lib.dll gives no access (IL offset 4); the runtime throws there.",
            Reason(image, TestAssemblies.Compile("Lib", friend + Library.Replace("public static string F() =>", "private static string F() =>", StringComparison.Ordinal))));

        var derived = Subject("Mine.Has();", "public class Mine : Its.L { public static void Has() => throw new Exception(Kept()); }");
        Assert.IsNull(Reason(derived, Lib()), Reason(derived, Lib()));
        Assert.IsNull(Reason(derived, Lib("protected internal static string Kept", "protected static string Kept")));
        Assert.AreEqual("True", Run(derived, Lib("protected internal static string Kept", "protected static string Kept")));
    }

    /* What the DLL says */

    /// <summary>The issue: a member of .NET in front of a <c>throw</c> with a signature it does not have.</summary>
    [TestMethod]
    [DataRow("string s = null; throw new ArgumentException(s.Trim());", "0320000E", "0320001C", "System.String::Trim", DisplayName = "a method of an object")]
    [DataRow("throw new ArgumentException(Environment.GetEnvironmentVariable(\"x\"));", "0400010E0E", "0400011C0E", "System.Environment::GetEnvironmentVariable", DisplayName = "a static method")]
    [DataRow("throw new ArgumentException(new Version(1, 2).ToString());", "052002010808", "052002010809", "System.Version::.ctor", DisplayName = "a constructor")]
    [DataRow("throw new ArgumentException(Environment.NewLine);", "0300000E", "0300001C", "System.Environment::get_NewLine", DisplayName = "a property")]
    [DataRow("throw new ArgumentException(new System.Collections.Generic.Queue<int>().Peek() > 0 ? \"\" : null);", "0420001300", "0420001308", "System.Collections.Generic.Queue`1::Peek", DisplayName = "a method of a generic class")]
    [DataRow("throw new ArgumentException((new int[1, 2])[0, 1] > 0 ? \"\" : null);", "0520020808 08", "052002080809", "an array with several dimensions::Get", DisplayName = "an entry of an array with two dimensions")]
    public void AMemberOfNetWithAnotherSignatureIsRefused(string code, string signature, string changed, string member)
    {
        var image = Subject(code);
        Assert.IsNull(Reason(image), Reason(image));
        Convert.FromHexString(changed).CopyTo(image, image.AsSpan().IndexOf(Convert.FromHexString(signature.Replace(" ", "", StringComparison.Ordinal))));
        StringAssert.StartsWith(Reason(image), $"T::M uses {member} with parameters or a result that ");
        Assert.AreEqual("MissingMethodException", Run(image));
    }

    /// <summary>The signature of <c>Trim()</c> with a byte behind it. Whether a runtime takes that is not looked into.</summary>
    [TestMethod]
    public void ASignatureWithMoreBehindItsParametersIsRefused()
    {
        var image = Subject("string s = null; throw new ArgumentException(s.Trim('x'));");
        Assert.IsNull(Reason(image), Reason(image));
        Convert.FromHexString("0420000E03").CopyTo(image, image.AsSpan().IndexOf(Convert.FromHexString("0420010E03")));
        StringAssert.StartsWith(Reason(image), "T::M uses System.String::Trim with parameters or a result that .NET does not have there (IL offset ");
    }

    /// <summary>The runtime makes these members up itself (ECMA-335 II.14.2); no file has them.</summary>
    [TestMethod]
    [DataRow("var x = new string[1, 2]; x[0, 1] = \"\"; throw new Exception(x[0, 1]);", "0620030108080E", "0620030108081C", "Set", DisplayName = "the entry that is stored")]
    [DataRow("var x = new string[1, 2]; x[0, 1] = \"\"; throw new Exception(x[0, 1]);", "0520020E0808", "0520020E0809", "Get", DisplayName = "an index")]
    [DataRow("throw new Exception(new string[1, 2].ToString());", "052002010808", "052002010809", ".ctor", DisplayName = "a length")]
    public void AMemberOfAnArrayWithTwoDimensionsHasTheTypesOfTheArray(string code, string signature, string changed, string member)
    {
        var image = Subject(code);
        Assert.IsNull(Reason(image), Reason(image));
        Assert.AreEqual("True", Run(image));
        Convert.FromHexString(changed).CopyTo(image, image.AsSpan().IndexOf(Convert.FromHexString(signature)));
        StringAssert.StartsWith(Reason(image), $"T::M uses an array with several dimensions::{member} with parameters or a result that such an array does not have there (IL offset ");
        Assert.AreEqual("MissingMethodException", Run(image));
    }

    /// <summary>The address of an entry is there, but outside the profile; the reason says so and not that the array does not have it.</summary>
    [TestMethod]
    public void TheAddressOfAnEntryIsRefusedForItself()
    {
        var image = Subject("var x = new object[1, 2]; throw new Exception(System.Threading.Interlocked.Exchange(ref x[0, 1], null).ToString());");
        StringAssert.Contains(Reason(image), "one of a type outside the profile (IL offset 13)");
        Assert.AreEqual("True", Run(image));
        Convert.FromHexString("062002101C0809").CopyTo(image, image.AsSpan().IndexOf(Convert.FromHexString("062002101C0808")));
        StringAssert.StartsWith(Reason(image), "T::M uses an array with several dimensions::Address with parameters or a result that such an array does not have there (IL offset 13)");
        Assert.AreEqual("MissingMethodException", Run(image));
    }

    [TestMethod]
    public void AMemberThatAnArrayDoesNotHaveIsRefused()
    {
        var image = Subject("throw new Exception(((string[,])null)[0, 1]);");
        Assert.IsNull(Reason(image), Reason(image));
        image[image.AsSpan().IndexOf("\0Get\0"u8) + 2] = (byte)'u';
        StringAssert.StartsWith(Reason(image), "T::M uses an array with several dimensions::Gut with parameters or a result that such an array does not have there (IL offset ");
        Assert.AreEqual("MissingMethodException", Run(image));
    }

    [TestMethod]
    [DataRow("28", "6F", "T::M uses Its.L::F, which is static (IL offset 4); the runtime throws there.", "MissingMethodException", DisplayName = "a virtual call of a static method")]
    [DataRow("28", "73", "T::M uses Its.L::F, which is no constructor (IL offset 4); the runtime throws there.", "InvalidProgramException", DisplayName = "a new object from a method")]
    public void AMemberUsedInAnotherWayIsRefused(string from, string to, string reason, string thrown)
    {
        var image = Subject("throw new Exception(Its.L.F());");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var method = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "M")));
        var member = Convert.ToHexString(BitConverter.GetBytes(MetadataTokens.GetToken(md.MemberReferences.Single(m => md.StringComparer.Equals(md.GetMemberReference(m).Name, "F")))));
        var changed = TestAssemblies.WithCode(image, method, from + member, to + member);
        Assert.IsNull(Reason(image, Lib()), Reason(image, Lib()));
        Assert.AreEqual(reason, Reason(changed, Lib()));
        Assert.AreEqual(thrown, Run(changed, Lib()));
    }

    /// <summary><c>base.Go()</c> runs the method of the base class itself, which has no code any more.</summary>
    [TestMethod]
    public void ACallOfAMethodThatIsAbstractNowIsRefused()
    {
        const string before = "public class Box<P> {";
        string Of(string go) => $"public abstract class Base {{ public {go} }} {before}";
        var full = TestAssemblies.Compile("Lib", Library.Replace(before, Of("virtual string Go() => null;"), StringComparison.Ordinal));
        var changed = TestAssemblies.Compile("Lib", Library.Replace(before, Of("abstract string Go();"), StringComparison.Ordinal));
        var image = TestAssemblies.Compile("App", "using System; public class K : Its.Base { public override string Go() => null; public bool Has(int a) { if (a < 0) throw new Exception(base.Go()); return true; } } public static class T { public static bool M(int a) => new K().Has(a); }", references: full);
        // Creating an object below a class of a library is outside the profile; the method itself is not.
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var has = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "Has")));
        string? Has(byte[] library)
        {
            using var directory = TestAssemblies.Beside(library);
            return ProgramExtractor.Extract(image, has, [], beside: directory.Path).Unsupported;
        }

        Assert.IsNull(Has(full), Has(full));
        Assert.AreEqual("True", Run(image, full));
        Assert.AreEqual("K::Has uses Its.Base::Go, which is abstract in Lib.dll (IL offset 5); the runtime throws there.", Has(changed));
        Assert.AreEqual("BadImageFormatException", Run(image, changed));
    }

    /// <summary>A type that implements a method of an interface explicitly names it; the runtime looks for it when it loads the type.</summary>
    [TestMethod]
    public void AnExplicitImplementationOfAMethodThatIsGoneIsRefused()
    {
        var image = TestAssemblies.Compile("App", "public class K : Its.I { public int N; string Its.I.Go() => null; } public static class T { public static bool M(int a) => new K().N == 0; }", references: Lib());
        Assert.IsNull(Reason(image, Lib()), Reason(image, Lib()));
        Assert.AreEqual("True", Run(image, Lib()));
        var changed = Lib("string Go();", "string Went() => null;");
        Assert.AreEqual("T::M needs K, a type that may not load; that is outside the profile.", Reason(image, changed));
        Assert.AreEqual("MissingMethodException", Run(image, changed));
    }

    /// <summary>The name of a generic type says how many type parameters it has, but nothing holds it to that.</summary>
    [TestMethod]
    public void AGenericTypeWithAnotherNumberOfTypeArgumentsIsRefused()
    {
        var two = TestAssemblies.Compile("Lib", "namespace Its { public class Pair<A, B> { } }");
        var one = TestAssemblies.Compile("Lib", "namespace Its { public class Pair<A> { } }");
        var image = TestAssemblies.Compile("App", "using System; public static class T { public static bool M(int a) { if (a < 0) throw new Exception(new Its.Pair<int, int>().ToString()); return true; } }", references: two);
        Assert.IsNull(Reason(image, two), Reason(image, two));
        image[image.AsSpan().IndexOf("Pair`2"u8) + 5] = (byte)'1';
        Assert.AreEqual("T::M needs Its.Pair`1, which has another number of type parameters in Lib.dll; that is outside the profile.", Reason(image, one));
        Assert.AreEqual("TypeLoadException", Run(image, one));
    }
}
