namespace Selvage.Frontend.Tests;

/// <summary>Building blocks for rules that are created directly in the contract representation without Roslyn.</summary>
internal static class Ir
{
    public static readonly IrExpr A = IrExpr.Param(0, IrType.Int64);
    public static readonly IrExpr B = IrExpr.Param(1, IrType.Int64);
    public static readonly IrExpr N = IrExpr.Param(2, IrType.Int32);
    public static readonly IrExpr F = IrExpr.Param(3, IrType.Bool);
    public static readonly IrExpr R = IrExpr.Result(IrType.Int64);
    public static readonly IrExpr True = IrExpr.Bool(true);

    /// <summary>long Shop.Calc::M(long, long, int, bool).</summary>
    public static readonly IrTarget Target = new("Shop", "Shop.Calc", "M", [IrType.Int64, IrType.Int64, IrType.Int32, IrType.Bool], IrType.Int64);

    public static IrRule Rule(IrExpr ensures, IrExpr? requires = null, string id = "R01") => new(id, Target, requires, ensures);

    public static IrExpr Bin(IrOp op, IrExpr left, IrExpr right, bool isChecked = false, IrType type = IrType.Bool) => IrExpr.Binary(op, type, isChecked, left, right);

    public static IrExpr Add(IrExpr left, IrExpr right, bool isChecked = false) => IrExpr.Binary(IrOp.Add, left.Type, isChecked, left, right);

    public static IrExpr Sub(IrExpr left, IrExpr right, bool isChecked = false) => IrExpr.Binary(IrOp.Sub, left.Type, isChecked, left, right);

    /// <summary>Line endings of the test source do not matter for the comparison.</summary>
    public static string Lf(string text) => text.Replace("\r\n", "\n");
}

/// <summary>LS-15: the evaluator models width, sign, short-circuit and overflow mode.</summary>
[TestClass]
public sealed class IrEvaluatorTests
{
    private static readonly IrValue[] Inputs = [IrValue.Of(7L), IrValue.Of(-3L), IrValue.Of(5), IrValue.Of(true)];

    private static IrValue Eval(IrExpr e, IrValue? result = null, IrValue[]? inputs = null) => IrEvaluator.Evaluate(e, inputs ?? Inputs, result);

    [TestMethod]
    public void ValuesCompareByTypeAndNumberAndOverflowEqualsOnlyOverflow()
    {
        Assert.AreEqual(IrValue.Of(3L), IrValue.Of(IrType.Int64, new BigInteger(3)));
        Assert.AreNotEqual(IrValue.Of(3L), IrValue.Of(3), "Int64 and Int32 are different values.");
        Assert.AreNotEqual(IrValue.Of(3L), IrValue.Of(4L));
        Assert.AreEqual(IrValue.Overflow, IrValue.Overflow);
        Assert.AreNotEqual(IrValue.Overflow, IrValue.Of(false), "The error state is not a truth value.");
        Assert.AreNotEqual(IrValue.Of(false), IrValue.Overflow);
        Assert.IsFalse(IrValue.Of(3L).Equals("3"));
        Assert.IsTrue(IrValue.Of(3L).Equals((object)IrValue.Of(3L)));
        Assert.AreEqual(IrValue.Of(3L).GetHashCode(), IrValue.Of(IrType.Int64, 3).GetHashCode());
        Assert.AreNotEqual(IrValue.Of(3L).GetHashCode(), IrValue.Of(3).GetHashCode());
        Assert.AreEqual(-1, IrValue.Overflow.GetHashCode());
    }

    [TestMethod]
    public void ValuesPrintInvariantAndOnlyBoolTrueIsTrue()
    {
        Assert.AreEqual("overflow", IrValue.Overflow.ToString());
        Assert.AreEqual("true", IrValue.Of(true).ToString());
        Assert.AreEqual("false", IrValue.Of(false).ToString());
        Assert.AreEqual("-9223372036854775808", IrValue.Of(long.MinValue).ToString());
        Assert.IsTrue(IrValue.Of(true).IsTrue);
        Assert.IsFalse(IrValue.Of(false).IsTrue);
        Assert.IsFalse(IrValue.Of(1L).IsTrue, "The number 1 is not a truth value.");
        Assert.IsFalse(IrValue.Overflow.IsTrue);
        Assert.IsTrue(IrValue.Overflow.IsOverflow);
        Assert.AreEqual(IrType.Int32, IrValue.Of(1).Type);
        Assert.AreEqual(BigInteger.One, IrValue.Of(true).Number);
    }

    [TestMethod]
    public void ConstantsParametersAndResultEvaluateToTheirValues()
    {
        Assert.AreEqual(IrValue.Of(true), Eval(IrExpr.Bool(true)));
        Assert.AreEqual(IrValue.Of(false), Eval(IrExpr.Bool(false)));
        Assert.AreEqual(IrValue.Of(-12), Eval(IrExpr.Int32(-12)));
        Assert.AreEqual(IrValue.Of(long.MaxValue), Eval(IrExpr.Int64(long.MaxValue)));
        Assert.AreEqual(IrValue.Of(-3L), Eval(Ir.B));
        Assert.AreEqual(IrValue.Of(42L), Eval(Ir.R, IrValue.Of(42L)));
    }

    [TestMethod]
    public void ResultWithoutBoundValueIsRejected()
        => Assert.ThrowsExactly<InvalidOperationException>(() => Eval(Ir.R));

    [TestMethod]
    public void WidenKeepsTheNumberAndChangesTheType()
    {
        Assert.AreEqual(IrValue.Of(5L), Eval(IrExpr.Widen(Ir.N)));
        var overflowing = IrExpr.Widen(Ir.Add(Ir.N, IrExpr.Int32(int.MaxValue), isChecked: true));
        Assert.IsTrue(Eval(overflowing).IsOverflow, "An overflow in the operand remains an overflow.");
    }

