namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the metadata of a DLL can be followed to its end. Its rows and signatures name each other, and in the bytes of a damaged file they can do so in a circle, thousands of steps deep, or with numbers
/// that no file has room for. Everything that reads them, here and in .NET, follows them without a limit of its own, and a stack that is used up ends the process. So this is asked before anything is followed.
/// </summary>
/// <remarks>
/// The limits are far above what compilers write. What a signature says otherwise is not judged: one that ends too early or has an unknown code ends with a <see cref="BadImageFormatException"/> wherever it is read.
/// </remarks>
internal sealed class MetadataLimits(MetadataReader md)
{
    /// <summary>The most steps from one row to the next, and the most types in each other in one signature.</summary>
    internal const int Most = 1000;

    /// <summary>The type specifications that a signature names.</summary>
    private readonly HashSet<int> named = [];

    /// <summary>Those whose own signature names a further one.</summary>
    private readonly HashSet<int> naming = [];

    /// <summary>What speaks against the DLL, as the end of a sentence about it; null if nothing does.</summary>
    public string? Problem() => Chains() ?? Signatures();

    /* Rows that name rows */

    private string? Chains()
        => IsLong(md.TypeDefinitions.Count, t => Row(Type(t).BaseType, HandleKind.TypeDefinition)) ? $"a class that is its own base class or has more than {Most} of them"
            : IsLong(md.TypeDefinitions.Count, t => Row(Type(t).GetDeclaringType(), HandleKind.TypeDefinition)) ? $"a type that is nested in itself or in more than {Most} others"
            : IsLong(md.TypeReferences.Count, r => Row(md.GetTypeReference(MetadataTokens.TypeReferenceHandle(r)).ResolutionScope, HandleKind.TypeReference)) ? $"a reference to a type that is nested in itself or in more than {Most} others"
            : null;

