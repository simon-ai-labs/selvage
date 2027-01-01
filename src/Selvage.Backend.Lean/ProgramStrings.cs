namespace Selvage.Backend.Lean;

/// <summary>
/// The class that stands for <c>string</c> in the model (ADR-21). A string is a reference to an object that nothing changes and that holds a number (<c>IrText.Number</c>) and a length, the
/// same ones for the same text. The class and its methods are not in the assembly; their tokens are of tables that metadata does not have.
/// </summary>
public static class ProgramStrings
{
    public const string Name = "System.String";
    public const int Class = SyntheticTokens.Strings + 1;
    public const int Field = SyntheticTokens.Strings + 2;
    private const int Constructor = SyntheticTokens.Strings + 3;

    /// <summary>A literal that no table explains. The model stops there, so a proof has to show that it is not reached.</summary>
    public const int Unknown = SyntheticTokens.Literals;

    private const int LengthField = SyntheticTokens.Strings + 4;
    private const int Characters = SyntheticTokens.Strings + 0x10000;

    /// <summary>The constructor of <c>IndexOutOfRangeException</c> that reading a character calls.</summary>
    public const int NoCharacter = SyntheticTokens.Exceptions + 2;

    /// <summary>The highest index at which a character is described.</summary>
    public const int MaxIndex = 255;

    /// <summary>The index of the last character of a text; the one before it has the next index, and so on (ADR-60). No index from the start is this high.</summary>
    public const int FromTheEnd = 0x1000;

    /// <summary>The longest text a <c>StartsWith</c> or <c>EndsWith</c> is described for.</summary>
    public const int MaxSought = 256;

    /// <summary>Only the lower 31 bits of the field are the length, whatever it holds.</summary>
    private const int LengthMask = int.MaxValue;

    public const string LengthName = $"{Name}::get_Length";
    public const string CharacterName = $"{Name}::get_Chars";
    public const string StartName = $"{Name}::StartsWith";
    public const string EndName = $"{Name}::EndsWith";

    public static FieldName Value { get; } = new(Name, "value");

    public static FieldName Length { get; } = new(Name, "length");

    private static readonly ProgramKind Number = new(ProgramShape.BigInteger);

    public static ProgramField Content { get; } = new(Field, Class, Number, $"{Name}::value");

    public static ProgramField Measure { get; } = new(LengthField, Class, ProgramKind.Int32, $"{Name}::length");

    /// <summary>The method for the character at an index. The first one stands in the number of the text. Any other one counts for a text no literal of the program names, and the model says only that it depends on the text.</summary>
    public static ProgramExternal Character(int index)
        => new(Characters + index, ExternalKind.Character, [Number], new ProgramKind(ProgramShape.UInt16), $"{Name}::character {index.ToString(CultureInfo.InvariantCulture)}") { Index = index };

    /// <summary>The number of a text as a constant (ADR-71). No instruction loads one of that size, so the described methods call it.</summary>
    /// <param name="at">The position among the texts of the program, which gives the token.</param>
    public static ProgramExternal Constant(int at, BigInteger number)
        => new(SyntheticTokens.Numbers + at + 1, ExternalKind.TextNumber, [], Number, $"{Name}::number") { Operation = $".const {number.ToString(CultureInfo.InvariantCulture)}" };

    /// <summary>Whether two numbers of texts are the same.</summary>
    public static ProgramExternal Same { get; } = new(SyntheticTokens.Strings + 6, ExternalKind.TextNumber, [Number, Number], ProgramKind.Bool, $"{Name}::same number") { Operation = ".compare .eq false false" };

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
    public static ProgramMethod Made { get; } = Described(Constructor, false, [Number, ProgramKind.Int32], null, ".ctor", [0x02, 0x03, 0x7D, .. Bytes(Field), 0x02, 0x04, 0x7D, .. Bytes(LengthField), 0x2A]);

    /// <summary>The method that stands for a literal: it makes a string with the number of the text and its length.</summary>
    /// <param name="number">The token of its <see cref="Constant"/>.</param>
    public static ProgramMethod Literal(int token, int number, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Described(token, true, [], ProgramKind.Of(Class), "a literal", [0x28, .. Bytes(number), 0x20, .. Bytes(text.Length), 0x73, .. Bytes(Constructor), 0x2A]);
    }