    [TestMethod]
    public void MultiplicationWrapsOrReportsTheOverflowInTheWidthOfTheType()
    {
        static IrExpr Mul(IrExpr left, IrExpr right, bool isChecked) => IrExpr.Binary(IrOp.Mul, left.Type, isChecked, left, right);

        Assert.AreEqual(IrValue.Of(-21L), Eval(Mul(Ir.A, Ir.B, true)));
        Assert.AreEqual(IrValue.Of(long.MaxValue), Eval(Mul(IrExpr.Int64(long.MaxValue), IrExpr.Int64(1), true)));
        Assert.IsTrue(Eval(Mul(IrExpr.Int64(long.MinValue), IrExpr.Int64(-1), true)).IsOverflow);
        Assert.AreEqual(IrValue.Of(long.MinValue), Eval(Mul(IrExpr.Int64(long.MinValue), IrExpr.Int64(-1), false)));
        Assert.IsTrue(Eval(Mul(IrExpr.Int32(65536), IrExpr.Int32(65536), true)).IsOverflow);
        Assert.AreEqual(IrValue.Of(0), Eval(Mul(IrExpr.Int32(65536), IrExpr.Int32(65536), false)));
    }

    [TestMethod]
    public void UnsignedArithmeticHasTheRangeOfItsType()
    {
        static IrExpr U(uint n) => IrExpr.Const(IrType.UInt32, n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        static IrExpr Op(IrOp op, IrExpr left, IrExpr right, bool isChecked = false) => IrExpr.Binary(op, left.Type, isChecked, left, right);

        Assert.AreEqual(IrValue.Of(IrType.UInt32, uint.MaxValue), Eval(Op(IrOp.Sub, U(0), U(1))));
        Assert.IsTrue(Eval(Op(IrOp.Sub, U(0), U(1), isChecked: true)).IsOverflow);
        Assert.AreEqual(IrValue.Of(IrType.UInt32, uint.MaxValue), Eval(Op(IrOp.Sub, U(uint.MaxValue), U(0), isChecked: true)));
        Assert.AreEqual(IrValue.Of(IrType.UInt32, 0), Eval(Op(IrOp.Add, U(uint.MaxValue), U(1))));
        Assert.AreEqual(IrValue.Of(IrType.UInt64, uint.MaxValue), Eval(IrExpr.WidenUn(U(uint.MaxValue))));
        Assert.AreEqual(IrValue.Of((long)uint.MaxValue), Eval(IrExpr.Widen(U(uint.MaxValue))));
        var top = IrExpr.Const(IrType.UInt64, "18446744073709551615");
        Assert.IsTrue(Eval(Op(IrOp.Mul, top, IrExpr.Const(IrType.UInt64, "2"), isChecked: true)).IsOverflow);
        Assert.AreEqual(IrValue.Of(IrType.UInt64, ulong.MaxValue - 1), Eval(Op(IrOp.Mul, top, IrExpr.Const(IrType.UInt64, "2"))));
    }

    [TestMethod]
    [DataRow(7, 2)]
    [DataRow(-7, 2)]
    [DataRow(7, -2)]
    [DataRow(-7, -2)]
    [DataRow(int.MinValue, 1)]
    [DataRow(int.MaxValue, int.MinValue)]
    public void DivisionRemainderAndBitsAreThoseOfTheRuntime(int left, int right)
    {
        IrValue Of(IrOp op) => Eval(IrExpr.Binary(op, IrType.Int32, false, IrExpr.Int32(left), IrExpr.Int32(right)));

        Assert.AreEqual(IrValue.Of(left / right), Of(IrOp.Div));
        Assert.AreEqual(IrValue.Of(left % right), Of(IrOp.Rem));
        Assert.AreEqual(IrValue.Of(left & right), Of(IrOp.BitAnd));
        Assert.AreEqual(IrValue.Of(left | right), Of(IrOp.BitOr));
        Assert.AreEqual(IrValue.Of(left ^ right), Of(IrOp.BitXor));
    }

    [TestMethod]
    [DataRow(IrOp.Div)]
    [DataRow(IrOp.Rem)]
    public void DivisionByZeroAndOfTheSmallestNumberIsAnError(IrOp op)
    {
        Assert.IsTrue(Eval(IrExpr.Binary(op, IrType.Int64, false, Ir.A, IrExpr.Int64(0))).IsOverflow);
        Assert.IsTrue(Eval(IrExpr.Binary(op, IrType.Int64, false, IrExpr.Int64(long.MinValue), IrExpr.Int64(-1))).IsOverflow);
        Assert.IsFalse(Eval(IrExpr.Binary(op, IrType.Int64, false, IrExpr.Int64(long.MinValue + 1), IrExpr.Int64(-1))).IsOverflow);
    }

    [TestMethod]
    public void NotAndNegationRespectCheckedMode()
    {
        Assert.AreEqual(IrValue.Of(false), Eval(IrExpr.Unary(IrOp.Not, IrType.Bool, false, Ir.F)));
        Assert.AreEqual(IrValue.Of(true), Eval(IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Bool(false))));
        Assert.AreEqual(IrValue.Of(-7L), Eval(IrExpr.Unary(IrOp.Neg, IrType.Int64, true, Ir.A)));

        // Boundary: -MinValue has no representation.
        var min64 = IrExpr.Int64(long.MinValue);
        Assert.IsTrue(Eval(IrExpr.Unary(IrOp.Neg, IrType.Int64, true, min64)).IsOverflow);
        Assert.AreEqual(IrValue.Of(long.MinValue), Eval(IrExpr.Unary(IrOp.Neg, IrType.Int64, false, min64)), "unchecked wraps to MinValue.");
        var min32 = IrExpr.Int32(int.MinValue);
        Assert.IsTrue(Eval(IrExpr.Unary(IrOp.Neg, IrType.Int32, true, min32)).IsOverflow);
        Assert.AreEqual(IrValue.Of(int.MinValue), Eval(IrExpr.Unary(IrOp.Neg, IrType.Int32, false, min32)));

        var overflow = Ir.Add(IrExpr.Int64(long.MaxValue), IrExpr.Int64(1), isChecked: true);
        Assert.IsTrue(Eval(IrExpr.Unary(IrOp.Neg, IrType.Int64, false, overflow)).IsOverflow, "The overflow of the operand propagates.");
    }

    [TestMethod]
    public void ConditionalEvaluatesOnlyTheChosenBranch()
    {
        var overflow = Ir.Add(IrExpr.Int64(long.MaxValue), IrExpr.Int64(1), isChecked: true);
        Assert.AreEqual(IrValue.Of(7L), Eval(IrExpr.Cond(IrType.Int64, IrExpr.Bool(true), Ir.A, overflow)));
        Assert.AreEqual(IrValue.Of(-3L), Eval(IrExpr.Cond(IrType.Int64, IrExpr.Bool(false), overflow, Ir.B)));
        Assert.IsTrue(Eval(IrExpr.Cond(IrType.Int64, IrExpr.Bool(false), Ir.A, overflow)).IsOverflow);
        var overflowingCondition = Ir.Bin(IrOp.Eq, overflow, Ir.A);
        Assert.IsTrue(Eval(IrExpr.Cond(IrType.Int64, overflowingCondition, Ir.A, Ir.B)).IsOverflow);
    }

