namespace Selvage.Cli.Identity;

public sealed record MethodFact(string Signature, string Token, bool IsStatic, bool HasBody);

/// <summary>An enum as a DLL declares it: its underlying type and the values of its members.</summary>
public sealed record EnumFact(string Underlying, IReadOnlyList<long> Values)
{
    /// <summary>The names of the members, in the order of <see cref="Values"/>.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>The file next to the assembly that declares the enum. Null if the assembly itself does.</summary>
    public string? File { get; init; }
}

public sealed record AssemblyFacts(
    string Path,
    string Name,
    string Sha256,
    string Mvid,
    string TargetFramework,
    string Configuration,
    SortedDictionary<string, string> References,
    IReadOnlyList<MethodFact> Methods)
{
    /// <summary>The enums the assembly declares or takes from a DLL next to it, by the name they have in signatures.</summary>
    public IReadOnlyDictionary<string, EnumFact> Enums { get; init; } = new Dictionary<string, EnumFact>();

    /// <summary>The file carries native code besides its IL (<see cref="AssemblyInspector.HasNativeCode(AssemblyImage)"/>).</summary>
    public bool HasNativeCode { get; init; }
}

public sealed record Resolution(SubjectIdentity? Subject, string? Code, string? Message);

/// <summary>
/// Reads the identity of a built assembly from the metadata (LS-08), without loading or
/// executing it: digest of the bytes, MVID, target framework, configuration, references and
/// the canonical signatures of all methods in the form <c>System.Int64 N.T::M(System.Int64)</c>.
/// </summary>
public static class AssemblyInspector
{
    /// <param name="path">The DLL.</param>
    /// <param name="beside">The directory of the DLLs that it refers to; null if they are next to it.</param>
    public static AssemblyFacts Inspect(string path, string? beside = null) => Inspect(File.ReadAllBytes(path), path, beside);

    /// <param name="bytes">The DLL. It need not be a file.</param>
    /// <param name="path">What it is called.</param>
    /// <param name="beside">The directory of the DLLs that it refers to; null if they are where <paramref name="path"/> is.</param>
    public static AssemblyFacts Inspect(byte[] bytes, string path, string? beside)
    {
        using var image = AssemblyImage.Read(path);
        return Inspect(image, path, beside);
    }

    /// <summary>The facts about these bytes, which were read from <paramref name="path"/>.</summary>
    public static AssemblyFacts Inspect(AssemblyImage image, string path, string? beside = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        var pe = image.Pe;
        if (!pe.HasMetadata)
        {
            throw new BadImageFormatException("The file contains no .NET metadata.");
        }

        var md = image.Metadata;
        if (!md.IsAssembly)
        {
            throw new BadImageFormatException("The file is a module without an assembly manifest.");
        }

        var name = md.GetString(md.GetAssemblyDefinition().Name);
        var mvid = md.GetGuid(md.GetModuleDefinition().Mvid).ToString("D");
        var (framework, configuration) = ReadAssemblyAttributes(md);
        var references = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var directory = beside ?? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        foreach (var handle in md.AssemblyReferences)
        {
            var file = FileOf(md.GetString(md.GetAssemblyReference(handle).Name));
            var candidate = System.IO.Path.Combine(directory, file);
            if (File.Exists(candidate))
            {
                references[file] = Hashing.Sha256File(candidate);
            }
        }

        var provider = new NameProvider(md);
        var enums = ReadEnums(md, provider);
        foreach (var (type, fact) in ForeignEnums(md, provider, directory, references))
        {
            enums.Add(type, fact);
        }

        return new AssemblyFacts(path, name, image.Sha256, mvid, framework, configuration, references, ReadMethods(md, provider)) { Enums = enums, HasNativeCode = HasNativeCode(pe) };
    }