    /// <summary>The number of the argument and that of a text, and the call that says whether they are the same.</summary>
    /// <param name="number">The token of its <see cref="Constant"/>.</param>
    private static byte[] IsNumber(byte argument, int number) => [argument, 0x7B, .. Bytes(Field), 0x28, .. Bytes(number), 0x28, .. Bytes(Same.Token)];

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
            0x02, 0x7B, .. Bytes(Field), 0x03, 0x7B, .. Bytes(Field), 0x28, .. Bytes(Same.Token), .. equal ? Array.Empty<byte>() : [0x16, 0xFE, 0x01], 0x2A,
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
    /// What <c>get_Chars</c> does at the indices the program names: the exception behind the end, the first character as <see cref="Character"/> reads it, any other one for the literals of the
    /// program as it is and for every other text what <see cref="Character"/> says. At another index the model stops.
    /// </summary>
    /// <param name="literals">The texts by the token of their <see cref="Constant"/>.</param>
    public static ProgramMethod Read(int token, IEnumerable<int> indices, IReadOnlyDictionary<int, string> literals)
    {
        ArgumentNullException.ThrowIfNull(indices);
        ArgumentNullException.ThrowIfNull(literals);
        var il = new List<byte>();
        foreach (var index in indices)
        {
            // the length, ldc index, bgt.s over (newobj, throw)
            List<byte> read = [.. LengthOf(0x02), 0x20, .. Bytes(index), 0x30, 0x06, 0x73, .. Bytes(NoCharacter), 0x7A];
            foreach (var (number, text) in literals.Where(l => index > 0 && l.Value.Length > index).OrderBy(l => l.Key))
            {
                // the same number, brfalse.s over (the character, ret)
                read.AddRange([.. IsNumber(0x02, number), 0x2C, 0x06, 0x20, .. Bytes(text[index]), 0x2A]);
            }

            read.AddRange([0x02, 0x7B, .. Bytes(Field), 0x28, .. Bytes(Characters + index), 0x2A]);

            // ldarg.1, ldc index, bne.un over all of it
            il.AddRange([0x03, 0x20, .. Bytes(index), 0x40, .. Bytes(read.Count), .. read]);
        }

        return Described(token, false, [ProgramKind.Int32], new ProgramKind(ProgramShape.UInt16), "get_Chars", [.. il, 0x72, .. Bytes(Unknown), 0x7A]);
    }

    /// <summary>Whether a method looks for a character or a text, compared by its code units, at the start or at the end of a string (ADR-60); null for any other method.</summary>
    public static ProgramSearch? Search(string name, bool isStatic, IReadOnlyList<ProgramKind> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (isStatic || name is not ("StartsWith" or "EndsWith"))
        {
            return null;
        }

        return parameters switch
        {
            [{ Shape: ProgramShape.UInt16 }] => new(name == "EndsWith", false),
            // Another method of these names takes a bool and a CultureInfo behind the text. StringComparison is the one value type.
            [var text, var chosen] when text == ProgramKind.Of(Class) && chosen == ProgramKind.Other => new(name == "EndsWith", true),
            _ => null,
        };
    }

    /// <summary>
    /// What <c>StartsWith</c> and <c>EndsWith</c> do (String.Comparison.cs of the runtime) for the texts the program looks for. A text looked for is longer than the string, or it is as long and the
    /// same one, or its characters are those of the string: for the literals of the program as they are, for every other text what <see cref="Character"/> says. For another text or another
    /// comparison the model stops.
    /// </summary>
    /// <param name="literals">The texts by the token of their <see cref="Constant"/>.</param>
    public static ProgramMethod Sought(int token, ProgramSearch search, IEnumerable<string> sought, IReadOnlyDictionary<int, string> literals)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(sought);
        ArgumentNullException.ThrowIfNull(literals);
        const byte Yes = 0x17, No = 0x16;
        byte[] Contents(byte argument) => [argument, 0x7B, .. Bytes(Field)];

