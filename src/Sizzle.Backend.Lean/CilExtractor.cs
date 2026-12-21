using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace Sizzle.Backend.Lean;

/// <summary>
/// The body of one method, read out of exactly these assembly bytes: the SHA-256 of the bytes,
/// the method token, the raw body (header and IL, unchanged) and its decoding.
/// </summary>
public sealed record CilExtraction(string AssemblySha256, int MethodToken, byte[] Body, CilDecoding Decoding);

/// <summary>
/// Reads method bodies out of an assembly with <c>System.Reflection.Metadata</c>. The assembly is
/// treated as data: it is neither loaded into the process nor executed (ADR-04).
/// </summary>
public static class CilExtractor
{
    /// <summary>
    /// Extracts the body of the method definition <paramref name="methodToken"/>. Returns
    /// <c>null</c> with a reason when the bytes are no assembly, the token names no method
    /// definition, the method has no body, or the body does not fit into its section.
    /// </summary>
    public static (CilExtraction? Extraction, string? Reason) Extract(byte[] image, int methodToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var sha = Convert.ToHexStringLower(SHA256.HashData(image));
        if (methodToken >> 24 != 0x06 || (methodToken & 0xFFFFFF) == 0)
        {
            return (null, $"0x{methodToken:X8} is not the token of a method definition.");
        }

        try
        {
            using var pe = new PEReader(new MemoryStream(image, writable: false));
            if (!pe.HasMetadata)
            {
                return (null, "The file contains no .NET metadata.");
            }

            var md = pe.GetMetadataReader();
            var row = methodToken & 0xFFFFFF;
            if (row > md.MethodDefinitions.Count)
            {
                return (null, $"The assembly has no method definition 0x{methodToken:X8}.");
            }

            var method = md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(row));
            if (method.RelativeVirtualAddress == 0)
            {
                return (null, "The method has no body.");
            }

            var block = pe.GetSectionData(method.RelativeVirtualAddress);
            var body = RawBody(block.GetReader());
            return body is null
                ? (null, "The method body does not fit into its section.")
                : (new CilExtraction(sha, methodToken, body, CilDecoder.Decode(body)), null);
        }
        catch (BadImageFormatException e)
        {
            return (null, "The file is not a readable .NET assembly: " + e.Message);
        }
    }

    /// <summary>
    /// Header and IL of the body at the start of <paramref name="reader"/>: tiny header plus code, or
    /// fat header (its size in words is in the header) plus code. Extra sections after the code
    /// are not copied; the fat header still carries their flag, and the decoder rejects it.
    /// </summary>
    private static byte[]? RawBody(BlobReader reader)
    {
        if (reader.Length < 1)
        {
            return null;
        }

        var header = reader.ReadByte();
        int length;
        if ((header & 3) == 2)
        {
            length = 1 + (header >> 2);
        }
        else if ((header & 3) == 3 && reader.Length >= 12)
        {
            var second = reader.ReadByte();
            reader.ReadUInt16();
            var codeSize = reader.ReadUInt32();
            var headerSize = (second >> 4) * 4;
            if (headerSize < 12 || codeSize > int.MaxValue - headerSize)
            {
                return null;
            }

            length = headerSize + (int)codeSize;
        }
        else
        {
            return null;
        }

        if (length > reader.Length)
        {
            return null;
        }

        reader.Reset();
        return reader.ReadBytes(length);
    }
}
