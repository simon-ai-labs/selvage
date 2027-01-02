namespace Selvage.Backend.Lean;

/// <summary>
/// A program without the metadata tokens of its DLL (ADR-68): every token is replaced by a number that depends on nothing but the program, also in the bytes of the bodies. A proof about it holds
/// wherever the method and its types stand in the DLL. That the bytes of the DLL are the same program is a theorem of its own in the proof file, and Lean checks it
/// (<c>proofs/Selvage/Program/Renaming.lean</c>). So nothing here is trusted: a token forgotten or given to two things costs the proof.
/// </summary>
/// <remarks>
/// A number keeps the high byte, the table of the token, because the model tells literals and rows of zeros by it, and counts the tokens of its table in the order in which the file names them.
/// </remarks>
public sealed class PortableProgram
{
    /// <summary>What turns the token of a struct into that of its zeros, as in <see cref="ProgramStruct.Zero"/>.</summary>
    private const int Zeros = ProgramStruct.Zeros;

    /// <summary>The zeros of the tuples, which an <c>initobj</c> names by a row of the specifications, 0x1B (<see cref="ProgramTuple.ZeroOf"/>). As a signed number it is below 0.</summary>
    private const int TupleZeros = unchecked(0x1B000000 + Zeros);

    private const int Table = unchecked((int)0xFF000000);

    private readonly Dictionary<int, int> _numbers = [];
    private readonly Dictionary<int, int> _rows = [];
    private readonly List<int> _order = [];

    private PortableProgram(ProgramImage image, IEnumerable<int> inBytes)
    {
        ProgramText.Section(new StringBuilder(), image, "", token =>
        {
            Name(token);
            return "";
        });
        foreach (var token in inBytes)
        {
            Name(token);
        }

        Image = image with { Methods = [.. image.Methods.Select(m => m with { Body = Renamed(m) })] };
    }

    /// <summary>The program with the bodies that the proof is about. Everything else in it still has the tokens of the DLL.</summary>
    public ProgramImage Image { get; }

    /// <summary>The program without tokens, or null if no body names a token of the DLL: then the proof file depends on none as it is (<see cref="TokenLabels"/>).</summary>
    public static PortableProgram? Of(ProgramImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var inBytes = image.Methods.SelectMany(m => Places(m).Select(at => BinaryPrimitives.ReadInt32LittleEndian(m.Body.AsSpan(at)))).Distinct().ToList();
        return inBytes.Exists(IsOfTheDll) ? new PortableProgram(image, inBytes) : null;
    }

    /// <summary>The number of a token. What the model itself numbers keeps its number.</summary>
    public int Of(int token) => _numbers.GetValueOrDefault(token, token);

    /// <summary>The same as Lean text.</summary>
    public string Text(int token) => ProgramText.Token(Of(token));

    /// <summary>
    /// The exchanges that lead from the numbers in the statement about the DLL to those here, one after the other. Lean makes a permutation of them, whatever they say.
    /// </summary>
    /// <param name="labels">The numbers of the statement about the DLL.</param>
    public IReadOnlyList<(int From, int To)> Exchanges(TokenLabels labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var exchanges = new List<(int From, int To)>();
        foreach (var token in _order)
        {
            var from = exchanges.Aggregate(labels.Of(token), (at, e) => at == e.From ? e.To : at == e.To ? e.From : at);
            if (from != Of(token))
            {
                exchanges.Add((from, Of(token)));
            }
        }

        return exchanges;
    }

    /// <summary>A row of a table of the DLL, a literal of its code or the zeros of one of its structs. The other numbers are those of the model.</summary>
    [Verify]
    internal static bool IsOfTheDll(int token)
    {
        Spec.Ensures((bool r) => r == ((token > 0 && token < 0x70000000) || (token > 0x70000000 && token < 0x70800000) || (token >= 0x7A000000 && token <= 0x7AFFFFFF) || (token >= -0x6D000000 && token < -0x6C000000)));

        return (token > 0 && token < ProgramWritten.FirstName && token != ProgramStrings.Unknown) || (token >= SyntheticTokens.Zeros && token < SyntheticTokens.Strings)
            || (token >= TupleZeros && token < TupleZeros + 0x01000000);
    }

    private void Name(int token)
    {
        if (!IsOfTheDll(token) || _numbers.ContainsKey(token))
        {
            return;
        }

        if ((token & Table) is SyntheticTokens.Zeros or TupleZeros)
        {
            var type = unchecked(token - Zeros);
            Name(type);
            _numbers[token] = unchecked(Of(type) + Zeros);
        }
        else
        {
            var table = token & Table;
            _rows[table] = _rows.GetValueOrDefault(table) + 1;
            _numbers[token] = table + _rows[table];
        }

        _order.Add(token);
    }

    private byte[] Renamed(ProgramMethod method)
    {
        byte[] body = [.. method.Body];
        foreach (var at in Places(method))
        {
            var place = body.AsSpan(at);
            BinaryPrimitives.WriteInt32LittleEndian(place, Of(BinaryPrimitives.ReadInt32LittleEndian(place)));
        }

        return body;
    }

    /// <summary>Where the body has a token: the local variables in the header, the operands, and the type of every <c>catch</c>.</summary>
    private static List<int> Places(ProgramMethod method)
    {
        var body = method.Body;
        // Read again: in the program some instructions have been replaced by what they mean. A method that only an override runs has none.
        if (ProgramDecoder.Decode(body, method.Locals.Count > 0).Code is not { } code)
        {
            return [];
        }

        var fat = !MethodFormat.IsTiny(body[0]);
        var start = fat ? MethodFormat.FatHeader : 1;
        List<int> places = [.. fat ? [8] : Array.Empty<int>(), .. code.Instructions.Where(i => HasToken(i.Op)).Select(i => start + i.Next - 4)];
        if (code.Regions.Count > 0)
        {
            var size = code.Instructions[^1].Next;
            var section = start + size + ProgramRegions.Padding(size);
            var (clause, named) = body[section] == 0x41 ? (24, 20) : (12, 8);
            places.AddRange(code.Regions.Select((r, i) => (r, i)).Where(c => c.r.Catches is not null && c.r.Filter is null).Select(c => section + 4 + (c.i * clause) + named));
        }

        return places;
    }

    /// <summary>Whether the operand of the instruction is a token.</summary>
    [Verify]
    internal static bool HasToken(ProgramOp op)
    {
        Spec.Ensures((bool r) => r == (op == ProgramOp.Call || op == ProgramOp.Callvirt || op == ProgramOp.Ldstr || op == ProgramOp.Newobj || op == ProgramOp.Castclass || op == ProgramOp.Isinst
            || op == ProgramOp.Ldfld || op == ProgramOp.Ldflda || op == ProgramOp.Stfld || op == ProgramOp.Ldsfld || op == ProgramOp.Stsfld || op == ProgramOp.Newarr || op == ProgramOp.Ldftn
            || op == ProgramOp.Initobj || op == ProgramOp.Constrained));

        return op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Ldstr or ProgramOp.Newobj or ProgramOp.Castclass or ProgramOp.Isinst
            or ProgramOp.Ldfld or ProgramOp.Ldflda or ProgramOp.Stfld or ProgramOp.Ldsfld or ProgramOp.Stsfld or ProgramOp.Newarr or ProgramOp.Ldftn or ProgramOp.Initobj or ProgramOp.Constrained;
    }
}
