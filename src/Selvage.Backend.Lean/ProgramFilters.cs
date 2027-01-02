namespace Selvage.Backend.Lean;

/// <summary>
/// Exception filters (ADR-37), as <c>readFilter</c> and <c>markFilters</c> in <c>proofs/Selvage/Program/Decode.lean</c> read them. The runtime runs a filter before the
/// <c>finally</c> blocks between the exception and the handler, and possibly more than once; the model runs it once and after them. So a filter may only read what
/// no such <c>finally</c> changes, and change nothing that is read elsewhere. Lean does the same again and trusts none of this.
/// </summary>
public static class ProgramFilters
{
    internal const string Shape = "The method has an exception filter (when) that is not built as the C# compiler builds one.";
    private const string Copy = "a value it needs has to be in a local variable before the try.";

    /// <summary>The type a <c>catch when</c> without a type has here: no table of metadata has it, and every exception is of it.
    /// A clause or a type test that names it itself is refused; the runtime does not run such a method.</summary>
    public const int AnyType = 0;

    /// <summary>
    /// The regions with the types of their filters. C# starts one with <c>isinst T; dup; brtrue body; pop; ldc.i4.0; br end</c>, and <c>end</c> is the <c>endfilter</c>;
    /// without a type it starts with <c>pop</c>. Null if a filter starts in another way.
    /// </summary>
    public static IReadOnlyList<ProgramRegion>? Types(IReadOnlyList<ProgramInstruction> code, IReadOnlyList<ProgramRegion> regions)
    {
        var read = new List<ProgramRegion>();
        foreach (var region in regions)
        {
            if (region.Filter is not { } start)
            {
                read.Add(region);
                continue;
            }

            switch (Between(code, start, region.Handler))
            {
                case [{ Op: ProgramOp.Isinst } type, { Op: ProgramOp.Core, Core: CilOp.Dup }, { Op: ProgramOp.Core, Core: CilOp.Brtrue } enter, { Op: ProgramOp.Core, Core: CilOp.Pop },
                { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: 0 }, { Op: ProgramOp.Core, Core: CilOp.Br } leave, .., { Op: ProgramOp.Endfilter } end]
                    when type.Operand != AnyType && enter.Operand == leave.Next && leave.Operand == end.Offset:
                    read.Add(region with { Catches = (int)type.Operand, Body = leave.Next });
                    break;
                case [{ Op: ProgramOp.Core, Core: CilOp.Pop }, ..]:
                    read.Add(region with { Catches = AnyType, Body = start });
                    break;
                default:
                    return null;
            }
        }

        return read;
    }

    /// <summary>
    /// The code with every filter as the model runs it, without the test of the type at its start, or what stands against it. <see cref="ProgramOp.CaughtIs"/> takes the place of a type test
    /// of the exception.
    /// </summary>
    public static ReadCode Mark(ProgramCode code)
    {
        var jumped = code.Instructions.SelectMany(ProgramRegions.Jumps).ToHashSet();
        var result = code.Instructions.ToList();
        foreach (var region in code.Regions.Where(r => r.Filter is not null))
        {
            if (code.Regions.Any(r => r != region && (InFilter(region, r.Start) || InFilter(region, r.Filter ?? r.Handler) || InFilter(region, r.Handler)))
                || !ProgramRegions.Closed(code, region.Filter!.Value, region.Handler, null, false))
            {
                return new(null, Shape);
            }

            var body = Between(code.Instructions, region.Body, region.Handler);
            var stored = body.Where(i => i.Op == ProgramOp.Stloc).Select(i => i.Operand).Distinct();
            if (body.Any(i => ProgramRegions.Jumps(i).Any(t => t <= i.Offset)))
            {
                return new(null, Shape);
            }

            var (marked, left) = Body(body, jumped);
            if (marked is null)
            {
                var reason = $"An exception filter (when) uses the exception for something else than asking for its type, or a field, an element, a string or a call (IL offset {Text(left)}). "
                    + "It may use the type of the exception, parameters, local variables and constants; " + Copy;
                return new(null, reason) { Offset = left };
            }

            if (!stored.All(n => IsUnseen(code, jumped, n)))
            {
                return new(null, "An exception filter (when) stores to a variable that is read elsewhere. The runtime can run a filter more than once, and the handler cannot use the exception.");
            }

            if (!IsUndisturbed(code, region, body))
            {
                return new(null, "An exception filter (when) reads a variable that a finally inside of the try changes. The runtime runs the filter before that finally; " + Copy);
            }

            result.RemoveAll(i => InFilter(region, i.Offset));
            result.InsertRange(result.FindIndex(i => i.Offset == region.Handler), marked);
        }

        return new(code with { Instructions = result }, null);
    }

