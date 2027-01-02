namespace Selvage.Tests;

/// <summary>A change of a DLL goes to the place it means, or nowhere.</summary>
// issue 531
[TestClass]
public sealed class ImageChangesTests
{
    private const string Source = """
        public abstract class Shape { public abstract int Area(); public int F; }
        public class Box : Shape, System.IDisposable { public override int Area() => 1; void System.IDisposable.Dispose() { } }
        public static class T
        {
            public static readonly string S = new string('a', 3);
            public static int M(int a) { var b = new Box(); b.F = a; return One(a) + Two(a) + b.F; }
            public static int D(int a) => Two(a);
            public static int One(int a) => a + 1;
            public static int Two(int a) => a + 2;
            public static int Same(int a) => a + 2;
            public static string Trimmed(string a) => a.Trim();
        }
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("Changes", Source);

    private static int Method(string name, string type = "T") => TestImage.Method(Image, name, type);

    /// <summary>Before the functions moved: the old and the new ones give the same bytes.</summary>
    [TestMethod]
    public void TheNewFunctionsChangeTheSameBytes()
    {
        var (m, one, field) = (Method("M"), Method("One"), TestImage.Field(Image, "F", "Shape"));
        static BlobHandle Trim(MetadataReader md) => md.GetMemberReference(md.MemberReferences.Single(r => md.StringComparer.Equals(md.GetMemberReference(r).Name, "Trim"))).Signature;
        (byte[] Old, byte[] New)[] pairs =
        [
            (TestAssemblies.WithCliHeader(Image, CorFlags.ILLibrary, 148), ImageChanges.WithCliHeader(Image, CorFlags.ILLibrary, 148)),
            (TestAssemblies.WithMachine(Image, 7), ImageChanges.WithMachine(Image, 7)),
            (TestAssemblies.WithMethodFlags(Image, m, MethodImplAttributes.Synchronized, MethodAttributes.Final, MethodAttributes.Public), ImageChanges.WithMethodFlags(Image, m, MethodImplAttributes.Synchronized, MethodAttributes.Final, MethodAttributes.Public)),
            (TestAssemblies.WithToken(Image, m, ProgramOp.Call, t => t + 1), ImageChanges.WithToken(Image, m, ProgramOp.Call, t => t + 1)),
            (TestAssemblies.WithToken(Image, one, ProgramOp.Core, t => t + 1), ImageChanges.WithToken(Image, one, ProgramOp.Core, t => t + 1)),
            (TestAssemblies.WithLocals(Image, m, 5), ImageChanges.WithLocals(Image, m, 5)),
            (TestAssemblies.WithCode(Image, one, "17", "18"), ImageChanges.WithCode(Image, one, "17", "18")),
            (TestAssemblies.WithTypeFlag(Image, "Box", TypeAttributes.Sealed), ImageChanges.WithTypeFlag(Image, "Box", TypeAttributes.Sealed)),
            (TestAssemblies.WithRow(Image, TableIndex.MethodDef, 2, 8, n => n + 1), ImageChanges.WithRow(Image, TableIndex.MethodDef, 2, 8, n => n + 1)),
            (TestAssemblies.WithRow(Image, TableIndex.MethodDef, 2, 0, n => ~n, 4), ImageChanges.WithRow(Image, TableIndex.MethodDef, 2, 0, n => ~n, 4)),
            (TestAssemblies.WithSignature(Image, Trim, 0x20, 0), ImageChanges.WithSignature(Image, Trim, 0x20, 0)),
            (TestAssemblies.WithFieldFlag(Image, field, FieldAttributes.Static), ImageChanges.WithFieldFlag(Image, field, FieldAttributes.Static)),
            (TestAssemblies.WithReference(Image, "System.Private.CoreLib", "1.2.3.4", "0102030405060708", "Box"), ImageChanges.WithReference(Image, "System.Private.CoreLib", "1.2.3.4", "0102030405060708", "Box")),
            (TestAssemblies.WithInstruction(Image, m, ILOpCode.Stfld, ILOpCode.Ldflda), ImageChanges.WithInstruction(Image, m, ILOpCode.Stfld, ILOpCode.Ldflda)),
            (TestAssemblies.WithInstruction(Image, m, ILOpCode.Stfld, ILOpCode.Stfld, 77), ImageChanges.WithInstruction(Image, m, ILOpCode.Stfld, ILOpCode.Stfld, 77)),
            (TestAssemblies.WithParent(Image, "Trim", MetadataTokens.TypeDefinitionHandle(2)), ImageChanges.WithParent(Image, "Trim", MetadataTokens.TypeDefinitionHandle(2))),
            (TestAssemblies.WithOverride(Image, "Box", MetadataTokens.MethodDefinitionHandle(1)), ImageChanges.WithOverride(Image, "Box", MetadataTokens.MethodDefinitionHandle(1))),
            (TestAssemblies.WithOverride(Image, "Box", MetadataTokens.MethodDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(3)), ImageChanges.WithOverride(Image, "Box", MetadataTokens.MethodDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(3))),
            (TestAssemblies.WithDamagedMetadata(Image), ImageChanges.WithDamagedMetadata(Image)),
        ];
        foreach (var (pair, i) in pairs.Select((p, i) => (p, i)))
        {
            Assert.IsFalse(pair.Old.AsSpan().SequenceEqual(Image), $"The function {i} changes something.");
            Assert.IsTrue(pair.Old.AsSpan().SequenceEqual(pair.New), $"The function {i} gives other bytes.");
        }
    }

    [TestMethod]
    public void ARowIsThatOfItsToken()
    {
        var token = TestImage.Field(Image, "F", "Shape");
        Assert.AreEqual(FieldAttributes.Public, (FieldAttributes)BitConverter.ToUInt16(Image.AsSpan(ImageChanges.Row(Image, token))));
        var fields = TestImage.Token(Image, md => MetadataTokens.FieldDefinitionHandle(md.FieldDefinitions.Count));
        _ = ImageChanges.Row(Image, fields);
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Row(Image, fields + 1));
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Row(Image, 0x04000000));
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Row(Image, 0x2C000001), "The table has no row at all.");
    }

    /// <summary>The compiler gives two small methods with the same code one body, unless it is told to compile deterministically.</summary>
    [TestMethod]
    public void ABodyBelongsToOneMethod()
    {
        Assert.AreNotEqual(ImageChanges.Body(Image, Method("Two")), ImageChanges.Body(Image, Method("Same")));
        CollectionAssert.AreEqual(Image[ImageChanges.Body(Image, Method("Two"))], Image[ImageChanges.Body(Image, Method("Same"))]);
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Body(Image, Method("Area", "Shape")), "It has none.");

        var address = BitConverter.ToInt32(Image.AsSpan(ImageChanges.Row(Image, Method("Two"))));
        var shared = ImageChanges.WithRow(Image, TableIndex.MethodDef, Method("One") & 0xFFFFFF, 0, _ => address, size: 4);
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Body(shared, Method("Two")));
        Assert.AreEqual(ImageChanges.Body(Image, Method("Same")), ImageChanges.Body(shared, Method("Same")), "Neighbouring case.");
    }

    [TestMethod]
    public void AnOperandIsThatOfTheNumberedInstruction()
    {
        Assert.AreEqual(Method("One"), BitConverter.ToInt32(Image.AsSpan(ImageChanges.Operand(Image, Method("M"), ProgramOp.Call))));
        Assert.AreEqual(Method("Two"), BitConverter.ToInt32(Image.AsSpan(ImageChanges.Operand(Image, Method("M"), ProgramOp.Call, 1))));
        Assert.HasCount(2, ImageChanges.Operands(Image, Method("M"), ProgramOp.Call));
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Operand(Image, Method("M"), ProgramOp.Call, 2));
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Operand(Image, Method("One"), ProgramOp.Call));
    }

    [TestMethod]
    public void AnInstructionGetsTheOperandOfAnotherMethod()
    {
        var changed = ImageChanges.AsIn(Image, ProgramOp.Call, Method("M"), Method("D"));
        Assert.AreEqual(Method("Two"), BitConverter.ToInt32(changed.AsSpan(ImageChanges.Operand(changed, Method("M"), ProgramOp.Call))));
        var second = ImageChanges.AsIn(Image, ProgramOp.Call, Method("D"), Method("M"), fromNumber: 0);
        Assert.AreEqual(Method("One"), BitConverter.ToInt32(second.AsSpan(ImageChanges.Operand(second, Method("D"), ProgramOp.Call))));
    }

    [TestMethod]
    public void OnlyBytesThatStandThereOnceHaveAPlace()
    {
        Assert.AreEqual(1..3, ImageChanges.Only([1, 2, 3, 2], [2, 3]));
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Only([1, 2, 3, 2], [2]), "They stand there twice.");
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Only([2, 2, 2], [2, 2]), "They stand there twice, one over the other.");
        Assert.ThrowsExactly<InvalidOperationException>(() => ImageChanges.Only([1, 2, 3, 2], [3, 3]), "They are not there.");
        CollectionAssert.AreEqual(new byte[] { 1, 9, 8, 2 }, ImageChanges.WithBytes([1, 2, 3, 2], "0203", "0908"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ImageChanges.WithBytes([1, 2, 3], "0203", "09"));
    }

    /// <summary>The name is put together here so that this file does not find itself by it.</summary>
    [TestMethod]
    public void PlacesInTheMetadataAreComputedInTheFixturesOnly()
    {
        const string marker = "GetTable" + "MetadataOffset";
        var root = Path.Combine(Repo.Root, "tests");
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains(marker, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Where(f => !f.StartsWith("fixtures/", StringComparison.Ordinal)).ToArray();
        CollectionAssert.AreEqual(Array.Empty<string>(), found, string.Join(", ", found));
    }
}
