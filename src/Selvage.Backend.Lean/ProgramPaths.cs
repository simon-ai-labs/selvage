namespace Selvage.Backend.Lean;

/// <summary>
/// What the paths through a program allow: <see cref="Invalid"/> is a reason why the program lies outside the
/// model, <see cref="Uncovered"/> one why the automation finds no proof although the model describes it.
/// Without either, <see cref="Fuel"/> bounds the instructions of a path through all methods.
/// </summary>
public sealed record ProgramAnalysis(string? Invalid, string? Uncovered, int Fuel);

/// <summary>
/// Follows every path through every method of a program. The check of the stack is that of
/// <c>Selvage.Program.Program.valid</c> in <c>proofs/Selvage/Program/Paths.lean</c>. It is not trusted: Lean checks
/// the same as part of the obligation, and here the reason gets a name. The rest decides whether the symbolic
/// execution ends: a loop or a recursion would have no bound. Only a rule that compares two arrays or lists (ADR-10) or has
/// Spec.Invariant says what every pass of a loop keeps, and then the method itself may have one. For a comparison in any order the
/// methods it calls may have one as well, which counts equal entries (ADR-14).
/// </summary>
public static class ProgramPaths
{
    /// <summary>More paths than this are not tried; every one of them is a case of the proof.</summary>
    public const int MaxPaths = 512;

    private enum Slot
    {
        I32,
        I64,
        Ref,
        Code,
        Size,

        /// <summary>A <c>Nullable</c>. The model knows it as a reference; code that uses it as one is no valid code.</summary>
        Optional,

        /// <summary>The address of a variable about to be set.</summary>
        Address,

        /// <summary>A string where the image describes them. It may be compared with null only; whether two equal ones are the same object is not known.</summary>
        Text,

        /// <summary>The null a string may be compared with.</summary>
        Nothing,
    }

    private sealed record Flow(ProgramMethod Method, IReadOnlyDictionary<int, ProgramInstruction> Code, IReadOnlyDictionary<int, IReadOnlyList<int>> Successors);

    private sealed class Stop(string? invalid, string? uncovered) : Exception
    {
        public ProgramAnalysis Analysis { get; } = new(invalid, uncovered, 0);
    }

    /// <param name="loops">Whether the method itself may jump back.</param>
    /// <param name="counts">Whether the methods it calls may as well.</param>
    public static ProgramAnalysis Analyze(ProgramImage image, bool loops = false, bool counts = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        try
        {
            var flows = image.Methods.Where(m => m.Body.Length > 0).ToDictionary(m => m.Token, m => Follow(image, m));
            foreach (var flow in flows.Values)
            {
                EndsInThrow(image, flow);
            }

            foreach (var flow in flows.Values)
            {
                Dispatched(image, flow);
            }

            var paths = new Dictionary<int, long>();
            return Count(image, flows, image.Entry, paths, [], loops, counts) > MaxPaths
                ? new ProgramAnalysis(null, $"the method has more than {Text(MaxPaths)} paths", 0)
                : new ProgramAnalysis(null, null, image.Methods.Sum(m => m.Code.Instructions.Count));
        }
        catch (Stop stop)
        {
            return stop.Analysis;
        }
    }

