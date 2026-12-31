namespace Selvage.Backend.Lean;

/// <summary>
/// The members of <c>System.Decimal</c> whose meaning the model states itself (ADR-48), read in the sources of the runtime and told apart by name and complete
/// signature. A value is the whole number of units of 10^-28.
/// </summary>
public static class ProgramDecimal
{
    public const string Name = "System.Decimal";

    /// <summary>What <c>initobj</c> leaves, as <c>Zero</c> gives it.</summary>
    public const string Zero = ".decConst 0";

    private const string One = "10000000000000000000000000000";

    private static readonly ProgramKind Kind = new(ProgramShape.Decimal);

    /// <summary>
    /// The method as <c>Selvage.Program.BigOp</c>, with its parameters and its result; null for one that is not described.
    /// </summary>
    /// <param name="name">Its name in the metadata.</param>
    /// <param name="isInstance">Whether it is called on a value.</param>
    /// <param name="returns">The type of the result, null for none.</param>
    /// <param name="parameters">The declared parameters.</param>
    public static ProgramExternal? Member(string name, bool isInstance, ProgramShape? returns, IReadOnlyList<ProgramShape> parameters)
    {
        var operation = (name, isInstance, returns, parameters) switch
        {
            ("op_Implicit", false, ProgramShape.Decimal, [ProgramShape.Int32]) => ".decOf false",
            ("op_Implicit", false, ProgramShape.Decimal, [ProgramShape.Int64]) => ".decOf true",
            (".ctor", true, null, [ProgramShape.Int32]) => ".decNew false false",
            (".ctor", true, null, [ProgramShape.Int64]) => ".decNew true false",
            (".ctor", true, null, [ProgramShape.UInt32]) => ".decNew false true",
            (".ctor", true, null, [ProgramShape.UInt64]) => ".decNew true true",
            (".ctor", true, null, [ProgramShape.Int32, ProgramShape.Int32, ProgramShape.Int32, ProgramShape.Bool, ProgramShape.Byte]) => ".decParts",
            ("op_UnaryNegation", false, ProgramShape.Decimal, [ProgramShape.Decimal]) => ".decNeg",
            ("op_Addition", false, ProgramShape.Decimal, [ProgramShape.Decimal, ProgramShape.Decimal]) => ".decAdd",
            ("op_Subtraction", false, ProgramShape.Decimal, [ProgramShape.Decimal, ProgramShape.Decimal]) => ".decSub",
            (_, false, ProgramShape.Bool, [ProgramShape.Decimal, ProgramShape.Decimal]) when ProgramBigInteger.Comparison(name) is { } comparison => $".decCompare .{comparison}",
            _ => null,
        };
        return operation is null ? null : new(0, ExternalKind.Decimal, [.. parameters.Select(p => new ProgramKind(p))], Kind with { Shape = returns ?? ProgramShape.Decimal }, $"{Name}::{name}") { Operation = operation };
    }

    /// <summary>A static field with a constant; null for one that is not described. C# loads these three for the constants 0, 1 and -1.</summary>
    public static ProgramExternal? Field(int token, string name) => name switch
    {
        "Zero" => Constant(token, name, Zero),
        "One" => Constant(token, name, $".decConst {One}"),
        "MinusOne" => Constant(token, name, $".decConst (-{One})"),
        _ => null,
    };

    /// <summary><c>initobj</c> for the type: the zero, under the token of the type.</summary>
    public static ProgramExternal Empty(int type) => Constant(type, "initobj", Zero);

    /// <summary>Whether it is a constructor.</summary>
    [Verify]
    public static bool Makes(ProgramExternal member)
    {
        Spec.Requires(member != null);
        Spec.Ensures((bool r) => r == (member.Kind == ExternalKind.Decimal && member.Name == "System.Decimal::.ctor"));

        return member.Kind == ExternalKind.Decimal && member.Name == Name + "::.ctor";
    }

    private static ProgramExternal Constant(int token, string name, string operation) => new(token, ExternalKind.Decimal, [], Kind, $"{Name}::{name}") { Operation = operation };
}
