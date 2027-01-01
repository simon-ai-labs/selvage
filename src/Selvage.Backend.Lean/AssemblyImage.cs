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

    /// <summary>
    /// What a token names that stands in a body: a type, a member, or nothing. Any four bytes can stand there. The model has numbers of its own for what no assembly
    /// names (<see cref="SyntheticTokens"/>), and one token must not stand for two things.
    /// </summary>
    internal EntityHandle Entity(int token)
        => token >> 24 is 0x01 or 0x02 or 0x04 or 0x06 or 0x0A or 0x1B or 0x2B && (token & 0xFFFFFF) is > 0 and var row && row <= Metadata.GetTableRowCount((TableIndex)(token >> 24)) ? MetadataTokens.EntityHandle(token) : default;

    /// <summary>
    /// Whether the token names a string. The first byte of the heap is not one, and neither is a place inside another string where the length is even: every
    /// entry has one byte behind its characters (ECMA-335 II.24.2.4), also an empty one. The runtime throws there.
    /// </summary>
    internal bool IsText(int token)
    {
        var (at, size) = (token & 0xFFFFFF, Metadata.GetHeapSize(HeapIndex.UserString));
        if (token >> 24 != (int)HandleKind.UserString || at >= size)
        {
            return false;
        }

        var entry = Pe.GetMetadata().GetReader(Metadata.GetHeapMetadataOffset(HeapIndex.UserString) + at, size - at);
        return entry.TryReadCompressedInteger(out var length) && length % 2 == 1 && length <= entry.RemainingBytes;
    }

    /// <summary>The static constructor of the type, null if it has none.</summary>
    internal MethodDefinitionHandle? Initializer(TypeDefinition type)
    {
        foreach (var handle in type.GetMethods())
        {
            if (Metadata.StringComparer.Equals(Metadata.GetMethodDefinition(handle).Name, ".cctor"))
            {
                return handle;
            }
        }

        return null;
    }

    public void Dispose() => Pe.Dispose();
}
