namespace Selvage.Tests;

/// <summary>
/// Every response of Lake and Lean at the runner (LS-16): missing, error code, unreadable and valid
/// output. The tool here is a script with prepared output (<see cref="FakeTool"/>);
/// a missing or failing tool must never appear as a success.
/// </summary>
[TestClass]
public sealed class LeanRunnerTests
{
    private const string Theorem = "SelvageGenerated.I01.required";
    private const string VersionText = "Lean (version 4.35.0, x86_64-w64-windows-gnu, commit 0123456789ab, Release)\n";

    private static string Output(string raw) => JsonNode.Parse(raw)!["output"]!.GetValue<string>();

    /// <summary>A proof package with one generated file whose report commands start at line 40.</summary>
    private static string Package(FakeTool tool, string report = "#check (x)")
    {
        var hull = Path.Combine(tool.Home, "SelvageGenerated", "Proof.lean");
        Directory.CreateDirectory(Path.GetDirectoryName(hull)!);
        File.WriteAllText(hull, new string('\n', 39) + report + "\n");
        return hull;
    }

    private static KernelProof Proof(string rule = "I01") => new(rule, ["a"], "the statement");

    [TestMethod]
    public async Task SecondKernelWithoutLeanIsNotFound()
    {
        var call = await new SecondKernel(new LeanRunner("lake-does-not-exist-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(5)), TimeSpan.FromSeconds(5)).CheckAsync(Path.GetTempPath(), Path.GetTempPath(), [Proof()], []);
        Assert.AreEqual(ToolOutcome.NotFound, call.Outcome);
        Assert.IsNull(call.Value);
        StringAssert.StartsWith(call.Diagnostic, "The second kernel could not be run: Lean was not found: ");
    }

    /// <summary>Not on Windows: the programs of the toolchain are files with the ending .exe there, which a script cannot play.</summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task SecondKernelThatFailsNamesNoGeneratedFile()
    {
        using var tool = new FakeTool();
        var module = Path.Combine(tool.Home, "I01", "hull.olean");
        var bin = Directory.CreateDirectory(Path.Combine(tool.Home, "toolchain", "bin")).FullName;
        File.Copy(tool.Executable, Path.Combine(bin, "nanoda_bin"));
        File.WriteAllText(Path.Combine(bin, "stderr.txt"), $"unknown module prefix 'I01.hull'\nfailed to read file '{module}', invalid header\n");
        var call = await new SecondKernel(tool.Runner(), TimeSpan.FromMinutes(1), FakeTool.ExitCode(1)).CheckAsync(tool.Home, tool.Home, [Proof()], []);
        Assert.AreEqual($"{tool.Home}/compiled:{tool.Home}", File.ReadAllText(Path.Combine(bin, "leanpath.txt")).Trim(), "What the proof file imports is found where Lean found it.");
        Assert.AreEqual(ToolOutcome.Failed, call.Outcome);
        Assert.AreEqual("The second kernel could not be run: nanoda_bin --help exited with code 1: "
            + "unknown module prefix the generated proof file | failed to read file 'the generated proof file', invalid header", call.Diagnostic);
    }

    /// <summary>What the comparison says is handed on as it is, and one that could not be made is never left out. Each program of the toolchain is a script with an exit code of its own.</summary>
    // issue 363
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow(0, 0, true, ToolOutcome.Ok, "")]
    [DataRow(0, 1, true, ToolOutcome.Ok, "")]
    [DataRow(0, 2, true, ToolOutcome.Ok, "")]
    [DataRow(0, 134, true, ToolOutcome.Ok, "")]
    [DataRow(0, 0, false, ToolOutcome.NotFound, "The second kernel could not be run: con-leche was not found: ")]
    [DataRow(1, 0, true, ToolOutcome.Failed, "The second kernel could not be run: lean with the statement alone exited with code 1: unknown constant in the generated proof file")]
    public async Task ComparisonOfTheDefinitionsIsHandedOnUnchanged(int lean, int comparer, bool present, ToolOutcome outcome, string diagnostic)
    {
        using var tool = new FakeTool();
        var rule = Directory.CreateDirectory(Path.Combine(tool.Home, "I01")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(tool.Home, "toolchain", "bin")).FullName;
        void Script(string name, string body)
        {
            var file = Path.Combine(bin, name);
            File.WriteAllText(file, "#!/bin/sh\n" + body + "\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Script("nanoda_bin", "echo 'nanoda_bin 0.4.0'");
        Script("leanexport", "echo \"$1\"");
        Script("lean", $"cp \"$3\" \"{tool.Home}/seen.txt\"; echo \"unknown constant in $3\"; exit {lean}");
        if (present)
        {
            Script("con-leche", $"echo \"$1 $(cat \"$2\") $(cat \"$3\")\"; echo \"accepted $3\"; echo 'con-leche: stats: 1' >&2; echo \"differs in $3\" >&2; exit {comparer}");
        }

        var call = await new SecondKernel(tool.Runner(), TimeSpan.FromMinutes(1)).CheckAsync(tool.Home, tool.Home, [Proof()], [], tool.Home);

        Assert.AreEqual(outcome, call.Outcome, call.Diagnostic);
        StringAssert.StartsWith(call.Diagnostic, diagnostic);
        Assert.AreEqual("the statement", File.ReadAllText(Path.Combine(tool.Home, "seen.txt")));
        Assert.AreEqual(outcome == ToolOutcome.Ok ? new DefinitionsReport("con-leche", comparer, comparer == 0 ? "--compare I01.challenge I01.hull\naccepted the generated proof file\n" : "differs in the generated proof file") : null, call.Value?.Definitions);
        Assert.IsEmpty(Directory.GetFiles(rule));
    }

    // issue 181
    [TestMethod]
    public async Task SecondKernelNeedsTheDirectoryOfTheToolchain()
    {
        using var tool = new FakeTool();
        tool.Names($"LEAN={tool.Executable}\nLEAN_PATH=/x\n");
        var call = await new SecondKernel(tool.Runner(), TimeSpan.FromMinutes(1)).CheckAsync(tool.Home, tool.Home, [Proof()], []);
        Assert.AreEqual(ToolOutcome.InvalidReport, call.Outcome);
        Assert.AreEqual("The second kernel could not be run: lake env names no directory of the toolchain.", call.Diagnostic);
    }

    // issue 181
    [TestMethod]
    public async Task LakeIsAskedOnceAndLeanStartedWithWhatItNames()
    {
        using var tool = new FakeTool().Prints(VersionText);
        var hull = Package(tool);
        var runner = tool.Runner();
        Assert.AreEqual("leanprover/lean4:v4.35.0", (await runner.ToolchainAsync(tool.Home)).Value);
        Assert.AreEqual("--version", tool.Arguments);
        await runner.CheckAsync(tool.Home, hull, Theorem);
        Assert.AreEqual($"--json --memory=4096 {hull}", tool.Arguments);
        await runner.ProvenAsync(tool.Home, hull, [("t", "s")], []);
        await runner.AskAsync(tool.Home, hull);
        Assert.AreEqual(Path.Combine(tool.Home, "compiled"), tool.SearchPath);
        Assert.AreEqual(1, tool.EnvironmentsAsked);
    }

    // issue 181
    [TestMethod]
    [DataRow("LEAN_PATH=/x\n", "lake env names no LEAN.", DisplayName = "no LEAN")]
    [DataRow("LEAN=\nLEAN_PATH=/x\n", "lake env names no LEAN.", DisplayName = "empty LEAN")]
    [DataRow("LEAN={lean}\n", "lake env names no LEAN_PATH.", DisplayName = "no LEAN_PATH")]
    [DataRow("LEAN={lean}\nLEAN_PATH=\n", "lake env names no LEAN_PATH.", DisplayName = "empty LEAN_PATH")]
    [DataRow("LEAN={lean}-gone\nLEAN_PATH=/x\n", "lake env names a Lean that does not exist: {lean}-gone", DisplayName = "LEAN does not exist")]
    [DataRow("", "lake env names no LEAN.", DisplayName = "nothing")]
    public async Task IncompleteEnvironmentStartsNoLean(string environment, string expected)
    {
        using var tool = new FakeTool().Prints(VersionText);
        var hull = Package(tool);
        tool.Names(environment.Replace("{lean}", tool.Executable, StringComparison.Ordinal));
        var runner = tool.Runner();
        var version = await runner.ToolchainAsync(tool.Home);
        var check = await runner.CheckAsync(tool.Home, hull, Theorem);
        Assert.AreEqual((ToolOutcome.InvalidReport, null), (version.Outcome, version.Value));
        Assert.AreEqual((ToolOutcome.InvalidReport, null), (check.Outcome, check.Value));
        Assert.AreEqual(expected.Replace("{lean}", tool.Executable, StringComparison.Ordinal), version.Diagnostic);
        Assert.AreEqual(version.Diagnostic, check.Diagnostic);
        Assert.IsFalse((await runner.ProvenAsync(tool.Home, hull, [("t", "s")], []))[0]);
        Assert.IsEmpty(await runner.AskAsync(tool.Home, hull));
        Assert.IsFalse(tool.WasAsked, "Lean was not started, also not in another way.");
    }

    // issue 181
    [TestMethod]
    public async Task EnvironmentWithAnErrorCodeStartsNoLean()
    {
        using var tool = new FakeTool().Prints(VersionText).Names("error: no such command: env\n");
        var runner = new LeanRunner(tool.Executable, TimeSpan.FromMinutes(1), new Dictionary<string, string?> { [FakeTool.EnvironmentExitVariable] = "2" });
        var version = await runner.ToolchainAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Failed, version.Outcome);
        Assert.AreEqual("lake env exited with code 2: error: no such command: env", version.Diagnostic);
        Assert.IsFalse(tool.WasAsked);
    }

    [TestMethod]
    [DataRow("{\"meta\":{\"exporter\":{\"name\":\"e\",\"version\":\"1\"}}}\n{}", "e 1")]
    [DataRow("{\"meta\":1}", "unknown")]
    [DataRow("no json", "unknown")]
    public void ExporterIsReadFromTheFirstLine(string export, string expected) => Assert.AreEqual(expected, SecondKernel.Exporter(export));

    [TestMethod]
    [DataRow(VersionText, "leanprover/lean4:v4.35.0")]
    [DataRow("info: downloading\nLean (version 4.36.0-rc1, x86_64-unknown-linux-gnu, commit ab, Release)\n", "leanprover/lean4:v4.36.0-rc1")]
    public async Task ToolchainIsReadFromLeanInTheProofPackage(string output, string expected)
    {
        using var tool = new FakeTool().Prints(output);
        var result = await tool.Runner().ToolchainAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual(expected, result.Value);
        Assert.AreEqual("--version", tool.Arguments);
        Assert.AreEqual(Path.GetFileName(tool.Home), Path.GetFileName(tool.WorkingDirectory));
        Assert.AreEqual(tool.Executable, tool.Runner().Lake);
    }

    [TestMethod]
    [DataRow("", DisplayName = "empty output")]
    [DataRow("Lake version 5.0.0\n", DisplayName = "another tool")]
    [DataRow("Lean (version four, x)\n", DisplayName = "no version number")]
    public async Task UnreadableVersionIsAnInvalidReport(string output)
    {
        using var tool = new FakeTool().Prints(output);
        var result = await tool.Runner().ToolchainAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        Assert.AreEqual("The output of lean --version has an unknown format.", result.Diagnostic);
    }

    [TestMethod]
    public async Task FailingVersionCallReportsCodeAndFirstErrorLines()
    {
        using var tool = new FakeTool().Prints(VersionText).Complains("first\nsecond\nthird\nfourth\nfifth\n");
        var result = await tool.Runner(exitCode: 3).ToolchainAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Value, "Readable output does not turn an error code into a success.");
        Assert.AreEqual("lean --version exited with code 3: first | second | third | fourth ...", result.Diagnostic);
        Assert.AreEqual(3, result.Process!.ExitCode);
    }

    [TestMethod]
    public async Task LibraryIsBuiltOnlyWithExitCodeZero()
    {
        using var tool = new FakeTool().Prints("only on standard output\n");
        var ok = await tool.Runner().BuildLibraryAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Ok, ok.Outcome);
        Assert.IsTrue(ok.Value);
        Assert.AreEqual("build Selvage", tool.Arguments);

        var failed = await tool.Runner(exitCode: 1).BuildLibraryAsync(tool.Home);
        Assert.AreEqual(ToolOutcome.Failed, failed.Outcome);
        Assert.IsFalse(failed.Value);
        Assert.AreEqual("lake build Selvage exited with code 1: only on standard output", failed.Diagnostic);
    }

