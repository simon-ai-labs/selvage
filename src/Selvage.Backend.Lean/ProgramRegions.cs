using System.Buffers.Binary;

namespace Selvage.Backend.Lean;

/// <summary>A <c>try</c> with a <c>finally</c> directly behind it: the offsets where the one and the other start, and where the <c>finally</c> ends.</summary>
public sealed record ProgramRegion(int Start, int Handler, int Stop);

/// <summary>
/// Protected regions (ADR-24), as <c>sections</c> and <c>inlineFinally</c> in <c>proofs/Selvage/Program/Decode.lean</c> read them. A <c>finally</c> becomes a part of the
/// ordinary code; what it does after an exception must not matter, so it may contain nothing that can throw. Lean does the same again.
/// </summary>
public static class ProgramRegions
{
    private const string Outside = "has an exception handler outside the profile: ";

    /// <summary>The bytes from the end of the code to the next multiple of four, where the sections start.</summary>
    [Verify]
    public static int Padding(int size)
    {
        Spec.Requires(size >= 0);
        Spec.Ensures((int r) => r == (size % 4 == 0 ? 0 : 4 - size % 4));

        return (4 - size % 4) % 4;
    }

    /// <summary>The length of the section at the start of <paramref name="bytes"/>; null if there is no whole one of a kind that is known.</summary>
    internal static int? Length(ReadOnlySpan<byte> bytes)
        => bytes.Length < 4 ? null : bytes[0] switch
        {
            0x01 => bytes[1],
            0x41 => (int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes) >> 8),
            _ => null,
        };

    internal static (IReadOnlyList<ProgramRegion>? Regions, string? Reason) Read(ReadOnlySpan<byte> bytes)
    {
        if (Length(bytes) != bytes.Length)
        {
            return (null, "The method has other sections than one table of exception handlers.");
        }

        var regions = new List<ProgramRegion>();
        var fat = bytes[0] == 0x41;
        for (var rest = bytes[4..]; rest.Length > 0; rest = rest[(fat ? 24 : 12)..])
        {
            if (rest.Length < (fat ? 24 : 12))
            {
                return (null, "The table of exception handlers is cut off.");
            }

            var (kind, start, size, handler, length) = fat
                ? (Number(rest), Number(rest[4..]), Number(rest[8..]), Number(rest[12..]), Number(rest[16..]))
                : (Short(rest), Short(rest[2..]), rest[4], Short(rest[5..]), rest[7]);
            if (kind != 2 || start + size != handler || size == 0 || length == 0 || handler + length > int.MaxValue)
            {
                return (null, "The method " + Outside + "only a finally is in the profile, no catch.");
            }

            regions.Add(new ProgramRegion((int)start, (int)handler, (int)(handler + length)));
        }

        return (regions, null);
    }

    private static long Number(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private static long Short(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);

    /// <summary>Puts jumps in place of <c>leave</c> and <c>endfinally</c>, or says why the model does not follow a region.</summary>
    /// <param name="self">Whether <c>this</c> is an object whenever the method runs.</param>
    public static (ProgramCode Code, string? Reason) Inline(ProgramCode code, bool self)
    {
        self = self && !code.Instructions.Any(i => i is { Op: ProgramOp.Starg or ProgramOp.Ldarga, Operand: 0 });
        var done = code.Instructions.ToList();
        for (var at = 0; at < code.Regions.Count; at++)
        {
            var region = code.Regions[at];
            if (code.Regions.Skip(at + 1).Any(r => region.Stop > r.Start && r.Stop > region.Start))
            {
                return (code, Outside + "one lies in another.");
            }

            var inTry = code.Instructions.Where(i => i.Offset >= region.Start && i.Offset < region.Handler).ToList();
            var inFinally = code.Instructions.Where(i => i.Offset >= region.Handler && i.Offset < region.Stop).ToList();
            var targets = inTry.Where(i => i.Op == ProgramOp.Leave).Select(i => (int)i.Operand).Distinct().ToList();
            if (targets is not [var target])
            {
                return (code, Outside + (targets.Count == 0 ? "the try never ends without an exception." : "the code goes on at more than one place after the finally."));
            }

            if (inTry[0].Offset != region.Start || inFinally.Count == 0 || inFinally[0].Offset != region.Handler || inFinally[^1].Next != region.Stop || (target >= region.Start && target < region.Stop)
                || !inTry.All(i => i.Op != ProgramOp.Endfinally && i is not { Op: ProgramOp.Core, Core: CilOp.Ret } && (i.Op == ProgramOp.Leave || Jumps(i).All(t => t >= region.Start && t < region.Handler)))
                || inTry[^1] is not ({ Op: ProgramOp.Leave or ProgramOp.Throw } or { Op: ProgramOp.Core, Core: CilOp.Br })
                || !code.Instructions.Except(inTry).Except(inFinally).All(i => Jumps(i).All(t => t <= region.Start || t >= region.Stop)))
            {
                return (code, Outside + "a jump leads into it or out of it.");
            }

            if (!IsQuiet(inFinally, self))
            {
                return (code, Outside + "the finally does more than to calculate without a check and to set local variables and, in the method with the rule, fields of this.");
            }

            for (var n = 0; n < done.Count; n++)
            {
                var i = done[n];
                var to = i.Op == ProgramOp.Leave && i.Offset >= region.Start && i.Offset < region.Handler ? region.Handler
                    : i.Op == ProgramOp.Endfinally && i.Offset >= region.Handler && i.Offset < region.Stop ? target : -1;
                done[n] = to < 0 ? i : i with { Op = ProgramOp.Core, Core = CilOp.Br, Operand = to };
            }
        }

        return done.Find(i => i.Op is ProgramOp.Leave or ProgramOp.Endfinally) is { } left
            ? (code, Outside + $"IL offset {left.Offset} leaves no try.")
            : (code with { Instructions = done }, null);
    }

    private static IEnumerable<int> Jumps(ProgramInstruction i)
        => i.Op == ProgramOp.Switch ? i.Targets : i.Op == ProgramOp.Leave || ProgramAddresses.IsBranch(i.Op, i.Core) ? [(int)i.Operand] : [];

    /// <summary>Whether a straight piece of code cannot throw. The stack holds which values are known to be an object: only <c>this</c>.</summary>
    private static bool IsQuiet(List<ProgramInstruction> code, bool self)
    {
        var stack = new Stack<bool>();
        foreach (var i in code.SkipLast(1))
        {
            var (takes, gives) = Moves(i.Op, i.Core);
            if (takes < 0 || stack.Count < takes)
            {
                return false;
            }

            var taken = Enumerable.Range(0, takes).Select(_ => stack.Pop()).ToList();
            if ((i.Op == ProgramOp.Ldfld && !taken[0]) || (i.Op == ProgramOp.Stfld && !taken[1]))
            {
                return false;
            }

            for (var n = 0; n < gives; n++)
            {
                stack.Push(i.Op == ProgramOp.Core && ((i.Core == CilOp.Ldarg && i.Operand == 0 && self) || (i.Core == CilOp.Dup && taken[0])));
            }
        }

        return code[^1].Op == ProgramOp.Endfinally;
    }

    /// <summary>How many values an instruction that cannot throw takes and gives; it takes -1 if it can throw or does something else.</summary>
    private static (int Takes, int Gives) Moves(ProgramOp op, CilOp core) => op switch
    {
        ProgramOp.Core => core switch
        {
            CilOp.Nop => (0, 0),
            CilOp.Ldarg or CilOp.LdcI4 or CilOp.LdcI8 => (0, 1),
            CilOp.Dup => (1, 2),
            CilOp.Pop => (1, 0),
            CilOp.ConvI8 => (1, 1),
            CilOp.Add or CilOp.Sub or CilOp.Mul or CilOp.And or CilOp.Or or CilOp.Xor or CilOp.Ceq or CilOp.Cgt or CilOp.Clt => (2, 1),
            _ => (-1, 0),
        },
        ProgramOp.Ldloc or ProgramOp.Ldnull => (0, 1),
        ProgramOp.Stloc => (1, 0),
        ProgramOp.ConvI4 or ProgramOp.Conv or ProgramOp.Neg or ProgramOp.Not or ProgramOp.Ldfld => (1, 1),
        ProgramOp.Shift or ProgramOp.CgtUn or ProgramOp.CltUn => (2, 1),
        ProgramOp.Stfld => (2, 0),
        _ => (-1, 0),
    };
}
