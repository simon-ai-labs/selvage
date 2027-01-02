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

    /// <summary><c>System.Numerics.BigInteger</c> (ADR-36).</summary>
    BigInteger,

    /// <summary>The builder of an interpolated text (<see cref="ProgramBuilder"/>). Only a local variable has it.</summary>
    Builder,
    Single,
    Double,

    /// <summary><c>System.Decimal</c> (ADR-48).</summary>
    Decimal,
}

/// <summary>The type of a parameter, local variable, field or result.</summary>
public readonly record struct ProgramKind(ProgramShape Shape, int Class = 0, ProgramShape Entries = default)
{
    public static ProgramKind Bool
    {
        [Verify]
        get
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Bool && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return new(ProgramShape.Bool);
        }
    }

    public static ProgramKind Int32
    {
        [Verify]
        get
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Int32 && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return new(ProgramShape.Int32);
        }
    }

    public static ProgramKind Int64
    {
        [Verify]
        get
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Int64 && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return new(ProgramShape.Int64);
        }
    }

    /// <summary>The integer kind with this type name in a signature, or null.</summary>
    public static ProgramKind? Integer(string? clrName)
        => Enum.TryParse<ProgramShape>(clrName?.Replace("System.", "", StringComparison.Ordinal), out var shape) && new ProgramKind(shape).IsInteger ? new ProgramKind(shape) : null;

    public bool IsInteger => MethodFormat.IsInteger(Shape);

    /// <summary>Whether this is a 64-bit integer.</summary>
    public bool IsWide => MethodFormat.IsWide(Shape);

    public static ProgramKind Other
    {
        [Verify]
        get
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return new(ProgramShape.Other);
        }
    }

    /// <summary>
    /// The type of the entries of an array with this one: the runtime treats <c>uint[]</c> as <c>int[]</c> and <c>ulong[]</c> as <c>long[]</c> (ECMA-335 I.8.7.1), and the
    /// model has one kind of entry for both.
    /// </summary>
    public ProgramKind ToEntry() => Shape switch { ProgramShape.UInt32 => Int32, ProgramShape.UInt64 => Int64, _ => this };

    /// <summary>
    /// The delegate type of a reference: the token of one of the assembly, a smaller number for an <c>Action</c> or a <c>Func</c>, and otherwise 0. The model does not
    /// know it, so two kinds are equal without it. Only the third pass of <see cref="ProgramPaths"/> asks for it.
    /// </summary>
    public int Delegate { get; init; }

    /// <summary>The exact type as a number of <see cref="ProgramTypes"/>, or 0. The model does not know it either; only the fourth pass of <see cref="ProgramPaths"/> asks for it.</summary>
    public int Type { get; init; }

    public bool Equals(ProgramKind other) => Shape == other.Shape && Class == other.Class && Entries == other.Entries;

    public override int GetHashCode() => HashCode.Combine(Shape, Class, Entries);

    /// <summary>A reference to an object of any class.</summary>
    public static ProgramKind Object
    {
        [Verify]
        get
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Reference && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return new(ProgramShape.Reference);
        }
    }

    /// <summary>A reference to an object of this class of the assembly.</summary>
    [Verify]
    public static ProgramKind Of(int token)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Reference && r.Class == token && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

        return new(ProgramShape.Reference, token);
    }

    /// <summary>An array of <paramref name="element"/>, which is no array itself.</summary>
    [Verify]
    public static ProgramKind ArrayOf(ProgramKind element)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Array && r.Class == element.Class && r.Entries == element.Shape && r.Delegate == 0 && r.Type == 0);

        return new(ProgramShape.Array, element.Class, element.Shape);
    }

    /// <summary>A list of <paramref name="element"/>, which is neither an array nor a list itself.</summary>
    [Verify]
    public static ProgramKind ListOf(ProgramKind element)
    {
        Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.List && r.Class == element.Class && r.Entries == element.Shape && r.Delegate == 0 && r.Type == 0);

        return new(ProgramShape.List, element.Class, element.Shape);
    }

    /// <summary>The type of the entries of an array or a list.</summary>
    public ProgramKind Element => new(Entries, Class);
}

/// <summary>
/// The classes that stand for <c>Nullable</c> in the model (ADR-20), one for every type of the value. They are not in the assembly; their tokens
/// are of tables that metadata does not have.
/// </summary>
public static class ProgramOptional
{
    /// <summary>The name of the type up to its argument, as a signature writes it.</summary>
    public const string Prefix = "System.Nullable`1<";

