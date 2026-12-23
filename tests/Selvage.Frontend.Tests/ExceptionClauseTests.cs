extern alias analyzers;

using System.Collections.Immutable;
using System.Numerics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Selvage.Frontend.Binding;
using Selvage.Frontend.Emit;
using Selvage.Frontend.Ir;

namespace Selvage.Frontend.Tests;

/// <summary><c>Spec.Throws</c>: how it is bound, what it may name, and what it asks for.</summary>
[TestClass]
public sealed class ExceptionClauseTests
{
    private static CSharpCompilation Compile(string clauses, string head)
        => TestSources.Compile($$"""
            using System;
            using Selvage;
            namespace Shop;
            public class LateException : Exception { }
            public class Cart
            {
                private int _count;
                [Verify] {{head}}
                {
                    {{clauses}}
                    throw new Exception();
                }
            }
            """);

    private static BindingResult Bind(string clauses, string head = "public static int M(int a, long b)") => ContractBinder.Bind(Compile(clauses, head));

    private static BoundRule Bound(string clauses, string head = "public static int M(int a, long b)")
    {
        var result = Bind(clauses, head);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single();
    }

    [TestMethod]
    public void RuleOnValuesKeepsItsInputsAndNamesTheExceptionsInOrder()
    {
        var bound = Bound("Spec.Requires(b > 1L); Spec.Throws<ArgumentOutOfRangeException>(b < 3L); Spec.Throws<OverflowException>(a == 7); Spec.Ensures((int r) => r == a);");

        Assert.IsNull(bound.Rule.Observations, "It stays a rule on values alone.");
        CollectionAssert.AreEqual(new[] { "System.ArgumentOutOfRangeException", "System.OverflowException" }, bound.Rule.Throws.Select(t => t.Exception).ToArray());
        Assert.AreEqual(1, bound.Rule.Throws[0].Condition.Children[0].Index, "b is the second input.");
        Assert.AreEqual(0, bound.Rule.Throws[1].Condition.Children[0].Index);
        CollectionAssert.AreEqual(new[] { "b < 3L", "a == 7" }, bound.Throws.Select(l => SourceTrace.At(l).Text).ToArray());
    }

    [TestMethod]
    public void WithoutAPostconditionTheMethodHasToReturnAndNothingElse()
    {
        Assert.AreEqual("true", Bound("Spec.Throws<FormatException>(a < 0);").Rule.Ensures.Value);
        var nothing = Bind("Spec.Requires(a < 0);").Diagnostics.Single();
        Assert.AreEqual("SEL1005", nothing.Id, "Without Spec.Throws a postcondition is needed.");
    }

    [TestMethod]
    public void ConditionReadsTheObjectBeforeTheCall()
    {
        var rule = Bound("Spec.Throws<InvalidOperationException>(_count == 0); Spec.Ensures(() => _count == 1);", "public void M()").Rule;
        CollectionAssert.AreEqual(new[] { true, false }, rule.Observations!.Select(o => o.Place.Old).ToArray());
    }

