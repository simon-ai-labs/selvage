namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the runtime can load the types an initializer needs (ADR-30). C# compiles types that no runtime loads, for example with overlapping fields or of a gigabyte;
/// the first use of such a type throws, and in an initializer that spoils every static field next to it.
/// </summary>
public static partial class ProgramExtractor
{
    /// <summary>A type in a signature, with what it is made of.</summary>
    /// <param name="Own">The type of the assembly it names, if it does.</param>
    /// <param name="Size">For a value of another assembly without type arguments: at least the bytes it takes.</param>
    /// <param name="IsOpen">Whether it is or names a generic type of the assembly, or something else that is not looked into.</param>
    private sealed record Mention(bool IsValue, TypeDefinitionHandle Own, bool IsOpen, ImmutableArray<Mention> Parts, int Size = 64)
    {
        /// <summary>How many type arguments and arrays stand in each other.</summary>
        public int Depth { get; } = Parts.IsEmpty ? 0 : Parts.Max(p => p.Depth) + 1;
    }

    /// <param name="bytes">The bytes a type of another assembly takes at most; 0 if the runtime is not known to load it.</param>
    private sealed class MentionProvider(Func<TypeReferenceHandle, int> bytes) : ISignatureTypeProvider<Mention, object?>
    {
        private static Mention Plain(bool isValue, bool isOpen = false, params ImmutableArray<Mention> parts) => new(isValue, default, isOpen, parts);

        // A number is as small as a reference, and it needs no other type.
        public Mention GetPrimitiveType(PrimitiveTypeCode typeCode) => Plain(typeCode == PrimitiveTypeCode.TypedReference);
        public Mention GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new(rawTypeKind == (byte)SignatureTypeKind.ValueType, handle, false, []);
        public Mention GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
            => new(rawTypeKind == (byte)SignatureTypeKind.ValueType, default, bytes(handle) == 0, [], bytes(handle));
        public Mention GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        /// <summary>Instances of a generic type of the assembly can need ever new ones of each other; such a type does not load.</summary>
        public Mention GetGenericInstantiation(Mention genericType, ImmutableArray<Mention> typeArguments) => Plain(genericType.IsValue, genericType.IsOpen || !genericType.Own.IsNil, typeArguments);
        public Mention GetSZArrayType(Mention elementType) => Plain(false, parts: [elementType]);

        /// <summary>The runtime of .NET 11 reads one wrongly in a constraint, and loads none with more than 32 dimensions.</summary>
        public Mention GetArrayType(Mention elementType, ArrayShape shape) => Plain(false, true);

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
        /// <summary>The namespace of the attributes the runtime reads.</summary>
        private const string Services = "System.Runtime.CompilerServices";

        private MentionProvider? mentions;

        private MentionProvider Mentions => mentions ??= new(Known);

        /// <summary>
        /// The bytes an object or a value may take here at most. The runtime makes no array whose entries are larger than 64 KB, and has a much higher limit for fields.
        /// </summary>
        private const int MostBytes = 32_000;

        /// <summary>The members of a type with its base classes. The runtime takes about 65 000 and fails with some thousand base classes.</summary>
        private const int MostMembers = 10_000;

        /// <summary>The types that one needs, its base classes, and the type arguments in each other.</summary>
        private const int MostTypes = 100;

        private readonly Dictionary<TypeDefinitionHandle, string?> loads = [];

        private bool? hasStaticAccessor;

        /// <summary>
        /// Why one of the types may not load that an initializer names; null if all of them are on a short list. C# compiles too many types that the runtime refuses for a list of those: only numbers,
        /// <c>bool</c>, <c>string</c>, <c>object</c>, reference types of .NET, one-dimensional arrays, and of the assembly enums, delegate types and simple classes pass, and what they name has to pass as well.
        /// </summary>
        /// <param name="owner">The type with the initializer. It is loaded already when that runs.</param>
        private string? Simple(IEnumerable<Mention> needed, TypeDefinitionHandle owner)
        {
            var open = new Queue<Mention>(needed);
            var seen = new HashSet<TypeDefinitionHandle>();
            var members = 0;
            while (open.TryDequeue(out var mention))
            {
                if (mention.IsOpen || mention.Depth > MostTypes || (mention.IsValue && mention.Own.IsNil))
                {
                    return "a type that is not simple";
                }

                foreach (var part in mention.Parts)
                {
                    open.Enqueue(part);
                }

                if (!mention.Own.IsNil && IsByRefLike(mention.Own))
                {
                    return $"{kinds.NameOf(mention.Own)}, a type that is not simple";
                }

                if (mention.Own.IsNil || mention.Own == owner || !seen.Add(mention.Own))
                {
                    continue;
                }

                var type = md.GetTypeDefinition(mention.Own);
                members += type.GetMethods().Count + type.GetFields().Count;
                if (seen.Count > MostTypes || members > MostMembers || !IsSimple(mention.Own, open))
                {
                    return $"{kinds.NameOf(mention.Own)}, a type that is not simple";
                }

                // The runtime loads the type around a nested one as well.
                if (!type.GetDeclaringType().IsNil)
                {
                    open.Enqueue(new Mention(false, type.GetDeclaringType(), false, []));
                }
            }

            return null;
        }