    /// <summary>The field that holds the value. A contract names it with the integer behind an enum.</summary>
    public const string ValueField = "value";

    private const int Classes = SyntheticTokens.OptionalClasses;
    private const int Fields = SyntheticTokens.OptionalFields;

    [Verify]
    public static int Class(ProgramShape value)
    {
        Spec.Requires(value >= ProgramShape.Bool && value <= ProgramShape.UInt64);
        Spec.Ensures((int r) => r == 0x7E000000 + (int)value);

        return Classes + (int)value;
    }

    /// <summary>No table of metadata has a number as high as this one.</summary>
    [Verify]
    public static bool IsClass(int token)
    {
        Spec.Ensures((bool r) => r == (token >= 0x7E000000));

        return token >= Classes;
    }

    /// <summary>The shape of the value a class stands for.</summary>
    [Verify]
    public static ProgramShape Value(int type)
    {
        Spec.Requires(type >= 0x7E000000);
        Spec.Ensures((ProgramShape r) => (int)r == type - 0x7E000000);

        return (ProgramShape)(type - Classes);
    }

    public static string Name(ProgramShape value) => $"{Prefix}System.{(value == ProgramShape.Bool ? "Boolean" : value.ToString())}>";

    /// <summary>The class of the value a type name stands for, or null.</summary>
    public static int? Named(string name) => Enum.GetValues<ProgramShape>().Where(HasValue).Where(s => Name(s) == name).Select(s => (int?)Class(s)).FirstOrDefault();

    /// <summary>Whether the model describes a <c>Nullable</c> of the shape.</summary>
    [Verify]
    public static bool HasValue(ProgramShape value)
    {
        Spec.Requires(value >= ProgramShape.Bool);
        Spec.Ensures((bool r) => r == (value <= ProgramShape.UInt64));

        return value == ProgramShape.Bool || MethodFormat.IsInteger(value);
    }

    public static ProgramField Field(int type) => new(Fields + (int)Value(type), type, new ProgramKind(Value(type)), $"{Name(Value(type))}::{ValueField}");

    /// <summary>
    /// What a method of <c>Nullable</c> does, as IL on the object that stands for the value (sources of the runtime, Nullable.cs); null for one that is not described.
    /// </summary>
    public static ProgramMethod? Method(int token, int type, string name, int parameters)
    {
        var value = new ProgramKind(Value(type));
        var field = BitConverter.GetBytes(Field(type).Token);
        byte[] zero = value.IsWide ? [0x16, 0x6A] : [0x16];
        ProgramMethod Described(IReadOnlyList<ProgramKind> more, ProgramKind? returns, params byte[] il)
        {
            var full = $"{Name(value.Shape)}::{name}";
            var (body, code) = DescribedCode.Of(full, il);
            return new(token, type, false, false, [ProgramKind.Of(type), .. more], returns, 0, [], body, code, full);
        }

        return (name, parameters) switch
        {
            // ldarg.0, ldnull, cgt.un, ret
            ("get_HasValue", 0) => Described([], ProgramKind.Bool, 0x02, 0x14, 0xFE, 0x03, 0x2A),
            // ldarg.0, brtrue.s over (zero, ret), ldarg.0, ldfld, ret
            ("GetValueOrDefault", 0) => Described([], value, [0x02, 0x2D, (byte)(zero.Length + 1), .. zero, 0x2A, 0x02, 0x7B, .. field, 0x2A]),
            ("GetValueOrDefault", 1) => Described([value], value, [0x02, 0x2D, 0x02, 0x03, 0x2A, 0x02, 0x7B, .. field, 0x2A]),
            // The same with newobj InvalidOperationException and throw in the first branch
            ("get_Value", 0) => Described([], value, [0x02, 0x2D, 0x06, 0x73, .. BitConverter.GetBytes(DescribedExceptions.NoValue.Token), 0x7A, 0x02, 0x7B, .. field, 0x2A]),
            // ldarg.0, ldarg.1, stfld, ret
            (".ctor", 1) => Described([value], null, [0x02, 0x03, 0x7D, .. field, 0x2A]),
            _ => null,
        };
    }
}

/// <summary>
/// The structs of the assembly (ADR-23). In the model a struct is a reference to an object that only its constructor writes to.
/// </summary>
public static class ProgramStruct
{
    /// <summary>What turns the token of a type, 0x02000000 and its row, into one of the range for the zeros. Lean adds the same (<c>zeroOf</c>).</summary>
    internal const int Zeros = SyntheticTokens.Zeros - 0x02000000;