    /// <summary>Visits every offset once with the stack of the first path that reaches it, and compares every other path with it.</summary>
    private static Flow Follow(ProgramImage image, ProgramMethod method)
    {
        var code = method.Code.Instructions.ToDictionary(i => i.Offset);
        var shapes = new Dictionary<int, Slot[]>();
        var successors = new Dictionary<int, IReadOnlyList<int>>();
        var work = new Stack<(int Offset, Slot[] Stack)>([.. method.Code.Regions.Select(r => (r.Handler, Array.Empty<Slot>())), (0, [])]);
        var empty = method.Code.Regions.SelectMany(r => new[] { r.Start, r.Handler }).ToHashSet();
        while (work.TryPop(out var at))
        {
            Stop Invalid(string what) => new($"The method {method.Name} has an invalid path: {what} (IL offset {Text(at.Offset)}).", null);
            if (shapes.TryGetValue(at.Offset, out var known))
            {
                if (!known.AsSpan().SequenceEqual(at.Stack))
                {
                    throw Invalid("paths meet here with different values on the stack");
                }

                continue;
            }

            if (at.Stack.Length > 0 && empty.Contains(at.Offset))
            {
                throw Invalid("a try or a finally starts with values on the stack");
            }

            if (!code.TryGetValue(at.Offset, out var instruction))
            {
                throw Invalid("no instruction starts here");
            }

            if (at.Stack.Length > method.Code.MaxStack)
            {
                throw Invalid("the stack is deeper than the method header allows");
            }

            shapes.Add(at.Offset, at.Stack);
            if (After(image, method, instruction, at.Stack) is not { } after)
            {
                throw Invalid("the instruction finds other values than it needs, or one of a type outside the profile");
            }

            successors[at.Offset] = after.Select(a => a.Offset).Distinct().ToList();
            foreach (var next in after)
            {
                work.Push(next);
            }
        }

        return new Flow(method, code, successors);
    }

    private static Slot? Shape(ProgramKind kind) => kind.Shape switch
    {
        ProgramShape.Bool => Slot.I32,
        ProgramShape.Reference when ProgramOptional.IsClass(kind.Class) => Slot.Optional,
        ProgramShape.Reference when kind.Class == ProgramStrings.Class => Slot.Text,
        ProgramShape.Reference or ProgramShape.Array or ProgramShape.List => Slot.Ref,
        _ => kind.IsInteger ? kind.IsWide ? Slot.I64 : Slot.I32 : null,
    };

