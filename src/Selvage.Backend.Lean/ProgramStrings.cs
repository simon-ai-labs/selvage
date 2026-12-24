namespace Selvage.Backend.Lean;

/// <summary>
/// The class that stands for <c>string</c> in the model (ADR-21). A string is a reference to an object that nothing changes and that holds a number, the
/// same for the same text. The class and its methods are not in the assembly; their tokens are of tables that metadata does not have.
/// </summary>
public static class ProgramStrings
{
    public const string Name = "System.String";
    public const int Class = 0x7A000001;
    public const int Field = 0x7A000002;
    private const int Constructor = 0x7A000003;

    /// <summary>A literal that no table explains. The model stops there, so a proof has to show that it is not reached.</summary>
    private const int Unknown = 0x70000000;

    public static FieldName Value { get; } = new(Name, "value");

    public static ProgramField Content { get; } = new(Field, Class, ProgramKind.Int64, $"{Name}::value");

    /// <summary>What makes the object of a string with this number, for the literals.</summary>
    public static ProgramMethod Made { get; } = Described(Constructor, false, [ProgramKind.Int64], null, ".ctor", [0x02, 0x03, 0x7D, .. Bytes(Field), 0x2A]);

    /// <summary>The method that stands for a literal: it makes a string with the number of the text.</summary>
    public static ProgramMethod Literal(int token, long number)
        => Described(token, true, [], ProgramKind.Of(Class), "a literal", [0x21, .. BitConverter.GetBytes(number), 0x73, .. Bytes(Constructor), 0x2A]);

    /// <summary>
    /// What a method of <c>string</c> does, as IL on the objects that stand for the values (sources of the runtime, String.Comparison.cs and String.cs);
    /// null for one that is not described.
    /// </summary>
    /// <param name="empty">The number of the empty string.</param>
    public static ProgramMethod? Method(int token, string name, bool isStatic, IReadOnlyList<ProgramKind> parameters, long empty)
    {
        var text = ProgramKind.Of(Class);
        // The one value type another method of these names takes is StringComparison.
        var chosen = name == "Equals" && parameters.Count == (isStatic ? 3 : 2) && parameters[^1] == ProgramKind.Other;
        if (parameters.SkipLast(chosen ? 1 : 0).Any(p => p != text))
        {
            return null;
        }

        // ldarg.0, brtrue.s over (ldarg.1, ldnull, compare, ret), ldarg.1, brtrue.s over (constant, ret), compare the numbers, ret
        ProgramMethod Compared(bool equal, params byte[] before) => Described(token, isStatic, [text, .. isStatic ? [text] : Array.Empty<ProgramKind>(), .. chosen ? [ProgramKind.Int32] : Array.Empty<ProgramKind>()], ProgramKind.Bool, name,
        [
            .. before,
            0x02, 0x2D, 0x05, 0x03, 0x14, 0xFE, (byte)(equal ? 0x01 : 0x03), 0x2A,
            0x03, 0x2D, 0x02, (byte)(equal ? 0x16 : 0x17), 0x2A,
            0x02, 0x7B, .. Bytes(Field), 0x03, 0x7B, .. Bytes(Field), 0xFE, 0x01, .. equal ? Array.Empty<byte>() : [0x16, 0xFE, 0x01], 0x2A,
        ]);
        return (name, isStatic, parameters.Count) switch
        {
            ("op_Equality", true, 2) or ("Equals", true, 2) when !chosen => Compared(true),
            ("op_Inequality", true, 2) => Compared(false),
            ("Equals", false, 1) => Compared(true),
            // ldarg.2, ldc.i4.4 (Ordinal), beq.s over (ldstr, throw): what another comparison says is not known
            ("Equals", _, _) when chosen => Compared(true, [0x04, 0x1A, 0x2E, 0x06, 0x72, .. Bytes(Unknown), 0x7A]),
            // ldarg.0, brtrue.s over (true, ret), compare the number with that of the empty string, ret
            ("IsNullOrEmpty", true, 1) => Described(token, true, [text], ProgramKind.Bool, name,
                [0x02, 0x2D, 0x02, 0x17, 0x2A, 0x02, 0x7B, .. Bytes(Field), 0x21, .. BitConverter.GetBytes(empty), 0xFE, 0x01, 0x2A]),
            _ => null,
        };
    }

    /// <summary>
    /// The code with the literals as calls and with the <c>ldnull</c> directly before a comparison marked, as <c>markTexts</c> in
    /// <c>proofs/Selvage/Program/Decode.lean</c> does it. Lean does the same again.
    /// </summary>
    public static ProgramCode Resolve(ProgramCode code)
        => code with
        {
            Instructions = [.. code.Instructions.Select((i, at) => i switch
            {
                { Op: ProgramOp.Ldstr, Operand: not Unknown } => i with { Op = ProgramOp.Call },
                { Op: ProgramOp.Ldnull, Operand: 0 } when at + 1 < code.Instructions.Count && code.Instructions[at + 1] is { Op: ProgramOp.Core, Core: CilOp.Ceq } or { Op: ProgramOp.CgtUn }
                    => i with { Operand = Compared },
                _ => i,
            })],
        };

    /// <summary>The operand of a <c>ldnull</c> that a comparison directly follows.</summary>
    public const int Compared = 3;

    private static byte[] Bytes(int token) => BitConverter.GetBytes(token);

    private static ProgramMethod Described(int token, bool isStatic, ProgramKind[] parameters, ProgramKind? returns, string name, byte[] il)
    {
        byte[] body = [(byte)(il.Length << 2 | 2), .. il];
        return new(token, Class, isStatic, false, isStatic ? parameters : [ProgramKind.Of(Class), .. parameters], returns, 0, [], body, Resolve(ProgramDecoder.Decode(body, false).Code!), $"{Name}::{name}");
    }
}
