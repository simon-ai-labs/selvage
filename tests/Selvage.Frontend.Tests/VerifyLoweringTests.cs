extern alias analyzers;

namespace Selvage.Frontend.Tests;

/// <summary>[Verify] with Spec calls: what is bound, what is rejected and where the diagnostics appear.</summary>
[TestClass]
public sealed class VerifyLoweringTests
{
    private static BindingResult Bind(string source, bool valid = true) => ContractBinder.Bind(TestSources.Compile(source, valid: valid));

    /// <summary>A class with one method; the body and the attributes vary.</summary>
    private static string Method(string declaration, string attributes = "[Verify]", string members = "") => $$"""
        using Selvage;
        public static class Sample
        {
            {{members}}
            {{attributes}}
            {{declaration}}
        }
        """;

    /// <summary>The method is rejected with exactly one diagnostic and neither declared nor bound.</summary>
    private static Diagnostic Rejected(string source, string id)
    {
        var result = Bind(source);
        Assert.IsEmpty(result.Rules, "A rejected method must not be bound.");
        Assert.IsEmpty(result.Declared, "A rejected method is not declared as a rule.");
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id, diagnostic.ToString());
        return diagnostic;
    }

    private static IrValue Eval(IrExpr e, int state, int action, int? result = null)
        => IrEvaluator.Evaluate(e, [IrValue.Of(state), IrValue.Of(action)], result is null ? null : IrValue.Of(result.Value));

    [TestMethod]
    public void VerifyMethodIsDeclaredAndBoundAtItsName()
    {
        var compilation = TestSources.Compile(Method("public static long Half(long a) { Spec.Requires(a >= 0L); Spec.Ensures((long r) => r <= a); return a; }"));
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));

        var declared = result.Declared.Single();
        var method = TestSources.Method(compilation, "Sample", "Half");
        Assert.AreEqual(AttributeContracts.VerifyId(method), declared.Id);
        Assert.IsTrue(SymbolEqualityComparer.Default.Equals(method, declared.Method));
        TestSources.AssertAt(declared.Location, "Half");
        Assert.AreEqual("Half", declared.Title);
        Assert.IsNull(declared.Owner);
        Assert.IsNull(declared.Proof);
        Assert.IsNull(declared.Statement);
        Assert.IsNull(declared.Level);
        Assert.AreEqual(1, declared.Version);
        Assert.IsEmpty(declared.Examples);
        Assert.IsTrue(declared.IsContract);

        var bound = result.Rules.Single();
        Assert.AreEqual(declared.Id, bound.Rule.Id);
        TestSources.AssertAt(bound.Location, "Half");
        Assert.AreEqual("System.Int64 Sample::Half(System.Int64)", bound.Rule.Target.Signature);
        Assert.AreEqual(IrJsonWriter.WriteRule(new IrRule(declared.Id, bound.Rule.Target,
                Ir.Bin(IrOp.Ge, Ir.A, IrExpr.Int64(0)),
                Ir.Bin(IrOp.Le, Ir.R, Ir.A))),
            IrJsonWriter.WriteRule(bound.Rule));
    }

    [TestMethod]
    public void DeclaredRuleWithANamedStatementIsNotAContract()
    {
        var compilation = TestSources.Compile(Method("public static long Half(long a) => a;"));
        var method = TestSources.Method(compilation, "Sample", "Half");
        var example = new DeclaredExample(["4", "2"], "2", "half of four");
        var rule = new DeclaredRule("F01", method, Location.None, "Title", "Owner", "Proofs.F01", "Spec.Safe", "required", 3, [example]);
        Assert.IsFalse(rule.IsContract);
        Assert.AreEqual("F01", rule.Id);
        Assert.AreEqual("Title", rule.Title);
        Assert.AreEqual("Owner", rule.Owner);
        Assert.AreEqual("Proofs.F01", rule.Proof);
        Assert.AreEqual("Spec.Safe", rule.Statement);
        Assert.AreEqual("required", rule.Level);
        Assert.AreEqual(3, rule.Version);
        Assert.AreSame(example, rule.Examples.Single());
        CollectionAssert.AreEqual(new[] { "4", "2" }, example.Arguments.ToArray());
        Assert.AreEqual("2", example.Returns);
        Assert.AreEqual("half of four", example.Note);
    }

    [TestMethod]
    public void VerifyIdIsDerivedFromTheNameAndIsAValidRuleId()
    {
        var compilation = TestSources.Compile("""
            public static class Names
            {
                public static long Outstanding(long a) => a;
                public static long OutstandingAmountOfTheInvoice(long a) => a;
                public static long _1Up(long a) => a;
                public static long _12345678(long a) => a;
                public static long Ärger(long a) => a;
                public static long Ä(long a) => a;
                public static long x(long a) => a;
            }
            """);
        string Id(string name) => AttributeContracts.VerifyId(TestSources.Method(compilation, "Names", name));

        Assert.IsTrue(Regex.IsMatch(Id("Outstanding"), "^OUTSTAND[0-9A-F]{8}$"), Id("Outstanding"));
        Assert.IsTrue(Regex.IsMatch(Id("OutstandingAmountOfTheInvoice"), "^OUTSTAND[0-9A-F]{8}$"), "At most eight characters of the name are kept.");
        Assert.AreNotEqual(Id("Outstanding"), Id("OutstandingAmountOfTheInvoice"), "The suffix separates names with the same beginning.");
        Assert.IsTrue(Regex.IsMatch(Id("_1Up"), "^V1UP[0-9A-F]{8}$"), "An ID starts with a letter: " + Id("_1Up"));
        Assert.IsTrue(Regex.IsMatch(Id("_12345678"), "^V1234567[0-9A-F]{8}$"), "The added letter counts: " + Id("_12345678"));
        Assert.IsTrue(Regex.IsMatch(Id("Ärger"), "^RGER[0-9A-F]{8}$"), "Only A-Z and digits are kept: " + Id("Ärger"));
        Assert.IsTrue(Regex.IsMatch(Id("Ä"), "^V[0-9A-F]{8}$"), Id("Ä"));
        Assert.IsTrue(Regex.IsMatch(Id("x"), "^X[0-9A-F]{8}$"), Id("x"));
        foreach (var name in new[] { "Outstanding", "OutstandingAmountOfTheInvoice", "_1Up", "_12345678", "Ärger", "Ä", "x" })
        {
            Assert.IsTrue(SelvageRuleId.IsValid(Id(name)), Id(name));
        }

        var again = TestSources.Compile("public static class Names { public static long Outstanding(long a) => a; }", path: "Elsewhere.cs");
        Assert.AreEqual(Id("Outstanding"), AttributeContracts.VerifyId(TestSources.Method(again, "Names", "Outstanding")), "The ID is stable across compilations.");
    }

    [TestMethod]
    public void MethodsOfTheSameNameInOtherTypesAndOverloadsAreSeparateRules()
    {
        const string body = "{ Spec.Ensures((int r) => r == a); return a; }";
        var compilation = TestSources.Compile($$"""
            using Selvage;
            namespace One { public static class T { [Verify] public static int Next(int a) {{body}} [Verify] public static int Next(int a, int b) {{body}} } }
            namespace Two { public static class T { [Verify] public static int Next(int a) {{body}} public static class Inner { [Verify] public static int Next(int a) {{body}} } } }
            """);

        var result = ContractBinder.Bind(compilation);

        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
        Assert.HasCount(4, result.Rules);
        Assert.AreEqual(4, result.Rules.Select(r => r.Rule.Id).Distinct().Count());
    }

    [TestMethod]
    public void MethodsOutsideTheProfileAreReportedAtTheirName()
    {
        var cases = new (string Source, string Name, string Token)[]
        {
            (Method("public static long None() { Spec.Ensures((long r) => r == 0L); return 0L; }"), "None", "no parameters"),
            (Method("public static long Seventeen(long a1, long a2, long a3, long a4, long a5, long a6, long a7, long a8, long a9, long a10, long a11, long a12, long a13, long a14, long a15, long a16, long a17) { Spec.Ensures((long r) => r == a1); return a1; }"), "Seventeen", "at most 16"),
            (Method("public static long Generic<T>(long a) { Spec.Ensures((long r) => r == a); return a; }"), "Generic", "generic"),
            (Method("public long Sum(long a1, long a2, long a3, long a4, long a5, long a6, long a7, long a8, long a9, long a10, long a11, long a12, long a13, long a14, long a15, long a16, long a17) { Spec.Ensures((long r) => r == a1); return a1; }").Replace("static class", "struct"), "Sum", "is not a class"),
            ("""
             using Selvage;
             public struct Service
             {
                 [Verify]
                 public long Instance(long a) { Spec.Ensures((long r) => r == a); return a; }
             }
             """, "Instance", "'Service' is not a class"),
            ("""
             using Selvage;
             public static class Box<T>
             {
                 [Verify]
                 public static long Inside(long a) { Spec.Ensures((long r) => r == a); return a; }
             }
             """, "Inside", "generic"),
        };
        foreach (var (source, name, token) in cases)
        {
            var diagnostic = Rejected(source, "SEL1009");
            TestSources.AssertAt(diagnostic, name);
            StringAssert.Contains(diagnostic.GetMessage(), token);
            StringAssert.Contains(diagnostic.GetMessage(), "Rule " + name + ":", "The method is named because it has no rule ID yet.");
        }
    }

    [TestMethod]
    public void MethodWithoutResultNeedsAPostconditionWithoutParameter()
    {
        var missing = Rejected(Method("public static void Nothing(long a) { }"), "SEL1005");
        TestSources.AssertAt(missing, "Nothing");
        StringAssert.Contains(missing.GetMessage(), "Spec.Ensures) is missing");

        var parameter = Rejected(Method("public static void Nothing(long a) { Spec.Ensures((long r) => r == a); }"), "SEL1005");
        TestSources.AssertAt(parameter, "Spec.Ensures((long r) => r == a)");
        StringAssert.Contains(parameter.GetMessage(), "() => condition");
    }

    [TestMethod]
    public void OneAndFiveParametersAndInternalMethodsAreInsideTheProfile()
    {
        var result = Bind("""
            using Selvage;
            internal static class Sample
            {
                [Verify]
                internal static bool One(bool a) { Spec.Ensures((bool r) => r == a); return a; }
                [Verify]
                internal static long Five(long a, int b, bool c, long d, long e) { Spec.Ensures((long r) => r == a); return a; }
            }
            """);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        CollectionAssert.AreEquivalent(
            new[] { "System.Boolean Sample::One(System.Boolean)", "System.Int64 Sample::Five(System.Int64,System.Int32,System.Boolean,System.Int64,System.Int64)" },
            result.Rules.Select(r => r.Rule.Target.Signature).ToArray());
    }

    [TestMethod]
    public void TypesOutsideTheProfileAreReportedAtTheMethodName()
    {
        var result = Bind(Method("public static System.Half Money(System.Half a) { Spec.Ensures((System.Half r) => r == a); return a; }"));
        Assert.IsEmpty(result.Rules);
        Assert.IsTrue(result.Diagnostics.All(d => d.Location.IsInSource && d.Location.SourceTree!.FilePath == "Code.cs"), "Nothing points into generated text.");
        var target = TestSources.Single(result.Diagnostics, "SEL1009");
        TestSources.AssertAt(target, "Money");
        StringAssert.Contains(target.GetMessage(), "System.Half");
    }

    [TestMethod]
    public void TransitionOutsideItsBoundsIsReportedAtTheMethodName()
    {
        const string body = "{ Spec.Step(state); return state; }";
        var cases = new[]
        {
            Method("public static int Decide(int state, int action, int extra) " + body, "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]"),
            Method("public static int Decide(int state, long action) " + body, "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]"),
            Method("public static long Decide(int state, int action) " + body, "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(InitialState = 0, StateCount = 0, ActionCount = 2)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(InitialState = 0, StateCount = 65, ActionCount = 2)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 0)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 65)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(InitialState = -1, StateCount = 4, ActionCount = 2)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(InitialState = 4, StateCount = 4, ActionCount = 2)]"),
            Method("public static int Decide(int state, int action) " + body, "[Verify, Transition(ActionCount = 2)]"),
        };
        foreach (var source in cases)
        {
            var diagnostic = Rejected(source, "SEL1009");
            TestSources.AssertAt(diagnostic, "Decide");
            StringAssert.Contains(diagnostic.GetMessage(), "[Transition]");
        }
    }

    [TestMethod]
    public void TransitionAtItsLargestBoundsIsLoweredWithTheBoundsAsPrecondition()
    {
        var result = Bind(Method("public static int Decide(int state, int action) { Spec.Step(state); return state; }",
            "[Verify, Transition(InitialState = 63, StateCount = 64, ActionCount = 64)]"));
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.IsNotNull(rule.Requires);
        Assert.IsTrue(Eval(rule.Requires, 63, 63).IsTrue);
        Assert.IsTrue(Eval(rule.Requires, 0, 0).IsTrue);
        Assert.IsFalse(Eval(rule.Requires, 64, 0).IsTrue, "State outside the bounds.");
        Assert.IsFalse(Eval(rule.Requires, 0, 64).IsTrue, "Action outside the bounds.");
        Assert.IsFalse(Eval(rule.Requires, -1, 0).IsTrue);
        Assert.IsFalse(Eval(rule.Requires, 0, -1).IsTrue);
        Assert.IsTrue(Eval(rule.Ensures, 5, 1, result: 5).IsTrue, "Without Spec.Ensures the step alone is the postcondition.");
        Assert.IsFalse(Eval(rule.Ensures, 5, 1, result: 6).IsTrue);
    }

    private const string Workflow = """
        using Selvage;
        public static class Workflow
        {
            private const int Send = 4, Emit = 22;

            [Verify]
            [Transition(InitialState = 0, StateCount = 12, ActionCount = 6)]
            public static int Decide(int state, int action)
            {
                Spec.Requires(action != 5);
                Spec.Requires(action != 3);
                Spec.State(s => s != 4 && s != 5);
                Spec.Step(action == Send && state == 2 ? Emit : state);
                Spec.Ensures<int>(r => r >= 0);
                Spec.Ensures((int r) => state < 4 || r == state);
                if (action == Send && state == 2) { return Emit; }
                return state;
            }
        }
        """;

    [TestMethod]
    public void TransitionIsBoundsStateStepAndClausesInSourceOrder()
    {
        var rule = Bind(Workflow).Rules.Single();
        // The contract as before issue 145, so that no approval changes.
        Assert.AreEqual("And(And(And(And(And(And(Le(0, p0), Lt(p0, 12)), Le(0, p1)), Lt(p1, 6)), And(Ne(p0, 4), Ne(p0, 5))), Ne(p1, 5)), Ne(p1, 3))", Text(rule.Rule.Requires!));
        Assert.AreEqual("And(And(Eq(r, Cond(And(Eq(p1, 4), Eq(p0, 2)), 22, p0)), Ge(r, 0)), Or(Lt(p0, 4), Eq(r, p0)))", Text(rule.Rule.Ensures));
        CollectionAssert.AreEqual(new[] { "action == Send && state == 2 ? Emit : state", "r => r >= 0", "(int r) => state < 4 || r == state" },
            rule.Postconditions.Select(p => p.Location.SourceTree!.GetText().ToString(p.Location.SourceSpan)).ToArray());
    }

    private static string Text(IrExpr e) => e.Kind switch
    {
        IrKind.Const => e.Value!,
        IrKind.Param => "p" + e.Index,
        IrKind.Result => "r",
        _ => (e.Kind == IrKind.Cond ? "Cond" : e.Op.ToString()) + "(" + string.Join(", ", e.Children.Select(Text)) + ")",
    };

    // issue 145
    [TestMethod]
    [DataRow("public static class T { [Verify] private static int M(int x) { Spec.Ensures((int r) => r == x); return x; } }", DisplayName = "private method")]
    [DataRow("public static class T { private static class Inner { [Verify] public static int M(int x) { Spec.Ensures((int r) => r == x); return x; } } }", DisplayName = "private class")]
    [DataRow("public static class T { private enum E { A, B } [Verify] public static int M(int x) { Spec.Ensures((int r) => r == x && x != (int)E.B); return x; } }", DisplayName = "private enum")]
    [DataRow("public static class T { private enum E { A, B } [Verify] public static int M(int x) { Spec.Ensures((int r) => r == x && (E)x != E.B); return x; } }", DisplayName = "cast to a private enum")]
    [DataRow("file static class T { [Verify] public static int M(int x) { Spec.Ensures((int r) => r == x); return x; } }", DisplayName = "file class")]
    public void ClauseIsBoundWhereNoOtherFileCouldNameItsTypes(string source)
    {
        var result = Bind("using Selvage; " + source);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.IsTrue(IrEvaluator.Evaluate(rule.Ensures, [IrValue.Of(7)], IrValue.Of(7)).IsTrue);
        Assert.IsFalse(IrEvaluator.Evaluate(rule.Ensures, [IrValue.Of(7)], IrValue.Of(8)).IsTrue);
    }

    // issue 145
    [TestMethod]
    public void UnknownNameIsReportedByTheCompilerAlone()
    {
        var error = Bind(Method("public static int M(int x) { Spec.Ensures((int r) => r == missing); return x; }"), valid: false).Diagnostics.Single();
        Assert.AreEqual("CS0103", error.Id);
        TestSources.AssertAt(error, "missing");
    }

    [TestMethod]
    public void LoweredTransitionMeansWhatTheSpecCallsSay()
    {
        var result = Bind(Workflow);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.IsTrue(Eval(rule.Requires!, 2, 4).IsTrue);
        Assert.IsFalse(Eval(rule.Requires!, 4, 0).IsTrue, "State 4 is excluded by Spec.State.");
        Assert.IsFalse(Eval(rule.Requires!, 5, 0).IsTrue);
        Assert.IsFalse(Eval(rule.Requires!, 12, 0).IsTrue, "Outside StateCount.");
        Assert.IsFalse(Eval(rule.Requires!, 2, 6).IsTrue, "Outside ActionCount.");
        Assert.IsFalse(Eval(rule.Requires!, 2, 5).IsTrue, "Excluded by the first Spec.Requires.");
        Assert.IsFalse(Eval(rule.Requires!, 2, 3).IsTrue, "Excluded by the second Spec.Requires.");
        Assert.IsTrue(Eval(rule.Ensures, 2, 4, result: 22).IsTrue, "The named constants Send and Emit are inlined.");
        Assert.IsFalse(Eval(rule.Ensures, 2, 4, result: 2).IsTrue);
        Assert.IsTrue(Eval(rule.Ensures, 3, 1, result: 3).IsTrue);
        Assert.IsFalse(Eval(rule.Ensures, 3, 1, result: 4).IsTrue);
    }

    [TestMethod]
    public void SpecStateAndStepBelongToATransitionAndAppearOnce()
    {
        const string transition = "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]";
        var cases = new (string Source, string Call, string Token)[]
        {
            (Method("public static int Stray(int state) { Spec.State((int s) => s != 4); Spec.Ensures((int r) => r >= 0); return state; }"),
                "Spec.State((int s) => s != 4)", "Spec.State"),
            (Method("public static int Stray(int state) { Spec.Step(state); Spec.Ensures((int r) => r >= 0); return state; }"),
                "Spec.Step(state)", "Spec.Step"),
            (Method("public static int Decide(int state, int action) { Spec.State((int s) => s != 3); Spec.State((int s) => s != 2); Spec.Step(state); return state; }", transition),
                "Spec.State((int s) => s != 2)", "Spec.State"),
            (Method("public static int Decide(int state, int action) { Spec.Step(state); Spec.Step(action); return state; }", transition),
                "Spec.Step(action)", "Spec.Step"),
            (Method("public static int Decide(int state, int action) { Spec.State((int s) => { return s != 3; }); Spec.Step(state); return state; }", transition),
                "Spec.State((int s) => { return s != 3; })", "Spec.State"),
            (Method("public static int Decide(int state, int action) { Spec.State(Valid); Spec.Step(state); return state; }", transition, "private static bool Valid(int s) => s != 3;"),
                "Spec.State(Valid)", "Spec.State"),
        };
        foreach (var (source, call, token) in cases)
        {
            var diagnostic = Rejected(source, "SEL1005");
            TestSources.AssertAt(diagnostic, call);
            StringAssert.Contains(diagnostic.GetMessage(), token);
        }
    }

    [TestMethod]
    public void TransitionWithoutStepAndMethodWithoutPostconditionAreReportedAtTheName()
    {
        var noStep = Rejected(Method("public static int Decide(int state, int action) { Spec.Ensures((int r) => r >= 0); return state; }",
            "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]"), "SEL1005");
        TestSources.AssertAt(noStep, "Decide");
        StringAssert.Contains(noStep.GetMessage(), "Spec.Step");

        var noRule = Rejected(Method("public static long NoRule(long a) { Spec.Requires(a > 0L); return a; }"), "SEL1005");
        TestSources.AssertAt(noRule, "NoRule");
        StringAssert.Contains(noRule.GetMessage(), "Spec.Ensures");
    }

    [TestMethod]
    public void SpecEnsuresExpectsOneExpressionLambdaWithTheSameResultName()
    {
        var cases = new (string Source, string Call, string Token)[]
        {
            (Method("public static long M(long a) { Spec.Ensures((long r) => r >= a); Spec.Ensures((long result) => result <= a); return a; }"),
                "Spec.Ensures((long result) => result <= a)", "'r'"),
            (Method("public static long M(long a) { Spec.Ensures((long r) => { return r >= a; }); return a; }"),
                "Spec.Ensures((long r) => { return r >= a; })", "Spec.Ensures"),
            (Method("public static long M(long a) { Spec.Ensures<long>(Fine); return a; }", members: "private static bool Fine(long r) => r >= 0L;"),
                "Spec.Ensures<long>(Fine)", "Spec.Ensures"),
        };
        foreach (var (source, call, token) in cases)
        {
            var diagnostic = Rejected(source, "SEL1005");
            TestSources.AssertAt(diagnostic, call);
            StringAssert.Contains(diagnostic.GetMessage(), token);
        }
    }

    [TestMethod]
    public void ResultNameMustDifferFromTheParameters()
    {
        var shadowed = Rejected(Method("public static long M(long a) { Spec.Ensures((long a) => a >= 0L); return a; }"), "SEL1005");
        TestSources.AssertAt(shadowed, "(long a) => a >= 0L");

        // Without Spec.Ensures a transition names the return value 'result'.
        var implicitName = Rejected(Method("public static int Decide(int result, int action) { Spec.Step(result); return result; }",
            "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]"), "SEL1005");
        TestSources.AssertAt(implicitName, "Decide");
    }

    [TestMethod]
    public void NamedConstantsAreTheirValues()
    {
        const string source = """
            using Selvage;
            public static class Limits
            {
                public const long Max = 100L;
            }
            public static class Sample
            {
                private const int Low = -3;
                private const int High = 7;
                private const long Floor = -5L;
                private const bool Strict = true;

                [Verify]
                public static long Clamp(long a, int n)
                {
                    const long Step = 2L;
                    Spec.Requires(n > Low && n < High && Strict);
                    Spec.Ensures((long r) => r >= Floor && r <= Limits.Max && r <= long.MaxValue - Step && r == a);
                    return a;
                }
            }
            """;
        var result = Bind(source);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        IrValue Requires(int n) => IrEvaluator.Evaluate(rule.Requires!, [IrValue.Of(0L), IrValue.Of(n)], null);
        Assert.IsTrue(Requires(-2).IsTrue);
        Assert.IsFalse(Requires(-3).IsTrue);
        Assert.IsTrue(Requires(6).IsTrue);
        Assert.IsFalse(Requires(7).IsTrue);
        IrValue Ensures(long a, long r) => IrEvaluator.Evaluate(rule.Ensures, [IrValue.Of(a), IrValue.Of(0)], IrValue.Of(r));
        Assert.IsTrue(Ensures(100, 100).IsTrue);
        Assert.IsFalse(Ensures(101, 101).IsTrue);
        Assert.IsTrue(Ensures(-5, -5).IsTrue);
        Assert.IsFalse(Ensures(-6, -6).IsTrue);
    }

    [TestMethod]
    public void DiagnosticInsideAClauseAppearsAtTheExactExpressionInTheMethodBody()
    {
        var result = Bind(Method("""
            public static long Area(long a, long b)
                {
                    Spec.Requires(System.Math.Abs(a) > 0L);
                    Spec.Ensures((long r) => r == a << 2);
                    return a;
                }
            """));
        Assert.IsEmpty(result.Rules);
        Assert.HasCount(2, result.Diagnostics, TestSources.Show(result.Diagnostics));
        var call = TestSources.Single(result.Diagnostics, "SEL1002");
        TestSources.AssertAt(call, "System.Math.Abs(a)");
        var product = TestSources.Single(result.Diagnostics, "SEL1001");
        TestSources.AssertAt(product, "a << 2");
        StringAssert.Contains(product.GetMessage(), "Rule Area: 'a << 2'", "The method and the expression, no internal id.");
        Assert.AreEqual(DiagnosticSeverity.Error, product.Severity);
        Assert.AreEqual("Code.cs", product.Location.GetLineSpan().Path);
    }

    [TestMethod]
    public void DiagnosticInAClauseWithInlinedConstantsAppearsAtTheExactExpression()
    {
        var result = Bind(Method("public static long Scaled(long a) { Spec.Ensures((long r) => r == a << Factor); return a; }", members: "private const int Factor = 3;"));
        Assert.IsEmpty(result.Rules);
        TestSources.AssertAt(result.Diagnostics.Single(), "a << Factor");
    }

    [TestMethod]
    public void DiagnosticInStateAndStepAppearsAtTheExactExpression()
    {
        const string transition = "[Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]";
        var state = Bind(Method("public static int Decide(int state, int action) { Spec.State((int s) => s << 1 != 4); Spec.Step(state); return state; }", transition));
        Assert.IsEmpty(state.Rules);
        var inState = state.Diagnostics.Single();
        Assert.AreEqual("SEL1001", inState.Id);
        TestSources.AssertAt(inState, "s << 1");

        var step = Bind(Method("public static int Decide(int state, int action) { Spec.Step(state << 1); return state; }", transition));
        Assert.IsEmpty(step.Rules);
        var inStep = step.Diagnostics.Single();
        Assert.AreEqual("SEL1001", inStep.Id);
        TestSources.AssertAt(inStep, "state << 1");
    }

    [TestMethod]
    public void PrivateMethodOfTheClassIsACallLikeAnyOther()
    {
        var result = Bind(Method("public static long Twice(long a) { Spec.Ensures((long r) => r == Hidden(a)); return a; }", members: "private static long Hidden(long a) => a;"));
        Assert.IsEmpty(result.Rules);
        var call = result.Diagnostics.Single();
        Assert.AreEqual("SEL1002", call.Id);
        TestSources.AssertAt(call, "Hidden(a)");
        StringAssert.Contains(call.GetMessage(), "Rule Twice:");
        StringAssert.Contains(call.GetMessage(), "'Sample.Hidden(long)'");
    }

    [TestMethod]
    public void AttributesAndSpecAreRecognisedBySymbolNotByName()
    {
        // Own types with the same names, without a reference to Selvage.Contracts.
        var lookalike = TestSources.Compile("""
            namespace Selvage
            {
                public sealed class VerifyAttribute : System.Attribute { }
                public static class Spec
                {
                    public static void Ensures<T>(System.Func<T, bool> condition) { }
                }
            }
            public static class Sample
            {
                [Selvage.Verify]
                public static long Half(long a) { Selvage.Spec.Ensures((long r) => r <= a); return a; }
            }
            """, contracts: false);
        var result = ContractBinder.Bind(lookalike);
        Assert.IsEmpty(result.Rules);
        Assert.IsEmpty(result.Declared);
        Assert.IsEmpty(result.Diagnostics);

        // The real attribute, but a Spec class from another namespace: its calls are not the rule.
        var foreignSpec = Rejected("""
            using Selvage;
            namespace Fake
            {
                public static class Spec
                {
                    public static void Ensures<T>(System.Func<T, bool> condition) { }
                }
            }
            public static class Sample
            {
                [Verify, System.Obsolete("old")]
                public static long Half(long a) { Fake.Spec.Ensures((long r) => r <= a); System.Math.Abs(a); return a; }
                [System.Obsolete("old")]
                public static long Other(long a) => a;
                public static long Plain(long a) => a;
            }
            """, "SEL1005");
        TestSources.AssertAt(foreignSpec, "Half");
    }

    /// <summary>A library with a type of its own named <c>Selvage.VerifyAttribute</c>, as it is referenced: compiled, and under an alias if one is given.</summary>
    private static MetadataReference Library(string name, string visibility, string? alias = null)
    {
        var source = $"namespace Selvage {{ {visibility} sealed class VerifyAttribute : System.Attribute {{ }} }}";
        using var image = new MemoryStream();
        Assert.IsTrue(TestSources.Compile(source, contracts: false).WithAssemblyName(name).Emit(image).Success);
        return MetadataReference.CreateFromImage(image.ToArray(), new MetadataReferenceProperties(aliases: alias is null ? [] : [alias]));
    }

    private static ImmutableArray<Diagnostic> Analyze(Compilation compilation)
        => compilation.WithAnalyzers([new analyzers::Selvage.Analyzers.ContractAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();

    private const string RuleAndOrphan = """
        using Selvage;
        public static class Sample
        {
            [Verify]
            public static int Id(int x) { Spec.Ensures((int r) => r == x); return x + 1; }
            public static int Unmarked(int x) { Spec.Ensures((int s) => s == x); return x; }
        }
        """;

    [TestMethod]
    [DataRow(1, "internal", null, DisplayName = "an internal type in a library")]
    [DataRow(2, "internal", null, DisplayName = "an internal type in two libraries")]
    [DataRow(1, "public", "dep", DisplayName = "a public type under an alias")]
    public void RuleIsBoundAlthoughAReferencedLibraryHasATypeOfTheSameName(int libraries, string visibility, string? alias)
    {
        var references = Enumerable.Range(1, libraries).Select(i => Library("Dep" + i, visibility, alias)).ToArray();
        var compilation = TestSources.Compile((alias is null ? "" : $"extern alias {alias};\n") + RuleAndOrphan, references: references);

        var result = ContractBinder.Bind(compilation);

        var rule = result.Rules.Single();
        Assert.AreEqual("Id", rule.TargetSymbol!.Name);
        TestSources.AssertAt(rule.Location, "Id");
        Assert.AreEqual(rule.Rule.Id, result.Declared.Single().Id);
        foreach (var reported in new[] { result.Diagnostics, Analyze(compilation) })
        {
            var orphan = reported.Single();
            Assert.AreEqual("SEL1013", orphan.Id);
            TestSources.AssertAt(orphan, "Spec.Ensures((int s) => s == x)");
        }
    }

    [TestMethod]
    public void TypeOfTheSameNameInALibraryIsNotTheAttribute()
    {
        // Only the library, without Selvage.Contracts: one type of the name, then two.
        foreach (var references in new MetadataReference[][] { [Library("Dep1", "public")], [Library("Dep1", "public"), Library("Dep2", "internal")] })
        {
            var foreign = TestSources.Compile("public static class Sample { [Selvage.Verify] public static int Id(int x) => x; }", contracts: false, references: references);
            var reported = new List<Diagnostic>();
            var none = AttributeContracts.Read(foreign, reported.Add);
            Assert.IsEmpty(none.Declared);
            Assert.IsEmpty(reported);
            Assert.IsEmpty(Analyze(foreign));
        }

        // Next to Selvage.Contracts the attribute of the library still marks no rule, so the clause belongs to none.
        var both = TestSources.Compile("""
            extern alias dep;
            public static class Sample
            {
                [dep::Selvage.Verify]
                public static int Id(int x) { Selvage.Spec.Ensures((int r) => r == x); return x; }
            }
            """, references: Library("Dep1", "public", "dep"));
        var result = ContractBinder.Bind(both);
        Assert.IsEmpty(result.Declared);
        Assert.IsEmpty(result.Rules);
        var orphan = result.Diagnostics.Single();
        Assert.AreEqual("SEL1013", orphan.Id);
        TestSources.AssertAt(orphan, "Selvage.Spec.Ensures((int r) => r == x)");
    }

    [TestMethod]
    public void WithoutTheContractsAssemblyOrWithoutVerifyMethodsNothingIsRead()
    {
        var plain = TestSources.Compile("public static class Sample { public static long Half(long a) => a; }", contracts: false);
        var reported = new List<Diagnostic>();
        var none = AttributeContracts.Read(plain, reported.Add);
        Assert.IsEmpty(none.Declared);

        var unmarked = TestSources.Compile("public static class Sample { [System.Obsolete] public static long Half(long a) => a; }");
        var still = AttributeContracts.Read(unmarked, reported.Add);
        Assert.IsEmpty(still.Declared);
        Assert.IsEmpty(still.Bound);
        Assert.IsEmpty(reported);
    }

    [TestMethod]
    public void RulesDoNotDependOnTheOrderOfTheFiles()
    {
        var a = CSharpSyntaxTree.ParseText("using Selvage; public static class A { [Verify] public static long First(long a) { Spec.Ensures((long r) => r == a); return a; } }", path: "A.cs");
        var b = CSharpSyntaxTree.ParseText("using Selvage; public static class B { [Verify] public static long Second(long a) { Spec.Ensures((long r) => r == a); return a; } }", path: "B.cs");
        var empty = TestSources.Compile("// empty").RemoveAllSyntaxTrees();
        var forward = AttributeContracts.Read(empty.AddSyntaxTrees(a, b), _ => { });
        var backward = AttributeContracts.Read(empty.AddSyntaxTrees(b, a), _ => { });
        CollectionAssert.AreEqual(forward.Bound.Select(b => b.Rule.Id).ToArray(), backward.Bound.Select(b => b.Rule.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "First", "Second" }, backward.Declared.Select(d => d.Title).ToArray());
    }

    [TestMethod]
    public void CancelledReadingStops()
    {
        var compilation = TestSources.Compile(Method("public static long Half(long a) { Spec.Ensures((long r) => r <= a); return a; }"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => AttributeContracts.Read(compilation, _ => { }, cancelled.Token));
    }
}
