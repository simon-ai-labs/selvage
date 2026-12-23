extern alias analyzers;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Selvage.Frontend.Binding;

namespace Selvage.Frontend.Tests;

/// <summary>
/// Spec.State works like a precondition. A workflow that starts in a state it leaves out, or steps into one, is
/// reported: the rule would be true and still say nothing about a state the workflow is in.
/// </summary>
[TestClass]
public sealed class WorkflowStateTests
{
    private static BindingResult Bind(string body, string transition = "InitialState = 0, StateCount = 3, ActionCount = 2")
    {
        var compilation = TestSources.Compile("using Selvage;\npublic static class C\n{\n[Verify, Transition(" + transition + ")]\npublic static int Decide(int state, int action)\n{\n" + body + "\nreturn state;\n}\n}\n");
        var bound = ContractBinder.Bind(compilation);
        var editor = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new analyzers::Selvage.Analyzers.ContractAnalyzer())).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        CollectionAssert.AreEquivalent(bound.Diagnostics.Select(d => d.ToString()).ToList(), editor.Select(d => d.ToString()).ToList(), "Editor and build report the same diagnostics.");
        return bound;
    }

    private static Diagnostic Refused(string id, string body, string transition = "InitialState = 0, StateCount = 3, ActionCount = 2")
    {
        var diagnostic = Bind(body, transition).Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id, diagnostic.ToString());
        return diagnostic;
    }

    private static void Accepted(string body, string transition = "InitialState = 0, StateCount = 3, ActionCount = 2")
    {
        var result = Bind(body, transition);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.HasCount(1, result.Rules);
    }

    [TestMethod]
    public void InitialStateOutsideSpecStateIsReportedAtTheCondition()
    {
        var diagnostic = Refused("SEL1014", "Spec.State((int s) => s == 1); Spec.Step(99);");

        TestSources.AssertAt(diagnostic, "(int s) => s == 1");
        StringAssert.Contains(diagnostic.GetMessage(), "Rule Decide: the initial state 0 does not satisfy Spec.State");
    }

    [TestMethod]
    public void InitialStateForWhichTheConditionOverflowsIsNotValid()
        => Refused("SEL1014", "Spec.State((int s) => checked(s + 2147483647) > 0); Spec.Step(99);", "InitialState = 1, StateCount = 3, ActionCount = 2");

    [TestMethod]
    public void StepIntoAStateOutsideSpecStateIsReportedAtTheStep()
    {
        var diagnostic = Refused("SEL1015", "Spec.State((int s) => s <= 1); Spec.Requires(action >= 0); Spec.Step(state == 0 && action == 1 ? 2 : 99); Spec.Ensures((int r) => r >= 0);");

        TestSources.AssertAt(diagnostic, "state == 0 && action == 1 ? 2 : 99");
        StringAssert.Contains(diagnostic.GetMessage(), "Rule Decide: Spec.Step leads from state 0 with action 1 to state 2, which Spec.State excludes");
    }

    [TestMethod]
    [DataRow("Spec.State((int s) => s <= 1); Spec.Step(state == 0 ? 1 : 0);", DisplayName = "every step stays inside")]
    [DataRow("Spec.State((int s) => s <= 1); Spec.Step(3);", DisplayName = "a value at the number of states is no state")]
    [DataRow("Spec.State((int s) => s <= 1); Spec.Step(-1);", DisplayName = "an error value")]
    [DataRow("Spec.State((int s) => s <= 1); Spec.Step(state == 2 ? 2 : 0);", DisplayName = "the step starts outside")]
    [DataRow("Spec.State((int s) => s <= 1); Spec.Requires(action == 0); Spec.Step(action == 1 ? 2 : 0);", DisplayName = "Spec.Requires excludes the action")]
    [DataRow("Spec.State((int s) => s <= 1); Spec.Step(checked(state + 2147483647) > 0 ? 99 : 99);", DisplayName = "the expected value overflows")]
    [DataRow("Spec.Step(2);", DisplayName = "no Spec.State")]
    public void WorkflowThatStaysInsideItsStatesIsAccepted(string body) => Accepted(body);

    [TestMethod]
    public void SmallestAndLargestStateSpacesAreGoneThroughCompletely()
    {
        Accepted("Spec.State((int s) => s == 0); Spec.Step(0);", "InitialState = 0, StateCount = 1, ActionCount = 1");
        Accepted("Spec.State((int s) => s >= 0); Spec.Step(63);", "InitialState = 63, StateCount = 64, ActionCount = 64");
        var last = Refused("SEL1015", "Spec.State((int s) => s != 5); Spec.Step(state == 63 && action == 63 ? 5 : 0);", "InitialState = 0, StateCount = 64, ActionCount = 64");
        StringAssert.Contains(last.GetMessage(), "from state 63 with action 63 to state 5");
    }
}
