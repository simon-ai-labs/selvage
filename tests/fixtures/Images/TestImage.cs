using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

namespace Selvage.Fixtures;

/// <summary>What tests ask the image of a DLL.</summary>
internal static class TestImage
{
    /// <summary>The token of a method. Throws unless the type has exactly one of this name.</summary>
    public static int Method(byte[] image, string name = "M", string type = "T")
        => Token(image, md => Type(md, type).GetMethods().Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, name)));

    /// <summary>The token of a field. Throws unless the type has one of this name.</summary>
    public static int Field(byte[] image, string name, string type = "T")
        => Token(image, md => Type(md, type).GetFields().Single(f => md.StringComparer.Equals(md.GetFieldDefinition(f).Name, name)));

    public static int Token(byte[] image, Func<MetadataReader, EntityHandle> member)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        return MetadataTokens.GetToken(member(pe.GetMetadataReader()));
    }

    /// <param name="library">Finds what the DLL uses beside .NET.</param>
    public static Assembly Load(byte[] image, Func<AssemblyLoadContext, AssemblyName, Assembly?>? library = null)
    {
        var context = NewContext("test image");
        context.Resolving += library;
        return context.LoadFromStream(new MemoryStream(image, writable: false));
    }

    /// <summary>
    /// A place for a DLL that a test runs in its own process. It is never unloaded: when that happens, the collector of the coverage (Microsoft.CodeCoverage, 17.13.0 and still 18.10.2) closes the standard input of
    /// the process on Linux, or the file that has its number by then. The runtime then cannot start in any child process (0x8007FF07), and every later verification ends in <c>SEL4010</c> (#284).
    /// </summary>
    public static AssemblyLoadContext NewContext(string name) => new(name, isCollectible: false);

    private static TypeDefinition Type(MetadataReader md, string name) => md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.StringComparer.Equals(t.Name, name));
}
