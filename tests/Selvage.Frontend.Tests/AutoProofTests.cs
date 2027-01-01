namespace Selvage.Frontend.Tests;

/// <summary>The proofs by cases: which signatures have few enough inputs, and what the proof says. Every other method is proven as a program.</summary>
[TestClass]
public sealed class AutoProofTests
{
    private static AutoProof.Result? Try(string members, string type = "public static class Sample")
        => AutoProof.For(TestSources.Method(TestSources.Compile("using Selvage;\n" + type + "\n{\n" + members + "\n}\n"), "Sample", "M"));

    private static AutoProof.Result For(string members)
    {
        var result = Try(members);
        Assert.IsNotNull(result);
        Assert.DoesNotContain("sorry", result.Preamble + result.Proof);
        return result;
    }

    [TestMethod]
    [DataRow("public static long M(long a) => a;", DisplayName = "an integer")]
    [DataRow("public static bool M(long a) => a > 0L;", DisplayName = "only the result is a truth value")]
    [DataRow("public static long M(bool a) => a ? 1L : 0L;", DisplayName = "only the parameter is a truth value")]
    [DataRow("public static bool M() => true;", DisplayName = "no parameter")]
    [DataRow("public static bool M(bool a, bool b, bool c, bool d, bool e, bool f, bool g) => a;", DisplayName = "seven truth values")]
    [DataRow("public static bool M(ref bool a) => a;", DisplayName = "by reference")]
    public void MethodsWithManyInputsHaveNoProofByCases(string member) => Assert.IsNull(Try(member));

    [TestMethod]
    public void InstanceMethodsHaveNoProofByCases()
    {
        Assert.IsNull(Try("public bool M(bool a) => a;", "public class Sample"));
        Assert.IsNull(Try("[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public int M(int s, int a) => s;", "public class Sample"));
    }

    [TestMethod]
    public void BooleanSignaturesAreEnumeratedUpToFiveParameters()
    {
        var one = For("public static bool M(bool a) => !a;");
        Assert.AreEqual("bool-cases", one.Strategy);
        Assert.AreEqual("", one.Preamble);
        Assert.Contains("have typed' : args.map Val.ty = [.bool] := typed\n", one.Proof);
        Assert.Contains("obtain ⟨p0, rfl⟩ : ∃ p0 : Bool, args = [.bool p0] := by\n", one.Proof);
        Assert.Contains("  cases p0 <;>\n    first\n    | (exfalso; revert pre; decide +kernel)\n", one.Proof);
        Assert.Contains("    | exact Cil.checkAt_sound (fuel := Extracted.bound) (by decide +kernel) pre\n", one.Proof);

        var five = For("public static bool M(bool a, bool b, bool c, bool d, bool e) => a;");
        Assert.AreEqual("bool-cases", five.Strategy);
        Assert.Contains("cases p0 <;> cases p1 <;> cases p2 <;> cases p3 <;> cases p4 <;>\n", five.Proof);
        Assert.Contains("[.bool, .bool, .bool, .bool, .bool]", five.Proof);
        // issue 548: a rule can have more parameters, and trying every assignment would take twice as long with each. Such a method is proven as a program.
        Assert.IsNull(Try("public static bool M(bool a, bool b, bool c, bool d, bool e, bool f) => a;"));
    }

    [TestMethod]
    public void TransitionGetsOneLemmaPerPairAtTheSmallestAndLargestBounds()
    {
        var smallest = For("[Transition(InitialState = 0, StateCount = 1, ActionCount = 1)] public static int M(int s, int a) => s;");
        Assert.AreEqual("transition-cases", smallest.Strategy);
        Assert.AreEqual(1, Regex.Matches(smallest.Preamble, "private theorem c_").Count);
        Assert.Contains("private theorem c_0_0 : Case (BitVec.ofInt 32 0) (BitVec.ofInt 32 0) := by\n", smallest.Preamble);
        Assert.Contains("  have hs : p0.toInt = 0 := by omega\n  have ha : p1.toInt = 0 := by omega\n  rcases hs with hs\n", smallest.Proof);
        Assert.Contains("    · obtain rfl := eq_ofInt_32 ha; exact c_0_0 pre\n", smallest.Proof);

        var largest = For("[Transition(InitialState = 0, StateCount = 64, ActionCount = 64)] public static int M(int s, int a) => s;");
        Assert.AreEqual(64 * 64, Regex.Matches(largest.Preamble, "private theorem c_").Count);
        Assert.Contains("exact c_63_63 pre", largest.Proof);
        Assert.DoesNotContain("c_64_", largest.Preamble);

        var uneven = For("[Transition(InitialState = 0, StateCount = 2, ActionCount = 3)] public static int M(int s, int a) => s;");
        Assert.Contains("have hs : p0.toInt = 0 ∨ p0.toInt = 1 := by omega", uneven.Proof);
        Assert.Contains("have ha : p1.toInt = 0 ∨ p1.toInt = 1 ∨ p1.toInt = 2 := by omega", uneven.Proof);
        Assert.Contains("rcases ha with ha|ha|ha", uneven.Proof);
        Assert.Contains("c_1_2", uneven.Preamble);
        Assert.DoesNotContain("c_2_", uneven.Preamble);
    }

    [TestMethod]
    [DataRow("StateCount = 0, ActionCount = 2")]
    [DataRow("StateCount = 65, ActionCount = 2")]
    [DataRow("StateCount = 2, ActionCount = 0")]
    [DataRow("StateCount = 2, ActionCount = 65")]
    [DataRow("StateCount = 2")]
    public void TransitionOutsideOneToSixtyFourHasNoProofByCases(string bounds)
        => Assert.IsNull(Try("[Transition(InitialState = 0, " + bounds + ")] public static int M(int s, int a) => s;"));

    [TestMethod]
    public void TransitionAttributeOnAnotherSignatureLeavesTheChoiceToTheSignature()
    {
        const string transition = "[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] ";
        Assert.IsNull(Try(transition + "public static long M(long s, long a) => s;"));
        Assert.IsNull(Try(transition + "public static int M(int s) => s;"));
        Assert.IsNull(Try(transition + "public static long M(int s, int a) => 0L;"));
        Assert.AreEqual("bool-cases", For(transition + "public static bool M(bool s, bool a) => s;").Strategy);
    }
}