    /// <summary>
    /// True if the image does not claim to be pure IL or names a native header: a ReadyToRun or a mixed-mode image. The
    /// runtime runs the native code of such a file; its IL is at best a fallback. That both agree is a statement about the
    /// compiler that wrote the native code, so an unchanged ReadyToRun image counts as well.
    /// </summary>
    public static bool HasNativeCode(AssemblyImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return HasNativeCode(image.Pe);
    }

    internal static bool HasNativeCode(PEReader pe)
        => pe.PEHeaders.CorHeader is { } header && RunDecisions.HasNativeCode((int)header.Flags, header.ManagedNativeHeaderDirectory.Size);

    /// <summary>The methods of an assembly image, without anything that needs its file.</summary>
    public static IReadOnlyList<MethodFact> Methods(Stream image)
    {
        using var pe = new PEReader(image, PEStreamOptions.LeaveOpen);
        var md = pe.HasMetadata ? pe.GetMetadataReader() : throw new BadImageFormatException("The file contains no .NET metadata.");
        return ReadMethods(md, new NameProvider(md));
    }

    public static IReadOnlyList<MethodFact> Methods(AssemblyImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return ReadMethods(image.Metadata, new NameProvider(image.Metadata));
    }

    private static List<MethodFact> ReadMethods(MetadataReader md, NameProvider provider)
    {
        var methods = new List<MethodFact>();
        foreach (var typeHandle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(typeHandle);
            var typeName = provider.GetTypeFromDefinition(md, typeHandle, 0);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = md.GetMethodDefinition(methodHandle);
                string signature;
                try
                {
                    var decoded = method.DecodeSignature(provider, null);
                    signature = decoded.ReturnType + " " + typeName + "::" + md.GetString(method.Name) + "(" + string.Join(",", decoded.ParameterTypes) + ")";
                }
                catch (BadImageFormatException)
                {
                    signature = "? " + typeName + "::" + md.GetString(method.Name) + "(?)";
                }

                methods.Add(new MethodFact(
                    signature,
                    "0x" + MetadataTokens.GetToken(methodHandle).ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
                    (method.Attributes & MethodAttributes.Static) != 0,
                    method.RelativeVirtualAddress != 0));
            }
        }

