namespace Selvage.Cli.Pipeline;

/// <summary>Decisions of the command line over plain values, each proven in the build (ADR-16).</summary>
public static class RunDecisions
{
    /// <summary>The exit code of a release run. Whatever was wrong in either run, nothing was accepted.</summary>
    /// <param name="worst">The largest exit code of the two runs.</param>
    [Verify]
    public static int AcceptanceCode(int worst, int differences)
    {
        Spec.Ensures((int r) => r == (worst == 0 && differences == 0 ? 0 : 4));

        return worst == ExitCodes.Fulfilled && differences == 0 ? ExitCodes.Fulfilled : ExitCodes.TechnicalError;
    }

    /// <summary>Whether <c>--timeout</c> may have this value: one second to one day.</summary>
    [Verify]
    public static bool IsTimeout(int seconds)
    {
        Spec.Ensures((bool r) => r == (seconds >= 1 && seconds <= 86_400));

        return seconds is >= 1 and <= MaxTimeoutSeconds;
    }

    /// <summary>
    /// Whether the runtime may run something else than the IL of the file: it does not claim to be pure IL, or names a native header.
    /// </summary>
    /// <param name="flags">The flags of the CLI header (ECMA-335 II.25.3.3.1); bit 0 says that there is only IL.</param>
    [Verify]
    public static bool HasNativeCode(int flags, int nativeHeaderSize)
    {
        Spec.Ensures((bool r) => r == ((flags & 1) == 0 || nativeHeaderSize != 0));

        return (flags & 1) == 0 || nativeHeaderSize != 0;
    }

    /// <summary>The width in which the model of a single method holds a value of the type.</summary>
    [Verify]
    public static CilWidth Width(IrType type)
    {
        Spec.Requires(type == IrType.Bool || type == IrType.Int32 || type == IrType.Int64);
        Spec.Ensures((CilWidth r) => (r == CilWidth.W64) == (type == IrType.Int64) && (r == CilWidth.W32) == (type != IrType.Int64));

        return type == IrType.Int64 ? CilWidth.W64 : CilWidth.W32;
    }

    /// <summary>Whether the instruction does the same on every heap (<c>Instr.isFree</c> in the proof library).</summary>
    [Verify]
    public static bool IsFree(ProgramOp op)
    {
        Spec.Ensures((bool r) => r == !(op == ProgramOp.Ldfld || op == ProgramOp.Stfld || op == ProgramOp.Ldsfld || op == ProgramOp.Stsfld
            || op == ProgramOp.Newobj || op == ProgramOp.Callvirt || op == ProgramOp.Ldftn || op == ProgramOp.Isinst || op == ProgramOp.Castclass));

        return op is not (ProgramOp.Ldfld or ProgramOp.Stfld or ProgramOp.Ldsfld or ProgramOp.Stsfld or ProgramOp.Newobj or ProgramOp.Callvirt or ProgramOp.Ldftn or ProgramOp.Isinst or ProgramOp.Castclass);
    }

    /// <summary>The same for a method outside the assembly (<c>External.isFree</c>).</summary>
    [Verify]
    public static bool IsFree(ExternalKind kind)
    {
        Spec.Ensures((bool r) => r == (kind == ExternalKind.ObjectInit || kind == ExternalKind.DelegateNew || kind == ExternalKind.DelegateInvoke || kind == ExternalKind.Opaque));

        return kind is ExternalKind.ObjectInit or ExternalKind.DelegateNew or ExternalKind.DelegateInvoke or ExternalKind.Opaque;
    }

    /// <summary>The status of a rule for which the prover gave no answer. Only a used-up time budget leaves the proof open.</summary>
    [Verify]
    public static ResultStatus WithoutAnswer(ToolOutcome outcome)
    {
        Spec.Ensures((ResultStatus r) => r == (outcome == ToolOutcome.TimedOut ? ResultStatus.Unknown : ResultStatus.Error));

        return outcome == ToolOutcome.TimedOut ? ResultStatus.Unknown : ResultStatus.Error;
    }
}
