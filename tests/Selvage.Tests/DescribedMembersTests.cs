namespace Selvage.Tests;

/// <summary>What the bodies for members of .NET have in common: the header, the decoding and the numbers of the exceptions they throw.</summary>
[TestClass]
public sealed class DescribedMembersTests
{
    /// <summary>A method that only returns, filled up with <c>nop</c>.</summary>
    private static byte[] Il(int length) => [.. Enumerable.Repeat((byte)0x00, length - 1), 0x2A];

    // issue 496
    [TestMethod]
    [DataRow(1, "06")]
    [DataRow(63, "FE")]
    [DataRow(64, "133008004000000000000000")]
    [DataRow(300, "133008002C01000000000000")]
    public void ABodyUpTo63BytesHasTheShortHeaderAndALongerOneTheLongHeader(int length, string header)
    {
        var (body, code) = DescribedCode.Of("T::M", Il(length));
        Assert.AreEqual(header + Convert.ToHexString(Il(length)), Convert.ToHexString(body));
        Assert.HasCount(length, code.Instructions);
        Assert.AreEqual(8, code.MaxStack);
    }

    // issue 496
    [TestMethod]
    [DataRow(1)]
    [DataRow(70)]
    public void ABodyThatCannotBeDecodedNamesTheMethodAndTheReason(int length)
    {
        var wrong = Assert.ThrowsExactly<InvalidOperationException>(() => DescribedCode.Of("System.Math::Max", [0xFF, .. Il(length)]));
        Assert.AreEqual("The described method System.Math::Max cannot be decoded. The opcode 0xFF at IL offset 0 is outside the profile.", wrong.Message);
    }

    /// <summary>The numbers stand in proofs. <c>ArgumentNullException</c> has two.</summary>
    // issue 496
    [TestMethod]
    public void EveryExceptionOfADescribedMethodHasItsNumberOnce()
    {
        CollectionAssert.AreEqual(new[]
        {
            (0x7C000001, "System.InvalidOperationException::.ctor", "invalidOperation"),
            (0x7C000002, "System.IndexOutOfRangeException::.ctor", "indexOutOfRange"),
            (0x7C000003, "System.ArgumentNullException::.ctor", "argumentNull"),
            (0x7C000004, "System.ArgumentException::.ctor", "argument"),
            (0x7C000005, "System.NullReferenceException::.ctor", "nullReference"),
            (0x7C000006, "System.ArgumentNullException::.ctor", "argumentNull"),
            (0x7C000007, "System.Collections.Generic.KeyNotFoundException::.ctor", "other"),
        }, DescribedExceptions.All.Select(e => (e.Token, e.Name, e.Exception)).ToArray());
        Assert.IsTrue(DescribedExceptions.All.All(e => e is { Kind: ExternalKind.Exception, Parameters.Count: 0, Returns: null }));
    }
}
