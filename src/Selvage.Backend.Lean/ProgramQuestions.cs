namespace Selvage.Backend.Lean;

/// <summary>
/// Whether a set, a list or a dictionary has a key, and the value a dictionary has for it (ADR-62). The model knows one thing about the answer: the same object says the same about the same key. What
/// <c>Contains</c>, <c>ContainsKey</c> and the indexer do around the question is IL here (sources of the runtime: Dictionary.cs, HashSet.cs and List.cs).
/// </summary>
public static class ProgramQuestions
{
    public const string Set = "System.Collections.Generic.HashSet`1";
    public const string ReadOnlySet = "System.Collections.Generic.IReadOnlySet`1";
    public const string Dictionary = "System.Collections.Generic.Dictionary`2";
    public const string ReadOnlyDictionary = "System.Collections.Generic.IReadOnlyDictionary`2";

    /// <summary>What a field of a clause can be, besides a list.</summary>
    public static readonly string[] Types = [Set, ReadOnlySet, Dictionary, ReadOnlyDictionary];

    /// <summary>What asks an object whether it has a key: not 0 if so.</summary>
    public static ProgramExternal Has { get; } = Asking(0, "has");

    /// <summary>What asks a dictionary for the value of a key.</summary>
    public static ProgramExternal Kept { get; } = Asking(1, "value");

    /// <summary>The exception of a dictionary for a key that is null.</summary>
    public static ProgramExternal NoKey { get; } = new(SyntheticTokens.Exceptions + 6, ExternalKind.Exception, [], null, "System.ArgumentNullException::.ctor") { Exception = "argumentNull" };

    /// <summary>The exception of the indexer for a key that is missing. The model does not name it.</summary>
    public static ProgramExternal Missing { get; } = new(SyntheticTokens.Exceptions + 7, ExternalKind.Exception, [], null, "System.Collections.Generic.KeyNotFoundException::.ctor") { Exception = "other" };

    [Verify]
    public static bool IsInterface(string type)
    {
        Spec.Ensures((bool r) => r == (type == "System.Collections.Generic.IReadOnlySet`1" || type == "System.Collections.Generic.IReadOnlyDictionary`2"));

        return type is ReadOnlySet or ReadOnlyDictionary;
    }

    [Verify]
    public static bool IsDictionary(string type)
    {
        Spec.Ensures((bool r) => r == (type == "System.Collections.Generic.Dictionary`2" || type == "System.Collections.Generic.IReadOnlyDictionary`2"));

        return type is Dictionary or ReadOnlyDictionary;
    }

    /// <summary>A key the model has a number for: an integer, a bool, a character, an enum or a string.</summary>
    [Verify]
    public static bool IsKey(ProgramKind kind)
    {
        Spec.Ensures((bool r) => r == ((kind.Shape >= ProgramShape.Bool && kind.Shape <= ProgramShape.UInt64) || (kind.Shape == ProgramShape.Reference && kind.Class == ProgramStrings.Class)));

        return kind.Shape == ProgramShape.Bool || kind.IsInteger || (kind.Shape == ProgramShape.Reference && kind.Class == ProgramStrings.Class);
    }

    /// <summary>A value of a dictionary the model describes.</summary>
    [Verify]
    public static bool IsValue(ProgramKind kind)
    {
        Spec.Ensures((bool r) => r == (kind.Shape == ProgramShape.Int32 || kind.Shape == ProgramShape.Int64));

        return kind.Shape is ProgramShape.Int32 or ProgramShape.Int64;
    }

    /// <summary>A set or a dictionary as a signature writes it. An enum is the integer behind it.</summary>
    public static string Name(string type, IEnumerable<ProgramKind> arguments)
        => $"{type}<{string.Join(',', arguments.Select(a => a.Shape == ProgramShape.Reference ? ProgramStrings.Name : a.Shape == ProgramShape.Bool ? "System.Boolean" : "System." + a.Shape))}>";

    /// <summary><c>Contains</c> and <c>ContainsKey</c>. For null a dictionary throws. What a set or a list says about it is not known, and the model stops.</summary>
    public static ProgramMethod Contains(int token, ProgramKind self, ProgramKind key, bool dictionary, string name)
        // ldarg.0, the key, call, ldc.i4.0, conv.i8, cgt.un, ret
        => Described(token, self, key, ProgramKind.Bool, name, [.. Null(key, dictionary), 0x02, .. Number(key), 0x28, .. Bytes(Has.Token), 0x16, 0x6A, 0xFE, 0x03, 0x2A]);

