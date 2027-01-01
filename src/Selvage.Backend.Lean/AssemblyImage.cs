namespace Selvage.Backend.Lean;

/// <summary>
/// One state of a DLL: its bytes, their digest and the readers over exactly these bytes. All of them belong together and never change, so several rules
/// may read one image side by side. Only its owner disposes of it, when nobody reads it any more.
/// </summary>
/// <remarks>
/// <c>PEReader</c> documents that it can be read from several threads. <c>MetadataReader</c> does not say it; its own caches are published with compare and exchange. Nothing
/// that a rule works out is kept here, only what follows from the bytes.
/// </remarks>
public sealed class AssemblyImage : IDisposable
{
    private readonly Lazy<MetadataReader> _metadata;
    private readonly Lazy<ILookup<string, TypeDefinitionHandle>> _types;
    private readonly Lazy<string?> _disorder;
    private readonly Lazy<string?> _likeness;

    /// <param name="bytes">A copy of them is kept.</param>
    public AssemblyImage(byte[] bytes)
        : this(ImmutableArray.Create(bytes))
    {
    }

    private AssemblyImage(ImmutableArray<byte> bytes)
    {
        Bytes = bytes;
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan()));
        Pe = new PEReader(bytes);
        _metadata = new(() => Pe.GetMetadataReader());
        _types = new(() => Metadata.TypeDefinitions.ToLookup(t => NameOf(Metadata, t), StringComparer.Ordinal));
        _disorder = new(() => ReferencedAssemblies.DisorderOf(Pe));
        _likeness = new(() => ProgramExtractor.LikenessOf(this));
    }

    /// <summary>Reads the file once.</summary>
    public static AssemblyImage Read(string path) => new(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(File.ReadAllBytes(path)));

    public ImmutableArray<byte> Bytes { get; }

    /// <summary>The digest of <see cref="Bytes"/>. It says which DLL a proof is about, so nobody can hand one over.</summary>
    public string Sha256 { get; }

    /// <summary>Whether the bytes are an assembly shows only when it is asked.</summary>
    public PEReader Pe { get; }

    public MetadataReader Metadata => _metadata.Value;

    /// <summary>The types of the assembly by name, in the order of the metadata.</summary>
    internal ILookup<string, TypeDefinitionHandle> Types => _types.Value;

    /// <summary>Why nothing of the DLL can be proven at all; null if nothing speaks against it. Each rule asks, and only the first one goes through the tables.</summary>
    internal string? Disorder => _disorder.Value;

    /// <summary>Which name in the metadata could be taken for another one; null if there is none. Each rule asks, and only the first one goes through the names.</summary>
    internal string? Likeness => _likeness.Value;

    /// <summary>The name with its namespace and the types around it, as <c>N.T/C</c>.</summary>
    public static string NameOf(MetadataReader md, TypeDefinitionHandle handle)
    {
        var type = md.GetTypeDefinition(handle);
        var name = md.GetString(type.Name);
        var space = md.GetString(type.Namespace);
        return type.GetDeclaringType() is { IsNil: false } outer ? NameOf(md, outer) + "/" + name : space.Length == 0 ? name : space + "." + name;
    }

    /// <summary>The name of a method of the assembly with its type, as <c>N.T::M</c>.</summary>
    internal string MethodName(int token)
    {
        var definition = Metadata.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
        return NameOf(Metadata, definition.GetDeclaringType()) + "::" + Metadata.GetString(definition.Name);
    }

    public void Dispose() => Pe.Dispose();
}
