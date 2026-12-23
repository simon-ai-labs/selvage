using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Selvage.Fixtures;

/// <summary>A method of the IL tests of ILVerify. <see cref="IsValid"/> is what its name says; <see cref="Token"/> is the method it is about.</summary>
internal sealed record IlCase(string File, string Name, bool IsValid, byte[] Assembly, int Token)
{
    public override string ToString() => $"{File}/{Name}";
}

/// <summary>
/// The IL tests of ILVerify, assembled by <c>eng/conformance/ilverify.py</c>. The names follow the rules in <c>TestDataLoader.cs</c> of
/// dotnet/runtime: <c>X_Valid</c>, <c>X_Invalid_Errors</c>, and <c>special.X.name_...</c> as an empty method that stands for the one called
/// <c>name</c> with the same signature.
/// </summary>
internal static class IlVerification
{
    public static List<IlCase> Read(string root)
    {
        using var archive = ZipFile.OpenRead(Path.Combine(root, "tests", "fixtures", "ILVerification", "ILVerification.zip"));
        return archive.Entries.SelectMany(Cases).ToList();
    }

    private static List<IlCase> Cases(ZipArchiveEntry entry)
    {
        using var content = new MemoryStream();
        using (var stream = entry.Open())
        {
            stream.CopyTo(content);
        }

        var image = content.ToArray();
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var cases = new List<IlCase>();
        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            var name = md.GetString(method.Name);
            var label = name.Split("_Validation_")[0];
            var valid = label.LastIndexOf("_Valid", StringComparison.Ordinal);
            var end = valid >= 0 ? valid : label.LastIndexOf("_Invalid", StringComparison.Ordinal);
            if (end >= 0)
            {
                cases.Add(new IlCase(Path.GetFileNameWithoutExtension(entry.Name), name, valid >= 0, image, MetadataTokens.GetToken(Subject(md, handle, label[..end]))));
            }
        }

        return cases;
    }

    private static MethodDefinitionHandle Subject(MetadataReader md, MethodDefinitionHandle handle, string name)
    {
        if (name.Split('.', 3) is not ["special", _, var other])
        {
            return handle;
        }

        var method = md.GetMethodDefinition(handle);
        var signature = md.GetBlobBytes(method.Signature);
        return md.GetTypeDefinition(method.GetDeclaringType()).GetMethods().Single(h => md.GetMethodDefinition(h) is var m
            && md.StringComparer.Equals(m.Name, other) && md.GetBlobBytes(m.Signature).AsSpan().SequenceEqual(signature));
    }
}
