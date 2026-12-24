namespace Selvage.Tests;

/// <summary>
/// The decisions that Selvage proves about itself (ADR-16), with values written out by hand. The proof says that code and rule agree; a rule that is
/// wrong in the same way as its code is caught here.
/// </summary>
[TestClass]
public sealed class DecisionTests
{
    [TestMethod]
    [DataRow(ResultStatus.Proven, 0, false)]
    [DataRow(ResultStatus.Refuted, 2, false)]
    [DataRow(ResultStatus.Unknown, 3, true)]
    [DataRow(ResultStatus.Unsupported, 3, true)]
    [DataRow(ResultStatus.Error, 4, true)]
    [DataRow((ResultStatus)99, 4, false, DisplayName = "a status without a name")]
    public void EveryStatusHasItsExitCode(ResultStatus status, int code, bool failure)
    {
        Assert.AreEqual(code, ReleaseDecisions.ExitCode(status));
        Assert.AreEqual(failure, ReleaseDecisions.IsWithoutVerdict(status));
    }

    [TestMethod]
    [DataRow(0, 0, 0)]
    [DataRow(0, 3, 3)]
    [DataRow(3, 2, 2)]
    [DataRow(2, 3, 2)]
    [DataRow(2, 4, 4)]
    [DataRow(4, 0, 4)]
    public void FourPrecedesTwoAndTwoPrecedesThree(int first, int second, int worse) => Assert.AreEqual(worse, ReleaseDecisions.Worse(first, second));

    [TestMethod]
    [DataRow(0, 3, 3, true)]
    [DataRow(0, 3, 2, false)]
    [DataRow(0, 0, 0, false, DisplayName = "an empty check is no release")]
    [DataRow(3, 1, 1, false)]
    public void OnlyACompleteSetIsReleased(int exitCode, int rules, int proven, bool released) => Assert.AreEqual(released, ReleaseDecisions.Releases(exitCode, rules, proven));

    [TestMethod]
    [DataRow(true, 0, 1, 0, true)]
    [DataRow(true, 0, 0, 5, false, DisplayName = "without examples the inputs tried count")]
    [DataRow(true, 2, 5, 0, false, DisplayName = "with examples only a confirmed one counts")]
    [DataRow(false, 0, 5, 0, false)]
    [DataRow(false, 1, 0, 1, true)]
    public void ARuleNeedsAnAdmittedInput(bool automated, int examples, int inDomain, int confirmed, bool inhabited)
        => Assert.AreEqual(inhabited, ReleaseDecisions.IsInhabited(automated, examples, inDomain, confirmed));

    [TestMethod]
    public void LevelBandAndOriginAreCompared()
    {
        Assert.IsTrue(ReleaseDecisions.Reaches(EvidenceLevel.Cil, EvidenceLevel.Cil));
        Assert.IsTrue(ReleaseDecisions.Reaches(EvidenceLevel.CilRefinement, EvidenceLevel.Cil));
        Assert.IsFalse(ReleaseDecisions.Reaches(EvidenceLevel.Model, EvidenceLevel.Cil));
        Assert.IsTrue(ReleaseDecisions.IsSameBand(100, 199));
        Assert.IsFalse(ReleaseDecisions.IsSameBand(199, 200));
        Assert.IsTrue(ReleaseDecisions.IsOriginStated(fresh: true, namesEarlierRun: false));
        Assert.IsTrue(ReleaseDecisions.IsOriginStated(fresh: false, namesEarlierRun: true));
        Assert.IsFalse(ReleaseDecisions.IsOriginStated(fresh: true, namesEarlierRun: true));
        Assert.IsFalse(ReleaseDecisions.IsOriginStated(fresh: false, namesEarlierRun: false));
    }

    [TestMethod]
    [DataRow(RollForward.Patch, true, true, true, true)]
    [DataRow(RollForward.Patch, true, true, false, false)]
    [DataRow(RollForward.Feature, true, true, false, true)]
    [DataRow(RollForward.Feature, true, false, false, false)]
    [DataRow(RollForward.Minor, true, false, false, true)]
    [DataRow(RollForward.Minor, false, false, false, false)]
    [DataRow(RollForward.Major, false, false, false, true)]
    [DataRow(RollForward.None, true, true, true, false)]
    public void ANewerSdkCountsAsFarAsThePolicyReaches(RollForward policy, bool major, bool minor, bool band, bool admitted)
    {
        Assert.AreEqual(admitted, ReleaseDecisions.Admits(policy, older: false, major, minor, band));
        Assert.IsFalse(ReleaseDecisions.Admits(policy, older: true, major, minor, band), "An older one never does.");
    }