    [TestMethod]
    public void AndAndOrShortCircuitSoTheRightOperandCannotOverflow()
    {
        var overflow = Ir.Bin(IrOp.Eq, Ir.Add(IrExpr.Int64(long.MaxValue), IrExpr.Int64(1), isChecked: true), Ir.A);
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.And, IrExpr.Bool(false), overflow)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Or, IrExpr.Bool(true), overflow)));
        Assert.IsTrue(Eval(Ir.Bin(IrOp.And, IrExpr.Bool(true), overflow)).IsOverflow);
        Assert.IsTrue(Eval(Ir.Bin(IrOp.Or, IrExpr.Bool(false), overflow)).IsOverflow);
        Assert.IsTrue(Eval(Ir.Bin(IrOp.And, overflow, IrExpr.Bool(true))).IsOverflow, "The left operand is always evaluated.");

        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.And, IrExpr.Bool(true), IrExpr.Bool(true))));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.And, IrExpr.Bool(true), IrExpr.Bool(false))));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Or, IrExpr.Bool(false), IrExpr.Bool(true))));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Or, IrExpr.Bool(false), IrExpr.Bool(false))));
    }

    [TestMethod]
    public void ComparisonsWorkOnMathematicalIntegers()
    {
        // a = 7, b = -3
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Eq, Ir.A, Ir.B)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Eq, Ir.A, Ir.A)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Ne, Ir.A, Ir.B)));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Lt, Ir.A, Ir.B)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Lt, Ir.B, Ir.A)));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Lt, Ir.A, Ir.A)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Le, Ir.A, Ir.A)));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Le, Ir.A, Ir.B)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Gt, Ir.A, Ir.B)));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Gt, Ir.A, Ir.A)));
        Assert.AreEqual(IrValue.Of(true), Eval(Ir.Bin(IrOp.Ge, Ir.A, Ir.A)));
        Assert.AreEqual(IrValue.Of(false), Eval(Ir.Bin(IrOp.Ge, Ir.B, Ir.A)));
    }

    [TestMethod]
    public void CheckedArithmeticOverflowsExactlyOutsideTheRange()
    {
        Assert.AreEqual(IrValue.Of(4L), Eval(Ir.Add(Ir.A, Ir.B, isChecked: true)));
        Assert.AreEqual(IrValue.Of(10L), Eval(Ir.Sub(Ir.A, Ir.B, isChecked: true)));
        var max64 = IrExpr.Int64(long.MaxValue);
        var min64 = IrExpr.Int64(long.MinValue);
        Assert.AreEqual(IrValue.Of(long.MaxValue), Eval(Ir.Add(max64, IrExpr.Int64(0), isChecked: true)), "The largest value itself is not an overflow.");
        Assert.IsTrue(Eval(Ir.Add(max64, IrExpr.Int64(1), isChecked: true)).IsOverflow);
        Assert.AreEqual(IrValue.Of(long.MinValue), Eval(Ir.Sub(min64, IrExpr.Int64(0), isChecked: true)));
        Assert.IsTrue(Eval(Ir.Sub(min64, IrExpr.Int64(1), isChecked: true)).IsOverflow);
        Assert.IsTrue(Eval(Ir.Add(IrExpr.Int32(int.MaxValue), IrExpr.Int32(1), isChecked: true)).IsOverflow, "Int32 overflows at 2^31, not at 2^63.");
        Assert.AreEqual(IrValue.Of(int.MaxValue), Eval(Ir.Add(IrExpr.Int32(int.MaxValue - 1), IrExpr.Int32(1), isChecked: true)));
    }

    [TestMethod]
    public void UncheckedArithmeticWrapsInTheWidthOfTheType()
    {
        Assert.AreEqual(IrValue.Of(long.MinValue), Eval(Ir.Add(IrExpr.Int64(long.MaxValue), IrExpr.Int64(1))));
        Assert.AreEqual(IrValue.Of(long.MaxValue), Eval(Ir.Sub(IrExpr.Int64(long.MinValue), IrExpr.Int64(1))));
        Assert.AreEqual(IrValue.Of(int.MinValue), Eval(Ir.Add(IrExpr.Int32(int.MaxValue), IrExpr.Int32(1))));
        Assert.AreEqual(IrValue.Of(int.MaxValue), Eval(Ir.Sub(IrExpr.Int32(int.MinValue), IrExpr.Int32(1))));
        Assert.AreEqual(IrValue.Of(-2), Eval(Ir.Add(IrExpr.Int32(int.MaxValue), IrExpr.Int32(int.MaxValue))));
    }

    [TestMethod]
    public void OverflowOfEitherOperandPropagatesThroughBinaryNodes()
    {
        var overflow = Ir.Add(IrExpr.Int64(long.MaxValue), IrExpr.Int64(1), isChecked: true);
        Assert.IsTrue(Eval(Ir.Bin(IrOp.Lt, overflow, Ir.A)).IsOverflow);
        Assert.IsTrue(Eval(Ir.Bin(IrOp.Lt, Ir.A, overflow)).IsOverflow);
        Assert.IsTrue(Eval(Ir.Add(Ir.A, overflow)).IsOverflow, "Even unchecked does not heal an overflow of the operand.");
    }

    [TestMethod]
    public void NodesThatTheTypeCheckerRejectsAreNotEvaluated()
    {
        var notBinary = IrExpr.Binary(IrOp.Not, IrType.Bool, false, IrExpr.Bool(true), IrExpr.Bool(true));
        Assert.IsNotEmpty(IrTypeChecker.Check(Ir.Rule(notBinary)));
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Eval(notBinary));
        StringAssert.Contains(error.Message, "Binary/Not");
    }
}

/// <summary>Typing rules of the contract representation: every rule has a case that violates it and a neighbour that satisfies it.</summary>
[TestClass]
public sealed class IrTypeCheckerTests
{
    private static void Accepted(IrExpr ensures, IrExpr? requires = null)
    {
        var errors = IrTypeChecker.Check(Ir.Rule(ensures, requires));
        Assert.IsEmpty(errors, string.Join("\n", errors));
    }