        // Each step answers or goes on behind itself: a comparison that jumps over (the answer, ret).
        // the length, ldc, bge.s over (false, ret)
        byte[] Shorter(int than) => [.. LengthOf(0x02), 0x20, .. Bytes(than), 0x2F, 0x02, No, 0x2A];
        // the length, ldc, bne.un.s over (the answer, ret)
        byte[] AsLong(int length, byte[] answer) => [.. LengthOf(0x02), 0x20, .. Bytes(length), 0x33, (byte)(answer.Length + 1), .. answer, 0x2A];
        // the same number, brfalse.s over (the answer, ret)
        byte[] Is(int number, byte[] answer) => [.. IsNumber(0x02, number), 0x2C, (byte)(answer.Length + 1), .. answer, 0x2A];
        byte[] Place(int index) => [.. Contents(0x02), 0x28, .. Bytes(Characters + index)];
        byte[] stop = [0x72, .. Bytes(Unknown), 0x7A];
        var others = literals.OrderBy(l => l.Key);
        string method = search.AtEnd ? "EndsWith" : "StartsWith";
        if (!search.OfText)
        {
            // ldarg.1, ceq
            byte[] IsGiven(byte[] character) => [.. character, 0x03, 0xFE, 0x01];
            return Described(token, false, [new ProgramKind(ProgramShape.UInt16)], ProgramKind.Bool, method, search.AtEnd
                ? [.. Shorter(1), .. AsLong(1, IsGiven(Place(0))), .. others.Where(l => l.Value.Length > 1).SelectMany(l => Is(l.Key, IsGiven([0x20, .. Bytes(l.Value[^1])]))), .. IsGiven(Place(FromTheEnd)), 0x2A]
                : [.. Shorter(1), .. IsGiven(Place(0)), 0x2A]);
        }

        // ldarg.2, ldc.i4.4 (Ordinal), beq.s over the stop; ldarg.1, brtrue.s over the stop
        List<byte> il = [0x04, 0x1A, 0x2E, (byte)stop.Length, .. stop, 0x03, 0x2D, (byte)stop.Length, .. stop];
        var paths = 0;
        foreach (var text in sought)
        {
            var number = literals.First(l => l.Value == text).Key;
            List<byte> found = [];
            // The two at the front that stop, the length, the whole text, each character and the last answer; and each known text.
            var ways = 5 + text.Length;
            if (text.Length > 0)
            {
                // Two texts of one length are the same if their numbers are.
                found.AddRange([.. Shorter(text.Length), .. AsLong(text.Length, IsNumber(0x02, number))]);
                foreach (var (other, known) in others.Where(l => l.Value.Length > text.Length))
                {
                    ways++;
                    found.AddRange(Is(other, [(search.AtEnd ? known.EndsWith(text, StringComparison.Ordinal) : known.StartsWith(text, StringComparison.Ordinal)) ? Yes : No]));
                }

                for (var at = 0; at < text.Length; at++)
                {
                    // the character, ldc, beq.s over (false, ret)
                    found.AddRange([.. Place(search.AtEnd ? FromTheEnd + at : at), 0x20, .. Bytes(search.AtEnd ? text[^(at + 1)] : text[at]), 0x2E, 0x02, No, 0x2A]);
                }
            }

            paths = Math.Max(paths, ways);
            found.AddRange([Yes, 0x2A]);
            // the number of the text looked for, brfalse over all of it
            il.AddRange([.. IsNumber(0x03, number), 0x39, .. Bytes(found.Count), .. found]);
        }

        return Described(token, false, [ProgramKind.Of(Class), ProgramKind.Int32], ProgramKind.Bool, method, [.. il, .. stop]) with { PathsOfACall = paths };
    }

    /// <summary>The characters that <see cref="Sought"/> reads.</summary>
    public static IEnumerable<ProgramExternal> SoughtCharacters(ProgramSearch search, IEnumerable<string> sought)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(sought);
        var length = search.OfText ? sought.Select(t => t.Length).DefaultIfEmpty().Max() : 1;
        return Enumerable.Range(search.AtEnd ? FromTheEnd : 0, length).Concat(search is { AtEnd: true, OfText: false } ? [0] : Array.Empty<int>()).Select(Character);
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

/// <summary>A search at the start or at the end of a string, for a text or for a character.</summary>
public sealed record ProgramSearch(bool AtEnd, bool OfText);