    /// <summary>The constructor that stands for <c>initobj</c>: the row of the struct in a table that metadata does not have. Its body does nothing.</summary>
    [Verify]
    public static int Zero(int type)
    {
        Spec.Requires(type >= 0x02000000 && type <= 0x02FFFFFF);
        Spec.Ensures((int r) => r == type + 0x78000000);

        return type + Zeros;
    }

    public static ProgramMethod ZeroMethod(int type, string name)
    {
        var full = name + "::initobj";
        // Nothing but ret.
        var (body, code) = DescribedCode.Of(full, [0x2A]);
        return new(Zero(type), type, false, false, [ProgramKind.Of(type)], null, 0, [], body, code, full);
    }
}

/// <summary>An instance field that the program or its contract uses.</summary>
public sealed record ProgramField(int Token, int Owner, ProgramKind Kind, string Name);

/// <summary>A class of the assembly with itself and the classes of the assembly it derives from.</summary>
public sealed record ProgramClass(int Token, IReadOnlyList<int> Bases, bool IsSealed, string Name)
{
    /// <summary>Whether it is a struct: a value, which is never null.</summary>
    public bool IsStruct { get; init; }
}

/// <summary>A method of the program with its unchanged body and the decoded instructions.</summary>
public sealed record ProgramMethod(int Token, int Owner, bool IsStatic, bool IsVirtual, IReadOnlyList<ProgramKind> Parameters, ProgramKind? Returns,
    int LocalsToken, IReadOnlyList<ProgramKind> Locals, byte[] Body, ProgramCode Code, string Name)
{
    /// <summary>
    /// How many paths one call can take at most, for a described method whose parts are chosen by an argument that is a literal at every call. Null: all paths of its code count.
    /// It decides only whether the proof is tried (ADR-05).
    /// </summary>
    public int? PathsOfACall { get; init; }

    /// <summary>Whether it is a described member of <c>ImmutableArray</c>, which looks at the array behind the value (<see cref="ProgramImmutable"/>).</summary>
    public bool ReadsImmutable { get; init; }

    /// <summary>Whether it is a described search through an array or a list (ADR-74), whose loop Lean knows by its instructions. The loop of any other method needs a rule of its own.</summary>
    public bool IsSearch { get; init; }

    /// <summary>Whether it is described and a query of <c>Where</c> or <c>Select</c> can be its first argument (ADR-75). Into any other method none goes.</summary>
    public bool TakesQuery { get; init; }
}

/// <summary>What a member outside the assembly is to the model. A new value stands at the end: approved rules of Selvage know the others by their numbers.</summary>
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

    /// <summary><c>Monitor.Enter</c> with the variable that says whether it was entered, and <c>Monitor.Exit</c> (ADR-27).</summary>
    MonitorEnter,
    MonitorExit,

    /// <summary><c>string.Concat</c> with as many strings as it has parameters (ADR-31).</summary>
    Join,

    /// <summary><c>string.Concat</c> with an array of strings (ADR-31).</summary>
    JoinAll,

    /// <summary>The character of a text at the index <see cref="ProgramExternal.Index"/>. It is in no assembly; the described <c>get_Chars</c> calls it.</summary>
    Character,

    /// <summary>A member of <c>BigInteger</c> the model computes itself (ADR-36); <see cref="ProgramExternal.Operation"/> says which one.</summary>
    BigInteger,

    /// <summary>A member of the builder of an interpolated text (ADR-40); <see cref="ProgramExternal.Operation"/> says which one.</summary>
    Builder,

    /// <summary>A member of <c>decimal</c> the model computes itself (ADR-48); <see cref="ProgramExternal.Operation"/> says which one.</summary>
    Decimal,

    /// <summary>Reading an entry through <c>IReadOnlyList</c>: which exception an index outside ends in is not said (ADR-61).</summary>
    ReadOnlyItem,

    /// <summary>What an object answers to the question <see cref="ProgramExternal.Index"/> about a key (ADR-62). It is in no assembly; the described <c>Contains</c>, <c>ContainsKey</c> and indexer call it.</summary>
    Ask,

    /// <summary><c>TryGetValue</c> of a dictionary (ADR-62). The result here is the value it writes; <see cref="ProgramQuestions.Resolve"/> puts <see cref="ProgramOp.TryGet"/> in place of the call.</summary>
    TryGet,

    /// <summary><c>int.ToString(IFormatProvider)</c> or that of <c>long</c>, and <c>CultureInfo.InvariantCulture</c>, which counts only directly before it (ADR-64, ADR-71).</summary>
    IntText,
    Invariant,

    /// <summary><c>Object.ToString</c> on an enum of the assembly; <see cref="ProgramWritten.Resolve"/> puts the described method in its place (ADR-64).</summary>
    NameOf,

    /// <summary>The number of a text as a constant, and the comparison of two of them (ADR-71), as <see cref="ProgramExternal.Operation"/> says. It is in no assembly; the described methods of <c>string</c> call it.</summary>
    TextNumber,

    /// <summary>How many entries an array or a list has. Only the described methods of <c>Enumerable</c> ask (ADR-74).</summary>
    SequenceLength,

    /// <summary>An entry of an array or a list, for the same methods.</summary>
    SequenceItem,

    /// <summary>
    /// What <c>foreach</c> calls on a list (ADR-80): <c>GetEnumerator</c>, and on the enumerator <c>MoveNext</c>, <c>get_Current</c> and <c>Dispose</c>. <see cref="ProgramEach.Resolve"/> gives them their
    /// meaning. <see cref="ProgramExternal.Index"/> is 1 for those of <c>List</c>, whose enumerator is a struct, and 0 for those of the interfaces.
    /// </summary>
    EachStart,
    EachNext,
    EachEntry,
    EachEnd,

    /// <summary>A new array or list without entries, and one more entry at its end. Only the loop behind <c>ToArray</c> and <c>ToList</c> calls them (ADR-75).</summary>
    SequenceNew,
    SequenceAdd,
}

