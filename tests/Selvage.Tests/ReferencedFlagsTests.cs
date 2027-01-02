using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Selvage.Tests;

/// <summary>Flags and signatures that contradict each other or the rest of the metadata (issue 324). Each change is made in a library and in the DLL itself, and .NET says what it does with the type.</summary>
public sealed partial class ReferencedAssembliesTests
{
    private const string Loads = "True", Throws = "TypeLoadException";

    /// <summary>What the changes are made to. K derives from Top, holds Pair and implements the interfaces, so all of them are loaded.</summary>
    private const string Subjects = """
        namespace Its
        {
            public interface ISome { int Get(); void Put(int a); }
            public interface IVary<in A, B> { void Do(A a); }
            [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("00000000-0000-0000-0000-000000000003")] public interface ICom { void _VtblGap1_2(); int Last(); }
            public abstract class Top
            {
                public int Spare; public static int Shared; public const int Constant = 3; public static object Held;
                public abstract int Must(); public virtual int Can() => 1; public int Idle(int a) => a; public static int Of(int a) => a;
                public static void Sign(long a, short b, byte c, ulong d, ushort e, sbyte f, double g, float h) { }
                public static void Two<P, Q>(P p, Q q) where P : Q { }
                public class In { } private struct Hidden { public int N; } Hidden hidden;
                public object Text; public System.Array Items; public System.Delegate Any;
            }
            public class Box<P, Q> where P : Q { public P First; public struct Inner { } public enum Kind { A } }
            public class Once { static Once() { } public static int Of(int a) => a; }
            public struct Pair { public int X; public Tone T; public Box<int, int>.Kind K; }
            public enum Tone { Low, High }
            public delegate int Own(int a);
            public ref struct Near { public ref int A; }
            public interface IFirst { } public class One : IFirst { } public class Other : IFirst { } public class Third : IFirst { }
        }
        """;

    private const string UseOfSubjects = """
        public abstract class K : Its.Top, Its.ISome, Its.IVary<object, int>
        {
            Its.Pair pair; static Its.Box<int, int>.Inner inner;
            public int Get() => 1; public void Put(int a) { } public void Do(object a) { }
            public static bool Has() => true;
        }
        public class Boxed : Its.Box<int, int> { public static bool Has() => true; }
        public class Inside : Its.Top.In { public static bool Has() => true; }
        public ref struct Close { Its.Near near; public static bool Has() => true; }
        public interface IOther : Its.ICom { static bool Has() => true; }
        public class Calls : System.Collections.Generic.List<Its.Own> { public static bool Has() => true; }
        """;

    private static byte[] Flag(byte[] image, string type, TypeAttributes turned) => TestAssemblies.WithRow(image, TableIndex.TypeDef, TypeRow(image, type), 0, f => f ^ (int)turned, size: 4);

    private static byte[] Flag(byte[] image, string type, string method, MethodAttributes turned) => TestAssemblies.WithRow(image, TableIndex.MethodDef, MethodRow(image, type, method), 6, f => f ^ (int)turned);

    private static byte[] Flag(byte[] image, string type, string field, FieldAttributes turned) => TestAssemblies.WithFieldFlag(image, 0x04000000 | FieldRow(image, type, field), turned);

    private static byte[] Parameter(byte[] image, string name, int offset, Func<int, int> number) => TestAssemblies.WithRow(image, TableIndex.GenericParam, Row(image, TableIndex.GenericParam, (md, r) => md.GetGenericParameter(MetadataTokens.GenericParameterHandle(r)).Name, name), offset, number);

    private static int ParameterOfAMethodRow(byte[] image, string name) => Row(image, TableIndex.GenericParam, (md, r) => md.GetGenericParameter(MetadataTokens.GenericParameterHandle(r)).Name, name,
        (md, r) => md.GetGenericParameter(MetadataTokens.GenericParameterHandle(r)).Parent.Kind == HandleKind.MethodDefinition);

