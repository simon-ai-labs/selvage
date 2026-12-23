using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace Selvage.Backend.Lean;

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
            if (body is null)
            {
                return (null, "The method body does not fit into its section.");
            }

            var reason = RunsOnlyItsIl(method) ? CodeBefore(md, method) : "The method is synchronized or has another special form; the runtime does more than its IL says.";
            var decoding = reason is null ? CilDecoder.Decode(body) : new CilDecoding(null, reason);
            return (new CilExtraction(sha, methodToken, body, decoding), null);
        }
        catch (BadImageFormatException e)
        {
            return (null, "The file is not a readable .NET assembly: " + e.Message);
        }
    }

    /// <summary>
    /// True if a call of the method runs its IL and nothing else. The flags let through only tell the JIT how to compile
    /// it. With any other one the runtime adds code of its own, such as the lock around a synchronized method, which can
    /// block and throw, or does not run the IL at all (ECMA-335 II.23.1.10 and II.23.1.11). Unknown flags count as such.
    /// </summary>
    internal static bool RunsOnlyItsIl(MethodDefinition method)
    {
        const MethodImplAttributes harmless = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization | MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
        return (method.ImplAttributes & ~harmless) == 0 && (method.Attributes & MethodAttributes.PinvokeImpl) == 0;
    }

    /// <summary>
    /// Code that the runtime runs before the first instruction of the method and that can throw: the
    /// static constructor of its type, unless the type is marked <c>beforefieldinit</c> (then only
    /// an access to a static field runs it, which the CIL model does not contain), and a module
    /// initializer. The theorem speaks about the body alone, so such a method is not proven.
    /// </summary>
    private static string? CodeBefore(MetadataReader md, MethodDefinition method)
    {
        bool HasInitializer(TypeDefinition type) => type.GetMethods().Any(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor"));
        var declaring = md.GetTypeDefinition(method.GetDeclaringType());
        if ((declaring.Attributes & TypeAttributes.BeforeFieldInit) == 0 && HasInitializer(declaring))
        {
            return "The type has a static constructor; it runs before the method and can throw.";
        }

        // The first type definition is always the module itself (ECMA-335 II.22.37).
        return HasInitializer(md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1)))
            ? "The assembly has a module initializer; it runs before the method and can throw."
            : null;
    }

    /// <summary>
    /// Header and IL of the body at the start of <paramref name="reader"/>: tiny header plus code, or
    /// fat header (its size in words is in the header) plus code. Extra sections after the code
    /// are not copied; the fat header still carries their flag, and the decoder rejects it.
    /// </summary>
    internal static byte[]? RawBody(BlobReader reader)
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
