// The Spec calls and attributes are conditional: only with this symbol are they present in the compiled file.
// It applies to this test file only; other projects compile unchanged without the symbol.
#define SELVAGE_SPEC_CALLS


namespace Selvage.Frontend.Tests;

/// <summary>The runtime objects of the contract surface (LS-11): rule ID, target and clauses.</summary>
[TestClass]
public sealed class VerifyBuilderTests
{
    private static long One(long a) => a;
    private static long Two(long a, long b) => a - b;
    private static long Three(long a, long b, long c) => a;
    private static long Four(long a, long b, long c, long d) => a;
    private static long Five(long a, long b, long c, long d, long e) => a;

    private static void Complete(IRule rule, string id, Delegate target, LambdaExpression pre, LambdaExpression post)
    {
        Assert.AreEqual(id, rule.Id);
        Assert.AreEqual(target.Method, rule.Target.Method, "The rule carries the bound method.");
        Assert.AreSame(pre, rule.Precondition);
        Assert.AreSame(post, rule.Postcondition);
    }

    private static void StartsEmpty(IRule rule, string id, Delegate target)
    {
        Assert.AreEqual(id, rule.Id);
        Assert.AreSame(target, rule.Target);
        Assert.IsNull(rule.Precondition, "Without Requires, true applies.");
        Assert.IsNull(rule.Postcondition, "The postcondition is missing as long as Ensures has not been called.");
    }

    [TestMethod]
    public void OneParameterRuleCarriesIdTargetAndClauses()
    {
        Func<long, long> target = One;
        Expression<Func<long, bool>> pre = a => a >= 0L;
        Expression<Func<long, long, bool>> post = (a, r) => r == a;
        StartsEmpty(Contracts.Verify.For(target).Rule("A1"), "A1", target);
        Complete(Contracts.Verify.For(target).Rule("A1").Requires(pre).Ensures(post), "A1", target, pre, post);
        Complete(Contracts.Verify.For(target).Rule("A1").Ensures(post).Requires(pre), "A1", target, pre, post);
    }

    [TestMethod]
    public void TwoParameterRuleCarriesIdTargetAndClauses()
    {
        Func<long, long, long> target = Two;
        Expression<Func<long, long, bool>> pre = (a, b) => a >= b;
        Expression<Func<long, long, long, bool>> post = (a, b, r) => r == a - b;
        StartsEmpty(Contracts.Verify.For(target).Rule("A2"), "A2", target);
        Complete(Contracts.Verify.For(target).Rule("A2").Requires(pre).Ensures(post), "A2", target, pre, post);
        Complete(Contracts.Verify.For(target).Rule("A2").Ensures(post).Requires(pre), "A2", target, pre, post);
    }

    [TestMethod]
    public void ThreeParameterRuleCarriesIdTargetAndClauses()
    {
        Func<long, long, long, long> target = Three;
        Expression<Func<long, long, long, bool>> pre = (a, b, c) => a >= b;
        Expression<Func<long, long, long, long, bool>> post = (a, b, c, r) => r == a;
        StartsEmpty(Contracts.Verify.For(target).Rule("A3"), "A3", target);
        Complete(Contracts.Verify.For(target).Rule("A3").Requires(pre).Ensures(post), "A3", target, pre, post);
        Complete(Contracts.Verify.For(target).Rule("A3").Ensures(post).Requires(pre), "A3", target, pre, post);
    }

    [TestMethod]
    public void FourParameterRuleCarriesIdTargetAndClauses()
    {
        Func<long, long, long, long, long> target = Four;
        Expression<Func<long, long, long, long, bool>> pre = (a, b, c, d) => a >= b;
        Expression<Func<long, long, long, long, long, bool>> post = (a, b, c, d, r) => r == a;
        StartsEmpty(Contracts.Verify.For(target).Rule("A4"), "A4", target);
        Complete(Contracts.Verify.For(target).Rule("A4").Requires(pre).Ensures(post), "A4", target, pre, post);
        Complete(Contracts.Verify.For(target).Rule("A4").Ensures(post).Requires(pre), "A4", target, pre, post);
    }