    [TestMethod]
    [DataRow((byte)0x02, true, false, 0)]
    [DataRow((byte)0xFE, true, false, 63)]
    [DataRow((byte)0x13, false, true, 4)]
    [DataRow((byte)0x00, false, false, 0)]
    public void TheFirstByteTellsTheHeader(byte first, bool tiny, bool fat, int code)
    {
        Assert.AreEqual(tiny, MethodFormat.IsTiny(first));
        Assert.AreEqual(fat, MethodFormat.IsFat(first));
        Assert.AreEqual(code, MethodFormat.TinyCode(first));
    }

    [TestMethod]
    public void AFatHeaderNamesItsSizeSectionsAndLocals()
    {
        Assert.AreEqual(MethodFormat.FatHeader, MethodFormat.HeaderSize(0x30));
        Assert.AreEqual(60, MethodFormat.HeaderSize(0xFF));
        Assert.IsTrue(MethodFormat.HasSections(0x1B));
        Assert.IsTrue(MethodFormat.HasSections(0x07));
        Assert.IsFalse(MethodFormat.HasSections(0x13));
        Assert.IsTrue(MethodFormat.InitializesLocals(0x13));
        Assert.IsFalse(MethodFormat.InitializesLocals(0x03));
    }

    [TestMethod]
    public void OperandsHaveTheWidthOfTheirKind()
    {
        CollectionAssert.AreEqual(new[] { 0, 1, 1, 4, 8, 1, 4 }, Enum.GetValues<CilOperand>().Select(MethodFormat.Width).ToArray());
        Assert.AreEqual(1, MethodFormat.OpcodeSize(0xFF));
        Assert.AreEqual(2, MethodFormat.OpcodeSize(0xFE01));
        Assert.IsTrue(MethodFormat.JumpsOut(CilOperand.LongBranch, -1));
        Assert.IsFalse(MethodFormat.JumpsOut(CilOperand.ShortBranch, 0));
        Assert.IsFalse(MethodFormat.JumpsOut(CilOperand.Int32, -1), "A negative constant is no jump.");
    }

    [TestMethod]
    [DataRow(0x06000001, true)]
    [DataRow(0x06FFFFFF, true)]
    [DataRow(0x06000000, false)]
    [DataRow(0x07000001, false)]
    [DataRow(0x05FFFFFF, false)]
    [DataRow(-1, false)]
    public void AMethodTokenNamesARowOfItsTable(int token, bool method) => Assert.AreEqual(method, MethodFormat.IsMethodToken(token));

    [TestMethod]
    [DataRow(true, false, 0, ToolOutcome.Ok)]
    [DataRow(true, false, 1, ToolOutcome.Failed)]
    [DataRow(true, true, 0, ToolOutcome.TimedOut)]
    [DataRow(false, false, 0, ToolOutcome.NotFound)]
    public void OnlyAProcessThatEndedWithZeroSucceeded(bool started, bool timedOut, int exitCode, ToolOutcome outcome)
        => Assert.AreEqual(outcome, ToolRun.Outcome(started, timedOut, exitCode));

    [TestMethod]
    public void MemoryThreadsAndInstallationAreJudged()
    {
        Assert.IsTrue(ToolRun.IsOutOfMemory(137));
        Assert.IsFalse(ToolRun.IsOutOfMemory(1));
        CollectionAssert.AreEqual(new[] { 1, 3, 4, 4 }, new[] { 1, 3, 4, 64 }.Select(ToolRun.Threads).ToArray());
        CollectionAssert.AreEqual(new[] { true, true, false, false }, Enum.GetValues<LeanInstallOutcome>().Select(ToolRun.IsReady).ToArray());
    }

    [TestMethod]
    [DataRow(0, 0, 0)]
    [DataRow(0, 1, 4)]
    [DataRow(2, 0, 4)]
    [DataRow(3, 2, 4)]
    public void AReleaseRunAcceptsOrEndsWithFour(int worst, int differences, int code) => Assert.AreEqual(code, RunDecisions.AcceptanceCode(worst, differences));

    [TestMethod]
    public void TheCommandLineJudgesTimeoutsHeadersAndAnswers()
    {
        CollectionAssert.AreEqual(new[] { false, true, true, false }, new[] { 0, 1, 86_400, 86_401 }.Select(RunDecisions.IsTimeout).ToArray());
        Assert.IsFalse(RunDecisions.HasNativeCode(1, 0));
        Assert.IsTrue(RunDecisions.HasNativeCode(1, 8));
        Assert.IsTrue(RunDecisions.HasNativeCode(2, 0));
        Assert.AreEqual(CilWidth.W64, RunDecisions.Width(IrType.Int64));
        Assert.AreEqual(CilWidth.W32, RunDecisions.Width(IrType.Bool));
        foreach (var outcome in Enum.GetValues<ToolOutcome>())
        {
            Assert.AreEqual(outcome == ToolOutcome.TimedOut ? ResultStatus.Unknown : ResultStatus.Error, RunDecisions.WithoutAnswer(outcome));
        }
    }
}
