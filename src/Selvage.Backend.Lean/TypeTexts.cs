using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Selvage.Backend.Lean;

/// <summary>
/// Writes types so that two texts are the same only if the types are. Around the scope of a name stand marks: without them the texts of two types can only
/// differ if the types do, because a type keeps its name when an assembly forwards it.
/// </summary>
internal sealed class TypeTexts(ProgramKinds kinds) : ISignatureTypeProvider<string, ImmutableArray<string>>
{
    private static string Scoped(EntityHandle scope, string name) => $"\u0001{MetadataTokens.GetToken(scope):X8}\u0002{name}";

    /// <summary>The length in front keeps any name from looking like two.</summary>
    public static string Parts(IEnumerable<string> parts) => string.Concat(parts.Select(p => $"{p.Length}:{p}"));

    /// <summary>The text without the scopes, all of which have the same length.</summary>
    public static string Loose(string text) => Regex.Replace(text, "\u0001[0-9A-F]{8}\u0002", "");

    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode;
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Scoped(EntityHandle.ModuleDefinition, kinds.NameOf(handle));

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        EntityHandle scope = handle;
        while (scope.Kind == HandleKind.TypeReference)
        {
            scope = reader.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
        }

        return Scoped(scope, kinds.Parent(handle).Name);
    }

    public string GetTypeFromSpecification(MetadataReader reader, ImmutableArray<string> genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => "<" + Parts([genericType, .. typeArguments]);

    [Verify]
    public string GetSZArrayType(string elementType)
    {
        Spec.Ensures((string r) => r == "[]" + elementType);

        return "[]" + elementType;
    }

    public string GetArrayType(string elementType, ArrayShape shape) => $"[{shape.Rank};{string.Join(',', shape.Sizes)};{string.Join(',', shape.LowerBounds)}]{elementType}";

    [Verify]
    public string GetByReferenceType(string elementType)
    {
        Spec.Ensures((string r) => r == "&" + elementType);

        return "&" + elementType;
    }

    [Verify]
    public string GetPointerType(string elementType)
    {
        Spec.Ensures((string r) => r == "*" + elementType);

        return "*" + elementType;
    }

    [Verify]
    public string GetPinnedType(string elementType)
    {
        Spec.Ensures((string r) => r == "^" + elementType);

        return "^" + elementType;
    }

    public string GetFunctionPointerType(MethodSignature<string> signature) => $"({signature.Header.RawValue}" + Parts([signature.ReturnType, .. signature.ParameterTypes]);
    public string GetGenericMethodParameter(ImmutableArray<string> genericContext, int index) => $"!!{index}";
    public string GetGenericTypeParameter(ImmutableArray<string> genericContext, int index) => index < genericContext.Length ? genericContext[index] : $"!?{index}";
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => (isRequired ? "!" : "?") + Parts([modifier, unmodifiedType]);
}
