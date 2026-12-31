namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the runtime can load the types an initializer or a method needs (ADR-30). C# compiles types that no runtime loads, for example with overlapping fields or of a gigabyte;
/// the first use of such a type throws, wherever it stands. In an initializer that spoils every static field next to it.
/// </summary>
public static partial class ProgramExtractor
{
    /// <summary>The flags that a method of any type can have. All others are for methods of .NET itself, or for code that is no IL.</summary>
    internal const MethodImplAttributes Harmless = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization | MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization
        | MethodImplAttributes.PreserveSig | MethodImplAttributes.ForwardRef | MethodImplAttributes.Async;

    /// <summary>
    /// The bytes an object or a value may take here at most. The runtime makes no array whose entries are larger than 64 KB, and has a much higher limit for fields.
    /// </summary>
    internal const int MostBytes = 32_000;

    /// <summary>The members of a type with its base classes. The runtime takes about 65 000 and fails with some thousand base classes.</summary>
    internal const int MostMembers = 10_000;

    /// <summary>What is known of a type of another assembly.</summary>
    /// <param name="Bytes">The bytes a value of it takes at most beside its type arguments; 0 if the runtime is not known to load it.</param>
    /// <param name="Times">How often it can hold each type argument.</param>
    /// <param name="IsBits">Whether there is no reference in it.</param>
    /// <param name="IsDistant">Whether it holds its type argument only behind a reference, so that a struct can hold it with itself as the argument.</param>
    /// <param name="TakesRefStructs">Whether a ref struct of the assembly can be its type argument here.</param>
    private readonly record struct Foreign(int Bytes, int Times = 1, bool IsBits = false, bool IsDistant = false, bool TakesRefStructs = false);

    /// <summary>A type in a signature, with what it is made of.</summary>
    /// <param name="Own">The type of the assembly it names, if it does.</param>
    /// <param name="Obstacle">What it is or names, if that is not looked into, for example a generic type of the assembly.</param>
    private sealed record Mention(bool IsValue, TypeDefinitionHandle Own, string? Obstacle, ImmutableArray<Mention> Parts)
    {
        /// <summary>How many type arguments and arrays stand in each other.</summary>
        public int Depth { get; } = Parts.IsEmpty ? 0 : Parts.Max(p => p.Depth) + 1;

        /// <summary>The number of the type parameter of a generic type, if it is one.</summary>
        public int? Variable { get; init; }

        /// <summary>What is known of a type of another assembly.</summary>
        public Foreign Foreign { get; init; }

        /// <summary>The reference to a type of another assembly, with what the signature says it is.</summary>
        public (TypeReferenceHandle Type, SignatureTypeKind Kind) Reference { get; init; }

        /// <summary>What tells it from other types of its form, if it names no type of the assembly.</summary>
        public string Form { get; init; } = "";

        /// <summary>Two mentions with the same key are the same type.</summary>
        public string Key => (Variable is { } at ? $"!{at}" : Own.IsNil ? Form : $"#{MetadataTokens.GetRowNumber(Own)}") + (Parts.IsEmpty ? "" : $"<{string.Join(',', Parts.Select(p => p.Key))}>");

        /// <summary>The type that comes about when a generic type with this in its definition gets type arguments.</summary>
        public Mention With(ImmutableArray<Mention> arguments)
            => Variable is { } at ? (at < arguments.Length ? arguments[at] : this) : HasVariable ? new(IsValue, Own, Obstacle, [.. Parts.Select(p => p.With(arguments))]) { Foreign = Foreign, Reference = Reference, Form = Form, IsBits = IsBits, IsAddress = IsAddress } : this;

        /// <summary>Whether it is a number, <c>bool</c>, <c>char</c> or an address: a value without a reference in it.</summary>
        public bool IsBits { get; init; }

        /// <summary>Whether it is an address. What it points to is not in it.</summary>
        public bool IsAddress { get; init; }

        /// <summary>Whether a type parameter stands in it, or is it.</summary>
        public bool HasVariable => Variable is not null || Parts.Any(p => p.HasVariable);

        public bool HasSeveralDimensions => Obstacle == MentionProvider.Several || Parts.Any(p => p.HasSeveralDimensions);

        /// <summary>
        /// Whether a generic type of the assembly in it stands with type arguments that are put together from type parameters, as <c>A&lt;A&lt;T&gt;&gt;</c> or <c>A&lt;List&lt;T&gt;&gt;</c>.
        /// In the definition of a generic type that can need ever new instances; the runtime loads no such type.
        /// </summary>
        public bool Grows => (!Own.IsNil && Parts.Any(p => p.Variable is null && p.HasVariable)) || Parts.Any(p => p.Grows);
    }

    /// <param name="known">What is known of a type of another assembly.</param>
    private sealed class MentionProvider(Func<TypeReferenceHandle, Foreign> known) : ISignatureTypeProvider<Mention, object?>
    {
        public const string Library = "a type of a library outside of .NET";
        public const string Generic = "a generic type of the assembly";
        public const string Function = "a function pointer";
        public const string Several = "an array with several dimensions";

        private static Mention Plain(bool isValue, string? obstacle = null, params ImmutableArray<Mention> parts) => new(isValue, default, obstacle, parts);