public sealed record ProgramExternal(int Token, ExternalKind Kind, IReadOnlyList<ProgramKind> Parameters, ProgramKind? Returns, string Name)
{
    /// <summary>For <see cref="ExternalKind.Exception"/> the name in <c>Selvage.Program.Exn</c>.</summary>
    public string? Exception { get; init; }

    /// <summary>For <see cref="ExternalKind.Character"/> the index in the text, for <see cref="ExternalKind.Ask"/> the question.</summary>
    public int Index { get; init; }

    /// <summary>
    /// For <see cref="ExternalKind.DelegateNew"/> and <see cref="ExternalKind.DelegateInvoke"/> the delegate type, as in <see cref="ProgramKind.Delegate"/>. The parameters and the
    /// result are those of its <c>Invoke</c>, for the constructor as well.
    /// </summary>
    public int Delegate { get; init; }

    /// <summary>The delegate type in the same way, as in <see cref="ProgramKind.Type"/>; for <see cref="ExternalKind.Opaque"/> the type that has the method, which a constructor makes.</summary>
    public int Type { get; init; }

    /// <summary>For <see cref="ExternalKind.BigInteger"/>, <see cref="ExternalKind.Decimal"/> and <see cref="ExternalKind.TextNumber"/> the member as <c>Selvage.Program.BigOp</c>, for <see cref="ExternalKind.Builder"/> as <c>Selvage.Program.BuilderOp</c>.</summary>
    public string? Operation { get; init; }

    /// <summary>Whether the method is known by its types alone. It is admitted only where nothing but a throw can follow.</summary>
    public bool OnlyBeforeThrow
    {
        [Verify]
        get
        {
            Spec.Ensures((bool r) => r == (Kind == ExternalKind.Opaque || Kind == ExternalKind.Exception));

            return MethodFormat.OnlyBeforeThrow(Kind);
        }
    }
}

/// <summary>
/// A static field in which the C# compiler keeps a delegate (<see cref="Method"/>), or one that always holds the same object: the one such a delegate is called on, or that of a
/// <c>static readonly</c> field (ADR-30). There <see cref="Method"/> is 0, and <see cref="Class"/> the class of the object, or 0 if nothing is known about it.
/// </summary>
public sealed record ProgramStatic(int Token, int Method, bool Bound, int Class, string Name)
{
    /// <summary>For the call of <c>Array.Empty</c> with the token (ADR-29) the type of the entries. It returns the same array every time, as a field would.</summary>
    public ProgramKind? Empty { get; init; }

    /// <summary>For a cached delegate its type, as in <see cref="ProgramKind.Delegate"/>.</summary>
    public int Delegate { get; init; }

    /// <summary>The exact type of what the field holds, as in <see cref="ProgramKind.Type"/>.</summary>
    public int Type { get; init; }
}

