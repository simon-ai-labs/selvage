namespace Selvage.E2E.Tests;

/// <summary>A command that builds a project and cannot write where the user wants it: one line with the place and the reason, and no stack trace. None of these runs comes to Lean.</summary>
// issue 490
[TestClass]
public sealed class UnusablePathTests
{
    private static readonly Lazy<Fixture> Ledger = new(() => Fixture.Create("Unusable", Sources.Ledger()));

    /// <summary>A place below a file, where nothing can be written.</summary>
    private static string BelowAFile(string name)
    {
        var file = Path.Combine(E2E.NewDirectory("unusable"), "afile");
        File.WriteAllText(file, "");
        return Path.Combine(file, name);
    }

    private static void AssertRefused(CliResult run, string path)
    {
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Error, $"Error: {Codes.ToolFailure}: '{path}", run.ToString());
        StringAssert.Contains(run.Error, " cannot be used: ");
        Assert.DoesNotContain("   at ", run.Error);
    }

    [TestMethod]
    [DataRow("verify")]
    [DataRow("check")]
    public async Task TheDirectoryOfTheEvidenceIsNamed(string command)
    {
        var output = BelowAFile("out");
        AssertRefused(await Ledger.Value.RunAsync(command, output), output);
    }

    /// <summary>The approval cannot be written, so nothing is built before that is said.</summary>
    [TestMethod]
    public async Task ApproveSaysBeforeTheBuildThatTheDirectoryIsMissing()
    {
        var fixture = Fixture.Create("UnusableApproval", Sources.Ledger());
        var required = Path.Combine(E2E.NewDirectory("unusable"), "none", "req.json");
        AssertRefused(await fixture.RunAsync("approve", fixture.NewOut(), "--required", required), required);
        Assert.IsFalse(Directory.Exists(Path.Combine(Path.GetDirectoryName(fixture.ProjectPath)!, "bin")));
    }

    [TestMethod]
    public async Task ADirectoryInPlaceOfTheCatalogIsNamed()
    {
        var output = E2E.NewDirectory("unusable");
        AssertRefused(await Cli.RunAsync("catalog", "--project", Ledger.Value.ProjectPath, "--out", output), output);
    }

    /// <summary>A reader of JSON gets one document in any case.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TheFileOfTheContractsIsNamed(bool json)
    {
        var output = BelowAFile("x.json");
        var run = await Cli.RunAsync(["bind", "--contracts", Ledger.Value.ProjectPath, "--out", output, .. json ? new[] { "--format", "json" } : []]);
        if (!json)
        {
            AssertRefused(run, output);
            return;
        }

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var answer = JsonNode.Parse(run.Out)!;
        Assert.AreEqual(Codes.ToolFailure, answer["code"]!.GetValue<string>());
        StringAssert.StartsWith(answer["problem"]!.GetValue<string>(), $"'{output}' cannot be used: ");
    }
}
