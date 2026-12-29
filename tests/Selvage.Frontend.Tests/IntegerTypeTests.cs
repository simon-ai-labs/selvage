namespace Selvage.Frontend.Tests;

/// <summary>Integers of every width and sign in signatures and contracts (issue 45), division, remainder and bits in contracts (issue 25).</summary>
[TestClass]
public sealed class IntegerTypeTests
{
    private static BindingResult Bind(string member)
        => ContractBinder.Bind(TestSources.Compile("using Selvage; namespace N; public enum Flag : byte { A = 1, B = 2 } public static class T { [Verify] " + member + " }"));

    private static IrRule Single(string member)
    {
        var result = Bind(member);
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    [TestMethod]
    [DataRow("sbyte", IrNumber.SByte, IrType.Int32)]
    [DataRow("byte", IrNumber.Byte, IrType.Int32)]
    [DataRow("short", IrNumber.Int16, IrType.Int32)]
    [DataRow("ushort", IrNumber.UInt16, IrType.Int32)]
    [DataRow("int", IrNumber.Int32, IrType.Int32)]
    [DataRow("uint", IrNumber.UInt32, IrType.UInt32)]
    [DataRow("long", IrNumber.Int64, IrType.Int64)]
    [DataRow("ulong", IrNumber.UInt64, IrType.UInt64)]
    public void EveryIntegerTypeIsInTheProfile(string type, IrNumber number, IrType read)
    {
        var rule = Single($"public static {type} Id({type} a) {{ Spec.Ensures(({type} r) => r == a); return a; }}");

        Assert.AreEqual(number, rule.Target.Declared.Single().Number);
        Assert.AreEqual(read, rule.Target.Returns);
        Assert.AreEqual("System." + number, rule.Target.Declared.Single().Name);
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        StringAssert.Contains(LeanEmitter.ProgramContract(rule, _ => "0", _ => "0"), "params := [" + (number is IrNumber.Int32 or IrNumber.Int64 ? "." + type.Replace("int", "int32").Replace("long", "int64")
            : ".num ." + (number.IsSigned() ? "i" : "u") + number.Bits()) + "]");
    }

    [TestMethod]
    public void RangesAreThoseOfTheTypes()
    {
        foreach (var (number, min, max) in new[] { (IrNumber.SByte, "-128", "127"), (IrNumber.Byte, "0", "255"), (IrNumber.UInt32, "0", "4294967295"), (IrNumber.Int64, "-9223372036854775808", "9223372036854775807"), (IrNumber.UInt64, "0", "18446744073709551615") })
        {
            Assert.AreEqual(min, number.Min().ToString());
            Assert.AreEqual(max, number.Max().ToString());
            Assert.IsFalse(number.Contains(number.Max() + 1) || number.Contains(number.Min() - 1));
            Assert.AreEqual(number, IrNumbers.Parse(number.ClrName()));
        }

        Assert.IsNull(IrNumbers.Parse("System.Decimal"));
    }

    [TestMethod]
    [DataRow("a / 2u + a % 2u", "Op2.rem")]
    [DataRow("(a & 15u) | 3u", "Op2.bitOr")]
    [DataRow("a ^ 1u", "Op2.bitXor")]
    [DataRow("~a", "Selvage.Val.uint32 4294967295")]
    public void DivisionAndBitsAreBound(string value, string expected)
        => StringAssert.Contains(LeanEmitter.Contract(Single("public static uint M(uint a) { Spec.Ensures((uint r) => r == (" + value + ")); return a; }")), expected);

    [TestMethod]
    public void ComplementOfASignedNumberTurnsItsSign()
        => StringAssert.Contains(LeanEmitter.Contract(Single("public static int M(int a) { Spec.Ensures((int r) => r == ~a); return ~a; }")), "(Selvage.Val.int32 (-1))");

    [TestMethod]
    public void FlagsOfANarrowEnumAreTested()
        => StringAssert.Contains(LeanEmitter.Contract(Single("public static bool M(Flag f) { Spec.Ensures((bool r) => r == ((f & Flag.B) != 0)); return (f & Flag.B) != 0; }")), "Op2.bitAnd");

    [TestMethod]
    [DataRow("(ulong)a == r", "Selvage.Expr.widenUn")]
    [DataRow("(long)a >= 0L", "Selvage.Expr.widen\n")]
    public void UnsignedNumbersWidenToBothWideTypes(string condition, string expected)
        => StringAssert.Contains(LeanEmitter.Contract(Single("public static ulong M(uint a) { Spec.Ensures((ulong r) => " + condition + "); return a; }")).ReplaceLineEndings("\n"), expected);

    [TestMethod]
    [DataRow("public static byte M(int a) { Spec.Ensures((byte r) => r == (byte)a); return (byte)a; }", "SEL1006", "narrowing conversion from int to byte")]
    [DataRow("public static uint M(int a) { Spec.Ensures((uint r) => r == (uint)a); return (uint)a; }", "SEL1006", "narrowing conversion from int to uint")]
    [DataRow("public static uint M(byte a) { Spec.Ensures((uint r) => r == a); return a; }", "SEL1006", "implicit conversion from byte to uint")]
    [DataRow("public static Flag M(Flag a) { Spec.Ensures((Flag r) => r == a + 1); return a; }", "SEL1001", "arithmetic outside int")]
    [DataRow("public static bool M(bool a) { Spec.Ensures((bool r) => r == (a ^ true)); return !a; }", "SEL1001", "a ^ true")]
    public void WhatChangesTheNumberIsRefused(string member, string id, string text)
    {
        var refused = Bind(member).Diagnostics.Single();
        Assert.AreEqual(id, refused.Id);
        StringAssert.Contains(refused.GetMessage(), text);
    }

    // issue 353
    [TestMethod]
    [DataRow("sbyte")]
    [DataRow("byte")]
    [DataRow("short")]
    [DataRow("ushort")]
    [DataRow("int")]
    [DataRow("uint")]
    [DataRow("long")]
    [DataRow("ulong")]
    public void IntegerMathInContracts(string type)
    {
        var rule = Single($"public static {type} M({type} a, {type} b) {{ Spec.Ensures(({type} r) => r == System.Math.Clamp(a, System.Math.Min(a,b), System.Math.Max(a,b))); return a; }}");
        Assert.IsEmpty(IrTypeChecker.Check(rule));
    }

    // issue 353
    [TestMethod]
    public void IntegerMathChecksTheOwnerAndTheExpansionInClauses()
    {
        var other = Bind("public static int M(int a) { Spec.Ensures((int r) => r == Max(a,0)); return a; } public static int Max(int a, int b) => b;");
        TestSources.AssertAt(TestSources.Single(other.Diagnostics, "SEL1002"), "Max(a,0)");

        var expression = Enumerable.Range(0, 12).Aggregate("a", (inner, _) => $"System.Math.Max(0,{inner})");
        var large = Bind($"public static int M(int a) {{ Spec.Ensures((int r) => r == {expression}); return a; }}");
        Assert.IsTrue(large.Diagnostics.Any(d => d.Id == "SEL1001"), string.Join("\n", large.Diagnostics));
    }

    // issue 353
    [TestMethod]
    public void IntegerMathInTransitionClausesKeepsItsName()
    {
        var bound = ContractBinder.Bind(TestSources.Compile("""
            using Selvage;
            using static System.Math;
            public static class T
            {
                [Verify]
                [Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
                public static int Next(int state, int action)
                {
                    Spec.State((int s) => Min(s, 1) >= 0);
                    Spec.Step(Max(action, state));
                    return Max(action, state);
                }
            }
            """));
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));
        Assert.HasCount(1, bound.Rules);
    }
}
