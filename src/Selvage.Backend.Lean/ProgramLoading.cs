namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the runtime can load the types an initializer needs (ADR-30). C# compiles types that no runtime loads, for example with overlapping fields or of a gigabyte;
/// the first use of such a type throws, and in an initializer that spoils every static field next to it.
/// </summary>
public static partial class ProgramExtractor
{
    /// <summary>A type in a signature, with what it is made of.</summary>
    /// <param name="Own">The type of the assembly it names, if it does.</param>
    /// <param name="IsOpen">Whether it is or names a generic type of the assembly, or something else that is not looked into.</param>
    private sealed record Mention(bool IsValue, TypeDefinitionHandle Own, bool IsOpen, ImmutableArray<Mention> Parts);

    private sealed class MentionProvider : ISignatureTypeProvider<Mention, object?>
    {
        private static Mention Plain(bool isValue, bool isOpen = false, params ImmutableArray<Mention> parts) => new(isValue, default, isOpen, parts);

        public Mention GetPrimitiveType(PrimitiveTypeCode typeCode) => Plain(typeCode is not (PrimitiveTypeCode.Object or PrimitiveTypeCode.String));
        public Mention GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new(rawTypeKind == (byte)SignatureTypeKind.ValueType, handle, false, []);
        public Mention GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Plain(rawTypeKind == (byte)SignatureTypeKind.ValueType);
        public Mention GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        /// <summary>Instances of a generic type of the assembly can need ever new ones of each other; such a type does not load.</summary>
        public Mention GetGenericInstantiation(Mention genericType, ImmutableArray<Mention> typeArguments) => Plain(genericType.IsValue, genericType.IsOpen || !genericType.Own.IsNil, typeArguments);
        public Mention GetSZArrayType(Mention elementType) => Plain(false, parts: [elementType]);
        public Mention GetArrayType(Mention elementType, ArrayShape shape) => Plain(false, parts: [elementType]);
        public Mention GetByReferenceType(Mention elementType) => Plain(true, parts: [elementType]);
        public Mention GetPointerType(Mention elementType) => Plain(true, parts: [elementType]);
        public Mention GetFunctionPointerType(MethodSignature<Mention> signature) => Plain(true, true);
        public Mention GetGenericMethodParameter(object? genericContext, int index) => Plain(true, true);
        public Mention GetGenericTypeParameter(object? genericContext, int index) => Plain(true, true);

        [Verify]
        public Mention GetPinnedType(Mention elementType)
        {
            Spec.Ensures((Mention r) => ReferenceEquals(r, elementType));

            return elementType;
        }

        // A modifier is a mark for the compiler; the type is the same.
        [Verify]
        public Mention GetModifiedType(Mention modifier, Mention unmodifiedType, bool isRequired)
        {
            Spec.Ensures((Mention r) => ReferenceEquals(r, unmodifiedType));

            return unmodifiedType;
        }
    }

    private sealed partial class Reader
    {
        private static readonly MentionProvider Mentions = new();

        /// <summary>As much as a type may hold, counted in fields. Far from the limits of the runtime, and more than handwritten types have.</summary>
        private const int MostFields = 10_000;

        private readonly Dictionary<TypeDefinitionHandle, string?> loads = [];

        /// <summary>Why the type may not load; null if it does. That holds for all types it needs: its base classes, its interfaces, and the types of the values it holds.</summary>
        private string? Loads(TypeDefinitionHandle type) => loads.TryGetValue(type, out var known) ? known : loads[type] = Loads([new Mention(false, type, false, [])]);

        private string? Loads(IEnumerable<Mention> needed)
        {
            var open = new Queue<Mention>(needed);
            var seen = new HashSet<TypeDefinitionHandle>();
            while (open.TryDequeue(out var mention))
            {
                if (mention.IsOpen)
                {
                    return "a generic type of the assembly or a function pointer, which may not load";
                }

                foreach (var part in mention.Parts)
                {
                    open.Enqueue(part);
                }

                if (mention.Own.IsNil || !seen.Add(mention.Own))
                {
                    continue;
                }

                if (!IsLoadable(mention.Own, open))
                {
                    return $"{kinds.NameOf(mention.Own)}, a type that may not load";
                }
            }

            return null;
        }

