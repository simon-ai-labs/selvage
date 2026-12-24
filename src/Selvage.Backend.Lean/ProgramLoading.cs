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
    private sealed record Mention(bool IsValue, TypeDefinitionHandle Own, bool IsOpen, ImmutableArray<Mention> Parts)
    {
        /// <summary>How many type arguments and arrays stand in each other.</summary>
        public int Depth { get; } = Parts.IsEmpty ? 0 : Parts.Max(p => p.Depth) + 1;
    }

    /// <param name="isKnown">Whether the runtime is known to load a type of another assembly.</param>
    private sealed class MentionProvider(Func<TypeReferenceHandle, bool> isKnown) : ISignatureTypeProvider<Mention, object?>
    {
        /// <summary>The runtime loads no array with more.</summary>
        private const int MostDimensions = 32;

        private static Mention Plain(bool isValue, bool isOpen = false, params ImmutableArray<Mention> parts) => new(isValue, default, isOpen, parts);

        // A number is as small as a reference, and it needs no other type.
        public Mention GetPrimitiveType(PrimitiveTypeCode typeCode) => Plain(typeCode == PrimitiveTypeCode.TypedReference);
        public Mention GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new(rawTypeKind == (byte)SignatureTypeKind.ValueType, handle, false, []);
        public Mention GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Plain(rawTypeKind == (byte)SignatureTypeKind.ValueType, !isKnown(handle));
        public Mention GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        /// <summary>Instances of a generic type of the assembly can need ever new ones of each other; such a type does not load.</summary>
        public Mention GetGenericInstantiation(Mention genericType, ImmutableArray<Mention> typeArguments) => Plain(genericType.IsValue, genericType.IsOpen || !genericType.Own.IsNil, typeArguments);
        public Mention GetSZArrayType(Mention elementType) => Plain(false, parts: [elementType]);
        public Mention GetArrayType(Mention elementType, ArrayShape shape) => Plain(false, shape.Rank > MostDimensions, [elementType]);
        public Mention GetByReferenceType(Mention elementType) => Plain(true, parts: [elementType]);
        public Mention GetPointerType(Mention elementType) => Plain(true, parts: [elementType]);
        public Mention GetFunctionPointerType(MethodSignature<Mention> signature) => Plain(true, true);
        // It stands only in the constraints of a generic method here, which are loaded without an argument for it.
        public Mention GetGenericMethodParameter(object? genericContext, int index) => Plain(false);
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
        private MentionProvider? mentions;

        private MentionProvider Mentions => mentions ??= new(IsKnown);

        /// <summary>
        /// The bytes an object or a value may take here at most. The runtime makes no array whose entries are larger than 64 KB, and has a much higher limit for fields.
        /// </summary>
        private const int MostBytes = 32_000;

        /// <summary>The members of a type with its base classes. The runtime takes about 65 000 and fails with some thousand base classes.</summary>
        private const int MostMembers = 10_000;

        /// <summary>The types that one needs, its base classes, and the type arguments in each other.</summary>
        private const int MostTypes = 100;

        private readonly Dictionary<TypeDefinitionHandle, string?> loads = [];

        /// <summary>The members that the accessors of the assembly name.</summary>
        private HashSet<string>? accessors;

        /// <summary>Why the type may not load; null if it does. That holds for all types it needs: its base classes, its interfaces, and the types of the values it holds.</summary>
        private string? Loads(TypeDefinitionHandle type) => loads.TryGetValue(type, out var known) ? known : loads[type] = Loads([new Mention(false, type, false, [])]);

        private string? Loads(IEnumerable<Mention> needed)
        {
            var open = new Queue<Mention>(needed);
            var seen = new HashSet<TypeDefinitionHandle>();
            while (open.TryDequeue(out var mention))
            {
                if (mention.IsOpen || mention.Depth > MostTypes)
                {
                    return "a generic type of the assembly, a type of a library outside of .NET, a function pointer or an array with too many dimensions, which may not load";
                }

                if (mention.IsValue && mention.Own.IsNil && Bytes(mention, 0) > MostBytes)
                {
                    return "a type that may be too large to load";
                }

                foreach (var part in mention.Parts)
                {
                    open.Enqueue(part);
                }

                if (mention.Own.IsNil || !seen.Add(mention.Own))
                {
                    continue;
                }

                if (seen.Count > MostTypes || !IsLoadable(mention.Own, open))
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
            if (type.GetGenericParameters().Count > 0 || Bytes(handle, 0) > MostBytes || type.GetMethods().Any(m => !IsOrdinary(md.GetMethodDefinition(m), handle))
                || ((type.Attributes & TypeAttributes.Abstract) == 0 && type.GetMethods().Any(m => (md.GetMethodDefinition(m).Attributes & MethodAttributes.Abstract) != 0)))
            {
                return false;
            }

            var ancestors = new HashSet<TypeDefinitionHandle> { handle };
            var members = type.GetMethods().Count + type.GetFields().Count + type.GetInterfaceImplementations().Count;
            for (var at = type; at.BaseType.Kind == HandleKind.TypeDefinition && !at.BaseType.IsNil;)
            {
                var parent = (TypeDefinitionHandle)at.BaseType;
                at = md.GetTypeDefinition(parent);
                members += at.GetMethods().Count + at.GetFields().Count + at.GetInterfaceImplementations().Count;
                if (!ancestors.Add(parent) || ancestors.Count > MostTypes || (at.Attributes & (TypeAttributes.Sealed | TypeAttributes.Interface)) != 0)
                {
                    return false;
                }
            }

            if (members > MostMembers)
            {
                return false;
            }

            foreach (var needed in type.GetInterfaceImplementations().Select(i => md.GetInterfaceImplementation(i).Interface).Append(type.BaseType).Where(t => !t.IsNil))
            {
                open.Enqueue(Mentioned(needed));
            }

            // The runtime also loads what a generic method asks of its type arguments, and the result of a method that overrides one with a more general result.
            foreach (var method in type.GetMethods().Select(md.GetMethodDefinition))
            {
                foreach (var constraint in method.GetGenericParameters().SelectMany(p => md.GetGenericParameter(p).GetConstraints()).Select(c => md.GetGenericParameterConstraint(c).Type))
                {
                    open.Enqueue(Mentioned(constraint));
                }

                if (method.GetCustomAttributes().Any(a => kinds.IsNamed(md.GetCustomAttribute(a), "System.Runtime.CompilerServices.PreserveBaseOverridesAttribute")))
                {
                    open.Enqueue(method.DecodeSignature(Mentions, null).ReturnType);
                }
            }

            // The class of an object in a field is loaded when somebody makes one, the type of a value together with the type that holds it.
            foreach (var field in type.GetFields().Select(f => md.GetFieldDefinition(f).DecodeSignature(Mentions, null)).Where(f => f.IsValue))
            {
                open.Enqueue(field);
            }

            return true;
        }

        private Mention Mentioned(EntityHandle type) => type.Kind switch
        {
            HandleKind.TypeDefinition => new Mention(false, (TypeDefinitionHandle)type, false, []),
            HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(Mentions, null),
            _ => new Mention(false, default, !IsKnown((TypeReferenceHandle)type), []),
        };

        /// <summary>
        /// Whether a type of another assembly is one of .NET, which its own tests have loaded, or an enum that was read from its DLL. What a library declares is not looked at here.
        /// </summary>
        private bool IsKnown(TypeReferenceHandle type) => kinds.IsOfFramework(type) || foreign.ContainsKey(kinds.Parent(type).Name);

        /// <summary>Whether the runtime accepts the flags of the method (ECMA-335 II.23.1.11); with others it does not load the type. Those of a delegate are its own.</summary>
        private bool IsOrdinary(MethodDefinition method, TypeDefinitionHandle type)
        {
            // All others are for methods of .NET itself, or for code that is no IL. A delegate has methods without a body.
            const MethodImplAttributes harmless = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization | MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization
                | MethodImplAttributes.PreserveSig | MethodImplAttributes.ForwardRef | MethodImplAttributes.Async;
            var allowed = kinds.IsValueType(type) ? harmless : harmless | MethodImplAttributes.Synchronized;
            return kinds.IsDelegate(type) || ((method.ImplAttributes & ~allowed) == 0 && ((method.Attributes & MethodAttributes.PinvokeImpl) == 0 || method.GetGenericParameters().Count == 0));
        }

        /// <summary>At least as many bytes as a value of the type, or a reference to an object of it, takes.</summary>
        private int Bytes(Mention type, int depth)
        {
            if (!type.IsValue)
            {
                return 8;
            }

            if (!type.Own.IsNil)
            {
                return Bytes(type.Own, depth + 1);
            }

            // 64 is a Vector512, the largest struct of .NET without type arguments in it; an InlineArray16 holds its argument 16 times.
            var count = 64L;
            foreach (var part in type.Parts)
            {
                count += 16L * (depth > 20 ? MostBytes : Bytes(part, depth + 1));
            }

            return (int)Math.Min(count, MostBytes + 1);
        }

        /// <summary>At least as many bytes as the fields of the type take; more than <see cref="MostBytes"/> if its layout is none of its own.</summary>
        private int Bytes(TypeDefinitionHandle handle, int depth)
        {
            var type = md.GetTypeDefinition(handle);
            var size = type.GetLayout().Size;
            if (depth > 20 || size > MostBytes || !MetadataFlags.HasPlainLayout((int)type.Attributes) || type.GetCustomAttributes().Any(a => kinds.IsNamed(md.GetCustomAttribute(a), "System.Runtime.CompilerServices.InlineArrayAttribute")))
            {
                return MostBytes + 1;
            }

            var count = Math.Max(size, 1);
            foreach (var field in type.GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0))
            {
                count += Bytes(field.DecodeSignature(Mentions, null), depth);
                if (count > MostBytes)
                {
                    return MostBytes + 1;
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
                || HasAccessor(md.GetString(field.Name));
        }

        /// <summary>
        /// Whether an <c>UnsafeAccessor</c> of the assembly can reach a field of this name or a static constructor, which would run again. For which type it is meant is not looked at.
        /// </summary>
        private bool HasAccessor(string field)
        {
            accessors ??= [.. md.MethodDefinitions.Select(md.GetMethodDefinition).SelectMany(m => m.GetCustomAttributes().Select(md.GetCustomAttribute)
                .Where(a => kinds.IsNamed(a, "System.Runtime.CompilerServices.UnsafeAccessorAttribute")).Select(a => Accessed(a) ?? md.GetString(m.Name)))];
            return accessors.Contains(field) || accessors.Contains(".cctor");
        }

        /// <summary>The member an <c>UnsafeAccessor</c> names; null if it names none and so means that of its own name (ECMA-335 II.23.3).</summary>
        private string? Accessed(CustomAttribute attribute)
        {
            var value = md.GetBlobReader(attribute.Value);
            // The prolog, the kind of the member, and one named argument: a property of type string.
            if (value.ReadUInt16() != 1 || value.ReadInt32() < 0 || value.ReadUInt16() == 0)
            {
                return null;
            }

            return value.ReadByte() == 0x54 && value.ReadByte() == 0x0E && value.ReadSerializedString() == "Name" ? value.ReadSerializedString() : ".cctor";
        }
    }
}
