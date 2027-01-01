namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the flags of a type and its members go with each other and with the rest of the metadata (ADR-14, decision 10; issue 324). A compiler writes no others, but a tool that changes a DLL afterwards can, and the runtime then
/// loads no such type.
/// </summary>
/// <remarks>
/// What is allowed is listed, not what is wrong, so a few forms are refused that .NET 11.0.1 loads. The rules are those of <c>CreateTypeHandleForTypeDefThrowing</c>, <c>EnumerateClassMethods</c>, <c>ValidateMethods</c>,
/// <c>EnumerateClassFields</c>, <c>InitializeFieldDescs</c> and <c>GatherGenericsInfo</c> in <c>methodtablebuilder.cpp</c>, of <c>validateTokenSig</c> in <c>util.cpp</c> and of <c>Bounded</c> in <c>methodtable.cpp</c>.
/// </remarks>
internal sealed partial class ReferencedAssemblies
{
    private const string Constructor = ".ctor", Initializer = ".cctor";

    /// <summary>All flags a compiler gives a type. Whether a type of the DLL can have <c>Import</c> or <c>HasSecurity</c> is asked elsewhere, for all of them.</summary>
    private const TypeAttributes OfAType = TypeAttributes.VisibilityMask | TypeAttributes.LayoutMask | TypeAttributes.Interface | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.SpecialName | TypeAttributes.Import
        | (TypeAttributes)0x2000 | TypeAttributes.StringFormatMask | TypeAttributes.HasSecurity | TypeAttributes.BeforeFieldInit;

    private const GenericParameterAttributes OfAParameter = GenericParameterAttributes.VarianceMask | GenericParameterAttributes.SpecialConstraintMask | GenericParameterAttributes.AllowByRefLike;

    /// <summary>What an enum can be made of (ECMA-335 II.14.3).</summary>
    private static readonly HashSet<int> OfAnEnum = [.. Enumerable.Range((int)SignatureTypeCode.Boolean, SignatureTypeCode.UInt64 - SignatureTypeCode.Boolean + 1), (int)SignatureTypeCode.IntPtr, (int)SignatureTypeCode.UIntPtr];

    /// <summary>Why nothing of the DLL can be proven at all; null if nothing speaks against it.</summary>
    /// <remarks>Many loops here and in the rest of the tool follow a row to the next one, and a signature into its types, without a limit of their own. They rely on this question.</remarks>
    public static string? DisorderOf(PEReader file, MetadataReader md)
        => IsOutOfOrder(file) ? "The metadata of the assembly is not in order: a table is not sorted, has two rows for one place, or a type is nested in one that comes after it."
            : new MetadataLimits(md).Problem() is { } problem ? $"The metadata of the assembly is damaged: it has {problem}."
            : null;

