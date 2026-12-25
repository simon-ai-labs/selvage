using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Selvage.Fixtures;

/// <summary>Gives a type in a compiled DLL another namespace and name, also such as no compiler writes (issue 292).</summary>
internal static class TypeNames
{
    private const string Prefix = "Spare_";

    /// <summary>Source text that makes room for the texts in the metadata, each as the end of the name of a class. Every character C# does not allow there is an underscore first.</summary>
    public static string Spare(params string[] texts) => string.Concat(texts.Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).Select(t => $" public class {Prefix}{Masked(t)} {{ }}"));

    /// <summary>The image in which the row of the type (ECMA-335 II.22.37, II.22.38) has this namespace and name. <see cref="Spare"/> has made room for both.</summary>
    /// <param name="scope">For a reference another place to look for the type, in the coded form (ECMA-335 II.24.2.6).</param>
    public static byte[] Rename(byte[] image, EntityHandle type, string space, string name, int? scope = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var table = type.Kind == HandleKind.TypeReference ? TableIndex.TypeRef : TableIndex.TypeDef;
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(table) + (MetadataTokens.GetRowNumber(type) - 1) * md.GetTableRowSize(table);
        var changed = (byte[])image.Clone();
        var heap = changed.AsSpan(pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.String), md.GetHeapSize(HeapIndex.String));

        // The heaps of these images are small: every index into them has two bytes. In front of the name stands the scope of a reference or the flags of a type.
        var at = row + (table == TableIndex.TypeRef ? 2 : 4);
        BitConverter.GetBytes(Place(heap, name)).CopyTo(changed, at);
        BitConverter.GetBytes(Place(heap, space)).CopyTo(changed, at + 2);
        if (scope is { } other)
        {
            BitConverter.GetBytes(checked((ushort)other)).CopyTo(changed, row);
        }

        return changed;
    }

    /// <summary>The same for the only reference with this name.</summary>
    public static byte[] RenameReference(byte[] image, string old, string space, string name)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var type = md.TypeReferences.Single(t => md.StringComparer.Equals(md.GetTypeReference(t).Name, old));
        // A nested type becomes one that stands in the assembly itself.
        var scope = md.GetTypeReference(type).ResolutionScope;
        return Rename(image, type, space, name, scope.Kind == HandleKind.TypeReference ? CodedIndex.ResolutionScope(md.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope) : null);
    }

    /// <summary>The same for the only type of the assembly with this name.</summary>
    public static byte[] RenameDefinition(byte[] image, string old, string space, string name)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        return Rename(image, md.TypeDefinitions.Single(t => md.StringComparer.Equals(md.GetTypeDefinition(t).Name, old)), space, name);
    }

    /// <summary>The image with other bytes, as many as before, in the place of a name that stands once in the metadata; also with such as are no UTF-8. Whatever has the name then has the other one.</summary>
    public static byte[] WithBytes(byte[] image, string old, params byte[] name)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var changed = (byte[])image.Clone();
        var heap = changed.AsSpan(pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.String), md.GetHeapSize(HeapIndex.String));
        var text = Encoding.UTF8.GetBytes($"\0{old}\0");
        var at = heap.IndexOf(text);
        if (at < 0 || heap[(at + 1)..].IndexOf(text) >= 0 || name.Length != text.Length - 2)
        {
            throw new InvalidOperationException($"{old} does not stand once in the metadata, or the bytes are not as many.");
        }

        name.CopyTo(heap[(at + 1)..]);
        return changed;
    }

    private static ushort Place(Span<byte> heap, string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        var spare = heap.IndexOf(Encoding.UTF8.GetBytes($"\0{Prefix}{Masked(text)}\0"));
        var at = spare >= 0 ? spare : heap.IndexOf(Encoding.UTF8.GetBytes($"\0{Prefix}{text}\0"));
        if (at < 0)
        {
            throw new InvalidOperationException($"The source has no {nameof(Spare)} for {text}.");
        }

        // An index into the heap may point into the middle of a text.
        at += 1 + Prefix.Length;
        Encoding.UTF8.GetBytes(text).CopyTo(heap[at..]);
        return checked((ushort)at);
    }

    private static string Masked(string text) => string.Concat(text.Select(c => SyntaxFacts.IsIdentifierPartCharacter(c) ? c : '_'));
}
