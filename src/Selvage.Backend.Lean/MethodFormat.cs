namespace Selvage.Backend.Lean;

/// <summary>
/// The numbers in the header and the operands of a method body (ECMA-335 II.25.4 and III.1.2), as decisions over single bytes. Both decoders and
/// the extractor use them; each is proven in the build (ADR-16). Lean decodes every body again and trusts none of it.
/// </summary>
public static class MethodFormat
{
    /// <summary>The bytes of a fat header; Selvage reads no other size.</summary>
    public const int FatHeader = 12;

    /// <summary>Whether the first byte starts a tiny header, which is this byte alone.</summary>
    [Verify]
    public static bool IsTiny(byte first)
    {
        Spec.Ensures((bool r) => r == ((first & 3) == 2));

        return (first & 3) == 2;
    }

    /// <summary>Whether the first byte starts a fat header.</summary>
    [Verify]
    public static bool IsFat(byte first)
    {
        Spec.Ensures((bool r) => r == ((first & 3) == 3));

        return (first & 3) == 3;
    }

    /// <summary>The bytes of code after a tiny header.</summary>
    [Verify]
    public static int TinyCode(byte first)
    {
        Spec.Ensures((int r) => r == first / 4);
        Spec.Ensures((int r) => r >= 0 && r <= 63);

        return first >> 2;
    }

    /// <summary>Whether more sections follow the code, such as exception handlers, or the header names a flag no compiler writes there.</summary>
    [Verify]
    public static bool HasSections(byte first)
    {
        Spec.Ensures((bool r) => r == ((first & 4) != 0 || (first & 8) != 0));

        return (first & 0x0C) != 0;
    }

    /// <summary>Whether the runtime sets the local variables to zero before the first instruction.</summary>
    [Verify]
    public static bool InitializesLocals(byte first)
    {
        Spec.Ensures((bool r) => r == ((first & 16) == 16));

        return (first & 0x10) != 0;
    }

    /// <summary>The size of a fat header in bytes. Its second byte counts words of four bytes in the upper half.</summary>
    [Verify]
    public static int HeaderSize(byte second)
    {
        Spec.Ensures((int r) => r == second / 16 * 4);
        Spec.Ensures((int r) => r >= 0 && r <= 60);

        return (second >> 4) * 4;
    }

    /// <summary>The bytes an operand takes; a switch has its table on top.</summary>
    [Verify]
    public static int Width(CilOperand operand)
    {
        Spec.Requires(operand >= CilOperand.None && operand <= CilOperand.LongBranch);
        Spec.Ensures((int r) => r == (operand == CilOperand.None ? 0 : operand == CilOperand.Int8 || operand == CilOperand.UInt8 || operand == CilOperand.ShortBranch ? 1
            : operand == CilOperand.Int64 ? 8 : 4));

        return operand switch
        {
            CilOperand.None => 0,
            CilOperand.Int8 or CilOperand.UInt8 or CilOperand.ShortBranch => 1,
            CilOperand.Int32 or CilOperand.LongBranch => 4,
            _ => 8,
        };
    }

    /// <summary>The bytes an opcode takes: those with the prefix 0xFE have two.</summary>
    [Verify]
    public static int OpcodeSize(int opcode)
    {
        Spec.Requires(opcode >= 0 && opcode <= 65_535);
        Spec.Ensures((int r) => r == (opcode <= 255 ? 1 : 2));

        return opcode > 0xFF ? 2 : 1;
    }

    /// <summary>Whether an instruction can jump to the place its operand names, and that lies before the method.</summary>
    [Verify]
    public static bool JumpsOut(CilOperand operand, long target)
    {
        Spec.Ensures((bool r) => r == ((operand == CilOperand.ShortBranch || operand == CilOperand.LongBranch) && target < 0L));

        return operand is CilOperand.ShortBranch or CilOperand.LongBranch && target < 0;
    }

    /// <summary>Whether the token names a row of the table of methods: 0x06 and a row that is not zero.</summary>
    [Verify]
    public static bool IsMethodToken(int token)
    {
        Spec.Ensures((bool r) => r == (token >= 100_663_297 && token <= 117_440_511));

        return token is > 0x06000000 and <= 0x06FFFFFF;
    }