        // A number is as small as a reference, and it needs no other type.
        public Mention GetPrimitiveType(PrimitiveTypeCode typeCode) => Plain(typeCode == PrimitiveTypeCode.TypedReference) with { IsBits = typeCode is not (PrimitiveTypeCode.String or PrimitiveTypeCode.Object or PrimitiveTypeCode.TypedReference), Foreign = new(typeCode == PrimitiveTypeCode.TypedReference ? 16 : 0), Form = typeCode.ToString() };
        public Mention GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new(rawTypeKind == (byte)SignatureTypeKind.ValueType, handle, null, []);
        public Mention GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var isValue = rawTypeKind == (byte)SignatureTypeKind.ValueType;
            var foreign = known(handle);
            return new(isValue, default, foreign.Bytes == 0 ? Library : null, []) { Foreign = foreign, Reference = (handle, (SignatureTypeKind)rawTypeKind), IsBits = isValue && foreign.IsBits, Form = $"@{MetadataTokens.GetRowNumber(handle)}" };
        }
        public Mention GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public Mention GetGenericInstantiation(Mention genericType, ImmutableArray<Mention> typeArguments)
            => new(genericType.IsValue, genericType.Own, genericType.Own.IsNil ? genericType.Obstacle : Generic, typeArguments) { Foreign = genericType.Foreign, Reference = genericType.Reference, Form = genericType.Form };
        public Mention GetSZArrayType(Mention elementType) => Plain(false, parts: [elementType]) with { Form = "[]" };

        /// <summary>The runtime of .NET 11 reads one wrongly in a constraint, and loads none with more than 32 dimensions.</summary>
        public Mention GetArrayType(Mention elementType, ArrayShape shape) => Plain(false, shape.Rank > 32 ? "an array with more than 32 dimensions" : Several, [elementType]) with { Form = $"[{shape.Rank}]" };

        public Mention GetByReferenceType(Mention elementType) => Plain(true, parts: [elementType]) with { IsAddress = true, Form = "&" };
        public Mention GetPointerType(Mention elementType) => Plain(true, parts: [elementType]) with { IsAddress = true, IsBits = true, Form = "*" };
        public Mention GetFunctionPointerType(MethodSignature<Mention> signature) => Plain(true, Function, signature.ParameterTypes.Add(signature.ReturnType)) with { IsAddress = true, IsBits = true, Form = "()" };
        // It stands only in the constraints of a generic method here, which are loaded without an argument for it.
        public Mention GetGenericMethodParameter(object? genericContext, int index) => Plain(false) with { Form = $"!!{index}" };
        public Mention GetGenericTypeParameter(object? genericContext, int index) => new(true, default, null, []) { Variable = index };

        /// <summary>The bytes that a type argument of a generic type of the assembly takes at most.</summary>
        public const int MostOfAVariable = 1024;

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

    /// <summary>Why the runtime may not load the type a method stands in; null if nothing speaks against it.</summary>
    internal static string? MayNotLoad(PEReader pe, MetadataReader md, TypeDefinitionHandle type, string? beside)
    {
        try
        {
            var referenced = new ReferencedAssemblies(pe, beside);
            var reader = new Reader(pe, md, new Dictionary<string, ProgramKind>(), null, referenced);
            reader.RequireDistinctNames();
            return (reader.MayNotLoad(type) ?? referenced.Unloaded(type)) is { } missing ? $"The type of the method needs {missing}." : null;
        }
        catch (Refused e)
        {
            return e.Message;
        }
    }

    private sealed partial class Reader
    {
        /// <summary>The same as <see cref="loads"/> for the types of methods.</summary>
        private readonly Dictionary<TypeDefinitionHandle, string?> loadsInMethods = [];

        /// <summary>The methods of the program with the token of their variables and those of the types and members they name.</summary>
        private readonly List<(MethodDefinitionHandle Method, int Locals, List<EntityHandle> Tokens)> naming = [];

        public string? MayNotLoad(TypeDefinitionHandle type)
            => loadsInMethods.TryGetValue(type, out var known) ? known : loadsInMethods[type] = Loads([new Mention(false, type, null, [])], inMethods: true);

        /// <summary>The namespace of the attributes the runtime reads.</summary>
        private const string Services = "System.Runtime.CompilerServices";

        private MentionProvider? mentions;

        private MentionProvider Mentions => mentions ??= new(Known);

        /// <summary>The types that one needs, its base classes, and the type arguments in each other.</summary>
        private const int MostTypes = 100;

        /// <summary>The instances of generic types of the assembly that one type needs. The runtime takes many more in fields, but with 1023 interfaces that name each other it loads for half a minute.</summary>
        private const int MostInstances = 500;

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
                if (mention.Obstacle is not null || mention.Depth > MostTypes || (mention.IsValue && mention.Own.IsNil) || NotThere(mention) is not null)
                {
                    return "a type that is not simple";
                }

                foreach (var part in mention.Parts)
                {
                    open.Enqueue(part);
                }

