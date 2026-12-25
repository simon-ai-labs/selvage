namespace Selvage.E2E.Tests;

/// <summary>Rules about an enum that another project of the solution declares. Its values are part of the statement, so its DLL is part of the evidence.</summary>
[TestClass]
public sealed class ForeignEnumTests
{
    private const string Domain = "namespace Domain; public enum Outcome { Ok = 0, Missing = 1, Refused = 5 }";

    private static string Mapping(string last) => $$"""
        using Selvage;
        using Domain;

        namespace Api;

        public static class Mapping
        {
            [Verify]
            public static int Status(Outcome outcome)
            {
                Spec.Ensures((int r) => r == (outcome == Outcome.Ok ? 200 : outcome == Outcome.Missing ? 404 : 409));

                return outcome switch { Outcome.Ok => 200, Outcome.Missing => 404, _ => {{last}} };
            }
        }
        """;

    private static (Fixture Api, Fixture Domain) Create(string last, string platform = "AnyCPU")
    {
        var domain = Fixture.Create("Domain", Domain);
        var api = Fixture.Create("Api", Mapping(last));
        File.WriteAllText(api.ProjectPath, File.ReadAllText(api.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{domain.ProjectPath}\" />", StringComparison.Ordinal));
        foreach (var fixture in new[] { api, domain })
        {
            BuildTests.AddProperties(fixture, $"<PlatformTarget>{platform}</PlatformTarget>");
        }

        return (api, domain);
    }

    [TestMethod]
    public async Task RuleIsProvenAndBoundToTheBytesOfTheOtherDll()
    {
        var (api, _) = Create("409");
        var outDir = api.NewOut();
        var run = await api.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(0, (await api.RunAsync("check", outDir)).ExitCode);

        // The neighbour is another file now, the verified DLL is the same.
        var neighbour = Path.Combine(Path.GetDirectoryName(api.AssemblyPath)!, "Domain.dll");
        File.WriteAllBytes(neighbour, [.. File.ReadAllBytes(neighbour), 0]);
        var swapped = await api.RunAsync("check", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, swapped.ExitCode, swapped.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.SubjectMismatch, rule.Code, rule.Reason);
        StringAssert.Contains(rule.Reason, "Domain.dll");
    }

    /// <summary>Both DLLs are built for the architecture this machine does not have. The type of the parameter comes from the second one (ADR-39).</summary>
    [TestMethod]
    [DataRow("409", true)]
    [DataRow("200", false)]
    public async Task EnumOfADllForTheOtherArchitectureIsSearched(string last, bool correct)
    {
        var (api, _) = Create(last, BuildTests.Architectures.Other);
        var outDir = api.NewOut();
        var run = await api.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(correct ? ExitCodes.Fulfilled : ExitCodes.Refuted, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.AreEqual(1, result.Notes.Count(n => n == $"The search ran the IL of Api.dll on {BuildTests.Architectures.Own}; the DLL is built for {BuildTests.Architectures.Other}."), string.Join('\n', result.Notes));
        if (!correct)
        {
            StringAssert.Contains(run.Out, "the DLL returns 200. Violated: (int r) => r == (outcome == Outcome.Ok");
        }
    }

    [TestMethod]
    public async Task WrongMappingIsRefutedWithAValueOfTheEnum()
    {
        var (api, _) = Create("200");
        var run = await api.RunAsync("verify", api.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "the DLL returns 200. Violated: (int r) => r == (outcome == Outcome.Ok");
    }
}
