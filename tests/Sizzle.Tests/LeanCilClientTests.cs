using Sizzle.Backend.LeanCil;

namespace Sizzle.Tests;

/// <summary>
/// Jede Antwort des Pruefwerkzeugs am Klienten (LS-16): fehlt, haengt, Fehlercode, unlesbare und
/// gueltige Ausgabe. Das Werkzeug ist hier ein Skript mit vorbereiteter Ausgabe (<see cref="FakeTool"/>);
/// ein fehlendes oder scheiterndes Werkzeug darf nie als Erfolg erscheinen.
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
    [DataRow("leancil 0.1.0\nLean toolchain: leanprover/lean4:v4.35.0\n", DisplayName = "Revision fehlt")]
    [DataRow("LeanCIL revision: abc\nLean toolchain: leanprover/lean4:v4.35.0\n", DisplayName = "Version fehlt")]
    [DataRow("leancil 0.1.0\nLeanCIL revision: abc\n", DisplayName = "Toolchain fehlt")]
    [DataRow("", DisplayName = "leere Ausgabe")]
    public async Task UnreadableVersionOutputIsAnInvalidReport(string output)
    {
        using var tool = new FakeTool().Prints(output);
        var result = await tool.Client().VersionAsync();
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.Contains(result.Diagnostic, "unbekanntes Format");
    }

    [TestMethod]
    public async Task FailingVersionCallReportsCodeAndFirstErrorLines()
    {
        using var tool = new FakeTool().Prints(VersionText).Complains("PROGRESS 1/2\nerste\nzweite\ndritte\nvierte\nfuenfte\n");
        var result = await tool.Client(exitCode: 3).VersionAsync();
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value, "Eine lesbare Ausgabe macht aus einem Fehlercode keinen Erfolg.");
        Assert.AreEqual("leancil --version endete mit Code 3: erste | zweite | dritte | vierte", result.Diagnostic);
        Assert.AreEqual(3, result.Process!.ExitCode);
    }

    [TestMethod]
    public async Task FailureWithoutErrorOutputQuotesStandardOutput()
    {
        using var tool = new FakeTool().Prints("nur auf der Standardausgabe\n");
        var result = await tool.Client(exitCode: 1).CheckAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsFalse(result.Value);
        Assert.AreEqual("leancil check endete mit Code 1: nur auf der Standardausgabe", result.Diagnostic);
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
            StringAssert.Contains(call.Diagnostic, "nicht gefunden");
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
        StringAssert.Contains(list.Diagnostic, "Zeitueberschreitung");
        StringAssert.Contains(list.Diagnostic, "leancil list");
        Assert.IsTrue(list.Process!.TimedOut);
        Assert.AreEqual(-1, list.Process.ExitCode);
        Assert.IsTrue(list.Process.Elapsed < TimeSpan.FromSeconds(30), "Der Prozessbaum wurde nicht beendet.");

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
        Assert.AreEqual("leancil list endete mit Code 2: error: not a managed assembly", result.Diagnostic);
    }

    [TestMethod]
    public async Task ExtractReadsTheIdentityOfTheExtraction()
    {
        using var tool = new FakeTool();
        // Das Werkzeug legt identity.json in das Ausgabeverzeichnis; hier liegt sie vorbereitet dort.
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
        StringAssert.StartsWith(result.Diagnostic, "identity.json ist nicht lesbar: ");
    }

    [TestMethod]
    [DataRow("{ \"schema\": 3, ", DisplayName = "abgeschnittenes Dokument")]
    [DataRow("{ \"schema\": 3 }", DisplayName = "Pflichtfeld fehlt")]
    [DataRow("{ \"schema\": \"3\" }", DisplayName = "Schema ist keine Zahl")]
    public async Task UnreadableIdentityIsAnInvalidReport(string identity)
    {
        using var tool = new FakeTool();
        File.WriteAllText(Path.Combine(tool.Home, "identity.json"), identity);
        var result = await tool.Client().ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "identity.json ist nicht lesbar: ");
    }

    [TestMethod]
    public async Task IdentityOfAnotherSchemaIsNotRead()
    {
        using var tool = new FakeTool();
        File.WriteAllText(Path.Combine(tool.Home, "identity.json"), Identity(schema: 4));
        var result = await tool.Client().ExtractAsync("Invoice.dll", Signature, tool.Home);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.Contains(result.Diagnostic, "identity.json hat Schema 4, unterstuetzt ist 3.");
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
        Assert.AreEqual("leancil extract endete mit Code 1: error: unsupported opcode", result.Diagnostic);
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
        Assert.AreEqual("leancil workspace nennt kein Editor-Modul.", result.Diagnostic);
    }

    [TestMethod]
    public async Task FailingWorkspaceHasNoModule()
    {
        using var tool = new FakeTool().Prints("Import: import Extracted.A\n").Complains("error: lake failed\n");
        var result = await tool.Client(exitCode: 1).WorkspaceAsync("Invoice.dll", Signature, "Proof.lean", "proofs", null);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "leancil workspace endete mit Code 1: ");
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
        Assert.AreEqual(raw.ReplaceLineEndings("\n"), result.Process!.StandardOutput.TrimEnd('\n'), "Der Originalbericht steht in der Prozessausgabe.");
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
    [DataRow("lake: build failed\n", "Code 1", DisplayName = "kein JSON")]
    [DataRow("", "Der Bericht ist leer.", DisplayName = "keine Ausgabe")]
    [DataRow("[1, 2]", "Der Bericht ist kein Objekt.", DisplayName = "kein Objekt")]
    [DataRow("{\"schema\": 3, \"result\": \"verified\", \"theorem\": \"t\"}", "Berichtsschema 3 ist nicht unterstuetzt; erwartet 2.", DisplayName = "unbekanntes Schema")]
    [DataRow("{\"schema\": 2, \"result\": \"proved\", \"theorem\": \"t\"}", "Unbekanntes Ergebnis 'proved'.", DisplayName = "unbekanntes Ergebnis")]
    [DataRow("{\"schema\": 2, \"result\": \"verified\"}", "Code 1", DisplayName = "Satz fehlt")]
    public async Task UnreadableVerifyOutputIsAnInvalidReport(string output, string expected)
    {
        using var tool = new FakeTool().Prints(output).Complains("PROGRESS 3/9\nerror: toolchain broken\n");
        var result = await tool.Client(exitCode: 1).VerifyAsync("out", "Proof.lean", "proofs", "T.required", fresh: false, deepChecks: null);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, "Ungueltiges Berichtsformat von leancil verify (Code 1): ");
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
        StringAssert.Contains(result.Diagnostic, "Ein verifizierter Bericht muss seine Axiome nennen.");
    }
}

