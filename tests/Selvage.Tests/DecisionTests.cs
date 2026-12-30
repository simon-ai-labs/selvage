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

    /// <summary>The numbers are those of ECMA-335 II.23.1.5, II.23.1.10 and II.23.1.15, in the order of the three bits.</summary>
    [TestMethod]
    public void AccessBitsMeanWhatTheStandardSays()
    {
        const AccessScope all = AccessScope.Assembly, derived = AccessScope.Derived, own = AccessScope.Type;
        // CompilerControlled, Private, FamANDAssem, Assem, Family, FamORAssem, Public.
        CollectionAssert.AreEqual(new[] { all, own, derived, all, derived, all, all }, Enumerable.Range(0, 7).Select(MetadataFlags.OfMember).ToArray());
        // NotPublic, Public, then nested: Public, Private, Family, Assembly, FamANDAssem, FamORAssem.
        CollectionAssert.AreEqual(new[] { all, all, all, own, derived, all, derived, all }, Enumerable.Range(0, 8).Select(MetadataFlags.OfNestedType).ToArray());
        Assert.AreEqual(own, MetadataFlags.OfMember(~7 | 1), "The other bits do not count.");
        Assert.AreEqual(own, MetadataFlags.OfNestedType(~7 | 3), "The other bits do not count.");
    }

    [TestMethod]
    [DataRow(AccessScope.Assembly, false, false, true)]
    [DataRow(AccessScope.Derived, true, false, true)]
    [DataRow(AccessScope.Derived, false, true, true)]
    [DataRow(AccessScope.Derived, false, false, false)]
    [DataRow(AccessScope.Type, true, false, true)]
    [DataRow(AccessScope.Type, false, true, false, DisplayName = "a derived type does not reach a private member")]
    [DataRow((AccessScope)99, false, true, false, DisplayName = "a scope without a name gives nothing")]
    public void AScopeAdmitsItsTypes(AccessScope scope, bool same, bool derives, bool reaches) => Assert.AreEqual(reaches, MetadataFlags.Reaches(scope, same, derives));

    [TestMethod]
    public void OnlyInstructionsWithAFieldOrAMethodUseAMember()
        => CollectionAssert.AreEquivalent(
            new[] { ProgramOp.Ldfld, ProgramOp.Stfld, ProgramOp.Ldflda, ProgramOp.Ldsfld, ProgramOp.Stsfld, ProgramOp.Newobj, ProgramOp.Call, ProgramOp.Callvirt, ProgramOp.Ldftn },
            Enum.GetValues<ProgramOp>().Where(MetadataFlags.UsesMember).ToArray());

    [TestMethod]
    [DataRow(0x00000001, false, true)]
    [DataRow(0x00100001, false, false, DisplayName = "beforefieldinit")]
    [DataRow(0x00100000, true, true, DisplayName = "the module runs it all the same")]
    public void AnInitializerRunsFirstUnlessOnlyFieldsNeedIt(int attributes, bool isModule, bool first) => Assert.AreEqual(first, MetadataFlags.InitializesFirst(attributes, isModule));

    [TestMethod]
    public void FlagsOfTypesMethodsAndFieldsAreTold()
    {
        // 0x18 is the extended layout of .NET 11, with which the fields of a struct can share their bytes.
        CollectionAssert.AreEqual(new[] { true, true, false, false }, new[] { 0x00, 0x08, 0x10, 0x18 }.Select(MetadataFlags.HasPlainLayout).ToArray());
        Assert.IsTrue(MetadataFlags.IsOverridable(0x46, isSealed: false));
        Assert.IsFalse(MetadataFlags.IsOverridable(0x46, isSealed: true));
        Assert.IsFalse(MetadataFlags.IsOverridable(0x66, isSealed: false), "final");
        Assert.IsFalse(MetadataFlags.IsOverridable(0x56, isSealed: false), "static");
        Assert.IsFalse(MetadataFlags.IsOverridable(0x06, isSealed: false), "not virtual");
        Assert.IsTrue(MetadataFlags.IsPublicVirtual(0x1E6));
        Assert.IsFalse(MetadataFlags.IsPublicVirtual(0x1E1), "private");
        Assert.IsFalse(MetadataFlags.IsPublicVirtual(0x06), "not virtual");
        Assert.IsTrue(MetadataFlags.IsInstanceField(0x26));
        Assert.IsTrue(MetadataFlags.IsInstanceField(~0x10), "The other bits do not count.");
        Assert.IsFalse(MetadataFlags.IsInstanceField(0x16));
        Assert.IsTrue(MetadataFlags.IsStaticReadonly(0x36));
        Assert.IsFalse(MetadataFlags.IsStaticReadonly(0x16), "not readonly");
        Assert.IsFalse(MetadataFlags.IsStaticReadonly(0x26), "not static");
        Assert.IsFalse(MetadataFlags.IsStaticReadonly(0x136), "with data in the file");
        Assert.IsTrue(MetadataFlags.IsStaticReadonly(0x12B7), "with every flag that says nothing about the value");
        Assert.IsFalse(MetadataFlags.IsStaticReadonly(0x76), "a constant");
        Assert.IsFalse(MetadataFlags.IsStaticReadonly(0x836), "with a flag without a meaning");
    }

    /// <summary>Every bit alone, from the lowest on, as ECMA-335 II.23.1.15, II.23.1.5 and II.23.1.10 name them: known (+) or not (-).</summary>
    [TestMethod]
    public void EveryFlagWithoutANameOrOutsideTheModelIsUnknown()
    {
        // Visibility, SequentialLayout; ExplicitLayout, Interface, -, Abstract; Sealed, -, SpecialName, RTSpecialName; Import, Serializable, WindowsRuntime, -; UnicodeClass, AutoClass, HasSecurity, -; BeforeFieldInit, IsTypeForwarder, two for the format of strings.
        AssertKnown("++++ ---+ +-+- -+-- ++-- +--- ---- ----", MetadataFlags.UnknownOfType);
        // Access, -; Static, InitOnly, Literal, NotSerialized; HasFieldRVA, SpecialName, RTSpecialName, -; HasFieldMarshal, PinvokeImpl, -, HasDefault.
        AssertKnown("+++- -+-+ -+-- +--- ---- ---- ---- ----", MetadataFlags.UnknownOfField);
        // Access, UnmanagedExport; Static, Final, Virtual, HideBySig; NewSlot, CheckAccessOnOverride, Abstract, SpecialName; RTSpecialName, PinvokeImpl, HasSecurity, RequireSecObject.
        AssertKnown("+++- ++++ ++++ +--- ---- ---- ---- ----", MetadataFlags.UnknownOfMethod);

        // The kind of code (two bits), Unmanaged, NoInlining; ForwardRef, Synchronized, NoOptimization, PreserveSig; AggressiveInlining, AggressiveOptimization, two without a name; InternalCall, Async.
        AssertKnown("---+ ++++ ++-- -+-- ---- ---- ---- ----", i => MetadataFlags.UnknownOfImplementation(i, false, false, true));
        AssertKnown("---+ ++++ ++-- ---- ---- ---- ---- ----", i => MetadataFlags.UnknownOfImplementation(i, false, false, false));
        AssertKnown("---+ +-++ ++-- -+-- ---- ---- ---- ----", i => MetadataFlags.UnknownOfImplementation(i, false, true, true));
        AssertKnown("---- ---- ---- ---- ---- ---- ---- ----", i => MetadataFlags.UnknownOfImplementation(i ^ 3, true, false, false));

        static void AssertKnown(string bits, Func<int, int> unknown)
        {
            var known = bits.Replace(" ", "", StringComparison.Ordinal);
            Assert.HasCount(32, known);
            for (var bit = 0; bit < 32; bit++)
            {
                Assert.AreEqual(known[bit] == '+' ? 0 : 1 << bit, unknown(1 << bit), $"bit {bit}");
            }
        }
    }

    [TestMethod]
    [DataRow(false, false, false, false, 0)]
    [DataRow(false, true, true, false, 0)]
    [DataRow(false, false, false, true, 0x400)]
    [DataRow(true, false, false, false, 0x10)]
    [DataRow(true, false, false, true, 0x10)]
    [DataRow(true, true, false, false, 0x8050)]
    [DataRow(true, true, true, true, 0x8050)]
    [DataRow(true, false, true, false, 0x110)]
    public void AFieldNobodyUsesCanHaveMoreFlags(bool isStatic, bool isConstant, bool hasData, bool ofEnum, int flags)
        => Assert.AreEqual(flags, MetadataFlags.MoreOfField(isStatic, isConstant, hasData, ofEnum));

    /// <summary>Some flags are numbers of several bits, and each of these has a meaning alone. What the standard gives none is the whole number.</summary>
    [TestMethod]
    public void ValueOfSeveralBitsWithoutAMeaningIsUnknown()
    {
        for (var access = 0; access <= 7; access++)
        {
            Assert.AreEqual(0, MetadataFlags.UnknownOfType(0x100100 | access), "Every visibility has a meaning.");
            Assert.AreEqual(access == 7 ? 7 : 0, MetadataFlags.UnknownOfField(0x20 | access));
            Assert.AreEqual(access == 7 ? 7 : 0, MetadataFlags.UnknownOfMethod(0x90 | access));
        }

        Assert.AreEqual(0x30000, MetadataFlags.UnknownOfType(0x130109), "CustomFormatClass");
        // Next to unknown bits only those are named.
        Assert.AreEqual(0x40010, MetadataFlags.UnknownOfType(0x170119));
        Assert.AreEqual(0x4010, MetadataFlags.UnknownOfField(0x4037));
        Assert.AreEqual(0x4000, MetadataFlags.UnknownOfMethod(0x4097));
    }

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

    [TestMethod]
    public void NumberTypesOfTheContractAndTheDllAreTheSameWhereTheirNamesAre()
    {
        foreach (var number in Enum.GetValues<IrNumber>())
        {
            foreach (var shape in Enum.GetValues<ProgramShape>())
            {
                Assert.AreEqual(number.ToString() == shape.ToString(), RunDecisions.Fits(number, shape), $"{number} and {shape}");
            }

            Assert.AreEqual(number is IrNumber.Int32 or IrNumber.Int64, RunDecisions.IsCil(number), number.ToString());
        }

        Assert.IsFalse(RunDecisions.Fits((IrNumber)8, ProgramShape.UInt64), "A type without a name fits nothing.");
        Assert.IsTrue(RunDecisions.IsCil(null), "A truth value.");
    }

    [TestMethod]
    public void ReferencesArraysAndListsFitOnlyTheirOwnKind()
    {
        foreach (var shape in Enum.GetValues<ProgramShape>())
        {
            Assert.AreEqual(shape == ProgramShape.List, RunDecisions.Fits(true, true, shape, 0), shape.ToString());
            Assert.AreEqual(shape == ProgramShape.Array, RunDecisions.Fits(true, false, shape, 0), shape.ToString());
            Assert.AreEqual(shape == ProgramShape.Reference, RunDecisions.Fits(false, false, shape, 0x02000002), shape.ToString());
            Assert.IsFalse(RunDecisions.Fits(false, false, shape, 0), "A class outside the assembly: " + shape);
        }
    }

    [TestMethod]
    [DataRow(false, true, true, true)]
    [DataRow(true, false, true, true)]
    [DataRow(true, null, true, true, DisplayName = "the contract does not say which kind it is")]
    [DataRow(true, true, true, false)]
    [DataRow(false, false, true, false)]
    [DataRow(false, true, false, false, DisplayName = "no body")]
    public void AProofNeedsTheKindOfMethodTheContractNames(bool isStatic, bool? instance, bool hasBody, bool expected)
        => Assert.AreEqual(expected, RunDecisions.HasBodyToProve(isStatic, instance, hasBody));

    [TestMethod]
    [DataRow(true, true, 0, true)]
    [DataRow(false, true, 0, false)]
    [DataRow(true, false, 0, false, DisplayName = "kept from an earlier run")]
    [DataRow(true, null, 0, false)]
    [DataRow(true, true, 1, false)]
    [DataRow(true, true, null, false)]
    public void AReleaseRunCountsOnlyFreshGeneratedProofs(bool generated, bool? fresh, int? applicationFiles, bool expected)
        => Assert.AreEqual(expected, RunDecisions.IsFreshlyGenerated(generated, fresh, applicationFiles));

    // issue 196
    [TestMethod]
    [DataRow("", "a b c d", DisplayName = "no times")]
    [DataRow("a=5 b=9 c=1 d=7", "b d a c", DisplayName = "all times")]
    [DataRow("a=5 c=8", "b d c a", DisplayName = "some times")]
    [DataRow("a=5 b=5 c=6 d=5", "c a b d", DisplayName = "equal times")]
    [DataRow("a=0 b=0 c=0 d=1", "d a b c", DisplayName = "a time of zero is known")]
    public void LongestRuleIsHandedOutFirstAndAnUnknownOneBeforeIt(string known, string expected)
    {
        var durations = known.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(k => k.Split('=')).ToDictionary(k => k[0], k => long.Parse(k[1], CultureInfo.InvariantCulture));
        Assert.AreEqual(expected, string.Join(' ', RunDecisions.Order(["a", "b", "c", "d"], durations)));
        Assert.AreEqual("a", string.Join(' ', RunDecisions.Order(["a"], durations)), "A run about one rule hands out no other.");
    }
}