    /// <summary>The indexer of a dictionary, reading.</summary>
    public static ProgramMethod Item(int token, ProgramKind self, ProgramKind key, ProgramKind value, string name)
        => Described(token, self, key, value, name,
        [
            // ldarg.0, the key, call, ldc.i4.0, conv.i8, bne.un.s over (newobj, throw)
            .. Null(key, true), 0x02, .. Number(key), 0x28, .. Bytes(Has.Token), 0x16, 0x6A, 0x33, 0x06, 0x73, .. Bytes(Missing.Token), 0x7A,
            // ldarg.0, the key, call, conv.i4 for a value of 32 bits, ret
            0x02, .. Number(key), 0x28, .. Bytes(Kept.Token), .. value.IsWide ? Array.Empty<byte>() : [0x69], 0x2A,
        ]);

    /// <summary>
    /// <c>GetValueOrDefault</c> of <c>CollectionExtensions</c>, with and without a value for a key that is missing (sources of the runtime: CollectionExtensions.cs). It refuses null in the place of the
    /// dictionary itself, and then does what <c>TryGetValue</c> does.
    /// </summary>
    public static ProgramMethod OrDefault(int token, ProgramKind self, ProgramKind key, ProgramKind value, bool given, string name)
    {
        // ldarg.2, ret or ldc.i4.0, conv.i8 for a value of 64 bits, ret
        byte[] other = given ? [0x04, 0x2A] : value.IsWide ? [0x16, 0x6A, 0x2A] : [0x16, 0x2A];
        return Described(token, self, key, value, name,
        [
            // ldarg.0, brtrue.s over (newobj, throw)
            0x02, 0x2D, 0x06, 0x73, .. Bytes(NoKey.Token), 0x7A, .. Null(key, true),
            // ldarg.0, the key, call, ldc.i4.0, conv.i8, bne.un.s over the other value
            0x02, .. Number(key), 0x28, .. Bytes(Has.Token), 0x16, 0x6A, 0x33, (byte)other.Length, .. other,
            0x02, .. Number(key), 0x28, .. Bytes(Kept.Token), .. value.IsWide ? Array.Empty<byte>() : [0x69], 0x2A,
        ]) with
        { IsStatic = true, Parameters = given ? [self, key, value] : [self, key] };
    }

    /// <summary>
    /// The code with <c>TryGetValue</c> as one instruction that names the local variable whose address stands directly before it, as <c>markTries</c> in
    /// <c>proofs/Selvage/Program/Decode.lean</c> has it. Any other address stays, and is refused later.
    /// </summary>
    public static ProgramCode Resolve(ProgramCode code, IReadOnlyList<ProgramKind> locals, IReadOnlyDictionary<int, ProgramExternal> externals)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(locals);
        ArgumentNullException.ThrowIfNull(externals);
        bool Asks(ProgramInstruction i) => i.Op == ProgramOp.Callvirt && externals.TryGetValue((int)i.Operand, out var external) && external.Kind == ExternalKind.TryGet;
        if (!code.Instructions.Any(Asks))
        {
            return code;
        }

        var jumped = ProgramAddresses.Jumped(code);
        var result = code.Instructions.ToList();
        for (var at = 0; at + 1 < result.Count; at++)
        {
            var (address, call) = (result[at], result[at + 1]);
            if (address.Op == ProgramOp.Ldloca && Asks(call) && !jumped.Contains(call.Offset)
                && address.Operand < locals.Count && locals[(int)address.Operand].Shape == externals[(int)call.Operand].Returns!.Value.Shape)
            {
                result[at] = address with { Op = ProgramOp.Core, Core = CilOp.Nop, Operand = 0 };
                result[at + 1] = call with { Op = ProgramOp.TryGet, Operand = address.Operand, Called = (int)call.Operand };
            }
        }

        return code with { Instructions = result };
    }

    // ldarg.1, brtrue.s over (newobj, throw) or (ldstr, throw)
    private static byte[] Null(ProgramKind key, bool dictionary)
        => key.Shape != ProgramShape.Reference ? [] : [0x03, 0x2D, 0x06, .. dictionary ? [(byte)0x73, .. Bytes(NoKey.Token)] : (byte[])[0x72, .. Bytes(ProgramStrings.Unknown)], 0x7A];

    private static byte[] Number(ProgramKind key) => key.Shape == ProgramShape.Reference ? [0x03, 0x7B, .. Bytes(ProgramStrings.Field)] : [0x03, 0x6A];

    private static ProgramExternal Asking(int question, string name)
        => new(SyntheticTokens.Questions + question, ExternalKind.Ask, [ProgramKind.Object, ProgramKind.Int64], ProgramKind.Int64, $"[key]::{name}") { Index = question };

    private static byte[] Bytes(int token) => BitConverter.GetBytes(token);

    private static ProgramMethod Described(int token, ProgramKind self, ProgramKind key, ProgramKind returns, string name, byte[] il)
    {
        byte[] body = [(byte)(il.Length << 2 | 2), .. il];
        // Only a method of string looks into the object of a text.
        return new(token, key.Shape == ProgramShape.Reference ? ProgramStrings.Class : 0, false, false, [self, key], returns, 0, [], body, ProgramStrings.Resolve(ProgramDecoder.Decode(body, false).Code!), name);
    }
}
