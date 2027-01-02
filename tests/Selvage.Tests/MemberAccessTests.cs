namespace Selvage.Tests;

/// <summary>Access within an assembly, as ECMA-335 I.8.5.3 says it, asked without reading a program (<see cref="MemberAccess"/>).</summary>
// issue 497
[TestClass]
public sealed class MemberAccessTests
{
    private const string Source = """
        public class Base
        {
            private int hidden; protected int inherited; internal int shared; public int open; private protected int both; protected internal int either;
            private static void Hidden() { }
            private class Inner { public int Deep; public class Core; }
            protected class Passed;
            private class Uses { public static object Make() => System.Array.Empty<Inner>(); public static object List() => new System.Collections.Generic.List<Inner>(); }
        }
        public class Derived : Base { public class Nested; }
        public class Far : Derived;
        public class Stranger;
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("Access", Source);

    private static string Short(MetadataReader md, TypeDefinitionHandle type) => AssemblyImage.NameOf(md, type);

    private static TypeDefinitionHandle Type(MetadataReader md, string name) => md.TypeDefinitions.Single(t => Short(md, t) == name);

    private static EntityHandle Member(MetadataReader md, string type, string name)
    {
        var definition = md.GetTypeDefinition(Type(md, type));
        return definition.GetFields().Where(f => md.StringComparer.Equals(md.GetFieldDefinition(f).Name, name)).Select(f => (EntityHandle)f)
            .Concat(definition.GetMethods().Where(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, name)).Select(m => (EntityHandle)m)).Single();
    }

    [TestMethod]
    [DataRow("hidden", "Base Base/Inner Base/Inner/Core")]
    [DataRow("Hidden", "Base Base/Inner Base/Inner/Core")]
    [DataRow("inherited", "Base Base/Inner Base/Inner/Core Derived Derived/Nested Far")]
    [DataRow("both", "Base Base/Inner Base/Inner/Core Derived Derived/Nested Far")]
    [DataRow("shared", "Base Base/Inner Base/Inner/Core Derived Derived/Nested Far Stranger")]
    [DataRow("either", "Base Base/Inner Base/Inner/Core Derived Derived/Nested Far Stranger")]
    [DataRow("open", "Base Base/Inner Base/Inner/Core Derived Derived/Nested Far Stranger")]
    public void AMemberIsThereForTheTypesItsAccessNames(string member, string allowed)
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var access = new MemberAccess(md, new ProgramKinds(md));
        foreach (var from in new[] { "Base", "Base/Inner", "Base/Inner/Core", "Derived", "Derived/Nested", "Far", "Stranger" })
        {
            Assert.AreEqual(allowed.Split(' ').Contains(from) ? null : $"X::M has no access to Base::{member} (IL offset 7); the runtime throws there.",
                access.ToMember(Member(md, "Base", member), Type(md, from), "X::M", 7), from);
        }
    }

    /// <summary>A public member of a private type is hidden with its type, however deep that stands.</summary>
    [TestMethod]
    [DataRow("Base/Inner", "Base Base/Uses", "Derived Stranger")]
    [DataRow("Base/Inner/Core", "Base Base/Inner", "Far Stranger")]
    [DataRow("Base/Passed", "Base Derived/Nested Far", "Stranger")]
    [DataRow("Derived/Nested", "Base Stranger", "")]
    public void ANestedTypeIsSeenOnlyThroughTheTypesAroundIt(string type, string allowed, string refused)
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var access = new MemberAccess(md, new ProgramKinds(md));
        foreach (var from in allowed.Split(' '))
        {
            Assert.IsNull(access.ToType(Type(md, type), Type(md, from), "X::M", 0), from);
            Assert.IsTrue(access.IsVisible(Type(md, type), Type(md, from)));
        }

        foreach (var from in refused.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.AreEqual($"X::M has no access to {type} (IL offset 3); the runtime throws there.", access.ToType(Type(md, type), Type(md, from), "X::M", 3));
            Assert.IsFalse(access.IsVisible(Type(md, type), Type(md, from)));
        }
    }

    [TestMethod]
    public void AMemberIsHiddenWithItsType()
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var access = new MemberAccess(md, new ProgramKinds(md));

        Assert.IsNull(access.ToMember(Member(md, "Base/Inner", "Deep"), Type(md, "Base"), "X::M", 0));
        Assert.AreEqual("X::M has no access to Base/Inner::Deep (IL offset 0); the runtime throws there.", access.ToMember(Member(md, "Base/Inner", "Deep"), Type(md, "Derived"), "X::M", 0));
    }

    /// <summary>The runtime asks for access to the type arguments of a generic method and of the type a member belongs to. Nothing is said here about the member of the other assembly itself.</summary>
    [TestMethod]
    public void ATypeArgumentHasToBeVisibleToo()
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var access = new MemberAccess(md, new ProgramKinds(md));
        EntityHandle[] members = [MetadataTokens.MethodSpecificationHandle(1), md.MemberReferences.Single(m => md.GetMemberReference(m).Parent.Kind == HandleKind.TypeSpecification)];
        foreach (var member in members)
        {
            Assert.IsNull(access.ToMember(member, Type(md, "Base/Uses"), "X::M", 1));
            Assert.AreEqual("X::M has no access to Base/Inner (IL offset 1); the runtime throws there.", access.ToMember(member, Type(md, "Stranger"), "X::M", 1));
        }

        Assert.IsNull(access.ToMember(md.MemberReferences.First(m => md.GetMemberReference(m).Parent.Kind == HandleKind.TypeReference), Type(md, "Stranger"), "X::M", 1));
    }

    [TestMethod]
    public void ATypeDerivesFromThoseAboveIt()
    {
        using var image = new AssemblyImage(Image);
        var md = image.Metadata;
        var access = new MemberAccess(md, new ProgramKinds(md));

        Assert.IsTrue(access.Derives(Type(md, "Far"), Type(md, "Base")));
        Assert.IsFalse(access.Derives(Type(md, "Base"), Type(md, "Far")));
        Assert.IsFalse(access.Derives(Type(md, "Base"), Type(md, "Base")));
        Assert.IsFalse(access.Derives(Type(md, "Derived/Nested"), Type(md, "Derived")));
    }
}