/// <summary>Start, Umgebung, Arbeitsverzeichnis, Zeitgrenze und Abbruch des Prozessstarters.</summary>
[TestClass]
public sealed class ProcessRunnerTests
{
    [TestMethod]
    public async Task OutputErrorAndExitCodeAreCaptured()
    {
        using var tool = new FakeTool().Prints("eins\nzwei\n").Complains("fehler\n");
        var run = await ProcessRunner.RunAsync(tool.Executable, ["a", "b c"], null, TimeSpan.FromMinutes(1), FakeTool.ExitCode(7));
        Assert.IsTrue(run.Started);
        Assert.IsFalse(run.TimedOut);
        Assert.AreEqual(7, run.ExitCode);
        Assert.AreEqual("eins\nzwei\n", run.StandardOutput);
        Assert.AreEqual("fehler\n", run.StandardError);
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
        var run = await ProcessRunner.RunAsync(Path.Combine(Path.GetTempPath(), "sizzle-fehlt-" + Guid.NewGuid().ToString("N")), ["x"], null, TimeSpan.FromSeconds(5));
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
        var run = await ProcessRunner.RunAsync(tool.Executable, [], Path.Combine(tool.Home, "gibt-es-nicht"), TimeSpan.FromSeconds(5), FakeTool.ExitCode(0));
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
        Assert.IsTrue(run.Elapsed < TimeSpan.FromSeconds(30), "Der Prozessbaum wurde nicht beendet.");
    }

