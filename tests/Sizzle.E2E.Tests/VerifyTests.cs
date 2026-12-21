using Sizzle.Cli.Pipeline;
using Sizzle.Evidence;

namespace Sizzle.E2E.Tests;

/// <summary>verify against the real prover: proven, refuted and open rules, and what the run leaves on disk.</summary>
[TestClass]
public sealed class VerifyTests
{
    private static JobEvidence ReadEvidence(string outDir, string rule)
        => EvidenceJson.Read<JobEvidence>(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), rule, "evidence.json")));

    private static string ProverThatHangsInVerify()
    {
        var directory = E2E.NewDirectory("hanging-prover");
        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(directory, "hanging-leancil.cmd");
            File.WriteAllText(script, string.Join("\r\n",
                "@echo off",
                "if \"%~1\"==\"verify\" (ping -n 600 127.0.0.1 > nul & exit /b 1)",
                "if defined SIZZLE_LEANCIL (\"%SIZZLE_LEANCIL%\" %*) else (leancil %*)",
                "exit /b %ERRORLEVEL%") + "\r\n");
            return script;
        }

        var shell = Path.Combine(directory, "hanging-leancil");
        File.WriteAllText(shell, string.Join("\n",
            "#!/bin/sh",
            "if [ \"$1\" = verify ]; then exec sleep 600; fi",
            "exec \"${SIZZLE_LEANCIL:-leancil}\" \"$@\"") + "\n");
        File.SetUnixFileMode(shell, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return shell;
    }

    private static string DiagnosticLine(CliResult run, string code)
        => run.Out.Split('\n').Single(l => l.Contains(code, StringComparison.Ordinal)).TrimEnd();

    [TestMethod]
    public async Task SampleWithCorrectMethodsIsProvenAndReleased()
    {
        var sample = await Shared.SampleAsync();
        var result = E2E.ReadResult(sample.OutDir);
        var allowed = E2E.ReadJson(E2E.LockPath)["allowedAxioms"]!.AsArray().Select(a => a!.GetValue<string>()).ToList();
        var delivered = Hashing.Sha256File(sample.Fixture.AssemblyPath);

        Assert.AreEqual(0, sample.Run.ExitCode, sample.Run.ToString());
        Assert.IsTrue(result.Released);
        Assert.AreEqual(0, result.ExitCode);
        Assert.IsEmpty(result.Problems);
        Assert.HasCount(2, result.Results);
        foreach (var rule in result.Results)
        {
            Assert.AreEqual(ResultStatus.Proven, rule.Status, rule.Reason);
            Assert.AreEqual("SIZ0000", rule.Code);
            Assert.AreEqual(EvidenceLevel.Cil, rule.Level);
            Assert.AreEqual(delivered, rule.Subject!.AssemblySha256, "The proof is bound to the bytes of the built assembly.");
            Assert.AreEqual("net11.0", rule.Subject.TargetFramework);
            Assert.IsTrue(rule.Axioms.All(allowed.Contains), string.Join(", ", rule.Axioms));
            Assert.AreEqual("SizzleGenerated", rule.ProofSource);
            Assert.AreEqual(0, rule.ApplicationProofFiles);
            StringAssert.Contains(sample.Run.Out, $"[{rule.Rule}]");
        }

        CollectionAssert.AreEquivalent(new[] { "Outstanding", "Pick" }, result.Results.Select(r => r.Title).ToList());
    }

    [TestMethod]
    public async Task ProvenRuleLeavesEvidenceHullAndReports()
    {
        var sample = await Shared.SampleAsync();
        var profile = E2E.ProfileDirectory(sample.OutDir);
        var rule = E2E.ReadResult(sample.OutDir).Results.Single(r => r.Title == "Outstanding");
        var job = Path.Combine(profile, rule.Rule);
        var evidence = ReadEvidence(sample.OutDir, rule.Rule);

        Assert.IsTrue(evidence.Verifier!.Verified);
        Assert.AreEqual(evidence.HullTheorem, evidence.Verifier.Theorem);
        Assert.AreEqual(rule.Subject!.Signature, evidence.Verifier.Entry);
        Assert.AreEqual(Hashing.Sha256Hex(File.ReadAllText(Path.Combine(job, "verify.raw.json"))), evidence.RawReportSha256);
        Assert.AreEqual(Hashing.Sha256Hex(File.ReadAllText(Path.Combine(job, "hull.lean"))), evidence.HullSha256);
        var hull = File.ReadAllText(Path.Combine(job, "hull.lean"));
        StringAssert.Contains(hull, $"namespace SizzleGenerated.{rule.Rule}");
        StringAssert.Contains(hull, "theorem required : contract.Obligation Extracted.program 0");
        Assert.IsFalse(hull.Contains("sorry", StringComparison.Ordinal) || hull.Contains("axiom ", StringComparison.Ordinal), "The generated proof uses no escape hatch.");
        Assert.IsTrue(File.Exists(Path.Combine(E2E.ProofRoot, "SizzleGenerated", rule.Rule + ".lean")), "The proof is generated into the proof package.");
        Assert.AreEqual(VerifyPipeline.ProofTreeDigest(E2E.ProofRoot), evidence.ProofTreeSha256);
        Assert.IsGreaterThan(0, evidence.Observations!.InDomain);
        Assert.IsNull(evidence.Observations.Counterexample);
        Assert.IsNull(evidence.Failure);
        Assert.AreEqual(false, evidence.FreshProof);
        Assert.IsTrue(File.Exists(Path.Combine(job, "subject.json")));
        Assert.IsTrue(File.Exists(Path.Combine(job, "extraction", "identity.json")));

        var catalog = CatalogLoader.Load(File.ReadAllText(Path.Combine(profile, "catalog.generated.json")));
        Assert.IsTrue(catalog.Ok, string.Join("; ", catalog.Errors));
        Assert.AreEqual(evidence.CatalogVersion, catalog.Catalog!.CatalogVersion);
        StringAssert.Contains(File.ReadAllText(Path.Combine(profile, "contract.ir.json")), rule.Rule);
        StringAssert.Contains(File.ReadAllText(Path.Combine(profile, "report.md")), rule.Rule);
        Assert.IsNotNull(E2E.ReadJson(Path.Combine(profile, "report.sarif"))["runs"]);
    }

    [TestMethod]
    public async Task BrokenVariantIsRefutedWithNamedInputsAtTheReturnStatement()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SIZ2001");
        StringAssert.StartsWith(line, fixture.SourcePath + "(14,", "The diagnostic points at the return statement that produced the value.");
        StringAssert.Contains(line, "error SIZ2001");
        StringAssert.Contains(line, "total = 0, paid = 1");
        StringAssert.Contains(line, "-1");
        StringAssert.Contains(line, "Outstanding");
        StringAssert.Contains(line, "(long result) => result >= 0L");
        StringAssert.Contains(line, fixture.SourcePath + "(11,", "The violated postcondition is named with its location.");

        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Refuted, rule.Status);
        Assert.AreEqual(Codes.Refuted, rule.Code);
        CollectionAssert.AreEqual(new[] { "0", "1" }, rule.Counterexample!.Args);
        Assert.AreEqual("-1", rule.Counterexample.Actual);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "verify.raw.json")), "A refuted rule needs no proof attempt.");

        // A second run replaces the evidence of the first; the text format names the counterexample as well.
        var leftover = Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "leftover.txt");
        File.WriteAllText(leftover, "from the first run");
        var text = await fixture.RunAsync("verify", outDir);
        Assert.IsFalse(File.Exists(leftover), "Each run starts the evidence directory of a rule from scratch.");
        Assert.AreEqual(ExitCodes.Refuted, text.ExitCode, text.ToString());
        StringAssert.Contains(text.Out, "SIZ2001");
        StringAssert.Contains(text.Out, "(0, 1) -> -1");
    }

    [TestMethod]
    public async Task MethodOutsideTheAutomationStaysOpen()
    {
        var fixture = Fixture.Create("Open", Sources.Open);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SIZ3001");
        StringAssert.StartsWith(line, fixture.SourcePath + "(8,24)", "An open rule is reported at the method.");
        StringAssert.Contains(line, "SumTo");
        StringAssert.Contains(line, "long s = 0;");
        var result = E2E.ReadResult(outDir);
        Assert.AreEqual(ResultStatus.Unknown, result.Results.Single().Status);
        Assert.AreEqual(Codes.ProofOpen, result.Results.Single().Code);
        Assert.AreEqual(EvidenceLevel.None, result.Results.Single().Level);
        Assert.IsFalse(result.Released);
    }

    [TestMethod]
    public async Task RefutedOutranksOpenAndAnUncheckedRuleIsAnError()
    {
        var fixture = Fixture.Create("Mixed", Sources.Mixed);
        var all = fixture.NewOut("all");

        var run = await fixture.RunAsync("verify", all);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(all).Results;
        var refuted = results.Single(r => r.Title == "Outstanding");
        var open = results.Single(r => r.Title == "SumTo");
        Assert.AreEqual(ResultStatus.Refuted, refuted.Status);
        Assert.AreEqual(ResultStatus.Unknown, open.Status);

        // Only one rule checked: the other required rule has no result, which is an error, not a pass.
        var partial = fixture.NewOut("partial");
        var only = await fixture.RunAsync("verify", partial, "--rule", refuted.Rule);
        Assert.AreEqual(ExitCodes.TechnicalError, only.ExitCode, only.ToString());
        var missing = E2E.ReadResult(partial).Results.Single(r => r.Rule == open.Rule);
        Assert.AreEqual(Codes.MissingResult, missing.Code);
        Assert.AreEqual(ResultStatus.Error, missing.Status);
        Assert.IsFalse(Directory.Exists(Path.Combine(E2E.ProfileDirectory(partial), open.Rule)));
        Assert.AreEqual(ResultStatus.Refuted, E2E.ReadResult(partial).Results.Single(r => r.Rule == refuted.Rule).Status);
    }

    [TestMethod]
    public async Task RenamedMethodLeavesNoStaleEvidenceBehind()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();
        var first = await fixture.RunAsync("verify", outDir);
        var before = E2E.ReadResult(outDir).Results.Single().Rule;
        var unrelated = Path.Combine(E2E.ProfileDirectory(outDir), "notes");
        Directory.CreateDirectory(unrelated);

        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken, method: "Remaining"));
        var second = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(ExitCodes.Refuted, first.ExitCode, first.ToString());
        Assert.AreEqual(ExitCodes.Refuted, second.ExitCode, second.ToString());
        var after = E2E.ReadResult(outDir);
        Assert.AreNotEqual(before, after.Results.Single().Rule);
        Assert.AreEqual("Remaining", after.Results.Single().Title);
        Assert.IsEmpty(after.Problems, "Evidence of the removed rule must not linger as a stray result.");
        Assert.IsFalse(Directory.Exists(Path.Combine(E2E.ProfileDirectory(outDir), before)));
        Assert.IsTrue(Directory.Exists(unrelated), "Only evidence directories are cleaned up.");
    }

    [TestMethod]
    public async Task TransitionMethodIsProven()
    {
        var fixture = Fixture.Create("Door", Sources.Door());
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual("", run.Out.Trim(), "Proven rules produce no build diagnostic.");
        var result = E2E.ReadResult(outDir);
        Assert.IsTrue(result.Released);
        Assert.AreEqual(ResultStatus.Proven, result.Results.Single().Status);
        Assert.AreEqual("Step", result.Results.Single().Title);
    }

    [TestMethod]
    public async Task BrokenTransitionIsRefutedWithStateAndAction()
    {
        var fixture = Fixture.Create("Door", Sources.Door(Sources.DoorBroken));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SIZ2001");
        StringAssert.StartsWith(line, fixture.SourcePath + "(19,");
        StringAssert.Contains(line, "state = 0, action = 0");
        StringAssert.Contains(line, "action == 0 ? 1 - state : state");
        StringAssert.Contains(line, fixture.SourcePath + "(11,", "The expected step is named with its location.");
        var counter = E2E.ReadResult(outDir).Results.Single().Counterexample!;
        CollectionAssert.AreEqual(new[] { "0", "0" }, counter.Args);
        Assert.AreEqual("0", counter.Actual);
    }

    [TestMethod]
    public async Task WithoutProbingABrokenMethodIsNotProvenByTheProver()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--no-probe");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unknown, rule.Status);
        Assert.AreEqual(Codes.ProofOpen, rule.Code);
        Assert.AreEqual(rule.Rule + ".lean", rule.SourceFile);
        var job = Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule);
        var evidence = ReadEvidence(outDir, rule.Rule);
        Assert.IsNull(evidence.Observations, "No probing happened.");
        Assert.IsFalse(evidence.Verifier!.Verified, "The prover itself rejected the proof of the false statement.");
        Assert.IsTrue(File.Exists(Path.Combine(job, "verify.raw.json")));
        Assert.IsTrue(File.Exists(Path.Combine(job, "verify.stderr.txt")));
    }

    [TestMethod]
    public async Task WithoutProbingAProofAloneIsNoRelease()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.Fixture.NewOut("no-probe");

        var run = await sample.Fixture.RunAsync("verify", outDir, "--no-probe");

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.IsFalse(result.Released);
        Assert.IsTrue(result.Results.All(r => r.Code == Codes.EmptyDomain && r.Status == ResultStatus.Error), run.Out);
    }

    [TestMethod]
    public async Task ZeroTimeBudgetLeavesTheRuleOpenAtExtraction()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--timeout", "0");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unknown, rule.Status);
        Assert.AreEqual(Codes.Timeout, rule.Code);
        StringAssert.Contains(rule.Reason, "leancil extract");
    }

    [TestMethod]
    public async Task ProverTimeoutLeavesTheRuleOpenAndIsNeverAProof()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();

        // Extraction and probing fit into the budget. How long a real proof takes depends on the machine
        // and on the state of the library cache, so the prover used here hangs in "verify" and passes
        // every other call on to the real one.
        var run = await fixture.RunAsync("verify", outDir, "--fresh", "--timeout", "12", "--leancil", ProverThatHangsInVerify());

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unknown, rule.Status);
        Assert.AreEqual(Codes.Timeout, rule.Code);
        StringAssert.Contains(rule.Reason, "leancil verify");
        var evidence = ReadEvidence(outDir, rule.Rule);
        Assert.IsNotNull(evidence.HullSha256, "The run got as far as the proof attempt.");
        Assert.IsNull(evidence.Verifier);
        Assert.AreEqual(true, evidence.FreshProof);
    }

    [TestMethod]
    public async Task ProbeTimeoutIsATechnicalErrorWithTheProbeErrorInTheEvidence()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        var output = new StringWriter();
        var options = new VerifyOptions
        {
            Projects = [fixture.ProjectPath],
            LockPath = E2E.LockPath,
            Profile = E2E.Profile,
            ProofRoot = E2E.ProofRoot,
            OutDir = outDir,
            ProbeTimeout = TimeSpan.Zero,
            Out = output,
        };

        var code = await Cli.InToolEnvironmentAsync(() => VerifyPipeline.RunAsync(options));

        Assert.AreEqual(ExitCodes.TechnicalError, code, output.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.ToolFailure, rule.Code);
        Assert.AreEqual(ResultStatus.Error, rule.Status);
        var evidence = ReadEvidence(outDir, rule.Rule);
        Assert.IsNotNull(evidence.Observations!.ProbeError);
        Assert.IsNull(evidence.Verifier, "Without observations no proof is attempted.");
    }

    [TestMethod]
    public async Task MissingProverIsReportedAsMissingComponentAndFirstRunIsAnnounced()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var missingTool = Path.Combine(E2E.NewDirectory("no-tool"), "leancil");
        var emptyCache = new Dictionary<string, string?> { ["LEANCIL_CACHE_DIR"] = E2E.NewDirectory("empty-cache") };
        var absentCache = new Dictionary<string, string?> { ["LEANCIL_CACHE_DIR"] = Path.Combine(E2E.NewDirectory("absent-cache"), "none") };

        var announced = await Cli.RunAsync(emptyCache, fixture.Args("verify", fixture.NewOut("a"), "--leancil", missingTool));
        var alsoAnnounced = await Cli.RunAsync(absentCache, fixture.Args("verify", fixture.NewOut("b"), "--leancil", missingTool));
        var longBudget = fixture.NewOut("c");
        var silent = await Cli.RunAsync(emptyCache, fixture.Args("verify", longBudget, "--leancil", missingTool, "--timeout", "7200"));
        var filled = await fixture.RunAsync("verify", fixture.NewOut("d"), "--leancil", missingTool);

        foreach (var run in new[] { announced, alsoAnnounced, silent, filled })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, Codes.MissingComponent);
        }

        var rule = E2E.ReadResult(longBudget).Results.Single();
        Assert.AreEqual(Codes.MissingComponent, rule.Code);
        Assert.IsNull(rule.Tool, "Without the prover there is no tool identity.");
        Assert.IsNotNull(rule.Subject, "The assembly was identified before the prover was needed.");

        // With an empty library cache and an ordinary budget the run announces the one-time build of
        // the library; with a budget that already covers it, or with a filled cache, it does not.
        static int Lines(CliResult run) => run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.AreEqual(Lines(filled), Lines(silent));
        Assert.AreEqual(Lines(filled) + 1, Lines(announced));
        Assert.AreEqual(Lines(filled) + 1, Lines(alsoAnnounced));
        StringAssert.Contains(announced.Out.Split('\n')[0], "LeanCIL");
    }

    [TestMethod]
    public async Task WithoutSizzleHomeTheDefaultLibraryCacheIsUsedAndAMissingProverStillFails()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var environment = new Dictionary<string, string?>
        {
            ["SIZZLE_HOME"] = Path.Combine(E2E.NewDirectory("no-home"), "none"),
            ["LEANCIL_CACHE_DIR"] = null,
        };

        var run = await Cli.RunAsync(environment, fixture.Args("verify", fixture.NewOut(), "--leancil", Path.Combine(E2E.WorkRoot, "none", "leancil")));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, Codes.MissingComponent);
    }

    [TestMethod]
    public async Task ToolThatIsNotTheProverIsATechnicalError()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();

        // dotnet answers --version, but not in the format of the prover.
        var run = await fixture.RunAsync("verify", outDir, "--leancil", "dotnet");

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.ToolFailure, rule.Code);
        Assert.AreEqual(ResultStatus.Error, rule.Status);
    }

    [TestMethod]
    public async Task OpenSorryInTheProofModuleLeavesTheRuleOpen()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        var module = Path.Combine(E2E.ProofRoot, "Ledger");
        Directory.CreateDirectory(module);
        try
        {
            File.WriteAllText(Path.Combine(module, "Outstanding.lean"), "theorem obligation : True := by\n  sorry\n");

            var run = await fixture.RunAsync("verify", outDir);

            Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
            var rule = E2E.ReadResult(outDir).Results.Single();
            Assert.AreEqual(Codes.ProofOpen, rule.Code);
            Assert.AreEqual(ResultStatus.Unknown, rule.Status);
            StringAssert.Contains(rule.Reason, "Ledger/Outstanding.lean:2");
        }
        finally
        {
            Directory.Delete(module, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("axiom cheat : False\n", "Ledger/Outstanding.lean:1", DisplayName = "one forbidden declaration")]
    [DataRow("theorem a : True := trivial\naxiom cheat : False\n#eval 1\n", "Ledger/Outstanding.lean:2", DisplayName = "several violations")]
    public async Task ForbiddenDeclarationInTheProofModuleIsAPolicyError(string lean, string location)
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        var module = Path.Combine(E2E.ProofRoot, "Ledger");
        Directory.CreateDirectory(module);
        try
        {
            File.WriteAllText(Path.Combine(module, "Outstanding.lean"), lean);

            var run = await fixture.RunAsync("verify", outDir);

            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            var rule = E2E.ReadResult(outDir).Results.Single();
            Assert.AreEqual(Codes.ProofPolicy, rule.Code);
            Assert.AreEqual(ResultStatus.Error, rule.Status);
            StringAssert.Contains(rule.Reason, location);
        }
        finally
        {
            Directory.Delete(module, recursive: true);
        }
    }

    [TestMethod]
    public async Task ApplicationProofFileInTheProofPackageBlocksEveryResult()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();
        var foreign = Path.Combine(E2E.ProofRoot, "Handwritten");
        Directory.CreateDirectory(foreign);
        try
        {
            File.WriteAllText(Path.Combine(foreign, "Lemma.lean"), "theorem helper : True := trivial\n");

            var run = await fixture.RunAsync("verify", outDir);

            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            var rule = E2E.ReadResult(outDir).Results.Single();
            Assert.AreEqual(Codes.ProofPolicy, rule.Code);
            Assert.AreEqual(1, rule.ApplicationProofFiles);
        }
        finally
        {
            Directory.Delete(foreign, recursive: true);
        }
    }

    [TestMethod]
    public void ApplicationProofFilesCountsOnlyFilesOutsideTheLibraryAndTheGeneratedProofs()
    {
        var root = E2E.NewDirectory("proof-files");
        foreach (var relative in new[] { "Sizzle.lean", "Top.lean", "Sizzle/Expr.lean", "SizzleGenerated/R1.lean", ".lake/packages/x/Y.lean", "App/A.lean", "App/Deep/B.lean", "App/readme.txt" })
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }

        Assert.AreEqual(3, VerifyPipeline.ApplicationProofFiles(root), "Top.lean, App/A.lean and App/Deep/B.lean.");
        Assert.AreEqual(0, VerifyPipeline.ApplicationProofFiles(Path.Combine(root, "missing")));
    }

    [TestMethod]
    [DataRow("System.Int64 N.T::M(System.Int64,System.Boolean)", 2, "N.T", "M")]
    [DataRow("System.Int32 N.T::M()", 0, "N.T", "M")]
    [DataRow("System.Boolean N.Outer/Inner::Check(System.Int32)", 1, "N.Outer/Inner", "Check")]
    public void SignatureOfTheProfileIsParsed(string signature, int parameters, string type, string method)
    {
        var parsed = VerifyPipeline.ParseSignature(signature);

        Assert.HasCount(parameters, parsed.Parameters!);
        Assert.AreEqual(type, parsed.DeclaringType);
        Assert.AreEqual(method, parsed.Method);
    }

    [TestMethod]
    [DataRow("NoSpace", DisplayName = "no return type")]
    [DataRow("System.Int64 NoSeparator(System.Int64)", DisplayName = "no type separator")]
    [DataRow("System.Int64 N.T::M", DisplayName = "no parameter list")]
    [DataRow("System.Int64 N.T::M(System.Int64", DisplayName = "unterminated parameter list")]
    [DataRow("System.Int64 N.T(a)::M", DisplayName = "parenthesis before the separator")]
    [DataRow("System.String N.T::M(System.Int64)", DisplayName = "return type outside the profile")]
    [DataRow("System.Int64 N.T::M(System.Double)", DisplayName = "parameter type outside the profile")]
    public void SignatureOutsideTheProfileIsNotParsed(string signature)
        => Assert.IsNull(VerifyPipeline.ParseSignature(signature).Parameters);

    [TestMethod]
    public async Task UnreadableArgumentsAreUsageErrorsBeforeAnythingRuns()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = Path.Combine(E2E.NewDirectory("usage"), "out");
        string[] valid = fixture.Args("verify", outDir);
        string[] Without(string option) => valid.Where((_, i) => valid[i] != option && (i == 0 || valid[i - 1] != option)).ToArray();

        var cases = new (string Expected, string[] Args)[]
        {
            ("--lock", Without("--lock")),
            ("--proofs", Without("--proofs")),
            ("--out", Without("--out")),
            ("--bogus", [.. valid, "--bogus", "1"]),
            ("--profile", [.. valid, "--profile"]),
            ("--lock", [.. valid, "--lock", "second.json"]),
            ("--assembly", [.. valid, "--assembly", "NoPath"]),
            ("--assembly", [.. valid, "--assembly", "A=one.dll", "--assembly", "A=two.dll"]),
            ("--delivered", [.. valid, "--delivered", "=x.dll"]),
        };
        foreach (var (expected, args) in cases)
        {
            var run = await Cli.RunAsync(args);

            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, string.Join(' ', args) + "\n" + run);
            StringAssert.Contains(run.Error, expected, string.Join(' ', args));
            Assert.AreEqual("", run.Out);
        }

        Assert.IsFalse(Directory.Exists(outDir), "A usage error writes nothing.");
    }

    [TestMethod]
    public async Task UnloadableInputsAreReportedWithTheirCodes()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var directory = E2E.NewDirectory("inputs");
        var missingProject = Path.Combine(directory, "Missing.csproj");
        var badLock = Path.Combine(directory, "bad.lock.json");
        File.WriteAllText(badLock, "{ not json");
        var otherSchema = E2E.LockWith(l => l["schema"] = "sizzle.toolchain-lock/0");
        var outDir = Path.Combine(directory, "out");
        string[] Common(string lockPath) => ["--lock", lockPath, "--proofs", E2E.ProofRoot, "--out", outDir];

        var noProject = await Cli.RunAsync(["verify", "--project", missingProject, .. Common(E2E.LockPath)]);
        var noProjectBuild = await Cli.RunAsync(["verify", "--project", missingProject, .. Common(E2E.LockPath), "--format", "msbuild"]);
        var unknownProfile = await Cli.RunAsync(["check", "--project", fixture.ProjectPath, .. Common(E2E.LockPath), "--profile", "net9-debug", "--format", "msbuild"]);
        var missingLock = await Cli.RunAsync(["verify", "--project", fixture.ProjectPath, .. Common(Path.Combine(directory, "none.json"))]);
        var unreadableLock = await Cli.RunAsync(["verify", "--project", fixture.ProjectPath, .. Common(badLock)]);
        var foreignLock = await Cli.RunAsync(["check", "--project", fixture.ProjectPath, .. Common(otherSchema)]);
        var nothing = await Cli.RunAsync(["verify", .. Common(E2E.LockPath)]);

        foreach (var run in new[] { noProject, noProjectBuild, unknownProfile, missingLock, unreadableLock, foreignLock, nothing })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        }

        StringAssert.Contains(noProject.Out, missingProject);
        StringAssert.StartsWith(noProjectBuild.Out, "Sizzle: error " + Codes.ToolFailure + ":", "An error without its own code is a tool failure in the build.");
        StringAssert.Contains(noProjectBuild.Out, missingProject);
        StringAssert.StartsWith(unknownProfile.Out, "Sizzle: error " + Codes.CatalogInvalid + ":");
        StringAssert.Contains(unknownProfile.Out, "net9-debug");
        StringAssert.Contains(unknownProfile.Out, E2E.Profile);
        StringAssert.Contains(missingLock.Out, Codes.ToolchainMismatch);
        StringAssert.Contains(unreadableLock.Out, Codes.ToolchainMismatch);
        StringAssert.Contains(foreignLock.Out, Codes.ToolchainMismatch);
        StringAssert.Contains(foreignLock.Out, "sizzle.toolchain-lock/0");
        StringAssert.Contains(nothing.Out, Codes.CatalogInvalid);
        Assert.IsFalse(Directory.Exists(outDir), "Without loadable inputs nothing is written.");
    }
}
