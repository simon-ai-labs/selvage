namespace Selvage.Frontend.Tests;

[TestClass]
public sealed class FloatingContractTests
{
    // issue 351
    [TestMethod]
    [DataRow("Single", 32, 0x7f800000UL)]
    [DataRow("Double", 64, 0x7ff0000000000000UL)]
    public void FloatingRelationsAgreeWithRuntime(string name, int width, ulong infinity)
    {
        var type = Enum.Parse<IrType>(name);
        var sign = 1UL << (width - 1);
        ulong[] bits = [0, 1, infinity - 1, infinity, infinity + 1, sign - 1];
        var values = bits.Concat(bits.Select(b => b | sign)).ToList();
        double Read(ulong b) => width == 32 ? BitConverter.UInt32BitsToSingle((uint)b) : BitConverter.UInt64BitsToDouble(b);
        var x = IrExpr.Param(0, type);
        var y = IrExpr.Param(1, type);
        var minus = IrExpr.Unary(IrOp.Neg, type, false, x);
        var nan = IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, x);
        foreach (var a in values)
        {
            var left = IrValue.Of(type, a);
            Assert.AreEqual(IrValue.Of(type, a ^ sign), IrEvaluator.Evaluate(minus, [left], null));
            Assert.AreEqual(double.IsNaN(Read(a)), IrEvaluator.Evaluate(nan, [left], null).IsTrue);
            foreach (var b in values)
            {
                var (l, r) = (Read(a), Read(b));
                void Check(IrOp op, bool expected)
                {
                    var comparison = IrExpr.Binary(op, IrType.Bool, false, x, y);
                    Assert.AreEqual(IrValue.Of(expected), IrEvaluator.Evaluate(comparison, [left, IrValue.Of(type, b)], null), $"{a} {op} {b}");
                }

                Check(IrOp.Eq, l == r);
                Check(IrOp.Ne, l != r);
                Check(IrOp.Lt, l < r);
                Check(IrOp.Le, l <= r);
                Check(IrOp.Gt, l > r);
                Check(IrOp.Ge, l >= r);
            }
        }
    }

    // issue 351
    [TestMethod]
    [DataRow("Single", "4294967295", "4294967296")]
    [DataRow("Double", "18446744073709551615", "18446744073709551616")]
    public void FloatingContractsRejectArithmeticAndMixedWidths(string name, string max, string outside)
    {
        var type = Enum.Parse<IrType>(name);
        Assert.IsTrue(IrConstants.IsValid(type, max));
        foreach (var invalid in new[] { "-1", "00", "1.5", "NaN", outside })
        {
            Assert.IsFalse(IrConstants.IsValid(type, invalid));
        }

        var target = new IrTarget("A", "N.T", "M", [type], type);
        var x = IrExpr.Param(0, type);
        IReadOnlyList<string> Errors(IrExpr e) => IrTypeChecker.Check(new IrRule("R01", target, null,
            IrExpr.Binary(IrOp.Eq, IrType.Bool, false, e, e)));
        Assert.IsEmpty(Errors(IrExpr.Unary(IrOp.Neg, type, false, x)));
        Assert.IsNotEmpty(Errors(IrExpr.Unary(IrOp.Neg, type, true, x)));
        Assert.IsNotEmpty(Errors(IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, IrExpr.Int32(1))));
        Assert.IsNotEmpty(Errors(IrExpr.Binary(IrOp.Add, type, false, x, x)));
        Assert.IsNotEmpty(Errors(IrExpr.Binary(IrOp.Lt, IrType.Bool, true, x, x)));
        var other = Enum.Parse<IrType>(name == "Single" ? "Double" : "Single");
        Assert.IsNotEmpty(Errors(IrExpr.Binary(IrOp.Ge, IrType.Bool, false, x, IrExpr.Const(other, "0"))));
    }

    // issue 351
    [TestMethod]
    [DataRow(IrType.Single, "single", "2147483648")]
    [DataRow(IrType.Double, "double", "9223372036854775808")]
    public void ProgramContractPreservesWidthAndNegativeZero(IrType type, string name, string bits)
    {
        var nan = IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, IrExpr.Param(0, type));
        var post = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(type), IrExpr.Const(type, bits));
        var rule = new IrRule("R01", new IrTarget("A", "T", "M", [type], type), nan, post,
            [IrObservation.Value(new IrPlace(0, [], true), type)]);
        Assert.IsEmpty(IrTypeChecker.Check(rule));

        var contract = LeanEmitter.ProgramContract(rule, _ => "0", _ => "0");
        StringAssert.Contains(contract, "Selvage.Op1.isNaN");
        StringAssert.Contains(contract, "Selvage.Expr.param 0 Selvage.Ty." + name);
        StringAssert.Contains(contract, "Selvage.Expr.result Selvage.Ty." + name);
        StringAssert.Contains(contract, "Selvage.Val." + name + " " + bits);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => LeanEmitter.Contract(rule));
    }
}
