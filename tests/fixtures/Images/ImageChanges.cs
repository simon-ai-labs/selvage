using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Selvage.Backend.Lean;

namespace Selvage.Fixtures;

/// <summary>
/// The image of a DLL with other bytes, mostly such as no compiler writes. Each function changes a copy and throws if the place it means is not there or not clear:
/// a change somewhere else would show nothing about the DLL the test is about.
/// </summary>
internal static class ImageChanges
{
    /// <summary>Where the row of a token stands in the file (ECMA-335 II.24.2.6).</summary>
    public static Range Row(byte[] image, int token)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var (table, row) = ((TableIndex)(token >> 24), token & 0xFFFFFF);
        if (row < 1 || row > md.GetTableRowCount(table))
        {
            throw new InvalidOperationException($"The table {table} has no row {row}.");
        }

        var size = md.GetTableRowSize(table);
        var at = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(table) + (row - 1) * size;
        return at..(at + size);
    }

    /// <summary>The token of a row, also in a table that no instruction can name.</summary>
    public static int Token(TableIndex table, int row) => ((int)table << 24) | row;

    /// <summary>Where the body of a method stands, with its header. Throws if another method has the same one, because a change would be one of both.</summary>
    public static Range Body(byte[] image, int methodToken)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var address = md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(methodToken & 0xFFFFFF)).RelativeVirtualAddress;
        if (address == 0 || md.MethodDefinitions.Count(m => md.GetMethodDefinition(m).RelativeVirtualAddress == address) != 1)
        {
            throw new InvalidOperationException($"The method 0x{methodToken:X8} has no body, or one that another method has, too.");
        }

        var size = pe.GetMethodBody(address).Size;
        return pe.PEHeaders.TryGetDirectoryOffset(new DirectoryEntry(address, size), out var at) ? at..(at + size) : throw new InvalidOperationException("The body is not in the file.");
    }

    /// <summary>Where the operand of such an instruction stands, the first one if nothing else is said.</summary>
    public static Range Operand(byte[] image, int methodToken, ProgramOp op, int number = 0)
        => Operands(image, methodToken, op) is var places && number < places.Count ? places[number] : throw new InvalidOperationException($"The method 0x{methodToken:X8} has only {places.Count} of {op}.");

    /// <summary>Where the operands of all such instructions stand, in their order. Each is a token.</summary>
    public static IReadOnlyList<Range> Operands(byte[] image, int methodToken, ProgramOp op)
    {
        var place = Body(image, methodToken);
        var body = image[place];
        var code = ProgramDecoder.Decode(body, true).Code ?? throw new InvalidOperationException($"The body of 0x{methodToken:X8} cannot be read.");
        var start = place.Start.Value + HeaderSize(body);
        return [.. code.Instructions.Where(i => i.Op == op).Select(i => (start + i.Next - 4)..(start + i.Next))];
    }

    /// <summary>Where these bytes stand. Throws unless they stand there exactly once.</summary>
    public static Range Only(ReadOnlySpan<byte> file, ReadOnlySpan<byte> bytes)
    {
        var at = file.IndexOf(bytes);
        return at >= 0 && file[(at + 1)..].IndexOf(bytes) < 0
            ? at..(at + bytes.Length)
            : throw new InvalidOperationException($"{Convert.ToHexString(bytes)} {(at < 0 ? "does not stand there" : "stands there more than once")}.");
    }

    /// <summary>Small bodies have a header of one byte, all others one of twelve (ECMA-335 II.25.4).</summary>
    public static int HeaderSize(ReadOnlySpan<byte> body) => (body[0] & 3) == 2 ? 1 : 12;

    /// <summary>
    /// The image with another CLI header (ECMA-335 II.25.3.3): its flags, and the size of the managed native header,
    /// the directory in which a ReadyToRun image names its native code.
    /// </summary>
    /// <param name="address">The address of this header, if it is not to stay.</param>
    public static byte[] WithCliHeader(byte[] image, CorFlags flags, int nativeHeaderSize, int? address = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var header = pe.PEHeaders.CorHeaderStartOffset;
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((int)flags).CopyTo(changed, header + 16);
        BitConverter.GetBytes(address ?? pe.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.RelativeVirtualAddress).CopyTo(changed, header + 64);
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
        var changed = (byte[])image.Clone();
        var row = changed.AsSpan(Row(image, methodToken));
        BitConverter.TryWriteBytes(row[4..], (ushort)implementation);
        BitConverter.TryWriteBytes(row[6..], (ushort)((BitConverter.ToUInt16(row[6..]) | (ushort)added) & ~(ushort)removed));
        return changed;
    }

    /// <summary>The image with another token as the operand of the first such instruction of a method. The new one is made from the old one.</summary>
    public static byte[] WithToken(byte[] image, int methodToken, ProgramOp op, Func<int, int> token) => WithNumber(image, Operand(image, methodToken, op), token);

    /// <summary>The image in which such an instruction of a method names what one of the same kind in another method names.</summary>
    /// <param name="number">Which one of the method it is, and <paramref name="fromNumber"/> which one of the other method.</param>
    public static byte[] AsIn(byte[] image, ProgramOp op, int methodToken, int fromToken, int number = 0, int fromNumber = 0)
    {
        var changed = (byte[])image.Clone();
        image.AsSpan(Operand(image, fromToken, op, fromNumber)).CopyTo(changed.AsSpan(Operand(image, methodToken, op, number)));
        return changed;
    }

    /// <summary>The image with another token for the local variables in the header of a method (ECMA-335 II.25.4.3).</summary>
    public static byte[] WithLocals(byte[] image, int methodToken, int token)
    {
        var body = Body(image, methodToken).Start.Value;
        return WithNumber(image, (body + 8)..(body + 12), _ => token);
    }

    /// <summary>The image with other bytes in the place of every such sequence in the body of a method.</summary>
    public static byte[] WithCode(byte[] image, int methodToken, string from, string to)
    {
        var (old, replacement) = (Convert.FromHexString(from), Convert.FromHexString(to));
        var changed = (byte[])image.Clone();
        var body = changed.AsSpan(Body(image, methodToken));
        var count = 0;
        for (var next = body.IndexOf(old); next >= 0; next = body.IndexOf(old))
        {
            replacement.CopyTo(body[next..]);
            body = body[(next + old.Length)..];
            count++;
        }

        return count > 0 && old.Length == replacement.Length ? changed : throw new InvalidOperationException($"The body has no {from}.");
    }

    private static byte[] WithNumber(byte[] image, Range place, Func<int, int> number)
    {
        var changed = (byte[])image.Clone();
        var bytes = changed.AsSpan(place);
        BinaryPrimitives.WriteInt32LittleEndian(bytes, number(BinaryPrimitives.ReadInt32LittleEndian(bytes)));
        return changed;
    }

    /// <summary>The image with a further flag at one type (ECMA-335 II.22.37).</summary>
    public static byte[] WithTypeFlag(byte[] image, string type, TypeAttributes added)
    {
        var token = TestImage.Token(image, md => md.TypeDefinitions.Single(t => md.StringComparer.Equals(md.GetTypeDefinition(t).Name, type)));
        return WithRow(image, TableIndex.TypeDef, token & 0xFFFFFF, 0, f => f | (int)added, size: 4);
    }

    /// <summary>The image with another number in a row of a table, also as no compiler writes it. The new one is made from the old one.</summary>
    public static byte[] WithRow(byte[] image, TableIndex table, int row, int offset, Func<int, int> number, int size = 2)
    {
        var changed = (byte[])image.Clone();
        var bytes = changed.AsSpan(Row(image, Token(table, row))).Slice(offset, size);
        BitConverter.GetBytes(number(size == 2 ? BitConverter.ToUInt16(bytes) : BitConverter.ToInt32(bytes))).AsSpan(0, size).CopyTo(bytes);
        return changed;
    }

    /// <summary>The image with other bytes, as many as before, in the place of those that stand in it once.</summary>
    /// <param name="from">In hexadecimal digits, as <paramref name="to"/>.</param>
    public static byte[] WithBytes(byte[] image, string from, string to)
    {
        var (old, replacement) = (Convert.FromHexString(from), Convert.FromHexString(to));
        ArgumentOutOfRangeException.ThrowIfNotEqual(replacement.Length, old.Length);
        var changed = (byte[])image.Clone();
        replacement.CopyTo(changed.AsSpan(Only(image, old)));
        return changed;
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
        => WithRow(image, TableIndex.Field, fieldToken & 0xFFFFFF, 0, f => f ^ (int)turned);

    /// <summary>
    /// The image with another reference to an assembly (ECMA-335 II.22.5) in the place of the one called <paramref name="name"/>: another version, another
    /// public key token, or another name, which has to stand in the metadata already, for example as that of a type.
    /// </summary>
    public static byte[] WithReference(byte[] image, string name, string? version = null, string? key = null, string? renamed = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var handle = md.AssemblyReferences.Single(r => md.StringComparer.Equals(md.GetAssemblyReference(r).Name, name));
        var row = Row(image, MetadataTokens.GetToken(handle)).Start.Value;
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
        var changed = (byte[])image.Clone();
        var body = changed.AsSpan(Body(image, methodToken));
        var code = body[HeaderSize(body)..];
        // Behind the opcode stands the token of a type, a field, a method or a reference.
        var at = -1;
        for (var i = 0; i < code.Length - 4; i++)
        {
            if (code[i] == (byte)from && code[i + 4] is 0x02 or 0x04 or 0x06 or 0x0A)
            {
                at = at < 0 ? i : throw new InvalidOperationException($"The method has more than one {from}.");
            }
        }

        if (at < 0)
        {
            throw new InvalidOperationException($"The method has no {from}.");
        }

        code[at] = checked((byte)to);
        if (operand is { } other)
        {
            BitConverter.TryWriteBytes(code[(at + 1)..], other);
        }

        return changed;
    }

    /// <summary>The image in which the only reference to a member of this name (ECMA-335 II.22.25) names the member of another type.</summary>
    public static byte[] WithParent(byte[] image, string member, EntityHandle parent)
    {
        var token = TestImage.Token(image, md => md.MemberReferences.Single(m => md.StringComparer.Equals(md.GetMemberReference(m).Name, member)));
        // The parent comes first; every index in these images has two bytes.
        return WithRow(image, TableIndex.MemberRef, token & 0xFFFFFF, 0, _ => checked((ushort)CodedIndex.MemberRefParent(parent)));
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
        var method = body ?? md.GetMethodImplementation(MetadataTokens.MethodImplementationHandle(number)).MethodBody;
        // The class, the body and the declaration; every index in these images has two bytes.
        var changed = WithRow(image, TableIndex.MethodImpl, number, 2, _ => checked((ushort)CodedIndex.MethodDefOrRef(method)));
        return WithRow(changed, TableIndex.MethodImpl, number, 4, _ => checked((ushort)CodedIndex.MethodDefOrRef(declaration)));
    }

    /// <summary>
    /// The metadata root (ECMA-335 II.24.2.1) with a negative number of streams, in a DLL or in a portable PDB. The library does not expect it: it ends with an <see cref="OverflowException"/>.
    /// </summary>
    public static byte[] WithDamagedMetadata(byte[] file)
    {
        var root = Only(file, "BSJB"u8).Start.Value;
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
}