    /// <summary>The type derives from another one that the DLL names.</summary>
    private static byte[] Extends(byte[] image, string type, string? parent) => TestAssemblies.WithRow(image, TableIndex.TypeDef, TypeRow(image, type), 8,
        _ => parent is null ? 0 : (Row(image, TableIndex.TypeRef, (md, r) => md.GetTypeReference(MetadataTokens.TypeReferenceHandle(r)).Name, parent) << 2) | 1);

    private static byte[] Sign(byte[] image, string method, string bytes)
        => TestAssemblies.WithSignature(image, md => md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(MethodRow(image, "Top", method))).Signature, Convert.FromHexString(bytes));

    private static byte[] SignField(byte[] image, string type, string field, string bytes)
        => TestAssemblies.WithSignature(image, md => md.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(FieldRow(image, type, field))).Signature, Convert.FromHexString(bytes));

    private static int Row(byte[] image, TableIndex table, Func<MetadataReader, int, StringHandle> name, string wanted, Func<MetadataReader, int, bool>? isIt = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        return Enumerable.Range(1, md.GetTableRowCount(table)).First(r => md.StringComparer.Equals(name(md, r), wanted) && isIt?.Invoke(md, r) != false);
    }

    private static int TypeRow(byte[] image, string type) => Row(image, TableIndex.TypeDef, (md, r) => md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(r)).Name, type);

    private static int MethodRow(byte[] image, string type, string method) => Row(image, TableIndex.MethodDef, (md, r) => md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(r)).Name, method,
        (md, r) => md.StringComparer.Equals(md.GetTypeDefinition(md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(r)).GetDeclaringType()).Name, type));

    private static int FieldRow(byte[] image, string type, string field) => Row(image, TableIndex.Field, (md, r) => md.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(r)).Name, field,
        (md, r) => md.StringComparer.Equals(md.GetTypeDefinition(md.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(r)).GetDeclaringType()).Name, type));

    /// <summary>A change, the type of the DLL that needs the changed one, what is said about it, and what .NET 11.0.1 does. Those without a reason are the neighbours that stay accepted.</summary>
    private static readonly Dictionary<string, (Func<byte[], byte[]> Change, string User, string? Reason, string Runs)> Contradictions = new()
    {
        // Types.
        ["a visibility of a nested type at one that is none"] = (i => Flag(i, "Top", (TypeAttributes)3), "K", "Its.Top, which has the visibility of a nested type and is none", Throws),
        ["another visibility that fits"] = (i => Flag(i, "Hidden", TypeAttributes.NestedPrivate ^ TypeAttributes.NestedAssembly), "K", null, Loads),
        ["a nested type with the visibility of one that is not"] = (i => Flag(i, "In", (TypeAttributes)3), "Inside", "Its.Top/In, which is nested and has the visibility of a type that is not", "BadImageFormatException"),
        ["a nested type with a namespace"] = (i => TestAssemblies.WithRow(i, TableIndex.TypeDef, TypeRow(i, "Hidden"), 6, _ => TestAssemblies.ReadRow(i, TableIndex.TypeDef, TypeRow(i, "Top"), 6)), "K", "Its.Top/Hidden, which is nested and has a namespace of its own", Loads),
        ["a type flag without a meaning"] = (i => Flag(i, "Top", (TypeAttributes)0x40), "K", "Its.Top, which has other flags than those of a type (0x1000C1)", Loads),
        ["both formats of strings"] = (i => Flag(i, "Top", TypeAttributes.CustomFormatClass), "K", "Its.Top, which has other flags than those of a type (0x130081)", Loads),
        ["another format of strings"] = (i => Flag(i, "Top", TypeAttributes.UnicodeClass), "K", null, Loads),
        ["an interface that is not abstract"] = (i => Flag(i, "ISome", TypeAttributes.Abstract), "K", "Its.ISome, which is an interface with the flags or the base class of another type", Throws),
        ["an interface with a base class"] = (i => Extends(i, "ISome", "Object"), "K", "Its.ISome, which is an interface with the flags or the base class of another type", Throws),
        ["a class without a base class"] = (i => Extends(i, "Top", null), "K", "Its.Top, which has no base class, or one that nothing derives from,", Throws),
        ["a class that derives from Array"] = (i => Extends(i, "Top", "Array"), "K", "Its.Top, which has no base class, or one that nothing derives from,", Throws),
        ["a class that derives from Delegate"] = (i => Extends(i, "Top", "Delegate"), "K", "Its.Top, which has no base class, or one that nothing derives from,", Throws),
        ["a delegate that is not sealed"] = (i => Flag(i, "Own", TypeAttributes.Sealed), "Calls", "Its.Own, which is a delegate without the flags or the members of one", Throws),
        ["a delegate with the mark for serializers"] = (i => Flag(i, "Own", (TypeAttributes)0x2000), "Calls", null, Loads),
        ["a delegate without the methods of one"] = (i => Extends(Flag(i, "In", TypeAttributes.Sealed), "In", "MulticastDelegate"), "Lists", "Its.Top/In, which is a delegate without the flags or the members of one", Throws),
        ["an enum with a layout"] = (i => Flag(i, "Tone", TypeAttributes.SequentialLayout), "K", "Its.Tone, which is an enum without the flags or the members of one", Throws),
        ["an enum without a number"] = (i => Flag(i, "Tone", "value__", FieldAttributes.Static), "K", "Its.Tone, which is an enum without the flags or the members of one", Throws),
        ["an enum that is a string"] = (i => SignField(i, "Tone", "value__", "060E"), "K", "Its.Box`2/Kind, whose value__ is neither a constant nor the number of an enum", Throws),

        // Type parameters.
        ["a class that is variant"] = (i => Parameter(i, "P", 2, _ => 1), "Boxed", "Its.Box`2, whose type parameter P has a number or flags (0x1) that do not go with its place", Throws),
        ["an interface with both variances"] = (i => Parameter(i, "A", 2, _ => 3), "K", "Its.IVary`2, whose type parameter A has a number or flags (0x3) that do not go with its place", Throws),
        ["an interface with another variance that fits"] = (i => Parameter(i, "B", 2, _ => 1), "K", null, Loads),
        ["a type parameter with a flag without a meaning"] = (i => Parameter(i, "P", 2, _ => 0x100), "Boxed", "Its.Box`2, whose type parameter P has a number or flags (0x100) that do not go with its place", Loads),
        ["a type parameter that has itself as a constraint"] = (i => TestAssemblies.WithRow(i, TableIndex.GenericParamConstraint, 1, 0, r => r + 1), "Boxed", "Its.Box`2, whose type parameter Q has itself as a constraint", Throws),

        // Fields.
        ["an access of a field without a meaning"] = (i => Flag(i, "Top", "Spare", (FieldAttributes)1), "K", "Its.Top, whose Spare has an access or a signature that no field has", Throws),
        ["another access of a field"] = (i => Flag(i, "Top", "Spare", (FieldAttributes)2), "K", null, Loads),
        ["a constant that is readonly"] = (i => Flag(i, "Top", "Constant", FieldAttributes.InitOnly), "K", "Its.Top, whose Constant is both a constant and readonly", Throws),
        ["a constant of an object"] = (i => Flag(i, "Top", "Constant", FieldAttributes.Static), "K", "Its.Top, whose Constant is no static field, as an interface, a constant and data in the file need one,", Loads),
        ["a field that is readonly"] = (i => Flag(i, "Top", "Shared", FieldAttributes.InitOnly), "K", null, Loads),
        ["data in the file that is not there"] = (i => Flag(i, "Top", "Shared", FieldAttributes.HasFieldRVA), "K", "Its.Top, whose Shared is marked as data in the file and cannot be that", "COMException"),
        ["an object as data in the file"] = (i => Flag(i, "Top", "Held", FieldAttributes.HasFieldRVA), "K", "Its.Top, whose Held is marked as data in the file and cannot be that", Throws),
        ["a reference in a class"] = (i => SignField(i, "Top", "Items", "061008"), "K", "Its.Top, whose Items is a reference outside of a ref struct", Throws),
        ["a signature of a method at a field"] = (i => SignField(i, "Top", "Items", "000008"), "K", "Its.Top, whose Items has an access or a signature that no field has", "COMException"),

        // Methods.
        ["an access of a method without a meaning"] = (i => Flag(i, "Top", "Idle", (MethodAttributes)1), "K", "Its.Top, whose Idle has an access, a signature or type parameters that do not go together", Loads),
        ["a method that is static against its signature"] = (i => Flag(i, "Top", "Idle", MethodAttributes.Static), "K", "Its.Top, whose Idle is static against its signature", Throws),
        ["a method that is not static against its signature"] = (i => Flag(i, "Top", "Of", MethodAttributes.Static), "K", "Its.Top, whose Of is not static against its signature", Throws),
        ["a signature that is generic without type parameters"] = (i => Sign(i, "Sign", "10010001"), "K", "Its.Top, whose Sign has an access, a signature or type parameters that do not go together", Loads),
        ["type parameters without a signature that is generic"] = (i => Sign(i, "Two", "0002010808"), "K", "Its.Top, whose Two has an access, a signature or type parameters that do not go together", Loads),
        ["a variable number of arguments and type parameters"] = (i => Sign(i, "Two", "15020001"), "K", "Its.Top, whose Two has an access, a signature or type parameters that do not go together", Throws),
        ["a method with the mark of a constructor"] = (i => Flag(i, "Top", "Idle", MethodAttributes.RTSpecialName), "K", "Its.Top, whose Idle has the name of a constructor or the mark of one, but not both", Throws),
        ["a method with the mark for compilers"] = (i => Flag(i, "Top", "Idle", MethodAttributes.SpecialName), "K", null, Loads),
        ["a constructor without its mark"] = (i => Flag(i, "Top", ".ctor", MethodAttributes.RTSpecialName), "K", "Its.Top, whose .ctor has the name of a constructor or the mark of one, but not both", Loads),
        ["a static constructor with a parameter"] = (i => TestAssemblies.WithRow(i, TableIndex.MethodDef, MethodRow(i, "Once", ".cctor"), 10, _ => TestAssemblies.ReadRow(i, TableIndex.MethodDef, MethodRow(i, "Once", "Of"), 10)), "Onces", "Its.Once, whose .cctor is a constructor with the flags or the signature of another method", Throws),
        ["a native method with an object"] = (i => Flag(i, "Top", "Idle", MethodAttributes.PinvokeImpl), "K", "Its.Top, whose Idle is marked as native and has a body or an object", Loads),
        ["a method of a type parameter that varies"] = (i => TestAssemblies.WithRow(i, TableIndex.GenericParam, ParameterOfAMethodRow(i, "P"), 2, _ => 1), "K", "Its.Top, whose Two whose type parameter P has a number or flags (0x1) that do not go with its place", Throws),
        ["a place without a method in a type of COM"] = (i => Flag(i, "ICom", "_VtblGap1_2", MethodAttributes.RTSpecialName), "IOther", null, Loads),
        ["another method with the mark of such a place"] = (i => Flag(i, "ICom", "Last", MethodAttributes.RTSpecialName), "IOther", "Its.ICom, whose Last has the name of a constructor or the mark of one, but not both", Throws),
    };

    /// <summary>What refuses the same change in the DLL itself, where another check comes first. The others give the sentence of the library.</summary>
    private static readonly Dictionary<string, string> Refusals = new()
    {
        ["a type flag without a meaning"] = "Its.Top has metadata flags the model does not know (0x40); that is outside the profile.",
        ["both formats of strings"] = "Its.Top has metadata flags the model does not know (0x30000); that is outside the profile.",
        ["an interface that is not abstract"] = "T::M needs Its.ISome, a type that may not load; that is outside the profile.",
        ["a class without a base class"] = "The assembly cannot be read: Read out of bounds.",
        ["a delegate without the methods of one"] = "Its.Top/In::.ctor has metadata flags the model does not know (0x3); that is outside the profile.",
        ["an enum without a number"] = "Its.Tone::value__ has metadata flags the model does not know (0x400); that is outside the profile.",
        ["an access of a field without a meaning"] = "Its.Top::Spare has metadata flags the model does not know (0x7); that is outside the profile.",
        ["a constant that is readonly"] = "Its.Top::Constant has metadata flags the model does not know (0x20); that is outside the profile.",
        ["a constant of an object"] = "Its.Top::Constant has metadata flags the model does not know (0x8040); that is outside the profile.",
        ["data in the file that is not there"] = "Its.Top::Shared has metadata flags the model does not know (0x100); that is outside the profile.",
        ["an object as data in the file"] = "Its.Top::Held has metadata flags the model does not know (0x100); that is outside the profile.",
        ["a signature of a method at a field"] = "The assembly cannot be read: Expected signature header for 'Field', but found 'Method' (0x00).",
        ["an access of a method without a meaning"] = "Its.Top::Idle has metadata flags the model does not know (0x7); that is outside the profile.",
        ["a native method with an object"] = "Its.Top::Idle has metadata flags the model does not know (0x2000); that is outside the profile.",
    };

    public static IEnumerable<object[]> NamesOfContradictions => Contradictions.Keys.Select(k => new object[] { k });

    [TestMethod]
    [DynamicData(nameof(NamesOfContradictions))]
    public void WhatContradictsTheRestOfTheMetadataIsRefused(string name)
    {
        var (change, user, reason, runs) = Contradictions[name];
        var use = UseOfSubjects + " public class Onces : System.Collections.Generic.List<Its.Once> { public static bool Has() => true; } public class Lists : System.Collections.Generic.List<Its.Top.In> { public static bool Has() => true; }";
        var method = $"public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if ({user}.Has()) throw new System.Exception(\"\"); }} return true; }} }}";
        var library = TestAssemblies.Compile("Lib", Subjects);
        var image = TestAssemblies.Compile("App", use + method, references: library);
        Expect.Accepted(Reason(image, library));
        Assert.AreEqual(Loads, Run(image, library));

        Assert.AreEqual(reason is null ? null : $"T::M needs {reason} in Lib.dll, as no compiler writes it; that is outside the profile.", Reason(image, change(library)));
        Assert.AreEqual(runs, Run(image, change(library)));

        // The same in the DLL itself.
        var own = TestAssemblies.Compile("App", Subjects + use + method);
        Expect.Accepted(Reason(own));
        Assert.AreEqual(Refusals.GetValueOrDefault(name) ?? (reason is null ? null : $"T::M needs {reason} in the assembly, as no compiler writes it; that is outside the profile."), Reason(change(own)));
        Assert.AreEqual(runs, Run(change(own)));
    }

    /// <summary>The signature of a method nobody calls. The runtime reads it when it loads the type (<c>validateTokenSig</c>).</summary>
    [TestMethod]
    [DataRow("000101 1D08", true, DisplayName = "an array")]
    [DataRow("000101 14 08 02 00 00", true, DisplayName = "an array with two dimensions")]
    [DataRow("000101 14 08 02 01 03 01 00", true, DisplayName = "one with a size and a first index")]
    [DataRow("000101 14 08 00 00 00", false, "an array with 0 dimensions", DisplayName = "an array without dimensions")]
    [DataRow("000101 14 08 01 02 03 03 00", false, DisplayName = "more sizes than dimensions")]
    [DataRow("000101 14 08 02 02 03", false, "a signature that names 2 parameters, type arguments or sizes and ends after 1 bytes", DisplayName = "an array that ends too early")]
    [DataRow("000101 1D01", false, DisplayName = "an array of nothing")]
    [DataRow("000101 0F01", true, DisplayName = "an address of anything")]
    [DataRow("000101 1008", true, DisplayName = "a reference")]
    [DataRow("000101 101008", false, DisplayName = "a reference to a reference")]
    [DataRow("000101 16", true, DisplayName = "a typed reference")]
    [DataRow("000101 1D16", false, DisplayName = "an array of typed references")]
    [DataRow("000101 01", false, DisplayName = "a parameter that is nothing")]
    [DataRow("000101 1B 00 01 08 08", true, DisplayName = "the address of a managed method")]
    [DataRow("000101 1B 09 01 08 08", true, DisplayName = "the address of a native method")]
    [DataRow("000101 1B 49 01 08 08", false, DisplayName = "the address of a method with an unknown convention")]
    [DataRow("000101 1B", false, DisplayName = "the address of no method")]
    [DataRow("000101 1300", false, DisplayName = "a type parameter of a type that has none")]
    [DataRow("000101 1E00", false, DisplayName = "a type parameter of a method that has none")]
    [DataRow("000101 1205", true, DisplayName = "a class")]
    [DataRow("000101 1200", false, DisplayName = "a class without a row")]
    [DataRow("000101 1206", false, "a type specification in the place of a class or a struct", DisplayName = "a class that is written as a specification")]
    [DataRow("000101 12BFFD", false, DisplayName = "a class behind the last row")]
    [DataRow("000101 200508", true, DisplayName = "an optional modifier")]
    [DataRow("000101 200008", false, DisplayName = "a modifier without a type")]
    [DataRow("000101 15 08 04 01 08", false, "a generic instance of something other than a class or a struct", DisplayName = "type arguments of a number")]
    [DataRow("000101 15 12 05 00", false, DisplayName = "a generic type without arguments")]
    [DataRow("000101 15 12 05 01 01", false, DisplayName = "a generic type of nothing")]
    [DataRow("000101 4508", false, DisplayName = "a pinned variable")]
    [DataRow("000101 4108", false, DisplayName = "a sentinel")]
    [DataRow("000201 08", false, "a signature that names 2 parameters, type arguments or sizes and ends after 1 bytes", DisplayName = "fewer parameters than it says")]
    [DataRow("000001 08", false, DisplayName = "more parameters than it says")]
    [DataRow("050101 08", true, DisplayName = "a variable number of arguments")]
    [DataRow("060101 08", false, DisplayName = "the signature of a field")]
    [DataRow("400101 08", false, DisplayName = "an object that the signature writes out")]
    public void TheSignatureOfAMethodNobodyCallsHasToBeOne(string bytes, bool isAccepted, string? damage = null)
    {
        var library = TestAssemblies.Compile("Lib", Subjects);
        var image = TestAssemblies.Compile("App", UseOfSubjects + "public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new System.Exception(\"\"); } return true; } }", references: library);
        var changed = Sign(library, "Sign", bytes.Replace(" ", "", StringComparison.Ordinal));

        // What no reader of signatures can follow is refused with the whole library (issue 481).
        Assert.AreEqual(isAccepted ? null : damage is not null ? $"T::M needs Its.ISome, but Lib.dll is damaged: it has {damage}; that is outside the profile."
            : "T::M needs Its.Top, whose Sign has an access, a signature or type parameters that do not go together in Lib.dll, as no compiler writes it; that is outside the profile.", Reason(image, changed));
        // .NET takes more than that, but nothing less.
        var runs = Run(image, changed);
        Assert.IsTrue(!isAccepted || runs == Loads, runs);
    }

    /// <param name="other">The row whose number is taken; 0 for a number behind all rows.</param>
    /// <summary>The runtime searches sorted tables by halves, and loads no assembly with a type in front of the one it is nested in.</summary>
    [TestMethod]
    [DataRow(TableIndex.NestedClass, 1, 2, DisplayName = "a type nested in a later one")]
    [DataRow(TableIndex.NestedClass, 2, 0, 1, DisplayName = "two rows for one nested type")]
    [DataRow(TableIndex.InterfaceImpl, 1, 0, 3, DisplayName = "interfaces out of order")]
    [DataRow(TableIndex.TypeDef, 3, 10, DisplayName = "fields out of order")]
    [DataRow(TableIndex.CustomAttribute, 1, 0, 6, DisplayName = "attributes out of order")]
    [DataRow(TableIndex.MemberRef, 1, 0, DisplayName = "a member of a type that is not there")]
    [DataRow(TableIndex.CustomAttribute, 1, 2, DisplayName = "an attribute without a constructor")]
    public void ATableOutOfOrderIsRefused(TableIndex table, int row, int offset, int other = 0)
    {
        var source = UseOfSubjects + "public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new System.Exception(\"\"); } return true; } public static bool N(int a) => true; }";
        var library = TestAssemblies.Compile("Lib", Subjects);
        var image = TestAssemblies.Compile("App", source, references: library);
        byte[] Changed(byte[] whole) => TestAssemblies.WithRow(whole, table, row, offset, _ => other > 0 ? TestAssemblies.ReadRow(whole, table, other, offset) : table == TableIndex.CustomAttribute ? 0x7FFB : table == TableIndex.MemberRef ? 0x7FF9 : 0x3FF);

        Expect.Accepted(Reason(image, library));
        Expect.Refused("Lib.dll has metadata that is not in order", Reason(image, Changed(library)));

        const string disorder = "The metadata of the assembly is not in order: a table is not sorted, has two rows for one place, or a type is nested in one that comes after it.";
        var own = TestAssemblies.Compile("App", Subjects + source);
        Expect.Accepted(Reason(own));
        Assert.AreEqual(disorder, Reason(Changed(own)));
        var (extraction, _) = CilExtractor.Extract(Changed(own), 0x06000000 | MethodRow(own, "T", "N"));
        Assert.AreEqual(disorder, extraction!.Decoding.Reason);
    }

    [TestMethod]
    public void ALibraryWithOneNameTwiceIsRefused()
    {
        var library = TestAssemblies.Compile("Lib", Subjects);
        var image = TestAssemblies.Compile("App", UseOfSubjects + "public static class T { public static bool M(int a) { if (a < 0) { if (K.Has()) throw new System.Exception(\"\"); } return true; } }", references: library);
        var changed = TestAssemblies.WithRow(library, TableIndex.TypeDef, TypeRow(library, "Third"), 4, _ => TestAssemblies.ReadRow(library, TableIndex.TypeDef, TypeRow(library, "Other"), 4));

        Expect.Accepted(Reason(image, library));
        Expect.Refused("Lib.dll has two types with one name", Reason(image, changed));
    }

    /// <summary>The first row is the module itself. A tool that moves the start of the next type gives it the methods of that one.</summary>
    [TestMethod]
    public void TheModuleItselfHasNoMemberOfAnObject()
    {
        var library = TestAssemblies.Compile("Lib", Subjects);
        var image = TestAssemblies.Compile("App", UseOfSubjects + "public static class T { public static bool M(int a) { if (a < 0) { if (Inside.Has()) throw new System.Exception(\"\"); } return true; } }", references: library);
        var changed = TestAssemblies.WithRow(library, TableIndex.TypeDef, 2, 12, first => first + 2);

        Expect.Accepted(Reason(image, library));
        Assert.AreEqual("T::M needs <Module>, which has a member that is not static in Lib.dll, as no compiler writes it; that is outside the profile.", Reason(image, changed));
    }

    /// <summary>The flag for COM is allowed at an interface with a GUID and no longer hides the other ones.</summary>
    [TestMethod]
    public void TheMarkOfComHidesNoOtherFlag()
    {
        var own = TestAssemblies.Compile("App", Subjects + UseOfSubjects + "public static class T { public static bool M(int a) { if (a < 0) { if (IOther.Has()) throw new System.Exception(\"\"); } return true; } }");
        Expect.Accepted(Reason(own));
        Expect.Refused("Its.ICom has metadata flags the model does not know (0x30000)", Reason(Flag(own, "ICom", TypeAttributes.CustomFormatClass)));
        Expect.Accepted(Reason(Flag(own, "ICom", TypeAttributes.UnicodeClass)));
    }
}