/// <summary>
/// A reference that an initializer puts into a field or gives to a constructor. Only <see cref="StaticFields"/> goes through that code, so the fourth pass of <see cref="ProgramPaths"/> gets what it does with the types.
/// </summary>
/// <param name="Owner">The field, or the constructor.</param>
/// <param name="At">0 for a field, otherwise the parameter; 0 is the new object.</param>
/// <param name="Type">The exact type of the value, as in <see cref="ProgramKind.Type"/>.</param>
/// <param name="Into">That of the field or the parameter.</param>
/// <param name="From">The field or the parameter from which the value was read, if it was.</param>
public sealed record ProgramPut(int Owner, int At, int Type, int Into, (int Owner, int At)? From);

/// <summary>For objects of the class, a call of the virtual method runs the target.</summary>
public sealed record ProgramOverride(int Class, int Method, int Target);

/// <summary>A method together with everything it can reach, as <c>Selvage.Program.Image</c> describes it.</summary>
public sealed record ProgramImage(int Entry, IReadOnlyList<ProgramMethod> Methods, IReadOnlyList<ProgramExternal> Externals, IReadOnlyList<ProgramField> Fields,
    IReadOnlyList<ProgramClass> Classes, IReadOnlyList<ProgramOverride> Overrides, IReadOnlyList<ProgramStatic> Statics, IReadOnlyList<int>? Cleared = null)
{
    /// <summary>The strings the program names, under the numbers that stand for them (ADR-21).</summary>
    public IReadOnlyDictionary<BigInteger, string> Texts { get; init; } = new Dictionary<BigInteger, string>();

    /// <summary>The fields with a set or a dictionary the program asks for a key, with its type as a signature writes it.</summary>
    public IReadOnlyDictionary<int, string> Keyed { get; init; } = new Dictionary<int, string>();

    /// <summary>The texts the rule names, in the same way. Lean gets both and checks that different ones have different numbers (ADR-31).</summary>
    public IReadOnlyDictionary<BigInteger, string> RuleTexts { get; init; } = new Dictionary<BigInteger, string>();
    /// <summary>
    /// What the program does before a throw and the model has no meaning for: calls of .NET that are known by their types alone, exceptions that are not thrown
    /// at once, and the use of a caught exception (ADR-12). It is about the whole program, so an open path need not come to any of it.
    /// </summary>
    public IReadOnlyList<string> Undescribed => [.. Externals.Where(e => e.Kind == ExternalKind.Opaque).Select(e => e.Name).Concat(Methods.SelectMany(m => Exceptions(m.Code))).Distinct()];

    private IEnumerable<string> Exceptions(ProgramCode code)
    {
        foreach (var (made, next) in code.Instructions.Zip(code.Instructions.Skip(1)))
        {
            if (made.Op == ProgramOp.Newobj && next.Op != ProgramOp.Throw && Externals.FirstOrDefault(e => e.Token == made.Operand) is { Exception: not null } exception)
            {
                yield return $"a new {exception.Name.Split("::")[0]} that is not thrown at once";
            }
        }

        // C# drops the exception first where a catch does not use it.
        if (code.Regions.Any(r => r.Catches is not null && code.Instructions.Any(i => i.Offset == r.Handler && i is not { Op: ProgramOp.Core, Core: CilOp.Pop })))
        {
            yield return "a caught exception that the code uses";
        }
    }

    /// <summary>The types a <c>catch</c> or a type test in an exception filter names, and the exceptions of the model that are of each (ADR-26, ADR-37).</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<string>> Caught { get; init; } = new Dictionary<int, IReadOnlyList<string>>();

    /// <summary>The numbers of the same types, as in <see cref="ProgramKind.Type"/>.</summary>
    public IReadOnlyDictionary<int, int> CaughtTypes { get; init; } = new Dictionary<int, int>();

    /// <summary>The exact types behind <see cref="ProgramKind.Type"/>.</summary>
    public ProgramTypes Types { get; init; } = new();

    /// <summary>What the initializers of the static fields put where, for the pass with the exact types.</summary>
    public IReadOnlyCollection<ProgramPut> Puts { get; init; } = [];

    /// <summary>The types <c>newarr</c> names, and what the entries of such an array are (ADR-29).</summary>
    public IReadOnlyDictionary<int, ProgramKind> Entries { get; init; } = new Dictionary<int, ProgramKind>();

    /// <summary>Whether a method of the program has a <c>catch</c>.</summary>
    public bool HasCatch => Caught.Count > 0;

    /// <summary>Whether the image describes strings.</summary>
    public bool HasTexts { get; } = Classes.Any(c => c.Token == ProgramStrings.Class);

    /// <summary>The classes that stand for a <c>Nullable</c>. IL calls their methods on an address.</summary>
    public IReadOnlyList<int> Optionals { get; } = [.. Classes.Where(c => ProgramOptional.IsClass(c.Token) || c.Token == ProgramImmutable.Class).Select(c => c.Token)];

    /// <summary>The structs. IL calls their methods on an address as well. An <c>initobj</c> names a tuple by a specification, which stands here beside the token of the tuple (<see cref="Cleared"/>).</summary>
    public IReadOnlyList<int> Structs { get; } = [.. Classes.Where(c => c.IsStruct).Select(c => c.Token), .. Cleared ?? []];
}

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
    Isinst,
    Castclass,

    /// <summary>The address of a parameter, a local variable or a field, and <c>initobj</c>. <see cref="ProgramAddresses"/> replaces them; none is left in a program.</summary>
    Ldarga,
    Ldloca,
    Ldflda,
    Initobj,

    /// <summary>The end of a <c>try</c> or a <c>catch</c>, and that of a <c>finally</c>.</summary>
    Leave,
    Endfinally,

    /// <summary>Makes a struct on the stack the address on which its method is called. It is in no assembly; <see cref="ProgramAddresses"/> puts it there.</summary>
    AsThis,

    /// <summary><c>throw;</c> in a <c>catch</c>.</summary>
    Rethrow,

    /// <summary>Throws the exception for an argument that is null. It is in no assembly; <see cref="ProgramRegions.Locks"/> puts it there.</summary>
    ThrowNull,

    /// <summary>The end of an exception filter.</summary>
    Endfilter,

    /// <summary>A type test of the exception in a filter. It is in no assembly; <see cref="ProgramFilters"/> puts it in place of <c>isinst</c>.</summary>
    CaughtIs,

    /// <summary>Creates an array (ADR-29); the operand names the type of its entries.</summary>
    Newarr,

    /// <summary>Reads an entry of another width or sign than <see cref="LdelemI4"/> and <see cref="LdelemI8"/>. The result takes 32 bits.</summary>
    Ldelem,

    /// <summary>Stores a number; the fixed operand says whether it takes 64 bits.</summary>
    Stelem,
    StelemRef,

    /// <summary>
    /// Takes the value from a variable whose new one a constructor is about to write in place. It is in no assembly; <see cref="ProgramAddresses"/> puts it there.
    /// </summary>
    Unset,

    /// <summary>The address of a local variable that builds a text. It is in no assembly; <see cref="ProgramBuilder"/> puts it in place of <see cref="Ldloca"/>.</summary>
    Place,

    /// <summary>Raw IEEE bits. The 32-bit operand is zero-extended, the 64-bit operand uses the entire word.</summary>
    LdcR4,
    LdcR8,

    /// <summary><c>TryGetValue</c> with the address of this local variable. It is in no assembly; <see cref="ProgramQuestions"/> puts it there.</summary>
    TryGet,

    /// <summary>The type on whose value the next instruction calls a virtual method (ECMA-335 III.2.1).</summary>
    Constrained,
}

