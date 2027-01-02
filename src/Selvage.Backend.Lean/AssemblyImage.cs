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
        _metadata = new(() => Ask(() => Pe.HasMetadata ? Pe.GetMetadataReader() : throw new BadImageFormatException("The file contains no .NET metadata.")));
        _types = new(() => Metadata.TypeDefinitions.ToLookup(t => NameOf(Metadata, t), StringComparer.Ordinal));
        _disorder = new(() => ReferencedAssemblies.DisorderOf(Pe, Metadata));
        _likeness = new(() => ProgramExtractor.LikenessOf(this));
    }

    /// <summary>Reads the file once.</summary>
    public static AssemblyImage Read(string path) => new(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(File.ReadAllBytes(path)));

    public ImmutableArray<byte> Bytes { get; }

    /// <summary>The digest of <see cref="Bytes"/>. It says which DLL a proof is about, so nobody can hand one over.</summary>
    public string Sha256 { get; }

    /// <summary>Whether the bytes are an assembly shows only when it is asked.</summary>
    public PEReader Pe { get; }

    /// <summary>Ends with a <see cref="BadImageFormatException"/> if the bytes are no .NET assembly or are damaged.</summary>
    public MetadataReader Metadata => _metadata.Value;

    /// <summary>The same for everybody who follows the rows and the signatures: it also ends with a <see cref="BadImageFormatException"/> if they have no order or no end (<see cref="Disorder"/>).</summary>
    public MetadataReader Followed => Disorder is { } problem ? throw new BadImageFormatException(problem) : Metadata;

    /// <summary>The types of the assembly by name, in the order of the metadata.</summary>
    internal ILookup<string, TypeDefinitionHandle> Types => _types.Value;

    /// <summary>Why nothing of the DLL can be proven at all; null if nothing speaks against it. Each rule asks, and only the first one goes through the tables.</summary>
    internal string? Disorder => _disorder.Value;

    /// <summary>Whether the bytes are .NET metadata whose rows and signatures have an order and an end. Who needs the file otherwise says why it cannot be read.</summary>
    public bool IsInOrder
    {
        get
        {
            try
            {
                return Disorder is null;
            }
            catch (BadImageFormatException)
            {
                return false;
            }
        }
    }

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

    /// <summary>
    /// The PDB that belongs to the DLL, which lies at <paramref name="dll"/>: a file or a part of it. Null if there is none. One that cannot be read ends with a <see cref="BadImageFormatException"/>.
    /// </summary>
    public MetadataReaderProvider? Symbols(string dll) => Ask(() =>
    {
        if (!Pe.TryOpenAssociatedPortablePdb(dll, p => File.Exists(p) ? new MemoryStream(File.ReadAllBytes(p), writable: false) : null, out var provider, out _))
        {
            return null;
        }

        // The provider keeps this reader, so a damaged header shows here and not at the caller.
        _ = provider!.GetMetadataReader();
        return provider;
    });

    /// <summary>
    /// Opens metadata. For damaged bytes the library throws more than it documents; here all of it means the same. Only the call that opens something may stand in <paramref name="open"/>,
    /// so that no error of this tool is taken for a damaged file.
    /// </summary>
    internal static T Ask<T>(Func<T> open)
    {
        try
        {
            return open();
        }
        catch (Exception e) when (e is OverflowException or ArgumentException or InvalidDataException)
        {
            throw new BadImageFormatException($"The file is damaged. {e.Message}", e);
        }
    }

    public void Dispose() => Pe.Dispose();
}