    /// <summary>
    /// Whether a table that has to be sorted is not (ECMA-335 II.22), or has two rows for what can have only one. The runtime and this tool search such tables by halves and could each find another row. Also whether a type is nested in one
    /// that does not come before it (II.22.32): the runtime goes through them all when it loads the assembly and throws. Without that check, the names of types nested in each other in a circle would have no end here.
    /// </summary>
    private static bool IsOutOfOrder(PEReader file)
    {
        var library = file.GetMetadataReader();
        // How many bytes are in front of the row number that a table is sorted by, and how many come after it.
        IEnumerable<long> Numbers(TableIndex table, int before, int length)
        {
            var bytes = file.GetMetadata().GetReader();
            for (var row = 0; row < library.GetTableRowCount(table); row++)
            {
                bytes.Offset = library.GetTableMetadataOffset(table) + (row * library.GetTableRowSize(table)) + before;
                yield return length == sizeof(ushort) ? bytes.ReadUInt16() : bytes.ReadUInt32();
            }
        }

        IEnumerable<long> Rows(TableIndex table, Func<int, long> number) => Enumerable.Range(1, library.GetTableRowCount(table)).Select(number);
        int Width(TableIndex table, int others) => library.GetTableRowSize(table) - others;
        static bool IsSorted(IEnumerable<long> numbers, bool isUnique)
        {
            var last = -1L;
            return numbers.All(n => (isUnique ? n > last : n >= last) && (last = n) >= 0);
        }

        // Each row names the first of its fields, methods or parameters; they end where those of the next one start.
        bool IsList(TableIndex table, TableIndex members, int behind)
        {
            var width = RowWidth(members);
            var first = Numbers(table, library.GetTableRowSize(table) - behind - width, width).ToList();
            return IsSorted(first, isUnique: false) && first.TrueForAll(f => f >= 1 && f <= library.GetTableRowCount(members) + 1);
        }

        // The kinds of handles have the numbers of their tables.
        bool IsThere(EntityHandle named) => MetadataTokens.GetRowNumber(named) is var row && row >= 1 && row <= library.GetTableRowCount((TableIndex)named.Kind);
        int RowWidth(TableIndex table) => library.GetTableRowCount(table) > ushort.MaxValue ? sizeof(uint) : sizeof(ushort);
        var ofAType = RowWidth(TableIndex.TypeDef);
        return !(IsSorted(Numbers(TableIndex.NestedClass, 0, ofAType), isUnique: true)
            && IsSorted(Numbers(TableIndex.ClassLayout, 6, Width(TableIndex.ClassLayout, 6)), isUnique: true)
            && IsSorted(Numbers(TableIndex.FieldLayout, 4, Width(TableIndex.FieldLayout, 4)), isUnique: true)
            && IsSorted(Numbers(TableIndex.FieldRva, 4, Width(TableIndex.FieldRva, 4)), isUnique: true)
            && IsSorted(Numbers(TableIndex.InterfaceImpl, 0, ofAType), isUnique: false)
            && IsSorted(Rows(TableIndex.MethodImpl, r => MetadataTokens.GetRowNumber(library.GetMethodImplementation(MetadataTokens.MethodImplementationHandle(r)).Type)), isUnique: false)
            && IsSorted(Rows(TableIndex.GenericParamConstraint, r => MetadataTokens.GetRowNumber(library.GetGenericParameterConstraint(MetadataTokens.GenericParameterConstraintHandle(r)).Parameter)), isUnique: false)
            && IsSorted(Rows(TableIndex.GenericParam, r => library.GetGenericParameter(MetadataTokens.GenericParameterHandle(r)) is var parameter ? ((long)CodedIndex.TypeOrMethodDef(parameter.Parent) << 16) + parameter.Index : 0), isUnique: true)
            && IsSorted(Rows(TableIndex.CustomAttribute, r => CodedIndex.HasCustomAttribute(library.GetCustomAttribute(MetadataTokens.CustomAttributeHandle(r)).Parent)), isUnique: false)
            && Rows(TableIndex.CustomAttribute, r => IsThere(library.GetCustomAttribute(MetadataTokens.CustomAttributeHandle(r)).Constructor) ? 1 : 0).All(n => n == 1)
            && Rows(TableIndex.MemberRef, r => IsThere(library.GetMemberReference(MetadataTokens.MemberReferenceHandle(r)).Parent) ? 1 : 0).All(n => n == 1)
            && IsList(TableIndex.TypeDef, TableIndex.Field, RowWidth(TableIndex.MethodDef)) && IsList(TableIndex.TypeDef, TableIndex.MethodDef, 0) && IsList(TableIndex.MethodDef, TableIndex.Param, 0))
            || library.TypeDefinitions.Any(t => library.GetTypeDefinition(t).GetDeclaringType() is { IsNil: false } outer && MetadataTokens.GetRowNumber(outer) is var row && (row == 1 || row >= MetadataTokens.GetRowNumber(t)));
    }

    /// <summary>The assemblies whose first type is known to load.</summary>
    private readonly HashSet<Module> globals = [];

    /// <summary>Whether two types of a library have one name. The runtime and this tool could each take another one. For the DLL itself see <c>RequireDistinctNames</c>.</summary>
    private static bool HasOneNameTwice(MetadataReader library)
        => library.TypeDefinitions.Select(library.GetTypeDefinition).DistinctBy(t => (t.GetDeclaringType(), library.GetString(t.Namespace), library.GetString(t.Name))).Count() != library.TypeDefinitions.Count;

