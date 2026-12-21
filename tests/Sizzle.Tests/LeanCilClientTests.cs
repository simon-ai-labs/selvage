using Sizzle.Backend.LeanCil;

namespace Sizzle.Tests;

/// <summary>
/// Every response of the verifier at the client (LS-16): missing, hanging, error code, unreadable and
/// valid output. The tool here is a script with prepared output (<see cref="FakeTool"/>);
/// a missing or failing tool must never appear as a success.
/// </summary>
[TestClass]
public sealed class LeanCilClientTests
{
    private const string VersionText = "leancil 0.1.0-dev\nLeanCIL revision: c0e6d185186c\nLean toolchain: leanprover/lean4:v4.35.0\n";
    private const string Signature = "System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)";

    private static string Identity(int schema = 3, string profile = "{ \"Name\": \"scalar\" }")
        => $$"""
            { "schema": {{schema}}, "assemblyIdentity": "Invoice, Version=1.0.0.0", "mvid": "35b9bf06-60b6-4bd5-afa0-097c9032789a",
              "assemblySha256": "{{new string('b', 64)}}", "entry": "{{Signature}}", "profile": {{profile}} }
            """;

    private static LeanCilClient Missing()
        => new("leancil-does-not-exist-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(5));

    [TestMethod]
    public async Task VersionIsReadFromTheToolOutput()
    {
        using var tool = new FakeTool().Prints(VersionText);
        var result = await tool.Client().VersionAsync();
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual(new LeanCilVersion("0.1.0-dev", "c0e6d185186c", "leanprover/lean4:v4.35.0"), result.Value);
        Assert.AreEqual("", result.Diagnostic);
        Assert.AreEqual("--version", tool.Arguments);
        Assert.AreEqual(tool.Executable, tool.Client().Executable);
    }

    [TestMethod]
    [DataRow("leancil 0.1.0\nLean toolchain: leanprover/lean4:v4.35.0\n", DisplayName = "revision missing")]
    [DataRow("LeanCIL revision: abc\nLean toolchain: leanprover/lean4:v4.35.0\n", DisplayName = "version missing")]
    [DataRow("leancil 0.1.0\nLeanCIL revision: abc\n", DisplayName = "toolchain missing")]
    [DataRow("", DisplayName = "empty output")]
    public async Task UnreadableVersionOutputIsAnInvalidReport(string output)
    {
        using var tool = new FakeTool().Prints(output);
        var result = await tool.Client().VersionAsync();
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.Contains(result.Diagnostic, "unknown format");
    }

    [TestMethod]
    public async Task FailingVersionCallReportsCodeAndFirstErrorLines()
    {
        using var tool = new FakeTool().Prints(VersionText).Complains("PROGRESS 1/2\nfirst\nsecond\nthird\nfourth\nfifth\n");
        var result = await tool.Client(exitCode: 3).VersionAsync();
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value, "Readable output does not turn an error code into a success.");
        Assert.AreEqual("leancil --version exited with code 3: first | second | third | fourth", result.Diagnostic);
        Assert.AreEqual(3, result.Process!.ExitCode);
    }

    [TestMethod]
    public async Task FailureWithoutErrorOutputQuotesStandardOutput()
    {
        using var tool = new FakeTool().Prints("only on standard output\n");
        var result = await tool.Client(exitCode: 1).CheckAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsFalse(result.Value);
        Assert.AreEqual("leancil check exited with code 1: only on standard output", result.Diagnostic);
    }

