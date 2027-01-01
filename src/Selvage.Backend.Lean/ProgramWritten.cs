namespace Selvage.Backend.Lean;

/// <summary>
/// The text of an <c>int</c> or a <c>long</c> with the invariant culture and that of an enum of the assembly (ADR-64, ADR-71). The model makes the decimal text of a number itself; an enum is a method in IL here that compares the value with
/// each constant and otherwise writes the number, as <c>Enum.ToString</c> does for an enum without <c>[Flags]</c> (sources of the runtime: Number.Formatting.cs and Enum.cs).
/// </summary>
public static class ProgramWritten
{
    /// <summary>What writes the number of a value without a name.</summary>
    public static ProgramExternal Number { get; } = Decimal(SyntheticTokens.Strings + 5, false);

    /// <summary>The first token of a name. The assembly has no literal of its own there, or the program is refused.</summary>
    public const int FirstName = SyntheticTokens.Literals + 0x800000;

    /// <param name="wide">Whether it is the text of a <c>long</c>.</param>
    public static ProgramExternal Decimal(int token, bool wide)
        => new(token, ExternalKind.IntText, [wide ? ProgramKind.Int64 : ProgramKind.Int32], ProgramKind.Of(ProgramStrings.Class), wide ? "System.Int64::ToString" : "System.Int32::ToString");

    /// <summary>What <c>ToString</c> of the enum does. The method has the token of the type.</summary>
    /// <param name="names">The value of each constant and the token of the literal with its name.</param>
    public static ProgramMethod Method(int type, ProgramKind kind, IReadOnlyList<(int Value, int Name)> names, string name)
    {
        ArgumentNullException.ThrowIfNull(names);
        // ldarg.0, ldc.i4, bne.un.s over (ldstr, ret); at the end ldarg.0, call, ret
        byte[] il = [.. names.SelectMany(n => (byte[])[0x02, 0x20, .. Bytes(n.Value), 0x33, 0x06, 0x72, .. Bytes(n.Name), 0x2A]), 0x02, 0x28, .. Bytes(Number.Token), 0x2A];
        byte[] body = il.Length < 64 ? [(byte)(il.Length << 2 | 2), .. il] : [0x13, 0x30, 8, 0, .. Bytes(il.Length), 0, 0, 0, 0, .. il];
        return new(type, 0, true, false, [kind], ProgramKind.Of(ProgramStrings.Class), 0, [], body, ProgramStrings.Resolve(ProgramDecoder.Decode(body, false).Code!), $"{name}::ToString") { PathsOfACall = names.Count + 1 };
    }

    /// <summary>
    /// The code with the value in place of the address where its text is asked for, as <c>markNames</c> in <c>proofs/Selvage/Program/Decode.lean</c> does it. Lean does the same again. What is left of
    /// these calls has no meaning in the model (<see cref="Left"/>).
    /// </summary>
    public static ProgramCode Resolve(ProgramCode code, IReadOnlyDictionary<int, ProgramExternal> externals)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(externals);
        bool Is(ProgramInstruction i, ProgramOp op, ExternalKind kind) => i.Op == op && externals.TryGetValue((int)i.Operand, out var external) && external.Kind == kind;
        if (!code.Instructions.Any(i => i.Op == ProgramOp.Constrained || Is(i, ProgramOp.Call, ExternalKind.Invariant)))
        {
            return code;
        }

        var jumped = ProgramAddresses.Jumped(code);
        var result = code.Instructions.ToList();
        for (var at = 0; at + 2 < result.Count; at++)
        {
            var (address, between, call) = (result[at], result[at + 1], result[at + 2]);
            var number = Is(between, ProgramOp.Call, ExternalKind.Invariant) && Is(call, ProgramOp.Call, ExternalKind.IntText);
            if (address.Op is ProgramOp.Ldarga or ProgramOp.Ldloca or ProgramOp.Ldflda && !jumped.Contains(between.Offset) && !jumped.Contains(call.Offset)
                && (number || (between.Op == ProgramOp.Constrained && Is(call, ProgramOp.Callvirt, ExternalKind.NameOf))))
            {
                result[at] = ProgramAddresses.Read(address);
                result[at + 1] = between with { Op = ProgramOp.Core, Core = CilOp.Nop, Operand = 0 };
                result[at + 2] = number ? call : call with { Op = ProgramOp.Call, Operand = between.Operand };
                at += 2;
            }
        }

        return code with { Instructions = result };
    }

    /// <summary>A call that <see cref="Resolve"/> has left as it was, or null.</summary>
    public static ProgramInstruction? Left(ProgramCode before, ProgramCode after, IReadOnlyDictionary<int, ProgramExternal> externals)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(externals);
        var kept = before.Instructions.Zip(after.Instructions).Where(i => i.First == i.Second).Select(i => i.First.Offset).ToHashSet();
        return after.Instructions.Where((i, at) => i.Op == ProgramOp.Constrained || (i.Op is ProgramOp.Call or ProgramOp.Callvirt && externals.TryGetValue((int)i.Operand, out var external)
            && (external.Kind is ExternalKind.Invariant or ExternalKind.NameOf || (external.Kind == ExternalKind.IntText && (at == 0 || kept.Contains(after.Instructions[at - 1].Offset)))))).FirstOrDefault();
    }

    private static byte[] Bytes(int token) => BitConverter.GetBytes(token);
}