    [TestMethod]
    public async Task FailedLibraryBuildNamesTheErrorsThatLakePrints()
    {
        // As Lake 5 of Lean 4.37.1 writes it: the reason in its output, no more than the last line to standard error.
        using var tool = new FakeTool()
            .Prints("✖ [3/7] Building Selvage.A (275ms)\ntrace: .> LEAN_PATH=/home/me/lib lean A.lean\nerror: Selvage/A.lean:1:0: Type mismatch\n  rfl\nSome required targets logged failures:\n- Selvage.A\n")
            .Complains("error: build failed\n");
        var failed = await tool.Runner(exitCode: 1).BuildLibraryAsync(tool.Home);
        Assert.AreEqual("lake build Selvage exited with code 1: error: Selvage/A.lean:1:0: Type mismatch | error: build failed", failed.Diagnostic);
    }

    [TestMethod]
    public async Task CommandLineWithTheEnvironmentIsNotRepeated()
    {
        using var tool = new FakeTool().Prints("trace: .> LEAN_PATH=/home/me/lib lean A.lean\nkilled\n");
        Assert.AreEqual("lake build Selvage exited with code 1: killed", (await tool.Runner(exitCode: 1).BuildLibraryAsync(tool.Home)).Diagnostic);
        tool.Prints("trace: .> LEAN_PATH=/home/me/lib lean A.lean\n");
        Assert.AreEqual("lake build Selvage exited with code 1 without an error message.", (await tool.Runner(exitCode: 1).BuildLibraryAsync(tool.Home)).Diagnostic);
    }

