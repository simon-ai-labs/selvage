using System.Runtime.Loader;

namespace Selvage.Tests;

/// <summary>
/// Small assemblies compiled in the test as subjects for inspection and probe runs.
/// They contain exactly the shapes (signatures, attributes, behaviour) a test needs and
/// have nothing to do with the sample projects.
/// </summary>
internal static class TestAssemblies
{
    internal static readonly MetadataReference[] Runtime =
    [
        .. new[] { typeof(object), typeof(Console), typeof(System.Runtime.GCSettings), typeof(List<>), typeof(System.Collections.Generic.Dictionary<,>), typeof(Stack<>), typeof(Enumerable), typeof(System.Collections.Immutable.ImmutableArray), typeof(System.Numerics.BigInteger) }
            .Select(t => t.Assembly.Location).Distinct(StringComparer.Ordinal).Select(l => MetadataReference.CreateFromFile(l)),
        MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")),
    ];

    /// <param name="references">Libraries; a source can also name them through the alias <c>Lib</c>, which tells their types from its own, and each one through its name.</param>
    public static byte[] Compile(string name, string source, OutputKind kind = OutputKind.DynamicallyLinkedLibrary,
        OptimizationLevel optimization = OptimizationLevel.Release, params byte[][] references)
        => Compile(name, source, Platform.AnyCpu, kind, optimization, references);

    private static string NameOf(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        return md.GetString(md.GetAssemblyDefinition().Name);
    }

    /// <param name="platform">The architecture for the header, as <c>PlatformTarget</c> gives it.</param>
    public static byte[] Compile(string name, string source, Platform platform, OutputKind kind = OutputKind.DynamicallyLinkedLibrary,
        OptimizationLevel optimization = OptimizationLevel.Release, params byte[][] references)
    {
        var compilation = CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            // A library takes the place of the one of .NET with its name.
            [.. Runtime.Where(r => !references.Any(l => NameOf(l) == Path.GetFileNameWithoutExtension(r.Display))), .. references.Select(r => MetadataReference.CreateFromImage(r).WithAliases(["global", "Lib", NameOf(r)]))],
            new CSharpCompilationOptions(kind, optimizationLevel: optimization, platform: platform, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Disable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException("The test subject cannot be compiled: "
                + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        return stream.ToArray();
    }

    /// <summary>A directory with these libraries, each under its own name, as it is next to a DLL that uses them. The caller removes it.</summary>
    public static TempDirectory Beside(params byte[][] libraries)
    {
        var directory = new TempDirectory();
        foreach (var library in libraries)
        {
            using var pe = new PEReader(new MemoryStream(library, writable: false));
            var md = pe.GetMetadataReader();
            File.WriteAllBytes($"{directory.Path}{Path.DirectorySeparatorChar}{md.GetString(md.GetAssemblyDefinition().Name)}.dll", library);
        }

        return directory;
    }

    /// <summary>Why the extractor refuses the method, or nothing if it takes it.</summary>
    /// <param name="libraries">What lies next to the DLL.</param>
    public static string? Refusal(byte[] image, byte[][] libraries, string method = "M", string type = "T", Func<string, BigInteger>? texts = null)
    {
        using var directory = Beside(libraries);
        return ProgramExtractor.Extract(image, TestImage.Method(image, method, type), [], texts: texts, beside: directory.Path).Unsupported;
    }

    /// <summary>What .NET does with <c>T.M</c>: the name of the exception, or the result.</summary>
    public static string Run(byte[] image, byte[][] libraries, params object?[] arguments)
        => Run(image, (c, name) => libraries.Where(l => NameOf(l) == name.Name).Select(l => c.LoadFromStream(new MemoryStream(l))).FirstOrDefault(), arguments);

    /// <param name="library">Finds what the DLL uses beside .NET.</param>
    public static string Run(byte[] image, Func<AssemblyLoadContext, AssemblyName, Assembly?> library, params object?[] arguments)
    {
        try
        {
            return TestImage.Load(image, library).GetType("T")!.GetMethod("M")!.Invoke(null, arguments)!.ToString()!;
        }
        catch (TargetInvocationException e)
        {
            return e.InnerException!.GetType().Name;
        }
    }

    /// <summary>The source with another text in the place of every such one. Throws if there is none, because the source would stay as it is without a word.</summary>
    public static string Replaced(string source, string from, string to)
        => source.Contains(from, StringComparison.Ordinal) ? source.Replace(from, to, StringComparison.Ordinal) : throw new ArgumentException($"The source has no '{from}'.", nameof(from));

    /// <summary>
    /// The image with another CLI header (ECMA-335 II.25.3.3): its flags, and the size of the managed native header,
    /// the directory in which a ReadyToRun image names its native code.
    /// </summary>
    public static byte[] WithCliHeader(byte[] image, CorFlags flags, int nativeHeaderSize)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var header = pe.PEHeaders.CorHeaderStartOffset;
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((int)flags).CopyTo(changed, header + 16);
        BitConverter.GetBytes(nativeHeaderSize).CopyTo(changed, header + 68);
        return changed;
    }

    /// <summary>The image with another architecture in its header (ECMA-335 II.25.2.2), also one that no compiler writes there.</summary>
    public static byte[] WithMachine(byte[] image, int machine)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((ushort)machine).CopyTo(changed, pe.PEHeaders.CoffHeaderStartOffset);
        return changed;
    }