    /// <summary>
    /// Whether the assembly itself or one of its types, methods or fields has a name that is no valid UTF-8. All such bytes read as one and the same character, so that two names would look the same here that are two for the runtime.
    /// </summary>
    private static bool HasAnUnreadableName(MetadataReader library)
        => library.TypeDefinitions.Select(library.GetTypeDefinition).SelectMany(t => new[] { t.Namespace, t.Name })
            .Concat(library.ExportedTypes.Select(library.GetExportedType).SelectMany(t => new[] { t.Namespace, t.Name }))
            .Concat(library.MethodDefinitions.Select(m => library.GetMethodDefinition(m).Name)).Concat(library.FieldDefinitions.Select(f => library.GetFieldDefinition(f).Name))
            .Concat(library.IsAssembly ? [library.GetAssemblyDefinition().Name, library.GetAssemblyDefinition().Culture] : []).Any(n => library.GetString(n).Contains('\uFFFD', StringComparison.Ordinal));

    private bool IsDelegate(Shape type) => Parents(type).Base is { } parent && IsCore(parent, "MulticastDelegate");

    private static NotLoaded Contradiction(Shape type, string what) => new($"{type}, {what} in {type.Module.Where}, as no compiler writes it");

    /// <summary>
    /// Requires that the flags of a type and of its type parameters, fields and methods go together, and those of the first type of its assembly. That one is the module itself (ECMA-335 II.22.37): the runtime loads it before any code of
    /// the assembly runs, and takes only static members there.
    /// </summary>
    private void RequireFlags(Shape type)
    {
        if (!globals.Contains(type.Module) && Open(new Declared(type.Module, MetadataTokens.TypeDefinitionHandle(1), null)) is var global)
        {
            if (global.Definition.GetMethods().Any(m => (type.Md.GetMethodDefinition(m).Attributes & MethodAttributes.Static) == 0) || global.Definition.GetFields().Any(f => (type.Md.GetFieldDefinition(f).Attributes & FieldAttributes.Static) == 0))
            {
                throw Contradiction(global, "which has a member that is not static");
            }

            RequireMembers(global);
            RequireOrdinary(global);
            globals.Add(type.Module);
        }

        if ((WrongType(type) ?? WrongParameters(type, type.Definition.GetGenericParameters(), type.IsInterface || IsDelegate(type))) is { } wrong)
        {
            throw Contradiction(type, wrong);
        }

        RequireMembers(type);
    }

    private void RequireMembers(Shape type)
    {
        foreach (var field in type.Definition.GetFields().Select(type.Md.GetFieldDefinition))
        {
            if (WrongField(type, field) is { } reason)
            {
                throw Contradiction(type, $"whose {type.Md.GetString(field.Name)} {reason}");
            }
        }

        foreach (var method in type.Definition.GetMethods().Select(type.Md.GetMethodDefinition))
        {
            if ((WrongMethod(type, method) ?? WrongParameters(type, method.GetGenericParameters(), canVary: false)) is { } reason)
            {
                throw Contradiction(type, $"whose {type.Md.GetString(method.Name)} {reason}");
            }
        }
    }

    private string? WrongType(Shape type)
    {
        var (definition, flags, parent) = (type.Definition, type.Definition.Attributes, Parents(type).Base);
        var isEnum = IsEnum(type);
        var isMarked = (flags & TypeAttributes.VisibilityMask) > TypeAttributes.Public;
        if (isMarked != !definition.GetDeclaringType().IsNil)
        {
            return isMarked ? "which has the visibility of a nested type and is none" : "which is nested and has the visibility of a type that is not";
        }

        if (isMarked && !definition.Namespace.IsNil)
        {
            return "which is nested and has a namespace of its own";
        }

        if ((flags & ~OfAType) != 0 || (flags & TypeAttributes.StringFormatMask) == TypeAttributes.CustomFormatClass)
        {
            return $"which has other flags than those of a type (0x{(int)flags:X})";
        }

        if (type.IsInterface)
        {
            return type.IsAbstract && (flags & (TypeAttributes.Sealed | TypeAttributes.LayoutMask)) == 0 && parent is null ? null : "which is an interface with the flags or the base class of another type";
        }

        if (parent is null || parent.IsValue || IsCore(parent, "Array") || IsCore(parent, "Delegate"))
        {
            return "which has no base class, or one that nothing derives from,";
        }

        if (IsDelegate(type))
        {
            var names = definition.GetMethods().Select(m => type.Md.GetString(type.Md.GetMethodDefinition(m).Name)).Order(StringComparer.Ordinal).ToList();
            return (flags & (TypeAttributes.Sealed | TypeAttributes.Abstract | TypeAttributes.LayoutMask)) == TypeAttributes.Sealed && definition.GetFields().Count == 0
                && (names.SequenceEqual([Constructor, "Invoke"]) || names.SequenceEqual([Constructor, "BeginInvoke", "EndInvoke", "Invoke"])) ? null : "which is a delegate without the flags or the members of one";
        }

        // One that is nested in a generic type has the type parameters of that.
        return !isEnum || ((flags & TypeAttributes.LayoutMask) == 0 && definition.GetMethods().Count == 0 && definition.GetFields().Count(f => (type.Md.GetFieldDefinition(f).Attributes & FieldAttributes.Static) == 0) == 1
            && type.Parts.Length == (isMarked ? type.Md.GetTypeDefinition(definition.GetDeclaringType()).GetGenericParameters().Count : 0)) ? null : "which is an enum without the flags or the members of one";
    }