    [TestMethod]
    public async Task MissingLeanIsNeverASuccessInAnyOperation()
    {
        using var package = new FakeTool();
        var hull = Package(package);
        var runner = new LeanRunner("lake-does-not-exist-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(5));
        var version = await runner.ToolchainAsync(package.Home);
        var library = await runner.BuildLibraryAsync(package.Home);
        var check = await runner.CheckAsync(package.Home, hull, Theorem);
        foreach (var (outcome, diagnostic) in new[] { (version.Outcome, version.Diagnostic), (library.Outcome, library.Diagnostic), (check.Outcome, check.Diagnostic) })
        {
            Assert.AreEqual(ToolOutcome.NotFound, outcome);
            StringAssert.StartsWith(diagnostic, "Lean was not found: ");
            StringAssert.EndsWith(diagnostic, "Please run 'selvage doctor'.");
        }

        Assert.IsNull(version.Value);
        Assert.IsFalse(library.Value);
        Assert.IsNull(check.Value);
    }

    [TestMethod]
    public async Task CheckedTheoremIsDecodedAndLeansOutputKeptVerbatim()
    {
        var output = Output(EvidenceSamples.Raw());
        using var tool = new FakeTool().Prints(output);
        var hull = Package(tool);
        var result = await tool.Runner().CheckAsync(tool.Home, hull, Theorem);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.IsTrue(result.Value!.Report.Verified);
        Assert.AreEqual($"--json --memory=4096 {hull}", tool.Arguments, "Behind a link a path relative to the package leads elsewhere.");
        var raw = JsonNode.Parse(result.Value.Raw)!;
        Assert.AreEqual(output, raw["output"]!.GetValue<string>());
        Assert.AreEqual(LeanRunner.ReportSchema, raw["schema"]!.GetValue<string>());
        Assert.AreEqual(40, raw["checkLine"]!.GetValue<int>());
        Assert.AreEqual(0, raw["exitCode"]!.GetValue<int>());
        Assert.AreEqual("SelvageGenerated/Proof.lean", raw["file"]!.GetValue<string>());
        Assert.AreEqual(result.Value.Report.Statement, LeanRunner.Decode(result.Value.Raw).Statement, "The stored report decodes to the same result.");
    }

    [TestMethod]
    public async Task FailedProofIsAReportDespiteTheErrorCode()
    {
        using var tool = new FakeTool().Prints(Output(EvidenceSamples.Raw(failureKind: "unsolved-goal")));
        var result = await tool.Runner(exitCode: 1).CheckAsync(tool.Home, Package(tool), Theorem);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.IsFalse(result.Value!.Report.Verified);
        Assert.AreEqual("unsolved-goal", result.Value.Report.FailureKind);
    }

    [TestMethod]
    [DataRow("unsolved-goal", 1, "unsolved-goal", DisplayName = "failed proof")]
    public async Task StandardErrorDoesNotTurnAnotherFailureIntoOneOfTheTool(string output, int exitCode, string expected)
    {
        using var tool = new FakeTool().Prints(Output(EvidenceSamples.Raw(failureKind: output))).Complains("also something here\n");
        var result = await tool.Runner(exitCode).CheckAsync(tool.Home, Package(tool), Theorem);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual(expected, result.Value!.Report.FailureKind);
    }

    /// <summary>Lean names the reason first, and then writes a line for every call on its stack. The reason has to be in the message, and the message promises no file with all of it.</summary>
    [TestMethod] // issue 575
    public async Task TheReasonBeforeTooMuchOutputIsInTheMessage()
    {
        const string Reason = "libc++abi: terminating due to uncaught exception of type lean::throwable: deep recursion was detected at 'interpreter'";
        var calls = string.Concat(Enumerable.Repeat("#1 deep\n", ProcessRunner.MostCharacters / 8));
        using var tool = new FakeTool();

        var result = await tool.Complains(Reason + "\ninterpreter stacktrace:\n" + calls).Runner(exitCode: 134).CheckAsync(tool.Home, Package(tool), Theorem);

        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.AreEqual($"Lean exited with code -1: '{tool.Executable}' wrote more than 16 million characters and was ended. | {Reason} | interpreter stacktrace: | #1 deep ...", result.Diagnostic);
    }

    /// <summary>What Lean 4.37.1 writes when a tactic passes the limit of --memory; it ends with code 134 and without a message in its output.</summary>
    internal const string PassedMemory = "libc++abi: terminating due to uncaught exception of type lean::memory_exception: excessive memory consumption detected at 'interpreter' (potential solution: increase memory consumption threshold)";

    // issue 575
    [TestMethod]
    public async Task LimitOfMemoryThatLeanNamesIsAReportAboutTheRule()
    {
        using var tool = new FakeTool().Complains(PassedMemory + "\ninterpreter stacktrace:\n#1 f\n");
        var result = await tool.Runner(exitCode: 134).CheckAsync(tool.Home, Package(tool), Theorem);
        Assert.AreEqual(ToolOutcome.Ok, result.Outcome, result.Diagnostic);
        Assert.AreEqual("memory-limit", result.Value!.Report.FailureKind);
        Assert.IsFalse(result.Value.Report.Verified);
        // The evidence alone leads to the same decision.
        Assert.AreEqual(PassedMemory, JsonNode.Parse(result.Value.Raw)!["limit"]!.GetValue<string>());
        Assert.AreEqual("memory-limit", LeanRunner.Decode(result.Value.Raw).FailureKind);
    }

    // issue 575
    [TestMethod]
    [DataRow(137, "", "Lean exited with code 137: the system or somebody else ended it, which happens when the memory of the machine is used up.", DisplayName = "ended from outside")]
    [DataRow(137, "also something here\n", "Lean exited with code 137: the system or somebody else ended it, which happens when the memory of the machine is used up. also something here", DisplayName = "ended from outside, with output")]
    [DataRow(134, "\nStack overflow detected. Aborting.\n", "Lean exited with code 134: Stack overflow detected. Aborting.", DisplayName = "stack")]
    [DataRow(134, "INTERNAL PANIC: out of memory\n", "Lean exited with code 134: INTERNAL PANIC: out of memory", DisplayName = "memory of the machine")]
    [DataRow(1, "error: excessive memory consumption\n", "Lean exited with code 1: error: excessive memory consumption", DisplayName = "not the sentence of Lean")]
    public async Task EndThatSaysNothingAboutTheRuleIsAFailureOfTheTool(int exitCode, string standardError, string expected)
    {
        using var tool = new FakeTool().Complains(standardError);
        var result = await tool.Runner(exitCode).CheckAsync(tool.Home, Package(tool), Theorem);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.AreEqual(expected, result.Diagnostic);
        Assert.AreEqual("tool-error", result.Value!.Report.FailureKind);
        Assert.IsNull(JsonNode.Parse(result.Value.Raw)!["limit"]);
    }

    private static async Task<ToolCall<LeanCheck>> EndsWithoutAMessageAsync(FakeTool tool, string standardError, string? module = null)
    {
        var result = await tool.Complains(standardError).Runner(exitCode: 134).CheckAsync(tool.Home, Package(tool), Theorem, module: module);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.AreEqual("tool-error", result.Value!.Report.FailureKind, "The report stays with the failure.");
        Assert.AreEqual(standardError, result.Process!.StandardError);
        return result;
    }

    [TestMethod]
    [DataRow("first\nsecond\nthird\nfourth\n", ": first | second | third | fourth", DisplayName = "four lines")]
    [DataRow("first\n\nsecond\n  third\nfourth\nfifth\n", ": first | second | third | fourth ... (all of it is in lean.stderr.txt in the output directory of the rule)", DisplayName = "five lines")]
    [DataRow("", " without an error message.", DisplayName = "nothing")]
    [DataRow(" \n\n", " without an error message.", DisplayName = "only blanks")]
    public async Task EndWithoutAMessageIsExplainedByStandardError(string standardError, string expected)
    {
        using var tool = new FakeTool();
        Assert.AreEqual("Lean exited with code 134" + expected, (await EndsWithoutAMessageAsync(tool, standardError)).Diagnostic);
    }

    [TestMethod]
    public async Task GeneratedFilesAreNotNamedHoweverLeanWritesTheirPath()
    {
        using var tool = new FakeTool();
        var hull = Package(tool);
        var module = Path.Combine(tool.Home, "with blank", "hull.olean");
        var result = await EndsWithoutAMessageAsync(tool, $"  file: SelvageGenerated/Proof.lean\n{hull}:3:4: stopped\nin /private/link/Proof.lean:7:1\nfailed to write '{module}'\n", module);
        Assert.AreEqual("Lean exited with code 134: file: the generated proof file | the generated proof file:3:4: stopped | in the generated proof file | failed to write 'the generated proof file'", result.Diagnostic);
    }

    [TestMethod]
    [DataRow(400, false)]
    [DataRow(401, true)]
    public async Task RepeatedTextIsBounded(int length, bool cut)
    {
        // One character outside the basic plane is two units of a string and is never cut in half.
        using var tool = new FakeTool();
        var said = string.Concat(Enumerable.Repeat("\U0001F980", length));
        Assert.AreEqual("Lean exited with code 134: " + said[..800] + (cut ? " ... (all of it is in lean.stderr.txt in the output directory of the rule)" : ""),
            (await EndsWithoutAMessageAsync(tool, said + "\n")).Diagnostic);
    }

    [TestMethod]
    public async Task RepeatedTextIsOneLineWithoutControlCharacters()
    {
        using var tool = new FakeTool();
        var result = await EndsWithoutAMessageAsync(tool, "a\u2028b\u0085c\td\u000be\u001b[31m\u202ef\n");
        Assert.AreEqual("Lean exited with code 134: a | b | c d e [31m f", result.Diagnostic);
    }

    [TestMethod]
    public async Task ErrorCodeOverridesACompleteReport()
    {
        using var tool = new FakeTool().Prints(Output(EvidenceSamples.Raw()));
        var result = await tool.Runner(exitCode: 1).CheckAsync(tool.Home, Package(tool), Theorem);
        Assert.AreEqual(ToolOutcome.Failed, result.Outcome);
        Assert.AreEqual("Lean exited with code 1 without an error message.", result.Diagnostic);
        Assert.IsFalse(result.Value!.Report.Verified);
        Assert.AreEqual("tool-error", result.Value.Report.FailureKind);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task UnreadableOutputIsAnInvalidReport(int exitCode)
    {
        using var tool = new FakeTool().Prints("lake: build failed\n").Complains("error: toolchain broken\n");
        var result = await tool.Runner(exitCode).CheckAsync(tool.Home, Package(tool), Theorem);
        Assert.AreEqual(ToolOutcome.InvalidReport, result.Outcome);
        Assert.IsNull(result.Value);
        StringAssert.StartsWith(result.Diagnostic, $"Lean's output cannot be read (code {exitCode}): A message of Lean is no JSON: ");
        StringAssert.EndsWith(result.Diagnostic, "error: toolchain broken");
    }

    [TestMethod]
    public async Task ProofFileWithoutReportCommandsIsNotChecked()
    {
        using var tool = new FakeTool();
        var hull = Package(tool, report: "-- no report");
        var error = await Assert.ThrowsExactlyAsync<ArgumentException>(() => tool.Runner().CheckAsync(tool.Home, hull, Theorem));
        StringAssert.Contains(error.Message, "has no #check command");
        Assert.IsFalse(File.Exists(Path.Combine(tool.Home, "args.txt")), "Lean was not started.");
    }
}

/// <summary>Start, environment, working directory and cancellation before the start. What a time limit or a signal does is not tested (docs/status.md).</summary>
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
    }