    /// <summary>
    /// Whether a call of the method runs its IL and nothing else. The flags let through (NoInlining, NoOptimization, AggressiveInlining and
    /// AggressiveOptimization: 8 + 64 + 256 + 512) only tell the JIT how to compile it; bit 13 of the attributes is PinvokeImpl.
    /// </summary>
    /// <param name="implementation">The implementation flags (ECMA-335 II.23.1.11).</param>
    /// <param name="attributes">The attributes (ECMA-335 II.23.1.10).</param>
    [Verify]
    public static bool RunsOnlyItsIl(int implementation, int attributes)
    {
        Spec.Ensures((bool r) => r == ((implementation & ~840) == 0 && (attributes & 8_192) == 0));

        const int harmless = (int)(MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization | MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization);
        return (implementation & ~harmless) == 0 && (attributes & (int)MethodAttributes.PinvokeImpl) == 0;
    }

    /// <summary>The values an instruction takes from the stack.</summary>
    [Verify]
    public static int Takes(CilOp op)
    {
        Spec.Ensures((int r) => r >= 0 && r <= 2);
        Spec.Ensures((int r) => (r == 0) == (op == CilOp.Nop || op == CilOp.Ldarg || op == CilOp.LdcI4 || op == CilOp.LdcI8 || op == CilOp.Br));
        Spec.Ensures((int r) => (r == 1) == (op == CilOp.Dup || op == CilOp.Pop || op == CilOp.ConvI8 || op == CilOp.Brfalse || op == CilOp.Brtrue || op == CilOp.Ret));

        return op switch
        {
            CilOp.Nop or CilOp.Ldarg or CilOp.LdcI4 or CilOp.LdcI8 or CilOp.Br => 0,
            CilOp.Dup or CilOp.Pop or CilOp.ConvI8 or CilOp.Brfalse or CilOp.Brtrue or CilOp.Ret => 1,
            _ => 2,
        };
    }

    /// <summary>Whether values of the shape are integers.</summary>
    [Verify]
    public static bool IsInteger(ProgramShape shape)
    {
        Spec.Ensures((bool r) => r == (shape == ProgramShape.Int32 || shape == ProgramShape.Int64 || shape == ProgramShape.SByte || shape == ProgramShape.Byte
            || shape == ProgramShape.Int16 || shape == ProgramShape.UInt16 || shape == ProgramShape.UInt32 || shape == ProgramShape.UInt64));

        return shape is >= ProgramShape.Int32 and <= ProgramShape.UInt64;
    }

    /// <summary>Whether a value of the shape takes 64 bits on the stack.</summary>
    [Verify]
    public static bool IsWide(ProgramShape shape)
    {
        Spec.Ensures((bool r) => r == (shape == ProgramShape.Int64 || shape == ProgramShape.UInt64));

        return shape is ProgramShape.Int64 or ProgramShape.UInt64;
    }

    /// <summary>Whether a method outside the assembly is known by its types alone, so that nothing but a throw may follow it.</summary>
    [Verify]
    public static bool OnlyBeforeThrow(ExternalKind kind)
    {
        Spec.Ensures((bool r) => r == (kind == ExternalKind.Opaque || kind == ExternalKind.Exception));

        return kind is ExternalKind.Opaque or ExternalKind.Exception;
    }
}

/// <summary>What the end of a process says about the tool. Nothing but a process that ran to its end with code 0 is a success.</summary>
public static class ToolRun
{
    [Verify]
    public static ToolOutcome Outcome(bool started, bool timedOut, int exitCode)
    {
        Spec.Ensures((ToolOutcome r) => r == (!started ? ToolOutcome.NotFound : timedOut ? ToolOutcome.TimedOut : exitCode == 0 ? ToolOutcome.Ok : ToolOutcome.Failed));

        return !started ? ToolOutcome.NotFound : timedOut ? ToolOutcome.TimedOut : exitCode != 0 ? ToolOutcome.Failed : ToolOutcome.Ok;
    }

    /// <summary>128 + SIGKILL: somebody else ended the process. Most often it is the system, when the memory of the machine is used up. It says nothing about the rule (ADR-72).</summary>
    [Verify]
    public static bool IsOutOfMemory(int exitCode)
    {
        Spec.Ensures((bool r) => r == (exitCode == 137));

        return exitCode == 128 + 9;
    }

    /// <summary>The threads of the second kernel: those of the machine, at most four.</summary>
    [Verify]
    public static int Threads(int processors)
    {
        Spec.Requires(processors >= 1);
        Spec.Ensures((int r) => r >= 1 && r <= 4 && r <= processors && (r == 4 || r == processors));

        return processors < 4 ? processors : 4;
    }

    /// <summary>Whether Lean is there after the installation.</summary>
    [Verify]
    public static bool IsReady(LeanInstallOutcome outcome)
    {
        Spec.Ensures((bool r) => r == (outcome == LeanInstallOutcome.Installed || outcome == LeanInstallOutcome.AlreadyPresent));

        return outcome is LeanInstallOutcome.Installed or LeanInstallOutcome.AlreadyPresent;
    }
}