    [TestMethod]
    public async Task MissingToolIsNeverASuccessInAnyOperation()
    {
        var client = Missing();
        var directory = Path.GetTempPath();
        var calls = new (ToolOutcome Outcome, bool HasValue, string Diagnostic)[]
        {
            Flat(await client.VersionAsync()),
            Flat(await client.ListAsync("a.dll")),
            Flat(await client.ExtractAsync("a.dll", Signature, directory)),
            Flat(await client.WorkspaceAsync("a.dll", Signature, "P.lean", directory, null)),
            Flat(await client.VerifyAsync(directory, "P.lean", directory, "T.required", fresh: false, deepChecks: null)),
        };
        foreach (var call in calls)
        {
            Assert.AreEqual(ToolOutcome.NotFound, call.Outcome);
            Assert.IsFalse(call.HasValue);
            StringAssert.Contains(call.Diagnostic, "was not found");
            StringAssert.Contains(call.Diagnostic, "sizzle doctor");
        }

        var check = await client.CheckAsync(directory);
        Assert.AreEqual(ToolOutcome.NotFound, check.Outcome);
        Assert.IsFalse(check.Value);
        Assert.IsFalse(check.Process!.Started);

        static (ToolOutcome, bool, string) Flat<T>(ToolCall<T> call) where T : class => (call.Outcome, call.Value is not null, call.Diagnostic);
    }

    [TestMethod]
    public async Task HangingToolIsStoppedAndReportedAsTimeout()
    {
        using var tool = new FakeTool().Hangs().Prints("N.T::M()\n");
        var client = tool.Client(timeout: TimeSpan.FromMilliseconds(300));
        var list = await client.ListAsync("a.dll");
        Assert.AreEqual(ToolOutcome.TimedOut, list.Outcome);
        Assert.IsNull(list.Value);
        StringAssert.Contains(list.Diagnostic, "Timeout");
        StringAssert.Contains(list.Diagnostic, "leancil list");
        Assert.IsTrue(list.Process!.TimedOut);
        Assert.AreEqual(-1, list.Process.ExitCode);
        Assert.IsTrue(list.Process.Elapsed < TimeSpan.FromSeconds(30), "The process tree was not terminated.");

        var verify = await client.VerifyAsync(tool.Home, "P.lean", tool.Home, "T.required", fresh: false, deepChecks: null);
        Assert.AreEqual(ToolOutcome.TimedOut, verify.Outcome);
        Assert.IsNull(verify.Value);
    }

    [TestMethod]
    public async Task ListKeepsOnlySignatureLines()
    {
        using var tool = new FakeTool().Prints($"Methods of Invoice:\n  {Signature}  \n\nSystem.Void N.T::M()\n3 methods\n");
        var result = await tool.Client().ListAsync("Invoice.dll");
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        CollectionAssert.AreEqual(new[] { Signature, "System.Void N.T::M()" }, result.Value!.ToArray());
        Assert.AreEqual("list Invoice.dll", tool.Arguments);
    }