    [Verify]
    private static bool InFilter(ProgramRegion region, int offset)
    {
        Spec.Requires(region != null);
        Spec.Ensures((bool r) => r == (region.Filter.HasValue && region.Filter.GetValueOrDefault() <= offset && offset <= region.Handler - 1L));

        return offset >= region.Filter && offset < region.Handler;
    }

    private static List<ProgramInstruction> Between(IReadOnlyList<ProgramInstruction> code, int start, int stop) => [.. code.Where(i => i.Offset >= start && i.Offset < stop)];

    /// <summary>What lies on the stack between the instructions of a type test.</summary>
    private enum Top
    {
        Other,
        Exception,
        Answer,
        Null,
    }

    /// <summary>
    /// The filter behind the test of its type. The exception lies on the stack; it is dropped, kept in a local variable for type tests, or tested at once. The answer of a test is 0 where
    /// IL has null and 1 elsewhere; so it may only be asked for null, at once, and that null becomes 0.
    /// </summary>
    private static (List<ProgramInstruction>? Code, int Left) Body(List<ProgramInstruction> body, HashSet<int> jumped)
    {
        var first = body[0];
        var name = first.Op == ProgramOp.Stloc ? first.Operand : (long?)null;
        var result = new List<ProgramInstruction>();
        var top = Top.Other;
        if (first is { Op: ProgramOp.Isinst, Operand: not AnyType })
        {
            result.Add(first with { Op = ProgramOp.CaughtIs });
            top = Top.Answer;
        }
        else if (name is not null || first is { Op: ProgramOp.Core, Core: CilOp.Pop })
        {
            result.Add(first with { Op = ProgramOp.Core, Core = CilOp.Pop, Operand = 0 });
        }
        else
        {
            return (null, first.Offset);
        }

        foreach (var i in body.Skip(1))
        {
            (ProgramInstruction Instruction, Top Top)? next = (top, i) switch
            {
                _ when top != Top.Other && jumped.Contains(i.Offset) => null,
                (Top.Exception, { Op: ProgramOp.Isinst, Operand: not AnyType }) => (i with { Op = ProgramOp.CaughtIs }, Top.Answer),
                (Top.Answer, { Op: ProgramOp.Ldnull }) => (i with { Op = ProgramOp.Core, Core = CilOp.LdcI4, Operand = 0 }, Top.Null),
                (Top.Answer, { Op: ProgramOp.Core, Core: CilOp.Brtrue or CilOp.Brfalse }) => (i, Top.Other),
                (Top.Null, { Op: ProgramOp.CgtUn } or { Op: ProgramOp.Core, Core: CilOp.Ceq }) => (i, Top.Other),
                (Top.Other, { Op: ProgramOp.Ldloc }) when i.Operand == name => (i with { Op = ProgramOp.Ldnull, Operand = 0 }, Top.Exception),
                (Top.Other, { Op: ProgramOp.Stloc }) when i.Operand == name => null,
                (Top.Other, _) when IsQuiet(i) => (i, Top.Other),
                _ => null,
            };
            if (next is not { } taken)
            {
                return (null, i.Offset);
            }

            result.Add(taken.Instruction);
            top = taken.Top;
        }

        return (result, 0);
    }

