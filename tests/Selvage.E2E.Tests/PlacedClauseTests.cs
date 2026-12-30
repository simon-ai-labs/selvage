namespace Selvage.E2E.Tests;

/// <summary>Rules at places that no other file can name (issue 145): a clause is read where it is written, and the proof and the run of the DLL find the method by its metadata.</summary>
[TestClass]
public sealed class PlacedClauseTests
{
    // issue 145
    [TestMethod]
    public async Task PrivateMethodsClassesAndTypesAreProvenAndRefuted()
    {
        var fixture = Fixture.Create("Placed", """
            using Selvage;

            namespace Placed;

            public static class Rules
            {
                private const short Step = 1;
                private enum Level { Low, High = 5 }

                [Verify] private static int Hidden(int x) { Spec.Ensures((int r) => r == x); return x; }

                [Verify] private static int Broken(int x) { Spec.Ensures((int r) => r == x); return x == 77 ? 0 : x; }

                [Verify] public static int Cast(int x) { Spec.Ensures((int r) => r == ((Level)x == Level.High ? 1 : 0)); return x == 5 ? 1 : 0; }

                [Verify] public static uint Less(uint x) { Spec.Requires(x >= 1); Spec.Ensures((uint r) => r - Step >= 0); return x; }

                [Verify] public static uint Wrong(uint x) { Spec.Ensures((uint r) => r - Step >= 0); return x; }

                private static class Inner
                {
                    [Verify] public static int Nested(int x) { Spec.Ensures((int r) => r == x); return x; }
                }

                public static int Use(int x) => Hidden(x) + Broken(x) + Inner.Nested(x) + FileOnly.InFile(x);
            }

            file static class FileOnly
            {
                [Verify] internal static int InFile(int x) { Spec.Ensures((int r) => r == x); return x; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        var results = E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal);
        foreach (var name in new[] { "Hidden", "Cast", "Less", "Nested", "InFile" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        Assert.AreEqual(ResultStatus.Refuted, results["Broken"].Status, run.ToString());
        StringAssert.Contains(results["Broken"].Reason, "Input (77)");
        Assert.AreEqual(ResultStatus.Refuted, results["Wrong"].Status, run.ToString());
        StringAssert.Contains(results["Wrong"].Reason, "Input (0)");
    }
}
