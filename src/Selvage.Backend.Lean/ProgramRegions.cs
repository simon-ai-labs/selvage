using System.Buffers.Binary;

namespace Selvage.Backend.Lean;

/// <summary>
/// An entry of the table of protected regions: a <c>try</c> from <see cref="Start"/> to <see cref="Stop"/> and its handler from <see cref="Handler"/> to <see cref="Last"/>.
/// </summary>
/// <param name="Catches">The token of the type a <c>catch</c> names; null for a <c>finally</c>.</param>
/// <param name="Filter">Where the filter of a <c>catch</c> starts, which ends at <paramref name="Handler"/>; null without one (ADR-37).</param>
/// <param name="Body">Where the filter goes on if the exception is of the type.</param>
public sealed record ProgramRegion(int Start, int Stop, int Handler, int Last, int? Catches = null, int? Filter = null, int Body = 0)
{
    /// <summary>Whether the instruction lies in the <c>try</c>.</summary>
    [Verify]
    public bool Guards(int offset)
    {
        Spec.Ensures((bool r) => r == (Start <= offset && offset <= Stop - 1L));

        return offset >= Start && offset < Stop;
    }

    /// <summary>Whether the instruction lies in the handler.</summary>
    [Verify]
    public bool Handles(int offset)
    {
        Spec.Ensures((bool r) => r == (Handler <= offset && offset <= Last - 1L));

        return offset >= Handler && offset < Last;
    }
}

/// <summary>
/// Protected regions (ADR-26) and <c>lock</c> (ADR-27), as <c>sections</c>, <c>tidy</c> and <c>markLocks</c> in <c>proofs/Selvage/Program/Decode.lean</c> read them.
/// Lean does the same again and trusts none of this.
/// </summary>
public static class ProgramRegions
{
    internal const string Fault = "The method has an exception handler outside the profile: a catch and a finally are in it, a fault block is not.";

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
            if (kind is not (0 or 1 or 2))
            {
                return (null, Fault);
            }

            if (start + size > int.MaxValue || handler + length > int.MaxValue)
            {
                return (null, "The table of exception handlers names a place behind the end of the code.");
            }

            var named = (int)Number(rest[(fat ? 20 : 8)..]);
            if (kind == 0 && named == ProgramFilters.AnyType)
            {
                return (null, "The table of exception handlers has a catch without a type; the runtime does not run such a method.");
            }