    [TestMethod]
    public async Task CancellationEndsTheProcessAndPropagates()
    {
        using var tool = new FakeTool().Hangs();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMinutes(5), FakeTool.ExitCode(0), cancel.Token));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), "Der Abbruch hat den Prozess nicht beendet.");
    }
}

/// <summary>Grenzfaelle des Berichtsdekoders, die ohne Prozess pruefbar sind.</summary>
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
        => Assert.AreEqual("theorem fehlt.",
            Assert.ThrowsExactly<FormatException>(() => LeanCilClient.DecodeVerifyReport("{\"schema\": 2, \"result\": \"failed\", \"theorem\": null}")).Message);

    [TestMethod]
    [DataRow("\"axioms\": [], \"statement\": \"s\"", DisplayName = "Methode fehlt")]
    [DataRow("\"axioms\": [], \"statement\": \"s\", \"method\": \"N.T::M()\"", DisplayName = "Methode ist kein Objekt")]
    [DataRow("\"axioms\": [], \"statement\": \"s\", \"method\": { \"entry\": \"N.T::M()\" }", DisplayName = "Digest fehlt")]
    [DataRow("\"axioms\": [], \"statement\": \"s\", \"method\": { \"assemblySha256\": \"abc\" }", DisplayName = "Einstieg fehlt")]
    [DataRow("\"axioms\": [], " + Method, DisplayName = "Aussage fehlt")]
    [DataRow("\"axioms\": [], \"statement\": 7, " + Method, DisplayName = "Aussage ist kein Text")]
    public void VerifiedReportMustNameMethodDigestAndStatement(string fields)
        => Assert.AreEqual("Ein verifizierter Bericht muss Methode, Digest und Aussage nennen.",
            Assert.ThrowsExactly<FormatException>(() => LeanCilClient.DecodeVerifyReport("{\"schema\": 2, \"result\": \"verified\", \"theorem\": \"t\", " + fields + "}")).Message);

    [TestMethod]
    public void VerifiedReportWithAxiomsThatAreNotAListIsRejected()
        => Assert.AreEqual("Ein verifizierter Bericht muss seine Axiome nennen.",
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
        Assert.IsNull(report.FailureKind, "Ein verifizierter Bericht traegt keine Fehlerart.");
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
    [DataRow("{ \"file\": \"P.lean\" }", "P.lean", null, DisplayName = "Zeile fehlt")]
    [DataRow("{ \"file\": \"P.lean\", \"line\": \"7\" }", "P.lean", null, DisplayName = "Zeile ist keine Zahl")]
    [DataRow("{ \"line\": 9 }", null, 9, DisplayName = "Datei fehlt")]
    [DataRow("\"P.lean:7\"", null, null, DisplayName = "Stelle ist kein Objekt")]
    public void FailureLocationIsReadOnlyWhereWellFormed(string source, string? file, int? line)
    {
        var report = LeanCilClient.DecodeVerifyReport(
            "{ \"schema\": 2, \"result\": \"failed\", \"theorem\": \"t\", \"failures\": [ { \"kind\": \"unsolved-goal\", \"source\": " + source + " } ] }");
        Assert.AreEqual(file, report.FailureFile);
        Assert.AreEqual(line, report.FailureLine);
        Assert.IsNull(report.FailureMessage);
    }

    [TestMethod]
    [DataRow("\"failures\": [], \"kind\": \"resource-limit\", \"message\": \"out of memory\"", "resource-limit", "out of memory", DisplayName = "Art und Meldung an der Wurzel")]
    [DataRow("\"failures\": \"none\", \"stage\": \"metadata and CIL validation\", \"error\": \"bad opcode\"", "unsupported-extraction", "bad opcode", DisplayName = "Stufe Validierung")]
    [DataRow("\"stage\": \"extraction integrity\"", "stale-input", null, DisplayName = "Stufe Integritaet")]
    [DataRow("\"stage\": \"proof checking\"", null, null, DisplayName = "Stufe ohne Zuordnung")]
    [DataRow("\"failures\": [ { \"message\": \"m\" } ], \"stage\": \"extraction integrity\"", "stale-input", "m", DisplayName = "Fehler ohne Art")]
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