    [TestMethod]
    public async Task WorkingDirectoryIsApplied()
    {
        using var tool = new FakeTool();
        var directory = Directory.CreateTempSubdirectory("selvage-cwd").FullName;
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
        var run = await ProcessRunner.RunAsync(Path.Combine(Path.GetTempPath(), "selvage-missing-" + Guid.NewGuid().ToString("N")), ["x"], null, TimeSpan.FromSeconds(5));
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

    /// <summary>Only a tool that ran to its end is asked what it says; the other ends have a text of their own.</summary>
    [TestMethod] // issue 487
    [DataRow(true, false, 0, null)]
    [DataRow(true, false, 3, "failed with 3")]
    [DataRow(true, true, -1, "Timeout after 7200 s in lake build; the process tree was terminated.")]
    [DataRow(false, false, -1, "lake build could not be started: no such file")]
    public void EveryEndOfARunHasATextOfItsOwn(bool started, bool timedOut, int exitCode, string? problem)
    {
        var run = new ProcessResult(exitCode, "", " no such file\n", timedOut, TimeSpan.FromHours(2), "lake build") { Started = started };
        var asked = 0;
        Assert.AreEqual(problem, run.Problem("lake build", r =>
        {
            asked++;
            return $"failed with {r.ExitCode}";
        }));
        Assert.AreEqual(run.Outcome == ToolOutcome.Failed ? 1 : 0, asked);
    }

    [TestMethod] // issue 485
    public async Task ACancelledRunStartsNothing()
    {
        using var tool = new FakeTool();
        var name = Path.GetFileNameWithoutExtension(tool.Executable);
        var before = ProcessRunner.Starts(name);

        await Assert.ThrowsAsync<OperationCanceledException>(() => ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMinutes(1), FakeTool.ExitCode(0), new CancellationToken(canceled: true)));
        Assert.AreEqual(before, ProcessRunner.Starts(name));
        Assert.IsFalse(tool.WasAsked);

        await ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMinutes(1), FakeTool.ExitCode(0), CancellationToken.None);
        Assert.AreEqual(before + 1, ProcessRunner.Starts(name), "The search finds the start.");
    }

    /// <summary>One line with its end has exactly as many characters as are kept.</summary>
    [TestMethod] // issue 486
    [DataRow(0, false, DisplayName = "The output, as much as is kept")]
    [DataRow(1, false, DisplayName = "The output, one character more")]
    [DataRow(1, true, DisplayName = "The error output, one character more")]
    public async Task AToolThatWritesMoreThanIsKeptIsEnded(int more, bool complains)
    {
        var text = new string('x', ProcessRunner.MostCharacters - 1 + more) + "\n";
        using var tool = complains ? new FakeTool().Prints("before\n").Complains(text) : new FakeTool().Prints(text);

        var run = await ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMinutes(5), FakeTool.ExitCode(0), CancellationToken.None);

        Assert.IsFalse(run.TimedOut);
        Assert.AreEqual(more > 0, run.WroteTooMuch);
        Assert.AreEqual(more > 0 ? ToolOutcome.Failed : ToolOutcome.Ok, run.Outcome);
        Assert.AreEqual(more > 0 ? "" : text, run.StandardOutput);
        Assert.AreEqual(more > 0 ? $"'{tool.Executable}' wrote more than 16 million characters and was ended." + (complains ? "\n" + new string('x', 1000) : "") : "", run.StandardError);
    }

    /// <summary>A line feed, a carriage return and both are one end of a line, and the last line gets one. Other characters that Unicode calls an end stay.</summary>
    [TestMethod] // issue 486
    [DataRow("a\r\nb\rc\nd", "a\nb\nc\nd\n")]
    [DataRow("a\u2028b\u0085c\n\n", "a\u2028b\u0085c\n\n")]
    public async Task EndsOfLinesAreLineFeeds(string written, string kept)
    {
        using var tool = new FakeTool().Prints(written);
        Assert.AreEqual(kept, (await ProcessRunner.RunAsync(tool.Executable, [], null, TimeSpan.FromMinutes(1), FakeTool.ExitCode(0), CancellationToken.None)).StandardOutput);
    }

    /// <summary>The output is in the file and nowhere else, and what was in the file before is gone.</summary>
    [TestMethod] // issue 486
    public async Task AToolWritesItsFileItself()
    {
        using var tool = new FakeTool().Prints("a\r\nb").Complains("error\n");
        var file = Path.Combine(tool.Home, "written.txt");
        File.WriteAllText(file, "a longer text from before");

        var run = await ProcessRunner.RunToFileAsync(file, tool.Executable, [], null, TimeSpan.FromMinutes(1), FakeTool.ExitCode(3), CancellationToken.None);

        Assert.AreEqual((3, "", "error\n"), (run.ExitCode, run.StandardOutput, run.StandardError));
        Assert.AreEqual("a\r\nb", File.ReadAllText(file));
    }

    /// <summary>The count of <c>selvage live status</c> missed the shared search processes.</summary>
    [TestMethod] // issue 486
    public void AnOpenProcessIsCountedToo()
    {
        using var tool = new FakeTool();
        var name = Path.GetFileNameWithoutExtension(tool.Executable);
        var before = ProcessRunner.Starts(name);

        using (var process = ProcessRunner.StartOpen(tool.Executable, [], tool.Home, FakeTool.ExitCode(5)))
        {
            Assert.IsNotNull(process);
            process.StandardInput.Close();
            process.WaitForExit();
            Assert.AreEqual(5, process.ExitCode);
        }

        Assert.AreEqual(before + 1, ProcessRunner.Starts(name));
        Assert.IsNull(ProcessRunner.StartOpen(tool.Executable, [], Path.Combine(tool.Home, "does-not-exist")));
        Assert.AreEqual(before + 1, ProcessRunner.Starts(name), "What could not be started is not counted.");
    }

    /// <summary>The system ends a child with its parent. macOS cannot, and only the live service goes on.</summary>
    [TestMethod] // issue 485
    public void AChildEndsWithSelvageAndHoldsNoOutputOfItsCaller()
    {
        foreach (var outlives in new[] { false, true })
        {
            var start = ProcessRunner.StartInfo("tool", ["a"], null, null, outlives);
            Assert.IsNotNull(start.InheritedHandles);
            Assert.IsEmpty(start.InheritedHandles);
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
            {
                Assert.AreEqual(!outlives, start.KillOnParentExit);
            }
        }
    }
}