    /// <summary>
    /// Whether the instruction only calculates, jumps, reads a parameter, reads or writes a local variable, or ends the filter. Everything else is not quiet, also what needs neither the heap nor a call:
    /// <c>starg</c>, <c>throw</c>, <c>leave</c> and <c>ret</c>.
    /// </summary>
    [Verify]
    private static bool IsQuiet(ProgramInstruction i)
    {
        Spec.Requires(i != null);
        Spec.Ensures((bool r) => !r || (i.Op != ProgramOp.Call && i.Op != ProgramOp.Callvirt && i.Op != ProgramOp.Newobj && i.Op != ProgramOp.Ldfld && i.Op != ProgramOp.Stfld && i.Op != ProgramOp.Ldsfld && i.Op != ProgramOp.Stsfld));
        Spec.Ensures((bool r) => !r || (i.Op != ProgramOp.Starg && i.Op != ProgramOp.Ldarga && i.Op != ProgramOp.Ldloca && i.Op != ProgramOp.Ldstr && i.Op != ProgramOp.Isinst && i.Op != ProgramOp.Throw && i.Op != ProgramOp.Leave));
        Spec.Ensures((bool r) => r || (i.Op != ProgramOp.Ldloc && i.Op != ProgramOp.Stloc && i.Op != ProgramOp.Switch && i.Op != ProgramOp.Endfilter));
        Spec.Ensures((bool r) => i.Op != ProgramOp.Core || r == (i.Core != CilOp.Ret));
        // The enum lists from Ldnull to Switch what only calculates, with Ldstr in between, and from Ldfld on what does more, except for Endfilter.
        Spec.Ensures((bool r) => !r || i.Op < ProgramOp.Ldfld || i.Op == ProgramOp.Endfilter);
        Spec.Ensures((bool r) => r || i.Op < ProgramOp.Ldnull || i.Op == ProgramOp.Ldstr || i.Op > ProgramOp.Switch);

        return i.Op switch
        {
            ProgramOp.Core => i.Core != CilOp.Ret,
            ProgramOp.Ldloc or ProgramOp.Stloc or ProgramOp.Ldnull or ProgramOp.Neg or ProgramOp.Not or ProgramOp.Num or ProgramOp.NumOvf or ProgramOp.Shift or ProgramOp.Conv or ProgramOp.ConvI4 or ProgramOp.ConvOvf
                or ProgramOp.CgtUn or ProgramOp.CltUn or ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn or ProgramOp.Switch or ProgramOp.Endfilter => true,
            _ => false,
        };
    }

    /// <summary>
    /// Whether nothing but the filter can tell whether it has stored to the local variable: every load of it in a filter comes after a store there, and one outside of the filters directly behind a store.
    /// </summary>
    private static bool IsUnseen(ProgramCode code, HashSet<int> jumped, long local)
        => code.Regions.Where(r => r.Filter is not null).All(r => StoresFirst(Between(code.Instructions, r.Body, r.Handler), local))
            && code.Instructions.All(i => i.Operand != local || i.Op switch
            {
                ProgramOp.Ldloca => false,
                ProgramOp.Ldloc => code.Regions.Any(r => InFilter(r, i.Offset))
                    || (!jumped.Contains(i.Offset) && code.Instructions.Any(s => s.Op == ProgramOp.Stloc && s.Operand == local && s.Next == i.Offset)),
                _ => true,
            });

    /// <summary>Whether every path stores to the local variable before it reads it. All jumps lead forward.</summary>
    private static bool StoresFirst(List<ProgramInstruction> body, long local)
    {
        var without = new HashSet<int> { body[0].Offset };
        foreach (var i in body.Where(i => without.Contains(i.Offset)))
        {
            if (i.Op is ProgramOp.Ldloc or ProgramOp.Stloc && i.Operand == local)
            {
                if (i.Op == ProgramOp.Ldloc)
                {
                    return false;
                }

                continue;
            }

            without.UnionWith(ProgramRegions.Successors(i));
        }

        return true;
    }

    /// <summary>Whether every <c>finally</c> that can run between an exception in the <c>try</c> and the handler leaves alone what the filter reads.</summary>
    private static bool IsUndisturbed(ProgramCode code, ProgramRegion region, List<ProgramInstruction> body)
    {
        var read = body.Select(i => Variable(i, false)).OfType<long>().ToHashSet();
        return code.Regions.Where(r => r.Catches is null && ((region.Start <= r.Start && r.Stop <= region.Stop) || region.Guards(r.Handler)))
            .All(r => !Between(code.Instructions, r.Handler, r.Last).Any(i => Variable(i, true) is { } changed && read.Contains(changed)));
    }

