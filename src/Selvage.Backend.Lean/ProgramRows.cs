namespace Selvage.Backend.Lean;

/// <summary>
/// The rows of the metadata that the runtime reads together with a type although no instruction names them: all its fields and methods, and the same of the types it needs. With a flag it does not know in one
/// of them it loads none of the types, and a call throws where the tables of a program show nothing (issue 149).
/// </summary>
public static partial class ProgramExtractor
{
    /// <summary>The first row with a flag the model does not know for a method over plain values: the types it needs are the one it stands in and those of its signature, which can be enums.</summary>
    internal static (string Name, int Flags)? UnknownRow(MetadataReader md, MethodDefinition method)
    {
        var signature = method.DecodeSignature(new MentionProvider(_ => new Foreign(1)), null);
        return UnknownRow(md, [method.GetDeclaringType()], [.. signature.ParameterTypes, signature.ReturnType]);
    }

    /// <summary>
    /// The first row with a flag the model does not know, among the types and what is loaded with them: base classes, interfaces, the types around them, those of the values in their fields, and what a generic
    /// type or method asks of its type arguments, and the results of overriding methods that it compares. Null if there is none.
    /// </summary>
    internal static (string Name, int Flags)? UnknownRow(MetadataReader md, IEnumerable<TypeDefinitionHandle> named, params IReadOnlyList<Mention> mentioned)
    {
        var mentions = new MentionProvider(_ => new Foreign(1));
        var open = new Queue<TypeDefinitionHandle>(named);
        var seen = new HashSet<TypeDefinitionHandle>();

        void Mentioned(Mention mention)
        {
            if (!mention.Own.IsNil)
            {
                open.Enqueue(mention.Own);
            }

            foreach (var part in mention.Parts)
            {
                Mentioned(part);
            }
        }

        void Needed(EntityHandle type)
        {
            if (type.Kind == HandleKind.TypeSpecification)
            {
                Mentioned(md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(mentions, null));
            }
            else if (type.Kind == HandleKind.TypeDefinition && !type.IsNil)
            {
                open.Enqueue((TypeDefinitionHandle)type);
            }
        }

        void Constraints(GenericParameterHandleCollection parameters)
        {
            foreach (var constraint in parameters.SelectMany(p => md.GetGenericParameter(p).GetConstraints()))
            {
                Needed(md.GetGenericParameterConstraint(constraint).Type);
            }
        }

        foreach (var mention in mentioned)
        {
            Mentioned(mention);
        }

        while (open.TryDequeue(out var handle))
        {
            if (!seen.Add(handle))
            {
                continue;
            }

            var type = md.GetTypeDefinition(handle);
            var name = new Lazy<string>(() => AssemblyImage.NameOf(md, handle));
            // Interfaces and layouts are looked at where an object or a value of the type takes part. That they fit the rest of the metadata is asked with the loading (ReferencedAssemblies.RequireFlags).
            var unknown = CilExtractor.UnknownOfLoaded(md, type);
            if (unknown != 0)
            {
                return (name.Value, unknown);
            }

            var parent = type.BaseType.Kind == HandleKind.TypeReference ? md.GetTypeReference((TypeReferenceHandle)type.BaseType) is var reference && md.StringComparer.Equals(reference.Namespace, "System") ? md.GetString(reference.Name) : null : null;
            foreach (var field in type.GetFields().Select(md.GetFieldDefinition))
            {
                unknown = UnknownOf(field, parent == "Enum");
                if (unknown != 0)
                {
                    return ($"{name.Value}::{md.GetString(field.Name)}", unknown);
                }

                // The class of an object in a field is loaded when somebody makes one.
                if (field.DecodeSignature(mentions, null) is { IsValue: true } held)
                {
                    Mentioned(held);
                }
            }

            foreach (var method in type.GetMethods().Select(md.GetMethodDefinition))
            {
                unknown = UnknownOf(md, method, parent);
                if (unknown != 0)
                {
                    return ($"{name.Value}::{md.GetString(method.Name)}", unknown);
                }

                Constraints(method.GetGenericParameters());
            }

            foreach (var compared in TypeLoading.Compared(md, type, mentions))
            {
                Mentioned(compared);
            }

            Constraints(type.GetGenericParameters());
            Needed(type.BaseType);
            Needed(type.GetDeclaringType());
            foreach (var implemented in type.GetInterfaceImplementations())
            {
                Needed(md.GetInterfaceImplementation(implemented).Interface);
            }
        }

        return null;
    }

    /// <summary>The reason to refuse a row with a flag the model does not know; null if it has none. The tables in the proof file have no place for one, so nothing there would show it.</summary>
    internal static string? Unknown(int flags, string name)
        => flags == 0 ? null : $"{name} has metadata flags the model does not know (0x{flags.ToString("X", CultureInfo.InvariantCulture)}); that is outside the profile.";

    /// <summary>The unknown flags of a field nobody uses. A constant and data in the file are known where the value or the data is there; the runtime loads no constant that is also readonly.</summary>
    private static int UnknownOf(FieldDefinition field, bool ofEnum)
    {
        const FieldAttributes both = FieldAttributes.Literal | FieldAttributes.InitOnly;
        var more = MetadataFlags.MoreOfField(!MetadataFlags.IsInstanceField((int)field.Attributes), !field.GetDefaultValue().IsNil, field.GetRelativeVirtualAddress() != 0, ofEnum);
        return MetadataFlags.UnknownOfField((int)field.Attributes & ~more) | ((field.Attributes & both) == both ? (int)FieldAttributes.InitOnly : 0);
    }

    /// <summary>
    /// The unknown flags of a method nobody uses: those of its attributes, or if there are none, those of the implementation, a word of its own. C# marks a method for native code with <c>PinvokeImpl</c>, which needs the
    /// name of the library, and with <c>HasSecurity</c> where it has <c>SuppressUnmanagedCodeSecurity</c>; .NET reads that no more.
    /// </summary>
    /// <param name="parent">The name of the base class if it is one of the namespace <c>System</c>.</param>
    private static int UnknownOf(MetadataReader md, MethodDefinition method, string? parent)
    {
        var native = !method.GetImport().Module.IsNil && method.GetGenericParameters().Count == 0;
        var unknown = MetadataFlags.UnknownOfMethod((int)(method.Attributes & ~(MethodAttributes.HasSecurity | (native ? MethodAttributes.PinvokeImpl : 0))));
        return unknown != 0 ? unknown : MetadataFlags.UnknownOfImplementation((int)method.ImplAttributes, parent == "MulticastDelegate", parent is "ValueType" or "Enum", ReturnsTask(md, method));
    }

    /// <summary>Whether the method returns a task. The runtime loads no other method with the mark <c>Async</c> (0x2000).</summary>
    private static bool ReturnsTask(MetadataReader md, MethodDefinition method)
    {
        // The header, the number of type parameters, that of parameters, then the result (ECMA-335 II.23.2.1).
        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadSignatureHeader().IsGeneric)
        {
            signature.ReadCompressedInteger();
        }

        signature.ReadCompressedInteger();
        var code = signature.ReadSignatureTypeCode();
        if (code == SignatureTypeCode.GenericTypeInstance)
        {
            code = signature.ReadSignatureTypeCode();
        }

        return code == SignatureTypeCode.TypeHandle && signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type && md.GetTypeReference((TypeReferenceHandle)type) is var task
            && md.StringComparer.Equals(task.Namespace, "System.Threading.Tasks") && md.GetString(task.Name) is "Task" or "Task`1" or "ValueTask" or "ValueTask`1";
    }
}
