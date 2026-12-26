namespace Selvage.Tests;

/// <summary>
/// The receipt permits a delivery without a build. Which one a decision may leave behind is decided here without Lean; that a check keeps
/// the one of a proven build is shown by the end-to-end tests.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ReceiptTests
{
    private const string ProfileName = "net11-release";

    private TempDirectory _directory = null!;

    [TestInitialize]
    public void WriteProject()
    {
        _directory = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(_directory.Path, "proofs"));
        Directory.CreateDirectory(Path.Combine(_directory.Path, "out", ProfileName));
        File.WriteAllText(Path.Combine(_directory.Path, "Rules.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup>
                <Reference Include="Selvage.Contracts">
                  <HintPath>{System.Security.SecurityElement.Escape(typeof(Selvage.VerifyAttribute).Assembly.Location)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_directory.Path, "Rules.cs"), """
            using Selvage;

            public static class Target
            {
                [Verify]
                public static int Same(int value)
                {
                    Spec.Ensures((int result) => result == value);
                    return value;
                }
            }
            """);
        File.WriteAllText(Receipt, "r0 net11-release Rules " + new string('0', 64) + "\n");
        File.WriteAllText(Decision, "{}");
    }

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private string Receipt => Path.Combine(_directory.Path, "out", ProfileName, VerifyPipeline.ReceiptFile);

    private string Decision => Path.Combine(_directory.Path, "out", ProfileName, "result.json");

    private async Task<int> CheckAsync(string? lockFile = null, string profile = ProfileName, CancellationToken ct = default)
    {
        using var state = new ProcessState();
        return await VerifyPipeline.DecideAsync(new VerifyOptions
        {
            Projects = [Path.Combine(_directory.Path, "Rules.csproj")],
            LockPath = lockFile ?? Path.Combine(Repo.Root, "eng", "toolchain.lock.json"),
            Profile = profile,
            ProofRoot = Path.Combine(_directory.Path, "proofs"),
            Library = Path.Combine(_directory.Path, "none"),
            OutDir = Path.Combine(_directory.Path, "out"),
            RunId = "later",
            Out = TextWriter.Null,
        }, ct);
    }

    [TestMethod]
    public async Task CheckThatRefusesTakesTheReceiptAway()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync());

        var result = EvidenceJson.Read<ResultDocument>(File.ReadAllText(Decision));
        Assert.IsFalse(result.Released);
        Assert.AreEqual(Codes.MissingResult, result.Results.Single().Code, "It was decided: there is no evidence.");
        Assert.AreEqual("later", result.Run, "The result names the check that decided, also where no rule has a run.");
        Assert.IsNull(result.Results.Single().Run);
        Assert.IsFalse(File.Exists(Receipt));
    }

    [TestMethod]
    public async Task CheckThatCannotDecideTakesTheReceiptAway()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync(lockFile: Path.Combine(_directory.Path, "gone.json")));

        Assert.IsFalse(File.Exists(Decision));
        Assert.IsFalse(File.Exists(Receipt));
    }

    [TestMethod]
    public async Task CancelledCheckTakesTheReceiptAway()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() => CheckAsync(ct: new CancellationToken(canceled: true)));

        Assert.IsFalse(File.Exists(Decision));
        Assert.IsFalse(File.Exists(Receipt));
    }

    /// <summary>The neighbouring case: a profile that is refused names no directory, so nothing is touched.</summary>
    [TestMethod]
    public async Task CheckOfAnUnknownProfileChangesNothing()
    {
        Assert.AreEqual(ExitCodes.TechnicalError, await CheckAsync(profile: "net9-debug"));

        Assert.IsTrue(File.Exists(Decision));
        Assert.IsTrue(File.Exists(Receipt));
    }

    [TestMethod]
    public void ReceiptNamesTheRunTheProfileAndEveryDllOnce()
    {
        var result = Evaluate([EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02")]);

        Assert.IsTrue(result.Released);
        CollectionAssert.AreEqual(new[] { $"r0 p Invoice {result.Results[0].Subject!.AssemblySha256}" }, VerifyPipeline.Receipt(result, "r0"));
    }

    [TestMethod]
    public void NoReceiptForAnotherRunForProofsOfTwoRunsOrForARefusal()
    {
        var proven = Evaluate([EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02")]);
        var mixed = Evaluate([EvaluatorTests.Bundle("I01"), EvaluatorTests.Bundle("I02", change: e => e with { Run = "r1" })]);
        var refused = Evaluate([EvaluatorTests.Bundle("I01")]);

        Assert.IsTrue(proven.Released && mixed.Released);
        Assert.IsNull(VerifyPipeline.Receipt(proven, "r1"));
        Assert.IsNull(VerifyPipeline.Receipt(mixed, "r0"));
        Assert.IsNull(VerifyPipeline.Receipt(mixed, "r1"));
        Assert.IsFalse(refused.Released);
        Assert.IsNull(VerifyPipeline.Receipt(refused, "r0"));
    }

    private static ResultDocument Evaluate(IReadOnlyList<EvidenceBundle> bundles)
        => ReleaseEvaluator.Evaluate(EvaluatorTests.Catalog("I01", "I02"), "p", EvaluatorTests.Expectations(ids: ["I01", "I02"]), bundles, VerifyPipeline.DecodeRaw);
}