    private static void Rejected(IrExpr ensures, string expected, IrExpr? requires = null)
    {
        var errors = IrTypeChecker.Check(Ir.Rule(ensures, requires));
        CollectionAssert.Contains(errors.ToList(), expected, "Got: " + string.Join("\n", errors));
    }

    [TestMethod]
    public void WellTypedRuleHasNoErrors()
        => Accepted(
            Ir.Bin(IrOp.Eq, Ir.R, Ir.Add(Ir.A, IrExpr.Widen(Ir.N), isChecked: true)),
            Ir.Bin(IrOp.And, Ir.F, Ir.Bin(IrOp.Le, Ir.A, IrExpr.Unary(IrOp.Neg, IrType.Int64, true, Ir.B))));

    [TestMethod]
    public void RuleIdMustBeValid()
    {
        var errors = IrTypeChecker.Check(Ir.Rule(Ir.True, id: "r-1"));
        CollectionAssert.AreEqual(new[] { "Rule ID 'r-1' is invalid." }, errors.ToArray());
    }

    /// <summary>Two arrays of numbers: equal entries at every position. Each change breaks one rule about such an observation.</summary>
    [TestMethod]
    public void ComparisonOfArraysNeedsTwoArrayParametersAndAWellTypedEntry()
    {
        static IrPlace At(int root, bool old = true) => new(root, [], old);
        var entries = new[] { IrObservation.Value(At(0), IrType.Int32), IrObservation.Value(At(1), IrType.Int32) };
        var equal = Ir.Bin(IrOp.Eq, IrExpr.Param(0, IrType.Int32), IrExpr.Param(1, IrType.Int32));
        IrObservation Items(int right = 1, IReadOnlyList<IrObservation>? read = null, IrExpr? same = null, bool old = true) => IrObservation.Items(At(0, old), At(right, old), read ?? entries, same ?? equal);
        IReadOnlyList<string> Of(IrSlot a, IrSlot b, IrExpr? requires, params IrObservation[] observed)
            => IrTypeChecker.Check(new IrRule("R1", new IrTarget("A", "N.T", "M", false, [a, b, IrSlot.Of(IrType.Int32)], IrSlot.Of(IrType.Bool)), requires, Ir.True, observed));
        var array = IrSlot.Array(IrSlot.Of(IrType.Int32));
        var list = IrSlot.List(IrSlot.Of(IrType.Int32));
        IReadOnlyList<string> Errors(IrExpr? requires, params IrObservation[] observed) => Of(array, array, requires, observed);

        Assert.IsEmpty(Of(list, list, IrExpr.Param(0, IrType.Bool), Items()));
        Assert.IsEmpty(Of(list, list, null, IrObservation.Items(At(0), At(1), entries, equal, anyOrder: true)));

        Assert.IsEmpty(Errors(IrExpr.Param(0, IrType.Bool), Items()));
        Assert.IsEmpty(Errors(null, Items(old: false)), "A postcondition may read the entries after the call.");
        CollectionAssert.Contains(Errors(null, Items(right: 2)).ToList(), "observe/0: only parameters and results that are arrays or lists are compared entry by entry.");
        CollectionAssert.Contains(Errors(null, Items(right: 7)).ToList(), "observe/0: only parameters and results that are arrays or lists are compared entry by entry.");
        Assert.IsEmpty(Errors(null, Items(), Items(old: false)));
        CollectionAssert.Contains(Errors(IrExpr.Param(0, IrType.Bool), Items(old: false)).ToList(), "observe/0: the precondition reads fields as they are before the call.");
        CollectionAssert.Contains(Errors(null, Items(read: [Items()])).ToList(), "observe/0: entries are not compared as arrays.");
        // issue 580: the number of entries that count is an int of the call.
        IrObservation Cut(IrPlace upTo) => IrObservation.Items(At(0), At(0), [entries[0]], Ir.True, upTo: upTo);
        Assert.IsEmpty(Errors(IrExpr.Param(0, IrType.Bool), Cut(At(2))));
        CollectionAssert.Contains(Errors(null, Cut(At(1))).ToList(), "observe/0: the place does not fit the signature.", "An array is no number.");
        CollectionAssert.Contains(Errors(null, Cut(At(IrPlace.ResultRoot, false))).ToList(), "observe/0: the place does not fit the signature.", "A Bool is no number.");
        CollectionAssert.Contains(Errors(null, Cut(At(7))).ToList(), "observe/0: the place does not fit the signature.");
        Assert.AreNotEqual(Cut(At(2)), Cut(At(1)));
        Assert.AreNotEqual(Cut(At(2)), IrObservation.Items(At(0), At(0), [entries[0]], Ir.True));
        Assert.Contains(e => e.EndsWith("postcondition must be Bool.", StringComparison.Ordinal), Errors(null, Items(same: IrExpr.Param(0, IrType.Int32))));
        Assert.Contains(e => e.Contains("parameter index 9", StringComparison.Ordinal), Errors(null, Items(same: Ir.Bin(IrOp.Eq, IrExpr.Param(0, IrType.Int32), IrExpr.Param(9, IrType.Int32)))));
    }

    [TestMethod] // issue 580
    public void AnEntryAtAComputedPositionNeedsAnArrayAndAnInt()
    {
        static IrPlace At(int root, bool old = true, params IrField[] fields) => new(root, fields, old);
        var array = IrSlot.Array(IrSlot.Of(IrType.Int32));
        IReadOnlyList<string> Errors(IrPlace place, IrPlace position, bool before = false)
            => IrTypeChecker.Check(new IrRule("R1", new IrTarget("A", "N.T", "M", false, [array, IrSlot.Of(IrType.Int32), IrSlot.Of(IrType.Int64), IrSlot.Class("N.C")], IrSlot.Of(IrType.Int32)),
                before ? IrExpr.Param(0, IrType.Bool) : null, Ir.True, [IrObservation.Entry(place, position, [], null)]));
        var (field, result) = (new IrField("N.C", "At"), At(IrPlace.ResultRoot, false));

        foreach (var position in new[] { At(1), At(3, true, field), At(3, false, field), result })
        {
            Assert.IsEmpty(Errors(At(0), position));
            Assert.IsEmpty(Errors(At(0, false), position));
        }

        CollectionAssert.Contains(Errors(At(0), At(2)).ToList(), "observe/0: the place does not fit the signature.", "a long is no position");
        Assert.IsNotEmpty(Errors(At(0), At(0)), "an array is no position");
        Assert.IsNotEmpty(Errors(At(0), At(9)));
        Assert.IsNotEmpty(Errors(At(9), At(1)));
        Assert.IsNotEmpty(Errors(At(3), At(1)), "an object has no entries");
        Assert.IsNotEmpty(Errors(result, At(1)), "a number has no entries");
        Assert.IsEmpty(Errors(At(3, true, field), At(1)), "the DLL says what the field is");

        Assert.IsEmpty(Errors(At(0), At(1), true));
        CollectionAssert.Contains(Errors(At(0, false), At(1), true).ToList(), "observe/0: the precondition reads fields as they are before the call.", "the precondition does not read the entries after the call");
        CollectionAssert.Contains(Errors(At(0), At(3, false, field), true).ToList(), "observe/0: the precondition reads fields as they are before the call.");
        CollectionAssert.Contains(Errors(At(0), result, true).ToList(), "observe/0: the result does not exist before the call.");
    }