/// <summary>
/// The decoder of the original report: which output of Lean counts as a proof of the required
/// statement, and that every other output does not. No process is needed.
/// </summary>
[TestClass]
public sealed class LeanReportDecoderTests
{
    private const string Space = "SelvageGenerated.I01";
    private const string Theorem = Space + ".required";
    private const string Statement = Theorem + " : " + Space + ".contract.Obligation " + Space + ".Extracted.body";
    private static readonly string Sha = new('b', 64);
    private static readonly string Digest = $"def {Space}.proofSha256 : String :=\n\"{Sha}\"";
    private const string Axioms = "'" + Theorem + "' depends on axioms: [propext, Classical.choice,\n Quot.sound]";

    private static string Report(string statement = Statement, string? digest = null, string axioms = Axioms, params string[] more)
        => EvidenceSamples.Report(Theorem, 0,
        [
            EvidenceSamples.Message("information", 40, statement), EvidenceSamples.Message("information", 41, digest ?? Digest),
            EvidenceSamples.Message("information", 42, axioms), .. more,
        ]);

    private static void AssertRejected(string expected, string raw)
        => StringAssert.StartsWith(Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(raw)).Message, expected);

    // issue 293
    [TestMethod]
    [DataRow("ObligationWithCalls", "")]
    [DataRow("ThrowingWithCalls", Space + ".asked ")]
    public void CallStatementBindsTheTableToTheRule(string relation, string asked)
    {
        string Checked(string table) => $"{Theorem} : {Space}.contract.{relation} {asked}{table}.calls {Space}.Extracted.body";
        var report = LeanRunner.Decode(Report(Checked(Space)));
        Assert.IsTrue(report.Verified);
        Assert.AreEqual(Checked(Space), report.Statement);
        Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(Report(Checked("Other"))));
    }

    [TestMethod]
    public void CompleteReportIsAProofOfTheRequiredStatement()
    {
        var report = LeanRunner.Decode(Report());
        Assert.IsTrue(report.Verified);
        Assert.AreEqual(Theorem, report.Theorem);
        Assert.AreEqual(Statement, report.Statement);
        Assert.AreEqual(Statement, LeanRunner.RequiredStatement(Theorem));
        Assert.AreEqual(Sha, report.ProofSha256);
        CollectionAssert.AreEqual(new[] { "Classical.choice", "Quot.sound", "propext" }, report.Axioms.ToArray());
        Assert.IsNull(report.FailureKind);
    }

    [TestMethod]
    public void LineBreaksOfLeansPrinterDoNotChangeTheStatement()
        => Assert.IsTrue(LeanRunner.Decode(Report(statement: Statement.Replace(" SelvageGenerated.I01.Extracted", "\n  SelvageGenerated.I01.Extracted"))).Verified);

    [TestMethod]
    public void ProofWithoutAxiomsNamesNone()
        => Assert.IsEmpty(LeanRunner.Decode(Report(axioms: $"'{Theorem}' does not depend on any axioms")).Axioms);

    /// <summary>Such a line would throw only when somebody reads it, as something else than an unreadable report.</summary>
    [TestMethod]
    public void NameThatStandsTwiceInALineIsNoReport()
    {
        const string once = "{\"severity\": \"information\", \"data\": \"no position\"}";
        Assert.IsTrue(LeanRunner.Decode(Report(more: once)).Verified);
        Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(Report(more: once.Replace("\"data\"", "\"severity\": \"error\", \"data\""))));
    }

    /// <summary>What Lean 4.37.1 printed for two questions of one command: the first ended with used-up heartbeats, and the kernel never got it.</summary>
    [TestMethod]
    public void QuestionOnWhichLeanGaveUpIsNotProvenAndItsNeighbourIs()
    {
        const string space = "SelvageGenerated.OF72991A6C";
        static string Asked(int offset) => $"Program.NeverReached {space}.contract {space}.Extracted.body 100663298 {offset}";
        static string Printed(int offset) => $"{space}.unreached{offset} : Program.NeverReached {space}.contract\n  {space}.Extracted.body 100663298 {offset}";
        const string gaveUp = "(deterministic) timeout at `whnf`, maximum number of heartbeats (200000) has been reached\n\nNote: Use `set_option maxHeartbeats <num>` to set the limit.";
        string[] messages =
        [
            EvidenceSamples.Message("error", 192, gaveUp),
            EvidenceSamples.Message("information", 195, Printed(107)),
            EvidenceSamples.Message("information", 196, $"'{space}.unreached107' does not depend on any axioms"),
            EvidenceSamples.Message("information", 198, Printed(112)),
            EvidenceSamples.Message("information", 199, $"'{space}.unreached112' does not depend on any axioms"),
            EvidenceSamples.Message("information", 200, $"The kernel holds {space}.unreached112"),
        ];
        bool Proven(int offset, string output) => LeanRunner.Proves(output, $"{space}.unreached{offset}", Asked(offset), ["propext"]);
        var printed = string.Join('\n', messages);
        Assert.IsFalse(Proven(107, printed));
        Assert.IsTrue(Proven(112, printed), "The error belongs to the other question.");
    }

    // issue 202
    [TestMethod]
    public async Task PartWithoutAnAnswerIsAskedOnceMoreOnItsOwn()
    {
        static string Said(string name, bool held = true) => string.Join('\n', new[]
        {
            EvidenceSamples.Message("information", 1, $"{name} : S {name}"), EvidenceSamples.Message("information", 2, $"'{name}' does not depend on any axioms"),
            held ? EvidenceSamples.Message("information", 3, $"The kernel holds {name}") : EvidenceSamples.Message("error", 1, "(deterministic) timeout at `whnf`"),
        }) + "\n";

        async Task<(string Answers, string Asked)> Run(string output, int count, Func<int, string>? alone = null)
        {
            using var tool = new FakeTool().Prints(output);
            var asked = new List<string>();
            var file = Path.Combine(tool.Home, "part.lean");
            var answers = await tool.Runner().EachProvenAsync(tool.Home, file, count, which =>
            {
                asked.Add(string.Join(',', which));
                if (which.Count == 1 && count > 1)
                {
                    tool.Prints(alone!(which[0]));
                }

                return ("-- " + asked[^1], [.. which.Select(i => ($"T{i}", $"S T{i}"))]);
            }, []);
            Assert.AreEqual("-- " + asked[^1], File.ReadAllText(file));
            return (string.Join(',', answers), string.Join(' ', asked));
        }

        Assert.AreEqual(("True,False,True", "0,1,2"), await Run(Said("T0") + Said("T1", held: false) + Said("T2"), 3), "A refusal is an answer, also one of used-up heartbeats.");
        Assert.AreEqual(("True,True,False", "0,1,2 1 2"), await Run(Said("T0") + "{\"severity\": \"infor", 3, i => i == 1 ? Said("T1") : ""), "Neither attempt has an answer for the last part.");
        Assert.AreEqual(("False", "0"), await Run("", 1), "Alone it was asked already.");
        Assert.AreEqual(("False,False", "0,1 0 1"), await Run("no JSON\n", 2, _ => "no JSON\n"));
    }

    [TestMethod]
    public void EveryQuestionEndsWithTheThreeCommandsWhoseOutputIsRead()
        => Assert.AreEqual("#check (N.t : 1 = 1)\n#print axioms N.t\nrun_cmd if let some (.thmInfo _) := (← Lean.getEnv).checked.get.find? `N.t then Lean.logInfo \"The kernel holds N.t\"\n",
            LeanRunner.Asking("N.t", "1 = 1"));

    [TestMethod]
    public void WarningsAndOtherLinesDoNotDisturbTheReport()
        => Assert.IsTrue(LeanRunner.Decode(Report(more:
        [
            EvidenceSamples.Message("warning", 40, "unused variable"), EvidenceSamples.Message("information", 12, "Try this"), "{\"severity\": \"information\", \"data\": \"no position\"}",
        ])).Verified);

    [TestMethod]
    [DataRow(Theorem + " : True", DisplayName = "other statement")]
    [DataRow("SelvageGenerated.I02.required : SelvageGenerated.I02.contract.Obligation SelvageGenerated.I02.Extracted.body", DisplayName = "other theorem")]
    [DataRow(Theorem + " : " + Space + ".contract.Obligation SelvageGenerated.I02.Extracted.body", DisplayName = "body of another method")]
    [DataRow(Theorem + " : SelvageGenerated.I02.contract.Obligation " + Space + ".Extracted.body", DisplayName = "contract of another rule")]
    [DataRow(Statement + " ∨ True", DisplayName = "weakened statement")]
    [DataRow("", DisplayName = "empty statement")]
    public void ProofOfAnotherStatementIsNotRead(string statement)
        => AssertRejected("The statement checked is not the required one.", Report(statement: statement));

    [TestMethod]
    public void DigestMustBelongToTheExtractionOfTheRule()
    {
        const string expected = "The digest of the proof file has an unknown format or belongs to a different rule.";
        AssertRejected(expected, Report(digest: Digest.Replace("I01", "I02")));
        AssertRejected(expected, Report(digest: Digest.Replace(Sha, "abc")));
        AssertRejected(expected, Report(digest: Digest.Replace(Sha, Sha.ToUpperInvariant())));
    }

    [TestMethod]
    public void PreconditionCanBeMetOnlyIfTheReportStatesAndProvesIt()
    {
        static string With(string statement, string axioms) => Report(more: [EvidenceSamples.Message("information", 43, statement), EvidenceSamples.Message("information", 44, axioms)]);
        const string values = Space + ".satisfiable : " + Space + ".contract.Satisfiable";
        const string none = "'" + Space + ".satisfiable' does not depend on any axioms";
        Assert.IsFalse(LeanRunner.Decode(Report()).Satisfiable);
        Assert.IsTrue(LeanRunner.Decode(With(values, none)).Satisfiable);
        Assert.IsTrue(LeanRunner.Decode(With(values + "\n  " + Space + ".Extracted.body", none)).Satisfiable);
        CollectionAssert.Contains(LeanRunner.Decode(With(values, "'" + Space + ".satisfiable' depends on axioms: [sorryAx, propext]")).Axioms.ToList(), "sorryAx", "Its axioms count as well.");

        const string other = "The statement about the precondition is not the required one.";
        AssertRejected(other, With(Space + ".satisfiable : True", none));
        AssertRejected(other, With(values.Replace("I01.contract", "I02.contract"), none));
        AssertRejected("The axiom list has an unknown format or names a different theorem.", With(values, none.Replace("satisfiable", "required")));
        AssertRejected("Lean's output names 0 axiom lists.", Report(more: EvidenceSamples.Message("information", 43, values)));
    }

    // issue 352
    [TestMethod]
    public void RuleIsIndependentOfOtherThreadsOnlyIfTheReportStatesAndProvesIt()
    {
        static string With(int line, params string[] more) => Report(more: [.. more.Select((m, i) => EvidenceSamples.Message("information", line + i, m))]);
        const string values = Space + ".satisfiable : " + Space + ".contract.Satisfiable";
        const string met = "'" + Space + ".satisfiable' does not depend on any axioms";
        const string threads = Space + ".independent : Selvage.Program.Independent " + Space + ".Extracted.body";
        const string none = "'" + Space + ".independent' does not depend on any axioms";
        Assert.IsFalse(LeanRunner.Decode(With(43, values, met)).Independent);
        var both = LeanRunner.Decode(With(43, values, met, threads, none));
        Assert.IsTrue(both is { Independent: true, Satisfiable: true });
        Assert.IsTrue(LeanRunner.Decode(With(43, threads.Replace("Selvage.Program", "Program"), none)) is { Independent: true, Satisfiable: false });
        CollectionAssert.Contains(LeanRunner.Decode(With(43, threads, "'" + Space + ".independent' depends on axioms: [sorryAx]")).Axioms.ToList(), "sorryAx", "Its axioms count as well.");

        AssertRejected("The statement about other threads is not the required one.", With(43, Space + ".independent : True", none));
        AssertRejected("The statement about other threads is not the required one.", With(43, threads.Replace("I01.Extracted", "I02.Extracted"), none));
        AssertRejected("The axiom list has an unknown format or names a different theorem.", With(43, threads, met));
        AssertRejected("Lean's output says something behind the statements that are required.", With(43, values, met, threads, none, threads));
        AssertRejected("Lean's output says something behind the statements that are required.", With(43, "SelvageGenerated.I02.independent : True"));
    }

    [TestMethod]
    public void AxiomListMustBelongToTheTheorem()
    {
        const string expected = "The axiom list has an unknown format or names a different theorem.";
        AssertRejected(expected, Report(axioms: Axioms.Replace("I01", "I02")));
        AssertRejected(expected, Report(axioms: "depends on axioms"));
    }

    [TestMethod]
    public void EachReportMessageMustOccurExactlyOnce()
    {
        AssertRejected("Lean's output names 0 statements.", EvidenceSamples.Report(Theorem, 0));
        AssertRejected("Lean's output names 0 proof file digests.", EvidenceSamples.Report(Theorem, 0, EvidenceSamples.Message("information", 40, Statement)));
        AssertRejected("Lean's output names 0 axiom lists.",
            EvidenceSamples.Report(Theorem, 0, EvidenceSamples.Message("information", 40, Statement), EvidenceSamples.Message("information", 41, Digest)));
        AssertRejected("Lean's output names 2 statements.", Report(more: EvidenceSamples.Message("information", 40, Statement)));
    }

    [TestMethod]
    [DataRow("Tactic.unsolvedGoals", "anything", "unsolved-goal")]
    [DataRow("[anonymous]", "unsolved goals\n⊢ False", "unsolved-goal")]
    [DataRow("[anonymous]", "maximum recursion depth has been reached", "resource-limit")]
    [DataRow("[anonymous]", "maximum number of heartbeats (200000) has been reached", "resource-limit")]
    [DataRow("[anonymous]", "(kernel) deterministic timeout", "resource-limit")]
    [DataRow("[anonymous]", "`simp` failed: maximum number of steps exceeded", "resource-limit")]
    [DataRow("[anonymous]", "(kernel) excessive memory consumption detected at 'expression equality test'", "memory-limit")]
    [DataRow("[anonymous]", "(kernel) deep recursion detected, use `set_option maxRecDepth <num>` to increase the limit", "resource-limit", DisplayName = "depth of the kernel")] // issue 575
    [DataRow("[anonymous]", "Type mismatch", "elaboration-error")]
    public void FirstErrorOfLeanDecidesTheKindOfFailure(string kind, string message, string expected)
    {
        var first = JsonNode.Parse(EvidenceSamples.Message("error", 7, message))!;
        first["kind"] = kind;
        // The error outweighs a complete report and exit code zero; later errors do not change the kind.
        var report = LeanRunner.Decode(Report(more: [first.ToJsonString(), EvidenceSamples.Message("error", 9, "later")]));
        Assert.IsFalse(report.Verified);
        Assert.AreEqual(expected, report.FailureKind);
        Assert.AreEqual(message, report.FailureMessage);
        Assert.AreEqual("SelvageGenerated/Proof.lean", report.FailureFile);
        Assert.AreEqual(7, report.FailureLine);
        Assert.AreEqual("lean", report.Stage);
        Assert.IsNull(report.Statement);
    }

    [TestMethod]
    [DataRow(137, DisplayName = "ended from outside")]
    [DataRow(136)]
    [DataRow(1)]
    public void EndWithoutAMessageIsAFailureOfTheTool(int exitCode)
    {
        // Also code 137 is none of the limits of Lean: whoever ended the process, it says nothing about the rule (issue 575).
        var report = LeanRunner.Decode(EvidenceSamples.Report(Theorem, exitCode));
        Assert.IsFalse(report.Verified);
        Assert.AreEqual("tool-error", report.FailureKind);
    }

    // issue 575
    [TestMethod]
    public void LimitInAReportCountsOnlyForARunThatEndedWithAnError()
    {
        static string With(string raw, string limit)
        {
            var report = JsonNode.Parse(raw)!;
            report["limit"] = limit;
            return report.ToJsonString();
        }

        Assert.IsTrue(LeanRunner.Decode(With(Report(), LeanRunnerTests.PassedMemory)).Verified);
        Assert.AreEqual("unsolved-goal", LeanRunner.Decode(With(EvidenceSamples.Raw(failureKind: "unsolved-goal"), LeanRunnerTests.PassedMemory)).FailureKind, "A message of Lean says more.");
        Assert.AreEqual("tool-error", LeanRunner.Decode(With(EvidenceSamples.Raw(failureKind: "tool-error"), "something else")).FailureKind);
    }

    [TestMethod]
    public void ErrorWithoutDetailsIsStillAFailure()
    {
        var report = LeanRunner.Decode(EvidenceSamples.Report(Theorem, 1, "{\"severity\": \"error\"}"));
        Assert.IsFalse(report.Verified);
        Assert.AreEqual("elaboration-error", report.FailureKind);
        Assert.AreEqual("", report.FailureMessage);
        Assert.IsNull(report.FailureFile);
        Assert.IsNull(report.FailureLine);
    }

    [TestMethod]
    [DataRow("", "The report is no JSON: ", DisplayName = "empty")]
    [DataRow("lean: error", "The report is no JSON: ", DisplayName = "not JSON")]
    [DataRow("[]", "The report is not an object.", DisplayName = "not an object")]
    [DataRow("{\"schema\": \"selvage.lean-run/1\", \"schema\": \"selvage.lean-run/1\"}", "The report is no JSON: ", DisplayName = "duplicate field")]
    [DataRow("{\"schema\": \"selvage.lean-run/2\"}", "Report schema 'selvage.lean-run/2' is not supported; expected selvage.lean-run/1.", DisplayName = "other schema")]
    [DataRow("{\"schema\": 2, \"result\": \"verified\"}", "Report schema '' is not supported", DisplayName = "report from before ADR-04")]
    public void ForeignReportIsNotRead(string raw, string expected) => AssertRejected(expected, raw);

    [TestMethod]
    [DataRow("theorem")]
    [DataRow("checkLine")]
    [DataRow("exitCode")]
    [DataRow("output")]
    public void EveryFieldOfTheReportIsRequired(string field)
    {
        var raw = JsonNode.Parse(Report())!.AsObject();
        raw.Remove(field);
        AssertRejected(field + " is missing.", raw.ToJsonString());
        raw[field] = new JsonArray();
        AssertRejected(field + " is missing.", raw.ToJsonString());
    }

    [TestMethod]
    public void MessageThatIsNoObjectIsNotSkipped()
    {
        AssertRejected("A message of Lean is not an object.", Report(more: "7"));
        AssertRejected("A message of Lean is no JSON: ", Report(more: "warning: text"));
    }
}