    [TestMethod]
    public void FiveParameterRuleCarriesIdTargetAndClauses()
    {
        Func<long, long, long, long, long, long> target = Five;
        Expression<Func<long, long, long, long, long, bool>> pre = (a, b, c, d, e) => a >= b;
        Expression<Func<long, long, long, long, long, long, bool>> post = (a, b, c, d, e, r) => r == a;
        StartsEmpty(Contracts.Verify.For(target).Rule("A5"), "A5", target);
        Complete(Contracts.Verify.For(target).Rule("A5").Requires(pre).Ensures(post), "A5", target, pre, post);
        Complete(Contracts.Verify.For(target).Rule("A5").Ensures(post).Requires(pre), "A5", target, pre, post);
    }

    [TestMethod]
    public void MissingTargetIsRejectedForEveryArity()
    {
        Assert.AreEqual("method", Assert.ThrowsExactly<ArgumentNullException>(() => Contracts.Verify.For<long, long>(null!)).ParamName);
        Assert.AreEqual("method", Assert.ThrowsExactly<ArgumentNullException>(() => Contracts.Verify.For<long, long, long>(null!)).ParamName);
        Assert.AreEqual("method", Assert.ThrowsExactly<ArgumentNullException>(() => Contracts.Verify.For<long, long, long, long>(null!)).ParamName);
        Assert.AreEqual("method", Assert.ThrowsExactly<ArgumentNullException>(() => Contracts.Verify.For<long, long, long, long, long>(null!)).ParamName);
        Assert.AreEqual("method", Assert.ThrowsExactly<ArgumentNullException>(() => Contracts.Verify.For<long, long, long, long, long, long>(null!)).ParamName);
    }

    [TestMethod]
    public void MalformedRuleIdIsRejectedForEveryArity()
    {
        Assert.AreEqual("id", Assert.ThrowsExactly<ArgumentException>(() => Contracts.Verify.For<long, long>(One).Rule("a1")).ParamName);
        Assert.AreEqual("id", Assert.ThrowsExactly<ArgumentException>(() => Contracts.Verify.For<long, long, long>(Two).Rule("")).ParamName);
        Assert.AreEqual("id", Assert.ThrowsExactly<ArgumentException>(() => Contracts.Verify.For<long, long, long, long>(Three).Rule("A-1")).ParamName);
        Assert.AreEqual("id", Assert.ThrowsExactly<ArgumentException>(() => Contracts.Verify.For<long, long, long, long, long>(Four).Rule("1A")).ParamName);
        Assert.AreEqual("id", Assert.ThrowsExactly<ArgumentException>(() => Contracts.Verify.For<long, long, long, long, long, long>(Five).Rule(null!)).ParamName);
    }

    [TestMethod]
    public void EachClauseIsAllowedOnlyOncePerRule()
    {
        var rule = Contracts.Verify.For<long, long, long>(Two).Rule("B1").Requires((a, b) => a >= b).Ensures((a, b, r) => r >= 0L);
        var requires = Assert.ThrowsExactly<InvalidOperationException>(() => rule.Requires((a, b) => true));
        StringAssert.StartsWith(requires.Message, "Requires ");
        var ensures = Assert.ThrowsExactly<InvalidOperationException>(() => rule.Ensures((a, b, r) => true));
        StringAssert.StartsWith(ensures.Message, "Ensures ");
    }

    [TestMethod]
    public void MissingClauseIsRejected()
    {
        var rule = Contracts.Verify.For<long, long>(One).Rule("B2");
        Assert.AreEqual("Requires", Assert.ThrowsExactly<ArgumentNullException>(() => rule.Requires(null!)).ParamName);
        Assert.AreEqual("Ensures", Assert.ThrowsExactly<ArgumentNullException>(() => rule.Ensures(null!)).ParamName);
    }

    [TestMethod]
    public void BuildersAreImmutableSoARuleCanBeExtendedTwice()
    {
        var start = Contracts.Verify.For<long, long>(One).Rule("B3");
        var first = start.Ensures((a, r) => r == a);
        var second = start.Ensures((a, r) => r >= a);
        Assert.IsNull(start.Postcondition);
        Assert.AreNotSame(first.Postcondition, second.Postcondition);
    }

