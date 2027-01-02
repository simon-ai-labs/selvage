namespace Selvage.Backend.Lean;

/// <summary>
/// Types as the model sees them, and what a reference to one names. Whoever reads the metadata asks here what a type is. The context holds the type arguments of a generic delegate.
/// </summary>
public sealed class ProgramKinds : ISignatureTypeProvider<ProgramKind, ImmutableArray<ProgramKind>>
{
    private readonly MetadataReader md;
    private readonly IReadOnlyDictionary<string, ProgramKind> foreign;
    private readonly bool texts;
    private readonly ProgramTypes types;
    private readonly bool floatingPoint;

    /// <summary>For a question about the metadata alone, without a program.</summary>
    public ProgramKinds(MetadataReader md)
        : this(md, new Dictionary<string, ProgramKind>(), false)
    {
    }

    /// <summary>The types of one program.</summary>
    /// <param name="md">The assembly.</param>
    /// <param name="foreign">Enums of other assemblies and the integer behind them.</param>
    /// <param name="texts">Whether strings are described. Otherwise they are objects nothing is known about.</param>
    /// <param name="floatingPoint">Whether Single and Double have a kind of their own.</param>
    public ProgramKinds(MetadataReader md, IReadOnlyDictionary<string, ProgramKind> foreign, bool texts, bool floatingPoint = false)
        : this(md, foreign, texts, floatingPoint, new ProgramTypes())
    {
    }

    private ProgramKinds(MetadataReader md, IReadOnlyDictionary<string, ProgramKind> foreign, bool texts, bool floatingPoint, ProgramTypes types)
    {
        ArgumentNullException.ThrowIfNull(md);
        ArgumentNullException.ThrowIfNull(foreign);
        (this.md, this.foreign, this.texts, this.floatingPoint, this.types) = (md, foreign, texts, floatingPoint, types);
    }

    /// <summary>
    /// The same types with the same numbers, but a string is one, also where the program does not describe strings. What it comes across it notes for itself: <see cref="Defined"/>,
    /// <see cref="NamesOther"/> and <see cref="ForeignEnums"/> begin empty.
    /// </summary>
    public ProgramKinds WithStrings() => new(md, foreign, texts: true, floatingPoint: false, types);

    private const int OpenAction = -1;
    private const int OpenFunc = -2;
    private readonly SortedSet<string> used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> functions = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> ForeignEnums => used;

    /// <summary>The numbers for <see cref="ProgramKind.Type"/>.</summary>
    public ProgramTypes Types => types;

    /// <summary>The types of the assembly that were read.</summary>
    public HashSet<TypeDefinitionHandle> Defined { get; } = [];

    /// <summary>Whether a type of another assembly was read, apart from <c>List</c> and <c>Nullable</c>.</summary>
    public bool NamesOther { get; private set; }

    /// <summary>The result of a method without one; no slot has this kind.</summary>
    public static ProgramKind Void => new(ProgramShape.Other, -1);

    /// <summary>The two interfaces behind which the model takes a list for granted (ADR-61).</summary>
    [Verify]
    public static bool IsReadOnlyList(string type)
    {
        Spec.Ensures((bool r) => r == (type == "System.Collections.Generic.IReadOnlyList`1" || type == "System.Collections.Generic.IReadOnlyCollection`1"));

        return type is ProgramTypes.ReadOnlyIndexed or ProgramTypes.ReadOnlyCollection;
    }

    private bool? hasReadOnlyLists;

    /// <summary>
    /// Whether a type of the assembly names one of them as its interface. Then such a slot can hold an object of the assembly, which can count as it likes. The classes C# makes for
    /// <c>[a, b]</c> do not count: their names cannot stand in C#, and they answer like a list except for an index outside.
    /// </summary>
    public bool HasReadOnlyLists => hasReadOnlyLists ??= Implements(ProgramTypes.ReadOnlyIndexed) || Implements(ProgramTypes.ReadOnlyCollection);

    private bool? givesOwnEntries;

    /// <summary>
    /// Whether <c>foreach</c> over a list behind an interface can run code of the assembly (ADR-80): a type that is such a list, or one that names <c>IEnumerable</c> anew and derives from another class, which can
    /// be a list of .NET. The classes C# makes for <c>yield</c> derive from <c>object</c> and are no lists.
    /// </summary>
    public bool GivesOwnEntries => givesOwnEntries ??= HasReadOnlyLists || Implements(ProgramTypes.Sequence, t => BaseName(t) != "System.Object");

    /// <summary>Whether a type of the assembly, apart from those classes, names this generic interface.</summary>
    public bool Implements(string type, Func<TypeDefinitionHandle, bool>? of = null) => md.TypeDefinitions.Where(t => of?.Invoke(t) != false).Select(md.GetTypeDefinition)
        .Where(t => !md.GetString(t.Name).StartsWith("<>z__ReadOnly", StringComparison.Ordinal))
        .SelectMany(t => t.GetInterfaceImplementations()).Select(i => md.GetInterfaceImplementation(i).Interface)
        .Any(i => i.Kind == HandleKind.TypeSpecification && Generic(i) is { } generic && NameOf(generic) == type);

