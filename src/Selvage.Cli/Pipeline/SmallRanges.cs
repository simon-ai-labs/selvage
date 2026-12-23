namespace Selvage.Cli.Pipeline;

/// <summary>
/// The values the types and the precondition leave for every parameter, as <c>Selvage.Program.span</c> in the proof library computes them.
/// If they are few, every case is run. This only chooses the strategy: Lean computes the ranges itself.
/// </summary>
public static class SmallRanges
{
    /// <summary>More cases than this are left to the other strategies: all values of a byte.</summary>
    public const int MaxCases = 256;

    /// <summary>Cases times instructions. A step costs the kernel about a millisecond and 150 KB (measured with Lean 4.37.1), so this stays below its memory limit.</summary>
    private const int MaxSteps = 16_384;

    /// <summary>The number of instructions one run may take. Only what a run needs is computed.</summary>
    public const int Fuel = 10_000;

    /// <summary>
    /// Whether every case is run. Where the paths can be followed as well, only if the cases are not too much work; where they cannot,
    /// for a loop or too many paths, running the cases is the only proof there is.
    /// </summary>
    public static bool Apply(IrRule rule, ProgramImage program, bool pathsCovered)
        => Of(rule) is { } ranges && IsFree(program)
            && (!pathsCovered || ranges.Aggregate(BigInteger.One, (n, r) => n * (r.High - r.Low + 1)) * program.Methods.Sum(m => m.Code.Instructions.Count) <= MaxSteps);

    /// <summary>Interval of each parameter, or null if there are more than <see cref="MaxCases"/> cases or an object among them.</summary>
    public static IReadOnlyList<(BigInteger Low, BigInteger High)>? Of(IrRule rule)
    {
        if (!rule.Target.IsScalar)
        {
            return null;
        }

        var result = new List<(BigInteger, BigInteger)>();
        var cases = BigInteger.One;
        foreach (var (type, index) in rule.Target.Parameters.Select((t, i) => (t, i)))
        {
            var (low, high) = type == IrType.Bool ? (0, 1) : Meet(Width(type), rule.Requires is null ? Width(IrType.Int64) : Span(index, rule.Requires));
            cases *= BigInteger.Max(0, high - low + 1);
            result.Add((low, high));
        }

        return cases >= 1 && cases <= MaxCases ? result : null;
    }

    /// <summary>Whether the run of the program is the same on every heap (<c>Instr.isFree</c> and <c>External.isFree</c>).</summary>
    public static bool IsFree(ProgramImage program) => program.Methods.SelectMany(m => m.Code.Instructions)
        .All(i => i.Op is not (ProgramOp.Ldfld or ProgramOp.Stfld or ProgramOp.Ldsfld or ProgramOp.Stsfld or ProgramOp.Newobj or ProgramOp.Callvirt or ProgramOp.Ldftn))
        && program.Externals.All(e => e.Kind is ExternalKind.ObjectInit or ExternalKind.DelegateNew or ExternalKind.DelegateInvoke or ExternalKind.Opaque);

    private static (BigInteger Low, BigInteger High) Width(IrType type) => type == IrType.Int32 ? (int.MinValue, int.MaxValue) : (long.MinValue, long.MaxValue);

    private static (BigInteger, BigInteger) Meet((BigInteger Low, BigInteger High) a, (BigInteger Low, BigInteger High) b) => (BigInteger.Max(a.Low, b.Low), BigInteger.Min(a.High, b.High));

    private static (BigInteger Low, BigInteger High) Span(int parameter, IrExpr e)
    {
        var always = Width(IrType.Int64);
        if (e.Kind != IrKind.Binary)
        {
            return always;
        }

        if (e.Op is IrOp.And or IrOp.Or)
        {
            var (a, b) = (Span(parameter, e.Children[0]), Span(parameter, e.Children[1]));
            return e.Op == IrOp.And ? Meet(a, b) : (BigInteger.Min(a.Low, b.Low), BigInteger.Max(a.High, b.High));
        }

        var (op, bound) = IsParameter(parameter, e.Children[0]) ? (e.Op, Literal(e.Children[1]))
            : IsParameter(parameter, e.Children[1]) ? (Turned(e.Op), Literal(e.Children[0])) : (e.Op, null);
        return bound is not { } n ? always : op switch
        {
            IrOp.Eq => (n, n),
            IrOp.Lt => (always.Low, n - 1),
            IrOp.Le => (always.Low, n),
            IrOp.Gt => (n + 1, always.High),
            IrOp.Ge => (n, always.High),
            _ => always,
        };
    }

    private static IrOp Turned(IrOp op) => op switch { IrOp.Lt => IrOp.Gt, IrOp.Le => IrOp.Ge, IrOp.Gt => IrOp.Lt, IrOp.Ge => IrOp.Le, _ => op };

    private static bool IsParameter(int index, IrExpr e) => e.Kind == IrKind.Widen ? IsParameter(index, e.Children[0]) : e.Kind == IrKind.Param && e.Index == index;

    private static BigInteger? Literal(IrExpr e) => e.Kind == IrKind.Widen ? Literal(e.Children[0])
        : e.Kind == IrKind.Const && e.Type != IrType.Bool ? BigInteger.Parse(e.Value!, System.Globalization.CultureInfo.InvariantCulture) : null;
}
