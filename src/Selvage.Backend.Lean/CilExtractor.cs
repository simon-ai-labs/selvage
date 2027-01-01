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
    /// <param name="beside">The directory of the DLL, in which the libraries it refers to are.</param>
    public static (CilExtraction? Extraction, string? Reason) Extract(AssemblyImage image, int methodToken, string? beside = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        try
        {
            var (body, missing) = Find(image, methodToken, out var method);
            if (body is null)
            {
                return (null, missing);
            }

            // An abstract method has no body.
            var md = image.Metadata;
            var unknown = MetadataFlags.UnknownOfMethod((int)method.Attributes) | (int)(method.Attributes & MethodAttributes.Abstract);
            var reason = RunsOnlyItsIl(md, method) ? image.Disorder ?? Unknown("method", unknown) ?? Unknown("type", UnknownOfPlace(md.GetTypeDefinition(method.GetDeclaringType())))
                    ?? (ProgramExtractor.UnknownRow(md, method) is { } other ? $"{other.Name} has metadata flags the model does not know (0x{other.Flags.ToString("X", CultureInfo.InvariantCulture)})." : null) ?? CodeBefore(md, method) ?? NotLoaded(image, method, beside)
                : "The method is synchronized or has another special form; the runtime does more than its IL says.";
            var decoding = reason is null ? CilDecoder.Decode(body) : new CilDecoding(null, reason);
            return (new CilExtraction(image.Sha256, methodToken, body, decoding), null);
        }
        catch (BadImageFormatException e)
        {
            return (null, Unreadable(e));
        }
    }

    /// <summary>
    /// Why nothing can be read for the method, null if its body is there. It looks at the method alone: damage that only <see cref="Extract"/> or <see cref="ProgramExtractor"/> comes across does not show here.
    /// </summary>
    public static string? WhyNoBody(AssemblyImage image, int methodToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        try
        {
            return Find(image, methodToken, out _).Reason;
        }
        catch (BadImageFormatException e)
        {
            return Unreadable(e);
        }
    }

    private static string Unreadable(BadImageFormatException e) => "The file is not a readable .NET assembly: " + e.Message;

    private static (byte[]? Body, string? Reason) Find(AssemblyImage image, int methodToken, out MethodDefinition method)
    {
        method = default;
        if (!MethodFormat.IsMethodToken(methodToken))
        {
            return (null, $"0x{methodToken:X8} is not the token of a method definition.");
        }

        if (!image.Pe.HasMetadata)
        {
            return (null, "The file contains no .NET metadata.");
        }

        var row = methodToken & 0xFFFFFF;
        if (row > image.Metadata.MethodDefinitions.Count)
        {
            return (null, $"The assembly has no method definition 0x{methodToken:X8}.");
        }

        method = image.Metadata.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(row));
        if (method.RelativeVirtualAddress == 0)
        {
            return (null, "The method has no body.");
        }

        return RawBody(image.Pe.GetSectionData(method.RelativeVirtualAddress).GetReader()) is { } body ? (body, null) : (null, "The method body does not fit into its section.");
    }

    /// <summary>
    /// True if a call of the method runs its IL and nothing else. The flags let through only tell the JIT how to compile
    /// it. With any other one the runtime adds code of its own, such as the lock around a synchronized method, which can
    /// block and throw, or does not run the IL at all (ECMA-335 II.23.1.10 and II.23.1.11). Unknown flags count as such.
    /// A method marked for callers from native code throws when a managed one calls it.
    /// </summary>
    internal static bool RunsOnlyItsIl(MetadataReader md, MethodDefinition method)
    {
        return MethodFormat.RunsOnlyItsIl((int)method.ImplAttributes, (int)method.Attributes)
            && !HasAttribute(md, method.GetCustomAttributes(), "System.Runtime.InteropServices", "UnmanagedCallersOnlyAttribute");
    }

    private static string? Unknown(string what, int flags) => flags == 0 ? null : $"The {what} has metadata flags the model does not know (0x{flags.ToString("X", CultureInfo.InvariantCulture)}).";

    /// <summary>
    /// The flags of a type the model does not know, for one that is only the place of a static method or field. No object of it takes part, so it can be an interface or have any layout.
    /// </summary>
    internal static int UnknownOfPlace(TypeDefinition type) => UnknownOf(type, TypeAttributes.LayoutMask | TypeAttributes.Interface);

    /// <summary>
    /// The flags the model does not know of a type that is only loaded. The mark of COM (<c>Import</c>) is known at an interface with a GUID, as C# writes it; without a GUID the runtime does not load the type.
    /// </summary>
    internal static int UnknownOfLoaded(MetadataReader md, TypeDefinition type)
        => UnknownOf(type, TypeAttributes.LayoutMask | TypeAttributes.Interface
            | ((type.Attributes & TypeAttributes.Interface) != 0 && HasAttribute(md, type.GetCustomAttributes(), "System.Runtime.InteropServices", "GuidAttribute") ? TypeAttributes.Import : 0));

    /// <param name="known">Flags that are known besides. They are taken away before the question, because it names some flags only if there is no other one.</param>
    private static int UnknownOf(TypeDefinition type, TypeAttributes known) => MetadataFlags.UnknownOfType((int)(type.Attributes & ~known));

    /// <summary>
    /// Whether one of the attributes has the name. The runtime goes by the name alone, also for an attribute that the assembly declares itself, with any constructor; C# then applies none of its rules.
    /// It joins the namespace and the name before it compares, unlike for a type: <c>System.ThreadStaticAttribute</c> without a namespace is the attribute as well (tried with .NET 11.0.1).
    /// </summary>
    internal static bool HasAttribute(MetadataReader md, CustomAttributeHandleCollection attributes, string space, string name) => attributes.Any(a => IsNamed(md, a, space, name));

    internal static bool IsNamed(MetadataReader md, CustomAttributeHandle attribute, string space, string name)
    {
        var constructor = md.GetCustomAttribute(attribute).Constructor;
        var type = constructor.Kind == HandleKind.MethodDefinition ? md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType() : md.GetMemberReference((MemberReferenceHandle)constructor).Parent;
        var (found, within) = type.Kind switch
        {
            HandleKind.TypeDefinition when md.GetTypeDefinition((TypeDefinitionHandle)type) is var own => (own.Name, own.Namespace),
            HandleKind.TypeReference when md.GetTypeReference((TypeReferenceHandle)type) is var other => (other.Name, other.Namespace),
            // A generic attribute; the runtime looks for none.
            _ => default,
        };
        return md.GetString(within) is { Length: > 0 } inside ? $"{inside}.{md.GetString(found)}" == $"{space}.{name}" : md.StringComparer.Equals(found, $"{space}.{name}");
    }

    private static string? NotLoaded(AssemblyImage image, MethodDefinition method, string? beside)
        => ProgramExtractor.MayNotLoad(image, method.GetDeclaringType(), beside);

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
        if (MetadataFlags.InitializesFirst((int)declaring.Attributes, isModule: false) && HasInitializer(declaring))
        {
            return "The type has a static constructor; it runs before the method and can throw.";
        }

        // The first type definition is always the module itself (ECMA-335 II.22.37).
        var module = md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1));
        return MetadataFlags.InitializesFirst((int)module.Attributes, isModule: true) && HasInitializer(module)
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
        if (MethodFormat.IsTiny(header))
        {
            length = 1 + MethodFormat.TinyCode(header);
        }
        else if (MethodFormat.IsFat(header) && reader.Length >= MethodFormat.FatHeader)
        {
            var second = reader.ReadByte();
            reader.ReadUInt16();
            var codeSize = reader.ReadUInt32();
            var headerSize = MethodFormat.HeaderSize(second);
            if (headerSize < MethodFormat.FatHeader || codeSize > int.MaxValue - headerSize)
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
        var body = reader.ReadBytes(length);
        if (!MethodFormat.IsTiny(header) && MethodFormat.HasSections(header))
        {
            // The table of exception handlers belongs to the body. Whether it is one the profile knows the decoder says.
            var behind = reader.ReadBytes(Math.Min(reader.RemainingBytes, 0xFFFFFF + 4));
            var padding = ProgramRegions.Padding(length - MethodFormat.HeaderSize(body[1]));
            return behind.Length > padding && ProgramRegions.Length(behind.AsSpan(padding)) is { } more && more <= behind.Length - padding ? [.. body, .. behind.AsSpan(0, padding + more)] : body;
        }

        return body;
    }
}