    /// <summary>
    /// What a parameter of the verified method is: behind <c>IEnumerable</c> the model takes a list for granted, if it describes the entries (ADR-77). In every other place it is an object
    /// nothing is known about, because a query can stand there.
    /// </summary>
    public ProgramKind Passed(ProgramKind parameter) => types.ArgumentOf(parameter.Type, ProgramTypes.Sequence) is not 0 and var entry && sequences.TryGetValue(entry, out var kind) && ListOf(kind) is { Shape: ProgramShape.List } list
        ? list with { Type = parameter.Type } : parameter;

    /// <summary>The kinds of the entries behind <c>IEnumerable</c>, by the number of their type.</summary>
    private readonly Dictionary<int, ProgramKind> sequences = [];

    /// <summary><c>List</c> before its type argument; no slot has this kind.</summary>
    private static ProgramKind OpenList => new(ProgramShape.List, -1);

    /// <summary><c>Nullable</c> before its type argument; no slot has this kind.</summary>
    private static ProgramKind OpenNullable => new(ProgramShape.Other, -2);

    /// <summary>The builder of an interpolated text (<see cref="ProgramBuilder"/>). A local variable gets <see cref="ProgramBuilder.Kind"/> for it; in every other place it is a type the model does not describe.</summary>
    public static ProgramKind Handler => new(ProgramShape.Other, -3);

    /// <summary><c>ImmutableArray</c> before its type argument; no slot has this kind.</summary>
    private static ProgramKind OpenImmutable => new(ProgramShape.Other, -4);

    /// <summary>Whether it is an <c>ImmutableArray</c>. Its kind is that of the array in it, and its type is its own (ADR-77).</summary>
    public bool IsImmutable(ProgramKind kind) => types.ArgumentOf(kind.Type, ProgramTypes.Immutable) != 0;

    /// <summary>The kind of a <c>Nullable</c> whose value the model describes; null for another one.</summary>
    public static ProgramKind? Optional(ProgramKind value) => ProgramOptional.HasValue(value.Shape) ? ProgramKind.Of(ProgramOptional.Class(value.Shape)) : null;

    /// <summary>The delegate type a member belongs to, with <see cref="ProgramKind.Delegate"/> and <see cref="ProgramKind.Type"/>.</summary>
    public ProgramKind DelegateTypeOf(EntityHandle type) => TypeOf(type) is { Delegate: > 0 } known ? known : ProgramKind.Object;

    /// <summary>A class or an interface, as a signature names it.</summary>
    /// <param name="context">What stands for the type parameters in it.</param>
    public ProgramKind TypeOf(EntityHandle type, ImmutableArray<ProgramKind>? context = null) => type.Kind switch
    {
        HandleKind.TypeDefinition => GetTypeFromDefinition(md, (TypeDefinitionHandle)type, 0),
        HandleKind.TypeReference => GetTypeFromReference(md, (TypeReferenceHandle)type, (byte)SignatureTypeKind.Class),
        HandleKind.TypeSpecification => GetTypeFromSpecification(md, context ?? [], (TypeSpecificationHandle)type, 0),
        _ => ProgramKind.Object,
    };

    /// <summary>
    /// The number of the <c>Func</c> with these types, or of the <c>Action</c> if there is no result. Two types that differ in classes only have the same number: C# passes a
    /// <c>Func&lt;object, int&gt;</c> as a <c>Func&lt;string, int&gt;</c>, and the runtime handles both alike.
    /// </summary>
    public int Function(ImmutableArray<ProgramKind> parameters, ProgramKind? returns)
    {
        var key = string.Join(' ', parameters.Append(returns ?? Void).Select(k => k.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List && !IsNullableOrStruct(k) && !IsImmutable(k)
            ? k.Delegate.ToString(CultureInfo.InvariantCulture) : $"{k.Shape}:{(IsImmutable(k) ? k.Type : k.Class).ToString(CultureInfo.InvariantCulture)}"));
        functions.TryAdd(key, functions.Count + 1);
        return functions[key];
    }

    public ProgramKind GetPrimitiveType(PrimitiveTypeCode typeCode)
        => Primitive(typeCode, texts) with { Type = types.Of("System." + typeCode, typeCode is PrimitiveTypeCode.String or PrimitiveTypeCode.Object) };

    private ProgramKind Primitive(PrimitiveTypeCode typeCode, bool texts) => typeCode switch
    {
        PrimitiveTypeCode.Void => Void,
        PrimitiveTypeCode.Boolean => ProgramKind.Bool,
        PrimitiveTypeCode.Int32 => ProgramKind.Int32,
        PrimitiveTypeCode.Int64 => ProgramKind.Int64,
        PrimitiveTypeCode.Single when floatingPoint => new ProgramKind(ProgramShape.Single),
        PrimitiveTypeCode.Double when floatingPoint => new ProgramKind(ProgramShape.Double),
        // ECMA-335 I.12.1.2: a character is an unsigned number of 16 bits.
        PrimitiveTypeCode.Char => new ProgramKind(ProgramShape.UInt16),
        PrimitiveTypeCode.String when texts => ProgramKind.Of(ProgramStrings.Class),
        PrimitiveTypeCode.String or PrimitiveTypeCode.Object => ProgramKind.Object,
        _ => ProgramKind.Integer(typeCode.ToString()) ?? ProgramKind.Other,
    };

    public ProgramKind GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        => Defines(reader, handle) with { Type = types.Of(MetadataTokens.GetToken(handle), !IsValueType(handle)) };