                if (!mention.Own.IsNil)
                {
                    reached.Add(mention.Own);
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
                    open.Enqueue(new Mention(false, type.GetDeclaringType(), null, []));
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
                open.Enqueue(new Mention(false, (TypeDefinitionHandle)type.BaseType, null, []));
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
        private string? Loads(TypeDefinitionHandle type) => loads.TryGetValue(type, out var known) ? known : loads[type] = Loads([new Mention(false, type, null, [])]) ?? referenced.Unloaded(type);

        /// <param name="inMethods">
        /// Whether the types are those of a method and not those around a constant. Then a type of a library counts as one that loads, because nothing but its place, access and kind is known here, and generic types of the
        /// assembly and arrays with several dimensions are looked into.
        /// </param>
        private string? Loads(IEnumerable<Mention> needed, bool inMethods = false)
        {
            var first = needed.ToList();
            var open = new Queue<Mention>(first);
            var seen = new HashSet<TypeDefinitionHandle>();
            var named = new Dictionary<TypeDefinitionHandle, List<Mention>>();
            while (open.TryDequeue(out var mention))
            {
                if ((mention.Obstacle is not null && !(inMethods && mention.Obstacle is MentionProvider.Library or MentionProvider.Generic or MentionProvider.Several or MentionProvider.Function)) || mention.Depth > MostTypes)
                {
                    return (mention.Obstacle ?? "a type with too many type arguments") + ", which may not load";
                }

                if (NotThere(mention) is { } missing)
                {
                    return missing;
                }

                if (mention.IsValue && mention.Own.IsNil && Bytes(mention, ImmutableArray<int>.Empty) > MostBytes)
                {
                    return "a type that may be too large to load";
                }

                if (!mention.Own.IsNil && mention.Parts.Any(p => p.IsValue && !p.HasVariable && Bytes(p, ImmutableArray<int>.Empty) > MentionProvider.MostOfAVariable))
                {
                    return "a generic type of the assembly with a type argument that is large or may not load";
                }

                for (var i = 0; i < mention.Parts.Length; i++)
                {
                    var part = mention.Parts[i];
                    // A struct with such an argument mostly holds it in a field, where a ref struct cannot stand.
                    if (part.IsValue && !mention.IsAddress && RefStruct(part) is { } found && !(part.Own.IsNil ? TakesRefStructs(mention, i) : mention.Foreign.TakesRefStructs))
                    {
                        return found;
                    }

                    open.Enqueue(part);
                }

                if (mention.Own.IsNil || !seen.Add(mention.Own))
                {
                    continue;
                }

                reached.Add(mention.Own);
                // An enum needs no other type but the one around it.
                if (seen.Count(t => !kinds.IsEnum(t)) > MostTypes || !IsLoadable(mention.Own, open, named, inMethods))
                {
                    return $"{kinds.NameOf(mention.Own)}, a type that may not load";
                }
            }

            var growing = named.Where(n => n.Value.Exists(m => m.Grows)).Select(n => n.Key).ToList();
            if (growing.Count > 1 || (growing.Count == 1 && !GrowsOnce(growing[0], named)))
            {
                return $"{kinds.NameOf(growing[0])}, a type that may not load";
            }

            return HasFewInstances(first, named) ? null : "too many instances of generic types of the assembly, which may not load";
        }

        /// <summary>Why the runtime does not find the type of another assembly.</summary>
        private string? NotThere(Mention mention) => mention.Reference is { Type: { IsNil: false } type, Kind: var kind } && referenced.Lacks(type, kind, mention.Parts.Length) is { } lacks ? kinds.Parent(type).Name + lacks : null;

        /// <summary>
        /// Whether the types need only so many instances of generic types as the runtime can load. If each type names the next one twice, as in
        /// <c>struct A&lt;X, Y, Z&gt; { static B&lt;Y, Z, int&gt; a; static B&lt;Y, Z, string&gt; b; }</c>, their number doubles with every type as long as there are type parameters left, although no type
        /// argument grows. The definitions themselves count as well, with their own type parameters as arguments: a type that names itself with these in another order has few instances if all
        /// arguments are <c>int</c>, but the runtime goes through every order.
        /// </summary>
        /// <param name="named">What the definition of each type names.</param>
        private static bool HasFewInstances(List<Mention> needed, Dictionary<TypeDefinitionHandle, List<Mention>> named)
        {
            // Without a type parameter in a type argument there are no more instances than the definitions name.
            if (!named.Values.Any(n => n.Exists(m => m.HasVariable)))
            {
                return true;
            }

            var open = new Stack<Mention>(needed.Concat(named.Keys.Select(k => new Mention(false, k, null, []))));
            var seen = new HashSet<string>();
            while (open.TryPop(out var at))
            {
                foreach (var part in at.Parts)
                {
                    open.Push(part);
                }

                if (at.Own.IsNil || !seen.Add(at.Key))
                {
                    continue;
                }

                if (seen.Count > MostInstances)
                {
                    return false;
                }

                foreach (var next in named[at.Own])
                {
                    open.Push(next.With(at.Parts));
                }
            }

            return true;
        }

        /// <summary>
        /// Whether a type whose definition puts type arguments together from its type parameters does so only once, as in <c>class Table&lt;K, V&gt; : Items&lt;KeyValuePair&lt;K, V&gt;&gt;</c>: in its base
        /// class, an interface or a constraint, and with no way from there back to it. An argument may become twice as large by that; <see cref="MostBytes"/> is less than half of what the runtime takes.
        /// </summary>
        /// <param name="named">What the definition of each type names.</param>
        private bool GrowsOnce(TypeDefinitionHandle type, Dictionary<TypeDefinitionHandle, List<Mention>> named)
        {
            var growing = named[type].Where(m => m.Grows).ToList();
            if (growing.Exists(m => m.IsValue || m.Own.IsNil || m.Parts.Any(p => p.Grows || Bytes(p, ImmutableArray<int>.Empty) > (2 * MentionProvider.MostOfAVariable) + 32)))
            {
                return false;
            }

            var open = new Stack<Mention>(growing);
            var seen = new HashSet<TypeDefinitionHandle>();
            while (open.TryPop(out var at))
            {
                if (at.Own == type)
                {
                    return false;
                }

                foreach (var next in !at.Own.IsNil && seen.Add(at.Own) ? at.Parts.Concat(named[at.Own]) : at.Parts)
                {
                    open.Push(next);
                }
            }

            return true;
        }

        /// <summary>
        /// Refuses a method that names a type the runtime may not load: the type it stands in, those of its parameters, result and variables, and those its instructions and handlers name.
        /// </summary>
        private void RequireLoaded(MethodDefinitionHandle handle, MethodDefinition method, ProgramCode code, int localsToken, string name)
        {
            var signature = method.DecodeSignature(Mentions, null);
            List<Mention> needed = [new Mention(false, method.GetDeclaringType(), null, []), signature.ReturnType, .. signature.ParameterTypes];
            if (localsToken != 0)
            {
                needed.AddRange(md.GetStandaloneSignature((StandaloneSignatureHandle)MetadataTokens.EntityHandle(localsToken)).DecodeLocalSignature(Mentions, null));
            }

            var tokens = code.Instructions.Where(i => i.Op is >= ProgramOp.Ldfld and <= ProgramOp.Ldftn or ProgramOp.Ldflda or ProgramOp.Isinst or ProgramOp.Castclass or ProgramOp.Initobj or ProgramOp.Newarr or ProgramOp.CaughtIs or ProgramOp.Constrained).Select(i => (int)i.Operand)
                .Concat(code.Regions.Where(r => r.Catches is not null).Select(r => r.Catches!.Value)).Where(t => t != ProgramFilters.AnyType).Select(MetadataTokens.EntityHandle).ToList();
            needed.AddRange(tokens.SelectMany(Named));

            // Each for itself: together they can be more than one type may need.
            foreach (var mention in needed)
            {
                var missing = !mention.Own.IsNil && mention.Parts.IsEmpty ? MayNotLoad(mention.Own) : Loads([mention], inMethods: true);
                if (missing is not null)
                {
                    // An unknown flag says more than that the type may not load.
                    if (UnknownRow(md, [], mention) is { } row)
                    {
                        RequireKnown(row.Flags, row.Name);
                    }

                    throw new Refused($"{name} needs {missing}; that is outside the profile.");
                }
            }

            naming.Add((handle, localsToken, tokens));

            // The compiler of the runtime takes about 64 KB of arguments. Each of them begins at a multiple of eight, also one of a single byte.
            // A delegate to a static method cannot be created with more than about 37 KB.
            if (code.Instructions.Where(i => i.Op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj).Select(i => Called(MetadataTokens.EntityHandle((int)i.Operand))).Prepend((signature, []))
                .Any(s => s.Signature.ParameterTypes.Sum(p => (Bytes(p, s.Arguments) + 7L) / 8 * 8) > MostBytes))
            {
                throw new Refused($"{name} has or passes arguments of more than {MostBytes.ToString(CultureInfo.InvariantCulture)} bytes together; that is outside the profile.");
            }
        }

        /// <summary>
        /// Refuses the program if the runtime cannot load a type that one of its methods names with the libraries next to the DLL. It comes after all other questions, so that the message for another reason does not change.
        /// </summary>
        private void RequireLibraries()
        {
            foreach (var (handle, locals, tokens) in naming)
            {
                if (referenced.Unloaded(handle, locals, tokens) is { } unloaded)
                {
                    throw new Refused($"{Name(MetadataTokens.GetToken(handle))} needs {unloaded}; that is outside the profile.");
                }
            }

            // Such a method is compiled with the code of the short ones it calls, and .NET itself can call further ones of the DLL there, such as the Equals of a struct. Without the mark, the first compilation takes in none.
            if (naming.Exists(n => n.Tokens.Any(t => t.Kind is HandleKind.MemberReference or HandleKind.MethodSpecification))
                && naming.Select(n => n.Method).FirstOrDefault(m => (md.GetMethodDefinition(m).ImplAttributes & MethodImplAttributes.AggressiveOptimization) != 0) is { IsNil: false } optimized && referenced.EarlyImport() is { } file)
            {
                throw new Refused($"{Name(MetadataTokens.GetToken(optimized))} is marked AggressiveOptimization, and {file} has a native method with SuppressGCTransition, for which .NET can look before the call; that is outside the profile.");
            }
        }

        /// <summary>The types that a token of an instruction names: a type itself, or the type and the signature of a member.</summary>
        private IEnumerable<Mention> Named(EntityHandle token)
        {
            switch (token.Kind)
            {
                case HandleKind.MethodDefinition:
                    // The method itself is looked at when it joins the program.
                    var method = md.GetMethodDefinition((MethodDefinitionHandle)token);
                    return Signed(method.DecodeSignature(Mentions, null)).Prepend(Mentioned(method.GetDeclaringType()));
                case HandleKind.FieldDefinition:
                    var field = md.GetFieldDefinition((FieldDefinitionHandle)token);
                    return [Mentioned(field.GetDeclaringType()), field.DecodeSignature(Mentions, null)];
                case HandleKind.MemberReference:
                    var member = md.GetMemberReference((MemberReferenceHandle)token);
                    IEnumerable<Mention> signed = member.GetKind() == MemberReferenceKind.Field ? [member.DecodeFieldSignature(Mentions, null)] : Signed(member.DecodeMethodSignature(Mentions, null));
                    return member.Parent.Kind == HandleKind.MethodDefinition ? signed : signed.Prepend(Mentioned(member.Parent));
                case HandleKind.MethodSpecification:
                    var specification = md.GetMethodSpecification((MethodSpecificationHandle)token);
                    return Named(specification.Method).Concat(specification.DecodeSignature(Mentions, null));
                default:
                    return [Mentioned(token)];
            }
        }

        /// <summary>The signature of a method that is called, and the type arguments of the type it belongs to.</summary>
        private (MethodSignature<Mention> Signature, ImmutableArray<Mention> Arguments) Called(EntityHandle method)
        {
            switch (method.Kind)
            {
                case HandleKind.MethodDefinition:
                    return (md.GetMethodDefinition((MethodDefinitionHandle)method).DecodeSignature(Mentions, null), []);
                case HandleKind.MethodSpecification:
                    return Called(md.GetMethodSpecification((MethodSpecificationHandle)method).Method);
                default:
                    var member = md.GetMemberReference((MemberReferenceHandle)method);
                    return (member.DecodeMethodSignature(Mentions, null), member.Parent.Kind == HandleKind.TypeSpecification ? Mentioned(member.Parent).Parts : []);
            }
        }

        private static IEnumerable<Mention> Signed(MethodSignature<Mention> signature) => signature.ParameterTypes.Append(signature.ReturnType);

        /// <summary>Looks at the type alone and puts what it needs into the queue.</summary>
        /// <param name="named">Takes the same for each type.</param>
        private bool IsLoadable(TypeDefinitionHandle handle, Queue<Mention> open, Dictionary<TypeDefinitionHandle, List<Mention>> named, bool inMethods)
        {
            var type = md.GetTypeDefinition(handle);
            var defined = new List<Mention>();
            // Nothing is known about a type with an unknown flag. .NET loads a class with a sequential layout only if that of its base class is, too.
            var isSequential = (type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.SequentialLayout && !kinds.IsValueType(handle);
            if (CilExtractor.UnknownOfLoaded(md, type) != 0 || (isSequential && !IsObject(type.BaseType)
                && !(type.BaseType.Kind == HandleKind.TypeDefinition && (md.GetTypeDefinition((TypeDefinitionHandle)type.BaseType).Attributes & TypeAttributes.LayoutMask) == TypeAttributes.SequentialLayout)))
            {
                return false;
            }

            if ((type.GetGenericParameters().Count > 0 && !inMethods) || Bytes(handle, []) > MostBytes || (kinds.IsValueType(handle) && HoldsItself(handle)) || type.GetMethods().Any(m => !IsOrdinary(md.GetMethodDefinition(m), handle))
                || ((type.Attributes & TypeAttributes.Abstract) == 0 && type.GetMethods().Any(m => (md.GetMethodDefinition(m).Attributes & MethodAttributes.Abstract) != 0)))
            {
                return false;
            }

            var ancestors = new HashSet<TypeDefinitionHandle> { handle };
            var members = type.GetMethods().Count + type.GetFields().Count + type.GetInterfaceImplementations().Count;
            for (var at = type; !at.BaseType.IsNil && Mentioned(at.BaseType).Own is { IsNil: false } parent;)
            {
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
                defined.Add(new Mention(false, type.GetDeclaringType(), null, []));
            }

            if (members > MostMembers)
            {
                return false;
            }

            foreach (var needed in type.GetInterfaceImplementations().Select(i => md.GetInterfaceImplementation(i).Interface).Append(type.BaseType).Where(t => !t.IsNil))
            {
                var parent = Mentioned(needed);
                if (!parent.Reference.Type.IsNil && referenced.LacksAsParent(parent.Reference.Type, needed != type.BaseType) is not null)
                {
                    return false;
                }

                defined.Add(parent);
            }

            // C# looks only at the members of an object there, the runtime also at a static method.
            if ((type.Attributes & TypeAttributes.Interface) != 0 && type.GetGenericParameters().Any(p => (md.GetGenericParameter(p).Attributes & GenericParameterAttributes.VarianceMask) != 0)
                && type.GetMethods().Select(md.GetMethodDefinition).Where(m => (m.Attributes & MethodAttributes.Static) != 0).SelectMany(m => m.GetGenericParameters()).SelectMany(p => md.GetGenericParameter(p).GetConstraints())
                    .Any(c => Mentioned(md.GetGenericParameterConstraint(c).Type).HasVariable))
            {
                return false;
            }

            // The runtime also loads what a generic method asks of its type arguments.
            var asked = type.GetMethods().SelectMany(m => md.GetMethodDefinition(m).GetGenericParameters()).Concat(type.GetGenericParameters()).SelectMany(p => md.GetGenericParameter(p).GetConstraints())
                .Select(c => Mentioned(md.GetGenericParameterConstraint(c).Type)).ToList();
            // The runtime of .NET 11 reads an array with several dimensions wrongly there.
            if (asked.Exists(c => c.HasSeveralDimensions))
            {
                return false;
            }

            // The runtime looks for the methods of interfaces and base classes that the type implements explicitly.
            if (type.GetMethodImplementations().Select(i => md.GetMethodImplementation(i).MethodDeclaration).Any(d => d.Kind == HandleKind.MemberReference && referenced.Lacks((MemberReferenceHandle)d, null) is not null))
            {
                return false;
            }

            defined.AddRange(asked);
            defined.AddRange(Compared(md, type, Mentions));

            // The class of an object in a field is loaded when somebody makes one, the type of a value together with the type that holds it.
            foreach (var field in type.GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Literal) == 0))
            {
                var held = field.DecodeSignature(Mentions, null);
                if (held.IsValue)
                {
                    // A ref struct can stand only in an object of another one.
                    if (RefStruct(held) is not null && ((field.Attributes & FieldAttributes.Static) != 0 || !IsByRefLike(handle)))
                    {
                        return false;
                    }

                    defined.Add(held);
                }
            }

            defined.ForEach(open.Enqueue);
            named[handle] = defined;
            return true;
        }