        return methods;
    }

    /// <summary>The file with a referenced assembly in the directory of the DLL. The name can hold any text, and one with a directory in it would lead to a file somewhere else.</summary>
    private static string FileOf(string name) => name.IndexOfAny(['/', '\\', ':']) < 0 ? name + ".dll" : throw new BadImageFormatException($"The reference '{name}' is no name of an assembly.");

    /// <summary>
    /// The enums the assembly refers to and a DLL in <paramref name="directory"/> declares. A name that stands for types of two
    /// assemblies, or also for one of the assembly itself, is left out: in a signature they look the same.
    /// </summary>
    /// <param name="digests">Gets the digest of the bytes the enums were read from, so that the evidence names no other state of the file.</param>
    private static Dictionary<string, EnumFact> ForeignEnums(MetadataReader md, NameProvider provider, string directory, SortedDictionary<string, string> digests)
    {
        var own = md.TypeDefinitions.Select(t => provider.GetTypeFromDefinition(md, t, 0)).ToHashSet(StringComparer.Ordinal);
        var declared = new Dictionary<string, Dictionary<string, EnumFact>>(StringComparer.OrdinalIgnoreCase);
        var enums = new Dictionary<string, EnumFact>(StringComparer.Ordinal);
        foreach (var references in md.TypeReferences.GroupBy(r => provider.GetTypeFromReference(md, r, 0), StringComparer.Ordinal).Where(g => !own.Contains(g.Key)))
        {
            var scopes = references.Select(r => Scope(md, r)).Distinct().ToList();
            if (scopes is not [{ } name])
            {
                continue;
            }

            var file = FileOf(name);
            if (!declared.TryGetValue(file, out var found))
            {
                var path = System.IO.Path.Combine(directory, file);
                declared[file] = found = [];
                if (File.Exists(path))
                {
                    // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - a simple name from the reference table, read as data
                    var bytes = File.ReadAllBytes(path);
                    digests[file] = Hashing.Sha256Hex(bytes);
                    using var pe = new PEReader(new MemoryStream(bytes, writable: false));
                    if (pe.HasMetadata)
                    {
                        var other = pe.GetMetadataReader();
                        declared[file] = found = ReadEnums(other, new NameProvider(other));
                    }
                }
            }

            if (found.TryGetValue(references.Key, out var fact))
            {
                enums[references.Key] = fact with { File = file };
            }
        }

        return enums;
    }

    /// <summary>The simple name of the assembly a type reference points to; for a nested type that of the outermost one.</summary>
    private static string? Scope(MetadataReader md, TypeReferenceHandle handle)
    {
        var scope = md.GetTypeReference(handle).ResolutionScope;
        return scope.Kind switch
        {
            HandleKind.TypeReference => Scope(md, (TypeReferenceHandle)scope),
            HandleKind.AssemblyReference => md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)scope).Name),
            _ => null,
        };
    }

    /// <summary>
    /// The enums. The underlying type is the type of the one instance field
    /// (ECMA-335 II.14.3); the members are constants of the enum type.
    /// </summary>
    private static Dictionary<string, EnumFact> ReadEnums(MetadataReader md, NameProvider provider)
    {
        var enums = new Dictionary<string, EnumFact>(StringComparer.Ordinal);
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            // A library can have a System.Enum of its own; what derives from that is no enum.
            if (type.BaseType.Kind != HandleKind.TypeReference || provider.GetTypeFromReference(md, (TypeReferenceHandle)type.BaseType, 0) != "System.Enum"
                || !ProgramExtractor.IsOfFramework(md, (TypeReferenceHandle)type.BaseType))
            {
                continue;
            }

            var fields = type.GetFields().Select(md.GetFieldDefinition).ToList();
            var underlying = fields.Where(f => (f.Attributes & FieldAttributes.Static) == 0).Select(f => f.DecodeSignature(provider, null)).ToList();
            if (underlying is not [("System.SByte" or "System.Byte" or "System.Int16" or "System.UInt16" or "System.Int32" or "System.UInt32" or "System.Int64" or "System.UInt64") and var integer])
            {
                continue;
            }

            var values = new List<long>();
            var names = new List<string>();
            foreach (var field in fields.Where(f => (f.Attributes & FieldAttributes.Literal) != 0 && !f.GetDefaultValue().IsNil))
            {
                var value = md.GetBlobReader(md.GetConstant(field.GetDefaultValue()).Value);
                values.Add(integer switch
                {
                    "System.SByte" => value.ReadSByte(),
                    "System.Byte" => value.ReadByte(),
                    "System.Int16" => value.ReadInt16(),
                    "System.UInt16" => value.ReadUInt16(),
                    "System.Int32" => value.ReadInt32(),
                    "System.UInt32" => value.ReadUInt32(),
                    _ => value.ReadInt64(),
                });
                names.Add(md.GetString(field.Name));
            }

            enums[provider.GetTypeFromDefinition(md, handle, 0)] = new EnumFact(integer, values) { Names = names };
        }

        // In a signature a type of another assembly looks the same; a name that means both is not used.
        foreach (var reference in md.TypeReferences)
        {
            enums.Remove(provider.GetTypeFromReference(md, reference, 0));
        }

        // Nor is one that two types of the file have.
        foreach (var twice in md.TypeDefinitions.GroupBy(t => provider.GetTypeFromDefinition(md, t, 0), StringComparer.Ordinal).Where(g => g.Skip(1).Any()))
        {
            enums.Remove(twice.Key);
        }

        return enums;
    }

    /// <summary>
    /// Resolves a canonical signature unambiguously. No match, several matches or a method without a body lead to a clear rejection.
    /// So does an instance method where a static one is expected and the other way round: the signature does not show the difference,
    /// but the first argument means something else. With <paramref name="instance"/> null both are accepted.
    /// </summary>
    public static Resolution Resolve(AssemblyFacts facts, string signature, bool? instance = false)
    {
        var matches = facts.Methods.Where(m => m.Signature == signature).ToList();
        if (matches.Count == 0)
        {
            // C# lets a project declare a System.String of its own, and a contract writes its name like that of .NET.
            if (facts.Methods.FirstOrDefault(m => m.Signature.Contains(@"\System.", StringComparison.Ordinal) && m.Signature.Replace(@"\System.", "System.", StringComparison.Ordinal) == signature) is { } marked)
            {
                var own = marked.Signature[(marked.Signature.IndexOf(@"\System.", StringComparison.Ordinal) + 1)..].Split('(', ')', ',', ' ', '[', '&')[0];
                return new Resolution(null, Codes.UnsupportedExtraction, $"The signature of the method has a type {own} of its own, which could not be told from the one of .NET; that is outside the profile.");
            }

            var method = signature.Contains("::", StringComparison.Ordinal) ? signature[(signature.IndexOf("::", StringComparison.Ordinal) + 2)..] : signature;
            var simple = method.Split('(')[0];
            var near = facts.Methods.Where(m => m.Signature.Contains("::" + simple + "(", StringComparison.Ordinal)).Select(m => m.Signature).Take(3).ToList();
            var hint = near.Count == 0 ? "" : " Existing overloads: " + string.Join("; ", near) + ".";
            return new Resolution(null, Codes.TargetNotFound, $"The method '{signature}' does not exist in {facts.Name}.{hint}");
        }

        if (matches.Count > 1)
        {
            return new Resolution(null, Codes.TargetAmbiguous, $"The signature '{signature}' matches {matches.Count} methods in {facts.Name}.");
        }

        if (!RunDecisions.HasBodyToProve(matches[0].IsStatic, instance, matches[0].HasBody))
        {
            return new Resolution(null, Codes.UnsupportedExtraction, $"'{signature}' is not {instance switch { true => "an instance", false => "a static", _ => "a" }} method with a body and is outside the released profile.");
        }

        return new Resolution(new SubjectIdentity
        {
            AssemblyName = facts.Name,
            AssemblySha256 = facts.Sha256,
            Mvid = facts.Mvid,
            Signature = signature,
            MethodToken = matches[0].Token,
            TargetFramework = facts.TargetFramework,
            Configuration = facts.Configuration,
            References = facts.References,
        }, null, null);
    }

    private static (string Framework, string Configuration) ReadAssemblyAttributes(MetadataReader md)
    {
        var framework = "unknown";
        var optimized = true;
        foreach (var handle in md.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = md.GetCustomAttribute(handle);
            var typeName = AttributeTypeName(md, attribute);
            var blob = md.GetBlobReader(attribute.Value);
            if (blob.Length < 2 || blob.ReadUInt16() != 1)
            {
                continue;
            }

            if (typeName == "System.Runtime.Versioning.TargetFrameworkAttribute")
            {
                framework = ShortFramework(blob.ReadSerializedString() ?? "");
            }
            else if (typeName == "System.Diagnostics.DebuggableAttribute")
            {
                // (DebuggingModes) or (bool isJITTrackingEnabled, bool isJITOptimizerDisabled)
                if (blob.RemainingBytes >= 6)
                {
                    optimized = (blob.ReadInt32() & 0x100) == 0;
                }
                else if (blob.RemainingBytes >= 4)
                {
                    blob.ReadBoolean();
                    optimized = !blob.ReadBoolean();
                }
            }
        }

        return (framework, optimized ? "Release" : "Debug");
    }

    /// <summary>".NETCoreApp,Version=v11.0" becomes "net11.0"; anything unknown is kept verbatim.</summary>
    public static string ShortFramework(string attributeValue)
    {
        const string core = ".NETCoreApp,Version=v";
        const string standard = ".NETStandard,Version=v";
        if (attributeValue.StartsWith(core, StringComparison.Ordinal))
        {
            return "net" + attributeValue[core.Length..];
        }

        return attributeValue.StartsWith(standard, StringComparison.Ordinal) ? "netstandard" + attributeValue[standard.Length..] : attributeValue;
    }

    private static string AttributeTypeName(MetadataReader md, CustomAttribute attribute)
    {
        EntityHandle parent;
        switch (attribute.Constructor.Kind)
        {
            case HandleKind.MemberReference:
                parent = md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                break;
            case HandleKind.MethodDefinition:
                parent = md.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
                break;
            default:
                return "";
        }

        if (parent.Kind == HandleKind.TypeReference)
        {
            var reference = md.GetTypeReference((TypeReferenceHandle)parent);
            return md.GetString(reference.Namespace) + "." + md.GetString(reference.Name);
        }

        if (parent.Kind == HandleKind.TypeDefinition)
        {
            var definition = md.GetTypeDefinition((TypeDefinitionHandle)parent);
            return md.GetString(definition.Namespace) + "." + md.GetString(definition.Name);
        }

        return "";
    }

    /// <summary>Resolve the complete layout independently of the fields mentioned by the IL.
    /// A named-field lookup alone cannot detect an extra field, even on an empty type.</summary>
    public static string? StorageMismatch(AssemblyImage image, IReadOnlyList<IrStorage> storage)
    {
        if (storage.Count == 0) return null;
        try
        {
            var md = image.Metadata;
            var names = new NameProvider(md);
            var qualified = new NameProvider(md, true);
            var owners = md.TypeDefinitions.ToLookup(h => names.GetTypeFromDefinition(md, h, 0), StringComparer.Ordinal);
            foreach (var layout in storage)
            {
                var definitions = owners[layout.Owner].ToList();
                if (definitions.Count != 1) return $"Spec.SameValues needs one definition of {layout.Owner} in the DLL.";
                var owner = md.GetTypeDefinition(definitions[0]);
                // A class with this name in another library can have fields of its own.
                if ((owner.Attributes & TypeAttributes.Sealed) == 0 || owner.BaseType.Kind != HandleKind.TypeReference ||
                    names.GetTypeFromReference(md, (TypeReferenceHandle)owner.BaseType, 0) != "System.Object" ||
                    !ProgramExtractor.IsOfCoreLibrary(md, (TypeReferenceHandle)owner.BaseType))
                {
                    return $"Spec.SameValues needs a sealed {layout.Owner} derived directly from object in the DLL.";
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var handle in owner.GetFields())
                {
                    var field = md.GetFieldDefinition(handle);
                    if ((field.Attributes & FieldAttributes.Static) != 0) continue;
                    var name = md.GetString(field.Name);
                    if (!seen.Add(name) || !layout.Fields.TryGetValue(name, out var expected) ||
                        field.DecodeSignature(qualified, null) != expected)
                    {
                        return $"Spec.SameValues found an extra, ambiguous or differently typed field {layout.Owner}::{name} in the DLL.";
                    }
                }

                if (layout.Fields.Keys.FirstOrDefault(n => !seen.Contains(n)) is { } missing)
                {
                    return $"Spec.SameValues cannot find {layout.Owner}::{missing} in the DLL.";
                }
            }

            return null;
        }
        catch (BadImageFormatException e)
        {
            return "Cannot read storage for Spec.SameValues: " + e.Message;
        }
    }

    /// <summary>
    /// The names of types as a contract writes them: <c>N.T/C</c>. The metadata keeps the namespace, the name and the type around a nested one apart, and the runtime looks for exactly these; so the text of a type a contract
    /// cannot name gets a backslash and reads like no other one (issue 292). That is a dot, a slash or a comma within a name, a comma within a namespace, and a type in a signature that has the name of a primitive one.
    /// </summary>
    private sealed class NameProvider(MetadataReader metadata, bool qualified = false) : ISignatureTypeProvider<string, object?>
    {
        private static readonly HashSet<string> Primitives = [.. Enum.GetNames<PrimitiveTypeCode>().Select(n => "System." + n)];

        private static string Marked(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("/", "\\/", StringComparison.Ordinal).Replace(",", "\\,", StringComparison.Ordinal);

        private static string Joined(string space, string name) => (space.Length == 0 ? "" : Marked(space) + ".") + Marked(name).Replace(".", "\\.", StringComparison.Ordinal);

        /// <param name="kind">Not 0 where a signature names the type. It has a code of its own for a primitive one (ECMA-335 II.23.2.16).</param>
        private static string Named(string text, byte kind) => kind != 0 && Primitives.Contains(text) ? "\\" + text : text;

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Void => "System.Void",
            PrimitiveTypeCode.Boolean => "System.Boolean",
            PrimitiveTypeCode.Char => "System.Char",
            PrimitiveTypeCode.SByte => "System.SByte",
            PrimitiveTypeCode.Byte => "System.Byte",
            PrimitiveTypeCode.Int16 => "System.Int16",
            PrimitiveTypeCode.UInt16 => "System.UInt16",
            PrimitiveTypeCode.Int32 => "System.Int32",
            PrimitiveTypeCode.UInt32 => "System.UInt32",
            PrimitiveTypeCode.Int64 => "System.Int64",
            PrimitiveTypeCode.UInt64 => "System.UInt64",
            PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double",
            PrimitiveTypeCode.String => "System.String",
            PrimitiveTypeCode.IntPtr => "System.IntPtr",
            PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
            PrimitiveTypeCode.Object => "System.Object",
            PrimitiveTypeCode.TypedReference => "System.TypedReference",
            _ => typeCode.ToString(),
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var definition = reader.GetTypeDefinition(handle);
            var name = Joined(reader.GetString(definition.Namespace), reader.GetString(definition.Name));
            var declaring = definition.GetDeclaringType();
            if (!declaring.IsNil)
            {
                return GetTypeFromDefinition(reader, declaring, 0) + "/" + name;
            }

            return Named((qualified ? "[" + reader.GetString(reader.GetAssemblyDefinition().Name) + "]" : "") + name, rawTypeKind);
        }

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var reference = reader.GetTypeReference(handle);
            var name = Joined(reader.GetString(reference.Namespace), reader.GetString(reference.Name));
            if (reference.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                return GetTypeFromReference(reader, (TypeReferenceHandle)reference.ResolutionScope, 0) + "/" + name;
            }

            return Named((qualified ? "[" + Scope(reader, handle) + "]" : "") + name, rawTypeKind);
        }

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        [Verify]
        public string GetSZArrayType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "[]");

            return elementType + "[]";
        }

        /// <summary>The runtime loads no array with another number of dimensions; in the bytes any number can stand.</summary>
        public string GetArrayType(string elementType, ArrayShape shape) => shape.Rank is >= 1 and <= 32 ? elementType + "[" + new string(',', shape.Rank - 1) + "]"
            : throw new BadImageFormatException("An array has " + shape.Rank.ToString(System.Globalization.CultureInfo.InvariantCulture) + " dimensions.");

        [Verify]
        public string GetByReferenceType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "&");

            return elementType + "&";
        }

        [Verify]
        public string GetPointerType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "*");

            return elementType + "*";
        }

        [Verify]
        public string GetPinnedType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType);

            return elementType;
        }

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

        [Verify]
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired)
        {
            Spec.Ensures((string r) => r == unmodifiedType);

            return unmodifiedType;
        }

        public string GetFunctionPointerType(MethodSignature<string> signature) => "method " + signature.ReturnType + " *(" + string.Join(",", signature.ParameterTypes) + ")";

        // Keeps the reader alive as long as the provider is in use.
        public MetadataReader Metadata { get; } = metadata;
    }
}
