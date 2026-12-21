using System.Text;
using System.Text.RegularExpressions;
using Sizzle.Frontend.Emit;
using Microsoft.CodeAnalysis;

namespace Sizzle.Frontend.Tests;

/// <summary>The proof generator: which strategy a signature gets, what the proof says, and what is refused with a reason.</summary>
[TestClass]
public sealed class AutoProofTests
{
    private static AutoProof.Result For(string members, string name = "M", bool valid = true, string type = "public static class Sample")
    {
        var compilation = TestSources.Compile("using Sizzle;\n" + type + "\n{\n" + members + "\n}\n", valid: valid);
        return AutoProof.For(TestSources.Method(compilation, "Sample", name), compilation);
    }

    private static string Proof(string members, string name = "M")
    {
        var result = For(members, name);
        Assert.IsNotNull(result.Proof, result.Reason);
        Assert.IsNull(result.Reason);
        Assert.AreEqual("paths", result.Strategy);
        Assert.AreEqual("", result.Preamble);
        Assert.DoesNotContain("sorry", result.Proof);
        return result.Proof;
    }

    private static string Refused(string members, string name = "M", bool valid = true, string type = "public static class Sample")
    {
        var result = For(members, name, valid, type);
        Assert.IsNull(result.Proof, "The method must stay open.");
        Assert.AreEqual("", result.Strategy);
        Assert.AreEqual("", result.Preamble);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.Reason));
        return result.Reason!;
    }

    /// <summary>The witnesses of the leaves in the order of the proof.</summary>
    private static string[] Witnesses(string proof)
        => Regex.Matches(proof, @"refine ⟨CIL\.executionBound Extracted\.program 0, \?_, (.+), \?run, rfl, \?post⟩").Select(m => m.Groups[1].Value).ToArray();

    private static string[] Cases(string proof)
        => Regex.Matches(proof, @"by_cases c\d+ : (.+)").Select(m => m.Groups[1].Value.TrimEnd('\r')).ToArray();

    private const string General = "public static long M(long a) => a;";

    [TestMethod]
    public void StraightLineMethodGetsOnePathWithTheParameterAsWitness()
        => Assert.AreEqual(Ir.Lf("""
              intro args typed pre
              have typed' : args.map Val.ty = [.int64] := typed
              obtain ⟨p0, rfl⟩ : ∃ (p0 : BitVec 64), args = [.int64 p0] := by
                match args, typed' with
                | [.int64 p0], _ => exact ⟨p0, rfl⟩
              clear typed typed'
              have r0 := toInt_range_64 p0
              simp only [contract] at pre
              sz_unfold at pre
              sz_facts at pre
              first
              | (exfalso; omega)
              | (skip
                 refine ⟨CIL.executionBound Extracted.program 0, ?_, .int64 p0, ?run, rfl, ?post⟩
                 case run => cil_checked_steps []; try rfl
                 case post =>
                   simp only [contract]
                   sz_unfold
                   first
                   | (sz_arith; done)
                   | (simp [] <;> omega)
                   | omega)

            """), Proof(General));

    [TestMethod]
    public void IdentityCastAndSpecCallsDoNotChangeTheProof()
    {
        Assert.AreEqual(Proof(General), Proof("public static long M(long a) => (long)a;"));
        Assert.AreEqual(Proof(General), Proof("public static long M(long a) { Spec.Requires(a > 0L); Spec.Ensures((long r) => r == a); { return a; } }"));
    }

    [TestMethod]
    public void SignaturesOutsideTheGeneratorAreRefusedWithTheSameReason()
    {
        var reason = Refused("public static long M() => 0L;");
        StringAssert.Contains(reason, "six");
        Assert.AreEqual(reason, Refused("public static long M(long a, long b, long c, long d, long e, long f, long g) => a;"));
        Assert.AreEqual(reason, Refused("public static decimal M(long a) => a;"));
        Assert.AreEqual(reason, Refused("public static long M(decimal a) => 0L;"));
        Assert.AreEqual(reason, Refused("public static long M(ref long a) => a;"));
        Assert.AreEqual(reason, Refused("public static bool M(ref bool a) => a;"));
        Assert.AreEqual(reason, Refused("public static bool M(bool a, bool b, bool c, bool d, bool e, bool f, bool g) => a;"));
        Assert.AreEqual(reason, Refused("public long M(long a) => a;", type: "public class Sample"));
        Assert.AreEqual(reason, Refused("public bool M(bool a) => a;", type: "public class Sample"));
        Assert.AreEqual(reason, Refused("[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public int M(int s, int a) => s;", type: "public class Sample"));

        Assert.IsNotNull(For("public static long M(long a, long b, long c, long d, long e, long f) => a;").Proof, "Six parameters are the largest signature.");
    }

    [TestMethod]
    public void MethodsWithoutReadableBodyAreRefused()
    {
        var compilation = TestSources.Compile("public static class Sample { }");
        var abs = compilation.GetTypeByMetadataName("System.Math")!.GetMembers("Abs").OfType<IMethodSymbol>()
            .Single(m => m.Parameters[0].Type.SpecialType == SpecialType.System_Int64);
        var metadata = AutoProof.For(abs, compilation);
        Assert.IsNull(metadata.Proof);
        StringAssert.Contains(metadata.Reason, "source");

        var native = Refused("[System.Runtime.InteropServices.DllImport(\"native\")] public static extern long M(long a);");
        StringAssert.Contains(native, "body");
        Assert.AreNotEqual(metadata.Reason, native);
    }

    [TestMethod]
    public void BooleanSignaturesAreEnumeratedFromOneToSixParameters()
    {
        var one = For("public static bool M(bool a) => !a;");
        Assert.AreEqual("bool-cases", one.Strategy);
        Assert.AreEqual("", one.Preamble);
        Assert.Contains("have typed' : args.map Val.ty = [.bool] := typed\n", one.Proof!);
        Assert.Contains("obtain ⟨p0, rfl⟩ : ∃ p0 : Bool, args = [.bool p0] := by\n", one.Proof!);
        Assert.Contains("  cases p0 <;>\n    first\n    | (exfalso; revert pre; decide +kernel)\n", one.Proof!);
        CollectionAssert.AreEqual(new[] { ".bool true", ".bool false" }, Witnesses(one.Proof!));

        var six = For("public static bool M(bool a, bool b, bool c, bool d, bool e, bool f) => a;");
        Assert.AreEqual("bool-cases", six.Strategy);
        Assert.Contains("cases p0 <;> cases p1 <;> cases p2 <;> cases p3 <;> cases p4 <;> cases p5 <;>\n", six.Proof!);
        Assert.Contains("[.bool, .bool, .bool, .bool, .bool, .bool]", six.Proof!);
    }

    [TestMethod]
    public void TransitionGetsOneLemmaPerPairAtTheSmallestAndLargestBounds()
    {
        var smallest = For("[Transition(InitialState = 0, StateCount = 1, ActionCount = 1)] public static int M(int s, int a) => s;");
        Assert.AreEqual("transition-cases", smallest.Strategy);
        Assert.AreEqual(1, Regex.Matches(smallest.Preamble, "private theorem c_").Count);
        Assert.Contains("private theorem c_0_0 : Case (BitVec.ofInt 32 0) (BitVec.ofInt 32 0) := by\n", smallest.Preamble);
        Assert.Contains("  have hs : p0.toInt = 0 := by omega\n  have ha : p1.toInt = 0 := by omega\n  rcases hs with hs\n", smallest.Proof!);
        Assert.Contains("    · obtain rfl := eq_ofInt_32 ha; exact c_0_0 pre\n", smallest.Proof!);

        var largest = For("[Transition(InitialState = 0, StateCount = 64, ActionCount = 64)] public static int M(int s, int a) => s;");
        Assert.AreEqual(64 * 64, Regex.Matches(largest.Preamble, "private theorem c_").Count);
        Assert.Contains("exact c_63_63 pre", largest.Proof!);
        Assert.DoesNotContain("c_64_", largest.Preamble);

        var uneven = For("[Transition(InitialState = 0, StateCount = 2, ActionCount = 3)] public static int M(int s, int a) => s;");
        Assert.Contains("have hs : p0.toInt = 0 ∨ p0.toInt = 1 := by omega", uneven.Proof!);
        Assert.Contains("have ha : p1.toInt = 0 ∨ p1.toInt = 1 ∨ p1.toInt = 2 := by omega", uneven.Proof!);
        Assert.Contains("rcases ha with ha|ha|ha", uneven.Proof!);
        Assert.Contains("c_1_2", uneven.Preamble);
        Assert.DoesNotContain("c_2_", uneven.Preamble);
    }

    [TestMethod]
    public void TransitionOutsideOneToSixtyFourIsRefused()
    {
        foreach (var bounds in new[] { "StateCount = 0, ActionCount = 2", "StateCount = 65, ActionCount = 2", "StateCount = 2, ActionCount = 0", "StateCount = 2, ActionCount = 65", "StateCount = 2" })
        {
            var reason = Refused("[Transition(InitialState = 0, " + bounds + ")] public static int M(int s, int a) => s;");
            StringAssert.Contains(reason, "[Transition]", bounds);
        }
    }

    [TestMethod]
    public void TransitionAttributeOnAnotherSignatureFallsBackToTheSignature()
    {
        Assert.AreEqual("paths", For("[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public static long M(long s, long a) => s;").Strategy);
        Assert.AreEqual("paths", For("[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public static int M(int s) => s;").Strategy);
        Assert.AreEqual("paths", For("[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public static long M(int s, int a) => 0L;").Strategy);
        Assert.AreEqual("bool-cases", For("[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public static bool M(bool s, bool a) => s;").Strategy);
    }

    [TestMethod]
    public void MixedParametersDistinguishTruthValuesFirstAndUseTheWidthOfEachInteger()
    {
        var proof = Proof("public static int M(bool flag, int a, long b) { if (flag) { return checked(a + 1); } return a; }");
        Assert.Contains("have typed' : args.map Val.ty = [.bool, .int32, .int64] := typed\n", proof);
        Assert.Contains("∃ (p0 : Bool) (p1 : BitVec 32) (p2 : BitVec 64), args = [.bool p0, .int32 p1, .int64 p2] := by\n", proof);
        Assert.DoesNotContain("have r0 ", proof);
        Assert.Contains("  have r1 := toInt_range_32 p1\n  have r2 := toInt_range_64 p2\n", proof);
        Assert.Contains("  have l0 : (1 : BitVec 32).toInt = 1 := by decide\n  cases p0\n  ·\n      simp only [contract] at pre\n", proof);
        Assert.IsEmpty(Cases(proof), "A truth value needs no by_cases.");
        CollectionAssert.AreEqual(new[] { ".int32 p1", ".int32 (p1 + (1 : BitVec 32))" }, Witnesses(proof), "false is handled before true.");
        Assert.Contains("have f0 : -2 ^ 31 ≤ p1.toInt + (1 : BitVec 32).toInt ∧ p1.toInt + (1 : BitVec 32).toInt < 2 ^ 31 := by first | omega | (simp only [l0]; omega)\n", proof);
        Assert.Contains("have k0 := CIL.checkedValues_add_signed_i32 f0\n", proof);
        Assert.Contains("have v0 : (p1 + (1 : BitVec 32)).toInt = p1.toInt + (1 : BitVec 32).toInt := by\n", proof);
        Assert.Contains("rw [BitVec.toInt_add]; simp only [Int.bmod_def]; first | omega | (simp only [l0]; omega)\n", proof);
        Assert.Contains("try simp only [l0] at v0\n", proof);
        Assert.Contains("case run => cil_checked_steps [k0]; try rfl\n", proof);
    }

    [TestMethod]
    public void TwoTruthValuesGiveFourCasesInOrder()
    {
        var proof = Proof("public static long M(bool x, long a, bool y) { if (x && y) { return a; } if (x || y) { return 1L; } return 0L; }");
        Assert.Contains("  cases p0\n  ·\n      cases p2\n      ·\n", proof);
        CollectionAssert.AreEqual(new[] { ".int64 (0 : BitVec 64)", ".int64 (1 : BitVec 64)", ".int64 (1 : BitVec 64)", ".int64 p1" }, Witnesses(proof));
        Assert.Contains("  have l0 : (1 : BitVec 64).toInt = 1 := by decide\n  have l1 : (0 : BitVec 64).toInt = 0 := by decide\n", proof);
        Assert.Contains("first | omega | (simp only [l0, l1]; omega)", Proof("public static long M(bool x, long a, bool y) { if (x && y) { return checked(a + 1L); } return 0L; }"));
    }

    [TestMethod]
    public void EveryComparisonBecomesALessThanOrAnEquationWithTheBranchesInTheRightOrder()
    {
        (string[] Cases, string[] Witnesses, string Proof) Branch(string condition)
        {
            var proof = Proof("public static long M(long a, long b) { if (" + condition + ") { return a; } return b; }");
            return (Cases(proof), Witnesses(proof), proof);
        }

        string[] aThenB = [".int64 p0", ".int64 p1"];
        string[] bThenA = [".int64 p1", ".int64 p0"];

        var less = Branch("a < b");
        CollectionAssert.AreEqual(new[] { "p0.toInt < p1.toInt" }, less.Cases);
        CollectionAssert.AreEqual(aThenB, less.Witnesses);
        Assert.Contains("  · have d0 : ¬ p1.toInt ≤ p0.toInt := by omega\n", less.Proof);
        Assert.Contains("  · have d0 : p1.toInt ≤ p0.toInt := by omega\n", less.Proof);
        Assert.Contains("case run => cil_checked_steps [c0, d0]; try rfl\n", less.Proof);
        Assert.Contains("| (simp [c0, d0] <;> omega)\n", less.Proof);

        var greater = Branch("a > b");
        CollectionAssert.AreEqual(new[] { "p1.toInt < p0.toInt" }, greater.Cases);
        CollectionAssert.AreEqual(aThenB, greater.Witnesses);

        var atLeast = Branch("a >= b");
        CollectionAssert.AreEqual(new[] { "p0.toInt < p1.toInt" }, atLeast.Cases);
        CollectionAssert.AreEqual(bThenA, atLeast.Witnesses);

        var atMost = Branch("a <= b");
        CollectionAssert.AreEqual(new[] { "p1.toInt < p0.toInt" }, atMost.Cases);
        CollectionAssert.AreEqual(bThenA, atMost.Witnesses);

        var equal = Branch("a == b");
        CollectionAssert.AreEqual(new[] { "p0.toInt = p1.toInt" }, equal.Cases);
        CollectionAssert.AreEqual(aThenB, equal.Witnesses);
        Assert.Contains("  · have d0 : p0 = p1 := BitVec.eq_of_toInt_eq (by omega)\n", equal.Proof);
        Assert.Contains("  · have d0 : ¬ p0 = p1 := fun h => c0 (by have e := congrArg BitVec.toInt h; omega)\n", equal.Proof);

        var different = Branch("a != b");
        CollectionAssert.AreEqual(new[] { "p0.toInt = p1.toInt" }, different.Cases);
        CollectionAssert.AreEqual(bThenA, different.Witnesses);

        var negated = Branch("!(a < b)");
        CollectionAssert.AreEqual(new[] { "p0.toInt < p1.toInt" }, negated.Cases);
        CollectionAssert.AreEqual(bThenA, negated.Witnesses);

        // The variable stands on the left of an equation, whichever way the source has it.
        var literalFirst = Branch("0L == a");
        CollectionAssert.AreEqual(new[] { "p0.toInt = 0" }, literalFirst.Cases);
        Assert.Contains("have d0 : p0 = (0 : BitVec 64) := BitVec.eq_of_toInt_eq (by omega)", literalFirst.Proof);
        CollectionAssert.AreEqual(new[] { "p0.toInt = 0" }, Branch("a == 0L").Cases);
    }

    [TestMethod]
    public void LogicIsSplitIntoNestedCasesAndDecidedComparisonsAreNotAskedAgain()
    {
        var and = Proof("public static long M(long a, long b) { if (a < b && a < 0L) { return a; } return b; }");
        CollectionAssert.AreEqual(new[] { "p0.toInt < p1.toInt", "p0.toInt < 0" }, Cases(and));
        CollectionAssert.AreEqual(new[] { ".int64 p0", ".int64 p1", ".int64 p1" }, Witnesses(and));
        Assert.Contains("case run => cil_checked_steps [c0, d0, c1, d1]; try rfl\n", and);

        var or = Proof("public static long M(long a, long b) { if (a < b || a < 0L) { return a; } return b; }");
        CollectionAssert.AreEqual(new[] { "p0.toInt < p1.toInt", "p0.toInt < 0" }, Cases(or));
        CollectionAssert.AreEqual(new[] { ".int64 p0", ".int64 p0", ".int64 p1" }, Witnesses(or));

        var repeated = Proof("public static long M(long a, long b) { if (a > b) { return a > b ? a : b; } return b; }");
        CollectionAssert.AreEqual(new[] { "p1.toInt < p0.toInt" }, Cases(repeated), "The same comparison is decided once per path.");
        CollectionAssert.AreEqual(new[] { ".int64 p0", ".int64 p1" }, Witnesses(repeated));

        var ternary = Proof("public static long M(long a, long b) => a > b ? a : b;");
        CollectionAssert.AreEqual(Witnesses(repeated), Witnesses(ternary));

        var chosen = Proof("public static long M(bool flag, long a, long b) { if (flag ? a > 0L : b > 0L) { return a; } return b; }");
        CollectionAssert.AreEqual(new[] { "0 < p2.toInt", "0 < p1.toInt" }, Cases(chosen), "false first: the else operand.");
        CollectionAssert.AreEqual(new[] { ".int64 p1", ".int64 p2", ".int64 p1", ".int64 p2" }, Witnesses(chosen));

        var elseBranch = Proof("public static long M(long a, long b) { if (a < b) { return a; } else { return b; } }");
        CollectionAssert.AreEqual(new[] { ".int64 p0", ".int64 p1" }, Witnesses(elseBranch));
    }

    [TestMethod]
    public void TruthValuesCompareByCases()
    {
        var equal = Proof("public static long M(bool flag, long a) { if (flag == (a > 0L)) { return a; } return 0L; }");
        CollectionAssert.AreEqual(new[] { ".int64 (0 : BitVec 64)", ".int64 p1", ".int64 p1", ".int64 (0 : BitVec 64)" }, Witnesses(equal));
        var different = Proof("public static long M(bool flag, long a) { if (flag != (a > 0L)) { return a; } return 0L; }");
        CollectionAssert.AreEqual(new[] { ".int64 p1", ".int64 (0 : BitVec 64)", ".int64 (0 : BitVec 64)", ".int64 p1" }, Witnesses(different));
    }

    [TestMethod]
    public void ConstantConditionsLeaveOnlyTheLivePath()
    {
        var never = Proof("private const bool Strict = false; public static long M(long a) { if (Strict) { return 0L; } return a; }");
        Assert.IsEmpty(Cases(never));
        CollectionAssert.AreEqual(new[] { ".int64 p0" }, Witnesses(never));
        var always = Proof("private const bool Strict = true; public static long M(long a) { if (Strict) { return 0L; } return a; }");
        CollectionAssert.AreEqual(new[] { ".int64 (0 : BitVec 64)" }, Witnesses(always));
    }

    [TestMethod]
    public void TruthValuedResultsHaveTrueAndFalseAsWitnesses()
    {
        var positive = Proof("public static bool M(long a) => a > 0L;");
        CollectionAssert.AreEqual(new[] { "0 < p0.toInt" }, Cases(positive));
        CollectionAssert.AreEqual(new[] { ".bool true", ".bool false" }, Witnesses(positive));

        var mixed = Proof("public static bool M(bool flag, int n) { if (!flag) { return false; } return n >= 1; }");
        CollectionAssert.AreEqual(new[] { ".bool false", ".bool false", ".bool true" }, Witnesses(mixed));
        CollectionAssert.AreEqual(new[] { "p1.toInt < 1" }, Cases(mixed));
    }

    [TestMethod]
    public void CheckedArithmeticGetsOneRangeLemmaPerOperationInTheWidthOfTheType()
    {
        var chain = Proof("public static long M(long a, long b) => checked(checked(a + b) - 1L);");
        Assert.Contains("have k0 := CIL.checkedValues_add_signed_i64 f0\n", chain);
        Assert.Contains("have k1 := CIL.checkedValues_sub_signed_i64 f1\n", chain);
        Assert.Contains("have f0 : -2 ^ 63 ≤ p0.toInt + p1.toInt ∧ p0.toInt + p1.toInt < 2 ^ 63 := by", chain);
        Assert.Contains("have v1 : ((p0 + p1) - (1 : BitVec 64)).toInt = (p0 + p1).toInt - (1 : BitVec 64).toInt := by\n", chain);
        Assert.Contains("rw [BitVec.toInt_sub]; simp only [Int.bmod_def, v0];", chain);
        Assert.Contains("case run => cil_checked_steps [k0, k1]; try rfl\n", chain);
        CollectionAssert.AreEqual(new[] { ".int64 ((p0 + p1) - (1 : BitVec 64))" }, Witnesses(chain));

        var times = Proof("public static int M(int a) => checked(3 * a);");
        Assert.Contains("have k0 := CIL.checkedValues_mul_signed_i32 f0\n", times);
        Assert.Contains("rw [BitVec.toInt_mul];", times);
        CollectionAssert.AreEqual(new[] { ".int32 ((3 : BitVec 32) * p0)" }, Witnesses(times));

        var negative = Proof("public static long M(long a) => checked(a + -5L);");
        Assert.Contains("  have l0 : ((-5) : BitVec 64).toInt = (-5) := by decide\n", negative);
        CollectionAssert.AreEqual(new[] { ".int64 (p0 + ((-5) : BitVec 64))" }, Witnesses(negative));

        var plain = Proof("public static long M(long a, long b) => checked(a - b);");
        Assert.Contains("have f0 : -2 ^ 63 ≤ p0.toInt - p1.toInt ∧ p0.toInt - p1.toInt < 2 ^ 63 := by omega\n", plain);
        Assert.DoesNotContain("try simp only", plain, "Without literals there is nothing to rewrite.");
    }

    [TestMethod]
    public void WhatTheGeneratorDoesNotCoverIsRefusedWithTheExpression()
    {
        StringAssert.Contains(Refused("public static long M(long a) => a + 1L;"), "'a + 1L'");
        StringAssert.Contains(Refused("public static long M(long a) => a + 1L;"), "checked");
        StringAssert.Contains(Refused("public static long M(long a, long b) => checked(a * b);"), "'a * b'");
        StringAssert.Contains(Refused("public static long M(long a) => System.Math.Abs(a);"), "'System.Math.Abs(a)'");
        StringAssert.Contains(Refused("public static long M(int a) => a;"), "'a'");
        StringAssert.Contains(Refused("public static long M(bool a) => a ? 1L : System.Math.Abs(2L);"), "'System.Math.Abs(2L)'");
        StringAssert.Contains(Refused("public static long M(long a) { var copy = a; return copy; }"), "'var copy = a;'");
        StringAssert.Contains(Refused("public static bool M(long a) => long.IsNegative(a);"), "'long.IsNegative(a)'");
        StringAssert.Contains(Refused("public static long M(long a) { if (checked(a + 1L) > 0L) { return a; } return 0L; }"), "'a + 1L' computes inside a comparison");
        StringAssert.Contains(Refused("public static bool M(long a, bool b) => (a > 0L) & b;"), "'a > 0L'");

        const string longCall = "System.Math.Max(System.Math.Abs(a), System.Math.Abs(checked(a + 1000000000L)))";
        StringAssert.Contains(Refused("public static long M(long a) => " + longCall + ";"), "'" + longCall.Substring(0, 60) + "...'");

        Assert.AreNotEqual(
            Refused("public static long M(long a) => a + 1L;"),
            Refused("public static long M(long a, long b) => checked(a * b);"), "Each refusal names its own reason.");
    }

    [TestMethod]
    public void PathWithoutReturnIsRefusedWhileTheMethodIsBeingTyped()
    {
        // The compiler rejects this method itself (CS0161); the generator must not produce a proof for it.
        var reason = Refused("public static long M(long a) { if (a > 0L) { return a; } }", valid: false);
        StringAssert.Contains(reason, "return");
    }

    [TestMethod]
    public void MoreThanTwoHundredFiftySixPathsAreRefused()
    {
        static string Parity(int comparisons)
        {
            var condition = new StringBuilder("(a > 0L)");
            for (var i = 1; i < comparisons; i++)
            {
                condition.Insert(0, '(').Append(" == (a > ").Append(i).Append("L))");
            }

            return "public static bool M(long a) => " + condition + ";";
        }

        var atTheLimit = Proof(Parity(8));
        Assert.HasCount(256, Witnesses(atTheLimit));
        StringAssert.Contains(Refused(Parity(9)), "256");
    }
}
