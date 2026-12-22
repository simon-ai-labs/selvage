using Selvage.Filing;
using Selvage.Filing.Encoding;

namespace Selvage.Filing.Tests;

/// <summary>Boundary behaviour of the typed wrapper around the decision kernel (LS-36).</summary>
[TestClass]
public sealed class KernelBoundaryTests
{
    [TestMethod]
    public void InitialStateIsVersionOneOpenAndNotApproved()
    {
        Assert.AreEqual(new FilingState(1, false, FilingPhase.Open), FilingState.Initial);
        Assert.AreEqual(0, FilingCodec.Encode(FilingState.Initial));
        Assert.IsTrue(FilingCodec.IsValid(FilingState.Initial));
    }

    [TestMethod]
    public void InitialStateCannotBeSentBeforeApproval()
    {
        var decision = FilingKernel.Decide(FilingState.Initial, FilingAction.Send);
        Assert.AreEqual(FilingState.Initial, decision.Next);
        Assert.AreEqual(0, decision.EmittedVersion);
        Assert.IsFalse(decision.Emits);
    }

    [TestMethod]
    public void ApprovedInitialStateEmitsItsVersionOnce()
    {
        var approved = FilingKernel.Decide(FilingState.Initial, FilingAction.ApproveB).Next;
        var sent = FilingKernel.Decide(approved, FilingAction.Send);
        Assert.AreEqual(new FilingDecision(new FilingState(1, true, FilingPhase.Sent), 1), sent);
        Assert.IsTrue(sent.Emits);
        Assert.IsFalse(FilingKernel.Decide(sent.Next, FilingAction.Send).Emits, "A sent case never sends again.");
    }

    [TestMethod]
    [DataRow(0, FilingPhase.Open)]
    [DataRow(3, FilingPhase.Open)]
    [DataRow(1, (FilingPhase)3)]
    [DataRow(1, (FilingPhase)(-1))]
    public void KernelRefusesEveryStateOutsideTheModelBeforeCallingTheCore(int version, FilingPhase phase)
    {
        var error = Assert.ThrowsExactly<ArgumentException>(() => FilingKernel.Decide(new FilingState(version, true, phase), FilingAction.Edit));
        Assert.AreEqual("state", error.ParamName);
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(6)]
    public void KernelRefusesUnknownActions(int action)
    {
        var error = Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => FilingKernel.Decide(FilingState.Initial, (FilingAction)action));
        Assert.AreEqual("action", error.ParamName);
    }

    [TestMethod]
    public void KernelExceptionIsAnInvalidOperationWithItsMessage()
    {
        InvalidOperationException error = new FilingKernelException("The output 99 of the decision kernel is not a valid encoding.");
        Assert.AreEqual("The output 99 of the decision kernel is not a valid encoding.", error.Message);
    }
}