    /// <summary>
    /// A portable PDB without its last document. The table of the documents is the first of a PDB (ECMA-335 II.24.2.6: 24 bytes, then the number of rows of every table, then the tables).
    /// The others move up by one row, and the rest stays where it is.
    /// </summary>
    public static byte[] WithoutLastDocument(byte[] pdb)
    {
        using var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(pdb, writable: false));
        var md = provider.GetMetadataReader();
        var tables = Enum.GetValues<TableIndex>().Where(t => md.GetTableRowCount(t) > 0).ToList();
        var start = md.GetTableMetadataOffset(TableIndex.Document);
        var size = md.GetTableRowSize(TableIndex.Document);
        var last = start + (md.Documents.Count - 1) * size;
        var end = tables.Max(t => md.GetTableMetadataOffset(t) + md.GetTableRowCount(t) * md.GetTableRowSize(t));
        byte[] changed = [.. pdb.AsSpan(0, last), .. pdb.AsSpan((last + size)..end), .. new byte[size], .. pdb.AsSpan(end)];
        BitConverter.GetBytes(md.Documents.Count - 1).CopyTo(changed, start - tables.Count * sizeof(int));
        return changed;
    }

    /// <summary>The image with other flags at one method (ECMA-335 II.22.26), also such as no compiler writes.</summary>
    public static byte[] WithMethodFlags(byte[] image, int methodToken, MethodImplAttributes implementation, MethodAttributes added = 0, MethodAttributes removed = 0)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MethodDef) + ((methodToken & 0xFFFFFF) - 1) * md.GetTableRowSize(TableIndex.MethodDef);
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((ushort)implementation).CopyTo(changed, row + 4);
        BitConverter.GetBytes((ushort)((BitConverter.ToUInt16(image, row + 6) | (ushort)added) & ~(ushort)removed)).CopyTo(changed, row + 6);
        return changed;
    }

    /// <summary>The image with another token as the operand of the first such instruction of a method. The new one is made from the old one.</summary>
    public static byte[] WithToken(byte[] image, int methodToken, ProgramOp op, Func<int, int> token)
        => WithBytes(image, methodToken, body => 12 - (body[0] % 4 == 2 ? 11 : 0) - 4 + ProgramDecoder.Decode(body, true).Code!.Instructions.First(i => i.Op == op).Next, token);

    /// <summary>The image with another token for the local variables in the header of a method (ECMA-335 II.25.4.3).</summary>
    public static byte[] WithLocals(byte[] image, int methodToken, int token) => WithBytes(image, methodToken, _ => 8, _ => token);

    /// <summary>The image with other bytes in the place of every such sequence in the body of a method.</summary>
    public static byte[] WithCode(byte[] image, int methodToken, string from, string to)
    {
        var (at, size) = Body(image, methodToken);
        var (old, replacement) = (Convert.FromHexString(from), Convert.FromHexString(to));
        var changed = (byte[])image.Clone();
        var body = changed.AsSpan(at, size);
        var count = 0;
        for (var next = body.IndexOf(old); next >= 0; next = body.IndexOf(old))
        {
            replacement.CopyTo(body[next..]);
            body = body[(next + old.Length)..];
            count++;
        }

        return count > 0 && old.Length == replacement.Length ? changed : throw new InvalidOperationException($"The body has no {from}.");
    }

    private static byte[] WithBytes(byte[] image, int methodToken, Func<byte[], int> place, Func<int, int> token)
    {
        var (at, size) = Body(image, methodToken);
        var changed = (byte[])image.Clone();
        var operand = changed.AsSpan(at + place(image[at..(at + size)]), 4);
        BinaryPrimitives.WriteInt32LittleEndian(operand, token(BinaryPrimitives.ReadInt32LittleEndian(operand)));
        return changed;
    }

    /// <summary>Where the body of a method stands in the file, with its header.</summary>
    private static (int At, int Size) Body(byte[] image, int methodToken)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var address = pe.GetMetadataReader().GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(methodToken & 0xFFFFFF)).RelativeVirtualAddress;
        var size = pe.GetMethodBody(address).Size;
        return pe.PEHeaders.TryGetDirectoryOffset(new DirectoryEntry(address, size), out var at) ? (at, size) : throw new InvalidOperationException("The body is not in the file.");
    }

    /// <summary>The image with a further flag at one type (ECMA-335 II.22.37).</summary>
    public static byte[] WithTypeFlag(byte[] image, string type, TypeAttributes added)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var number = MetadataTokens.GetRowNumber(md.TypeDefinitions.Single(t => md.StringComparer.Equals(md.GetTypeDefinition(t).Name, type)));
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.TypeDef) + (number - 1) * md.GetTableRowSize(TableIndex.TypeDef);
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes(BitConverter.ToUInt32(image, row) | (uint)added).CopyTo(changed, row);
        return changed;
    }

    /// <summary>The image with another number in a row of a table, also as no compiler writes it. The new one is made from the old one.</summary>
    public static byte[] WithRow(byte[] image, TableIndex table, int row, int offset, Func<int, int> number, int size = 2)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var at = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(table) + (row - 1) * md.GetTableRowSize(table) + offset;
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes(number(size == 2 ? BitConverter.ToUInt16(image, at) : BitConverter.ToInt32(image, at))).AsSpan(0, size).CopyTo(changed.AsSpan(at));
        return changed;
    }

    /// <summary>The number of two bytes in a row of a table.</summary>
    public static int ReadRow(byte[] image, TableIndex table, int row, int offset)
    {
        var read = 0;
        WithRow(image, table, row, offset, n => read = n);
        return read;
    }

    /// <summary>The image with other bytes in a signature, not more than it has. All members with the same signature get them.</summary>
    public static byte[] WithSignature(byte[] image, Func<MetadataReader, BlobHandle> signature, params byte[] bytes)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var at = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.Blob) + md.GetHeapOffset(signature(md));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes.Length, image[at]);
        var changed = (byte[])image.Clone();
        changed[at] = (byte)bytes.Length;
        bytes.CopyTo(changed, at + 1);
        return changed;
    }

    /// <summary>The image with one flag of a field (ECMA-335 II.22.15) turned round, also as no compiler writes it.</summary>
    public static byte[] WithFieldFlag(byte[] image, int fieldToken, FieldAttributes turned)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.Field) + ((fieldToken & 0xFFFFFF) - 1) * md.GetTableRowSize(TableIndex.Field);
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((ushort)(BitConverter.ToUInt16(image, row) ^ (ushort)turned)).CopyTo(changed, row);
        return changed;
    }

    /// <summary>
    /// The image with another reference to an assembly (ECMA-335 II.22.5) in the place of the one called <paramref name="name"/>: another version, another
    /// public key token, or another name, which has to stand in the metadata already, for example as that of a type.
    /// </summary>
    public static byte[] WithReference(byte[] image, string name, string? version = null, string? key = null, string? renamed = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var handle = md.AssemblyReferences.Single(r => md.StringComparer.Equals(md.GetAssemblyReference(r).Name, name));
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.AssemblyRef) + (MetadataTokens.GetRowNumber(handle) - 1) * md.GetTableRowSize(TableIndex.AssemblyRef);
        var changed = (byte[])image.Clone();
        if (version is not null)
        {
            var parts = version.Split('.').Select(p => ushort.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            for (var i = 0; i < parts.Length; i++)
            {
                BitConverter.GetBytes(parts[i]).CopyTo(changed, row + 2 * i);
            }
        }

        if (key is not null)
        {
            // One byte with the length stands in front of the token.
            var blob = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.Blob) + md.GetHeapOffset(md.GetAssemblyReference(handle).PublicKeyOrToken);
            Convert.FromHexString(key).CopyTo(changed, blob + 1);
        }

        if (renamed is not null)
        {
            var other = md.GetHeapOffset(md.TypeDefinitions.Select(t => md.GetTypeDefinition(t).Name).Single(n => md.StringComparer.Equals(n, renamed)));
            // The heaps of these images are small: every index into them has two bytes. In front of the name are the version, the flags and the key.
            BitConverter.GetBytes(checked((ushort)other)).CopyTo(changed, row + 14);
        }

        return changed;
    }

    /// <summary>
    /// The image in which the only instruction <paramref name="from"/> of a method is another one or names another member, also as no compiler writes it.
    /// Both opcodes have one byte and a token.
    /// </summary>
    public static byte[] WithInstruction(byte[] image, int methodToken, ILOpCode from, ILOpCode to, int? operand = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var address = pe.GetMetadataReader().GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(methodToken)).RelativeVirtualAddress;
        var section = pe.PEHeaders.SectionHeaders[pe.PEHeaders.GetContainingSectionIndex(address)];
        // Small bodies have a header of one byte, all others one of twelve (ECMA-335 II.25.4).
        var body = address - section.VirtualAddress + section.PointerToRawData;
        var code = body + ((image[body] & 3) == 2 ? 1 : 12);
        // Behind the opcode stands the token of a type, a field, a method or a reference.
        var at = Enumerable.Range(code, pe.GetMethodBody(address).GetILReader().Length - 4).Single(i => image[i] == (byte)from && image[i + 4] is (0x02 or 0x04 or 0x06 or 0x0A));
        var changed = (byte[])image.Clone();
        changed[at] = checked((byte)to);
        BitConverter.GetBytes(operand ?? BitConverter.ToInt32(image, at + 1)).CopyTo(changed, at + 1);
        return changed;
    }

    /// <summary>The image in which the only reference to a member of this name (ECMA-335 II.22.25) names the member of another type.</summary>
    public static byte[] WithParent(byte[] image, string member, EntityHandle parent)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var number = MetadataTokens.GetRowNumber(md.MemberReferences.Single(m => md.StringComparer.Equals(md.GetMemberReference(m).Name, member)));
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MemberRef) + (number - 1) * md.GetTableRowSize(TableIndex.MemberRef);
        var changed = (byte[])image.Clone();
        // The parent comes first; every index in these images has two bytes.
        BitConverter.GetBytes(checked((ushort)CodedIndex.MemberRefParent(parent))).CopyTo(changed, row);
        return changed;
    }

    /// <summary>
    /// The image in which the only row of a class in the table MethodImpl (ECMA-335 II.22.27) puts its method in the place of another one, as <c>.override</c> in IL can and C# does not.
    /// </summary>
    /// <param name="body">Another method for the place than the one the row has.</param>
    public static byte[] WithOverride(byte[] image, string type, EntityHandle declaration, EntityHandle? body = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var number = MetadataTokens.GetRowNumber(md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.StringComparer.Equals(t.Name, type)).GetMethodImplementations().Single());
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MethodImpl) + (number - 1) * md.GetTableRowSize(TableIndex.MethodImpl);
        var changed = (byte[])image.Clone();
        // The class, the body and the declaration; every index in these images has two bytes.
        BitConverter.GetBytes(checked((ushort)CodedIndex.MethodDefOrRef(body ?? md.GetMethodImplementation(MetadataTokens.MethodImplementationHandle(number)).MethodBody))).CopyTo(changed, row + 2);
        BitConverter.GetBytes(checked((ushort)CodedIndex.MethodDefOrRef(declaration))).CopyTo(changed, row + 4);
        return changed;
    }

    /// <summary>
    /// The metadata root (ECMA-335 II.24.2.1) with a negative number of streams, in a DLL or in a portable PDB. The library does not expect it: it ends with an <see cref="OverflowException"/>.
    /// </summary>
    public static byte[] WithDamagedMetadata(byte[] file)
    {
        var root = file.AsSpan().IndexOf("BSJB"u8);
        ArgumentOutOfRangeException.ThrowIfNegative(root);
        // Signature, version, a reserved number, the length of the text of the version, this text, the flags, and the number of the streams.
        var streams = root + 16 + BitConverter.ToInt32(file, root + 12) + 2;
        var changed = (byte[])file.Clone();
        BitConverter.GetBytes((short)-1).CopyTo(changed, streams);
        return changed;
    }

    /// <summary>The image whose first entry in the debug directory, the one that names the PDB, has a type of its own. The library then ends with an <see cref="ArgumentException"/>.</summary>
    public static byte[] WithDamagedPdbEntry(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        ArgumentOutOfRangeException.ThrowIfNotEqual(pe.ReadDebugDirectory()[0].Type, DebugDirectoryEntryType.CodeView);
        pe.PEHeaders.TryGetDirectoryOffset(pe.PEHeaders.PEHeader!.DebugTableDirectory, out var entry);
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes(99).CopyTo(changed, entry + 12);
        return changed;
    }

    /// <summary>A valid PE file without .NET metadata.</summary>
    public static byte[] NativeImage()
    {
        var blob = new BlobBuilder();
        new NativeBuilder().Serialize(blob);
        return blob.ToArray();
    }

    private sealed class NativeBuilder() : PEBuilder(new PEHeaderBuilder(), _ => default)
    {
        protected override System.Collections.Immutable.ImmutableArray<Section> CreateSections()
            => [new Section(".text", SectionCharacteristics.MemRead | SectionCharacteristics.MemExecute | SectionCharacteristics.ContainsCode)];

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            var builder = new BlobBuilder();
            builder.WriteBytes(0xC3, 16);
            return builder;
        }

        protected override PEDirectoriesBuilder GetDirectories() => new();
    }
}

/// <summary>Captures console and environment variables of an invocation and restores both.</summary>
internal sealed class ProcessState : IDisposable
{
    private static readonly string[] Variables =
        ["PATH", "SELVAGE_HOME", "SELVAGE_LAKE", "ELAN_HOME", "DOTNET_HOST_PATH", "DOTNET_ROOT", "LEAN_NUM_THREADS"];

    private readonly Dictionary<string, string?> _saved = Variables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _error = Console.Error;
    private readonly StringWriter _capturedOut = new() { NewLine = "\n" };
    private readonly StringWriter _capturedError = new() { NewLine = "\n" };

    public ProcessState()
    {
        Console.SetOut(_capturedOut);
        Console.SetError(_capturedError);
    }

    public string Out => _capturedOut.ToString();

    public string Error => _capturedError.ToString();

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_error);
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    /// <summary>Invokes the command line in the same process.</summary>
    public static (int Exit, string Out, string Error) Run(params string[] args)
    {
        using var state = new ProcessState();
        var exit = Selvage.Cli.Program.Main(args).GetAwaiter().GetResult();
        return (exit, state.Out, state.Error);
    }
}