    private TypeDefinition Type(int row) => md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(row));

    /// <summary>The row of a handle of this kind, otherwise 0.</summary>
    private static int Row(EntityHandle handle, HandleKind kind) => handle.Kind == kind ? MetadataTokens.GetRowNumber(handle) : 0;

    /// <summary>Whether the way from some row to the next ones has more steps than allowed. One that leads back to itself has no end, so it has more as well.</summary>
    /// <param name="next">The row that a row names, or 0.</param>
    private static bool IsLong(int rows, Func<int, int> next)
    {
        // How many rows a way has from there on, once it is known.
        var known = new int[rows + 1];
        for (var row = 1; row <= rows; row++)
        {
            var way = new Stack<int>();
            var at = row;
            // A row that is not there ends the way; who reads it says so.
            while (at > 0 && at <= rows && known[at] == 0)
            {
                way.Push(at);
                if (way.Count > Most + 1)
                {
                    return true;
                }

                at = next(at);
            }

            var behind = at > 0 && at <= rows ? known[at] : 0;
            while (way.TryPop(out var passed))
            {
                known[passed] = ++behind;
            }

            if (behind > Most + 1)
            {
                return true;
            }
        }

        return false;
    }

    /* Signatures */

    private string? Signatures()
    {
        // The signatures of two rows are often the same bytes.
        var seen = new HashSet<BlobHandle>();
        for (var row = 1; row <= md.GetTableRowCount(TableIndex.TypeSpec); row++)
        {
            if (Walk(md.GetTypeSpecification(MetadataTokens.TypeSpecificationHandle(row)).Signature, isType: true, row) is { } problem)
            {
                return problem;
            }
        }

        var others = Rows(TableIndex.StandAloneSig, r => md.GetStandaloneSignature(MetadataTokens.StandaloneSignatureHandle(r)).Signature)
            .Concat(Rows(TableIndex.MethodSpec, r => md.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(r)).Signature))
            .Concat(Rows(TableIndex.MemberRef, r => md.GetMemberReference(MetadataTokens.MemberReferenceHandle(r)).Signature))
            .Concat(Rows(TableIndex.Field, r => md.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(r)).Signature))
            .Concat(Rows(TableIndex.MethodDef, r => md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(r)).Signature));
        foreach (var signature in others.Where(seen.Add))
        {
            if (Walk(signature, isType: false) is { } problem)
            {
                return problem;
            }
        }

        return named.Overlaps(naming) ? "a type specification that names itself, or one that names a further one" : null;
    }

    private IEnumerable<BlobHandle> Rows(TableIndex table, Func<int, BlobHandle> signature) => Enumerable.Range(1, md.GetTableRowCount(table)).Select(signature);

    /// <param name="isType">Whether it is a type alone, as in a type specification.</param>
    /// <param name="specification">The row it belongs to if it is one.</param>
    private string? Walk(BlobHandle signature, bool isType, int specification = 0)
    {
        List<int> specifications = [];
        try
        {
            var reader = new SignatureWalk(md.GetBlobReader(signature), specifications);
            return isType ? reader.Type(0) : reader.Member();
        }
        catch (BadImageFormatException)
        {
            // It ends too early. Everybody who reads it gets the same exception, at the same place and no later.
            return null;
        }
        finally
        {
            // Also those in front of a place where it ends: the decoder follows them before it gets there.
            named.UnionWith(specifications);
            if (specification > 0 && specifications.Count > 0)
            {
                naming.Add(specification);
            }
        }
    }

    /// <summary>One signature (ECMA-335 II.23.2), read as the decoder of .NET does it: a type in a type is a call inside a call, and a list is made as long as its number says.</summary>
    /// <param name="specifications">Gets the rows of the type specifications in it.</param>
    private sealed class SignatureWalk(BlobReader blob, List<int> specifications)
    {
        private BlobReader bytes = blob;

        /// <summary>A member or the variables of a method. The first byte says which of them; in <c>StandAloneSig</c> stand several kinds.</summary>
        public string? Member()
        {
            var kind = bytes.ReadSignatureHeader().Kind;
            bytes.Reset();
            switch (kind)
            {
                case SignatureKind.Method:
                    return Method(0);
                case SignatureKind.Field:
                    bytes.ReadByte();
                    return Type(0);
                case SignatureKind.LocalVariables or SignatureKind.MethodSpecification:
                    bytes.ReadByte();
                    return Types(bytes.ReadCompressedInteger(), 0);
                default:
                    return null;
            }
        }

        private string? Method(int depth)
        {
            if (bytes.ReadSignatureHeader().IsGeneric)
            {
                bytes.ReadCompressedInteger();
            }

            var parameters = bytes.ReadCompressedInteger();
            return Room(parameters) ?? Type(depth) ?? Types(parameters, depth);
        }

        private string? Types(int count, int depth)
        {
            var problem = Room(count);
            for (var i = 0; i < count && problem is null; i++)
            {
                problem = Type(depth);
            }

            return problem;
        }

        /// <summary>Each entry of a list takes at least one byte.</summary>
        private string? Room(int count) => count > bytes.RemainingBytes ? $"a signature that names {count} parameters, type arguments or sizes and ends after {bytes.RemainingBytes} bytes" : null;

        /// <param name="depth">How many types are around it. Modifiers count, because the decoder calls itself for each of them.</param>
        public string? Type(int depth)
        {
            if (depth > Most)
            {
                return $"a signature with more than {Most} types in each other";
            }

            switch (bytes.ReadCompressedInteger())
            {
                case (int)SignatureTypeCode.Pointer or (int)SignatureTypeCode.ByReference or (int)SignatureTypeCode.SZArray or (int)SignatureTypeCode.Pinned or (int)SignatureTypeCode.Sentinel:
                    return Type(depth + 1);
                case (int)SignatureTypeCode.RequiredModifier or (int)SignatureTypeCode.OptionalModifier:
                    if (bytes.ReadTypeHandle() is { Kind: HandleKind.TypeSpecification } specification)
                    {
                        specifications.Add(MetadataTokens.GetRowNumber(specification));
                    }

                    return Type(depth + 1);
                case (int)SignatureTypeKind.Class or (int)SignatureTypeKind.ValueType:
                    return Name();
                case (int)SignatureTypeCode.GenericTypeParameter or (int)SignatureTypeCode.GenericMethodParameter:
                    bytes.ReadCompressedInteger();
                    return null;
                case (int)SignatureTypeCode.GenericTypeInstance:
                    return bytes.ReadCompressedInteger() is (int)SignatureTypeKind.Class or (int)SignatureTypeKind.ValueType ? Name() ?? Types(bytes.ReadCompressedInteger(), depth + 1)
                        : "a generic instance of something other than a class or a struct";
                case (int)SignatureTypeCode.Array:
                    return Type(depth + 1) ?? Dimensions();
                case (int)SignatureTypeCode.FunctionPointer:
                    return Method(depth + 1);
                default:
                    // A primitive type, or a code that the decoder does not know and refuses.
                    return null;
            }
        }

        /// <summary>A type by its name. The decoder takes a type specification only behind a modifier.</summary>
        private string? Name() => bytes.ReadTypeHandle().Kind == HandleKind.TypeSpecification ? "a type specification in the place of a class or a struct" : null;

        private string? Dimensions()
        {
            if (bytes.ReadCompressedInteger() is var dimensions && dimensions is < 1 or > Most)
            {
                return $"an array with {dimensions} dimensions";
            }

            var sizes = bytes.ReadCompressedInteger();
            if (Room(sizes) is { } large)
            {
                return large;
            }

            for (var i = 0; i < sizes; i++)
            {
                bytes.ReadCompressedInteger();
            }

            var bounds = bytes.ReadCompressedInteger();
            if (Room(bounds) is { } many)
            {
                return many;
            }

            for (var i = 0; i < bounds; i++)
            {
                bytes.ReadCompressedSignedInteger();
            }

            return null;
        }
    }
}
