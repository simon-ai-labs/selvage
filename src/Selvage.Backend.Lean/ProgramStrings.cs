namespace Selvage.Backend.Lean;

/// <summary>
/// The class that stands for <c>string</c> in the model (ADR-21). A string is a reference to an object that nothing changes and that holds a number and a length, the
/// same ones for the same text. The class and its methods are not in the assembly; their tokens are of tables that metadata does not have.
/// </summary>
public static class ProgramStrings
{
    public const string Name = "System.String";
    public const int Class = SyntheticTokens.Strings + 1;
    public const int Field = SyntheticTokens.Strings + 2;
    private const int Constructor = SyntheticTokens.Strings + 3;

    /// <summary>A literal that no table explains. The model stops there, so a proof has to show that it is not reached.</summary>
    private const int Unknown = SyntheticTokens.Literals;

    private const int LengthField = SyntheticTokens.Strings + 4;
    private const int Characters = SyntheticTokens.Strings + 0x10000;

    /// <summary>The constructor of <c>IndexOutOfRangeException</c> that reading a character calls.</summary>
    public const int NoCharacter = SyntheticTokens.Exceptions + 2;

    /// <summary>The highest index at which a character is described.</summary>
    public const int MaxIndex = 255;

    /// <summary>Only the lower 31 bits of the field are the length, whatever it holds.</summary>
    private const int LengthMask = int.MaxValue;

    public const string LengthName = $"{Name}::get_Length";
    public const string CharacterName = $"{Name}::get_Chars";

    public static FieldName Value { get; } = new(Name, "value");

    public static FieldName Length { get; } = new(Name, "length");

    public static ProgramField Content { get; } = new(Field, Class, ProgramKind.Int64, $"{Name}::value");

    public static ProgramField Measure { get; } = new(LengthField, Class, ProgramKind.Int32, $"{Name}::length");

    /// <summary>The method for the character at an index from 1 on, which counts for a text no literal of the program names. The model says only that it depends on the text.</summary>
    public static ProgramExternal Character(int index)
        => new(Characters + index, ExternalKind.Character, [ProgramKind.Int64], new ProgramKind(ProgramShape.UInt16), $"{Name}::character {index.ToString(CultureInfo.InvariantCulture)}") { Index = index };

    /// <summary><c>string.Concat</c> with two, three or four strings or an array of them; null for any other method (ADR-31).</summary>
    public static ProgramExternal? Join(int token, string name, bool isStatic, IReadOnlyList<ProgramKind> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var text = ProgramKind.Of(Class);
        if (name != "Concat" || !isStatic)
        {
            return null;
        }

        return parameters.Count is >= 2 and <= 4 && parameters.All(p => p == text) ? new(token, ExternalKind.Join, [.. parameters], text, $"{Name}::Concat")
            : parameters is [var all] && all == ProgramKind.ArrayOf(text) ? new(token, ExternalKind.JoinAll, [all], text, $"{Name}::Concat") : null;
    }

    /// <summary>What makes the object of a string with this number and this length, for the literals.</summary>
    public static ProgramMethod Made { get; } = Described(Constructor, false, [ProgramKind.Int64, ProgramKind.Int32], null, ".ctor", [0x02, 0x03, 0x7D, .. Bytes(Field), 0x02, 0x04, 0x7D, .. Bytes(LengthField), 0x2A]);

    /// <summary>The method that stands for a literal: it makes a string with the number of the text and its length.</summary>
    public static ProgramMethod Literal(int token, long number, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Described(token, true, [], ProgramKind.Of(Class), "a literal", [0x21, .. BitConverter.GetBytes(number), 0x20, .. Bytes(text.Length), 0x73, .. Bytes(Constructor), 0x2A]);
    }

    /// <summary>The length of the argument: its field without the sign.</summary>
    private static byte[] LengthOf(byte argument) => [argument, 0x7B, .. Bytes(LengthField), 0x20, .. Bytes(LengthMask), 0x5F];

