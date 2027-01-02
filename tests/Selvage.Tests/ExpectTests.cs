namespace Selvage.Tests;

/// <summary>What <see cref="Expect"/> lets pass and what it shows.</summary>
// issue 526
[TestClass]
public sealed class ExpectTests
{
    private const string Looping = "public static class T { public static int M(int a) { var s = 0; for (var i = 0; i < a; i++) s += i; return s; } }";
    private const string Loop = "T::M contains a loop";

    [TestMethod]
    public void ARefusalNeedsTheReasonTheTestNames()
    {
        Expect.Refused("no body", "T::S has no body.");

        Assert.Contains("T::S has no body.", Assert.ThrowsExactly<AssertFailedException>(() => Expect.Refused("static constructor", "T::S has no body.")).Message);
        Assert.Contains("It is accepted.", Assert.ThrowsExactly<AssertFailedException>(() => Expect.Refused("no body", null)).Message);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    public void AReasonThatEveryRefusalContainsIsNone(string reason)
        => Assert.ThrowsExactly<ArgumentException>(() => Expect.Refused(reason, "T::S has no body."));

    [TestMethod]
    public void AcceptanceShowsTheRefusalAndTheCase()
    {
        Expect.Accepted(null);
        Expect.Accepted(null, "Release");

        Assert.Contains("T::S has no body.", Assert.ThrowsExactly<AssertFailedException>(() => Expect.Accepted("T::S has no body.")).Message);
        Assert.Contains("Release T::S has no body.", Assert.ThrowsExactly<AssertFailedException>(() => Expect.Accepted("T::S has no body.", "Release")).Message);
    }

    [TestMethod]
    public void ARowWithoutAReasonIsAccepted()
    {
        Expect.Answer(null, null);
        Expect.Answer("no body", "T::S has no body.");

        Assert.ThrowsExactly<AssertFailedException>(() => Expect.Answer(null, "T::S has no body."));
        Assert.ThrowsExactly<AssertFailedException>(() => Expect.Answer("no body", null));
    }

    [TestMethod]
    public void AMethodWithALoopHasAnImageAndIsNotCovered()
    {
        var loop = Extract(Looping);
        Assert.AreSame(loop.Image, Expect.Image(loop));
        Assert.Contains(Loop, Assert.ThrowsExactly<AssertFailedException>(() => Expect.Covered(loop)).Message);

        var covered = Extract("public static class T { public static int M(int a) => a; }");
        Assert.AreSame(covered.Image, Expect.Covered(covered));

        var refused = Extract("public static class T { [System.Runtime.InteropServices.DllImport(\"x\")] public static extern int M(int a); }");
        Assert.Contains("T::M has no body.", Assert.ThrowsExactly<AssertFailedException>(() => Expect.Image(refused)).Message);
        Assert.Contains("T::M has no body.", Assert.ThrowsExactly<AssertFailedException>(() => Expect.Covered(refused)).Message);
    }

    private static ProgramExtraction Extract(string source) => ProgramExtractor.Extract(TestAssemblies.Compile("Expected", source), 0x06000001, []);
}