        /// <summary>Looks at the type alone and puts what it needs into the queue.</summary>
        private bool IsLoadable(TypeDefinitionHandle handle, Queue<Mention> open)
        {
            var type = md.GetTypeDefinition(handle);
            if (type.GetGenericParameters().Count > 0 || Fields(handle, 0) > MostFields
                || ((type.Attributes & TypeAttributes.Abstract) == 0 && type.GetMethods().Any(m => (md.GetMethodDefinition(m).Attributes & MethodAttributes.Abstract) != 0)))
            {
                return false;
            }

            var ancestors = new HashSet<TypeDefinitionHandle> { handle };
            for (var at = type; at.BaseType.Kind == HandleKind.TypeDefinition && !at.BaseType.IsNil;)
            {
                var parent = (TypeDefinitionHandle)at.BaseType;
                at = md.GetTypeDefinition(parent);
                if (!ancestors.Add(parent) || (at.Attributes & (TypeAttributes.Sealed | TypeAttributes.Interface)) != 0)
                {
                    return false;
                }
            }

            foreach (var needed in type.GetInterfaceImplementations().Select(i => md.GetInterfaceImplementation(i).Interface).Append(type.BaseType).Where(t => !t.IsNil))
            {
                open.Enqueue(needed.Kind switch
                {
                    HandleKind.TypeDefinition => new Mention(false, (TypeDefinitionHandle)needed, false, []),
                    HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)needed).DecodeSignature(Mentions, null),
                    _ => new Mention(false, default, false, []),
                });
            }

            // The class of an object in a field is loaded when somebody makes one, the type of a value together with the type that holds it.
            foreach (var field in type.GetFields().Select(f => md.GetFieldDefinition(f).DecodeSignature(Mentions, null)).Where(f => f.IsValue))
            {
                open.Enqueue(field);
            }

            return true;
        }

        /// <summary>How many fields an object or a value of the type has, with those of the structs in it; more than <see cref="MostFields"/> if its layout is none of its own.</summary>
        private int Fields(TypeDefinitionHandle handle, int depth)
        {
            var type = md.GetTypeDefinition(handle);
            var size = type.GetLayout().Size;
            if (depth > 20 || size > MostFields || !MetadataFlags.HasPlainLayout((int)type.Attributes) || type.GetCustomAttributes().Any(a => kinds.IsNamed(md.GetCustomAttribute(a), "System.Runtime.CompilerServices.InlineArrayAttribute")))
            {
                return MostFields + 1;
            }

            var count = Math.Max(size, 1);
            foreach (var field in type.GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0))
            {
                var held = field.DecodeSignature(Mentions, null);
                // 64 is more than any struct of .NET that C# lets stand in a field.
                count += !held.IsValue ? 1 : held.Own.IsNil ? 64 : Fields(held.Own, depth + 1);
                if (count > MostFields)
                {
                    return count;
                }
            }

            return count;
        }

        /// <summary>
        /// Whether something else than an instruction that names the field by its own token can write it: a method that .NET connects with a private member by its name
        /// (<c>UnsafeAccessor</c>), or a reference to a member of that name in this assembly.
        /// </summary>
        private bool IsReachedOtherwise(FieldDefinition field)
        {
            var own = md.GetString(md.GetAssemblyDefinition().Name);
            bool Here(EntityHandle type) => type.Kind switch
            {
                HandleKind.TypeReference => Here(md.GetTypeReference((TypeReferenceHandle)type).ResolutionScope),
                HandleKind.AssemblyReference => string.Equals(md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)type).Name), own, StringComparison.OrdinalIgnoreCase),
                // The type of the field is not generic.
                HandleKind.TypeSpecification => md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)type).Signature).ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance,
                _ => true,
            };
            return md.MemberReferences.Select(md.GetMemberReference).Any(m => m.GetKind() == MemberReferenceKind.Field && md.GetString(m.Name) == md.GetString(field.Name) && Here(m.Parent))
                || md.MethodDefinitions.Select(md.GetMethodDefinition).Any(m => m.GetCustomAttributes().Any(a => kinds.IsNamed(md.GetCustomAttribute(a), "System.Runtime.CompilerServices.UnsafeAccessorAttribute")));
        }
    }
}