/// <summary>One instruction. The operand is an index, a constant, a branch target or a metadata token; a <c>switch</c> has targets instead.</summary>
public sealed record ProgramInstruction(int Offset, ProgramOp Op, CilOp Core, long Operand, IReadOnlyList<int> Targets, int Next)
{
    /// <summary>For <see cref="ProgramOp.TryGet"/> the token of the member, whose place the local variable has taken in <see cref="Operand"/>.</summary>
    public int Called { get; init; }
}

/// <summary>The code of a method as it was read, or the reason why it lies outside the profile.</summary>
public sealed record ReadCode(ProgramCode? Code, string? Reason)
{
    /// <summary>The instruction that the reason is about, 0 for the code as a whole.</summary>
    public int Offset { get; init; }

    /// <summary>The opcode that the model does not have, if that is the reason.</summary>
    public int? Opcode { get; init; }
}

public sealed record ProgramCode(int MaxStack, IReadOnlyList<ProgramInstruction> Instructions)
{
    /// <summary>The protected regions, an inner one before the one around it.</summary>
    public IReadOnlyList<ProgramRegion> Regions { get; init; } = [];

    /// <summary>The offsets between two instructions of the assembly that <see cref="ProgramEach.Resolve"/> has filled. There the stack may be two values deeper than the header says.</summary>
    public IReadOnlySet<int> Between { get; init; } = new HashSet<int>();
}
