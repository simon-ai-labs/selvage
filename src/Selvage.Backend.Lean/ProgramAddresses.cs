namespace Selvage.Backend.Lean;

/// <summary>
/// The methods of <c>Nullable</c> that the model describes (ADR-20). IL calls them on the address of the value, and the model has no
/// addresses: a value is a reference to an object nothing changes, no value is null. Here every address whose use follows at once is replaced,
/// as <c>markAddresses</c> in <c>proofs/Selvage/Program/Decode.lean</c> does it. Lean does the same again and trusts none of this.
/// The address of a variable that holds a struct of the assembly (ADR-23) is the value in it; <see cref="ProgramPaths"/> refuses a store while it is in use.
/// <c>BigInteger</c> is a value of its own (ADR-36), whose <c>IsZero</c> and <c>IsOne</c> are read like the members of a <c>Nullable</c>.
/// </summary>
public static class ProgramAddresses
{
    /// <summary>The operand of a <c>ldnull</c> that puts an empty <c>Nullable</c> on the stack.</summary>
    public const int NoValue = 1;

    /// <summary>The operand of the <c>ldnull</c> that stands for the address of a variable about to be set, and of the <c>pop</c> that removes it.</summary>
    public const int Target = 2;

    /// <summary>The operand of <see cref="ProgramOp.AsThis"/> and <see cref="ProgramOp.Unset"/> for a local variable: the even numbers.</summary>
    [Verify]
    public static long OfLocal(long index)
    {
        Spec.Requires(index >= 0L && index <= 65535L);
        Spec.Ensures((long r) => r == index + index);

        return 2 * index;
    }

    /// <summary>The operand of <see cref="ProgramOp.AsThis"/> and <see cref="ProgramOp.Unset"/> for a parameter: the odd numbers.</summary>
    [Verify]
    public static long OfParameter(long index)
    {
        Spec.Requires(index >= 0L && index <= 65535L);
        Spec.Ensures((long r) => r == index + index + 1L);

        return (2 * index) + 1;
    }

    /// <summary>The structs of the assembly a method uses.</summary>
    /// <param name="Types">Their tokens.</param>
    /// <param name="Readers">Their instance methods with a result.</param>
    /// <param name="Constructors">Their constructors.</param>
    /// <param name="Parameters">The parameters of the method.</param>
    /// <param name="Locals">Its local variables.</param>
    public sealed record Structs(IReadOnlySet<int> Types, IReadOnlySet<int> Readers, IReadOnlySet<int> Constructors, IReadOnlyList<ProgramKind> Parameters, IReadOnlyList<ProgramKind> Locals)
    {
        /// <summary>Whether the instruction takes the address of a variable that holds a struct.</summary>
        public bool Holds(ProgramInstruction address)
            => address.Op switch { ProgramOp.Ldarga => Parameters, ProgramOp.Ldloca => Locals, _ => null } is { } variables && address.Operand < variables.Count
                && variables[(int)address.Operand] is { Shape: ProgramShape.Reference } kind && Types.Contains(kind.Class);

        public static Structs None { get; } = new(new HashSet<int>(), new HashSet<int>(), new HashSet<int>(), [], []);
    }