        /// <summary>
        /// Whether the type alone is an enum, a delegate type or a simple class: with the flags C# gives an ordinary class, without type parameters, interfaces, generic or special methods, and derived from
        /// <c>object</c> or another one. What its fields and its signature as a delegate type name goes into the queue.
        /// </summary>
        private bool IsSimple(TypeDefinitionHandle handle, Queue<Mention> open)
        {
            const TypeAttributes ordinary = TypeAttributes.VisibilityMask | TypeAttributes.Sealed | TypeAttributes.Abstract | TypeAttributes.BeforeFieldInit;
            var type = md.GetTypeDefinition(handle);
            var isDelegate = kinds.IsDelegate(handle);
            if ((type.Attributes & ~ordinary) != 0 || type.GetGenericParameters().Count > 0 || type.GetInterfaceImplementations().Count > 0)
            {
                return false;
            }

            if (isDelegate)
            {
                foreach (var named in type.GetMethods().Select(m => md.GetMethodDefinition(m).DecodeSignature(Mentions, null)).SelectMany(m => m.ParameterTypes.Add(m.ReturnType)))
                {
                    open.Enqueue(named);
                }

                return true;
            }

            if (kinds.IsEnum(handle))
            {
                return true;
            }

            if (kinds.IsValueType(handle) || !type.GetMethods().Select(md.GetMethodDefinition).All(IsSimple))
            {
                return false;
            }

            if (type.BaseType.Kind == HandleKind.TypeDefinition)
            {
                open.Enqueue(new Mention(false, (TypeDefinitionHandle)type.BaseType, false, []));
            }

            foreach (var field in type.GetFields())
            {
                open.Enqueue(md.GetFieldDefinition(field).DecodeSignature(Mentions, null));
            }

            return IsObject(type.BaseType) || type.BaseType.Kind == HandleKind.TypeDefinition;
        }

        private bool IsSimple(MethodDefinition method)
        {
            const MethodImplAttributes harmless = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization | MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
            return (method.ImplAttributes & ~harmless) == 0 && (method.Attributes & MethodAttributes.PinvokeImpl) == 0 && method.GetGenericParameters().Count == 0
                && (method.RelativeVirtualAddress != 0) == ((method.Attributes & MethodAttributes.Abstract) == 0)
                && !CilExtractor.HasAttribute(md, method.GetCustomAttributes(), Services, "PreserveBaseOverridesAttribute");
        }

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
                    return "a generic type of the assembly, a type of a library outside of .NET, a function pointer or an array with several dimensions, which may not load";
                }

                if (mention.IsValue && mention.Own.IsNil && Bytes(mention, 0) > MostBytes)
                {
                    return "a type that may be too large to load";
                }

