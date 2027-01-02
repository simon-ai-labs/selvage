namespace Selvage.Tests;

/// <summary>Whether the runtime can load a type, asked without reading a program (<see cref="TypeLoading"/>).</summary>
// issue 497
[TestClass]
public sealed class TypeLoadingTests
{
    private const string Source = """
        using System; using System.Collections.Generic; using System.Runtime.InteropServices;
        [StructLayout(LayoutKind.Explicit)] public struct Mixed { [FieldOffset(0)] public object O; [FieldOffset(0)] public int I; }
        [StructLayout(LayoutKind.Explicit)] public struct Bits { [FieldOffset(0)] public long L; [FieldOffset(0)] public int I; }
        [StructLayout(LayoutKind.Sequential, Size = 40_000)] public struct Large { }
        public struct Plain { public object O; public int I; }
        public class Holds { public Mixed Held; }
        public class Derived : Holds;
        public class Names { public Holds Held; }
        public class Around { public static Mixed Held; public class Inside; }
        public class Loose { public Plain P; public Bits B; public List<Plain> L; public DateTime D; }
        public class Grows<X> { public static V<Grows<V<X>>> F; }
        public struct V<X> { public X Value; }
        public static class T
        {
            public static int Good(Loose l) => l is null ? 1 : 0;
            public static int Bad(Names n) => n is null ? 1 : 0;
            public static int Inside(Loose l) => new Names() is null ? 1 : 0;
            public static int Wide(Half0 a, Half0 b) => 1;
        }
        [StructLayout(LayoutKind.Sequential, Size = 20_000)] public struct Half0 { }
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("Loading", Source);

    private static TypeDefinitionHandle Type(MetadataReader md, string name) => md.TypeDefinitions.Single(t => AssemblyImage.NameOf(md, t) == name);

    private static (TypeLoading Loading, MetadataReader Md) Loading(AssemblyImage image) => (new(new ProgramSource(image, null), new ProgramKinds(image.Metadata)), image.Metadata);

    [TestMethod]
    [DataRow("Mixed", "Mixed")]
    [DataRow("Bits", null)]
    [DataRow("Large", "Large")]
    [DataRow("Plain", null)]
    [DataRow("Holds", "Holds", DisplayName = "a value in a field makes the class itself one that may not load")]
    [DataRow("Derived", "Holds")]
    [DataRow("Names", null, DisplayName = "the class of an object in a field is loaded when somebody makes one")]
    [DataRow("Around", "Mixed")]
    [DataRow("Around/Inside", "Mixed")]
    [DataRow("Loose", null)]
    [DataRow("Grows`1", "Grows`1")]
    public void ATypeLoadsOnlyIfAllThatItNeedsDoes(string type, string? missing)
    {
        using var image = new AssemblyImage(Image);
        var (loading, md) = Loading(image);
        var reason = missing is null ? null : $"{missing}, a type that may not load";

        Assert.AreEqual(reason, loading.MayNotLoad(Type(md, type)));
        Assert.AreEqual(reason, loading.MayNotLoad(Type(md, type)), "The second answer is the one of the first.");
        Assert.AreEqual(reason is null ? null : $"The type of the method needs {reason}.", TypeLoading.MayNotLoad(image, Type(md, type), null));
    }

    /// <summary>Around a constant a generic type of the assembly is not looked into.</summary>
    [TestMethod]
    public void AroundAConstantLessIsLookedInto()
    {
        using var image = new AssemblyImage(TestAssemblies.Compile("Constant", "public struct V<X> { public X Value; } public class K { static V<int> F; } public class L { static int F; }"));
        var (loading, md) = Loading(image);

        Assert.IsNull(loading.MayNotLoad(Type(md, "K")));
        Assert.AreEqual("a generic type of the assembly, which may not load", loading.Loads(Type(md, "K")));
        Assert.IsNull(loading.Loads(Type(md, "L")));
    }

    /// <summary>The flags of every type that is loaded are looked at, so what was looked into is kept.</summary>
    [TestMethod]
    public void WhatWasLoadedOnTheWayIsKept()
    {
        using var image = new AssemblyImage(Image);
        var (loading, md) = Loading(image);
        loading.MayNotLoad(Type(md, "Derived"));
        loading.Reach(Type(md, "T"));

        CollectionAssert.AreEqual(new[] { "Derived", "Holds", "T" }, loading.Reached.Select(t => AssemblyImage.NameOf(md, t)).ToList());
    }

    [TestMethod]
    [DataRow("Good", null)]
    [DataRow("Bad", "T::Bad needs Names, a type that may not load; that is outside the profile.")]
    [DataRow("Inside", "T::Inside needs Names, a type that may not load; that is outside the profile.")]
    [DataRow("Wide", "T::Wide has or passes arguments of more than 32000 bytes together; that is outside the profile.")]
    public void AMethodNeedsTheTypesOfItsSignatureAndItsCode(string method, string? reason)
    {
        // Here the class holds the value itself and no longer an object of another class.
        using var image = new AssemblyImage(TestAssemblies.Compile("Loading", Source.Replace("public class Names { public Holds Held; }", "public class Names { public Mixed Held; }", StringComparison.Ordinal)));
        var (loading, md) = Loading(image);
        var handle = md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, method));
        var body = CilExtractor.Extract(image, MetadataTokens.GetToken(handle)).Extraction!.Body;
        var code = ProgramDecoder.Decode(body, hasLocals: false).Code!;

        Assert.AreEqual(reason, loading.OfMethod(handle, code, 0));
        Assert.IsNull(loading.OfLibraries());
    }

    /// <summary>What the library next to the DLL has now decides, not what it had when the DLL was compiled.</summary>
    [TestMethod]
    public void ALibraryHasToHaveWhatTheMethodNames()
    {
        static byte[] Library(string source) => TestAssemblies.Compile("Its", $"namespace Its {{ {source} }}");
        var bytes = TestAssemblies.Compile("Uses", "public static class T { public static int M(Its.S s) => 1; }", references: Library("public struct S { public int X; }"));
        foreach (var (source, loads) in new[] { ("public struct S { public int X; }", true), ("public struct R { }", false) })
        {
            using var beside = TestAssemblies.Beside(Library(source));
            using var image = new AssemblyImage(bytes);
            var md = image.Metadata;
            var loading = new TypeLoading(new ProgramSource(image, beside.Path), new ProgramKinds(md));
            var handle = md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "M"));
            var reason = loading.OfMethod(handle, ProgramDecoder.Decode([0x0A, 0x17, 0x2A], hasLocals: false).Code!, 0) ?? loading.OfLibraries();

            Assert.AreEqual(loads, reason is null, reason);
            StringAssert.StartsWith(reason ?? "T::M needs Its.S", "T::M needs Its.S");
        }
    }

    [TestMethod]
    public void ThereIsNoAnswerWithoutAnAssembly()
    {
        using var image = new AssemblyImage(Image);

        Assert.ThrowsExactly<ArgumentNullException>(() => new TypeLoading(null!, new ProgramKinds(image.Metadata)));
        Assert.ThrowsExactly<ArgumentNullException>(() => new TypeLoading(new ProgramSource(image, null), null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => TypeLoading.MayNotLoad(null!, default, null));
    }
}