    [TestMethod] // issue 580
    public void EntriesAtComputedPositionsAreTheSameOnlyInEveryPart()
    {
        static IrPlace At(int root, bool old = true) => new(root, [], old);
        var (units, parts) = (new IrField("N.C", "Units"), new IrField("N.C", "Parts"));
        IrObservation[] all =
        [
            IrObservation.Entry(At(0), At(1), [], IrType.Int32), IrObservation.Entry(At(0, false), At(1), [], IrType.Int32), IrObservation.Entry(At(0), At(1, false), [], IrType.Int32),
            IrObservation.Entry(At(0), At(2), [], IrType.Int32), IrObservation.Entry(At(0), At(1), [units], IrType.Int32), IrObservation.Entry(At(0), At(1), [parts], IrType.Int32),
            IrObservation.Entry(At(0), At(1), [], IrType.Bool), IrObservation.Entry(At(0), At(1), [], null),
        ];
        Assert.HasCount(all.Length, all.Distinct());
        Assert.AreEqual(all[4], IrObservation.Entry(At(0), At(1), [new IrField("N.C", "Units")], IrType.Int32));
        CollectionAssert.AreEqual(new[] { units }, all[4].Fields.ToArray());
    }

    [TestMethod] // issue 567
    public void TheComparisonOfEntriesCanReadTheCall()
    {
        static IrPlace At(int root, bool old = true, params IrField[] fields) => new(root, fields, old);
        var less = Ir.Bin(IrOp.Lt, IrExpr.Param(0, IrType.Int32), IrExpr.Param(1, IrType.Int32));
        var array = IrSlot.Array(IrSlot.Of(IrType.Int32));
        IReadOnlyList<string> Errors(IrExpr? requires, IrPlace other, bool anyOrder = false, int times = 1)
            => IrTypeChecker.Check(new IrRule("R1", new IrTarget("A", "N.T", "M", false, [array, IrSlot.Of(IrType.Int32), IrSlot.Class("N.C")], IrSlot.Of(IrType.Int32)), requires, Ir.True,
                Enumerable.Range(0, times).Select(n => IrObservation.Items(At(0, n == 0), At(0, n == 0), [IrObservation.Value(At(0), IrType.Int32), IrObservation.Value(other, IrType.Int32)], less, anyOrder)).ToList()));
        var before = IrExpr.Param(0, IrType.Bool);
        var result = At(IrPlace.ResultRoot, false);
        var field = new IrField("N.C", "Max");

        Assert.IsEmpty(Errors(before, At(3)));
        Assert.IsEmpty(Errors(before, At(4, true, field)));
        Assert.IsEmpty(Errors(null, At(4, false, field)));
        Assert.IsEmpty(Errors(null, result));
        Assert.IsNotEmpty(Errors(null, At(4)), "a reference is no number");
        Assert.IsNotEmpty(Errors(null, At(5)), "there is no such argument");
        CollectionAssert.Contains(Errors(before, result).ToList(), "observe/0: the result does not exist before the call.");
        CollectionAssert.Contains(Errors(before, At(4, false, field)).ToList(), "observe/0: the precondition reads fields as they are before the call.");
        CollectionAssert.Contains(Errors(null, At(3), anyOrder: true).ToList(), "observe/0: a comparison in any order reads nothing but the entries.");
        CollectionAssert.Contains(Errors(null, At(1), anyOrder: true, times: 2).ToList(), "observe: a rule compares at most one pair of arrays or lists in any order.");
    }

    /// <summary>Only the entries of one array or list are counted (ADR-74).</summary>
    [TestMethod] // issue 568
    public void ANumberOfEntriesIsAboutOneArray()
    {
        static IrPlace At(int root) => new(root, [], true);
        var array = IrSlot.Array(IrSlot.Of(IrType.Int32));
        IReadOnlyList<string> Errors(int right, bool anyOrder = false)
            => IrTypeChecker.Check(new IrRule("R1", new IrTarget("A", "N.T", "M", false, [array, array], IrSlot.Of(IrType.Int32)), null, Ir.Bin(IrOp.Eq, IrExpr.Param(0, IrType.Int32), IrExpr.Result(IrType.Int32)),
                [IrObservation.Items(At(0), At(right), [IrObservation.Value(At(0), IrType.Int32)], Ir.Bin(IrOp.Gt, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(0)), anyOrder, counts: true)]));

        Assert.IsEmpty(Errors(0));
        CollectionAssert.Contains(Errors(1).ToList(), "observe/0: only the entries of one array or list are counted.");
        CollectionAssert.Contains(Errors(0, anyOrder: true).ToList(), "observe/0: only the entries of one array or list are counted.");
    }

    [TestMethod]
    public void ClausesMustBeBool()
    {
        Rejected(Ir.R, "ensures: postcondition must be Bool.");
        Rejected(Ir.True, "requires: precondition must be Bool.", requires: Ir.A);
        Accepted(Ir.True, requires: Ir.F);
    }

