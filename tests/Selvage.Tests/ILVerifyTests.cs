using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Selvage.Backend.Lean;

namespace Selvage.Tests;

/// <summary>
/// The tests of ILVerify, the verifier of dotnet/runtime, as judge of what is refused before a proof: no method it calls wrong gets through
/// (issue 53). The assemblies come from <c>eng/ilverify/import.py</c>.
/// </summary>
[TestClass]
public sealed class ILVerifyTests
{
    private static IEnumerable<(string Name, bool Valid, ProgramExtraction Extraction)> Methods()
    {
        foreach (var line in File.ReadLines(Path.Combine(Repo.Root, "tests", "Selvage.Tests", "ILVerify.tsv")).Where(l => l[0] != '#'))
        {
            var parts = line.Split('\t');
            using var packed = new ZLibStream(new MemoryStream(Convert.FromBase64String(parts[1])), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            packed.CopyTo(plain);
            var image = plain.ToArray();
            using var pe = new PEReader(new MemoryStream(image, writable: false));
            var md = pe.GetMetadataReader();
            foreach (var handle in md.MethodDefinitions)
            {
                var name = md.GetString(md.GetMethodDefinition(handle).Name);
                var valid = name.EndsWith("_Valid", StringComparison.Ordinal);
                if (valid || name.Contains("_Invalid_", StringComparison.Ordinal))
                {
                    var method = Subject(md, handle, name);
                    if (md.GetMethodDefinition(method).RelativeVirtualAddress != 0)
                    {
                        yield return ($"{parts[0]}::{name}", valid, ProgramExtractor.Extract(image, MetadataTokens.GetToken(method), []));
                    }
                }
            }
        }
    }

    /// <summary>"special.Name..ctor_Valid" stands for the method ".ctor" of the same class with the same signature, as in TestDataLoader.cs of ILVerify.</summary>
    private static MethodDefinitionHandle Subject(MetadataReader md, MethodDefinitionHandle marker, string name)
    {
        var parts = name[..name.LastIndexOf(name.EndsWith("_Valid", StringComparison.Ordinal) ? "_Valid" : "_Invalid_", StringComparison.Ordinal)].Split('.', 3);
        if (parts[0] != "special" || parts.Length < 3)
        {
            return marker;
        }

        var definition = md.GetMethodDefinition(marker);
        var signature = md.GetBlobBytes(definition.Signature);
        return md.GetTypeDefinition(definition.GetDeclaringType()).GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == parts[2]
            && md.GetBlobBytes(md.GetMethodDefinition(m).Signature).AsSpan().SequenceEqual(signature));
    }