    /// <param name="readers">The described methods that read a value.</param>
    /// <param name="constructors">The described constructors.</param>
    /// <param name="zeros">The types for which <c>initobj</c> makes the zero the table states for the token.</param>
    /// <param name="defaults">Those of <paramref name="readers"/> that take one argument. Behind the address may then stand the load of a variable, as C# writes it for <c>a ?? b</c>. For a method without
    /// an argument the loaded value would be what it is called on.</param>
    /// <returns>The code without addresses, or the instruction that keeps one.</returns>
    public static (ProgramCode Code, ProgramInstruction? Left) Resolve(ProgramCode code, IReadOnlySet<int> readers, IReadOnlySet<int> constructors, Structs? structs = null, IReadOnlySet<int>? zeros = null,
        IReadOnlySet<int>? defaults = null)
    {
        structs ??= Structs.None;
        defaults ??= Structs.None.Types;
        if (!code.Instructions.Any(i => IsAddress(i.Op) || IsCall(i, readers) || IsCall(i, constructors)))
        {
            return (code, null);
        }

        var jumped = Jumped(code);
        var result = code.Instructions.ToList();
        for (var at = 0; at + 1 < result.Count; at++)
        {
            Empty(result, at, structs.Types, zeros ?? Structs.None.Types, jumped);
        }

        // What is read at once cannot be the place of a new value.
        This(result, structs, i => i.Op == ProgramOp.Ldfld || IsCall(i, structs.Readers));
        var made = constructors.Concat(structs.Constructors).ToHashSet();
        for (var at = result.Count - 1; at >= 0; at--)
        {
            Store(result, at, made, structs, jumped);
        }

        This(result, structs, _ => true);

        for (var at = 0; at < result.Count; at++)
        {
            var i = result[at];
            if (IsCall(i, readers) || IsCall(i, constructors) || i.Op == ProgramOp.Initobj)
            {
                return (code, i);
            }

            if (!IsAddress(i.Op))
            {
                continue;
            }

            if (at + 2 < result.Count && result[at + 1] is { Op: ProgramOp.Ldloc } or { Op: ProgramOp.Core, Core: CilOp.Ldarg } && IsCall(result[at + 2], defaults)
                && !jumped.Contains(result[at + 1].Offset) && !jumped.Contains(result[at + 2].Offset))
            {
                result[at] = Read(i);
                at += 2;
                continue;
            }

            var use = at + 1;
            while (use < result.Count && !jumped.Contains(result[use].Offset) && result[use] is { Op: ProgramOp.Core, Core: CilOp.LdcI4 or CilOp.LdcI8 or CilOp.ConvI8 })
            {
                use++;
            }

            if (use == result.Count || jumped.Contains(result[use].Offset) || !IsCall(result[use], readers))
            {
                return (code, i);
            }

            result[at] = Read(i);
            at = use;
        }

        return (code with { Instructions = result }, null);
    }

    /// <summary>The value of a variable that holds a struct, in place of its address, if the instruction behind it is one of <paramref name="next"/>. The two bytes are two instructions then.</summary>
    private static void This(List<ProgramInstruction> code, Structs structs, Func<ProgramInstruction, bool> next)
    {
        for (var at = 0; at + 1 < code.Count; at++)
        {
            var i = code[at];
            if (structs.Holds(i) && next(code[at + 1]))
            {
                code[at] = Read(i) with { Next = i.Offset + 1 };
                code.Insert(at + 1, new ProgramInstruction(i.Offset + 1, ProgramOp.AsThis, default, i.Op == ProgramOp.Ldarga ? OfParameter(i.Operand) : OfLocal(i.Operand), [], i.Next));
            }
        }
    }

    /// <summary>The instruction that reads what the address names.</summary>
    [Verify]
    internal static ProgramInstruction Read(ProgramInstruction address)
    {
        Spec.Requires(address != null);
        Spec.Ensures((ProgramInstruction r) => r.Operand == address.Operand && r.Offset == address.Offset && r.Next == address.Next);
        Spec.Ensures((ProgramInstruction r) => r.Op == (address.Op == ProgramOp.Ldarga ? ProgramOp.Core : address.Op == ProgramOp.Ldloca ? ProgramOp.Ldloc : ProgramOp.Ldfld));
        Spec.Ensures((ProgramInstruction r) => address.Op != ProgramOp.Ldarga || r.Core == CilOp.Ldarg);

        return address.Op switch
        {
            ProgramOp.Ldarga => address with { Op = ProgramOp.Core, Core = CilOp.Ldarg },
            ProgramOp.Ldloca => address with { Op = ProgramOp.Ldloc },
            _ => address with { Op = ProgramOp.Ldfld },
        };
    }

    /// <summary>The offsets a jump leads to.</summary>
    public static HashSet<long> Jumped(ProgramCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return code.Instructions.SelectMany(i => i.Targets.Select(t => (long)t).Concat(i.Op == ProgramOp.Leave || IsBranch(i.Op, i.Core) ? [i.Operand] : [])).ToHashSet();
    }