                foreach (var part in mention.Parts)
                {
                    // A struct with such an argument mostly holds it in a field, where a ref struct cannot stand.
                    if (part.IsValue && !part.Own.IsNil && IsByRefLike(part.Own))
                    {
                        return $"{kinds.NameOf(part.Own)}, a type that may not load";
                    }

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
            // .NET loads no type of the Windows Runtime, and a class with a sequential layout only if that of its base class is, too.
            var isSequential = (type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.SequentialLayout && !kinds.IsValueType(handle);
            if ((type.Attributes & TypeAttributes.WindowsRuntime) != 0 || (isSequential && !IsObject(type.BaseType)
                && !(type.BaseType.Kind == HandleKind.TypeDefinition && (md.GetTypeDefinition((TypeDefinitionHandle)type.BaseType).Attributes & TypeAttributes.LayoutMask) == TypeAttributes.SequentialLayout)))
            {
                return false;
            }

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

            // Before a nested type the runtime loads the one around it. The class C# writes for lambdas is used only in there.
            if (!type.GetDeclaringType().IsNil && !md.GetString(type.Name).StartsWith("<>", StringComparison.Ordinal))
            {
                open.Enqueue(new Mention(false, type.GetDeclaringType(), false, []));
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

                if (CilExtractor.HasAttribute(md, method.GetCustomAttributes(), Services, "PreserveBaseOverridesAttribute"))
                {
                    // It compares the result with those of the methods it overrides.
                    foreach (var compared in ancestors.SelectMany(a => md.GetTypeDefinition(a).GetMethods()).Select(md.GetMethodDefinition).Where(m => md.GetString(m.Name) == md.GetString(method.Name)))
                    {
                        open.Enqueue(compared.DecodeSignature(Mentions, null).ReturnType);
                    }
                }
            }

            // The class of an object in a field is loaded when somebody makes one, the type of a value together with the type that holds it.
            foreach (var field in type.GetFields().Select(md.GetFieldDefinition))
            {
                var held = field.DecodeSignature(Mentions, null);
                if (held.IsValue)
                {
                    // A ref struct can stand only in an object of another one.
                    if (!held.Own.IsNil && IsByRefLike(held.Own) && ((field.Attributes & FieldAttributes.Static) != 0 || !IsByRefLike(handle)))
                    {
                        return false;
                    }

                    open.Enqueue(held);
                }
            }

            return true;
        }

        /// <summary>Whether the type has the mark of a ref struct, which the runtime also reads on an enum.</summary>
        private bool IsByRefLike(TypeDefinitionHandle type) => CilExtractor.HasAttribute(md, md.GetTypeDefinition(type).GetCustomAttributes(), Services, "IsByRefLikeAttribute");

        private Mention Mentioned(EntityHandle type) => type.Kind switch
        {
            HandleKind.TypeDefinition => new Mention(false, (TypeDefinitionHandle)type, false, []),
            HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(Mentions, null),
            _ => new Mention(false, default, Known((TypeReferenceHandle)type) == 0, []),
        };

        /// <summary>
        /// Whether a type of another assembly is one of .NET, which its own tests have loaded, or an enum that was read from its DLL. What a library declares is not looked at here.
        /// </summary>
        /// <returns>The bytes a value of it takes at most; 0 if it is none of them.</returns>
        private int Known(TypeReferenceHandle type) => foreign.ContainsKey(kinds.Parent(type).Name) ? 8 : !kinds.IsOfFramework(type) ? 0
            : kinds.Parent(type).Name is "System.DateTime" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.Guid" or "System.Decimal" or "System.Threading.CancellationToken" ? 16
            // The largest public struct of .NET 11 without type arguments takes 768 bytes (FileSystemEntry).
            : 1024;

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

            // An InlineArray16 holds its argument 16 times, a Vector512 always takes 64 bytes.
            var count = (long)type.Size;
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
            if (depth > 20 || size > MostBytes || !MetadataFlags.HasPlainLayout((int)type.Attributes) || CilExtractor.HasAttribute(md, type.GetCustomAttributes(), Services, "InlineArrayAttribute"))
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
                || HasStaticAccessor();
        }

        /// <summary>
        /// Whether an <c>UnsafeAccessor</c> of the assembly reaches a static member: a field, or a static constructor, which would run again. Which one it names is not looked at,
        /// because the runtime finds the member in ways of its own, for example up to the first zero character of the name.
        /// </summary>
        private bool HasStaticAccessor()
            => hasStaticAccessor ??= md.MethodDefinitions.SelectMany(m => md.GetMethodDefinition(m).GetCustomAttributes())
                .Any(a => CilExtractor.IsNamed(md, a, Services, "UnsafeAccessorAttribute") && !ReachesAnObject(md.GetBlobReader(md.GetCustomAttribute(a).Value)));

        /// <summary>The prolog and the kind of the member (ECMA-335 II.23.3): a constructor, a method or a field of an object. Everything else counts as static.</summary>
        private static bool ReachesAnObject(BlobReader value) => value.Length >= 6 && value.ReadUInt16() == 1 && value.ReadInt32() is 0 or 1 or 3;
    }
}
