using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Selvage.Tests;

/// <summary>
/// DLLs whose rows or signatures have no end, and libraries whose types grow without one. No compiler writes the former. All of them ended the process, or used up its memory, where now a reason is given.
/// </summary>
// issue 481
[TestClass]
public sealed class MetadataLimitsTests
{
    private const int Modifier = 0x20, Array = 0x1D, Int32 = 0x08;

    /// <summary>What a DLL is built with besides a class <c>T</c> with one method <c>M</c>.</summary>
    private sealed class Parts(MetadataBuilder md)
    {
        public MetadataBuilder Md { get; } = md;

        public byte[] Method { get; set; } = [0x00, 0x01, Int32, Int32];

        public byte[]? Locals { get; set; }

        /// <summary>The first of the classes that come after <c>T</c> has the row 3.</summary>
        public List<EntityHandle> Bases { get; } = [];

        public BlobHandle Blob(params byte[] bytes) => Md.GetOrAddBlob(bytes);
    }

    private static byte[] Build(Action<Parts> change)
    {
        var md = new MetadataBuilder();
        md.AddModule(0, md.GetOrAddString("Damaged.dll"), md.GetOrAddGuid(new Guid(1, 0, 0, new byte[8])), default, default);
        md.AddAssembly(md.GetOrAddString("Damaged"), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.None);
        var runtime = md.AddAssemblyReference(md.GetOrAddString("System.Runtime"), new Version(11, 0, 0, 0), default, md.GetOrAddBlob(Convert.FromHexString("B03F5F7F11D50A3A")), 0, default);
        var objects = md.AddTypeReference(runtime, md.GetOrAddString("System"), md.GetOrAddString("Object"));
        var parts = new Parts(md);
        change(parts);

        md.AddTypeDefinition(0, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        md.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, default, md.GetOrAddString("T"), objects, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        for (var i = 0; i < parts.Bases.Count; i++)
        {
            md.AddTypeDefinition(TypeAttributes.Public, default, md.GetOrAddString("C" + i), parts.Bases[i], MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(2));
        }

        var code = new InstructionEncoder(new BlobBuilder());
        code.LoadArgument(0);
        code.OpCode(ILOpCode.Ret);
        var bodies = new BlobBuilder();
        var body = new MethodBodyStreamEncoder(bodies).AddMethodBody(code, localVariablesSignature: parts.Locals is { } locals ? md.AddStandaloneSignature(md.GetOrAddBlob(locals)) : default);
        md.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, MethodImplAttributes.IL, md.GetOrAddString("M"), md.GetOrAddBlob(parts.Method), body, MetadataTokens.ParameterHandle(1));

        var file = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(md), bodies).Serialize(file);
        return file.ToArray();
    }

    private static byte[] Many(int count, params byte[] bytes) => [.. Enumerable.Repeat(bytes, count).SelectMany(b => b)];

    /// <summary>A reference with others around it, each in the next one; the last one is in the runtime.</summary>
    private static void References(Parts parts, int around)
    {
        for (var i = 0; i <= around; i++)
        {
            parts.Md.AddTypeReference(i == around ? MetadataTokens.AssemblyReferenceHandle(1) : MetadataTokens.TypeReferenceHandle(i + 3), default, parts.Md.GetOrAddString("R" + i));
        }
    }

    /// <summary>Classes that each derive from the next one; the last one derives from <c>object</c>.</summary>
    private static void Classes(Parts parts, int count, bool derived = true)
        => parts.Bases.AddRange(Enumerable.Range(0, count).Select(i => derived && i < count - 1 ? (EntityHandle)MetadataTokens.TypeDefinitionHandle(i + 4) : MetadataTokens.TypeReferenceHandle(1)));

    /// <summary>Classes that are each nested in the one before.</summary>
    private static void Nested(Parts parts, int count)
    {
        Classes(parts, count, derived: false);
        for (var i = 1; i < count; i++)
        {
            parts.Md.AddNestedType(MetadataTokens.TypeDefinitionHandle(i + 3), MetadataTokens.TypeDefinitionHandle(i + 2));
        }
    }

    /// <summary>A type specification behind a modifier, as it stands in a signature: the coded index of the row (ECMA-335 II.23.2.8).</summary>
    private static byte[] Specification(int row) => [Modifier, (byte)((row << 2) | 2), Int32];

    private static readonly Dictionary<string, (Action<Parts> Change, string Reason)> Damages = new()
    {
        ["a reference nested in itself"] = (p => p.Md.AddTypeReference(MetadataTokens.TypeReferenceHandle(2), default, p.Md.GetOrAddString("R")), "a reference to a type that is nested in itself or in more than 1000 others"),
        ["a type specification that names itself"] = (p => p.Md.AddTypeSpecification(p.Blob(Specification(1))), "a type specification that names itself, or one that names a further one"),
        ["one that names itself and then ends"] = (p => p.Md.AddTypeSpecification(p.Blob(Modifier, 6)), "a type specification that names itself, or one that names a further one"),
        ["a type nested in itself"] = (p => { Classes(p, 1); p.Md.AddNestedType(MetadataTokens.TypeDefinitionHandle(3), MetadataTokens.TypeDefinitionHandle(3)); }, "a type is nested in one that comes after it"),
        ["400 000 arrays in each other"] = (p => p.Method = [0x00, 0x01, .. Many(400_000, Array), Int32, Int32], "a signature with more than 1000 types in each other"),
        ["a type behind 200 000 modifiers"] = (p => p.Method = [0x00, 0x01, .. Many(200_000, Modifier, 0x05), Int32, Int32], "a signature with more than 1000 types in each other"),
        ["a huge number of parameters"] = (p => p.Method = [0x00, 0xDF, 0xFF, 0xFF, 0xFF, Int32, .. new byte[3000]], "a signature that names 536870911 parameters, type arguments or sizes and ends after 3001 bytes"),
        ["a class that is its own base class"] = (p => p.Bases.Add(MetadataTokens.TypeDefinitionHandle(3)), "a class that is its own base class or has more than 1000 of them"),
        ["a variable that is an array with 0 dimensions"] = (p => p.Locals = [0x07, 0x01, 0x14, Int32, 0x00, 0x00, 0x00], "an array with 0 dimensions"),
        ["a variable that is a generic instance of an array"] = (p => p.Locals = [0x07, 0x01, 0x15, Array, Int32, 0x01, Int32], "a generic instance of something other than a class or a struct"),
        ["a type specification as the name of a class"] = (p => { p.Md.AddTypeSpecification(p.Blob(Int32)); p.Locals = [0x07, 0x01, 0x12, 0x06]; }, "a type specification in the place of a class or a struct"),
        ["a pointer to a method with a huge number of parameters"] = (p => p.Locals = [0x07, 0x01, 0x1B, 0x10, 0x01, 0x7F, 0x01], "a signature that names 127 parameters, type arguments or sizes and ends after 1 bytes"),
        ["an array with a huge number of sizes"] = (p => p.Locals = [0x07, 0x01, 0x14, Int32, 0x01, 0x7F, 0x00], "a signature that names 127 parameters, type arguments or sizes and ends after 1 bytes"),
        ["an array with a huge number of first indexes"] = (p => p.Locals = [0x07, 0x01, 0x14, Int32, 0x01, 0x01, 0x03, 0x7F], "a signature that names 127 parameters, type arguments or sizes and ends after 0 bytes"),
    };

    public static IEnumerable<object[]> NamesOfDamages => Damages.Keys.Select(k => new object[] { k });

    [TestMethod]
    [DynamicData(nameof(NamesOfDamages))]
    public void DamagedDllIsRefusedWithTheReasonBeforeAnythingIsFollowed(string name)
    {
        var (change, reason) = Damages[name];
        using var image = new AssemblyImage(Build(change));
        StringAssert.Contains(Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.Inspect(image, "Damaged.dll")).Message, reason);
        StringAssert.Contains(Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.Methods(image)).Message, reason);
        StringAssert.Contains(ProgramExtractor.Extract(image, 0x06000001, []).Unsupported, reason);

        // issue 481: for the one who calls the tool it is a diagnostic with the exit code of a technical error.
        using var directory = new TempDirectory();
        var file = Path.Combine(directory.Path, "Damaged.dll");
        File.WriteAllBytes(file, image.Bytes.ToArray());
        var run = ProcessState.Run("inspect", file);
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.Contains(run.Error, reason);
    }

    private static readonly Dictionary<string, Action<Parts>> Neighbours = new()
    {
        ["nothing"] = _ => { },
        ["a reference nested three deep"] = p => References(p, 3),
        ["a reference nested as deep as allowed"] = p => References(p, 1000),
        ["as many base classes as allowed"] = p => Classes(p, 1001),
        ["a type nested as deep as allowed"] = p => Nested(p, 1001),
        ["an array with one dimension and a first index"] = p => p.Locals = [0x07, 0x01, 0x14, Int32, 0x01, 0x00, 0x01, 0x02],
        ["an array with as many dimensions as allowed"] = p => p.Locals = [0x07, 0x01, 0x14, Int32, 0x83, 0xE8, 0x00, 0x00],
        ["as many arrays in each other as allowed"] = p => p.Locals = [0x07, 0x01, .. Many(1000, Array), Int32],
        ["a type specification behind a modifier"] = p => { p.Md.AddTypeSpecification(p.Blob(Int32)); p.Locals = [0x07, 0x01, .. Specification(1)]; },
        ["a field in the place of variables"] = p => p.Md.AddStandaloneSignature(p.Blob(0x06, Int32)),
        ["a property in the place of variables"] = p => p.Md.AddStandaloneSignature(p.Blob(0x08, 0x00, Int32)),
        ["a generic instance and a pointer to a method"] = p => p.Locals = [0x07, 0x02, 0x15, 0x12, 0x05, 0x01, 0x13, 0x00, 0x1B, 0x00, 0x01, Int32, Int32],
    };

    public static IEnumerable<object[]> NamesOfNeighbours => Neighbours.Keys.Select(k => new object[] { k });

    [TestMethod]
    [DynamicData(nameof(NamesOfNeighbours))]
    public void WhatHasAnEndIsAccepted(string name)
    {
        using var image = new AssemblyImage(Build(Neighbours[name]));
        Assert.IsTrue(image.IsInOrder);
        Assert.AreEqual("System.Int32 T::M(System.Int32)", AssemblyInspector.Inspect(image, "Damaged.dll").Methods.Single().Signature);
    }

    private static readonly Dictionary<string, (Action<Parts> Change, string Reason)> OneMore = new()
    {
        ["references"] = (p => References(p, 1001), "a reference to a type"),
        ["base classes"] = (p => Classes(p, 1002), "a class that is its own base class"),
        ["types around a type"] = (p => Nested(p, 1002), "a type that is nested in itself or in more than 1000 others"),
        ["dimensions"] = (p => p.Locals = [0x07, 0x01, 0x14, Int32, 0x83, 0xE9, 0x00, 0x00], "an array with 1001 dimensions"),
        ["arrays in each other"] = (p => p.Locals = [0x07, 0x01, .. Many(1001, Array), Int32], "more than 1000 types in each other"),
        ["a type specification that names a further one"] = (p => { p.Md.AddTypeSpecification(p.Blob(Int32)); p.Md.AddTypeSpecification(p.Blob(Specification(1))); p.Locals = [0x07, 0x01, .. Specification(2)]; }, "one that names a further one"),
    };

    public static IEnumerable<object[]> NamesOfOneMore => OneMore.Keys.Select(k => new object[] { k });

    [TestMethod]
    [DynamicData(nameof(NamesOfOneMore))]
    public void OneMoreThanAllowedIsRefused(string name)
    {
        using var image = new AssemblyImage(Build(OneMore[name].Change));
        Assert.IsFalse(image.IsInOrder);
        StringAssert.Contains(Assert.ThrowsExactly<BadImageFormatException>(() => image.Followed).Message, OneMore[name].Reason);
    }

    [TestMethod]
    public void WhatACompilerWritesIsAccepted()
    {
        var classes = string.Concat(Enumerable.Range(0, 90).Select(i => $"public class C{i} : C{i + 1} {{ }} "));
        using var image = new AssemblyImage(TestAssemblies.Compile("Many", "public class B<X> { } public class A : B<A> { public int[,] Two; } " + classes + "public class C90 { }"));
        Assert.IsTrue(image.IsInOrder);
        using var none = new AssemblyImage(TestAssemblies.NativeImage());
        Assert.IsFalse(none.IsInOrder, "A file without metadata has nothing that could be followed.");
    }

    /* The loader */

    /// <summary>What is said about a method that loads a class of the DLL with these types of a library behind its name.</summary>
    /// <param name="change">Made after the DLL was compiled.</param>
    /// <param name="made">Made before it is.</param>
    private static string? Reason(string source, IEnumerable<string> types, Func<byte[], byte[]>? change = null, Func<byte[], byte[]>? made = null)
    {
        var library = TestAssemblies.Compile("Lib", source + " public interface I<X> { }");
        library = made?.Invoke(library) ?? library;
        var bytes = TestAssemblies.Compile("App", $"public static class T {{ public static bool M(int a) {{ if (a < 0) {{ if (U.Has()) throw new System.Exception(\"\"); }} return true; }} }} public class U : {string.Join(", ", types.Select(t => $"I<{t}>"))} {{ public static bool Has() => true; }}", references: library);
        using var directory = TestAssemblies.Beside(library);
        if (change is not null)
        {
            File.WriteAllBytes(Path.Combine(directory.Path, "Lib.dll"), change(library));
        }

        using var image = new AssemblyImage(bytes);
        // The inspection takes no enums from a library that is damaged, and blames nobody.
        var token = Convert.ToInt32(AssemblyInspector.Inspect(image, Path.Combine(directory.Path, "App.dll")).Methods.Single(m => m.Signature.Contains("T::M(", StringComparison.Ordinal)).Token, 16);
        return ProgramExtractor.Extract(image, token, [], beside: directory.Path).Unsupported;
    }

    [TestMethod]
    public void DamagedLibraryIsNamed()
    {
        const string source = "public enum E { A } public static class L { public static void Two(int a, int b) { } }";
        Assert.AreEqual("", Reason(source, ["E"]) ?? "");
        var reason = Reason(source, ["E"], l => ImageChanges.WithSignature(l, md => md.GetMethodDefinition(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "Two"))).Signature, 0x00, 0x7F, 0x01, Int32, Int32));
        StringAssert.Contains(reason, "Lib.dll is damaged: it has a signature that names 127 parameters, type arguments or sizes and ends after 3 bytes");
        StringAssert.Contains(Reason(source, ["E"], ImageChanges.WithDamagedMetadata), "Lib.dll cannot be read: The file is damaged.");
    }

    private const string One = "public class One<X> { } public class Two<X, Y> { } ";

    /// <summary>A type that is put together from so many.</summary>
    private static string Put(int count) => count switch
    {
        1 => "int",
        2 => "One<int>",
        _ => $"Two<{Put((count - 1) / 2)}, {Put(count - 1 - ((count - 1) / 2))}>",
    };

    [TestMethod]
    public void TypeIsPutTogetherFromAThousandOthersAtMost()
    {
        static string? Ask(int count) => Reason(One, [Put(count - 1)]);
        Assert.AreEqual("", Ask(1000) ?? "");
        StringAssert.Contains(Ask(1001), "needs a type that is put together from more than 1000 types;");
    }

    /// <summary>Each class doubles the type argument of the next one.</summary>
    [TestMethod]
    public void ClassesThatDoubleATypeArgumentEndWithTheLimit()
    {
        static string? Ask(int last) => Reason("public class P2<X, Y> { } " + string.Concat(Enumerable.Range(0, last).Select(i => $"public class C{i}<T> : C{i + 1}<P2<T, T>> {{ }} "))
            + $"public class C{last}<T> {{ }}", ["C0<int>"]);
        Assert.AreEqual("", Ask(8) ?? "");
        StringAssert.Contains(Ask(9), "needs a type that is put together from more than 1000 types;");
        StringAssert.Contains(Ask(60), "needs a type that is put together from more than 1000 types;");
    }

    /// <summary>
    /// Each struct names the next one twice, with other type arguments. The C# compiler takes as long for them as the loader did, so it gets classes, and they are made to structs in the library.
    /// </summary>
    [TestMethod]
    public void StructsThatNameEachOtherTwiceEndWithTheLimit()
    {
        static string? Ask(int count)
        {
            string Arguments(int from, string last) => string.Join(", ", Enumerable.Range(from, count - from).Select(i => "T" + i).Append(last));
            var types = Enumerable.Range(0, count).Select(i => $"public sealed class S{i}<{string.Join(", ", Enumerable.Range(0, count).Select(t => "T" + t))}> {{ "
                + (i == count - 1 ? "public int X;" : $"public E<S{i + 1}<{Arguments(1, "int")}>> X; public E<S{i + 1}<{Arguments(1, "System.Guid")}>> Y;") + " } ");
            return Reason("public struct E<X> { public X A; } " + string.Concat(types), [$"S0<{string.Join(", ", Enumerable.Repeat("int", count))}>"], made: l => Structs(l, count));
        }

        Assert.AreEqual("", Ask(4) ?? "");
        StringAssert.Contains(Ask(12), "needs more than 5000 types;");
        StringAssert.Contains(Ask(40), "needs more than 5000 types;");
    }

    /// <summary>The image with the classes <c>S0</c> and so on as structs: in their rows, and wherever the signature of a field names one.</summary>
    private static byte[] Structs(byte[] image, int count)
    {
        using var read = new AssemblyImage(image);
        var md = read.Metadata;
        var value = md.TypeReferences.Single(t => md.StringComparer.Equals(md.GetTypeReference(t).Name, "ValueType"));
        var rows = Enumerable.Range(0, count).Select(i => MetadataTokens.GetRowNumber(md.TypeDefinitions.Single(t => md.StringComparer.Equals(md.GetTypeDefinition(t).Name, $"S{i}`{count}")))).ToList();
        foreach (var row in rows)
        {
            image = ImageChanges.WithRow(image, TableIndex.TypeDef, row, 0, f => f | (int)TypeAttributes.SequentialLayout, size: 4);
            image = ImageChanges.WithRow(image, TableIndex.TypeDef, row, 8, _ => (MetadataTokens.GetRowNumber(value) << 2) | 1);
        }

        var heap = read.Pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.Blob);
        foreach (var field in md.FieldDefinitions.Select(f => md.GetFieldDefinition(f).Signature))
        {
            var size = md.GetBlobReader(field).Length;
            var signature = image.AsSpan(heap + md.GetHeapOffset(field) + (size < 0x80 ? 1 : 2), size);
            foreach (var row in rows)
            {
                // A generic instance of a class by the coded index of its row (ECMA-335 II.23.2.8).
                byte[] instance = [0x15, 0x12, .. CompressedRow(row)];
                if (signature.IndexOf(instance) >= 0)
                {
                    signature[ImageChanges.Only(signature, instance)][1] = 0x11;
                }
            }
        }

        return image;
    }

    private static byte[] CompressedRow(int row)
    {
        var blob = new BlobBuilder();
        blob.WriteCompressedInteger(row << 2);
        return blob.ToArray();
    }

    /// <summary>A class with interfaces that stand for so many types together. Each step is one further type: a class of this interface around the type before.</summary>
    private static string? Needs(int types)
    {
        var names = new List<string>();
        for (var left = types; left > 0; left -= 90)
        {
            names.Add(Enumerable.Range(0, Math.Min(left, 90)).Aggregate("int", (inside, _) => $"N{names.Count}<{inside}>"));
        }

        return Reason(string.Concat(names.Select((_, i) => $"public class N{i}<X> {{ }} ")), names);
    }

    [TestMethod]
    public void MethodNeedsFiveThousandTypesAtMost()
    {
        // The others are those that are always there: the class itself, its base class, each interface and int.
        Assert.AreEqual("", Needs(4937) ?? "");
        StringAssert.Contains(Needs(4938), "needs more than 5000 types;");
    }
}
