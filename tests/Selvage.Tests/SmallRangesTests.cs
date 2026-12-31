namespace Selvage.Tests;

/// <summary>Which inputs a precondition leaves: the choice of the strategy that runs every case, and the inputs the search tries.</summary>
[TestClass]
public sealed class SmallRangesTests
{
    private static IrExpr P(int index, IrType type = IrType.Int32) => IrExpr.Param(index, type);
    private static IrExpr Is(IrOp op, IrExpr left, IrExpr right) => IrExpr.Binary(op, IrType.Bool, false, left, right);
    private static IrExpr N(int n) => IrExpr.Int32(n);
    private static IrExpr And(IrExpr a, IrExpr b) => Is(IrOp.And, a, b);
    private static IrRule Rule(IrExpr? requires, params IrType[] parameters) => new("R", new IrTarget("A", "T", "M", parameters, IrType.Int32), requires, IrExpr.Bool(true));

    private static string Ranges(IrExpr? requires, params IrType[] parameters)
        => SmallRanges.Of(Rule(requires, parameters)) is { } r ? string.Join(" ", r.Select(x => $"{x.Low}..{x.High}")) : "none";

    [TestMethod]
    public void EveryComparisonWithAConstantBoundsItsParameter()
    {
        Assert.AreEqual("1..12", Ranges(And(Is(IrOp.Ge, P(0), N(1)), Is(IrOp.Le, P(0), N(12))), IrType.Int32));
        Assert.AreEqual("1..12", Ranges(And(Is(IrOp.Lt, N(0), P(0)), Is(IrOp.Gt, N(13), P(0))), IrType.Int32), "Constant on the left.");
        Assert.AreEqual("1..12", Ranges(And(Is(IrOp.Le, N(1), P(0)), Is(IrOp.Ge, N(12), P(0))), IrType.Int32));
        Assert.AreEqual("2..5", Ranges(Is(IrOp.Or, Is(IrOp.Eq, P(0), N(5)), Is(IrOp.Eq, P(0), N(2))), IrType.Int32));
        var wide = And(Is(IrOp.Gt, IrExpr.Widen(P(0)), IrExpr.Widen(N(-2))), Is(IrOp.Lt, P(1, IrType.Int64), IrExpr.Int64(3)));
        Assert.AreEqual("-1..1 0..2", Ranges(And(wide, And(Is(IrOp.Le, P(0), N(1)), Is(IrOp.Ge, P(1, IrType.Int64), IrExpr.Int64(0)))), IrType.Int32, IrType.Int64));
        Assert.AreEqual("0..1 7..7", Ranges(Is(IrOp.Eq, P(1), N(7)), IrType.Bool, IrType.Int32));
        Assert.AreEqual("2147483647..2147483647", Ranges(Is(IrOp.Ge, P(0), N(int.MaxValue)), IrType.Int32), "The type bounds as well.");
    }

    [TestMethod]
    public void TheLimitIsTheNumberOfCases()
    {
        static IrExpr Below(int count) => And(Is(IrOp.Ge, P(0), N(0)), Is(IrOp.Lt, P(0), N(count)));
        Assert.AreEqual("0..255", Ranges(Below(256), IrType.Int32));
        Assert.AreEqual("none", Ranges(Below(257), IrType.Int32));
        Assert.AreEqual("none", Ranges(Below(129), IrType.Int32, IrType.Bool), "The product counts.");
        Assert.AreEqual("none", Ranges(null, IrType.Int32));
        Assert.AreEqual("none", Ranges(Is(IrOp.Ne, P(0), N(1)), IrType.Int32));
        Assert.AreEqual("none", Ranges(Is(IrOp.Lt, P(0), P(0)), IrType.Int32));
        Assert.AreEqual("none", Ranges(Below(0), IrType.Int32), "No input at all is no reason for this strategy.");
        Assert.IsNull(SmallRanges.Of(new IrRule("R", new IrTarget("A", "T", "M", true, [], IrSlot.Void), null, IrExpr.Bool(true), [])));
    }

    [TestMethod]
    public void TheSearchTriesEveryValueOfASmallRange()
    {
        var rule = Rule(And(Is(IrOp.Ge, P(0), N(10)), Is(IrOp.Lt, P(0), N(60))), IrType.Int32);
        CollectionAssert.AreEqual(Enumerable.Range(10, 50).Select(n => n.ToString()).ToList(), Prober.Candidates(rule, []).Select(c => c[0]).ToList());
    }

    [TestMethod]
    public void AMethodOfDotNetThatUsesTheHeapIsNoSmallRange()
    {
        ProgramImage Calls(ExternalKind kind) => new(1, [], [new ProgramExternal(2, kind, [], null, "N")], [], [], [], []);
        ExternalKind[] free = [ExternalKind.ObjectInit, ExternalKind.DelegateNew, ExternalKind.DelegateInvoke, ExternalKind.Opaque, ExternalKind.BigInteger, ExternalKind.Decimal];
        foreach (var kind in Enum.GetValues<ExternalKind>())
        {
            Assert.AreEqual(free.Contains(kind), SmallRanges.IsFree(Calls(kind)), kind.ToString());
        }
    }

    [TestMethod]
    public void AnswerOfTheSolverIsReadAsAnInput()
    {
        const string said = """{"severity":"error","data":"The prover found a counterexample, consider the following assignment:\ninput0 = 18446744073709551615#64\ninput2 = 1#64\n"}""";
        var answer = LeanRunner.Assignment(said);
        IrSlot[] types = [IrSlot.Of(IrType.Int64), IrSlot.Of(IrType.Int32), IrSlot.Of(IrType.Bool)];
        CollectionAssert.AreEqual(new[] { "-1", "0", "true" }, Prober.Suggested(answer, types)!.ToList());
        Assert.IsNull(Prober.Suggested(LeanRunner.Assignment(said.Replace("18446744073709551615", "4294967296", StringComparison.Ordinal)), [IrSlot.Of(IrType.Int32)]), "No value of the type.");
        Assert.IsNull(Prober.Suggested(new Dictionary<int, ulong> { [0] = 2 }, [IrSlot.Of(IrType.Bool)]));
        foreach (var other in new[] { "", "no json", """{"severity":"error","data":"The SAT solver timed out"}""", said.Replace("18446744073709551615", "99999999999999999999", StringComparison.Ordinal) })
        {
            Assert.IsNull(Prober.Suggested(LeanRunner.Assignment(other), types), other);
        }
    }
}
