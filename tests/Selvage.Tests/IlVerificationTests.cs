namespace Selvage.Tests;

/// <summary>
/// The IL tests of ILVerify against the extractor and its path check. ILVerify asks whether code is type-safe, which is more than the
/// runtime asks. So a method called invalid has to be refused, or it stands here with the reason why it may be accepted.
/// <c>ProgramModelTests</c> runs every accepted one on the runtime and in the model.
/// </summary>
[TestClass]
public sealed class IlVerificationTests
{
    /// <summary>Not type-safe, but the runtime does what the model says, or the model gets stuck, or there is no call.</summary>
    private static readonly string[] Accepted =
    [
        // The runtime checks the access to the member, not to the types in its signature, and not through which class a protected member is reached.
        "AccessTests/Call.PrivateClassParamExtern_Invalid_MethodAccess",
        "AccessTests/Call.PrivateReturnTypeExtern_Invalid_MethodAccess",
        "AccessTests/Load.FamFieldOfBaseWithBaseInstance_Invalid_FieldAccess",
        "AccessTests/Call.FamMethodOfBaseWithBaseInstance_Invalid_MethodAccess",
        // A call without virtual dispatch of a method that is virtual: it runs exactly the named one.
        "CallTests/Call.ExternBaseMethod_Invalid_ThisMismatch_Validation_Valid",
        // A reference in a place of another class. An access to a field the object does not have gets stuck in the model.
        "BranchingTests/Branching.UnequalStackMergeArrays_Invalid_StackUnexpected",
        "DelegateTests/DelegateAssignmentParameter_Invalid_StackUnexpected",
        "DelegateTests/DelegateAssignment_Invalid_StackUnexpected",
        "DelegateTests/AssignByteFuncToIntFunc_Invalid_StackUnexpected",
        "DelegateTests/AssignByteActionToIntAction_Invalid_StackUnexpected",
        "DelegateTests/AssignByteActionToByteEnumAction_Invalid_StackUnexpected",
        // The signature names Func`2 with one type argument. The runtime cannot load it, so there is no call the rule could be wrong about.
        "DelegateTests/AssignIntFuncToByteFunc_Invalid_StackUnexpected",
        // Any object can be thrown; the runtime wraps it.
        "ExceptionRegionTests/Throw.NonExceptionDerivedType_Invalid_ThrowOrCatchOnlyExceptionType",
        // A catch for System.Object: in the runtime and in the model it catches every exception.
        "ExceptionRegionTests/Catch.NonExceptionDerivedType_Invalid_ThrowOrCatchOnlyExceptionType",
        "ThisStateTests/special.ThrowThisUninit..ctor_Invalid_UninitStack.ThrowOrCatchOnlyExceptionType",
        // The runtime stores to a readonly field of an object like to any other (A14). It does not load these three, because of another
        // type in the file; a method of its own with such a store ran.
        "FieldTests/Stfld.InitonlyFieldOutsideCtor_Invalid_InitOnly",
        "FieldTests/special.StoreInitonlyFieldOtherType..ctor_Invalid_InitOnly",
        "FieldTests/special.StoreInitonlyFieldOtherInstance..ctor_Invalid_InitOnly",
        // The runtime needs no fixed order of instructions to make a delegate.
        "FtnTests/LdFtn.NopInDelegatePattern_Invalid_DelegatePattern",
        "FtnTests/LdFtn.BranchIntoDelegatePattern_Invalid_DelegatePattern",
        // The delegate and its method have different signatures, or the method can be overridden. In the model a call through it gets stuck.
        "FtnTests/LdFtn.DelegateMissingArgument_Invalid_DelegateCtor",
        "FtnTests/LdFtn.DelegateWrongReturnType_Invalid_DelegateCtor",
        "FtnTests/LdFtn.VirtualMethodNonThisPtr_Invalid_LdftnNonFinalVirtual",
        "FtnTests/StringFuncFromObjectMethod_Invalid_DelegateCtor",
        "FtnTests/ByteFuncFromIntMethod_Invalid_DelegateCtor",
        "FtnTests/IntFuncFromByteMethod_Invalid_DelegateCtor",
        "FtnTests/IntActionFromByteMethod_Invalid_DelegateCtor",
        "FtnTests/ByteActionFromByteEnum_Invalid_DelegateCtor",
        // A modifier of the result that names no class. The runtime ignores an optional one.
        "MalformedTypeSpecTests/CustomModifierTypeSpecReturn_Invalid_BadTypeSpec",
        // A constructor that does not call the one of the base class.
        "ReturnTests/special.ReturnBeforeBaseCtor..ctor_Invalid_ThisUninitReturn",
    ];

    private static readonly List<(IlCase Case, ProgramExtraction Extraction)> All = IlVerification.Read(Repo.Root).Select(c => (c, ProgramExtractor.Extract(c.Assembly, c.Token, []))).ToList();

    [TestMethod]
    public void EveryMethodCalledInvalidIsRefusedOrStandsInTheListWithAReason()
    {
        var accepted = All.Where(a => !a.Case.IsValid && a.Extraction.Image is not null).Select(a => a.Case.ToString()).Distinct(StringComparer.Ordinal).ToList();

        CollectionAssert.AreEquivalent(Accepted, accepted, "Accepted without a reason: " + string.Join(", ", accepted.Except(Accepted)) + "; refused by now: " + string.Join(", ", Accepted.Except(accepted)));
    }

    /// <summary>Otherwise an extractor that refuses everything would pass.</summary>
    [TestMethod]
    public void NoMethodCalledValidHasAnInvalidPathOrNoAccess()
    {
        var valid = All.Where(a => a.Case.IsValid).ToList();

        Assert.IsEmpty(valid.Where(a => a.Extraction.Rejected is not null && !IsAboutTypesOutsideTheProfile(a.Extraction)).Select(a => $"{a.Case}: {a.Extraction.Unsupported}"));
        Assert.IsEmpty(valid.Where(a => a.Extraction.Unsupported is { } reason && (reason.Contains("has no access", StringComparison.Ordinal) || reason.Contains("not valid code", StringComparison.Ordinal))).Select(a => $"{a.Case}: {a.Extraction.Unsupported}"));
        Assert.Contains(a => a.Extraction.Image is not null, valid);
        Assert.Contains(a => !a.Case.IsValid && a.Extraction.Rejected is not null, All);
    }

    /// <summary>The path check uses the same words for a value of the wrong type and for one of a type it does not know.</summary>
    private static bool IsAboutTypesOutsideTheProfile(ProgramExtraction extraction)
        => extraction.Unsupported!.Contains("or one of a type outside the profile", StringComparison.Ordinal) || extraction.Unsupported.Contains("which is not part of the assembly", StringComparison.Ordinal) || extraction.Unsupported.Contains("uses a string", StringComparison.Ordinal);
}
