namespace Selvage.Cli.Pipeline;

/// <summary>Decisions of the command line over plain values, each proven in the build (ADR-16).</summary>
public static class RunDecisions
{
    /// <summary>
    /// The order in which rules are handed out, so that no long one starts when the others are done. A rule nobody knows the time of comes first, because it may be long; the
    /// others follow, the longest first. Otherwise the given order stays. No result depends on it.
    /// </summary>
    /// <param name="durations">The milliseconds of an earlier run.</param>
    public static IReadOnlyList<string> Order(IReadOnlyList<string> rules, IReadOnlyDictionary<string, long> durations)
        => [.. rules.OrderByDescending(r => durations.TryGetValue(r, out var ms) ? ms : long.MaxValue)];

    /// <summary>
    /// Whether nothing stands against the rule after its job. Hints are searched only if that holds for every rule of the run: otherwise the code has to change anyway. The status is decided later and does not depend on this.
    /// </summary>
    public static bool IsClear(JobEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        return evidence is { FreshProof: not null, Failure: null, Observations: null or { Counterexample: null, ExampleConflict: null, ProbeError: null } };
    }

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

    /// <summary>Whether the model of a single method knows the type: <c>bool</c>, which has no number type, <c>int</c> and <c>long</c>.</summary>
    [Verify]
    public static bool IsCil(IrNumber? number)
    {
        Spec.Ensures((bool r) => r == (!number.HasValue || number.GetValueOrDefault() == IrNumber.Int32 || number.GetValueOrDefault() == IrNumber.Int64));

        return number is null or IrNumber.Int32 or IrNumber.Int64;
    }

    /// <summary>Whether a number type of the contract and a type of the DLL are the same.</summary>
    [Verify]
    public static bool Fits(IrNumber number, ProgramShape shape)
    {
        // The same table read from the other side: what the DLL has decides what the contract must say.
        Spec.Ensures((bool r) => r == (shape == ProgramShape.SByte ? number == IrNumber.SByte : shape == ProgramShape.Byte ? number == IrNumber.Byte
            : shape == ProgramShape.Int16 ? number == IrNumber.Int16 : shape == ProgramShape.UInt16 ? number == IrNumber.UInt16
            : shape == ProgramShape.Int32 ? number == IrNumber.Int32 : shape == ProgramShape.UInt32 ? number == IrNumber.UInt32
            : shape == ProgramShape.Int64 ? number == IrNumber.Int64 : shape == ProgramShape.UInt64 && number == IrNumber.UInt64));

        return number switch
        {
            IrNumber.SByte => shape == ProgramShape.SByte,
            IrNumber.Byte => shape == ProgramShape.Byte,
            IrNumber.Int16 => shape == ProgramShape.Int16,
            IrNumber.UInt16 => shape == ProgramShape.UInt16,
            IrNumber.Int32 => shape == ProgramShape.Int32,
            IrNumber.UInt32 => shape == ProgramShape.UInt32,
            IrNumber.Int64 => shape == ProgramShape.Int64,
            IrNumber.UInt64 => shape == ProgramShape.UInt64,
            _ => false,
        };
    }

    /// <summary>
    /// The same for a type that is no number and no truth value. Whether the entries of an array or a list are of the same type is a question of its own.
    /// </summary>
    /// <param name="hasEntries">Whether the contract names an array or a list.</param>
    /// <param name="type">The class in the DLL, or 0 if it is not one of the assembly.</param>
    [Verify]
    public static bool Fits(bool hasEntries, bool isList, ProgramShape shape, int type)
    {
        Spec.Ensures((bool r) => r == (shape == ProgramShape.List ? hasEntries && isList : shape == ProgramShape.Array ? hasEntries && !isList
            : shape == ProgramShape.Reference && !hasEntries && type != 0));

        return hasEntries ? shape == (isList ? ProgramShape.List : ProgramShape.Array) : shape == ProgramShape.Reference && type != 0;
    }

