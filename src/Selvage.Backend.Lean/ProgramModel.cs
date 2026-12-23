namespace Selvage.Backend.Lean;

/// <summary>What the model of programs distinguishes about the type of a slot, as <c>Selvage.Program.Kind</c> does.</summary>
public enum ProgramShape
{
    Bool,
    Int32,
    Int64,
    SByte,
    Byte,
    Int16,
    UInt16,
    UInt32,
    UInt64,

    /// <summary>A reference; <see cref="ProgramKind.Class"/> names its class where the assembly defines it.</summary>
    Reference,

    /// <summary>A one-dimensional array; <see cref="ProgramKind.Element"/> is the type of its entries.</summary>
    Array,

    /// <summary>A <c>System.Collections.Generic.List</c>; <see cref="ProgramKind.Element"/> is the type of its entries.</summary>
    List,

    /// <summary>A type the model does not describe. Such a value is never read or written.</summary>
    Other,
}

/// <summary>The type of a parameter, local variable, field or result.</summary>
public readonly record struct ProgramKind(ProgramShape Shape, int Class = 0, ProgramShape Entries = default)
{
    public static ProgramKind Bool => new(ProgramShape.Bool);
    public static ProgramKind Int32 => new(ProgramShape.Int32);
    public static ProgramKind Int64 => new(ProgramShape.Int64);

    /// <summary>The integer kind with this type name in a signature, or null.</summary>
    public static ProgramKind? Integer(string? clrName)
        => Enum.TryParse<ProgramShape>(clrName?.Replace("System.", "", StringComparison.Ordinal), out var shape) && new ProgramKind(shape).IsInteger ? new ProgramKind(shape) : null;

    public bool IsInteger => Shape is ProgramShape.Int32 or ProgramShape.Int64 or (>= ProgramShape.SByte and <= ProgramShape.UInt64);

    /// <summary>Whether the value takes 64 bits.</summary>
    public bool IsWide => Shape is ProgramShape.Int64 or ProgramShape.UInt64;
    public static ProgramKind Other => new(ProgramShape.Other);

    /// <summary>A reference to an object of any class.</summary>
    public static ProgramKind Object => new(ProgramShape.Reference);

    /// <summary>A reference to an object of this class of the assembly.</summary>
    public static ProgramKind Of(int token) => new(ProgramShape.Reference, token);

    /// <summary>An array of <paramref name="element"/>, which is no array itself.</summary>
    public static ProgramKind ArrayOf(ProgramKind element) => new(ProgramShape.Array, element.Class, element.Shape);

    /// <summary>A list of <paramref name="element"/>, which is neither an array nor a list itself.</summary>
    public static ProgramKind ListOf(ProgramKind element) => new(ProgramShape.List, element.Class, element.Shape);

    /// <summary>The type of the entries of an array or a list.</summary>
    public ProgramKind Element => new(Entries, Class);
}

/// <summary>An instance field that the program or its contract uses.</summary>
public sealed record ProgramField(int Token, int Owner, ProgramKind Kind, string Name);

/// <summary>A class of the assembly with itself and the classes of the assembly it derives from.</summary>
public sealed record ProgramClass(int Token, IReadOnlyList<int> Bases, bool IsSealed, string Name);

/// <summary>A method of the program with its unchanged body and the decoded instructions.</summary>
public sealed record ProgramMethod(int Token, int Owner, bool IsStatic, bool IsVirtual, IReadOnlyList<ProgramKind> Parameters, ProgramKind? Returns,
    int LocalsToken, IReadOnlyList<ProgramKind> Locals, byte[] Body, ProgramCode Code, string Name);

public enum ExternalKind
{
    /// <summary><c>System.Object::.ctor</c>.</summary>
    ObjectInit,

    /// <summary>The constructor of a delegate type.</summary>
    DelegateNew,

    /// <summary><c>Invoke</c> of a delegate type; the parameters do not contain the delegate.</summary>
    DelegateInvoke,

    /// <summary><c>List.Count</c> (ADR-14).</summary>
    ListCount,

    /// <summary>Reading an entry of a <c>List</c>.</summary>
    ListItem,

    /// <summary><c>EqualityComparer.Create</c> from a delegate.</summary>
    ComparerNew,

    /// <summary><c>Enumerable.SequenceEqual</c> with a comparer.</summary>
    SequenceEqual,
    ReverseInts,
    IteratorEqual,
    /// <summary>The constructor of an exception of .NET (<see cref="ProgramExternal.Exception"/>) that takes references only.</summary>
    Exception,

    /// <summary>Any other method outside the assembly. It is known by its types only and is never run by the model.</summary>
    Opaque,
}

public sealed record ProgramExternal(int Token, ExternalKind Kind, IReadOnlyList<ProgramKind> Parameters, ProgramKind? Returns, string Name)
{
    /// <summary>For <see cref="ExternalKind.Exception"/> the name in <c>Selvage.Program.Exn</c>.</summary>
    public string? Exception { get; init; }

    /// <summary>Whether the method is known by its types alone. It is admitted only where nothing but a throw can follow.</summary>
    public bool OnlyBeforeThrow => Kind is ExternalKind.Opaque or ExternalKind.Exception;
}

/// <summary>A static field in which the C# compiler keeps a delegate (<see cref="Method"/>) or the object it is called on (<see cref="Class"/>).</summary>
public sealed record ProgramStatic(int Token, int Method, bool Bound, int Class, string Name);

/// <summary>For objects of the class, a call of the virtual method runs the target.</summary>
public sealed record ProgramOverride(int Class, int Method, int Target);

/// <summary>A method together with everything it can reach, as <c>Selvage.Program.Image</c> describes it.</summary>
public sealed record ProgramImage(int Entry, IReadOnlyList<ProgramMethod> Methods, IReadOnlyList<ProgramExternal> Externals, IReadOnlyList<ProgramField> Fields,
    IReadOnlyList<ProgramClass> Classes, IReadOnlyList<ProgramOverride> Overrides, IReadOnlyList<ProgramStatic> Statics);

/// <summary>The instructions that only the model of programs has; <see cref="Core"/> stands for one of <see cref="CilOp"/>.</summary>
public enum ProgramOp
{
    Core,
    Starg,
    Ldloc,
    Stloc,
    Ldnull,
    Ldstr,
    Neg,
    Not,

    /// <summary>Division and remainder of two integers of the same width.</summary>
    Num,

    /// <summary>Unsigned arithmetic that throws on overflow.</summary>
    NumOvf,

    /// <summary>The distance of a shift is an <c>int32</c>.</summary>
    Shift,

    /// <summary>A conversion; the fixed operand says whether the result takes 64 bits.</summary>
    Conv,

    /// <summary><c>conv.i4</c>, the only conversion the model knows for the length of an array.</summary>
    ConvI4,

    /// <summary>The same, throwing where the number does not fit.</summary>
    ConvOvf,
    CgtUn,
    CltUn,
    BgeUn,
    BgtUn,
    BleUn,
    BltUn,
    Switch,
    Ldfld,
    Stfld,
    Ldsfld,
    Stsfld,
    Newobj,
    Call,
    Callvirt,
    Ldftn,
    Throw,
    Ldlen,
    LdelemI4,
    LdelemI8,
    LdelemRef,
}

/// <summary>One instruction. The operand is an index, a constant, a branch target or a metadata token; a <c>switch</c> has targets instead.</summary>
public sealed record ProgramInstruction(int Offset, ProgramOp Op, CilOp Core, long Operand, IReadOnlyList<int> Targets, int Next);

public sealed record ProgramCode(int MaxStack, IReadOnlyList<ProgramInstruction> Instructions);