    [TestMethod]
    [DataRow("Spec.Throws<Exception>(a < 0);", "SEL1016", "Exception", DisplayName = "a base class says nothing about the type")]
    [DataRow("Spec.Throws<LateException>(a < 0);", "SEL1016", "LateException", DisplayName = "an exception of the assembly")]
    [DataRow("Spec.Throws<TimeoutException>(a < 0);", "SEL1016", "TimeoutException", DisplayName = "an exception the model does not tell apart")]
    [DataRow("Spec.Throws<ArgumentException>(Math.Abs(a) < 0);", "SEL1002", "Math.Abs(a)")]
    [DataRow("Spec.Throws<ArgumentException>(Spec.Old(a) < 0);", "SEL1005", "Spec.Old(a)")]
    public void WhatTheClauseCannotSayIsReportedAtItsPlace(string clause, string code, string at)
    {
        const string head = "public static int M(int a, long b)";
        var diagnostic = Bind(clause).Diagnostics.Single();
        Assert.AreEqual(code, diagnostic.Id);
        Assert.AreEqual(at, diagnostic.Location.SourceTree!.ToString().Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        var editor = Compile(clause, head).WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new analyzers::Selvage.Analyzers.ContractAnalyzer())).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        CollectionAssert.AreEqual(new[] { (code, diagnostic.Location.SourceSpan) }, editor.Select(d => (d.Id, d.Location.SourceSpan)).ToArray(), "The editor reports the same.");
    }

    [TestMethod]
    public void ClauseOutsideTheStartOfTheMethodOrInATransitionIsReported()
    {
        Assert.AreEqual("SEL1012", Bind("Spec.Ensures((int r) => r == a); if (a < 0) { Spec.Throws<ArgumentException>(a < 0); }").Diagnostics.Single().Id);
        var transition = Bind("Spec.Step(state); Spec.Throws<ArgumentException>(state < 0);", "[Transition(InitialState = 0, StateCount = 2, ActionCount = 2)] public static int M(int state, int action)").Diagnostics.Single();
        Assert.AreEqual("SEL1005", transition.Id);
        StringAssert.Contains(transition.GetMessage(), "Spec.Throws does not belong to it");
    }

    [TestMethod]
    [DataRow(-2, "System.ArgumentException", true, 0)]
    [DataRow(9, "System.FormatException", true, 1)]
    [DataRow(1, null, true, -1)]
    [DataRow(-9, "System.ArgumentException and System.FormatException", false, 1, DisplayName = "two exceptions at once")]
    [DataRow(int.MaxValue, null, false, 2, DisplayName = "a condition without a value")]
    public void OutcomeFollowsTheConditions(int input, string? exception, bool defined, int clause)
    {
        var rule = Bound("Spec.Throws<ArgumentException>(a < 0); Spec.Throws<FormatException>(a == 9 || a == -9); Spec.Throws<FormatException>(checked(a + 1) == 10);").Rule;
        var outcome = IrEvaluator.Outcome(rule, [IrValue.Of(IrType.Int32, input), IrValue.Of(IrType.Int64, BigInteger.Zero)]);
        Assert.AreEqual((exception, defined, clause), (outcome.Exception, outcome.IsDefined, outcome.Clause));
        Assert.AreEqual(input == int.MaxValue, outcome.Overflows);
    }

    [TestMethod]
    public void OnlyARuleThatNamesExceptionsWritesThem()
    {
        var plain = Bound("Spec.Ensures((int r) => r == a);").Rule;
        Assert.DoesNotContain("throws", IrJsonWriter.WriteRule(plain), "The digest of every other contract stays as it was.");
        var asking = Bound("Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a);").Rule;
        StringAssert.Contains(IrJsonWriter.WriteRule(asking), "\"throws\": [{\"exception\": \"System.ArgumentException\", \"when\": {\"k\": \"binary\"");

        string Hull(IrRule rule) => LeanEmitter.ProgramHull(rule, "", LeanEmitter.ProgramContract(rule, _ => "1", _ => "1"), 9);
        StringAssert.Contains(Hull(asking), "theorem required : contract.Throwing asked Extracted.body := by\n  sel_outcomes 9 []\n");
        StringAssert.Contains(Hull(asking), "  (.argument,\n");
        StringAssert.Contains(Hull(plain), "theorem required : contract.Obligation Extracted.body := by\n  sel_program 9\n");
    }

    [TestMethod]
    public void IllTypedConditionsAreNotAccepted()
    {
        var rule = Bound("Spec.Ensures((int r) => r == a);").Rule;
        IReadOnlyList<string> Errors(string exception, IrExpr condition) => IrTypeChecker.Check(new IrRule(rule.Id, rule.Target, null, rule.Ensures, null, [new IrThrow(exception, condition)]));
        Assert.IsEmpty(Errors("System.ArgumentException", IrExpr.Bool(true)));
        Assert.HasCount(1, Errors("System.Exception", IrExpr.Bool(true)));
        Assert.HasCount(1, Errors("System.ArgumentException", IrExpr.Param(0, IrType.Int32)));
        Assert.IsNotEmpty(Errors("System.ArgumentException", IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(0, IrType.Int32))), "There is no result where the method throws.");
    }
}