    [TestMethod]
    public void ResultIsOnlyAvailableInThePostconditionAndHasTheReturnType()
    {
        Rejected(Ir.True, "requires/0: the result is not available in the precondition.", requires: Ir.Bin(IrOp.Eq, Ir.R, Ir.A));
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Result(IrType.Int32), Ir.N), "ensures/0: result has type Int64, not Int32.");
        Accepted(Ir.Bin(IrOp.Eq, Ir.R, Ir.A));
    }

    [TestMethod]
    public void ParametersMustExistWithTheDeclaredType()
    {
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Param(4, IrType.Int64), Ir.A), "ensures/0: parameter index 4 is outside the signature.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Param(-1, IrType.Int64), Ir.A), "ensures/0: parameter index -1 is outside the signature.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Param(2, IrType.Int64), Ir.A), "ensures/0: parameter 2 has type Int32, not Int64.");
        Accepted(Ir.Bin(IrOp.Eq, IrExpr.Param(3, IrType.Bool), Ir.True));
    }

    [TestMethod]
    public void ConstantsMustBeCanonicalAndInRange()
    {
        Rejected(Ir.Bin(IrOp.Eq, Ir.N, IrExpr.Const(IrType.Int32, "2147483648")), "ensures/1: constant '2147483648' does not fit Int32.");
        Rejected(IrExpr.Const(IrType.Bool, "yes"), "ensures: constant 'yes' does not fit Bool.");
        Accepted(Ir.Bin(IrOp.Eq, Ir.N, IrExpr.Const(IrType.Int32, "2147483647")));

        Assert.IsTrue(IrConstants.IsValid(IrType.Bool, "true"));
        Assert.IsTrue(IrConstants.IsValid(IrType.Bool, "false"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Bool, "True"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Bool, null));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, "abc"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, "007"), "leading zeros");
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, "+1"), "plus sign");
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, "-0"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, " 1"));
        Assert.IsTrue(IrConstants.IsValid(IrType.Int64, "0"));
        Assert.IsTrue(IrConstants.IsValid(IrType.Int32, "-2147483648"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int32, "-2147483649"));
        Assert.IsTrue(IrConstants.IsValid(IrType.Int32, "2147483647"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int32, "2147483648"));
        Assert.IsTrue(IrConstants.IsValid(IrType.Int64, "-9223372036854775808"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, "-9223372036854775809"));
        Assert.IsTrue(IrConstants.IsValid(IrType.Int64, "9223372036854775807"));
        Assert.IsFalse(IrConstants.IsValid(IrType.Int64, "9223372036854775808"));
    }

    [TestMethod]
    public void UnaryOperatorsRequireMatchingOperands()
    {
        Accepted(IrExpr.Unary(IrOp.Not, IrType.Bool, false, Ir.F));
        Rejected(IrExpr.Unary(IrOp.Not, IrType.Bool, false, Ir.A), "ensures: not expects Bool without overflow mode.");
        Rejected(IrExpr.Unary(IrOp.Not, IrType.Bool, true, Ir.F), "ensures: not expects Bool without overflow mode.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Unary(IrOp.Not, IrType.Int64, false, Ir.F), Ir.A), "ensures/0: not expects Bool without overflow mode.");

        Accepted(Ir.Bin(IrOp.Eq, IrExpr.Unary(IrOp.Neg, IrType.Int32, false, Ir.N), Ir.N));
        Rejected(IrExpr.Unary(IrOp.Neg, IrType.Bool, false, Ir.F), "ensures: neg expects a signed integer operand of the same type.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Unary(IrOp.Neg, IrType.Int64, false, Ir.N), Ir.A), "ensures/0: neg expects a signed integer operand of the same type.");
        Rejected(IrExpr.Unary(IrOp.Add, IrType.Bool, false, Ir.F), "ensures: operator Add is not unary.");
    }

    [TestMethod]
    public void DivisionAndBitsRequireTwoIntegersWithoutOverflowMode()
    {
        foreach (var op in new[] { IrOp.Div, IrOp.Rem, IrOp.BitAnd, IrOp.BitOr, IrOp.BitXor })
        {
            Accepted(Ir.Bin(IrOp.Eq, IrExpr.Binary(op, IrType.Int32, false, Ir.N, Ir.N), Ir.N));
            Rejected(Ir.Bin(IrOp.Eq, IrExpr.Binary(op, IrType.Int32, true, Ir.N, Ir.N), Ir.N), "ensures/0: " + op + " expects two integers of the result type without overflow mode.");
            Rejected(Ir.Bin(IrOp.Eq, IrExpr.Binary(op, IrType.Int32, false, Ir.N, Ir.A), Ir.N), "ensures/0: " + op + " expects two integers of the result type without overflow mode.");
        }
    }

    [TestMethod]
    public void UnsignedNumbersWidenButHaveNoNegation()
    {
        var one = IrExpr.Const(IrType.UInt32, "1");
        Accepted(Ir.Bin(IrOp.Eq, IrExpr.WidenUn(one), IrExpr.Const(IrType.UInt64, "18446744073709551615")));
        Accepted(Ir.Bin(IrOp.Eq, IrExpr.Widen(one), Ir.A));
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.WidenUn(Ir.N), IrExpr.WidenUn(one)), "ensures/0: widenun widens exactly UInt32 to UInt64.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Unary(IrOp.Neg, IrType.UInt32, false, one), one), "ensures/0: neg expects a signed integer operand of the same type.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Const(IrType.UInt32, "-1"), one), "ensures/0: constant '-1' does not fit UInt32.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Const(IrType.UInt64, "18446744073709551616"), IrExpr.WidenUn(one)), "ensures/0: constant '18446744073709551616' does not fit UInt64.");
    }

    [TestMethod]
    public void ArithmeticRequiresTwoIntegersOfTheResultType()
    {
        Accepted(Ir.Bin(IrOp.Eq, Ir.Sub(Ir.N, Ir.N), Ir.N));
        Rejected(Ir.Bin(IrOp.Add, Ir.F, Ir.F), "ensures: Add expects two integers of the result type.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Binary(IrOp.Add, IrType.Int64, false, Ir.N, Ir.A), Ir.A), "ensures/0: Add expects two integers of the result type.");
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Binary(IrOp.Sub, IrType.Int64, false, Ir.A, Ir.N), Ir.A), "ensures/0: Sub expects two integers of the result type.");
    }

    [TestMethod]
    public void OrderingRequiresTwoIntegersOfTheSameWidthWithoutOverflowMode()
    {
        foreach (var op in new[] { IrOp.Lt, IrOp.Le, IrOp.Gt, IrOp.Ge })
        {
            Accepted(Ir.Bin(op, Ir.A, Ir.B));
            Rejected(Ir.Bin(op, Ir.F, Ir.F), "ensures: " + op + " expects two integers of the same type.");
            Rejected(Ir.Bin(op, Ir.A, Ir.N), "ensures: " + op + " expects two integers of the same type.");
            Rejected(Ir.Bin(op, Ir.A, Ir.B, isChecked: true), "ensures: " + op + " expects two integers of the same type.");
            Rejected(Ir.Bin(IrOp.Eq, Ir.Bin(op, Ir.A, Ir.B, type: IrType.Int64), Ir.A), "ensures/0: " + op + " expects two integers of the same type.");
        }
    }

    [TestMethod]
    public void EqualityRequiresOperandsOfTheSameType()
    {
        foreach (var op in new[] { IrOp.Eq, IrOp.Ne })
        {
            Accepted(Ir.Bin(op, Ir.F, Ir.True));
            Accepted(Ir.Bin(op, Ir.N, Ir.N));
            Rejected(Ir.Bin(op, Ir.A, Ir.N), "ensures: " + op + " expects two operands of the same type.");
            Rejected(Ir.Bin(op, Ir.A, Ir.B, isChecked: true), "ensures: " + op + " expects two operands of the same type.");
            Rejected(Ir.Bin(IrOp.Lt, Ir.Bin(op, Ir.A, Ir.B, type: IrType.Int64), Ir.A), "ensures/0: " + op + " expects two operands of the same type.");
        }
    }

    [TestMethod]
    public void LogicRequiresBoolOperands()
    {
        foreach (var op in new[] { IrOp.And, IrOp.Or })
        {
            Accepted(Ir.Bin(op, Ir.F, Ir.True));
            Rejected(Ir.Bin(op, Ir.A, Ir.True), "ensures: " + op + " expects two Bool operands.");
            Rejected(Ir.Bin(op, Ir.True, Ir.A), "ensures: " + op + " expects two Bool operands.");
            Rejected(Ir.Bin(op, Ir.F, Ir.True, isChecked: true), "ensures: " + op + " expects two Bool operands.");
            Rejected(Ir.Bin(IrOp.Lt, Ir.Bin(op, Ir.F, Ir.True, type: IrType.Int64), Ir.A), "ensures/0: " + op + " expects two Bool operands.");
        }

        Rejected(Ir.Bin(IrOp.Neg, Ir.F, Ir.True), "ensures: operator Neg is not binary.");
    }

    [TestMethod]
    public void ConditionalRequiresBoolConditionAndBranchesOfItsType()
    {
        Accepted(Ir.Bin(IrOp.Eq, IrExpr.Cond(IrType.Int64, Ir.F, Ir.A, Ir.B), Ir.R));
        const string message = "ensures/0: cond expects Bool and two branches of the result type.";
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Cond(IrType.Int64, Ir.A, Ir.A, Ir.B), Ir.R), message);
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Cond(IrType.Int64, Ir.F, Ir.N, Ir.B), Ir.R), message);
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Cond(IrType.Int64, Ir.F, Ir.A, Ir.N), Ir.R), message);
    }

    [TestMethod]
    public void WidenAcceptsExactlyInt32()
    {
        Accepted(Ir.Bin(IrOp.Eq, IrExpr.Widen(Ir.N), Ir.A));
        Rejected(Ir.Bin(IrOp.Eq, IrExpr.Widen(Ir.A), Ir.A), "ensures/0: widen widens exactly Int32 or UInt32 to Int64.");
    }

    [TestMethod]
    public void ErrorsCarryThePathOfNestedOperands()
        => Rejected(
            Ir.Bin(IrOp.And, Ir.True, Ir.Bin(IrOp.Eq, Ir.A, IrExpr.Cond(IrType.Int64, Ir.F, Ir.A, IrExpr.Param(9, IrType.Int64)))),
            "ensures/1/1/2: parameter index 9 is outside the signature.");

    [TestMethod]
    public void RuleIdsAreOneUppercaseLetterThenUppercaseLettersOrDigitsUpToSixteen()
    {
        Assert.IsTrue(SelvageRuleId.IsValid("A"));
        Assert.IsTrue(SelvageRuleId.IsValid("Z9"));
        Assert.IsTrue(SelvageRuleId.IsValid("ABCDEFGH01234567"), "16 characters are allowed.");
        Assert.IsFalse(SelvageRuleId.IsValid("ABCDEFGH012345678"), "17 characters are not.");
        Assert.IsFalse(SelvageRuleId.IsValid(null));
        Assert.IsFalse(SelvageRuleId.IsValid(""));
        Assert.IsFalse(SelvageRuleId.IsValid("1A"), "Ziffer am Anfang");
        Assert.IsFalse(SelvageRuleId.IsValid("a1"), "lowercase letter at the start");
        Assert.IsFalse(SelvageRuleId.IsValid("Ab"), "lowercase letter");
        Assert.IsFalse(SelvageRuleId.IsValid("A-1"), "character below the digits");
        Assert.IsFalse(SelvageRuleId.IsValid("A:1"), "character between digits and letters");
    }
}