            regions.Add(new ProgramRegion((int)start, (int)(start + size), (int)handler, (int)(handler + length), kind == 2 ? null : named, kind == 1 ? named : null, named));
        }

        return (regions, null);
    }

    private static long Number(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private static long Short(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);

    /// <summary>Whether the regions are as ECMA-335 III.1.7.5 and I.12.4.2 ask for: apart or one in the other, the inner one first, and entered and left only as they may be.</summary>
    public static bool IsTidy(ProgramCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return code.Regions.Select((r, at) => (Region: r, Behind: code.Regions.Skip(at + 1))).All(e =>
            Closed(code, e.Region.Start, e.Region.Stop, e.Region.Start, true) && Closed(code, e.Region.Handler, e.Region.Last, null, e.Region.Catches is not null)
            && e.Region.Start < e.Region.Stop && Own(e.Region) is ( > 0, _) own && e.Region.Handler < e.Region.Last && (e.Region.Stop <= own.Start || e.Region.Last <= e.Region.Start)
            && e.Behind.All(s => Follows(e.Region, s))) && code.Instructions.All(i => IsPlaced(code, i));
    }

    /// <summary>The whole handler, with the filter in front of it.</summary>
    private static (int Start, int Stop) Own(ProgramRegion region) => (region.Filter ?? region.Handler, region.Last);

    /// <summary>
    /// Whether <c>endfinally</c> stands in a <c>finally</c> itself, not in a region inside of it, and <c>rethrow</c> in a <c>catch</c> and in no other handler inside of it;
    /// <c>endfilter</c> is the last instruction of a filter.
    /// </summary>
    private static bool IsPlaced(ProgramCode code, ProgramInstruction i)
    {
        if (i.Op == ProgramOp.Endfilter)
        {
            return code.Regions.Any(r => i.Offset >= r.Filter && i.Next == r.Handler);
        }

        bool ends = i.Op == ProgramOp.Endfinally;
        return (!ends && i.Op != ProgramOp.Rethrow) || code.Regions.Any(r => r.Catches is null == ends && r.Handles(i.Offset) && code.Regions.All(s =>
            (!ends || !s.Guards(i.Offset) || (s.Start <= r.Handler && r.Last <= s.Stop)) && (!s.Handles(i.Offset) || (s.Handler <= r.Handler && r.Last <= s.Last))));
    }

    /// <summary>Whether <paramref name="after"/> may come behind <paramref name="region"/> in the table.</summary>
    private static bool Follows(ProgramRegion region, ProgramRegion after)
    {
        var own = new[] { (region.Start, region.Stop), Own(region) };
        var others = new[] { (after.Start, after.Stop), Own(after) };
        return own.All(a => others.All(b => Nested(a, b))) && (own[0] == others[0] || !(region.Start <= after.Start && after.Stop <= region.Stop));
    }

    private static bool Nested((int Start, int Stop) a, (int Start, int Stop) b)
        => a.Stop <= b.Start || b.Stop <= a.Start || (a.Start <= b.Start && b.Stop <= a.Stop) || (b.Start <= a.Start && a.Stop <= b.Stop);

    /// <summary>Whether a piece of the code is entered only at <paramref name="entry"/>, and left only by an exception, by <c>leave</c> if that is allowed, or by its last instruction.</summary>
    internal static bool Closed(ProgramCode code, int start, int stop, int? entry, bool leaves)
    {
        bool Within(int offset) => offset >= start && offset < stop;
        return code.Instructions.Any(i => i.Offset == start) && code.Instructions.Any(i => i.Next == stop) && code.Instructions.All(i => Within(i.Offset)
            ? i is not { Op: ProgramOp.Core, Core: CilOp.Ret } && ((i.Op == ProgramOp.Leave && leaves) || Jumps(i).All(Within)) && (i.Next != stop || EndsBlock(i))
            : Jumps(i).All(t => !Within(t) || t == entry) && (i.Next != start || entry == start || EndsBlock(i)));
    }

    [Verify]
    private static bool EndsBlock(ProgramInstruction i)
    {
        Spec.Requires(i != null);
        Spec.Ensures((bool r) => r == (i.Op == ProgramOp.Core ? i.Core == CilOp.Br : i.Op == ProgramOp.Throw || i.Op == ProgramOp.Rethrow || i.Op == ProgramOp.Leave || i.Op == ProgramOp.Endfinally || i.Op == ProgramOp.Endfilter));

        return i is { Op: ProgramOp.Throw or ProgramOp.Leave or ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.Endfilter } or { Op: ProgramOp.Core, Core: CilOp.Br };
    }

    /// <summary>Where an instruction jumps to. A <c>leave</c> names its target, whatever runs before it gets there.</summary>
    public static IEnumerable<int> Jumps(ProgramInstruction i)
    {
        ArgumentNullException.ThrowIfNull(i);
        return i.Op == ProgramOp.Switch ? i.Targets : i.Op == ProgramOp.Leave || ProgramAddresses.IsBranch(i.Op, i.Core) ? [(int)i.Operand] : [];
    }

    /// <summary>Where an instruction goes on by itself; after a <c>finally</c> that depends on what led to it. Behind a filter comes its handler.</summary>
    public static IReadOnlyList<int> Successors(ProgramInstruction i)
    {
        ArgumentNullException.ThrowIfNull(i);
        return i is { Op: ProgramOp.Throw or ProgramOp.ThrowNull or ProgramOp.Rethrow or ProgramOp.Endfinally } or { Op: ProgramOp.Core, Core: CilOp.Ret } ? []
            : i is { Op: ProgramOp.Leave } or { Op: ProgramOp.Core, Core: CilOp.Br } ? [(int)i.Operand]
            : [.. Jumps(i).Append(i.Next).Distinct()];
    }

    /// <summary>What follows every instruction in a run without an exception: <c>leave</c> goes through every <c>finally</c> it leaves.</summary>
    /// <param name="offsets">The instructions to look at; all without it.</param>
    public static Dictionary<int, IReadOnlyList<int>> Runs(ProgramCode code, IReadOnlySet<int>? offsets = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        var used = code.Instructions.Where(i => offsets?.Contains(i.Offset) != false).ToList();
        var after = used.ToDictionary(i => i.Offset, i => Successors(i).ToHashSet());
        foreach (var leave in used.Where(i => i.Op == ProgramOp.Leave))
        {
            after[leave.Offset].Clear();
            List<int> from = [leave.Offset];
            var target = (int)leave.Operand;
            while (code.Regions.FirstOrDefault(r => r.Catches is null && r.Guards(from[0]) && !r.Guards(target)) is { } region)
            {
                from.ForEach(f => after[f].Add(region.Handler));
                from = [.. used.Where(i => i.Op == ProgramOp.Endfinally && code.Regions.Where(r => r.Catches is null && r.Handles(i.Offset)).MinBy(r => r.Last - r.Handler) == region).Select(i => i.Offset)];
                if (from.Count == 0)
                {
                    break;
                }
            }

            from.ForEach(f => after[f].Add(target));
        }

        return after.ToDictionary(a => a.Key, a => (IReadOnlyList<int>)[.. a.Value]);
    }

    /// <summary>The handlers an exception raised at the instruction can come to without another one before.</summary>
    public static IEnumerable<int> Handlers(ProgramCode code, int offset)
    {
        ArgumentNullException.ThrowIfNull(code);
        // Behind a filter that says no, or that raises an exception itself, the search goes on with the next clause.
        var filter = code.Regions.TakeWhile(r => !(offset >= r.Filter && offset < r.Handler)).Count();
        var (from, start) = filter < code.Regions.Count ? (filter + 1, code.Regions[filter].Start) : (0, offset);
        foreach (var region in code.Regions.Skip(from).Where(r => r.Guards(start)))
        {
            yield return region.Filter is null ? region.Handler : region.Body;
            if (region.Catches is null)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// The code with a meaning for the two calls into .NET that C# makes for <c>lock</c>, and only for them. For one thread <c>Monitor.Enter</c> is a check for null, and
    /// <c>Monitor.Exit</c> does nothing if the run has entered before.
    /// </summary>
    public static ProgramCode Locks(ProgramCode code, IReadOnlySet<int> enter, IReadOnlySet<int> exit)
    {
        ArgumentNullException.ThrowIfNull(code);
        var result = code.Instructions.ToList();
        foreach (var region in code.Regions.Where(r => IsLock(code, r, enter, exit)))
        {
            var at = result.FindIndex(i => i.Offset == region.Start) + 1;
            var (address, call) = (result[at], result[at + 1]);
            result[at] = address with { Op = ProgramOp.Core, Core = CilOp.Brtrue, Operand = call.Offset + 1 };
            result[at + 1] = call with { Op = ProgramOp.ThrowNull, Operand = 0, Next = call.Offset + 1 };
            result.InsertRange(at + 2,
            [
                new ProgramInstruction(call.Offset + 1, ProgramOp.Core, CilOp.LdcI4, 1, [], call.Offset + 2),
                new ProgramInstruction(call.Offset + 2, ProgramOp.Stloc, default, address.Operand, [], call.Next),
            ]);
            var leave = result.FindIndex(i => i.Op == ProgramOp.Call && region.Handles(i.Offset));
            result[leave] = result[leave] with { Op = ProgramOp.Core, Core = CilOp.Pop, Operand = 0 };
        }

        return code with { Instructions = result };
    }

    private static bool IsLock(ProgramCode code, ProgramRegion region, IReadOnlySet<int> enter, IReadOnlySet<int> exit)
    {
        var body = code.Instructions.Where(i => region.Guards(i.Offset)).ToList();
        return region.Catches is null
            && body is [{ Op: ProgramOp.Ldloc } locked, { Op: ProgramOp.Ldloca } taken, { Op: ProgramOp.Call } entered, .. var rest] && enter.Contains((int)entered.Operand)
            && code.Instructions.Where(i => region.Handles(i.Offset) && i is not { Op: ProgramOp.Core, Core: CilOp.Nop }).ToList()
                is [{ Op: ProgramOp.Ldloc } asked, { Op: ProgramOp.Core, Core: CilOp.Brfalse } skip, { Op: ProgramOp.Ldloc } again, { Op: ProgramOp.Call } left, { Op: ProgramOp.Endfinally } end] && exit.Contains((int)left.Operand)
            && code.Instructions.Where(i => i.Next <= region.Start).ToList() is [.., { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: 0 } zero, { Op: ProgramOp.Stloc } cleared]
            && asked.Operand == taken.Operand && cleared.Operand == taken.Operand && again.Operand == locked.Operand && locked.Operand != taken.Operand && cleared.Next == region.Start
            && skip.Operand > left.Offset && skip.Operand <= end.Offset
            && !rest.Exists(i => i.Op is ProgramOp.Stloc or ProgramOp.Ldloca && (i.Operand == locked.Operand || i.Operand == taken.Operand))
            && !code.Instructions.Any(i => Jumps(i).Any(t => t > zero.Offset && t <= entered.Offset));
    }
}