    /// <summary>
    /// ILVerify asks whether code is verifiable (ECMA-335 III.1.8), which is more than the runtime needs to run it. Unless it says otherwise, .NET 11.0.0
    /// runs these methods, and the model says what they do. Whoever adds a name here says why.
    /// </summary>
    private static readonly string[] NotVerifiable =
    [
        // The class of an object or a delegate on the stack; the model keeps the class with every object and gets no further where a member does not fit.
        "AccessTests::Call.FamMethodOfBaseWithBaseInstance_Invalid_MethodAccess",
        "AccessTests::Load.FamFieldOfBaseWithBaseInstance_Invalid_FieldAccess",
        "BranchingTests::Branching.UnequalStackMergeArrays_Invalid_StackUnexpected",
        "CallTests::Call.ExternBaseMethod_Invalid_ThisMismatch",
        "DelegateTests::AssignByteActionToByteEnumAction_Invalid_StackUnexpected",
        "DelegateTests::AssignByteActionToIntAction_Invalid_StackUnexpected",
        "DelegateTests::AssignByteFuncToIntFunc_Invalid_StackUnexpected",
        "DelegateTests::DelegateAssignmentParameter_Invalid_StackUnexpected",
        "DelegateTests::DelegateAssignment_Invalid_StackUnexpected",
        "FtnTests::ByteActionFromByteEnum_Invalid_DelegateCtor",
        "FtnTests::ByteFuncFromIntMethod_Invalid_DelegateCtor",
        "FtnTests::IntActionFromByteMethod_Invalid_DelegateCtor",
        "FtnTests::IntFuncFromByteMethod_Invalid_DelegateCtor",
        "FtnTests::LdFtn.DelegateMissingArgument_Invalid_DelegateCtor",
        "FtnTests::LdFtn.DelegateWrongReturnType_Invalid_DelegateCtor",
        "FtnTests::StringFuncFromObjectMethod_Invalid_DelegateCtor",
        // A type in a signature that the caller could not name; nothing is done with it.
        "AccessTests::Call.PrivateClassParamExtern_Invalid_MethodAccess",
        "AccessTests::Call.PrivateReturnTypeExtern_Invalid_MethodAccess",
        // The shape in which a compiler makes a delegate, not what the instructions do.
        "FtnTests::LdFtn.BranchIntoDelegatePattern_Invalid_DelegatePattern",
        "FtnTests::LdFtn.NopInDelegatePattern_Invalid_DelegatePattern",
        "FtnTests::LdFtn.VirtualMethodNonThisPtr_Invalid_LdftnNonFinalVirtual",
        // A field that is readonly for C#; the runtime stores to it, and the model reads what was stored.
        "FieldTests::Stfld.InitonlyFieldOutsideCtor_Invalid_InitOnly",
        "FieldTests::special.StoreInitonlyFieldOtherInstance..ctor_Invalid_InitOnly",
        "FieldTests::special.StoreInitonlyFieldOtherType..ctor_Invalid_InitOnly",
        // A constructor before it calls that of its base class; the object exists already.
        "ReturnTests::special.ReturnBeforeBaseCtor..ctor_Invalid_ThisUninitReturn",
        "ThisStateTests::special.StoreLocUninit..ctor_Invalid_StackUninit",
        "ThisStateTests::special.ThrowThisUninit..ctor_Invalid_UninitStack.ThrowOrCatchOnlyExceptionType",
        // What is thrown is no exception; it ends the method, and no rule can name it.
        "ExceptionRegionTests::Throw.NonExceptionDerivedType_Invalid_ThrowOrCatchOnlyExceptionType",
        // A type that does not load (Func`2 with one argument). Like a library that is missing it shows when the DLL is run, which every release needs.
        "DelegateTests::AssignIntFuncToByteFunc_Invalid_StackUnexpected",
        // A modifier in a signature, and a jump back with values on the stack.
        "BranchingTests::Branch.BackwardWithoutPredecessor_Invalid_BackwardBranch",
        "MalformedTypeSpecTests::CustomModifierTypeSpecReturn_Invalid_BadTypeSpec",
    ];

    [TestMethod]
    public void MethodThatIsWrongIsRefusedAndTheOthersAreNamed()
    {
        var wrong = Methods().Where(m => !m.Valid).ToList();
        Assert.HasCount(183, wrong);
        CollectionAssert.AreEqual(NotVerifiable.Order(StringComparer.Ordinal).ToList(), wrong.Where(m => m.Extraction.Unsupported is null).Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).ToList());
    }

    [TestMethod]
    public void NotEverythingIsRefused()
    {
        var right = Methods().Where(m => m.Valid).ToList();
        Assert.HasCount(164, right);
        Assert.AreEqual(48, right.Count(m => m.Extraction.Unsupported is null), "The others use what is outside the model, such as pointers or generic types.");
    }

    [TestMethod]
    [DataRow("NewobjTests::Newobj.AbstractMethod_Invalid_CtorSig.CtorExpected", "is no constructor of a class that has objects")]
    [DataRow("NewobjTests::Newobj.InstanceMethod_Invalid_CtorExpected", "is no constructor of a class that has objects")]
    [DataRow("AccessTests::Instantiate.PrivateNestedClass_Invalid_MethodAccess", "has no access to SimpleClass/PrivateNestedClass::.ctor")]
    [DataRow("AccessTests::Instantiate.FamilyNestedClass_Invalid_MethodAccess", "has no access to SimpleClass/FamilyNestedClass::.ctor")]
    [DataRow("AccessTests::Instantiate.PrivateNestedClassFromNested_Valid", null, DisplayName = "a nested class may use what is private to the one around it")]
    [DataRow("AccessTests::Instantiate.FamNestedClassFromDerived_Valid", null, DisplayName = "a derived class may use what is protected")]
    public void WhatTheRuntimeRefusesIsNamed(string method, string? reason)
    {
        var refused = Methods().Single(m => m.Name == method).Extraction.Unsupported;
        if (reason is null)
        {
            Assert.IsNull(refused);
            return;
        }

        StringAssert.Contains(refused, reason);
    }
}