        /// <summary>
        /// The results that the runtime compares when it loads the type, and loads for that: those of a method that overrides one with a more general result, which has a mark for it, and those of the methods with this name
        /// in the class and its base classes. <see cref="UnknownRow(MetadataReader, MethodDefinition)"/> goes the same way, so that no type loaded with the class is left out there.
        /// </summary>
        public static IEnumerable<Mention> Compared(MetadataReader md, TypeDefinition type, MentionProvider mentions)
        {
            var names = type.GetMethods().Select(md.GetMethodDefinition).Where(m => CilExtractor.HasAttribute(md, m.GetCustomAttributes(), Services, "PreserveBaseOverridesAttribute"))
                .Select(m => md.GetString(m.Name)).ToHashSet();
            var seen = new HashSet<TypeDefinitionHandle>();
            for (var at = type; names.Count > 0;)
            {
                foreach (var compared in at.GetMethods().Select(md.GetMethodDefinition).Where(m => names.Contains(md.GetString(m.Name))))
                {
                    yield return compared.DecodeSignature(mentions, null).ReturnType;
                }

                var parent = at.BaseType.Kind switch
                {
                    HandleKind.TypeDefinition => (TypeDefinitionHandle)at.BaseType,
                    HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)at.BaseType).DecodeSignature(mentions, null).Own,
                    _ => default,
                };
                if (parent.IsNil || !seen.Add(parent))
                {
                    yield break;
                }

