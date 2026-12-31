namespace Selvage.Tests;

[TestClass]
public sealed class BuildPolicyTests
{
    [TestMethod]
    public void NearestFileReplacesAllSettings()
    {
        using var root = new TempDirectory();
        var project = Directory.CreateDirectory(Path.Join(root.Path, "app")).FullName;
        Assert.IsFalse(BuildPolicy.Read(project).Debug);
        File.WriteAllText(Path.Join(root.Path, "selvage.config"), """{"debug":"warning","publish":"warning"}""");
        var inherited = BuildPolicy.Read(project);
        Assert.IsTrue(inherited.Debug && inherited.Publish && !inherited.Release);
        File.WriteAllText(Path.Join(project, "selvage.config"), """{"release":"warning","publish":"error"}""");
        var local = BuildPolicy.Read(project);
        Assert.IsTrue(local.Release && !local.Debug && !local.Publish);
    }

    [TestMethod]
    [DataRow("{")]
    [DataRow("[]")]
    [DataRow("""{"Debug":"warning"}""")]
    [DataRow("""{"debug":"warnig"}""")]
    [DataRow("""{"publish":true}""")]
    [DataRow("""{"debug":"warning","debug":"error"}""")]
    [DataRow("""{"liveVerification":"false"}""")]
    [DataRow("""{"liveVerification":null}""")]
    [DataRow("""{"LiveVerification":true}""")]
    public void InvalidFileStopsBuild(string json)
    {
        using var root = new TempDirectory();
        File.WriteAllText(Path.Join(root.Path, "selvage.config"), json);
        StringAssert.Contains(Assert.ThrowsExactly<JsonException>(() => BuildPolicy.Read(root.Path)).Message, "selvage.config");
    }

    [TestMethod]
    [DataRow(ResultStatus.Refuted, Codes.Refuted)]
    [DataRow(ResultStatus.Refuted, Codes.ExampleViolated)]
    [DataRow(ResultStatus.Unsupported, Codes.UnsupportedExtraction)]
    [DataRow(ResultStatus.Unknown, Codes.ProofOpen)]
    [DataRow(ResultStatus.Unknown, Codes.ProofResourceLimit)]
    [DataRow(ResultStatus.Unknown, Codes.ClassRuleOpen)]
    public void OnlyCompletedRuleOutcomesCanWarn(ResultStatus status, string code)
    {
        var rule = new RuleResult { Status = status, Code = code, Run = "this", Subject = new() };
        var result = new ResultDocument { Results = [rule, rule with { Status = ResultStatus.Proven }] };
        Assert.IsTrue(BuildPolicy.CanWarn(result, "this"));
        Assert.IsFalse(BuildPolicy.CanWarn(result, "other"));
        Assert.IsFalse(BuildPolicy.CanWarn(result with { Problems = ["missing evidence"] }, "this"));
        Assert.IsFalse(BuildPolicy.CanWarn(result with { Results = [rule with { Subject = null }] }, "this"));
        Assert.IsFalse(BuildPolicy.CanWarn(result with { Results = [rule, rule with { Status = ResultStatus.Error, Code = Codes.ToolFailure }] }, "this"));
        Assert.IsFalse(BuildPolicy.CanWarn(result with { Results = [rule with { Code = Codes.SubjectMismatch }] }, "this"));
    }

    /// <summary>Only the value false switches the verification of edits off, and it changes nothing about a build (issue 373).</summary>
    [TestMethod]
    [DataRow(null, true)]
    [DataRow("{}", true)]
    [DataRow("""{"liveVerification":true}""", true)]
    [DataRow("""{"liveVerification":false}""", false)]
    [DataRow("""{"liveVerification":false,"debug":"warning"}""", false)]
    public void EditsAreVerifiedUnlessTheFileSaysFalse(string? json, bool live)
    {
        using var root = new TempDirectory();
        var project = Directory.CreateDirectory(Path.Join(root.Path, "app")).FullName;
        if (json is not null)
        {
            File.WriteAllText(Path.Join(root.Path, "selvage.config"), json);
            Assert.AreEqual(Path.Join(root.Path, "selvage.config"), BuildPolicy.Nearest(project));
        }

        var policy = BuildPolicy.Read(project);
        Assert.AreEqual((live, json?.Contains("debug", StringComparison.Ordinal) == true, false, false), (policy.Live, policy.Debug, policy.Release, policy.Publish));

        // The nearest file replaces the one above it, as for the other settings.
        File.WriteAllText(Path.Join(project, "selvage.config"), "{}");
        Assert.IsTrue(BuildPolicy.Read(project).Live);
        Assert.AreEqual(Path.Join(project, "selvage.config"), BuildPolicy.Nearest(project));
    }
}