    private ProgramKind Defines(MetadataReader reader, TypeDefinitionHandle handle)
    {
        Defined.Add(handle);
        var type = reader.GetTypeDefinition(handle);
        if (!IsValueType(handle))
        {
            return (type.Attributes & TypeAttributes.Interface) != 0 || type.GetGenericParameters().Count > 0 ? ProgramKind.Object
                : IsDelegate(handle) ? ProgramKind.Object with { Delegate = MetadataTokens.GetToken(handle) }
                : ProgramKind.Of(MetadataTokens.GetToken(handle));
        }

        // An enum is the integer behind it: the type of its one instance field (ECMA-335 II.14.3).
        // The field is marked for the runtime (II.23.1.5); with any other flag the model does not know, nothing is known about the value.
        return BaseName(handle) == "System.Enum"
            ? MetadataFlags.UnknownOfType((int)type.Attributes) == 0 && type.GetFields().Select(reader.GetFieldDefinition).Where(f => MetadataFlags.IsInstanceField((int)f.Attributes)).ToList() is [var value]
                && MetadataFlags.UnknownOfField((int)(value.Attributes & ~FieldAttributes.RTSpecialName)) == 0 ? value.DecodeSignature(this, []) : ProgramKind.Other
            : IsStruct(MetadataTokens.GetToken(handle)) ? ProgramKind.Of(MetadataTokens.GetToken(handle)) : ProgramKind.Other;
    }