    /// <summary><c>initobj</c> directly behind the address. For a field its object stays on the stack, and the six bytes of <c>initobj</c> are two instructions then.</summary>
    private static void Empty(List<ProgramInstruction> code, int at, IReadOnlySet<int> structs, IReadOnlySet<int> zeros, HashSet<long> jumped)
    {
        var (address, init) = (code[at], code[at + 1]);
        if (!IsAddress(address.Op) || address.Op == ProgramOp.Initobj || init.Op != ProgramOp.Initobj || jumped.Contains(init.Offset))
        {
            return;
        }

        // A Nullable without a value, a new struct with zeros, or the zero of BigInteger.
        var type = (int)init.Operand;
        var (make, operand) = structs.Contains(type) ? (ProgramOp.Newobj, ProgramStruct.Zero(type)) : zeros.Contains(type) ? (ProgramOp.Call, type) : (ProgramOp.Ldnull, NoValue);
        if (address.Op == ProgramOp.Ldflda)
        {
            code[at] = address with { Op = ProgramOp.Core, Core = CilOp.Nop };
            code[at + 1] = init with { Op = make, Operand = operand, Next = init.Offset + 1 };
            code.Insert(at + 2, new ProgramInstruction(init.Offset + 1, ProgramOp.Stfld, default, address.Operand, [], init.Next));
            return;
        }

        code[at] = address with { Op = make, Operand = operand };
        code[at + 1] = init with { Op = address.Op == ProgramOp.Ldarga ? ProgramOp.Starg : ProgramOp.Stloc, Operand = address.Operand };
    }

    /// <summary>
    /// <c>ldloca n; ...; call .ctor</c> without a jump between: makes the value and stores it. The five bytes of the call are four instructions then.
    /// The same for a parameter that holds a struct. The variable loses its value first: a constructor that throws leaves there what it has written so far.
    /// </summary>
    private static void Store(List<ProgramInstruction> code, int at, IReadOnlySet<int> constructors, Structs structs, HashSet<long> jumped)
    {
        var address = code[at];
        if (address.Op != ProgramOp.Ldloca && !structs.Holds(address))
        {
            return;
        }

        for (var use = at + 1; use < code.Count && !jumped.Contains(code[use].Offset); use++)
        {
            var i = code[use];
            if (IsCall(i, constructors))
            {
                code[at] = address with { Op = ProgramOp.Ldnull, Operand = Target };
                var (store, variable) = address.Op == ProgramOp.Ldarga ? (ProgramOp.Starg, OfParameter(address.Operand)) : (ProgramOp.Stloc, OfLocal(address.Operand));
                code[use] = i with { Op = ProgramOp.Unset, Operand = variable, Next = i.Offset + 1 };
                code.InsertRange(use + 1,
                [
                    i with { Offset = i.Offset + 1, Op = ProgramOp.Newobj, Next = i.Offset + 2 },
                    new ProgramInstruction(i.Offset + 2, store, default, address.Operand, [], i.Offset + 3),
                    new ProgramInstruction(i.Offset + 3, ProgramOp.Core, CilOp.Pop, Target, [], i.Next),
                ]);
                return;
            }

            if (IsBranch(i.Op, i.Core) || i.Op is ProgramOp.Switch or ProgramOp.Throw or ProgramOp.Leave or ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.Endfilter or ProgramOp.Ldloca or ProgramOp.Initobj || i is { Op: ProgramOp.Core, Core: CilOp.Ret })
            {
                return;
            }
        }
    }

    [Verify]
    public static bool IsAddress(ProgramOp op)
    {
        Spec.Ensures((bool r) => r == (op == ProgramOp.Ldarga || op == ProgramOp.Ldloca || op == ProgramOp.Ldflda || op == ProgramOp.Initobj));

        return op is ProgramOp.Ldarga or ProgramOp.Ldloca or ProgramOp.Ldflda or ProgramOp.Initobj;
    }

    private static bool IsCall(ProgramInstruction i, IReadOnlySet<int> methods) => i.Op == ProgramOp.Call && methods.Contains((int)i.Operand);

    /// <summary>Whether the operand of the instruction is the offset of its target.</summary>
    [Verify]
    public static bool IsBranch(ProgramOp op, CilOp core)
    {
        Spec.Ensures((bool r) => r == (op == ProgramOp.BgeUn || op == ProgramOp.BgtUn || op == ProgramOp.BleUn || op == ProgramOp.BltUn || (op == ProgramOp.Core && core >= CilOp.Br && core <= CilOp.Blt)));

        return op is >= ProgramOp.BgeUn and <= ProgramOp.BltUn || (op == ProgramOp.Core && core is >= CilOp.Br and <= CilOp.Blt);
    }
}