/// <summary>The serialization is fixed byte for byte.</summary>
[TestClass]
public sealed class IrJsonWriterTests
{
    private static string Expr(IrExpr e)
    {
        var sb = new StringBuilder();
        IrJsonWriter.WriteExpr(sb, e);
        return sb.ToString();
    }

    [TestMethod]
    public void EmptyDocumentHasSchemaAndEmptyRuleList()
        => Assert.AreEqual("{\n  \"schema\": \"selvage.contract-ir/1\",\n  \"rules\": []\n}\n", IrJsonWriter.Write([]));

    [TestMethod]
    public void RuleWithoutPreconditionWritesNullAndFixedKeyOrder()
    {
        var rule = Ir.Rule(Ir.Bin(IrOp.Eq, Ir.R, Ir.A));
        Assert.AreEqual(Ir.Lf("""
            {
              "rule": "R01",
              "target": {
                "assembly": "Shop",
                "type": "Shop.Calc",
                "method": "M",
                "parameters": ["Int64", "Int64", "Int32", "Bool"],
                "returns": "Int64",
                "signature": "System.Int64 Shop.Calc::M(System.Int64,System.Int64,System.Int32,System.Boolean)"
              },
              "requires": null,
              "ensures": {"k": "binary", "t": "Bool", "op": "eq", "a": [{"k": "result", "t": "Int64"}, {"k": "param", "t": "Int64", "i": 0}]}
            }

            """), IrJsonWriter.WriteRule(rule));
    }