    /// <summary>The variable an instruction stores to or, if not <paramref name="stores"/>, reads. An address counts as both.</summary>
    [Verify]
    private static long? Variable(ProgramInstruction i, bool stores)
    {
        Spec.Requires(i != null);
        // A parameter and a local variable have a number of 16 bits (ECMA-335 III.3.38, III.3.43).
        Spec.Requires((i.Op != ProgramOp.Ldarga && i.Op != ProgramOp.Ldloca && i.Op != ProgramOp.Starg && i.Op != ProgramOp.Stloc && i.Op != ProgramOp.Ldloc && (i.Op != ProgramOp.Core || i.Core != CilOp.Ldarg))
            || (i.Operand >= 0L && i.Operand <= 65535L));
        Spec.Ensures((long? r) => i.Op != ProgramOp.Ldarga || (r.HasValue && r.GetValueOrDefault() == i.Operand + i.Operand + 1L));
        Spec.Ensures((long? r) => i.Op != ProgramOp.Ldloca || (r.HasValue && r.GetValueOrDefault() == i.Operand + i.Operand));
        Spec.Ensures((long? r) => i.Op != ProgramOp.Starg || (r.HasValue == stores && (!stores || r.GetValueOrDefault() == i.Operand + i.Operand + 1L)));
        Spec.Ensures((long? r) => i.Op != ProgramOp.Stloc || (r.HasValue == stores && (!stores || r.GetValueOrDefault() == i.Operand + i.Operand)));
        Spec.Ensures((long? r) => i.Op != ProgramOp.Core || i.Core != CilOp.Ldarg || (r.HasValue == !stores && (stores || r.GetValueOrDefault() == i.Operand + i.Operand + 1L)));
        Spec.Ensures((long? r) => i.Op != ProgramOp.Ldloc || (r.HasValue == !stores && (stores || r.GetValueOrDefault() == i.Operand + i.Operand)));
        Spec.Ensures((long? r) => !r.HasValue || i.Op == ProgramOp.Ldarga || i.Op == ProgramOp.Ldloca || i.Op == ProgramOp.Starg || i.Op == ProgramOp.Stloc || i.Op == ProgramOp.Ldloc
            || (i.Op == ProgramOp.Core && i.Core == CilOp.Ldarg));

        return i switch
        {
            { Op: ProgramOp.Ldarga } => ProgramAddresses.OfParameter(i.Operand),
            { Op: ProgramOp.Ldloca } => ProgramAddresses.OfLocal(i.Operand),
            { Op: ProgramOp.Starg } when stores => ProgramAddresses.OfParameter(i.Operand),
            { Op: ProgramOp.Stloc } when stores => ProgramAddresses.OfLocal(i.Operand),
            { Op: ProgramOp.Core, Core: CilOp.Ldarg } when !stores => ProgramAddresses.OfParameter(i.Operand),
            { Op: ProgramOp.Ldloc } when !stores => ProgramAddresses.OfLocal(i.Operand),
            _ => null,
        };
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The exceptions of the core library besides those the model tells apart: the public classes of the reference assembly <c>System.Runtime</c> of .NET 10 and 11 that derive from
    /// <c>System.Exception</c>. A test for a type of another assembly has a meaning only if the type is known to be a class: every exception is of the interface <c>ISerializable</c>.
    /// </summary>
    public static readonly FrozenSet<string> CoreExceptions =
        """
        System.AccessViolationException System.AggregateException System.AppDomainUnloadedException System.ApplicationException System.ArrayTypeMismatchException
        System.BadImageFormatException System.CannotUnloadAppDomainException System.Collections.Generic.KeyNotFoundException System.ContextMarshalException
        System.Diagnostics.UnreachableException System.DuplicateWaitObjectException System.EntryPointNotFoundException System.ExecutionEngineException System.FieldAccessException
        System.Globalization.CultureNotFoundException System.IO.DirectoryNotFoundException System.IO.EndOfStreamException System.IO.FileLoadException
        System.IO.FileNotFoundException System.IO.IOException System.IO.InvalidDataException System.IO.PathTooLongException System.InsufficientExecutionStackException
        System.InsufficientMemoryException System.InvalidCastException System.InvalidProgramException System.InvalidTimeZoneException System.MemberAccessException
        System.MethodAccessException System.MissingFieldException System.MissingMemberException System.MissingMethodException System.MulticastNotSupportedException
        System.NotFiniteNumberException System.ObjectDisposedException System.OperationCanceledException System.OutOfMemoryException System.PlatformNotSupportedException
        System.RankException System.Reflection.AmbiguousMatchException System.Reflection.CustomAttributeFormatException System.Reflection.InvalidFilterCriteriaException
        System.Reflection.ReflectionTypeLoadException System.Reflection.TargetException System.Reflection.TargetInvocationException System.Reflection.TargetParameterCountException
        System.Resources.MissingManifestResourceException System.Resources.MissingSatelliteAssemblyException System.Runtime.AmbiguousImplementationException
        System.Runtime.CompilerServices.RuntimeWrappedException System.Runtime.CompilerServices.SwitchExpressionException System.Runtime.InteropServices.ExternalException
        System.Runtime.Serialization.SerializationException System.Security.Cryptography.CryptographicException System.Security.SecurityException
        System.Security.VerificationException System.StackOverflowException System.Text.DecoderFallbackException System.Text.EncoderFallbackException
        System.Threading.Tasks.TaskCanceledException System.Threading.Tasks.TaskSchedulerException System.TimeZoneNotFoundException System.TimeoutException
        System.TypeAccessException System.TypeInitializationException System.TypeLoadException System.TypeUnloadedException System.UnauthorizedAccessException
        System.UriFormatException
        """.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(StringComparer.Ordinal);
}