                at = md.GetTypeDefinition(parent);
            }
        }

        /// <summary>Whether the type has the mark of a ref struct, which the runtime also reads on an enum.</summary>
        private bool IsByRefLike(TypeDefinitionHandle type) => CilExtractor.HasAttribute(md, md.GetTypeDefinition(type).GetCustomAttributes(), Services, "IsByRefLikeAttribute");

        /// <summary>The name of a ref struct, with what is wrong with it where none can stand; null for any other type.</summary>
        private string? RefStruct(Mention type)
            => !type.Own.IsNil ? (IsByRefLike(type.Own) ? $"{kinds.NameOf(type.Own)}, a type that may not load" : null)
                : !type.Reference.Type.IsNil && referenced.RefStruct(type.Reference.Type) is { } found ? kinds.Parent(type.Reference.Type).Name + found : null;

        /// <summary>Whether the type says that it takes a ref struct as this type argument (<c>allows ref struct</c>). No array does.</summary>
        private bool TakesRefStructs(Mention type, int argument)
            => !type.Own.IsNil ? md.GetTypeDefinition(type.Own).GetGenericParameters().Skip(argument).Take(1).Any(p => (md.GetGenericParameter(p).Attributes & GenericParameterAttributes.AllowByRefLike) != 0)
                : !type.Reference.Type.IsNil && referenced.TakesRefStructs(type.Reference.Type, argument);

        private Mention Mentioned(EntityHandle type) => type.Kind switch
        {
            HandleKind.TypeDefinition => new Mention(false, (TypeDefinitionHandle)type, null, []),
            HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(Mentions, null),
            HandleKind.TypeReference => new Mention(false, default, Known((TypeReferenceHandle)type).Bytes == 0 ? MentionProvider.Library : null, []) { Foreign = Known((TypeReferenceHandle)type), Reference = ((TypeReferenceHandle)type, SignatureTypeKind.Unknown), Form = $"@{MetadataTokens.GetRowNumber(type)}" },
            // The parent of a member can also be a module (ECMA-335 II.22.25).
            _ => throw new Refused("The code names a member of another module of the assembly, which has no type; that is outside the profile."),
        };

        /// <summary>
        /// Whether a type of another assembly is one of .NET, which its own tests have loaded, or an enum that was read from its DLL. What a library declares is not looked at here.
        /// </summary>
        private Foreign Known(TypeReferenceHandle type)
        {
            var name = kinds.Parent(type).Name;
            return foreign.ContainsKey(name) ? new(8, IsBits: true) : !kinds.IsOfFramework(type) ? default : name switch
            {
                "System.DateTime" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.Guid" or "System.Decimal" or "System.Half" or "System.Int128" or "System.UInt128"
                    => new(16, IsBits: true),
                "System.Nullable`1" or "System.Collections.Generic.KeyValuePair`2" => new(16),
                "System.Collections.Immutable.ImmutableArray`1" or "System.ArraySegment`1" or "System.Memory`1" or "System.ReadOnlyMemory`1" => new(16, IsDistant: true),
                // The only public structs of .NET 11 without type arguments that take more than 128 bytes; the largest is FileSystemEntry with 768.
                "System.IO.Enumeration.FileSystemEntry" or "System.Text.Json.Utf8JsonReader" or "System.Diagnostics.TagList" or "System.Diagnostics.TagList/Enumerator" => new(1024),
                _ when name.StartsWith("System.ValueTuple`", StringComparison.Ordinal) => new(16),
                _ when name.StartsWith("System.Func`", StringComparison.Ordinal) || name.StartsWith("System.Action`", StringComparison.Ordinal) => new(8, TakesRefStructs: true),
                _ when !name.Contains('`', StringComparison.Ordinal) => new(128),
                // The largest generic struct takes 128 bytes beside its arguments (the enumerator of ImmutableHashSet); an InlineArray16 holds its argument 16 times.
                _ => new(256, name.Contains("InlineArray", StringComparison.Ordinal) ? 16 : 2),
            };
        }

        /// <summary>Whether the runtime accepts the flags of the method (ECMA-335 II.23.1.11); with others it does not load the type. Those of a delegate are its own.</summary>
        private bool IsOrdinary(MethodDefinition method, TypeDefinitionHandle type)
        {
            // A delegate has methods without a body.
            var allowed = kinds.IsValueType(type) ? Harmless : Harmless | MethodImplAttributes.Synchronized;
            return kinds.IsDelegate(type) || ((method.ImplAttributes & ~allowed) == 0 && ((method.Attributes & MethodAttributes.PinvokeImpl) == 0 || method.GetGenericParameters().Count == 0));
        }

        /// <summary>The types whose size is being estimated.</summary>
        private readonly HashSet<TypeDefinitionHandle> measured = [];

        /// <summary>The sizes found, for each type and the sizes of its type arguments.</summary>
        private readonly Dictionary<(TypeDefinitionHandle Type, string Arguments), int> sizes = [];

        /// <summary>At least as many bytes as a value of the type, or a reference to an object of it, takes.</summary>
        /// <param name="arguments">The type arguments of the type it stands in.</param>
        private int Bytes(Mention type, ImmutableArray<Mention> arguments) => Bytes(type, [.. arguments.Select(a => Bytes(a, ImmutableArray<int>.Empty))]);

        /// <param name="arguments">The bytes of the type arguments of the type it stands in. They are measured first, because one can be an instance of that type itself, as in <c>A&lt;A&lt;int&gt;&gt;</c>.</param>
        private int Bytes(Mention type, ImmutableArray<int> arguments)
        {
            if (type.Variable is { } at)
            {
                return at < arguments.Length ? arguments[at] : MentionProvider.MostOfAVariable;
            }

            if (!type.IsValue)
            {
                return 8;
            }

            if (!type.Own.IsNil)
            {
                return Bytes(type.Own, [.. type.Parts.Select(p => Bytes(p, arguments))]);
            }

            if (type.IsAddress || type.Foreign.IsDistant)
            {
                return 24;
            }

            var count = (long)type.Foreign.Bytes;
            foreach (var part in type.Parts)
            {
                // Eight more, because every field starts at its own boundary.
                count += type.Foreign.Times * (8L + Bytes(part, arguments));
                if (count > MostBytes)
                {
                    break;
                }
            }

            return (int)Math.Min(count, MostBytes + 1);
        }

        /// <summary>At least as many bytes as the fields of the type take; more than <see cref="MostBytes"/> if they do not have a place each.</summary>
        private int Bytes(TypeDefinitionHandle handle, ImmutableArray<int> arguments)
        {
            var key = (handle, string.Join(' ', arguments));
            return sizes.TryGetValue(key, out var known) ? known : sizes[key] = Measure(handle, arguments);
        }

        private int Measure(TypeDefinitionHandle handle, ImmutableArray<int> arguments)
        {
            var type = md.GetTypeDefinition(handle);
            var size = type.GetLayout().Size;
            var fields = type.GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0).ToList();
            var times = Repeated(type, fields.Count, size);
            if (size > MostBytes || times is null || measured.Count > MostTypes || !(MetadataFlags.HasPlainLayout((int)type.Attributes) || HoldsOnlyBits(type, fields)))
            {
                return MostBytes + 1;
            }

            // A struct can come back to itself only as a type argument that is behind a reference, and then nobody asks for this size.
            if (!measured.Add(handle))
            {
                return MostBytes + 1;
            }

            var count = Math.Max(size, 1L);
            foreach (var field in fields)
            {
                var held = field.DecodeSignature(Mentions, null);
                // Loads refuses a type with such a field. Through several types it would be measured with ever new sizes.
                if (held.IsValue && held.Grows)
                {
                    count = MostBytes + 1;
                    break;
                }

                // Before a struct there can be up to 64 bytes without use, and as many behind it.
                count += Math.Max(field.GetOffset(), 0) + (held.IsValue && !held.IsAddress ? 64L : 8L) + Bytes(held, arguments);
                if (count > MostBytes)
                {
                    break;
                }
            }

            measured.Remove(handle);
            return (int)Math.Min(count * times.Value, MostBytes + 1);
        }

        /// <summary>
        /// With an explicit layout fields can share their bytes. That does no harm if there are none, or if no reference is in them. The runtime loads no generic type with it, and none nested in a generic one.
        /// The extended layout is another one.
        /// </summary>
        private bool HoldsOnlyBits(TypeDefinition type, List<FieldDefinition> fields)
            => (type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout && type.GetGenericParameters().Count == 0 && fields.TrueForAll(f => HasOnlyBits(f.DecodeSignature(Mentions, null), 0));

        /// <summary>What <see cref="HasOnlyBits"/> found for a struct of the assembly. Without it structs in structs would be looked at again and again.</summary>
        private readonly Dictionary<TypeDefinitionHandle, bool> onlyBits = [];

        private bool HasOnlyBits(Mention held, int depth)
        {
            if (held.IsBits || !held.IsValue || held.Own.IsNil || !held.Parts.IsEmpty || depth >= 10)
            {
                return held.IsBits;
            }

            return onlyBits.TryGetValue(held.Own, out var known) ? known : onlyBits[held.Own] = kinds.IsEnum(held.Own)
                || md.GetTypeDefinition(held.Own).GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0).All(f => HasOnlyBits(f.DecodeSignature(Mentions, null), depth + 1));
        }

        /// <summary>How often the one field of an inline array stands in it; 1 for any other type, null for an inline array that .NET does not load or that has an attribute of its own.</summary>
        private int? Repeated(TypeDefinition type, int fields, int size)
        {
            var attribute = type.GetCustomAttributes().Where(a => CilExtractor.IsNamed(md, a, Services, "InlineArrayAttribute")).Select(md.GetCustomAttribute).ToList();
            if (attribute.Count == 0)
            {
                return 1;
            }

            var value = md.GetBlobReader(attribute[0].Value);
            return attribute.Count == 1 && fields == 1 && size == 0 && MetadataFlags.HasPlainLayout((int)type.Attributes) && attribute[0].Constructor.Kind == HandleKind.MemberReference
                && md.GetMemberReference((MemberReferenceHandle)attribute[0].Constructor).Parent is { Kind: HandleKind.TypeReference } declared && kinds.IsOfFramework((TypeReferenceHandle)declared)
                && value.Length >= 6 && value.ReadUInt16() == 1 && value.ReadInt32() is > 0 and <= MostBytes and var length ? length : null;
        }

        /// <summary>
        /// Whether a struct stands in its own fields as a type argument, as in <c>struct S { A&lt;S?&gt; a; }</c> or by way of another struct. C# allows it, the runtime loads none of them,
        /// except where a struct without type parameters is itself the argument (<c>A&lt;S&gt;</c>).
        /// </summary>
        private bool HoldsItself(TypeDefinitionHandle type)
        {
            var open = new Stack<TypeDefinitionHandle>([type]);
            var seen = new HashSet<TypeDefinitionHandle>();
            while (open.TryPop(out var at))
            {
                foreach (var held in StructsIn(at))
                {
                    if (held == type)
                    {
                        return true;
                    }

                    if (seen.Add(held))
                    {
                        open.Push(held);
                    }
                }
            }

            return false;
        }

        /// <summary>The structs of the assembly that the values in the fields of a struct name, but not the struct itself where that does no harm.</summary>
        private IEnumerable<TypeDefinitionHandle> StructsIn(TypeDefinitionHandle type)
        {
            static IEnumerable<TypeDefinitionHandle> Structs(Mention held)
                => held.IsValue && !held.IsAddress ? held.Parts.SelectMany(Structs).Concat(held.Own.IsNil ? [] : [held.Own]) : [];
            var isGeneric = md.GetTypeDefinition(type).GetGenericParameters().Count > 0;
            return ValuesIn(type).Where(f => !f.IsAddress)
                .SelectMany(f => f.Parts.Where(p => isGeneric || p.Own != type || !IsDistant(f)).SelectMany(Structs).Concat(f.Own.IsNil ? [] : [f.Own]));
        }

        /// <summary>Whether a value holds its type arguments only behind a reference or an address.</summary>
        private bool IsDistant(Mention held) => held.Own.IsNil ? held.Foreign.IsDistant : ValuesIn(held.Own).All(f => f.IsAddress || !f.HasVariable);

        /// <summary>The values in the fields of the objects of a type.</summary>
        private IEnumerable<Mention> ValuesIn(TypeDefinitionHandle type)
            => md.GetTypeDefinition(type).GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0).Select(f => f.DecodeSignature(Mentions, null)).Where(f => f.IsValue);

        /// <summary>
        /// Whether something else than an instruction that names the field by its own token can write it: a method that .NET connects with a private member by its name
        /// (<c>UnsafeAccessor</c>), or a reference to a member that can be the field.
        /// </summary>
        private bool IsReachedOtherwise(FieldDefinition field)
        {
            var owner = kinds.NameOf(field.GetDeclaringType());
            // The assembly a reference names does not rule it out: it can be this one, or another one that forwards the type to this one. The runtime looks for a field only in the type itself.
            bool CanBeOwner(EntityHandle type) => type.Kind switch
            {
                HandleKind.TypeReference => kinds.Parent(type).Name == owner,
                // The type of the field is not generic.
                HandleKind.TypeSpecification => md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)type).Signature).ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance,
                _ => true,
            };
            return md.MemberReferences.Select(md.GetMemberReference).Any(m => m.GetKind() == MemberReferenceKind.Field && md.GetString(m.Name) == md.GetString(field.Name) && CanBeOwner(m.Parent))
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