    /// <param name="canVary">Whether a type parameter can be <c>in</c> or <c>out</c>.</param>
    private string? WrongParameters(Shape type, GenericParameterHandleCollection parameters, bool canVary)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = type.Md.GetGenericParameter(parameters[i]);
            var variance = parameter.Attributes & GenericParameterAttributes.VarianceMask;
            if ((parameter.Attributes & ~OfAParameter) != 0 || variance == GenericParameterAttributes.VarianceMask || (variance != 0 && !canVary) || parameter.Index != i)
            {
                return $"whose type parameter {type.Md.GetString(parameter.Name)} has a number or flags (0x{(int)parameter.Attributes:X}) that do not go with its place";
            }

            var self = new Shape($"!{type.Module.Number}#{MetadataTokens.GetRowNumber(parameters[i])}", []) { Variable = (type.Module, parameters[i]) };
            if (Bounds(self).Exists(b => b.Variable is { } at && Asked(at.Module, at.Handle, Around(at.Module, at.Handle)).Any(c => Plain(c).Key == self.Key)))
            {
                return $"whose type parameter {type.Md.GetString(parameter.Name)} has itself as a constraint";
            }
        }

        return null;
    }

    private string? WrongField(Shape type, FieldDefinition field)
    {
        bool Has(FieldAttributes flag) => (field.Attributes & flag) != 0;
        var signature = type.Md.GetBlobReader(field.Signature);
        if ((field.Attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.FieldAccessMask || signature.ReadByte() != (byte)SignatureKind.Field || !IsWritten(type, ref signature, ofMethod: 0, Written.Reference) || signature.RemainingBytes > 0)
        {
            return "has an access or a signature that no field has";
        }

        if (!Has(FieldAttributes.Static) && (type.IsInterface || Has(FieldAttributes.Literal | FieldAttributes.HasFieldRVA)))
        {
            return "is no static field, as an interface, a constant and data in the file need one,";
        }

        if (Has(FieldAttributes.Literal))
        {
            return Has(FieldAttributes.InitOnly) ? "is both a constant and readonly" : null;
        }

        var kind = Kind(type.Md.GetBlobReader(field.Signature));
        if (IsEnum(type) && (Has(FieldAttributes.Static) || !OfAnEnum.Contains(kind)))
        {
            return "is neither a constant nor the number of an enum";
        }

        // An object, a string, an array or a type parameter, in contrast to a number, an address or a struct.
        var isObject = kind is (int)SignatureTypeKind.Class or (int)SignatureTypeCode.String or (int)SignatureTypeCode.Object or (int)SignatureTypeCode.SZArray or (int)SignatureTypeCode.Array or (int)SignatureTypeCode.GenericTypeParameter or (int)SignatureTypeCode.GenericMethodParameter;
        if (Has(FieldAttributes.HasFieldRVA) && (field.GetRelativeVirtualAddress() == 0 || isObject || CilExtractor.HasAttribute(type.Md, field.GetCustomAttributes(), "System", "ThreadStaticAttribute")))
        {
            return "is marked as data in the file and cannot be that";
        }

        return kind is (int)SignatureTypeCode.ByReference or (int)SignatureTypeCode.TypedReference && (Has(FieldAttributes.Static) || !IsRefStruct(type)) ? "is a reference outside of a ref struct" : null;
    }

    private static string? WrongMethod(Shape type, MethodDefinition method)
    {
        bool Has(MethodAttributes flag) => (method.Attributes & flag) != 0;
        var (name, hasBody, isInterface) = (type.Md.GetString(method.Name), method.RelativeVirtualAddress != 0, type.IsInterface);
        var isImport = (type.Definition.Attributes & TypeAttributes.Import) != 0;
        // A place in the table of a COM interface without a method (code:IsVtblGapName).
        if (isInterface && isImport && Has(MethodAttributes.RTSpecialName) && !hasBody && Gap().IsMatch(name))
        {
            return null;
        }

        var signature = type.Md.GetBlobReader(method.Signature);
        var header = signature.ReadSignatureHeader();
        var parameters = method.GetGenericParameters().Count;
        var isVariable = header.CallingConvention == SignatureCallingConvention.VarArgs;
        if ((method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.MemberAccessMask || (header.RawValue & ~(int)(SignatureAttributes.Generic | SignatureAttributes.Instance)) is not (0 or (int)SignatureCallingConvention.VarArgs)
            || header.IsGeneric != (parameters > 0) || (isVariable && (parameters > 0 || !type.Parts.IsEmpty)) || !IsSignature(type, type.Md.GetBlobReader(method.Signature), parameters))
        {
            return "has an access, a signature or type parameters that do not go together";
        }

        if (header.IsInstance == Has(MethodAttributes.Static))
        {
            return header.IsInstance ? "is static against its signature" : "is not static against its signature";
        }

        if (Has(MethodAttributes.Abstract) && (!type.IsAbstract || hasBody || !Has(MethodAttributes.Virtual)))
        {
            return "is abstract and has a body, is not virtual or is in a class that is not abstract";
        }

        if (Has(MethodAttributes.Virtual) && (Has(MethodAttributes.PinvokeImpl) || (Has(MethodAttributes.Static) && !isInterface)))
        {
            return "is virtual and also static or native";
        }

        var isInitializer = name == Initializer;
        if (Has(MethodAttributes.RTSpecialName) != (isInitializer || name == Constructor))
        {
            return "has the name of a constructor or the mark of one, but not both";
        }

        if (Has(MethodAttributes.RTSpecialName) && (Has(MethodAttributes.Virtual) || Has(MethodAttributes.Static) != isInitializer || parameters > 0 || (signature.ReadCompressedInteger() != 0 && isInitializer)
            || signature.ReadSignatureTypeCode() != SignatureTypeCode.Void || (isInterface && !isInitializer)))
        {
            return "is a constructor with the flags or the signature of another method";
        }

        if (Has(MethodAttributes.PinvokeImpl) && (hasBody || !Has(MethodAttributes.Static)))
        {
            return "is marked as native and has a body or an object";
        }

        // Import: a type of COM has no code of its own.
        return hasBody && isImport ? "has a body in a type of COM" : null;
    }

    /// <summary>Where a type stands in a signature: as an entry or type argument, behind a <c>&amp;</c> or without one, or as a result or behind a <c>*</c>.</summary>
    [Flags]
    private enum Written
    {
        Plain = 0,
        Reference = 1,
        Void = 2,
    }

    /// <summary>Whether the bytes are the signature of a method and nothing else (ECMA-335 II.23.2.1).</summary>
    private static bool IsSignature(Shape type, BlobReader signature, int ofMethod) => IsSignature(type, ref signature, ofMethod, ofMethod) && signature.RemainingBytes == 0;

    /// <param name="own">How many type parameters the signature has to name.</param>
    private static bool IsSignature(Shape type, ref BlobReader signature, int ofMethod, int own)
    {
        if (signature.RemainingBytes == 0 || (signature.ReadSignatureHeader().IsGeneric ? Number(ref signature) : 0) != own || Number(ref signature) is var count && count < 0 || !IsWritten(type, ref signature, ofMethod, Written.Reference | Written.Void))
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            if (!IsWritten(type, ref signature, ofMethod, Written.Reference))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a type comes next, as <c>validateOneArg</c> reads it. A sentinel, a pinned variable and the marks of the runtime itself are none.</summary>
    private static bool IsWritten(Shape type, ref BlobReader signature, int ofMethod, Written place)
    {
        var code = Number(ref signature);
        while (code is (int)SignatureTypeCode.RequiredModifier or (int)SignatureTypeCode.OptionalModifier)
        {
            if (!IsNamed(type, ref signature, canBeWritten: true))
            {
                return false;
            }

            code = Number(ref signature);
        }

        switch (code)
        {
            case (int)SignatureTypeCode.Void:
                return (place & Written.Void) != 0;
            case (>= (int)SignatureTypeCode.Boolean and <= (int)SignatureTypeCode.String) or (int)SignatureTypeCode.IntPtr or (int)SignatureTypeCode.UIntPtr or (int)SignatureTypeCode.Object:
                return true;
            case (int)SignatureTypeCode.TypedReference:
                return (place & Written.Reference) != 0;
            case (int)SignatureTypeCode.ByReference:
                return (place & Written.Reference) != 0 && IsWritten(type, ref signature, ofMethod, Written.Plain);
            case (int)SignatureTypeCode.Pointer:
                return IsWritten(type, ref signature, ofMethod, Written.Void);
            case (int)SignatureTypeCode.SZArray:
                return IsWritten(type, ref signature, ofMethod, Written.Plain);
            case (int)SignatureTypeKind.Class or (int)SignatureTypeKind.ValueType:
                return IsNamed(type, ref signature, canBeWritten: false);
            case (int)SignatureTypeCode.GenericTypeParameter:
                return Number(ref signature) is var ofType && ofType >= 0 && ofType < type.Parts.Length;
            case (int)SignatureTypeCode.GenericMethodParameter:
                return Number(ref signature) is var inMethod && inMethod >= 0 && inMethod < ofMethod;
            case (int)SignatureTypeCode.FunctionPointer:
                // Managed, one of the four old conventions of native code, or that with the convention in the result.
                var convention = signature;
                return signature.RemainingBytes > 0 && convention.ReadByte() is <= (byte)SignatureCallingConvention.FastCall or (byte)SignatureCallingConvention.Unmanaged && IsSignature(type, ref signature, ofMethod, own: 0);
            case (int)SignatureTypeCode.Array:
                // The number of dimensions, then the known sizes and the known first indices.
                return IsWritten(type, ref signature, ofMethod, Written.Plain) && Number(ref signature) is > 0 and var dimensions && AreNumbers(ref signature, dimensions) && AreNumbers(ref signature, dimensions);
            case (int)SignatureTypeCode.GenericTypeInstance:
                var isKnown = Number(ref signature) is (int)SignatureTypeKind.Class or (int)SignatureTypeKind.ValueType && IsNamed(type, ref signature, canBeWritten: false);
                var arguments = isKnown ? Number(ref signature) : 0;
                for (var i = 0; i < arguments; i++)
                {
                    if (!IsWritten(type, ref signature, ofMethod, Written.Plain))
                    {
                        return false;
                    }
                }

                return arguments > 0;
            default:
                return false;
        }
    }

    private static bool AreNumbers(ref BlobReader signature, int most)
    {
        var count = Number(ref signature);
        for (var i = 0; i < count && i < most; i++)
        {
            if (Number(ref signature) < 0)
            {
                return false;
            }
        }

        return count >= 0 && count <= most;
    }

    /// <summary>Whether the token of a type comes next that the assembly has a row for.</summary>
    private static bool IsNamed(Shape type, ref BlobReader signature, bool canBeWritten)
    {
        var token = Number(ref signature);
        var table = (token & 3) switch { 0 => TableIndex.TypeDef, 1 => TableIndex.TypeRef, _ => TableIndex.TypeSpec };
        return token > 3 && (token & 3) != 3 && (canBeWritten || table != TableIndex.TypeSpec) && token >> 2 <= type.Md.GetTableRowCount(table);
    }

    /// <summary>The next number; -1 if there is none.</summary>
    private static int Number(ref BlobReader signature) => signature.TryReadCompressedInteger(out var number) ? number : -1;

    [GeneratedRegex(@"^_VtblGap[0-9]{0,4}(_[0-9]{1,4})?\z")]
    private static partial Regex Gap();
}
