namespace Selvage.Tests;

/// <summary>The tool that runs the C# code of the tests of Roslyn through the extractor (<c>eng/roslyn</c>, docs/quality/compiler-update.md).</summary>
[TestClass]
public sealed class ShapesTests
{
    [TestMethod]
    public void ProgramsOfTestsWithExpectedIlAreFound()
    {
        const string file = """
            class Tests
            {
                void Checked()
                {
                    var first = "class A { }";
                    var second = @"static class B { static int M() => 1; }";
                    verifier.VerifyIL("B.M", "{ ret }");
                }
                void Unchecked() { var code = "class C { }"; }
            }
            """;
        CollectionAssert.AreEqual(new[] { ("Checked", 0, "class A { }"), ("Checked", 1, "static class B { static int M() => 1; }") }, Selvage.Shapes.Shapes.Programs(file).ToArray());
    }

    [TestMethod]
    public void EveryMethodIsAcceptedOrHasItsReason()
    {
        var lines = Selvage.Shapes.Shapes.Methods("public static class A { public static int M(int a) => a; public static int L(int a) { while (a > 0) a--; return a; } public static double D(double a) => a; }")!;
        Assert.HasCount(3, lines);
        Assert.AreEqual("A::M#1\taccepted", lines[0]);
        StringAssert.Contains(lines[1], "contains a loop");
        StringAssert.StartsWith(lines[2], "A::D#3\t");
        Assert.DoesNotContain("accepted", lines[2]);
    }

    [TestMethod]
    public void CodeThatDoesNotCompileAloneIsLeftOut() => Assert.IsNull(Selvage.Shapes.Shapes.Methods("class A { Missing M() => null; }"));
}
