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

        /// <summary>A struct of the assembly. It is a reference in the model as well.</summary>
        Value,

        /// <summary>A <c>BigInteger</c>: only its members compute with it.</summary>
        Big,

        /// <summary>An array of strings (ADR-29). What is read from it is a string and never a mere reference.</summary>
        Texts,

        /// <summary>
        /// The address of a struct on which its methods run. It can be read, and only its constructor writes through it. It is the last member: this and
        /// every higher number is the address of one variable, counted as in <see cref="ProgramAddresses.OfLocal"/> and <see cref="ProgramAddresses.OfParameter"/>.
        /// </summary>
        This,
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
        // As Program.valid does: where the image is not valid as it is, it may still be one that hands arrays of strings on.
        var analysis = Analyze(image, loops, counts, false);
        return analysis.Invalid is not null && image.HasTexts && Analyze(image, loops, counts, true) is { Invalid: null } handed ? handed : analysis;
    }

    /// <param name="handed">
    /// Whether an array of strings may go on as a mere object, for example as <c>IReadOnlyList&lt;string&gt;</c>. Any object may then be one, so no entry is read
    /// from an array of other objects.
    /// </param>
    private static ProgramAnalysis Analyze(ProgramImage image, bool loops, bool counts, bool handed)
    {
        try
        {
            var flows = image.Methods.Where(m => m.Body.Length > 0).ToDictionary(m => m.Token, m => Follow(image, m, handed));
            foreach (var flow in flows.Values)
            {
                EndsInThrow(image, flow);
                Assigned(image, flow);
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

    /// <summary>What the stack is where two paths meet: a string, where one of them brings a string and the other null (ADR-25).</summary>
    private static Slot[]? Join(Slot[] one, Slot[] other)
    {
        static bool Meets(Slot a, Slot b) => a == b || (a, b) is (Slot.Text or Slot.Texts, Slot.Ref) or (Slot.Ref, Slot.Text or Slot.Texts);
        return one.Length == other.Length && one.Zip(other).All(s => Meets(s.First, s.Second)) ? [.. one.Zip(other, (a, b) => a == Slot.Ref ? b : a)] : null;
    }

    /// <summary>Visits every offset with the stack of the first path that reaches it, and again where another path makes it a wider one.</summary>
    private static Flow Follow(ProgramImage image, ProgramMethod method, bool handed)
    {
        var code = method.Code.Instructions.ToDictionary(i => i.Offset);
        var shapes = new Dictionary<int, Slot[]>();
        var work = new Stack<(int Offset, Slot[] Stack)>([.. method.Code.Regions.Select(r => (r.Handler, r.Catches is null ? Array.Empty<Slot>() : [Slot.Ref])),
            .. method.Code.Regions.Where(r => r.Filter is not null).Select(r => (r.Body, new[] { Slot.Ref })), (0, [])]);
        if (method.Code.MaxStack < 2 && method.Code.Regions.Any(r => r.Filter is { } filter && filter != r.Body))
        {
            throw new Stop($"The method {method.Name} has an invalid path: the test of the type at the start of a filter needs two places on the stack.", null);
        }

        var empty = method.Code.Regions.Select(r => r.Start).ToHashSet();
        while (work.TryPop(out var at))
        {
            Stop Invalid(string what) => new($"The method {method.Name} has an invalid path: {what} (IL offset {Text(at.Offset)}).", null);
            if (shapes.TryGetValue(at.Offset, out var known))
            {
                if (Join(known, at.Stack) is not { } wider)
                {
                    throw Invalid("paths meet here with different values on the stack");
                }

                if (wider.AsSpan().SequenceEqual(known))
                {
                    continue;
                }

                at.Stack = wider;
            }

            if (at.Stack.Length > 0 && empty.Contains(at.Offset))
            {
                throw Invalid("a try starts with values on the stack");
            }

            if (!code.TryGetValue(at.Offset, out var instruction))
            {
                throw Invalid("no instruction starts here");
            }

            if (at.Stack.Length > method.Code.MaxStack)
            {
                throw Invalid("the stack is deeper than the method header allows");
            }

            shapes[at.Offset] = at.Stack;
            if (After(image, method, instruction, at.Stack, handed) is not { } after)
            {
                // C# compares a length with 0 as it is; only the conversion to int gives the model a number.
                var tests = instruction is { Op: ProgramOp.Core, Core: CilOp.Brfalse or CilOp.Brtrue } && at.Stack.AsSpan().EndsWith([Slot.Size]);
                var compares = instruction is { Op: ProgramOp.CgtUn } or { Op: ProgramOp.Core, Core: CilOp.Ceq } && at.Stack.AsSpan().EndsWith([Slot.Size, Slot.I32]);
                throw Invalid("the instruction finds other values than it needs, " + (tests || compares
                    ? "a length of an array that is not converted to int; C# compares it with 0 like that, so write a.Length < 1 or a.Length >= 1" : "or one of a type outside the profile"));
            }

            foreach (var next in after)
            {
                work.Push(next);
            }
        }

        return new Flow(method, code, ProgramRegions.Runs(method.Code, shapes.Keys.ToHashSet()));
    }

    private static Slot? Shape(ProgramImage image, ProgramKind kind) => kind.Shape switch
    {
        ProgramShape.Bool => Slot.I32,
        ProgramShape.Reference when image.Structs.Contains(kind.Class) => Slot.Value,
        ProgramShape.Reference when ProgramOptional.IsClass(kind.Class) => Slot.Optional,
        ProgramShape.Reference when kind.Class == ProgramStrings.Class => Slot.Text,
        ProgramShape.Array when kind.Class == ProgramStrings.Class => Slot.Texts,
        ProgramShape.Reference or ProgramShape.Array or ProgramShape.List => Slot.Ref,
        ProgramShape.BigInteger => Slot.Big,
        _ => kind.IsInteger ? kind.IsWide ? Slot.I64 : Slot.I32 : null,
    };

    /// <summary>Where the instruction continues and with which stack (the last value is on top); <c>null</c> if it is invalid here.</summary>
    private static List<(int Offset, Slot[] Stack)>? After(ProgramImage image, ProgramMethod method, ProgramInstruction i, Slot[] stack, bool handed)
    {
        // Only the described methods of Nullable and string themselves look into the object that stands for the value.
        var inside = ProgramOptional.IsClass(method.Owner) || method.Owner == ProgramStrings.Class;
        Slot? Shape(ProgramKind kind) => ProgramPaths.Shape(image, kind) is var slot && slot is Slot.Optional or Slot.Text && inside ? Slot.Ref : slot;
        // Null is a string as well, and an array of strings. For a method outside the assembly both are objects.
        bool Fits(Slot? want, Slot value, bool outside = false) => want == value || (want is Slot.Text or Slot.Texts && value == Slot.Ref) || (want == Slot.Ref && ((outside && value == Slot.Text) || ((outside || handed) && value == Slot.Texts)));
        bool NoText(IEnumerable<ProgramKind> kinds) => kinds.All(k => Shape(k) is var slot && slot != Slot.Text && (handed || slot != Slot.Texts));
        Slot? At(IReadOnlyList<ProgramKind> kinds, long index) => index < kinds.Count ? Shape(kinds[(int)index]) : null;
        List<(int, Slot[])> Next(int taken, params Slot[] results) => [(i.Next, [.. stack[..^taken], .. results])];
        List<(int, Slot[])>? Push(Slot? slot) => slot is { } s ? Next(0, s) : null;
        List<(int, Slot[])> Branch(int taken) => [((int)i.Operand, stack[..^taken]), (i.Next, stack[..^taken])];
        bool Top(params Slot[] slots) => stack.AsSpan().EndsWith(slots);
        bool Store(Slot? slot) => stack.Length > 0 && Fits(slot, stack[^1]);
        var isNull = Top(Slot.Ref, Slot.Nothing) || Top(Slot.Text, Slot.Nothing) || Top(Slot.Texts, Slot.Nothing);
        // An address on the stack would show what is stored to its variable.
        bool Set(Slot? slot, long variable) => Store(slot) && !stack.Contains(Slot.This + (int)variable);
        var self = Slot.This + (int)ProgramAddresses.OfParameter(0);
        var structs = image.Structs;
        bool OnStruct(ProgramMethod m) => !m.IsStatic && structs.Contains(m.Owner);
        bool Holds(ProgramField f, Slot of) => structs.Contains(f.Owner) ? of is Slot.Value or >= Slot.This : of == Slot.Ref;
        var onThis = OnStruct(method) && i.Operand == 0;
        var pair = stack.Length >= 2 && stack[^1] == stack[^2] ? stack[^1] : (Slot?)null;
        var numbers = pair is Slot.I32 or Slot.I64;
        // Whether two arrays of strings are one object says nothing about the strings in them.
        var objects = pair is Slot.Ref or Slot.Texts || Top(Slot.Ref, Slot.Texts) || Top(Slot.Texts, Slot.Ref);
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

        // ProgramAddresses has made every other call of a constructor a newobj.
        List<(int, Slot[])>? CallOnStruct(ProgramMethod m)
            => m.Returns is not null && stack.Length >= m.Parameters.Count && stack[^m.Parameters.Count] >= Slot.This && Call([.. m.Parameters.Skip(1)], m.Returns, false) is [var (next, after)]
                ? [(next, [.. after[..^2], after[^1]])] : null;

        var called = image.Methods.FirstOrDefault(m => m.Token == i.Operand);
        var external = image.Externals.FirstOrDefault(e => e.Token == i.Operand);
        var opaque = external is { OnlyBeforeThrow: true };
        switch (i.Op)
        {
            case ProgramOp.Core:
                return i.Core switch
                {
                    CilOp.Nop => Next(0),
                    CilOp.Ldarg => onThis ? Next(0, self) : Push(At(method.Parameters, i.Operand)),
                    CilOp.LdcI4 => Next(0, Slot.I32),
                    CilOp.LdcI8 => Next(0, Slot.I64),
                    CilOp.Dup => stack.Length > 0 && !Top(Slot.Address) ? Next(0, stack[^1]) : null,
                    CilOp.Pop => stack.Length > 0 && Top(Slot.Address) == (i.Operand == ProgramAddresses.Target) ? Next(1) : null,
                    CilOp.ConvI8 => Top(Slot.I32) || Top(Slot.I64) ? Next(1, Slot.I64) : null,
                    CilOp.Br => [((int)i.Operand, stack)],
                    CilOp.Brfalse or CilOp.Brtrue => Top(Slot.I32) || Top(Slot.I64) || Top(Slot.Ref) || Top(Slot.Text) || Top(Slot.Texts) ? Branch(1) : null,
                    CilOp.Beq or CilOp.Bne => numbers || objects ? Branch(2) : null,
                    CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt => numbers ? Branch(2) : null,
                    CilOp.Ret => method.Returns is null ? (stack.Length == 0 ? [] : null) : stack.Length == 1 && Store(Shape(method.Returns.Value)) ? [] : null,
                    CilOp.Ceq => numbers || objects || isNull ? Next(2, Slot.I32) : null,
                    CilOp.Cgt or CilOp.Clt => numbers ? Next(2, Slot.I32) : null,
                    _ => numbers ? Next(2, pair!.Value) : null,
                };
            case ProgramOp.Starg:
                return !onThis && Set(At(method.Parameters, i.Operand), ProgramAddresses.OfParameter(i.Operand)) ? Next(1) : null;
            case ProgramOp.Ldloc:
                return Push(At(method.Locals, i.Operand));
            case ProgramOp.Stloc:
                return Set(At(method.Locals, i.Operand), ProgramAddresses.OfLocal(i.Operand)) ? Next(1) : null;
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
                return Field(image, i) is { } read && stack.Length > 0 && Holds(read, stack[^1]) && Shape(read.Kind) is { } value ? Next(1, value) : null;
            case ProgramOp.Stfld:
                // Only the constructor of a struct writes to it, and only to the one it makes.
                return Field(image, i) is { } written && stack.Length > 1 && Store(Shape(written.Kind)) && Holds(written, stack[^2])
                    && (!structs.Contains(written.Owner) || (stack[^2] == self && OnStruct(method) && method.Returns is null && written.Owner == method.Owner)) ? Next(2) : null;
            case ProgramOp.Ldsfld:
                return Next(0, Slot.Ref);
            case ProgramOp.Stsfld:
                return Top(Slot.Ref) ? Next(1) : null;
            case ProgramOp.Ldlen:
                return Top(Slot.Ref) || Top(Slot.Texts) ? Next(1, Slot.Size) : null;
            case ProgramOp.LdelemRef when Top(Slot.Texts, Slot.I32):
                return Next(2, Slot.Text);
            case ProgramOp.Ldelem:
                return Top(Slot.Ref, Slot.I32) ? Next(2, Slot.I32) : null;
            case ProgramOp.Newarr:
                return Top(Slot.I32) && image.Entries.TryGetValue((int)i.Operand, out var entry) && Shape(ProgramKind.ArrayOf(entry)) is { } array ? Next(1, array) : null;
            case ProgramOp.Stelem:
                return Top(Slot.Ref, Slot.I32, i.Operand == 1 ? Slot.I64 : Slot.I32) ? Next(3) : null;
            // A string goes only into an array of strings, so that no other load brings it back as a reference.
            case ProgramOp.StelemRef:
                return Top(Slot.Ref, Slot.I32, Slot.Ref) || Top(Slot.Texts, Slot.I32, Slot.Ref) || Top(Slot.Texts, Slot.I32, Slot.Text) ? Next(3) : null;
            case ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef:
                return Top(Slot.Ref, Slot.I32) && !(handed && i.Op == ProgramOp.LdelemRef) ? Next(2, i.Op switch { ProgramOp.LdelemI4 => Slot.I32, ProgramOp.LdelemI8 => Slot.I64, _ => Slot.Ref }) : null;
            case ProgramOp.Isinst or ProgramOp.Castclass:
                return Top(Slot.Ref) ? Next(0) : null;
            case ProgramOp.Ldftn:
                return called is null || NoText(called.Returns is { } made ? [.. called.Parameters, made] : called.Parameters) ? Next(0, Slot.Code) : null;
            case ProgramOp.CaughtIs:
                return Top(Slot.Ref) ? Next(1, Slot.I32) : null;
            case ProgramOp.Endfilter:
                // Its handler starts with the exception on the stack, whatever leads to it.
                return stack is [Slot.I32] ? [] : null;
            case ProgramOp.Leave:
                return [((int)i.Operand, [])];
            case ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.ThrowNull:
                return [];
            case ProgramOp.Throw:
                return Top(Slot.Ref) ? [] : null;
            case ProgramOp.AsThis:
                return Top(Slot.Value) ? Next(1, Slot.This + (int)i.Operand) : null;
            case ProgramOp.Newobj:
                return called is not null ? Call(called.Parameters.Skip(1).ToList(), ProgramKind.Of(called.Owner), false)
                    : opaque ? Call(external!.Parameters, ProgramKind.Object)
                    : external is { Kind: ExternalKind.DelegateNew } && Top(Slot.Ref, Slot.Code) ? Next(2, Slot.Ref) : null;
            default:
                return called is not null && OnStruct(called) ? i.Op == ProgramOp.Call ? CallOnStruct(called) : null
                    : called is not null ? Call(called.Parameters, called.Returns, false)
                    : opaque ? Call(external!.Parameters, external.Returns)
                    : external?.Kind switch
                    {
                        ExternalKind.ObjectInit => Call([ProgramKind.Object], null),
                        ExternalKind.DelegateInvoke when i.Op == ProgramOp.Callvirt && NoText(external.Returns is { } answer ? [.. external.Parameters, answer] : external.Parameters)
                            => Call([ProgramKind.Object, .. external.Parameters], external.Returns, false),
                        ExternalKind.Join or ExternalKind.JoinAll or ExternalKind.Character when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns, false),
                        ExternalKind.ListCount or ExternalKind.ListItem when i.Op == ProgramOp.Callvirt => Call(external.Parameters, external.Returns),
                        ExternalKind.ComparerNew or ExternalKind.SequenceEqual or ExternalKind.ReverseInts or ExternalKind.IteratorEqual when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns),
                        ExternalKind.BigInteger when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns, false),
                        _ => null,
                    };
        }
    }

    private static ProgramField? Field(ProgramImage image, ProgramInstruction i) => image.Fields.FirstOrDefault(f => f.Token == i.Operand);

    /// <summary>
    /// A local variable that holds a struct starts with zeros, which the model does not say: there it would be null. C# sets every variable before
    /// it reads it; code that does not is refused.
    /// </summary>
    private static void Assigned(ProgramImage image, Flow flow)
    {
        var locals = flow.Method.Locals.Select((k, i) => (Kind: k, Index: (long)i)).Where(l => Shape(image, l.Kind) == Slot.Value).Select(l => l.Index).ToHashSet();
        var known = new Dictionary<int, HashSet<long>>();
        var work = new Stack<(int Offset, HashSet<long> Set)>(locals.Count == 0 ? [] : [(0, [])]);
        while (work.TryPop(out var at))
        {
            // Only what every path to the instruction has set counts.
            if (known.TryGetValue(at.Offset, out var before))
            {
                if (before.IsSubsetOf(at.Set))
                {
                    continue;
                }

                at.Set.IntersectWith(before);
            }

            known[at.Offset] = at.Set;
            var i = flow.Code[at.Offset];
            if (i.Op == ProgramOp.Ldloc && locals.Contains(i.Operand) && !at.Set.Contains(i.Operand))
            {
                throw new Stop($"The method {flow.Method.Name} reads a struct in a local variable that it has not set on every path (IL offset {Text(at.Offset)}).", null);
            }

            foreach (var next in flow.Successors[at.Offset])
            {
                work.Push((next, i.Op == ProgramOp.Stloc ? [.. at.Set, i.Operand] : [.. at.Set]));
            }

            // An exception comes before the instruction has stored anything.
            foreach (var handler in ProgramRegions.Handlers(flow.Method.Code, at.Offset))
            {
                work.Push((handler, [.. at.Set]));
            }
        }
    }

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
            var after = Math.Max(After(flow, i).Sum(o => paths.GetValueOrDefault(o, 1)), 1);
            var called = Called(image, i).Select(c =>
                !running.Contains(c.Method) ? Count(image, flows, c.Method, known, running, counts, counts)
                    : c.Open ? 1
                    : throw new Stop(null, $"{flow.Method.Name} calls {flows[c.Method].Method.Name} again before that ends; recursion is not covered")).DefaultIfEmpty(1).Sum();
            if (i.Op is ProgramOp.Call or ProgramOp.Callvirt && Joined(image, (int)i.Operand))
            {
                // One path goes on after a joined call. The others end inside it, or in the exception it ends in, which each of them can take to a handler.
                var handled = after - flow.Successors[offset].Sum(o => paths.GetValueOrDefault(o, 1));
                paths[offset] = Math.Min(MaxPaths + 1, after - handled + Math.Max(called * handled, called - 1));
                continue;
            }

            paths[offset] = Math.Min(MaxPaths + 1, after * called);
        }

        running.Remove(method);
        return known[method] = paths[0];
    }

    /// <summary>
    /// Whether the proof goes on once after this call: the method answers yes or no and only reads (ADR-38). <c>SFrame.joins</c> in
    /// <c>proofs/Selvage/Program/Symbolic.lean</c> holds for each such call.
    /// </summary>
    private static bool Joined(ProgramImage image, int token)
        => image.Methods.FirstOrDefault(m => m.Token == token) is { IsVirtual: false, Returns: { Shape: ProgramShape.Bool } } called
            && called.Code.Instructions.Any(i => i is { Op: ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn or ProgramOp.Switch }
                or { Op: ProgramOp.Core, Core: CilOp.Brfalse or CilOp.Brtrue or CilOp.Beq or CilOp.Bne or CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt })
            && Quiet(image, token, 3);

    /// <summary>
    /// The method, and what it calls up to this depth, makes and changes no object, handles no exception, and none of its instructions can throw because of a
    /// number, an index or a cast. It can still meet a null reference: that is one more thing to show where the call is, not one more way to go on.
    /// </summary>
    private static bool Quiet(ProgramImage image, int token, int depth)
        => depth > 0 && image.Methods.FirstOrDefault(m => m.Token == token) is { IsVirtual: false } method && method.Code.Regions.Count == 0 && method.Code.Instructions.All(i => i.Op switch
        {
            ProgramOp.Call or ProgramOp.Callvirt => Quiet(image, (int)i.Operand, depth - 1),
            ProgramOp.Core => i.Core is not (CilOp.AddOvf or CilOp.SubOvf or CilOp.MulOvf),
            ProgramOp.Num or ProgramOp.NumOvf or ProgramOp.ConvOvf or ProgramOp.Stfld or ProgramOp.Stsfld or ProgramOp.Newobj or ProgramOp.Castclass
                or ProgramOp.Ldlen or ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef
                or ProgramOp.Newarr or ProgramOp.Ldelem or ProgramOp.Stelem or ProgramOp.StelemRef => false,
            _ => true,
        });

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

    /// <summary>What can follow an instruction, with the handlers an exception it raises can come to.</summary>
    private static IEnumerable<int> After(Flow flow, ProgramInstruction i)
        => CanRaise(i) ? flow.Successors[i.Offset].Concat(ProgramRegions.Handlers(flow.Method.Code, i.Offset)).Distinct() : flow.Successors[i.Offset];

    [Verify]
    private static bool CanRaise(ProgramInstruction i)
    {
        Spec.Requires(i != null);
        // Not named here is what never throws.
        Spec.Ensures((bool r) => !r || (i.Op != ProgramOp.Starg && i.Op != ProgramOp.Ldloc && i.Op != ProgramOp.Stloc && i.Op != ProgramOp.Ldnull && i.Op != ProgramOp.Conv && i.Op != ProgramOp.Isinst && i.Op != ProgramOp.Leave));
        Spec.Ensures((bool r) => r || (i.Op != ProgramOp.Call && i.Op != ProgramOp.Newobj && i.Op != ProgramOp.Throw && i.Op != ProgramOp.Rethrow && i.Op != ProgramOp.Endfinally && i.Op != ProgramOp.Endfilter));
        Spec.Ensures((bool r) => i.Op != ProgramOp.Core || r == (i.Core == CilOp.AddOvf || i.Core == CilOp.SubOvf || i.Core == CilOp.MulOvf));

        return i.Op switch
        {
            ProgramOp.Core => i.Core is CilOp.AddOvf or CilOp.SubOvf or CilOp.MulOvf,
            ProgramOp.Num or ProgramOp.NumOvf or ProgramOp.ConvOvf or ProgramOp.Ldfld or ProgramOp.Stfld or ProgramOp.Newobj or ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Throw or ProgramOp.ThrowNull
                or ProgramOp.Rethrow or ProgramOp.Endfinally or ProgramOp.Endfilter or ProgramOp.Ldlen or ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef or ProgramOp.Castclass
                or ProgramOp.Newarr or ProgramOp.Ldelem or ProgramOp.Stelem or ProgramOp.StelemRef => true,
            _ => false,
        };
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
            foreach (var next in After(flow, flow.Code[at.Offset]))
            {
                work.Push((next, false));
            }
        }

        return order;
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