    /// <summary>
    /// Whether the token names a struct of the assembly the model describes (ADR-23): no enum, without type parameters, with a place of its own for every
    /// field, and without a static constructor that a use of it would run.
    /// </summary>
    public bool IsStruct(int token)
    {
        if (Tuples.ContainsKey(token))
        {
            return true;
        }

        // Class 0 and the classes of Nullable are no rows of metadata.
        if (token >> 24 != (int)HandleKind.TypeDefinition || (token & 0xFFFFFF) == 0)
        {
            return false;
        }

        var handle = (TypeDefinitionHandle)MetadataTokens.EntityHandle(token);
        var type = md.GetTypeDefinition(handle);
        return BaseName(handle) == "System.ValueType" && type.GetGenericParameters().Count == 0 && MetadataFlags.HasPlainLayout((int)type.Attributes)
            && !type.GetMethods().Any(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, ".cctor"));
    }

    private bool IsStruct(ProgramKind kind) => kind.Shape == ProgramShape.Reference && IsStruct(kind.Class);

    /// <summary>Whether it is one of the values that are references in the model. No array it describes has one as an entry, and a list and an <c>ImmutableArray</c> only a struct (ADR-77).</summary>
    public bool IsNullableOrStruct(ProgramKind kind) => ProgramOptional.IsClass(kind.Class) || IsStruct(kind.Class);

    public ProgramKind GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var name = Exact(handle);
        var kind = References(handle, rawTypeKind) with { Type = types.Of(name, rawTypeKind == (byte)SignatureTypeKind.Class) };
        if (ProgramQuestions.Types.Contains(name))
        {
            asked[kind.Type] = name;
        }

        return kind;
    }

    /// <summary>The name of a type of .NET, and that of another one with the assembly: two of them can have types of the same name.</summary>
    private string Exact(TypeReferenceHandle handle) => md.GetTypeReference(handle).ResolutionScope is var scope && scope.Kind == HandleKind.TypeReference
        ? Exact((TypeReferenceHandle)scope) + "/" + md.GetString(md.GetTypeReference(handle).Name)
        : IsCollections(handle) || IsImmutables(handle) ? NameOf(handle) : MetadataTokens.GetToken(scope).ToString("X8", CultureInfo.InvariantCulture) + " " + NameOf(handle);

    private ProgramKind References(TypeReferenceHandle handle, byte rawTypeKind)
    {
        if (rawTypeKind == (byte)SignatureTypeKind.Class)
        {
            var type = NameOf(handle);
            var isList = (type == ProgramTypes.List || IsReadOnlyList(type)) && IsCollections(handle);
            NamesOther |= !isList;
            return isList && !(IsReadOnlyList(type) && HasReadOnlyLists) ? OpenList : !IsCore(handle) ? ProgramKind.Object : ProgramKind.Object with
            {
                Delegate = type == "System.Action" ? Function([], null) : type.StartsWith("System.Action`", StringComparison.Ordinal) ? OpenAction : type.StartsWith("System.Func`", StringComparison.Ordinal) ? OpenFunc : 0,
            };
        }

        var name = NameOf(handle);
        if (name == "System.Nullable`1" && IsCollections(handle))
        {
            return OpenNullable;
        }

        NamesOther = true;
        if (name == ProgramTypes.Immutable && IsImmutables(handle))
        {
            return OpenImmutable;
        }

        if (IsBigInteger(handle))
        {
            return new ProgramKind(ProgramShape.BigInteger);
        }

        if (IsDecimal(handle))
        {
            return new ProgramKind(ProgramShape.Decimal);
        }

        if (IsBuilder(handle))
        {
            return Handler;
        }

        if (IsCore(handle) && ProgramTuple.Open(name) is { } open)
        {
            return open;
        }

        if (!foreign.TryGetValue(name, out var kind))
        {
            return ProgramKind.Other;
        }

        used.Add(name);
        return kind;
    }

    public ProgramKind GetTypeFromSpecification(MetadataReader reader, ImmutableArray<ProgramKind> genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    /// <summary>
    /// An array the model describes. Its entries have one type, from whatever place it is seen: an array of a class that can have
    /// derived ones may be an array of such a class (ECMA-335 I.8.7.1), so only a sealed class counts. Any other array is an object nothing is known about.
    /// </summary>
    /// <remarks>
    /// An array of a signed type of 8 or 16 bits is such an object as well: <c>sbyte[]</c> may be a <c>byte[]</c>, whose entries are other numbers. For 32 and 64 bits the
    /// model has the bits of an entry only (<see cref="ProgramKind.ToEntry"/>).
    /// </remarks>
    public ProgramKind GetSZArrayType(ProgramKind elementType)
        => (InArray(elementType) && (elementType.Class is 0 or ProgramStrings.Class || IsSealed(elementType)) ? ProgramKind.ArrayOf(elementType.ToEntry()) : ProgramKind.Object) with { Type = types.ArrayOf(elementType.Type) };

    /// <summary>Whether it is the type string, also where the program does not describe strings.</summary>
    public bool IsString(ProgramKind kind) => kind.Type == types.Text;

    private bool InArray(ProgramKind entry) => entry.Shape is ProgramShape.Bool or ProgramShape.Byte or ProgramShape.UInt16 or ProgramShape.UInt32 or ProgramShape.UInt64 || entry == ProgramKind.Of(ProgramStrings.Class) || IsEntry(entry);

    /// <summary>The <c>ImmutableArray</c> of these entries; null if the model does not describe it.</summary>
    public ProgramKind? Immutable(ProgramKind entry) => ImmutableOf(entry) is { Shape: ProgramShape.Array } array ? array with { Type = types.Of(types.Of(ProgramTypes.Immutable, false), [entry.Type]) } : null;

    /// <summary>The array in an <c>ImmutableArray</c>. Nothing stores into it, so its entries may be of a class that has derived ones.</summary>
    private ProgramKind ImmutableOf(ProgramKind entry) => entry.Type != 0 && (InArray(entry) || IsString(entry) || IsStruct(entry)) ? ProgramKind.ArrayOf(entry.ToEntry()) : ProgramKind.Other;

    /// <summary>The kind of a type <c>newarr</c> or <c>initobj</c> names. In a signature a primitive type has a code of its own, here it is a type of the core library.
    /// Any other type of another assembly has none: whether the runtime finds it, and gives access to it, is not known here. <c>TryParse</c> alone
    /// also takes a number, blanks and a list, and so <c>8</c> for <c>Int32</c>.</summary>
    public ProgramKind Named(EntityHandle type) => type.Kind switch
    {
        HandleKind.TypeDefinition => GetTypeFromDefinition(md, (TypeDefinitionHandle)type, 0),
        HandleKind.TypeReference when IsCore(type) && NameOf((TypeReferenceHandle)type) is var name && name.StartsWith("System.", StringComparison.Ordinal)
            && Enum.TryParse<PrimitiveTypeCode>(name["System.".Length..], out var code) && name == "System." + code => GetPrimitiveType(code) is var kind && code == PrimitiveTypeCode.String ? ProgramKind.Of(ProgramStrings.Class) with { Type = kind.Type } : kind,
        _ => ProgramKind.Other,
    };

    /// <summary>The kind of the type an <c>initobj</c> names, as a signature gives it for a variable. Two types with one kind are equally long, except for the types the model does not describe.</summary>
    public ProgramKind Cleared(EntityHandle type) => type.Kind == HandleKind.TypeSpecification ? GetTypeFromSpecification(md, [], (TypeSpecificationHandle)type, 0)
        : Named(type) is var kind && kind == ProgramKind.Other && type.Kind == HandleKind.TypeReference ? GetTypeFromReference(md, (TypeReferenceHandle)type, 0) : kind;

    /// <summary>Whether it is an object of a class of the assembly or a string, and no value.</summary>
    public bool IsObject(ProgramKind type) => type is { Shape: ProgramShape.Reference, Class: not 0 } && !ProgramOptional.IsClass(type.Class) && !IsStruct(type.Class);

    /// <summary>Whether it is the class <c>Object</c> of .NET.</summary>
    public bool IsSystemObject(EntityHandle type) => type.Kind == HandleKind.TypeReference && IsCore(type) && Parent(type).Name == "System.Object";

    /// <summary>Whether the name is that of an enum of another assembly that the program got with the integer behind it.</summary>
    public bool IsForeignEnum(string name) => foreign.ContainsKey(name);

    /// <summary>The exceptions the model tells apart, with their names there.</summary>
    internal static readonly Dictionary<string, string> Exceptions = new(StringComparer.Ordinal)
    {
        ["System.OverflowException"] = "overflow",
        ["System.NullReferenceException"] = "nullReference",
        ["System.DivideByZeroException"] = "divideByZero",
        ["System.ArgumentException"] = "argument",
        ["System.ArgumentNullException"] = "argumentNull",
        ["System.ArgumentOutOfRangeException"] = "argumentOutOfRange",
        ["System.InvalidOperationException"] = "invalidOperation",
        ["System.NotSupportedException"] = "notSupported",
        ["System.NotImplementedException"] = "notImplemented",
        ["System.ArithmeticException"] = "arithmetic",
        ["System.FormatException"] = "format",
        ["System.IndexOutOfRangeException"] = "indexOutOfRange",
    };

    /// <summary>Whether the reference names <c>System.Exception</c> or one of the exceptions the model tells apart, those of .NET itself.</summary>
    public bool IsException(EntityHandle type)
        => type.Kind == HandleKind.TypeReference && IsCollections(type) && Parent(type).Name is var name && (name == "System.Exception" || Exceptions.ContainsKey(name));

    /// <summary>Whether the type of the assembly is a class, and no struct and no interface.</summary>
    public bool IsClass(TypeDefinitionHandle type) => !IsValueType(type) && (md.GetTypeDefinition(type).Attributes & TypeAttributes.Interface) == 0;

    /// <summary>The result of a method, null if it has none.</summary>
    public static ProgramKind? Returned(MethodSignature<ProgramKind> signature) => signature.ReturnType == Void ? null : signature.ReturnType;

    /// <summary>Takes these bytes from a signature. Returns false where the first other one stands.</summary>
    internal static bool Bytes(ref BlobReader blob, params ReadOnlySpan<byte> expected)
    {
        foreach (var b in expected)
        {
            if (blob.RemainingBytes == 0 || blob.ReadByte() != b)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether the signature, or what is left of it, is this and nothing more.</summary>
    internal static bool Whole(BlobReader signature, params ReadOnlySpan<byte> expected) => Bytes(ref signature, expected) && signature.RemainingBytes == 0;

    /// <summary>Takes a class of the collections of .NET with its type arguments from a signature.</summary>
    internal bool GenericClass(ref BlobReader signature, string name, params ReadOnlySpan<byte> arguments)
        => Bytes(ref signature, 0x15, 0x12) && signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type
            && IsCollections(type) && Parent(type).Name == name && Bytes(ref signature, arguments);

    /// <summary>Takes an <c>ImmutableArray</c> of the first type parameter of the method from a signature.</summary>
    internal bool ImmutableOfParameter(ref BlobReader signature)
        => Bytes(ref signature, 0x15, 0x11) && signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type && IsImmutables(type) && Parent(type).Name == ProgramTypes.Immutable && Bytes(ref signature, 1, 0x1e, 0);

    /// <summary>Whether it is the signature of the constructor of a delegate: <c>void .ctor(object, native int)</c>.</summary>
    internal static bool IsConstructorOfDelegate(BlobReader signature) => Whole(signature, 0x20, 2, 0x01, 0x1C, 0x18);

    /// <summary>Whether the name is that of an <c>Action</c> or a <c>Func</c>.</summary>
    internal static bool IsActionOrFunc(string type) => type == "System.Action" || type.StartsWith("System.Action`", StringComparison.Ordinal) || type.StartsWith("System.Func`", StringComparison.Ordinal);

    /// <summary>A delegate type of the assembly, or an <c>Action</c> or a <c>Func</c>, with the parameters and the result of its <c>Invoke</c>; a mere object if the metadata does not say them.</summary>
    internal (ProgramKind Type, ImmutableArray<ProgramKind> Parameters, ProgramKind? Returns) Invoked(EntityHandle type)
    {
        if (type.Kind == HandleKind.TypeDefinition)
        {
            var invoked = md.GetTypeDefinition((TypeDefinitionHandle)type).GetMethods().Select(md.GetMethodDefinition).Where(m => md.StringComparer.Equals(m.Name, "Invoke")).Select(m => m.DecodeSignature(this, [])).ToList();
            return invoked is [var invoke] ? (DelegateTypeOf(type), invoke.ParameterTypes, Returned(invoke)) : (ProgramKind.Object, [], null);
        }

        var (name, arguments) = Parent(type);
        var isAction = name.StartsWith("System.Action", StringComparison.Ordinal);
        return isAction || arguments.Length > 0 ? (DelegateTypeOf(type), isAction ? arguments : arguments[..^1], isAction ? null : arguments[^1]) : (ProgramKind.Object, [], null);
    }

    /// <summary>The flags of a delegate type the model does not know. <c>Abstract</c> is one: the runtime makes no delegate of such a type.</summary>
    internal int UnknownOfDelegate(TypeDefinitionHandle type)
    {
        var attributes = md.GetTypeDefinition(type).Attributes;
        return MetadataFlags.UnknownOfType((int)attributes) | (int)(attributes & TypeAttributes.Abstract);
    }

    /// <summary>The type an instruction names, for a message.</summary>
    public string Describe(EntityHandle type) => type.Kind == HandleKind.TypeDefinition ? NameOf((TypeDefinitionHandle)type) : type.Kind == HandleKind.TypeReference ? NameOf((TypeReferenceHandle)type) : "arrays or generic types";

    /// <summary>The tuples that a signature names (ADR-78).</summary>
    public Dictionary<int, ProgramTuple> Tuples { get; } = [];

    /// <summary>A tuple whose parts the model all describes. Two with the same types are one type, whatever their parts are called.</summary>
    private ProgramKind TupleOf(int generic, ImmutableArray<ProgramKind> parts)
    {
        if (types.Of(generic, parts.Select(p => p.Type)) is not (> 0 and var type) || parts.Any(p => p.Shape is ProgramShape.Other or ProgramShape.Builder))
        {
            return ProgramKind.Other;
        }

        var token = ProgramTuple.Class(type);
        Tuples.TryAdd(token, new ProgramTuple(token, types.NameOf(type, t => NameOf((TypeDefinitionHandle)MetadataTokens.EntityHandle(t))), parts));
        return ProgramKind.Of(token);
    }

    /// <summary>A list the model describes. Nothing converts a list to one of entries of another type, except to one of objects, which is not described; so strings need no shape of their own here as in an array.</summary>
    public ProgramKind ListOf(ProgramKind elementType) => IsEntry(elementType) || elementType == ProgramKind.Of(ProgramStrings.Class) || IsStruct(elementType) ? ProgramKind.ListOf(elementType) : ProgramKind.Object;

    private bool IsEntry(ProgramKind type) => type.Shape is ProgramShape.Int32 or ProgramShape.Int64
        || (type is { Shape: ProgramShape.Reference, Class: not 0 and not ProgramStrings.Class } && !ProgramOptional.IsClass(type.Class) && !IsStruct(type.Class));

    internal bool IsSealed(ProgramKind type) => MetadataTokens.EntityHandle(type.Class) is { Kind: HandleKind.TypeDefinition } handle
        && (md.GetTypeDefinition((TypeDefinitionHandle)handle).Attributes & TypeAttributes.Sealed) != 0;

    public ProgramKind GetArrayType(ProgramKind elementType, ArrayShape shape)
        => ProgramKind.Object with { Type = types.Of($"[{shape.Rank.ToString(CultureInfo.InvariantCulture)}]", elementType.Type) };

    /// <summary>An address is outside the model, whatever it points to.</summary>
    [Verify]
    public ProgramKind GetByReferenceType(ProgramKind elementType)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

        return ProgramKind.Other;
    }

    /// <summary>A pointer is outside the model, whatever it points to.</summary>
    [Verify]
    public ProgramKind GetPointerType(ProgramKind elementType)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

        return ProgramKind.Other;
    }

    /// <summary>A pinned variable is outside the model, whatever it holds.</summary>
    [Verify]
    public ProgramKind GetPinnedType(ProgramKind elementType)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

        return ProgramKind.Other;
    }
    public ProgramKind GetFunctionPointerType(MethodSignature<ProgramKind> signature) => ProgramKind.Other;
    public ProgramKind GetGenericMethodParameter(ImmutableArray<ProgramKind> genericContext, int index) => ProgramKind.Other;
    public ProgramKind GetGenericTypeParameter(ImmutableArray<ProgramKind> genericContext, int index) => index < genericContext.Length ? genericContext[index] : ProgramKind.Other;

    // A generic class of the assembly has no token of its own here, so its objects are of an unknown class.
    /// <summary>The sets and dictionaries that a signature names, by the number of the type (ADR-62).</summary>
    public Dictionary<int, string> Keyed { get; } = [];

    private readonly Dictionary<int, string> asked = [];

    public ProgramKind GetGenericInstantiation(ProgramKind genericType, ImmutableArray<ProgramKind> typeArguments)
    {
        var kind = Generic(genericType, typeArguments);
        if (typeArguments is [{ Type: not 0 } entry])
        {
            sequences[entry.Type] = entry;
        }

        if (kind.Type != 0 && asked.TryGetValue(genericType.Type, out var keyed) && ProgramQuestions.IsKey(typeArguments[0]) && !IsNullableOrStruct(typeArguments[0]))
        {
            Keyed[kind.Type] = ProgramQuestions.Name(keyed, typeArguments);
        }

        if (kind.Type != 0 && genericType.Type != 0 && (genericType.Type == types.Of(ProgramEach.OfList, false) || genericType.Type == types.Of(ProgramEach.OfInterface, true)))
        {
            var ofList = genericType.Type == types.Of(ProgramEach.OfList, false);
            Enumerators[kind.Type] = (ListOf(typeArguments[0]) with { Type = types.Of(ofList ? ProgramTypes.List : ProgramTypes.ReadOnlyIndexed, typeArguments[0].Type) }, ofList);
        }

        return kind;
    }

    /// <summary>The enumerators that were read, by the number of their type: the list each one goes through, and whether it is the struct of <c>List</c> (ADR-80).</summary>
    public Dictionary<int, (ProgramKind List, bool IsStruct)> Enumerators { get; } = [];

    private ProgramKind Generic(ProgramKind genericType, ImmutableArray<ProgramKind> typeArguments)
        => (genericType.Delegate == OpenAction ? ProgramKind.Object with { Delegate = Function(typeArguments, null) }
            : genericType.Delegate == OpenFunc && typeArguments.Length > 0 ? ProgramKind.Object with { Delegate = Function(typeArguments[..^1], typeArguments[^1]) }
            : genericType == OpenList ? ListOf(typeArguments[0]) : genericType == OpenImmutable ? ImmutableOf(typeArguments[0]) : genericType == OpenNullable ? Optional(typeArguments[0]) ?? ProgramKind.Other : ProgramTuple.IsOpen(genericType, typeArguments.Length) ? TupleOf(genericType.Type, typeArguments) : genericType.Shape == ProgramShape.Reference ? ProgramKind.Object : ProgramKind.Other)
            with
        { Type = types.Of(genericType.Type, typeArguments.Select(a => a.Type)) };

    // The marker of an init accessor stands on its result; the calling code is the same.
    [Verify]
    public ProgramKind GetModifiedType(ProgramKind modifier, ProgramKind unmodifiedType, bool isRequired)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == unmodifiedType.Shape && r.Class == unmodifiedType.Class && r.Entries == unmodifiedType.Entries);
        Spec.Ensures((ProgramKind r) => r.Delegate == unmodifiedType.Delegate && r.Type == unmodifiedType.Type);

        return unmodifiedType;
    }

    public bool IsValueType(TypeDefinitionHandle handle) => BaseName(handle) is "System.ValueType" or "System.Enum";

    public bool IsEnum(TypeDefinitionHandle handle) => BaseName(handle) == "System.Enum";

    public bool IsDelegate(TypeDefinitionHandle handle) => BaseName(handle) == "System.MulticastDelegate";

    /// <summary>
    /// The base if another assembly declares it. Three bases of .NET decide what the type itself is. One that only has the name is refused and does not
    /// count as an ordinary base: which type the runtime takes for it is not known here, and the type is a struct, an enum or a delegate or it is none.
    /// </summary>
    private string? BaseName(TypeDefinitionHandle handle)
    {
        if (md.GetTypeDefinition(handle).BaseType is not { Kind: HandleKind.TypeReference } parent)
        {
            return null;
        }

        var name = NameOf((TypeReferenceHandle)parent);
        return name is not ("System.ValueType" or "System.Enum" or "System.MulticastDelegate") || IsCore(parent) ? name
            : throw new Refused($"{NameOf(handle)} derives from {name}, which is not that of the core library; that is outside the profile.");
    }

    public string NameOf(TypeDefinitionHandle handle) => AssemblyImage.NameOf(md, handle);

    /// <summary>
    /// The runtime looks for the namespace and the name one by one, and so <c>Runtime.X</c> in <c>System</c> is not <c>X</c> in <c>System.Runtime</c>. No compiler writes a dot or a slash into a name;
    /// here it gets a mark, so that such a name is that of no type the extractor knows.
    /// </summary>
    private string NameOf(TypeReferenceHandle handle)
    {
        var type = md.GetTypeReference(handle);
        var name = md.GetString(type.Name).Replace(".", "\\.", StringComparison.Ordinal).Replace("/", "\\/", StringComparison.Ordinal);
        return type.ResolutionScope.Kind == HandleKind.TypeReference ? NameOf((TypeReferenceHandle)type.ResolutionScope) + "/" + name : Qualified(md.GetString(type.Namespace), name);
    }

    [Verify]
    private static string Qualified(string space, string name)
    {
        Spec.Requires(space != null);
        Spec.Ensures((string r) => space == "" ? r == name : r == space + "." + name);

        return space.Length == 0 ? name : space + "." + name;
    }

    /// <summary>The name of the type a member belongs to and, for a generic one, its type arguments.</summary>
    public (string Name, ImmutableArray<ProgramKind> Arguments) Parent(EntityHandle parent)
    {
        switch (parent.Kind)
        {
            case HandleKind.TypeReference:
                return (NameOf((TypeReferenceHandle)parent), []);
            case HandleKind.TypeSpecification:
                var arguments = md.GetTypeSpecification((TypeSpecificationHandle)parent).DecodeSignature(new ArgumentProvider(this), []).Arguments;
                return Generic(parent) is { } generic ? (NameOf(generic), arguments) : (md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature).ReadSignatureTypeCode() == SignatureTypeCode.Array ? "an array with several dimensions" : "a generic type of the assembly", arguments);
            default:
                return ("a type of the assembly", []);
        }
    }

    /// <summary>The generic type of another assembly behind a specification: ELEMENT_TYPE_GENERICINST, the kind, the type (ECMA-335 II.23.2.12).</summary>
    private TypeReferenceHandle? Generic(EntityHandle parent)
    {
        var blob = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
        return blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance && (SignatureTypeKind)blob.ReadByte() is SignatureTypeKind.Class or SignatureTypeKind.ValueType
            && blob.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type ? (TypeReferenceHandle)type : null;
    }

    /// <summary>
    /// Whether the type comes from the core library. An assembly for the frameworks of <see cref="RuntimeScope"/> refers to it through these two names;
    /// <c>mscorlib</c> and <c>netstandard</c> are for older ones.
    /// </summary>
    public bool IsCore(EntityHandle parent) => RuntimeScope(parent) is "System.Runtime" or "System.Private.CoreLib";

    /// <summary>The same for the collections, to which an assembly mostly refers through another name.</summary>
    public bool IsCollections(EntityHandle parent) => RuntimeScope(parent) is "System.Private.CoreLib" or "System.Runtime" or "System.Collections";

    /// <summary>The same for a generic type inside of another one.</summary>
    public bool IsInCollections(EntityHandle parent) => parent.Kind == HandleKind.TypeSpecification && Generic(parent) is { } type
        && md.GetTypeReference(type).ResolutionScope is { Kind: HandleKind.TypeReference } outer && IsCollections(outer);

    /// <summary>The same for <c>Monitor</c>.</summary>
    public bool IsThreading(EntityHandle parent) => RuntimeScope(parent) is "System.Private.CoreLib" or "System.Runtime" or "System.Threading";

    public bool IsLinq(EntityHandle parent) => RuntimeScope(parent) == "System.Linq";

    /// <summary>The same for <c>ImmutableArray</c> and its methods.</summary>
    public bool IsImmutables(EntityHandle parent) => RuntimeScope(parent) == "System.Collections.Immutable";

    /// <summary>Whether the type comes from an assembly of .NET, by its name and the keys Microsoft signs these assemblies with.</summary>
    public bool IsOfFramework(TypeReferenceHandle type)
    {
        var scope = md.GetTypeReference(type).ResolutionScope;
        if (scope.Kind == HandleKind.TypeReference)
        {
            return IsOfFramework((TypeReferenceHandle)scope);
        }

        if (scope.Kind != HandleKind.AssemblyReference)
        {
            return false;
        }

        var reference = md.GetAssemblyReference((AssemblyReferenceHandle)scope);
        var name = md.GetString(reference.Name);
        return (name is "System" or "mscorlib" or "netstandard" or "Microsoft.CSharp" || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal))
            && Convert.ToHexString(md.GetBlobBytes(reference.PublicKeyOrToken)) is "B03F5F7F11D50A3A" or "7CEC85D7BEA7798E" or "CC7B13FFCD2DDD51" or "B77A5C561934E089";
    }

    /// <summary>Whether the token names the <c>BigInteger</c> of .NET.</summary>
    public bool IsBigInteger(EntityHandle type) => type.Kind == HandleKind.TypeReference && RuntimeScope(type) == "System.Runtime.Numerics" && NameOf((TypeReferenceHandle)type) == ProgramBigInteger.Name;

    /// <summary>Whether the token names the <c>decimal</c> of .NET.</summary>
    public bool IsDecimal(EntityHandle type) => type.Kind == HandleKind.TypeReference && IsCore(type) && NameOf((TypeReferenceHandle)type) == ProgramDecimal.Name;

    /// <summary>Whether the token names the builder of interpolated texts of .NET.</summary>
    public bool IsBuilder(EntityHandle type) => type.Kind == HandleKind.TypeReference && IsCore(type) && NameOf((TypeReferenceHandle)type) == ProgramBuilder.Name;

    /// <summary>
    /// The assembly of .NET the reference names. The name alone says nothing: any library can have it, and the runtime loads the one with the version and the
    /// key of the reference. That the assembly it then loads is the one of .NET stays an assumption (A13); a key in a reference is no signature check.
    /// </summary>
    private string? RuntimeScope(EntityHandle parent)
    {
        var type = parent.Kind == HandleKind.TypeSpecification ? Generic(parent) : parent.Kind == HandleKind.TypeReference ? (TypeReferenceHandle)parent : null;
        if (type is null || md.GetTypeReference(type.Value).ResolutionScope is not { Kind: HandleKind.AssemblyReference } scope)
        {
            return null;
        }

        var reference = md.GetAssemblyReference((AssemblyReferenceHandle)scope);
        var name = md.GetString(reference.Name);
        var token = name == "System.Private.CoreLib" ? "7CEC85D7BEA7798E" : "B03F5F7F11D50A3A";
        return reference.Version is { Major: 10 or 11, Minor: 0, Build: 0, Revision: 0 } && reference.Culture.IsNil
            && reference.Flags == 0 && Convert.ToHexString(md.GetBlobBytes(reference.PublicKeyOrToken)) == token ? name : null;
    }

    /// <summary>A type together with the type arguments it was written with.</summary>
    private readonly record struct Applied(ProgramKind Kind, ImmutableArray<ProgramKind> Arguments);

    /// <summary>Keeps the type arguments of a generic type, which <see cref="ProgramKind"/> does not.</summary>
    private sealed class ArgumentProvider(ProgramKinds kinds) : ISignatureTypeProvider<Applied, ImmutableArray<ProgramKind>>
    {
        private static Applied Plain(ProgramKind kind) => new(kind, []);
        public Applied GetPrimitiveType(PrimitiveTypeCode typeCode) => Plain(kinds.GetPrimitiveType(typeCode));
        public Applied GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Plain(kinds.GetTypeFromDefinition(reader, handle, rawTypeKind));
        public Applied GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Plain(kinds.GetTypeFromReference(reader, handle, rawTypeKind));
        public Applied GetGenericInstantiation(Applied genericType, ImmutableArray<Applied> typeArguments)
            => new(kinds.GetGenericInstantiation(genericType.Kind, [.. typeArguments.Select(a => a.Kind)]), [.. typeArguments.Select(a => a.Kind)]);
        public Applied GetTypeFromSpecification(MetadataReader reader, ImmutableArray<ProgramKind> genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
        public Applied GetSZArrayType(Applied elementType) => Plain(ProgramKind.Object with { Type = kinds.GetSZArrayType(elementType.Kind).Type });
        public Applied GetArrayType(Applied elementType, ArrayShape shape) => Plain(kinds.GetArrayType(elementType.Kind, shape));
        public Applied GetByReferenceType(Applied elementType) => Plain(ProgramKind.Other);
        public Applied GetPointerType(Applied elementType) => Plain(ProgramKind.Other);
        public Applied GetPinnedType(Applied elementType) => Plain(ProgramKind.Other);
        public Applied GetFunctionPointerType(MethodSignature<Applied> signature) => Plain(ProgramKind.Other);
        public Applied GetGenericMethodParameter(ImmutableArray<ProgramKind> genericContext, int index) => Plain(ProgramKind.Other);
        public Applied GetGenericTypeParameter(ImmutableArray<ProgramKind> genericContext, int index) => Plain(ProgramKind.Other);
        public Applied GetModifiedType(Applied modifier, Applied unmodifiedType, bool isRequired) => unmodifiedType;
    }
}
