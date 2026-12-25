namespace Selvage.Backend.Lean;

/// <summary>From where a member can be used within its assembly.</summary>
public enum AccessScope
{
    /// <summary>From everywhere in the assembly.</summary>
    Assembly,

    /// <summary>From its type, the types derived from it and those nested in one of them.</summary>
    Derived,

    /// <summary>From its type and those nested in it.</summary>
    Type,
}

/// <summary>
/// What the attributes of types, fields and methods say (ECMA-335 II.23.1.15, II.23.1.5 and II.23.1.10), as decisions over plain numbers. Both
/// extractors use them; each is proven in the build (ADR-16). The rules name the bits by the numbers of the standard, the code by the names of .NET.
/// </summary>
public static class MetadataFlags
{
    /// <summary>The access a field or a method gives; its bits mean the same for both. Family-and-assembly is no more than family within one assembly.</summary>
    [Verify]
    public static AccessScope OfMember(int attributes)
    {
        Spec.Ensures((AccessScope r) => (r == AccessScope.Type) == ((attributes & 7) == 1));
        Spec.Ensures((AccessScope r) => (r == AccessScope.Derived) == ((attributes & 7) == 2 || (attributes & 7) == 4));
        Spec.Ensures((AccessScope r) => r >= AccessScope.Assembly && r <= AccessScope.Type);

        return (attributes & (int)MethodAttributes.MemberAccessMask) switch
        {
            (int)MethodAttributes.Private => AccessScope.Type,
            (int)MethodAttributes.Family or (int)MethodAttributes.FamANDAssem => AccessScope.Derived,
            _ => AccessScope.Assembly,
        };
    }

    /// <summary>The access a nested type gives. Its bits have other values than those of a member.</summary>
    [Verify]
    public static AccessScope OfNestedType(int attributes)
    {
        Spec.Ensures((AccessScope r) => (r == AccessScope.Type) == ((attributes & 7) == 3));
        Spec.Ensures((AccessScope r) => (r == AccessScope.Derived) == ((attributes & 7) == 4 || (attributes & 7) == 6));
        Spec.Ensures((AccessScope r) => r >= AccessScope.Assembly && r <= AccessScope.Type);

        return (attributes & (int)TypeAttributes.VisibilityMask) switch
        {
            (int)TypeAttributes.NestedPrivate => AccessScope.Type,
            (int)TypeAttributes.NestedFamily or (int)TypeAttributes.NestedFamANDAssem => AccessScope.Derived,
            _ => AccessScope.Assembly,
        };
    }

    /// <summary>Whether a type can use what the scope guards.</summary>
    /// <param name="same">Whether it is the type that declares it.</param>
    /// <param name="derives">Whether it derives from that type.</param>
    [Verify]
    public static bool Reaches(AccessScope scope, bool same, bool derives)
    {
        Spec.Requires(scope >= AccessScope.Assembly && scope <= AccessScope.Type);
        Spec.Ensures((bool r) => !r == (!same && (scope == AccessScope.Type || (scope == AccessScope.Derived && !derives))));

        return same || scope switch
        {
            AccessScope.Assembly => true,
            AccessScope.Derived => derives,
            _ => false,
        };
    }

    /// <summary>Whether the operand of the instruction names a field or a method, so that the access to it counts.</summary>
    [Verify]
    public static bool UsesMember(ProgramOp op)
    {
        // The enum lists those of fields and methods in a row; only the address of a field stands elsewhere.
        Spec.Ensures((bool r) => r == ((op >= ProgramOp.Ldfld && op <= ProgramOp.Ldftn) || op == ProgramOp.Ldflda));

        return op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj or ProgramOp.Ldftn or ProgramOp.Ldfld or ProgramOp.Ldflda or ProgramOp.Stfld or ProgramOp.Ldsfld or ProgramOp.Stsfld;
    }

    /// <summary>
    /// Whether the initializer of a type, if it has one, can run before a method of the type. That of the module always does; that of any other
    /// type does unless the type is marked <c>beforefieldinit</c>, because then only an access to a static field runs it.
    /// </summary>
    [Verify]
    public static bool InitializesFirst(int typeAttributes, bool isModule)
    {
        Spec.Ensures((bool r) => !r == (!isModule && (typeAttributes & 1_048_576) == 1_048_576));

        return isModule || (typeAttributes & (int)TypeAttributes.BeforeFieldInit) == 0;
    }

    /// <summary>
    /// Whether every field of the type has bytes of its own: automatic or sequential layout. With an explicit layout two fields can share their bytes, and with the
    /// extended layout of .NET 11 (both bits), which ECMA-335 does not know, all of them can (<c>CUnion</c>); the model knows neither.
    /// </summary>
    [Verify]
    public static bool HasPlainLayout(int typeAttributes)
    {
        Spec.Ensures((bool r) => r == ((typeAttributes & 16) == 0));

        return (typeAttributes & (int)TypeAttributes.LayoutMask) is (int)TypeAttributes.AutoLayout or (int)TypeAttributes.SequentialLayout;
    }

    /// <summary>Whether a call of the method can run an override: it is a virtual instance method, not final, and its class not sealed.</summary>
    [Verify]
    public static bool IsOverridable(int methodAttributes, bool isSealed)
    {
        Spec.Ensures((bool r) => r == (!isSealed && (methodAttributes & 64) != 0 && (methodAttributes & 32) == 0 && (methodAttributes & 16) == 0));

        return (methodAttributes & (int)(MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.Static)) == (int)MethodAttributes.Virtual && !isSealed;
    }

    /// <summary>Whether the method is public and virtual, as one that implements a method of an interface has to be.</summary>
    [Verify]
    public static bool IsPublicVirtual(int methodAttributes)
    {
        Spec.Ensures((bool r) => r == ((methodAttributes & 7) == 6 && (methodAttributes & 64) != 0));

        return (methodAttributes & (int)(MethodAttributes.Virtual | MethodAttributes.MemberAccessMask)) == (int)(MethodAttributes.Virtual | MethodAttributes.Public);
    }

    /// <summary>Whether every object has the field for itself. The instructions for such a field take a static one too and ignore the object, those for a static field take only that.</summary>
    [Verify]
    public static bool IsInstanceField(int fieldAttributes)
    {
        Spec.Ensures((bool r) => r == ((fieldAttributes & 16) == 0));

        return (fieldAttributes & (int)FieldAttributes.Static) == 0;
    }

    /// <summary>Whether nothing but the static constructor gives the field its value: it is static and readonly, and no data of the file lies behind it.</summary>
    [Verify]
    public static bool IsStaticReadonly(int fieldAttributes)
    {
        Spec.Ensures((bool r) => r == ((fieldAttributes & 16) != 0 && (fieldAttributes & 32) != 0 && (fieldAttributes & 256) == 0));

        const int fixedValue = (int)(FieldAttributes.Static | FieldAttributes.InitOnly);
        return (fieldAttributes & (fixedValue | (int)FieldAttributes.HasFieldRVA)) == fixedValue;
    }
}
