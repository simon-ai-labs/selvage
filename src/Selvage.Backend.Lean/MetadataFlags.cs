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
    // .NET has marked the names of these two as obsolete, together with its old serializers.
    private const int Serializable = 0x2000;
    private const int NotSerialized = 0x80;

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

    /// <summary>
    /// The flags of a class or struct the model does not know, 0 for none. Known is a flag that changes nothing about what the IL does, or that the extractors look at themselves. Whether the
    /// runtime loads a type whose known flags contradict each other or the rest of the metadata is another question (<c>ReferencedAssemblies.RequireFlags</c>). A number of several bits without a meaning is named only if no other flag is unknown;
    /// the same holds for fields and methods.
    /// </summary>
    /// <remarks>
    /// ECMA-335 II.23.1.15. Looked at elsewhere: the visibility (0x7, of which every value has a meaning), <c>SequentialLayout</c> (0x8), <c>Abstract</c> (0x80), <c>Sealed</c> (0x100) and
    /// <c>BeforeFieldInit</c> (0x100000). Without an effect: <c>SpecialName</c> (0x400) is for compilers, <c>Serializable</c> (0x2000) for serializers, <c>UnicodeClass</c> (0x10000) and <c>AutoClass</c>
    /// (0x20000) say how native code gets strings. The two together (<c>CustomFormatClass</c>) have no meaning in the standard, and the runtime does not load every type with them.
    /// </remarks>
    [Verify]
    public static int UnknownOfType(int attributes)
    {
        Spec.Ensures((int r) => (r == 0) == ((attributes & ~1_254_799) == 0 && (attributes & 196_608) != 196_608));
        Spec.Ensures((int r) => (r & ~196_608) == (attributes & ~1_254_799));
        Spec.Ensures((int r) => (r & 196_608) == 0 || r == 196_608);

        const int known = (int)(TypeAttributes.VisibilityMask | TypeAttributes.SequentialLayout | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.SpecialName | TypeAttributes.UnicodeClass
            | TypeAttributes.AutoClass | TypeAttributes.BeforeFieldInit) | Serializable;
        var unknown = attributes & ~known;
        if (unknown != 0)
        {
            return unknown;
        }

        return (attributes & (int)TypeAttributes.StringFormatMask) == (int)TypeAttributes.CustomFormatClass ? (int)TypeAttributes.CustomFormatClass : 0;
    }

    /// <summary>The flags of a field of an object the model does not know, 0 for none. A static field has <c>Static</c> besides, which is not known here.</summary>
    /// <remarks>
    /// ECMA-335 II.23.1.5. Looked at elsewhere: the access (0x7), whose value 7 has no meaning. Without an effect: <c>InitOnly</c> (0x20) for a field of an object, because the model lets no value depend on it and
    /// only compilers and verifiers ask for it, <c>NotSerialized</c> (0x80) is for serializers, <c>SpecialName</c> (0x200) for compilers, <c>HasFieldMarshal</c> (0x1000) says how native code gets the field.
    /// </remarks>
    [Verify]
    public static int UnknownOfField(int attributes)
    {
        Spec.Ensures((int r) => (r == 0) == ((attributes & ~4_775) == 0 && (attributes & 7) != 7));
        Spec.Ensures((int r) => (r & ~7) == (attributes & ~4_775));
        Spec.Ensures((int r) => (r & 7) == 0 || r == 7);

        const int known = (int)(FieldAttributes.FieldAccessMask | FieldAttributes.InitOnly | FieldAttributes.SpecialName | FieldAttributes.HasFieldMarshal) | NotSerialized;
        var unknown = attributes & ~known;
        if (unknown != 0)
        {
            return unknown;
        }

        return (attributes & (int)FieldAttributes.FieldAccessMask) == (int)FieldAttributes.FieldAccessMask ? (int)FieldAttributes.FieldAccessMask : 0;
    }

    /// <summary>
    /// The flags that a field nobody uses can have besides those of a field of an object. The runtime reads it together with its type, so an unknown flag counts there as well: only a constant is <c>Literal</c> and
    /// <c>HasDefault</c>, only data in the file is <c>HasFieldRVA</c>, only the number of an enum is <c>RTSpecialName</c>, and only a field of an object is not <c>Static</c>.
    /// </summary>
    /// <param name="isConstant">Whether the metadata has a value for the field.</param>
    /// <param name="hasData">Whether it says where in the file its data lies.</param>
    [Verify]
    public static int MoreOfField(bool isStatic, bool isConstant, bool hasData, bool ofEnum)
    {
        Spec.Ensures((int r) => isStatic || (r == 1024) == ofEnum);
        Spec.Ensures((int r) => isStatic || ofEnum || r == 0);
        Spec.Ensures((int r) => !isStatic || !isConstant || r == 32_848);
        Spec.Ensures((int r) => !isStatic || isConstant || (r == 272) == hasData);
        Spec.Ensures((int r) => !isStatic || isConstant || hasData || r == 16);

        if (!isStatic)
        {
            return ofEnum ? (int)FieldAttributes.RTSpecialName : 0;
        }

        return isConstant ? (int)(FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault)
            : hasData ? (int)(FieldAttributes.Static | FieldAttributes.HasFieldRVA) : (int)FieldAttributes.Static;
    }

    /// <summary>The flags of a method the model does not know, 0 for none. For the implementation flags, a word of their own, see <see cref="MethodFormat.RunsOnlyItsIl"/> and <see cref="UnknownOfImplementation"/>.</summary>
    /// <remarks>
    /// ECMA-335 II.23.1.10. Looked at elsewhere: the access (0x7), whose value 7 has no meaning, <c>Static</c> (0x10), <c>Final</c> (0x20), <c>Virtual</c> (0x40), <c>NewSlot</c> (0x100) and <c>Abstract</c> (0x400).
    /// Without an effect on a call: <c>HideBySig</c> (0x80) and <c>SpecialName</c> (0x800) are for compilers, <c>CheckAccessOnOverride</c> (0x200) decides who can override the method, not what an override does,
    /// <c>RTSpecialName</c> (0x1000) marks a constructor; where the runtime runs one of itself, <c>Straight</c> asks for it.
    /// </remarks>
    [Verify]
    public static int UnknownOfMethod(int attributes)
    {
        Spec.Ensures((int r) => (r == 0) == ((attributes & ~8_183) == 0 && (attributes & 7) != 7));
        Spec.Ensures((int r) => (r & ~7) == (attributes & ~8_183));
        Spec.Ensures((int r) => (r & 7) == 0 || r == 7);

        const int known = (int)(MethodAttributes.MemberAccessMask | MethodAttributes.Static | MethodAttributes.Final | MethodAttributes.Virtual | MethodAttributes.HideBySig | MethodAttributes.NewSlot
            | MethodAttributes.CheckAccessOnOverride | MethodAttributes.Abstract | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName);
        var unknown = attributes & ~known;
        if (unknown != 0)
        {
            return unknown;
        }

        return (attributes & (int)MethodAttributes.MemberAccessMask) == (int)MethodAttributes.MemberAccessMask ? (int)MethodAttributes.MemberAccessMask : 0;
    }

    /// <summary>The implementation flags with which the runtime does not load the type of a method nobody calls, or that are not known, 0 for none. One that is called has to be <see cref="MethodFormat.RunsOnlyItsIl"/>.</summary>
    /// <remarks>
    /// ECMA-335 II.23.1.11. Known are <c>NoInlining</c> (0x8), <c>ForwardRef</c> (0x10), <c>Synchronized</c> (0x20) in a class, <c>NoOptimization</c> (0x40), <c>PreserveSig</c> (0x80), <c>AggressiveInlining</c> (0x100),
    /// <c>AggressiveOptimization</c> (0x200), and <c>Async</c> (0x2000) of .NET 11 at a method that returns a task. All others are for methods of .NET itself, or for code that is no IL; the methods of a delegate type are
    /// <c>Runtime</c> (3) and nothing else. For one of those the result has every bit in which the flags differ from that, so also one that is missing: 3 for a method without any flag.
    /// </remarks>
    [Verify]
    public static int UnknownOfImplementation(int implementation, bool ofDelegate, bool ofValue, bool returnsTask)
    {
        Spec.Ensures((int r) => !ofDelegate || (r ^ 3) == implementation);
        Spec.Ensures((int r) => ofDelegate || (r & ~8_224) == (implementation & ~9_208));
        Spec.Ensures((int r) => ofDelegate || ((r & 32) != 0) == (ofValue && (implementation & 32) != 0));
        Spec.Ensures((int r) => ofDelegate || ((r & 8_192) != 0) == (!returnsTask && (implementation & 8_192) != 0));

        if (ofDelegate)
        {
            return implementation ^ (int)MethodImplAttributes.Runtime;
        }

        const int known = (int)(MethodImplAttributes.NoInlining | MethodImplAttributes.ForwardRef | MethodImplAttributes.NoOptimization | MethodImplAttributes.PreserveSig | MethodImplAttributes.AggressiveInlining
            | MethodImplAttributes.AggressiveOptimization);
        var unknown = implementation & ~known;
        unknown = ofValue ? unknown : unknown & ~(int)MethodImplAttributes.Synchronized;
        return returnsTask ? unknown & ~(int)MethodImplAttributes.Async : unknown;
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

    /// <summary>Whether nothing but the static constructor gives the field its value: it is static and readonly, and of the other flags it has only those that say nothing about the value.</summary>
    [Verify]
    public static bool IsStaticReadonly(int fieldAttributes)
    {
        Spec.Ensures((bool r) => r == ((fieldAttributes & 16) != 0 && (fieldAttributes & 32) != 0 && (fieldAttributes & ~4_791) == 0));

        const int other = (int)(FieldAttributes.FieldAccessMask | FieldAttributes.SpecialName | FieldAttributes.HasFieldMarshal) | NotSerialized;
        return (fieldAttributes & ~other) == (int)(FieldAttributes.Static | FieldAttributes.InitOnly);
    }
}