    /// <summary>Where the instruction continues and with which stack (the last value is on top); <c>null</c> if it is invalid here.</summary>
    private static List<(int Offset, Slot[] Stack)>? After(ProgramImage image, ProgramMethod method, ProgramInstruction i, Slot[] stack)
    {
        // Only the described methods of Nullable and string themselves look into the object that stands for the value.
        var inside = ProgramOptional.IsClass(method.Owner) || method.Owner == ProgramStrings.Class;
        Slot? Shape(ProgramKind kind) => ProgramPaths.Shape(kind) is var slot && slot is Slot.Optional or Slot.Text && inside ? Slot.Ref : slot;
        // Null is a string as well. For a method outside the assembly a string is an object.
        bool Fits(Slot? want, Slot value, bool outside = false) => want == value || (want == Slot.Text && value == Slot.Ref) || (outside && want == Slot.Ref && value == Slot.Text);
        bool NoText(IEnumerable<ProgramKind> kinds) => kinds.All(k => Shape(k) != Slot.Text);
        Slot? At(IReadOnlyList<ProgramKind> kinds, long index) => index < kinds.Count ? Shape(kinds[(int)index]) : null;
        List<(int, Slot[])> Next(int taken, params Slot[] results) => [(i.Next, [.. stack[..^taken], .. results])];
        List<(int, Slot[])>? Push(Slot? slot) => slot is { } s ? Next(0, s) : null;
        List<(int, Slot[])> Branch(int taken) => [((int)i.Operand, stack[..^taken]), (i.Next, stack[..^taken])];
        bool Top(params Slot[] slots) => stack.AsSpan().EndsWith(slots);
        bool Store(Slot? slot) => stack.Length > 0 && Fits(slot, stack[^1]);
        var isNull = Top(Slot.Ref, Slot.Nothing) || Top(Slot.Text, Slot.Nothing);
        var pair = stack.Length >= 2 && stack[^1] == stack[^2] ? stack[^1] : (Slot?)null;
        var numbers = pair is Slot.I32 or Slot.I64;
        List<(int, Slot[])>? Call(IReadOnlyList<ProgramKind> parameters, ProgramKind? returns, bool outside = true)
        {
            for (var p = 0; p < parameters.Count; p++)
            {
                var below = parameters.Count - p;
                if (stack.Length < below || !Fits(Shape(parameters[p]), stack[^below], outside))
                {
                    return null;
                }
            }

            return returns is null ? Next(parameters.Count) : Shape(returns.Value) is { } result ? Next(parameters.Count, result) : null;
        }

        var called = image.Methods.FirstOrDefault(m => m.Token == i.Operand);
        var external = image.Externals.FirstOrDefault(e => e.Token == i.Operand);
        var opaque = external is { OnlyBeforeThrow: true };
        switch (i.Op)
        {
            case ProgramOp.Core:
                return i.Core switch
                {
                    CilOp.Nop => Next(0),
                    CilOp.Ldarg => Push(At(method.Parameters, i.Operand)),
                    CilOp.LdcI4 => Next(0, Slot.I32),
                    CilOp.LdcI8 => Next(0, Slot.I64),
                    CilOp.Dup => stack.Length > 0 && !Top(Slot.Address) ? Next(0, stack[^1]) : null,
                    CilOp.Pop => stack.Length > 0 && Top(Slot.Address) == (i.Operand == ProgramAddresses.Target) ? Next(1) : null,
                    CilOp.ConvI8 => Top(Slot.I32) || Top(Slot.I64) ? Next(1, Slot.I64) : null,
                    CilOp.Br => [((int)i.Operand, stack)],
                    CilOp.Brfalse or CilOp.Brtrue => Top(Slot.I32) || Top(Slot.I64) || Top(Slot.Ref) || Top(Slot.Text) ? Branch(1) : null,
                    CilOp.Beq or CilOp.Bne => numbers || pair == Slot.Ref ? Branch(2) : null,
                    CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt => numbers ? Branch(2) : null,
                    CilOp.Ret => method.Returns is null ? (stack.Length == 0 ? [] : null) : stack.Length == 1 && Store(Shape(method.Returns.Value)) ? [] : null,
                    CilOp.Ceq => numbers || pair == Slot.Ref || isNull ? Next(2, Slot.I32) : null,
                    CilOp.Cgt or CilOp.Clt => numbers ? Next(2, Slot.I32) : null,
                    _ => numbers ? Next(2, pair!.Value) : null,
                };
            case ProgramOp.Starg:
                return Store(At(method.Parameters, i.Operand)) ? Next(1) : null;
            case ProgramOp.Ldloc:
                return Push(At(method.Locals, i.Operand));
            case ProgramOp.Stloc:
                return Store(At(method.Locals, i.Operand)) ? Next(1) : null;
            case ProgramOp.Ldnull:
                return Next(0, i.Operand switch { ProgramAddresses.NoValue => Slot.Optional, ProgramAddresses.Target => Slot.Address, ProgramStrings.Compared => Slot.Nothing, _ => Slot.Ref });
            case ProgramOp.Ldstr:
                return Next(0, Slot.Ref);
            case ProgramOp.Neg or ProgramOp.Not:
                return Top(Slot.I32) || Top(Slot.I64) ? Next(0) : null;
            case ProgramOp.Num or ProgramOp.NumOvf:
                return numbers ? Next(2, pair!.Value) : null;
            case ProgramOp.Shift:
                return Top(Slot.I32, Slot.I32) || Top(Slot.I64, Slot.I32) ? Next(1) : null;
            case ProgramOp.ConvI4 when Top(Slot.Size):
                return Next(1, Slot.I32);
            case ProgramOp.Conv or ProgramOp.ConvI4 or ProgramOp.ConvOvf:
                return Top(Slot.I32) || Top(Slot.I64) ? Next(1, i.Operand == 1 ? Slot.I64 : Slot.I32) : null;
            case ProgramOp.CgtUn or ProgramOp.CltUn:
                return numbers || ((pair == Slot.Ref || isNull) && i.Op == ProgramOp.CgtUn) ? Next(2, Slot.I32) : null;
            case ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn:
                return numbers ? Branch(2) : null;
            case ProgramOp.Switch:
                return Top(Slot.I32) ? i.Targets.Append(i.Next).Select(t => (t, stack[..^1])).ToList() : null;
            case ProgramOp.Ldfld:
                return Field(image, i) is { } read && Top(Slot.Ref) && Shape(read.Kind) is { } value ? Next(1, value) : null;
            case ProgramOp.Stfld:
                return Field(image, i) is { } written && stack.Length > 1 && stack[^2] == Slot.Ref && Store(Shape(written.Kind)) ? Next(2) : null;
            case ProgramOp.Ldsfld:
                return Next(0, Slot.Ref);
            case ProgramOp.Stsfld:
                return Top(Slot.Ref) ? Next(1) : null;
            case ProgramOp.Ldlen:
                return Top(Slot.Ref) ? Next(1, Slot.Size) : null;
            case ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef:
                return Top(Slot.Ref, Slot.I32) ? Next(2, i.Op switch { ProgramOp.LdelemI4 => Slot.I32, ProgramOp.LdelemI8 => Slot.I64, _ => Slot.Ref }) : null;
            case ProgramOp.Isinst or ProgramOp.Castclass:
                return Top(Slot.Ref) ? Next(0) : null;
            case ProgramOp.Ldftn:
                return called is null || NoText(called.Returns is { } made ? [.. called.Parameters, made] : called.Parameters) ? Next(0, Slot.Code) : null;
            case ProgramOp.Throw:
                return Top(Slot.Ref) ? [] : null;
            case ProgramOp.Newobj:
                return called is not null ? Call(called.Parameters.Skip(1).ToList(), ProgramKind.Of(called.Owner), false)
                    : opaque ? Call(external!.Parameters, ProgramKind.Object)
                    : external is { Kind: ExternalKind.DelegateNew } && Top(Slot.Ref, Slot.Code) ? Next(2, Slot.Ref) : null;
            default:
                return called is not null ? Call(called.Parameters, called.Returns, false)
                    : opaque ? Call(external!.Parameters, external.Returns)
                    : external?.Kind switch
                    {
                        ExternalKind.ObjectInit => Call([ProgramKind.Object], null),
                        ExternalKind.DelegateInvoke when i.Op == ProgramOp.Callvirt && NoText(external.Returns is { } answer ? [.. external.Parameters, answer] : external.Parameters)
                            => Call([ProgramKind.Object, .. external.Parameters], external.Returns, false),
                        ExternalKind.ListCount or ExternalKind.ListItem when i.Op == ProgramOp.Callvirt => Call(external.Parameters, external.Returns),
                        ExternalKind.ComparerNew or ExternalKind.SequenceEqual or ExternalKind.ReverseInts or ExternalKind.IteratorEqual when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns),
                        _ => null,
                    };
        }
    }

    private static ProgramField? Field(ProgramImage image, ProgramInstruction i) => image.Fields.FirstOrDefault(f => f.Token == i.Operand);

    /// <summary>
    /// A string and a call out of the assembly have a type but no meaning in the model. They are admitted where only an
    /// exception can follow, so that <c>throw new ArgumentException("...")</c> on an excluded path does not matter.
    /// </summary>
    private static void EndsInThrow(ProgramImage image, Flow flow)
    {
        var returning = new HashSet<int>();
        var before = flow.Successors.SelectMany(s => s.Value.Select(t => (From: s.Key, To: t))).ToLookup(e => e.To, e => e.From);
        var work = new Stack<int>(flow.Successors.Keys.Where(o => flow.Code[o] is { Op: ProgramOp.Core, Core: CilOp.Ret }));
        while (work.TryPop(out var at))
        {
            if (returning.Add(at))
            {
                foreach (var from in before[at])
                {
                    work.Push(from);
                }
            }
        }

        foreach (var offset in returning.Order())
        {
            var i = flow.Code[offset];
            var external = i.Op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj
                ? image.Externals.FirstOrDefault(e => e.Token == i.Operand && e.OnlyBeforeThrow)
                : null;
            if (external is not null || i.Op == ProgramOp.Ldstr)
            {
                throw new Stop($"The method {flow.Method.Name} uses {(external is null ? "a string" : external.Name + ", which is not part of the assembly")} (IL offset {Text(offset)}).", null);
            }
        }
    }

    /// <summary>A virtual call needs a target: an object of a sealed class, or of one that the program creates.</summary>
    private static void Dispatched(ProgramImage image, Flow flow)
    {
        foreach (var offset in flow.Successors.Keys.Order())
        {
            var i = flow.Code[offset];
            if (i.Op == ProgramOp.Callvirt && image.Methods.FirstOrDefault(m => m.Token == i.Operand) is { IsVirtual: true } called && !image.Overrides.Any(o => o.Method == called.Token))
            {
                throw new Stop($"The method {flow.Method.Name} calls {called.Name}, which a derived class can override (IL offset {Text(offset)}).", null);
            }
        }
    }

    /// <summary>The number of paths through a method and everything it calls, at most one more than the limit.</summary>
    private static long Count(ProgramImage image, Dictionary<int, Flow> flows, int method, Dictionary<int, long> known, HashSet<int> running, bool loops, bool counts)
    {
        if (known.TryGetValue(method, out var count))
        {
            return count;
        }

        var flow = flows[method];
        running.Add(method);
        var paths = new Dictionary<int, long>();
        foreach (var offset in InOrder(flow, loops))
        {
            var i = flow.Code[offset];
            // After a jump back the next pass starts; the proof looks at one.
            var after = flow.Successors[offset].Sum(o => paths.GetValueOrDefault(o, 1));
            paths[offset] = Math.Min(MaxPaths + 1, Math.Max(after, 1) * Called(image, i).Select(c =>
                !running.Contains(c.Method) ? Count(image, flows, c.Method, known, running, counts, counts)
                    : c.Open ? 1
                    : throw new Stop(null, $"{flow.Method.Name} calls {flows[c.Method].Method.Name} again before that ends; recursion is not covered")).DefaultIfEmpty(1).Sum());
        }

        running.Remove(method);
        return known[method] = paths[0];
    }

    /// <summary>
    /// The methods an instruction can run. A delegate can hold every method the program makes a delegate of. With several candidates
    /// (<c>Open</c>) one that is already running need not be the one that is called: the symbolic execution knows the object.
    /// </summary>
    private static IEnumerable<(int Method, bool Open)> Called(ProgramImage image, ProgramInstruction i)
    {
        if (i.Op is not (ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj))
        {
            return [];
        }

        var token = (int)i.Operand;
        if (image.Methods.Any(m => m.Token == token))
        {
            var overriding = i.Op == ProgramOp.Callvirt ? image.Overrides.Where(o => o.Method == token).Select(o => o.Target).Distinct().ToList() : [];
            return (overriding.Count > 0 ? overriding : [token]).Select(m => (m, overriding.Count > 1));
        }

        return image.Externals.Any(e => e.Token == token && e.Kind is (ExternalKind.DelegateInvoke or ExternalKind.SequenceEqual))
            ? image.Methods.SelectMany(m => m.Code.Instructions).Where(c => c.Op == ProgramOp.Ldftn).Select(c => (int)c.Operand).Distinct().Select(m => (m, true))
            : [];
    }

    /// <summary>The reachable offsets, every one after all that can follow it. A branch back to an offset on the way is a loop.</summary>
    private static List<int> InOrder(Flow flow, bool loops)
    {
        var order = new List<int>();
        var done = new Dictionary<int, bool>();
        var work = new Stack<(int Offset, bool Leaving)>([(0, false)]);
        while (work.TryPop(out var at))
        {
            if (at.Leaving)
            {
                done[at.Offset] = true;
                order.Add(at.Offset);
                continue;
            }

            if (done.TryGetValue(at.Offset, out var finished))
            {
                if (!finished && !loops)
                {
                    throw new Stop(null, $"{flow.Method.Name} contains a loop; loops are not covered without Spec.Decreases and Spec.Invariant in them");
                }

                continue;
            }

            done[at.Offset] = false;
            work.Push((at.Offset, true));
            foreach (var next in flow.Successors[at.Offset])
            {
                work.Push((next, false));
            }
        }

        return order;
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