    [TestMethod]
    public void DocumentSortsRulesByIdAndIndentsThem()
    {
        var parameterless = new IrTarget("Shop", "Calc", "Zero", [], IrType.Bool);
        var json = IrJsonWriter.Write([new IrRule("B", parameterless, Ir.True, Ir.True), new IrRule("A", parameterless, null, Ir.True)]);
        Assert.AreEqual(Ir.Lf("""
            {
              "schema": "selvage.contract-ir/1",
              "rules": [
                {
                  "rule": "A",
                  "target": {
                    "assembly": "Shop",
                    "type": "Calc",
                    "method": "Zero",
                    "parameters": [],
                    "returns": "Bool",
                    "signature": "System.Boolean Calc::Zero()"
                  },
                  "requires": null,
                  "ensures": {"k": "const", "t": "Bool", "v": "true"}
                },
                {
                  "rule": "B",
                  "target": {
                    "assembly": "Shop",
                    "type": "Calc",
                    "method": "Zero",
                    "parameters": [],
                    "returns": "Bool",
                    "signature": "System.Boolean Calc::Zero()"
                  },
                  "requires": {"k": "const", "t": "Bool", "v": "true"},
                  "ensures": {"k": "const", "t": "Bool", "v": "true"}
                }
              ]
            }

            """), json);
    }

    [TestMethod]
    public void OverflowModeIsWrittenOnlyForArithmetic()
    {
        Assert.AreEqual("""{"k": "unary", "t": "Int64", "op": "neg", "checked": true, "a": [{"k": "param", "t": "Int64", "i": 0}]}""",
            Expr(IrExpr.Unary(IrOp.Neg, IrType.Int64, true, Ir.A)));
        Assert.AreEqual("""{"k": "unary", "t": "Bool", "op": "not", "a": [{"k": "param", "t": "Bool", "i": 3}]}""",
            Expr(IrExpr.Unary(IrOp.Not, IrType.Bool, false, Ir.F)));
        Assert.AreEqual("""{"k": "binary", "t": "Int64", "op": "add", "checked": false, "a": [{"k": "param", "t": "Int64", "i": 0}, {"k": "const", "t": "Int64", "v": "-5"}]}""",
            Expr(Ir.Add(Ir.A, IrExpr.Int64(-5))));
        Assert.AreEqual("""{"k": "binary", "t": "Int32", "op": "sub", "checked": true, "a": [{"k": "param", "t": "Int32", "i": 2}, {"k": "const", "t": "Int32", "v": "1"}]}""",
            Expr(Ir.Sub(Ir.N, IrExpr.Int32(1), isChecked: true)));
        Assert.AreEqual("""{"k": "cond", "t": "Int64", "a": [{"k": "param", "t": "Bool", "i": 3}, {"k": "result", "t": "Int64"}, {"k": "widen", "t": "Int64", "a": [{"k": "param", "t": "Int32", "i": 2}]}]}""",
            Expr(IrExpr.Cond(IrType.Int64, Ir.F, Ir.R, IrExpr.Widen(Ir.N))));
    }

    [TestMethod]
    public void QuoteEscapesControlAndNonAsciiCharacters()
    {
        Assert.AreEqual("\"plain ~\"", IrJsonWriter.Quote("plain ~"));
        Assert.AreEqual("\"a\\\"b\\\\c\"", IrJsonWriter.Quote("a\"b\\c"));
        Assert.AreEqual("\"\\n\\r\\t\"", IrJsonWriter.Quote("\n\r\t"));
        Assert.AreEqual("\"\\u0001\\u001f\"", IrJsonWriter.Quote("\u0001\u001f"));
        Assert.AreEqual("\"\\u007f\\u00e4\\u20ac\"", IrJsonWriter.Quote("\u007f\u00e4\u20ac"));
        Assert.AreEqual("\"\"", IrJsonWriter.Quote(""));
    }

    [TestMethod]
    public void NamesAreLowerCase()
    {
        Assert.AreEqual("widen", IrJsonWriter.KindName(IrKind.Widen));
        Assert.AreEqual("ge", IrJsonWriter.OpName(IrOp.Ge));
    }
}

[TestClass]
public sealed class IrModelTests
{
    [TestMethod]
    public void FactoriesSetKindTypeAndInvariantText()
    {
        Assert.AreEqual("false", IrExpr.Bool(false).Value);
        Assert.AreEqual("true", IrExpr.Bool(true).Value);
        Assert.AreEqual("-2147483648", IrExpr.Int32(int.MinValue).Value);
        Assert.AreEqual("9223372036854775807", IrExpr.Int64(long.MaxValue).Value);
        Assert.AreEqual(IrKind.Const, IrExpr.Int32(1).Kind);
        Assert.AreEqual(-1, IrExpr.Int32(1).Index);
        Assert.AreEqual(2, Ir.N.Index);
        Assert.IsNull(Ir.N.Value);
        Assert.IsEmpty(Ir.N.Children);
        Assert.AreEqual(IrType.Int64, IrExpr.Widen(Ir.N).Type);
        var cond = IrExpr.Cond(IrType.Int64, Ir.F, Ir.A, Ir.B);
        CollectionAssert.AreEqual(new[] { Ir.F, Ir.A, Ir.B }, cond.Children.ToArray());
        Assert.AreEqual(IrOp.None, cond.Op);
        Assert.IsTrue(Ir.Add(Ir.A, Ir.B, isChecked: true).Checked);
    }

    [TestMethod]
    public void SignatureUsesClrNames()
    {
        Assert.AreEqual("System.Int64 Shop.Calc::M(System.Int64,System.Int64,System.Int32,System.Boolean)", Ir.Target.Signature);
        Assert.AreEqual("System.Boolean", IrTarget.ClrName(IrType.Bool));
        Assert.AreEqual("System.Int32", IrTarget.ClrName(IrType.Int32));
        Assert.AreEqual("System.Int64", IrTarget.ClrName(IrType.Int64));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => IrTarget.ClrName((IrType)99));
    }

    [TestMethod]
    public void RuleKeepsItsParts()
    {
        var rule = Ir.Rule(Ir.True, Ir.F, "X1");
        Assert.AreEqual("X1", rule.Id);
        Assert.AreSame(Ir.Target, rule.Target);
        Assert.AreSame(Ir.F, rule.Requires);
        Assert.AreSame(Ir.True, rule.Ensures);
        Assert.AreEqual("Shop.Calc", rule.Target.DeclaringType);
        Assert.AreEqual("M", rule.Target.Method);
        Assert.AreEqual(IrType.Int64, rule.Target.Returns);
    }
}
