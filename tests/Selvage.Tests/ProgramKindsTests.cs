namespace Selvage.Tests;

/// <summary>What a type in the metadata is, asked without a program (<see cref="ProgramKinds"/>).</summary>
// issue 497
[TestClass]
public sealed class ProgramKindsTests
{
    private const string Source = """
        using System; using System.Collections.Generic;
        public enum Color : byte { Red }
        public struct Point { public int X; }
        public class Open;
        public sealed class Closed { public string Name; public List<string> Names; public Closed[] Others; public Open[] Any; public Point? At; public DayOfWeek Day; }
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("Kinds", Source);

    private static ProgramKind Field(MetadataReader md, ProgramKinds kinds, string name)
        => md.GetFieldDefinition(md.FieldDefinitions.Single(f => md.StringComparer.Equals(md.GetFieldDefinition(f).Name, name))).DecodeSignature(kinds, []);

    private static int Class(MetadataReader md, string name)
        => MetadataTokens.GetToken(md.TypeDefinitions.Single(t => md.StringComparer.Equals(md.GetTypeDefinition(t).Name, name)));

    [TestMethod]
    public void AStringIsAnObjectWithoutStringsAndOneOfItsOwnWithThem()
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var kinds = new ProgramKinds(md);
        var strings = kinds.WithStrings();

        Assert.AreEqual(0, Field(md, kinds, "Name").Class);
        Assert.AreEqual(ProgramStrings.Class, Field(md, strings, "Name").Class);
        Assert.AreEqual(ProgramShape.Reference, Field(md, kinds, "Names").Shape);
        Assert.AreEqual(ProgramShape.List, Field(md, strings, "Names").Shape);
        Assert.AreEqual(ProgramStrings.Class, Field(md, strings.WithStrings(), "Name").Class);
    }

    /// <summary>The numbers of the types belong to the program, what a reader came across belongs to the reader.</summary>
    [TestMethod]
    public void TheSameTypesHaveTheSameNumbersAndEachReaderNotesItsOwn()
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var foreign = new Dictionary<string, ProgramKind> { ["System.DayOfWeek"] = ProgramKind.Int32 };
        var kinds = new ProgramKinds(md, foreign, texts: false);
        var strings = kinds.WithStrings();

        Assert.AreSame(kinds.Types, strings.Types);
        foreach (var field in new[] { "Name", "Names", "Others", "Any", "At" })
        {
            Assert.AreEqual(Field(md, kinds, field).Type, Field(md, strings, field).Type, field);
        }

        Assert.AreNotEqual(Field(md, kinds, "Others").Type, Field(md, kinds, "Any").Type);
        Assert.IsEmpty(kinds.ForeignEnums);
        Assert.IsFalse(kinds.NamesOther);
        Assert.AreEqual(ProgramShape.Int32, Field(md, strings, "Day").Shape);
        CollectionAssert.AreEqual(new[] { "System.DayOfWeek" }, strings.ForeignEnums.ToArray());
        Assert.IsTrue(strings.NamesOther);
        Assert.IsEmpty(kinds.ForeignEnums);
        Assert.IsFalse(kinds.NamesOther);

        var fresh = strings.WithStrings();
        Assert.IsEmpty(fresh.Defined);
        Assert.IsEmpty(fresh.ForeignEnums);
        Assert.AreNotEqual(kinds.Types, new ProgramKinds(md).Types);
    }

    [TestMethod]
    public void EachTypeOfTheAssemblyHasItsKind()
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var kinds = new ProgramKinds(md);

        Assert.IsTrue(kinds.IsStruct(Class(md, "Point")));
        Assert.IsFalse(kinds.IsStruct(Class(md, "Closed")));
        Assert.IsFalse(kinds.IsStruct(0), "Class 0 stands for an object nothing is known about.");
        Assert.AreEqual(ProgramShape.Byte, kinds.Named(MetadataTokens.EntityHandle(Class(md, "Color"))).Shape);
        Assert.AreEqual(ProgramShape.Array, Field(md, kinds, "Others").Shape);
        Assert.AreEqual(ProgramShape.Reference, Field(md, kinds, "Any").Shape, "An array of a class that can have derived ones may hold them.");
        Assert.AreEqual(ProgramKind.Other, Field(md, kinds, "Day") with { Type = 0 }, "Without the enums of other assemblies the value is unknown.");
    }

    [TestMethod]
    public void ThereIsNoReaderWithoutMetadata()
    {
        using var image = new AssemblyImage(Image);

        Assert.ThrowsExactly<ArgumentNullException>(() => new ProgramKinds(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new ProgramKinds(image.Metadata, null!, texts: false));
    }
}
