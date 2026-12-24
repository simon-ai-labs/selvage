namespace Selvage.Backend.Lean;

/// <summary>
/// The methods of <c>Nullable</c> that the model describes (ADR-19). IL calls them on the address of the value, and the model has no
/// addresses: a value is a reference to an object nothing changes, no value is null. Here every address whose use follows at once is replaced,
/// as <c>markAddresses</c> in <c>proofs/Selvage/Program/Decode.lean</c> does it. Lean does the same again and trusts none of this.
/// </summary>
public static class ProgramAddresses
{
    /// <summary>The operand of a <c>ldnull</c> that puts an empty <c>Nullable</c> on the stack.</summary>
    public const int NoValue = 1;

    /// <summary>The operand of the <c>ldnull</c> that stands for the address of a variable about to be set, and of the <c>pop</c> that removes it.</summary>
    public const int Target = 2;

    /// <param name="readers">The described methods that read a value.</param>
    /// <param name="constructors">The described constructors.</param>
    /// <returns>The code without addresses, or the instruction that keeps one.</returns>
    public static (ProgramCode Code, ProgramInstruction? Left) Resolve(ProgramCode code, IReadOnlySet<int> readers, IReadOnlySet<int> constructors)
    {
        if (!code.Instructions.Any(i => IsAddress(i.Op) || IsCall(i, readers) || IsCall(i, constructors)))
        {
            return (code, null);
        }

        var jumped = code.Instructions.SelectMany(i => i.Targets.Select(t => (long)t).Concat(IsBranch(i.Op, i.Core) ? [i.Operand] : [])).ToHashSet();
        var result = code.Instructions.ToList();
        for (var at = 0; at + 1 < result.Count; at++)
        {
            Empty(result, at, jumped);
        }

        for (var at = result.Count - 1; at >= 0; at--)
        {
            Store(result, at, constructors, jumped);
        }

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

            var use = at + 1;
            while (use < result.Count && !jumped.Contains(result[use].Offset) && result[use] is { Op: ProgramOp.Core, Core: CilOp.LdcI4 or CilOp.LdcI8 or CilOp.ConvI8 })
            {
                use++;
            }

            if (use == result.Count || jumped.Contains(result[use].Offset) || !IsCall(result[use], readers))
            {
                return (code, i);
            }

            result[at] = i.Op switch
            {
                ProgramOp.Ldarga => i with { Op = ProgramOp.Core, Core = CilOp.Ldarg },
                ProgramOp.Ldloca => i with { Op = ProgramOp.Ldloc },
                _ => i with { Op = ProgramOp.Ldfld },
            };
            at = use;
        }

        return (code with { Instructions = result }, null);
    }

    /// <summary><c>initobj</c> directly behind the address. For a field its object stays on the stack, and the six bytes of <c>initobj</c> are two instructions then.</summary>
    private static void Empty(List<ProgramInstruction> code, int at, HashSet<long> jumped)
    {
        var (address, init) = (code[at], code[at + 1]);
        if (!IsAddress(address.Op) || address.Op == ProgramOp.Initobj || init.Op != ProgramOp.Initobj || jumped.Contains(init.Offset))
        {
            return;
        }

        if (address.Op == ProgramOp.Ldflda)
        {
            code[at] = address with { Op = ProgramOp.Core, Core = CilOp.Nop };
            code[at + 1] = init with { Op = ProgramOp.Ldnull, Operand = NoValue, Next = init.Offset + 1 };
            code.Insert(at + 2, new ProgramInstruction(init.Offset + 1, ProgramOp.Stfld, default, address.Operand, [], init.Next));
            return;
        }

        code[at] = address with { Op = ProgramOp.Ldnull, Operand = NoValue };
        code[at + 1] = init with { Op = address.Op == ProgramOp.Ldarga ? ProgramOp.Starg : ProgramOp.Stloc, Operand = address.Operand };
    }

    /// <summary>
    /// <c>ldloca n; ...; call .ctor</c> without a jump between: makes the value and stores it. The five bytes of the call are three instructions then.
    /// </summary>
    private static void Store(List<ProgramInstruction> code, int at, IReadOnlySet<int> constructors, HashSet<long> jumped)
    {
        if (code[at] is not { Op: ProgramOp.Ldloca } address)
        {
            return;
        }

        for (var use = at + 1; use < code.Count && !jumped.Contains(code[use].Offset); use++)
        {
            var i = code[use];
            if (IsCall(i, constructors))
            {
                code[at] = address with { Op = ProgramOp.Ldnull, Operand = Target };
                code[use] = i with { Op = ProgramOp.Newobj, Next = i.Offset + 1 };
                code.InsertRange(use + 1,
                [
                    new ProgramInstruction(i.Offset + 1, ProgramOp.Stloc, default, address.Operand, [], i.Offset + 2),
                    new ProgramInstruction(i.Offset + 2, ProgramOp.Core, CilOp.Pop, Target, [], i.Next),
                ]);
                return;
            }

            if (IsBranch(i.Op, i.Core) || i.Op is ProgramOp.Switch or ProgramOp.Throw or ProgramOp.Ldloca or ProgramOp.Initobj || i is { Op: ProgramOp.Core, Core: CilOp.Ret })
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
