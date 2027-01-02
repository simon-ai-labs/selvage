namespace Selvage.Backend.Lean;

/// <summary>What is known of a type of another assembly.</summary>
/// <param name="Bytes">The bytes a value of it takes at most beside its type arguments; 0 if the runtime is not known to load it.</param>
/// <param name="Times">How often it can hold each type argument.</param>
/// <param name="IsBits">Whether there is no reference in it.</param>
/// <param name="IsDistant">Whether it holds its type argument only behind a reference, so that a struct can hold it with itself as the argument.</param>
/// <param name="TakesRefStructs">Whether a ref struct of the assembly can be its type argument here.</param>
internal readonly record struct Foreign(int Bytes, int Times = 1, bool IsBits = false, bool IsDistant = false, bool TakesRefStructs = false);

/// <summary>A type in a signature, with what it is made of.</summary>
/// <param name="Own">The type of the assembly it names, if it does.</param>
/// <param name="Obstacle">What it is or names, if that is not looked into, for example a generic type of the assembly.</param>
internal sealed record Mention(bool IsValue, TypeDefinitionHandle Own, string? Obstacle, ImmutableArray<Mention> Parts)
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
/// <summary>Reads the types of a signature as mentions of them.</summary>
internal sealed class MentionProvider(Func<TypeReferenceHandle, Foreign> known) : ISignatureTypeProvider<Mention, object?>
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