    [TestMethod]
    public async Task FailingListHasNoMethods()
    {
        using var tool = new FakeTool().Prints(Signature + "\n").Complains("error: not a managed assembly\n");
        var result = await tool.Client(exitCode: 2).ListAsync("Invoice.dll");
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value);
        Assert.AreEqual("leancil list exited with code 2: error: not a managed assembly", result.Diagnostic);
    }

    [TestMethod]
    public async Task ExtractReadsTheIdentityOfTheExtraction()
    {
        using var tool = new FakeTool();
        // The tool puts identity.json into the output directory; here it is already prepared there.
        File.WriteAllText(Path.Combine(tool.Home, "identity.json"), Identity());
        var result = await tool.Client().ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual(new ExtractionIdentity("Invoice, Version=1.0.0.0", "35b9bf06-60b6-4bd5-afa0-097c9032789a", new string('b', 64), Signature, "scalar"), result.Value);
        StringAssert.StartsWith(tool.Arguments, "extract Invoice.dll ");
        StringAssert.Contains(tool.Arguments, "Invoice.Amounts::Outstanding(System.Int64,System.Int64)");
    }

    [TestMethod]
    public async Task ExtractWithoutIdentityFileIsAnInvalidReport()
    {
        using var tool = new FakeTool();
        var result = await tool.Client().ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "identity.json cannot be read: ");
    }

    [TestMethod]
    [DataRow("{ \"schema\": 3, ", DisplayName = "truncated document")]
    [DataRow("{ \"schema\": 3 }", DisplayName = "required field missing")]
    [DataRow("{ \"schema\": \"3\" }", DisplayName = "schema is not a number")]
    public async Task UnreadableIdentityIsAnInvalidReport(string identity)
    {
        using var tool = new FakeTool();
        File.WriteAllText(Path.Combine(tool.Home, "identity.json"), identity);
        var result = await tool.Client().ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "identity.json cannot be read: ");
    }

    [TestMethod]
    public async Task IdentityOfAnotherSchemaIsNotRead()
    {
        using var tool = new FakeTool();
        File.WriteAllText(Path.Combine(tool.Home, "identity.json"), Identity(schema: 4));
        var result = await tool.Client().ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.Contains(result.Diagnostic, "identity.json has schema 4, supported is 3.");
        Assert.AreEqual(3, LeanCilClient.SupportedManifestSchema);
    }

    [TestMethod]
    public async Task FailingExtractIgnoresAStaleIdentityFile()
    {
        using var tool = new FakeTool().Complains("error: unsupported opcode\n");
        File.WriteAllText(Path.Combine(tool.Home, "identity.json"), Identity());
        var result = await tool.Client(exitCode: 1).ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value);
        Assert.AreEqual("leancil extract exited with code 1: error: unsupported opcode", result.Diagnostic);
    }

    [TestMethod]
    public async Task WorkspaceReturnsTheEditorModule()
    {
        using var tool = new FakeTool().Prints("Workspace ready.\nImport: import Extracted.K3f9a_01\n");
        var result = await tool.Client().WorkspaceAsync("Invoice.dll", Signature, "Proof.lean", "proofs", "Invoice.t");
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual("Extracted.K3f9a_01", result.Value);
        StringAssert.StartsWith(tool.Arguments, "workspace Invoice.dll ");
        StringAssert.EndsWith(tool.Arguments, "--profile scalar --proof Proof.lean --proof-root proofs --theorem Invoice.t");
    }

    [TestMethod]
    public async Task WorkspaceWithoutTheoremPassesNoTheoremOption()
    {
        using var tool = new FakeTool().Prints("Import: import Extracted.A\n");
        var result = await tool.Client().WorkspaceAsync("Invoice.dll", Signature, "Proof.lean", "proofs", null);
        Assert.AreEqual("Extracted.A", result.Value);
        StringAssert.EndsWith(tool.Arguments, "--proof-root proofs");
        Assert.IsFalse(tool.Arguments.Contains("--theorem", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task WorkspaceWithoutImportLineIsAnInvalidReport()
    {
        using var tool = new FakeTool().Prints("Workspace ready.\n");
        var result = await tool.Client().WorkspaceAsync("Invoice.dll", Signature, "Proof.lean", "proofs", null);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        Assert.AreEqual("leancil workspace names no editor module.", result.Diagnostic);
    }

    [TestMethod]
    public async Task FailingWorkspaceHasNoModule()
    {
        using var tool = new FakeTool().Prints("Import: import Extracted.A\n").Complains("error: lake failed\n");
        var result = await tool.Client(exitCode: 1).WorkspaceAsync("Invoice.dll", Signature, "Proof.lean", "proofs", null);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "leancil workspace exited with code 1: ");
    }

    [TestMethod]
    public async Task CheckSucceedsOnlyWithExitCodeZero()
    {
        using var tool = new FakeTool();
        var ok = await tool.Client().CheckAsync("out");
        Assert.AreEqual(ToolOutcome.Ok, ok.Outcome);
        Assert.IsTrue(ok.Value);
        Assert.AreEqual("check out", tool.Arguments);

        var failed = await tool.Client(exitCode: 1).CheckAsync("out");
        Assert.AreEqual(ToolOutcome.Failed, failed.Outcome);
        Assert.IsFalse(failed.Value);
    }

    [TestMethod]
    public async Task VerifiedReportIsDecodedAndKeptVerbatim()
    {
        var raw = EvaluatorTests.Raw();
        using var tool = new FakeTool().Prints(raw);
        var result = await tool.Client().VerifyAsync("out", "Proof.lean", "proofs", "SizzleGenerated.I01.required", fresh: true, deepChecks: "all");
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.IsTrue(result.Value!.Verified);
        Assert.AreEqual("SizzleGenerated.I01.required", result.Value.Theorem);
        Assert.AreEqual(Signature, result.Value.Entry);
        Assert.AreEqual(raw.ReplaceLineEndings("\n"), result.Process!.StandardOutput.TrimEnd('\n'), "The original report is in the process output.");
        Assert.AreEqual("verify out --proof Proof.lean --proof-root proofs --theorem SizzleGenerated.I01.required --format json --fresh --deep-checks all", tool.Arguments);
    }

    [TestMethod]
    public async Task VerifyWithoutOptionsPassesNeitherFreshNorDeepChecks()
    {
        using var tool = new FakeTool().Prints(EvaluatorTests.Raw());
        var result = await tool.Client().VerifyAsync("out", "Proof.lean", "proofs", "T.required", fresh: false, deepChecks: null);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual("verify out --proof Proof.lean --proof-root proofs --theorem T.required --format json", tool.Arguments);
    }

    [TestMethod]
    [DataRow("unsolved-goal")]
    [DataRow("elaboration-error")]
    [DataRow("resource-limit")]
    [DataRow("unsupported-extraction")]
    [DataRow("stale-input")]
    [DataRow("internal-error")]
    public async Task FailedReportKeepsItsFailureKindDespiteTheErrorCode(string kind)
    {
        using var tool = new FakeTool().Prints(EvaluatorTests.Raw(result: "failed", failureKind: kind)).Complains("error: verification failed\n");
        var result = await tool.Client(exitCode: 1).VerifyAsync("out", "Proof.lean", "proofs", "T.required", fresh: false, deepChecks: null);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.IsFalse(result.Value!.Verified);
        Assert.AreEqual(kind, result.Value.FailureKind);
        Assert.AreEqual("unsolved goals", result.Value.FailureMessage);
        Assert.AreEqual("/x/Proof.lean", result.Value.FailureFile);
        Assert.AreEqual(7, result.Value.FailureLine);
        Assert.AreEqual("proof checking", result.Value.Stage);
        Assert.AreEqual(1, result.Process!.ExitCode);
    }

    [TestMethod]
    [DataRow("lake: build failed\n", "code 1", DisplayName = "not JSON")]
    [DataRow("", "The report is empty.", DisplayName = "no output")]
    [DataRow("[1, 2]", "The report is not an object.", DisplayName = "not an object")]
    [DataRow("{\"schema\": 3, \"result\": \"verified\", \"theorem\": \"t\"}", "Report schema 3 is not supported; expected 2.", DisplayName = "unknown schema")]
    [DataRow("{\"schema\": 2, \"result\": \"proved\", \"theorem\": \"t\"}", "Unknown result 'proved'.", DisplayName = "unknown result")]
    [DataRow("{\"schema\": 2, \"result\": \"verified\"}", "code 1", DisplayName = "theorem missing")]
    public async Task UnreadableVerifyOutputIsAnInvalidReport(string output, string expected)
    {
        using var tool = new FakeTool().Prints(output).Complains("PROGRESS 3/9\nerror: toolchain broken\n");
        var result = await tool.Client(exitCode: 1).VerifyAsync("out", "Proof.lean", "proofs", "T.required", fresh: false, deepChecks: null);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "Invalid report format from leancil verify (code 1): ");
        StringAssert.Contains(result.Diagnostic, expected);
        StringAssert.EndsWith(result.Diagnostic, "error: toolchain broken");
        Assert.IsFalse(result.Diagnostic.Contains("PROGRESS", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task ExitCodeZeroDoesNotTurnAnUnreadableReportIntoSuccess()
    {
        using var tool = new FakeTool().Prints("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\"}");
        var result = await tool.Client().VerifyAsync("out", "Proof.lean", "proofs", "t", fresh: false, deepChecks: null);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.Contains(result.Diagnostic, "A verified report must name its axioms.");
    }
}

/// <summary>Start, environment, working directory, time limit and cancellation of the process runner.</summary>
[TestClass]
public sealed class ProcessRunnerTests
{
    [TestMethod]
    public async Task OutputErrorAndExitCodeAreCaptured()
    {
        using var tool = new FakeTool().Prints("one\ntwo\n").Complains("error\n");
        var run = await ProcessRunner.RunAsync(tool.Executable, ["a", "b c"], null, TimeSpan.FromMinutes(1), FakeTool.ExitCode(7));
        Assert.IsTrue(run.Started);
        Assert.IsFalse(run.TimedOut);
        Assert.AreEqual(7, run.ExitCode);
        Assert.AreEqual("one\ntwo\n", run.StandardOutput);
        Assert.AreEqual("error\n", run.StandardError);
        Assert.AreEqual(tool.Executable + " a \"b c\"", run.CommandLine);
        Assert.IsTrue(run.Elapsed > TimeSpan.Zero);
    }

    [TestMethod]
    public async Task WorkingDirectoryIsApplied()
    {
        using var tool = new FakeTool();
        var directory = Directory.CreateTempSubdirectory("sizzle-cwd").FullName;
        try
        {
            var run = await ProcessRunner.RunAsync(tool.Executable, [], directory, TimeSpan.FromMinutes(1), FakeTool.ExitCode(0));
            Assert.AreEqual(0, run.ExitCode, run.StandardError);
            Assert.AreEqual(Path.GetFileName(directory), Path.GetFileName(tool.WorkingDirectory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task MissingExecutableIsNotStarted()
    {
        var run = await ProcessRunner.RunAsync(Path.Combine(Path.GetTempPath(), "sizzle-missing-" + Guid.NewGuid().ToString("N")), ["x"], null, TimeSpan.FromSeconds(5));
        Assert.IsFalse(run.Started);
        Assert.IsFalse(run.TimedOut);
        Assert.AreEqual(-1, run.ExitCode);
        Assert.AreEqual("", run.StandardOutput);
        Assert.AreNotEqual("", run.StandardError);
    }

    [TestMethod]
    public async Task MissingWorkingDirectoryIsNotStarted()
    {
        using var tool = new FakeTool();
        var run = await ProcessRunner.RunAsync(tool.Executable, [], Path.Combine(tool.Home, "does-not-exist"), TimeSpan.FromSeconds(5), FakeTool.ExitCode(0));
        Assert.IsFalse(run.Started);
        Assert.AreEqual(-1, run.ExitCode);
    }

    [TestMethod]
    public async Task TimeoutEndsTheProcessTreeAndIsReported()
    {
        using var tool = new FakeTool().Hangs();
        var run = await ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMilliseconds(300), FakeTool.ExitCode(0));
        Assert.IsTrue(run.Started);
        Assert.IsTrue(run.TimedOut);
        Assert.AreEqual(-1, run.ExitCode);
        Assert.IsTrue(run.Elapsed < TimeSpan.FromSeconds(30), "The process tree was not terminated.");
    }

    [TestMethod]
    public async Task CancellationEndsTheProcessAndPropagates()
    {
        using var tool = new FakeTool().Hangs();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMinutes(5), FakeTool.ExitCode(0), cancel.Token));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), "The cancellation did not terminate the process.");
    }
}

/// <summary>Edge cases of the report decoder that can be checked without a process.</summary>
[TestClass]
public sealed class ReportDecoderDetailTests
{
    private const string Method = "\"method\": { \"entry\": \"N.T::M()\", \"assemblySha256\": \"abc\" }";

    [TestMethod]
    public void SchemaMayBeWrittenAsText()
    {
        var report = LeanCilClient.DecodeVerifyReport("{\"schema\": \"2\", \"result\": \"failed\", \"theorem\": \"t\"}");
        Assert.IsFalse(report.Verified);
        Assert.AreEqual("t", report.Theorem);
        Assert.IsNull(report.FailureKind);
        Assert.IsNull(report.FailureMessage);
        Assert.IsNull(report.Entry);
        Assert.AreEqual(0, report.Axioms.Count);
        Assert.AreEqual(0, report.Binding.Count);
        Assert.AreEqual(0, report.Specification.Count);
    }

    [TestMethod]
    public void NullTheoremIsRejected()
        => Assert.AreEqual("theorem is missing.",
            Assert.ThrowsExactly<FormatException>(() => LeanCilClient.DecodeVerifyReport("{\"schema\": 2, \"result\": \"failed\", \"theorem\": null}")).Message);

    [TestMethod]
    [DataRow("\"axioms\": [], \"statement\": \"s\"", DisplayName = "method missing")]
    [DataRow("\"axioms\": [], \"statement\": \"s\", \"method\": \"N.T::M()\"", DisplayName = "method is not an object")]
    [DataRow("\"axioms\": [], \"statement\": \"s\", \"method\": { \"entry\": \"N.T::M()\" }", DisplayName = "digest missing")]
    [DataRow("\"axioms\": [], \"statement\": \"s\", \"method\": { \"assemblySha256\": \"abc\" }", DisplayName = "entry missing")]
    [DataRow("\"axioms\": [], " + Method, DisplayName = "statement missing")]
    [DataRow("\"axioms\": [], \"statement\": 7, " + Method, DisplayName = "statement is not text")]
    public void VerifiedReportMustNameMethodDigestAndStatement(string fields)
        => Assert.AreEqual("A verified report must name method, digest and statement.",
            Assert.ThrowsExactly<FormatException>(() => LeanCilClient.DecodeVerifyReport("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\", " + fields + "}")).Message);

    [TestMethod]
    public void VerifiedReportWithAxiomsThatAreNotAListIsRejected()
        => Assert.AreEqual("A verified report must name its axioms.",
            Assert.ThrowsExactly<FormatException>(() => LeanCilClient.DecodeVerifyReport(
                "{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\", \"statement\": \"s\", \"axioms\": \"propext\", " + Method + "}")).Message);

    [TestMethod]
    public void BindingFactsAreCollectedFromNestedGroups()
    {
        var report = LeanCilClient.DecodeVerifyReport("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\", \"statement\": \"s\", \"axioms\": [], " + Method + """
            , "binding": { "summary": "3 facts", "count": 3,
                           "metadata": [ { "id": "body-bytes", "status": "trusted" }, { "id": 7, "status": "trusted", "inner": { "id": "tokens", "status": "verified" } } ],
                           "extra": { "deep": [ { "id": "locals", "status": "trusted" }, { "id": "no-status" } ] } } }
            """);
        CollectionAssert.AreEqual(new[] { ("body-bytes", "trusted"), ("tokens", "verified"), ("locals", "trusted") }, report.Binding.ToArray());
    }

    [TestMethod]
    public void SpecificationTextsAreListedInOrder()
    {
        var report = LeanCilClient.DecodeVerifyReport("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\", \"statement\": \"s\", \"axioms\": [\"propext\"], " + Method
            + ", \"specification\": [ { \"text\": \"requires a\" }, { \"other\": 1 }, \"plain\", { \"text\": \"ensures b\" } ] }");
        CollectionAssert.AreEqual(new[] { "requires a", "", "", "ensures b" }, report.Specification.ToArray());
        CollectionAssert.AreEqual(new[] { "propext" }, report.Axioms.ToArray());
        Assert.AreEqual("s", report.Statement);
        Assert.IsNull(report.FailureKind, "A verified report carries no failure kind.");
    }

    [TestMethod]
    public void FirstFailureWithoutSourceHasNoLocation()
    {
        var report = LeanCilClient.DecodeVerifyReport("""
            { "schema": 2, "result": "failed", "theorem": "t", "axioms": ["propext"],
              "failures": [ { "kind": "unsolved-goal", "message": "m1" }, { "kind": "internal-error", "message": "m2" } ] }
            """);
        Assert.AreEqual("unsolved-goal", report.FailureKind);
        Assert.AreEqual("m1", report.FailureMessage);
        Assert.IsNull(report.FailureFile);
        Assert.IsNull(report.FailureLine);
        CollectionAssert.AreEqual(new[] { "propext" }, report.Axioms.ToArray());
    }

    [TestMethod]
    [DataRow("{ \"file\": \"P.lean\" }", "P.lean", null, DisplayName = "line missing")]
    [DataRow("{ \"file\": \"P.lean\", \"line\": \"7\" }", "P.lean", null, DisplayName = "line is not a number")]
    [DataRow("{ \"line\": 9 }", null, 9, DisplayName = "file missing")]
    [DataRow("\"P.lean:7\"", null, null, DisplayName = "location is not an object")]
    public void FailureLocationIsReadOnlyWhereWellFormed(string source, string? file, int? line)
    {
        var report = LeanCilClient.DecodeVerifyReport(
            "{ \"schema\": 2, \"result\": \"failed\", \"theorem\": \"t\", \"failures\": [ { \"kind\": \"unsolved-goal\", \"source\": " + source + " } ] }");
        Assert.AreEqual(file, report.FailureFile);
        Assert.AreEqual(line, report.FailureLine);
        Assert.IsNull(report.FailureMessage);
    }

    [TestMethod]
    [DataRow("\"failures\": [], \"kind\": \"resource-limit\", \"message\": \"out of memory\"", "resource-limit", "out of memory", DisplayName = "kind and message at the root")]
    [DataRow("\"failures\": \"none\", \"stage\": \"metadata and CIL validation\", \"error\": \"bad opcode\"", "unsupported-extraction", "bad opcode", DisplayName = "validation stage")]
    [DataRow("\"stage\": \"extraction integrity\"", "stale-input", null, DisplayName = "integrity stage")]
    [DataRow("\"stage\": \"proof checking\"", null, null, DisplayName = "stage without mapping")]
    [DataRow("\"failures\": [ { \"message\": \"m\" } ], \"stage\": \"extraction integrity\"", "stale-input", "m", DisplayName = "failure without kind")]
    public void FailureKindFallsBackToRootFieldsAndStage(string fields, string? kind, string? message)
    {
        var report = LeanCilClient.DecodeVerifyReport("{ \"schema\": 2, \"result\": \"failed\", \"theorem\": \"t\", " + fields + " }");
        Assert.IsFalse(report.Verified);
        Assert.AreEqual(kind, report.FailureKind);
        Assert.AreEqual(message, report.FailureMessage);
    }

    [TestMethod]
    public void IdentityIsReadStrictly()
    {
        var identity = LeanCilClient.ReadIdentity("""
            { "schema": 3, "assemblyIdentity": "A, Version=1.0.0.0", "mvid": "m", "assemblySha256": "d", "entry": "N.T::M()", "profile": { "Name": "scalar" } }
            """);
        Assert.AreEqual(new ExtractionIdentity("A, Version=1.0.0.0", "m", "d", "N.T::M()", "scalar"), identity);
        Assert.ThrowsExactly<FormatException>(() => LeanCilClient.ReadIdentity("{ \"schema\": 2 }"));
        Assert.ThrowsExactly<KeyNotFoundException>(() => LeanCilClient.ReadIdentity("{ \"schema\": 3, \"assemblyIdentity\": \"A\" }"));
        Assert.AreEqual(2, LeanCilClient.SupportedReportSchema);
    }
}
