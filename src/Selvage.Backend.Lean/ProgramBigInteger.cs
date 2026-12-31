namespace Selvage.Backend.Lean;

/// <summary>
/// The members of <c>System.Numerics.BigInteger</c> whose meaning the model states itself (ADR-36), read in the sources of the runtime. They are
/// told apart by name and complete signature, because C# has many of the same name: a comparison with <c>ulong</c> is not one with <c>long</c>.
/// </summary>
public static class ProgramBigInteger
{
    public const string Name = "System.Numerics.BigInteger";

    /// <summary>What <c>initobj</c> leaves, as <c>Zero</c> gives it.</summary>
    public const string Zero = ".const 0";

    private static readonly ProgramKind Big = new(ProgramShape.BigInteger);

    /// <summary>
    /// The member as <c>Selvage.Program.BigOp</c>, with its parameters and its result; null for one that is not described.
    /// </summary>
    /// <param name="name">Its name in the metadata.</param>
    /// <param name="isInstance">Whether it is called on a value.</param>
    /// <param name="returns">The type of the result.</param>
    /// <param name="parameters">The declared parameters.</param>
    public static ProgramExternal? Member(string name, bool isInstance, ProgramShape returns, IReadOnlyList<ProgramShape> parameters)
    {
        var operation = (name, isInstance, returns, parameters) switch
        {
            ("get_Zero", false, ProgramShape.BigInteger, []) => Zero,
            ("get_One", false, ProgramShape.BigInteger, []) => ".const 1",
            ("op_Implicit", false, ProgramShape.BigInteger, [ProgramShape.Int32]) => ".ofInt false",
            ("op_Implicit", false, ProgramShape.BigInteger, [ProgramShape.Int64]) => ".ofInt true",
            ("op_Explicit", false, ProgramShape.Int32, [ProgramShape.BigInteger]) => ".toInt false",
            ("op_Explicit", false, ProgramShape.Int64, [ProgramShape.BigInteger]) => ".toInt true",
            ("op_UnaryNegation", false, ProgramShape.BigInteger, [ProgramShape.BigInteger]) => ".neg",
            ("op_Addition", false, ProgramShape.BigInteger, [ProgramShape.BigInteger, ProgramShape.BigInteger]) => ".add",
            ("op_Subtraction", false, ProgramShape.BigInteger, [ProgramShape.BigInteger, ProgramShape.BigInteger]) => ".sub",
            ("op_Multiply", false, ProgramShape.BigInteger, [ProgramShape.BigInteger, ProgramShape.BigInteger]) => ".mul",
            ("get_IsZero", true, ProgramShape.Bool, []) => ".is 0",
            ("get_IsOne", true, ProgramShape.Bool, []) => ".is 1",
            (_, false, ProgramShape.Bool, [ProgramShape.BigInteger, ProgramShape.BigInteger] or [ProgramShape.BigInteger, ProgramShape.Int64] or [ProgramShape.Int64, ProgramShape.BigInteger])
                when Comparison(name) is { } comparison => $".compare .{comparison} {ProgramText.Flag(parameters[0] == ProgramShape.Int64)} {ProgramText.Flag(parameters[1] == ProgramShape.Int64)}",
            _ => null,
        };
        return operation is null ? null
            : new(0, ExternalKind.BigInteger, [.. isInstance ? [Big] : Array.Empty<ProgramKind>(), .. parameters.Select(p => new ProgramKind(p))], new ProgramKind(returns), $"{Name}::{name}") { Operation = operation };
    }

    /// <summary><c>initobj</c> for the type: the zero, under the token of the type.</summary>
    public static ProgramExternal Empty(int type) => new(type, ExternalKind.BigInteger, [], Big, Name + "::initobj") { Operation = Zero };

    /// <summary>The condition an operator asks for, or null for any other member.</summary>
    internal static string? Comparison(string name) => name switch
    {
        "op_Equality" => "eq",
        "op_Inequality" => "ne",
        "op_LessThan" => "lt",
        "op_LessThanOrEqual" => "le",
        "op_GreaterThan" => "gt",
        "op_GreaterThanOrEqual" => "ge",
        _ => null,
    };
}