    /// <summary>
    /// What a method of <c>string</c> does, as IL on the objects that stand for the values (sources of the runtime, String.Comparison.cs and String.cs);
    /// null for one that is not described.
    /// </summary>
    public static ProgramMethod? Method(int token, string name, bool isStatic, IReadOnlyList<ProgramKind> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var text = ProgramKind.Of(Class);
        // The one value type another method of these names takes is StringComparison.
        var chosen = name == "Equals" && parameters.Count == (isStatic ? 3 : 2) && parameters[^1] == ProgramKind.Other;
        if (parameters.SkipLast(chosen ? 1 : 0).Any(p => p != text))
        {
            return null;
        }

        // ldarg.0, brtrue.s over (ldarg.1, ldnull, compare, ret), ldarg.1, brtrue.s over (constant, ret); compare the lengths, beq.s over (constant, ret);
        // the length, brtrue.s over (constant, ret); compare the numbers, ret
        ProgramMethod Compared(bool equal, params byte[] before) => Described(token, isStatic, [text, .. isStatic ? [text] : Array.Empty<ProgramKind>(), .. chosen ? [ProgramKind.Int32] : Array.Empty<ProgramKind>()], ProgramKind.Bool, name,
        [
            .. before,
            0x02, 0x2D, 0x05, 0x03, 0x14, 0xFE, (byte)(equal ? 0x01 : 0x03), 0x2A,
            0x03, 0x2D, 0x02, (byte)(equal ? 0x16 : 0x17), 0x2A,
            .. LengthOf(0x02), .. LengthOf(0x03), 0x2E, 0x02, (byte)(equal ? 0x16 : 0x17), 0x2A,
            .. LengthOf(0x02), 0x2D, 0x02, (byte)(equal ? 0x17 : 0x16), 0x2A,
            0x02, 0x7B, .. Bytes(Field), 0x03, 0x7B, .. Bytes(Field), 0xFE, 0x01, .. equal ? Array.Empty<byte>() : [0x16, 0xFE, 0x01], 0x2A,
        ]);
        return (name, isStatic, parameters.Count) switch
        {
            ("op_Equality", true, 2) or ("Equals", true, 2) when !chosen => Compared(true),
            ("op_Inequality", true, 2) => Compared(false),
            ("Equals", false, 1) => Compared(true),
            // ldarg.2, ldc.i4.4 (Ordinal), beq.s over (ldstr, throw): what another comparison says is not known
            ("Equals", _, _) when chosen => Compared(true, [0x04, 0x1A, 0x2E, 0x06, 0x72, .. Bytes(Unknown), 0x7A]),
            // ldarg.0, brtrue.s over (true, ret), compare the length with 0, ret
            ("IsNullOrEmpty", true, 1) => Described(token, true, [text], ProgramKind.Bool, name, [0x02, 0x2D, 0x02, 0x17, 0x2A, .. LengthOf(0x02), 0x16, 0xFE, 0x01, 0x2A]),
            ("get_Length", false, 0) => Described(token, false, [], ProgramKind.Int32, name, [.. LengthOf(0x02), 0x2A]),
            _ => null,
        };
    }

    /// <summary>
    /// What <c>get_Chars</c> does at the indices the program names: the exception behind the end, the first character out of the number of the text, any other one for the literals of the
    /// program as it is and for every other text what <see cref="Character"/> says. At another index the model stops.
    /// </summary>
    public static ProgramMethod Read(int token, IEnumerable<int> indices, IReadOnlyDictionary<long, string> literals)
    {
        ArgumentNullException.ThrowIfNull(indices);
        ArgumentNullException.ThrowIfNull(literals);
        var il = new List<byte>();
        foreach (var index in indices)
        {
            // the length, ldc index, bgt.s over (newobj, throw)
            List<byte> read = [.. LengthOf(0x02), 0x20, .. Bytes(index), 0x30, 0x06, 0x73, .. Bytes(NoCharacter), 0x7A];
            if (index == 0)
            {
                // the number, ldc.i4.s 48, shr.un, conv.u2, ret
                read.AddRange([0x02, 0x7B, .. Bytes(Field), 0x1F, 0x30, 0x64, 0xD1, 0x2A]);
            }
            else
            {
                foreach (var (number, text) in literals.Where(l => l.Value.Length > index).OrderBy(l => l.Key))
                {
                    // the number, ldc.i8, bne.un.s over (the character, ret)
                    read.AddRange([0x02, 0x7B, .. Bytes(Field), 0x21, .. BitConverter.GetBytes(number), 0x33, 0x06, 0x20, .. Bytes(text[index]), 0x2A]);
                }

                read.AddRange([0x02, 0x7B, .. Bytes(Field), 0x28, .. Bytes(Characters + index), 0x2A]);
            }

            // ldarg.1, ldc index, bne.un over all of it
            il.AddRange([0x03, 0x20, .. Bytes(index), 0x40, .. Bytes(read.Count), .. read]);
        }

        return Described(token, false, [ProgramKind.Int32], new ProgramKind(ProgramShape.UInt16), "get_Chars", [.. il, 0x72, .. Bytes(Unknown), 0x7A]);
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
        byte[] body = il.Length < 64 ? [(byte)(il.Length << 2 | 2), .. il] : [0x13, 0x30, 8, 0, .. Bytes(il.Length), 0, 0, 0, 0, .. il];
        return new(token, Class, isStatic, false, isStatic ? parameters : [ProgramKind.Of(Class), .. parameters], returns, 0, [], body, Resolve(ProgramDecoder.Decode(body, false).Code!), $"{Name}::{name}");
    }
}
