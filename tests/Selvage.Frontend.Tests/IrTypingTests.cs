namespace Selvage.Frontend.Tests;

/// <summary>The typing rules that Selvage proves about itself (ADR-16), against the lists of spec/contract-ir-v1.md written out by hand.</summary>
[TestClass]
public sealed class IrTypingTests
{
    private static readonly IrType[] Types = Enum.GetValues<IrType>();

    /// <summary>The combinations of types that a rule admits, without overflow mode.</summary>
    private static List<string> Admitted(Func<IrType, IrType, IrType, bool> rule)
        => (from result in Types from left in Types from right in Types where rule(result, left, right) select $"{result} {left} {right}").ToList();

    [TestMethod]
    public void ArithmeticTakesTwoIntegersOfTheResultType()
    {
        string[] same = ["Int32 Int32 Int32", "Int64 Int64 Int64", "UInt32 UInt32 UInt32", "UInt64 UInt64 UInt64"];
        CollectionAssert.AreEquivalent(same, Admitted(IrTyping.Arithmetic));
        CollectionAssert.AreEquivalent(same, Admitted((t, l, r) => IrTyping.Unmoded(t, l, r, false)));
        Assert.IsEmpty(Admitted((t, l, r) => IrTyping.Unmoded(t, l, r, true)));
    }

    [TestMethod]
    public void ComparisonsGiveATruthValueForOperandsOfOneType()
    {
        string[] ordered = ["Bool Int32 Int32", "Bool Int64 Int64", "Bool UInt32 UInt32", "Bool UInt64 UInt64"];
        CollectionAssert.AreEquivalent(ordered, Admitted((t, l, r) => IrTyping.Ordering(t, l, r, false)));
        CollectionAssert.AreEquivalent(ordered.Append("Bool Bool Bool").Append("Bool BigInteger BigInteger").Append("Bool Single Single").Append("Bool Double Double").Append("Bool Decimal Decimal").ToList(), Admitted((t, l, r) => IrTyping.Equality(t, l, r, false)));
        CollectionAssert.AreEqual(new[] { "Bool Bool Bool" }, Admitted((t, l, r) => IrTyping.Logic(t, l, r, false)));
        Assert.IsEmpty(Admitted((t, l, r) => IrTyping.Ordering(t, l, r, true) || IrTyping.Equality(t, l, r, true) || IrTyping.Logic(t, l, r, true)));
    }

    [TestMethod]
    public void UnaryOperatorsAndWideningsKeepTheirTypes()
    {
        string Pairs(Func<IrType, IrType, bool> rule) => string.Join(", ", from result in Types from operand in Types where rule(result, operand) select $"{result} {operand}");
        Assert.AreEqual("Bool Bool", Pairs((t, o) => IrTyping.Negation(t, o, false)));
        Assert.AreEqual("", Pairs((t, o) => IrTyping.Negation(t, o, true)));
        Assert.AreEqual("Int32 Int32, Int64 Int64", Pairs(IrTyping.Minus));
        Assert.AreEqual("Int64 Int32, Int64 UInt32", Pairs(IrTyping.Widening));
        Assert.AreEqual("UInt64 UInt32", Pairs(IrTyping.UnsignedWidening));
        Assert.AreEqual(9, Admitted((t, a, b) => IrTyping.Conditional(t, IrType.Bool, a, b)).Count);
        Assert.IsFalse(IrTyping.Conditional(IrType.Int32, IrType.Int32, IrType.Int32, IrType.Int32));
    }

    [TestMethod]
    public void AnOrderingIsTurnedWithItsOperands()
    {
        Assert.AreEqual("Gt Ge Lt Le Eq Add", string.Join(" ", new[] { IrOp.Lt, IrOp.Le, IrOp.Gt, IrOp.Ge, IrOp.Eq, IrOp.Add }.Select(IrTyping.Turned)));
    }

    [TestMethod]
    [DataRow(1, 1, 0, true)]
    [DataRow(64, 64, 63, true)]
    [DataRow(65, 1, 0, false)]
    [DataRow(1, 65, 0, false)]
    [DataRow(0, 1, 0, false)]
    [DataRow(1, 0, 0, false)]
    [DataRow(3, 1, 3, false)]
    [DataRow(3, 1, -1, false)]
    public void AWorkflowHasOneTo64StatesAndActionsAndStartsInOne(int states, int actions, int initial, bool valid) => Assert.AreEqual(valid, IrTyping.IsWorkflow(states, actions, initial));

    [TestMethod]
    public void PlacesAtALoopFollowTheArgumentsOfTheCall()
    {
        Assert.AreEqual(1, IrTyping.Position(1, 3));
        Assert.AreEqual(3, IrTyping.Position(IrLoop.Current, 3));
        Assert.AreEqual(5, IrTyping.Position(IrLoop.Current + 2, 3));
    }

    [TestMethod]
    public void NumbersHaveTheirWidthAndSign()
        => Assert.AreEqual("SByte 8 True, Byte 8 False, Int16 16 True, UInt16 16 False, Int32 32 True, UInt32 32 False, Int64 64 True, UInt64 64 False",
            string.Join(", ", Enum.GetValues<IrNumber>().Select(n => $"{n} {n.Bits()} {n.IsSigned()}")));
}