    [TestMethod]
    public void RuleIdsAreOneUppercaseLetterThenUppercaseLettersOrDigitsUpToSixteen()
    {
        Assert.IsTrue(RuleId.IsValid("A"));
        Assert.IsTrue(RuleId.IsValid("Z9"));
        Assert.IsTrue(RuleId.IsValid("ABCDEFGH01234567"), "16 characters are allowed.");
        Assert.IsFalse(RuleId.IsValid("ABCDEFGH012345678"), "17 characters are not.");
        Assert.IsFalse(RuleId.IsValid(null));
        Assert.IsFalse(RuleId.IsValid(""));
        Assert.IsFalse(RuleId.IsValid("1A"), "digit at the start");
        Assert.IsFalse(RuleId.IsValid("a1"), "lowercase letter at the start");
        Assert.IsFalse(RuleId.IsValid("Ab"), "lowercase letter");
        Assert.IsFalse(RuleId.IsValid("A-1"), "character below the digits");
        Assert.IsFalse(RuleId.IsValid("A:1"), "character between digits and letters");
    }

    [TestMethod]
    public void FrontendCopyOfTheIdRuleAgreesWithTheContractsRule()
    {
        foreach (var id in new string?[] { null, "", "A", "Z9", "a", "1A", "A-1", "A:1", "Ab", "ABCDEFGH01234567", "ABCDEFGH012345678" })
        {
            Assert.AreEqual(RuleId.IsValid(id), Selvage.Frontend.Ir.SelvageRuleId.IsValid(id), id);
        }
    }
}

/// <summary>The rule on the method: with the symbol, attributes and calls are real calls without effect.</summary>
[TestClass]
public sealed class SpecSurfaceTests
{
    private static int evaluated;

    private static bool Observed(bool value)
    {
        evaluated++;
        return value;
    }

    [Verify]
    [Transition(InitialState = 1, StateCount = 4, ActionCount = 3)]
    private static int Marked(int state, int action)
    {
        Spec.Requires(Observed(false));
        Spec.State((int s) => s != 3);
        Spec.Step(state);
        Spec.Ensures((int r) => r < action);
        return state;
    }

    [TestMethod]
    public void SpecCallsNeverChangeTheResultOrFailAtRuntime()
    {
        evaluated = 0;

        // Precondition and postcondition are false here: a Spec call is not a runtime check.
        Assert.AreEqual(2, Marked(2, 0));
        Assert.AreEqual(1, evaluated, "With the symbol the call is compiled and its argument is evaluated.");
    }

    [TestMethod]
    public void AttributesCarryTheDeclaredBoundsWhenTheSymbolIsDefined()
    {
        var method = typeof(SpecSurfaceTests).GetMethod(nameof(Marked), BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.IsNotNull(method.GetCustomAttribute<VerifyAttribute>());
        var transition = method.GetCustomAttribute<TransitionAttribute>();
        Assert.IsNotNull(transition);
        Assert.AreEqual(1, transition.InitialState);
        Assert.AreEqual(4, transition.StateCount);
        Assert.AreEqual(3, transition.ActionCount);
    }

    [TestMethod]
    public void AttributesApplyOncePerMethodAndAreNotInherited()
    {
        foreach (var type in new[] { typeof(VerifyAttribute), typeof(TransitionAttribute) })
        {
            var usage = type.GetCustomAttribute<AttributeUsageAttribute>()!;
            // A constructor keeps the rule of its class and can have one of its own (issue 354).
            Assert.AreEqual(type == typeof(VerifyAttribute) ? AttributeTargets.Method | AttributeTargets.Constructor : AttributeTargets.Method, usage.ValidOn);
            Assert.IsFalse(usage.AllowMultiple);
            Assert.IsFalse(usage.Inherited);
        }
    }

    [TestMethod]
    public void WithoutTheSymbolTheAttributeIsNotEmitted()
    {
        var method = typeof(VerifySpecTests).Assembly.GetType("Selvage.Frontend.Tests.Unmarked")!.GetMethod("Plain")!;
        Assert.IsEmpty(method.GetCustomAttributes(false).OfType<VerifyAttribute>().ToList(), "Unmarked.cs does not define the symbol.");
    }
}