    /// <summary>Whether the method of the DLL is the kind the contract names and has code to read.</summary>
    /// <param name="instance">Whether the contract stands at an instance method; null if it does not say.</param>
    [Verify]
    public static bool HasBodyToProve(bool isStatic, bool? instance, bool hasBody)
    {
        Spec.Ensures((bool r) => !r || hasBody);
        Spec.Ensures((bool r) => !hasBody || r == (!instance.HasValue || instance.GetValueOrDefault() != isStatic));

        return hasBody && isStatic != instance;
    }

    /// <summary>Whether a release run may count the proof: generated by Selvage, checked by Lean in this very run, and no handwritten file beside it.</summary>
    /// <param name="fresh">Null if the evidence does not say.</param>
    /// <param name="applicationFiles">The proof files that Selvage did not generate; null if the evidence does not say.</param>
    [Verify]
    public static bool IsFreshlyGenerated(bool generated, bool? fresh, int? applicationFiles)
    {
        Spec.Ensures((bool r) => !r || (generated && fresh.HasValue && applicationFiles.HasValue));
        Spec.Ensures((bool r) => !generated || !fresh.HasValue || !applicationFiles.HasValue || r == (fresh.GetValueOrDefault() && applicationFiles.GetValueOrDefault() == 0));

        return generated && fresh == true && applicationFiles == 0;
    }

    /// <summary>
    /// Whether the instruction does the same on every heap (<c>Instr.isFree</c> in the proof library). What is not named here counts as not free: the rule then gets the ordinary proof, or the
    /// reader learns why there is none.
    /// </summary>
    [Verify]
    public static bool IsFree(ProgramOp op, CilOp core, long operand)
    {
        // Nothing that the library refuses gets a yes.
        Spec.Ensures((bool r) => !r || (op != ProgramOp.Ldfld && op != ProgramOp.Stfld && op != ProgramOp.Ldsfld && op != ProgramOp.Stsfld && op != ProgramOp.Newobj && op != ProgramOp.Callvirt
            && op != ProgramOp.Ldftn && op != ProgramOp.Ldlen && op != ProgramOp.LdelemI4 && op != ProgramOp.LdelemI8 && op != ProgramOp.LdelemRef && op != ProgramOp.Isinst
            && op != ProgramOp.Castclass && op != ProgramOp.Newarr && op != ProgramOp.Ldelem && op != ProgramOp.Stelem && op != ProgramOp.StelemRef && op != ProgramOp.TryGet
            && op != ProgramOp.Unset && op != ProgramOp.Place && op != ProgramOp.Ldarga && op != ProgramOp.Ldloca && op != ProgramOp.Ldflda && op != ProgramOp.Initobj
            && op != ProgramOp.Constrained));
        // With another operand both are instructions of their own in the library: noValue, target, nothing and dropTarget.
        Spec.Ensures((bool r) => !r || op != ProgramOp.Ldnull || operand == 0L);
        Spec.Ensures((bool r) => !r || op != ProgramOp.Core || core != CilOp.Pop || operand != ProgramAddresses.Target);

        return op switch
        {
            ProgramOp.Core => core != CilOp.Pop || operand != ProgramAddresses.Target,
            ProgramOp.Ldnull => operand == 0,
            ProgramOp.Starg or ProgramOp.Ldloc or ProgramOp.Stloc or ProgramOp.LdcR4 or ProgramOp.LdcR8 or ProgramOp.Ldstr or ProgramOp.Neg or ProgramOp.Not or ProgramOp.Num
                or ProgramOp.NumOvf or ProgramOp.Shift or ProgramOp.Conv or ProgramOp.ConvI4 or ProgramOp.ConvOvf or ProgramOp.CgtUn or ProgramOp.CltUn or ProgramOp.BgeUn or ProgramOp.BgtUn
                or ProgramOp.BleUn or ProgramOp.BltUn or ProgramOp.Switch or ProgramOp.Call or ProgramOp.Throw or ProgramOp.Leave or ProgramOp.Endfinally or ProgramOp.AsThis or ProgramOp.Rethrow
                or ProgramOp.ThrowNull or ProgramOp.Endfilter or ProgramOp.CaughtIs => true,
            _ => false,
        };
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
