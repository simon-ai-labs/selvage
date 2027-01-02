using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Selvage.E2E.Tests;

/// <summary>verify against the real prover: proven, refuted and open rules, and what the run leaves on disk.</summary>
[TestClass]
public sealed class VerifyTests
{
    private static JobEvidence ReadEvidence(string outDir, string rule)
        => EvidenceJson.Read<JobEvidence>(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), rule, "evidence.json")));

    private static string DiagnosticLine(CliResult run, string code)
        => run.Out.Split('\n').Single(l => l.Contains(code, StringComparison.Ordinal)).TrimEnd();

    /// <summary>The line about one rule of several.</summary>
    private static string DiagnosticLine(CliResult run, string code, string title)
        => run.Out.Split('\n').Single(l => l.Contains(code, StringComparison.Ordinal) && l.Contains(title, StringComparison.OrdinalIgnoreCase)).TrimEnd();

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
            Assert.AreEqual("SEL0000", rule.Code);
            Assert.AreEqual(EvidenceLevel.Cil, rule.Level);
            Assert.AreEqual(delivered, rule.Subject!.AssemblySha256, "The proof is bound to the bytes of the built assembly.");
            Assert.AreEqual("net11.0", rule.Subject.TargetFramework);
            Assert.IsNotNull(rule.Axioms);
            Assert.IsTrue(rule.Axioms.All(allowed.Contains), string.Join(", ", rule.Axioms));
            Assert.AreEqual("SelvageGenerated", rule.ProofSource);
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
        Assert.AreEqual(Hashing.Sha256Hex(File.ReadAllText(Path.Combine(job, "lean.raw.json"))), evidence.RawReportSha256);
        Assert.AreEqual(Hashing.Sha256Hex(File.ReadAllText(Path.Combine(job, "hull.lean"))), evidence.HullSha256);
        var hull = File.ReadAllText(Path.Combine(job, "hull.lean"));
        Assert.AreEqual(Selvage.Frontend.Emit.LeanEmitter.ProofDigest(hull), evidence.Verifier.ProofSha256, "Lean read the digest from the proof file it checked.");
        StringAssert.Contains(hull, $"namespace SelvageGenerated.{rule.Rule}");
        StringAssert.Contains(hull, "theorem required : contract.Obligation Extracted.body");
        Assert.IsFalse(hull.Contains("sorry", StringComparison.Ordinal) || hull.Contains("axiom ", StringComparison.Ordinal), "The generated proof uses no escape hatch.");
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProofRoot, "SelvageGenerated", rule.Rule + ".lean")), "Runs share the proof package, so none writes its proof there.");
        var receipt = File.ReadAllLines(Path.Combine(profile, "verified.txt")).Select(l => l.Split(' ')).ToList();
        Assert.AreEqual(Hashing.Sha256File(sample.Fixture.AssemblyPath), receipt[^1][^1]);
        Assert.IsTrue(receipt.All(words => words[0] == E2E.ReadResult(sample.OutDir).Run), "The result names the run whose receipt lies next to it.");
        Assert.AreEqual(ProofDirectory.ProofTreeDigest(E2E.ProofRoot), evidence.ProofTreeSha256);
        Assert.IsGreaterThan(0, evidence.Observations!.InDomain);
        Assert.IsNull(evidence.Observations.Counterexample);
        Assert.IsNull(evidence.Failure);
        Assert.IsTrue(evidence.FreshProof, "Lean checks every proof afresh.");
        Assert.IsTrue(File.Exists(Path.Combine(job, "subject.json")));

        var catalog = CatalogLoader.Load(File.ReadAllText(Path.Combine(profile, "catalog.generated.json")));
        Assert.IsTrue(catalog.Ok, string.Join("; ", catalog.Errors));
        Assert.AreEqual(evidence.CatalogVersion, catalog.Catalog!.CatalogVersion);
        StringAssert.Contains(File.ReadAllText(Path.Combine(profile, "contract.ir.json")), rule.Rule);
        StringAssert.Contains(File.ReadAllText(Path.Combine(profile, "report.md")), rule.Rule);
        Assert.IsNotNull(E2E.ReadJson(Path.Combine(profile, "report.sarif"))["runs"]);
    }

    [TestMethod]
    public async Task SimultaneousRunsOverTheSameRuleKeepTheirOwnProofFiles()
    {
        // Same rule id, same proof package, different bodies: each run must have checked its own file.
        var outputs = new List<string>();
        async Task<int> Run(string body)
        {
            var fixture = Fixture.Create("Ledger", Sources.Ledger(body));
            var outDir = fixture.NewOut();
            outputs.Add(outDir);
            return await VerifyPipeline.RunAsync(new VerifyOptions
            {
                Projects = [fixture.ProjectPath], LockPath = E2E.LockPath, ProofRoot = E2E.ProofRoot, Profile = E2E.Profile, OutDir = outDir, Out = TextWriter.Null,
            }, CancellationToken.None);
        }

        var codes = await Cli.InToolEnvironmentAsync(() => Task.WhenAll(Run(Sources.LedgerCorrect), Run(Sources.LedgerCorrectOtherBody)));

        CollectionAssert.AreEqual(new[] { 0, 0 }, codes);
        var results = outputs.Select(o => E2E.ReadResult(o).Results.Single()).ToList();
        Assert.AreEqual(results[0].Rule, results[1].Rule);
        Assert.AreNotEqual(results[0].Subject!.AssemblySha256, results[1].Subject!.AssemblySha256);
        foreach (var (outDir, result) in outputs.Zip(results))
        {
            var evidence = ReadEvidence(outDir, result.Rule);
            var hull = Path.Combine(E2E.ProfileDirectory(outDir), result.Rule, "hull.lean");
            Assert.AreEqual(Hashing.Sha256Hex(File.ReadAllText(hull)), evidence.HullSha256);
            Assert.AreEqual(Selvage.Frontend.Emit.LeanEmitter.ProofDigest(File.ReadAllText(hull)), evidence.Verifier!.ProofSha256);
        }
    }

    /// <summary>
    /// The proof package is a link to the one of another project at another depth (issue 231). That project has a method with the same
    /// identifier and contract, and its proof file lies where the relative path of the own one leads from the target of the link.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ProofPackageMayBeALinkToTheOneOfAnotherProject(bool otherHasAProofFile)
    {
        var otherOut = E2E.NewDirectory("linked");
        if (otherHasAProofFile)
        {
            var other = await Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerCorrectOtherBody)).RunAsync("verify", otherOut);
            Assert.AreEqual(0, other.ExitCode, other.ToString());
        }

        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var deep = Directory.CreateDirectory(Path.Combine(fixture.Directory, "deep")).FullName;
        var link = Path.Combine(deep, "proofs");
        Directory.CreateSymbolicLink(link, E2E.ProofRoot);
        var outDir = Path.Combine(deep, Path.GetFileName(otherOut));
        string[] args = ["verify", "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--proofs", link, "--out", outDir];

        var run = await Cli.RunAsync(args);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Proven, rule.Status, rule.Reason);
        var evidence = ReadEvidence(outDir, rule.Rule);
        var own = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "hull.lean"));
        Assert.AreEqual(Selvage.Frontend.Emit.LeanEmitter.ProofDigest(own), evidence.Verifier!.ProofSha256, "Lean read the proof file of this project.");
        var there = Path.Combine(E2E.ProofRoot, "..", Path.GetFileName(otherOut), E2E.Profile, rule.Rule, "hull.lean");
        Assert.AreEqual(otherHasAProofFile, File.Exists(there) && File.ReadAllText(there) != own, "The file that the relative path led to.");

        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken));
        var broken = await Cli.RunAsync([.. args, "--format", "msbuild"]);

        Assert.AreEqual(ExitCodes.Refuted, broken.ExitCode, broken.ToString());
        StringAssert.StartsWith(DiagnosticLine(broken, "SEL2001"), $"{fixture.SourcePath}(14,9): error SEL2001: Method Outstanding is refuted. Input (total = 0, paid = 1): the DLL returns -1.");
    }

    [TestMethod]
    [DataRow("..")]
    [DataRow("../victim")]
    [DataRow("a/../../victim")]
    [DataRow("a\\b")]
    [DataRow("")]
    [DataRow(".")]
    [DataRow("net9-debug")]
    [DataRow(null, DisplayName = "absolute path")]
    public async Task InvalidProfileChangesNoFile(string? profile)
    {
        // Everything here belongs to the test. The names are those the tool deletes in its own output.
        var root = E2E.NewDirectory("profile");
        var outDir = Path.Combine(root, "out");
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        foreach (var directory in new[] { root, outDir, Path.Combine(root, "victim"), Path.Combine(root, "victim", "job"), Path.Combine(outDir, "net9-debug", "job"), Path.Combine(outDir, "a", "job") })
        {
            Directory.CreateDirectory(directory);
            foreach (var name in new[] { "result.json", "report.md", "report.sarif", "evidence.json", "hull.lean", "acceptance.json", "verified.txt", "marker" })
            {
                File.WriteAllText(Path.Combine(directory, name), "keep");
            }
        }

        string[] State() => [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        var before = State();
        foreach (var command in new[] { "verify", "check", "accept", "approve" })
        {
            var run = await fixture.RunAsync(command, outDir, "--profile", profile ?? Path.Combine(root, "victim"), "--required", Path.Combine(root, "required.json"));

            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, Codes.CatalogInvalid);
            CollectionAssert.AreEqual(before, State(), command);
            Assert.IsTrue(before.Where(File.Exists).All(f => File.ReadAllText(f) == "keep"), command);
        }
    }

    [TestMethod]
    public async Task ASecondRunRemovesOnlyItsOwnOutput()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();
        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var profile = E2E.ProfileDirectory(outDir);
        var old = E2E.ReadResult(outDir).Results.Single().Rule;
        var foreign = new[] { Path.Combine(profile, old, "notes.txt"), Path.Combine(profile, "mine", "notes.txt"), Path.Combine(outDir, "notes.txt") };
        foreach (var file in foreign)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "keep");
        }

        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken, method: "Remaining"));
        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", outDir)).ExitCode);

        Assert.IsTrue(foreign.All(File.Exists));
        Assert.IsFalse(File.Exists(Path.Combine(profile, old, "evidence.json")), "The evidence of the renamed rule is gone.");
        Assert.AreNotEqual(old, E2E.ReadResult(outDir).Results.Single().Rule);
    }

    [TestMethod]
    public async Task BrokenVariantIsRefutedWithNamedInputsAtTheReturnStatement()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SEL2001");
        StringAssert.StartsWith(line, fixture.SourcePath + "(14,", "The diagnostic points at the return statement that produced the value.");
        StringAssert.Contains(line, "error SEL2001");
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
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "lean.raw.json")), "A refuted rule needs no proof attempt.");

        // A second run replaces the evidence of the first; the text format names the counterexample as well.
        var leftover = Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "lean.raw.json");
        File.WriteAllText(leftover, "from the first run");
        var text = await fixture.RunAsync("verify", outDir);
        Assert.IsFalse(File.Exists(leftover), "No report of an earlier run stays next to the new evidence.");
        Assert.AreEqual(ExitCodes.Refuted, text.ExitCode, text.ToString());
        StringAssert.Contains(text.Out, "SEL2001");
        StringAssert.Contains(text.Out, "(0, 1) -> -1");
    }

    [TestMethod]
    public async Task MethodOutsideTheAutomationStaysOpen()
    {
        var fixture = Fixture.Create("Open", Sources.Open);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SEL3001");
        StringAssert.StartsWith(line, fixture.SourcePath + "(8,24)", "An open rule is reported at the method.");
        StringAssert.Contains(line, "SumTo");
        StringAssert.Contains(line, "SumTo contains a loop");
        // issue 214
        StringAssert.EndsWith(line.TrimEnd(), " Next step: Take what the message names out of the method and pass its result in.");
        var result = E2E.ReadResult(outDir);
        Assert.AreEqual(ResultStatus.Unknown, result.Results.Single().Status);
        Assert.AreEqual(Codes.ProofOpen, result.Results.Single().Code);
        Assert.AreEqual(EvidenceLevel.None, result.Results.Single().Level);
        Assert.IsFalse(result.Released);
    }

    [TestMethod]
    [DataRow("return a <= 0 ? 0 : M(a - 1);", "a >= 0 && a <= 1000", "r == a", "a = 1", "13,9", DisplayName = "recursion")]
    [DataRow("int s = 0; for (int i = 0; i <= a; i++) { s += i; } return s;", "a >= 0 && a <= 1000", "r == a", "a = 2", "13,61", DisplayName = "loop")]
    public async Task WrongMethodOutsideTheAutomationIsRefutedAndCheckAgrees(string body, string requires, string ensures, string input, string place)
    {
        var fixture = Fixture.Create("Uncovered", Sources.Uncovered(body, requires, ensures));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SEL2001");
        StringAssert.StartsWith(line, $"{fixture.SourcePath}({place})");
        StringAssert.Contains(line, $"Input ({input})");
        StringAssert.Contains(line, fixture.SourcePath + "(11,", "The violated postcondition is named with its location.");
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Refuted, rule.Status);
        AssertNothingWasGenerated(outDir, rule.Rule);

        var check = await fixture.RunAsync("check", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, check.ExitCode, check.ToString());
        Assert.AreEqual(run.Out, check.Out);

        // Without the search nothing is known: the rule is open, as before.
        var unprobed = await fixture.RunAsync("verify", fixture.NewOut("no-probe"), "--no-probe", "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Open, unprobed.ExitCode, unprobed.ToString());
        StringAssert.Contains(DiagnosticLine(unprobed, "SEL3001"), "the automation does not cover this method yet (");
    }

    /// <summary>The model of programs describes these bodies, so that a proof is tried; without the search it fails and the rule stays unproven.</summary>
    [TestMethod]
    [DataRow("return checked(a * a);", "a >= 0 && a <= 1000", "r == 0", "a = 1", DisplayName = "multiplication of two variables")]
    [DataRow("return unchecked(a + 1);", "a >= 0", "r > a", "a = 2147483647", DisplayName = "unchecked addition")]
    [DataRow("return Two(a) + 1;", "a >= 0 && a <= 1000", "r == a + a", "a = 0", DisplayName = "call")]
    public async Task WrongMethodOfAProgramIsRefutedAndNeverProven(string body, string requires, string ensures, string input)
    {
        var fixture = Fixture.Create("Uncovered", Sources.Uncovered(body, requires, ensures, "private static int Two(int a) => a + a;"));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.StartsWith(DiagnosticLine(run, "SEL2001"), $"{fixture.SourcePath}(13,9)");
        StringAssert.Contains(DiagnosticLine(run, "SEL2001"), $"Input ({input})");

        var outDir = fixture.NewOut("no-probe");
        var unprobed = await fixture.RunAsync("verify", outDir, "--no-probe", "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Open, unprobed.ExitCode, unprobed.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unknown, rule.Status);
        Assert.AreEqual("program", ReadEvidence(outDir, rule.Rule).Strategy);
    }

    [TestMethod]
    [DataRow("int s = a; for (int i = 0; i < 1; i++) { s = unchecked(s + 1); } return s;", "a >= 0 && a <= 1000", "r > a", true, DisplayName = "a right method with a loop")]
    [DataRow("int s = a; for (int i = 0; i < 1; i++) { s = unchecked(s + 1); } return s;", "a > 0 && a < 0", "r > a", false, DisplayName = "no input satisfies the precondition")]
    public async Task MethodOutsideTheAutomationWithoutACounterexampleStaysOpen(string body, string requires, string ensures, bool inDomain)
    {
        var fixture = Fixture.Create("Uncovered", Sources.Uncovered(body, requires, ensures));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        var check = await fixture.RunAsync("check", outDir, "--format", "msbuild");
        var unprobed = await fixture.RunAsync("verify", fixture.NewOut("no-probe"), "--no-probe", "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        StringAssert.Contains(DiagnosticLine(run, "SEL3001"), "Proof open: the automation does not cover this method yet (");
        Assert.AreEqual(run.Out, check.Out);
        Assert.AreEqual(run.Out, unprobed.Out, "A search without a result changes nothing in the message.");
        var rule = E2E.ReadResult(outDir).Results.Single();
        AssertNothingWasGenerated(outDir, rule.Rule);
        Assert.AreEqual(inDomain, ReadEvidence(outDir, rule.Rule).Observations!.InDomain > 0);
    }

    /// <summary>The evidence of a method outside the automation names neither a proof file nor a strategy.</summary>
    private static void AssertNothingWasGenerated(string outDir, string rule)
    {
        var evidence = ReadEvidence(outDir, rule);
        Assert.IsNull(evidence.ProofSource);
        Assert.IsNull(evidence.Strategy);
        Assert.IsNull(evidence.HullTheorem);
        Assert.IsNull(evidence.HullSha256);
        Assert.IsNull(evidence.Verifier);
        Assert.IsNull(evidence.FreshProof);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), rule, "hull.lean")));
    }

    [TestMethod]
    public async Task FailedSearchInAMethodOutsideTheAutomationIsAnError()
    {
        // The process ends without a result; that must read neither as "no counterexample" nor as one.
        var fixture = Fixture.Create("Uncovered", Sources.Uncovered("System.Environment.Exit(0); return a;"));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SEL4010");
        StringAssert.StartsWith(line, fixture.SourcePath + "(8,23)");
        StringAssert.Contains(line, "The probe process returned 0 instead of ");
        StringAssert.Contains(line, "No proof either: The method lies outside the CIL model: ");
        Assert.AreEqual(run.Out, (await fixture.RunAsync("check", outDir, "--format", "msbuild")).Out);
    }

    // issue 468
    [TestMethod]
    public async Task AViolationBeforeTheInputThatEndsTheProcessIsReported()
    {
        var fixture = Fixture.Create("Ends", """
            using Selvage;
            namespace Ends;
            public static class Numbers
            {
                [Verify]
                public static int Steps(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((int r) => r == n);
                    return n == 0 ? 1 : 1 + Steps(n - 1);
                }
            }
            public sealed class Counter
            {
                public int Left;
                [Verify]
                public int Next()
                {
                    Spec.Requires(Left >= 0);
                    Spec.Ensures((int r) => r == Left);
                    if (Left == 7)
                    {
                        System.Environment.Exit(0);
                        throw new System.InvalidOperationException();
                    }

                    return Left == 0 ? 1 : Left;
                }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(DiagnosticLine(run, "SEL2001", "Steps"), "Input (n = 0): the DLL returns 1.");
        StringAssert.Contains(DiagnosticLine(run, "SEL2001", "Next"), "Input (this = new, this.Left = 0): the DLL returns 1.");
        Assert.DoesNotContain("SEL4010", run.Out);
        Assert.AreEqual(run.Out, (await fixture.RunAsync("check", outDir, "--format", "msbuild")).Out);
    }

    // issue 468
    [TestMethod]
    public async Task AMethodThatOnlyEndsTheProcessIsAFailedSearchThatNamesTheInput()
    {
        var fixture = Fixture.Create("Ends", """
            using Selvage;
            namespace Ends;
            public static class Numbers
            {
                [Verify]
                public static int Steps(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((int r) => r == n);
                    return n == 0 ? 0 : 1 + Steps(n - 1);
                }

                [Verify]
                public static int Leaves(int n)
                {
                    Spec.Requires(n >= 0 && n <= 20);
                    Spec.Ensures((int r) => r == n);
                    if (n == 7) System.Environment.Exit(0);
                    return n;
                }

                /* The line that the method writes is not its result. */
                [Verify]
                public static int Writes(int n)
                {
                    Spec.Requires(n >= 0 && n <= 20);
                    Spec.Ensures((int r) => r == n);
                    if (n == 7)
                    {
                        using (var output = new System.IO.StreamWriter(System.Console.OpenStandardOutput())) output.WriteLine("ok 5");
                        System.Environment.Exit(0);
                    }

                    return n;
                }

                /* Only the run with optimised code ends early. The calls may stand there because only an exception can follow. */
                [Verify]
                public static int Tiered(int n)
                {
                    Spec.Requires(n >= 0 && n <= 20);
                    Spec.Ensures((int r) => r == n);
                    Spec.Throws<System.InvalidOperationException>(n == 7);
                    if (n == 7)
                    {
                        if (System.Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") == "0") System.Environment.Exit(0);
                        throw new System.InvalidOperationException();
                    }

                    return n;
                }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.DoesNotContain("SEL2001", run.Out);
        Assert.MatchesRegex(@"It was running the input \(\d{4,}\)\.", DiagnosticLine(run, "SEL4010", "Steps"));
        StringAssert.Contains(DiagnosticLine(run, "SEL4010", "Leaves"), "The probe process returned 7 instead of 21 results. It was running the input (7).");
        var writes = DiagnosticLine(run, "SEL4010", "Writes");
        StringAssert.Contains(writes, "The probe process returned 8 instead of 21 results.");
        Assert.DoesNotContain("It was running", writes);
        StringAssert.Contains(DiagnosticLine(run, "SEL4010", "Tiered"), "The probe process returned 7 instead of 21 results.");
    }

    [TestMethod]
    [DataRow("a", ExitCodes.Open, Codes.UnsupportedExtraction, DisplayName = "correct")]
    [DataRow("1", ExitCodes.Refuted, Codes.Refuted, DisplayName = "wrong")]
    public async Task MethodOutsideTheAutomationBehindAStaticConstructorIsSearchedToo(string factor, int exit, string code)
    {
        var fixture = Fixture.Create("Uncovered", Sources.Uncovered($"return checked(a * {factor});", "a >= 0 && a <= 1000", "a <= 1 || r > a",
            "static Gate() { System.Console.WriteLine(\"ok 0\"); }"));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(exit, run.ExitCode, run.ToString());
        Assert.AreEqual(code, E2E.ReadResult(outDir).Results.Single().Code);
    }

    [TestMethod]
    public async Task CorrectMethodOutsideTheCilModelIsUnsupportedAndNeverProven()
    {
        var fixture = Fixture.Create("Outside", Sources.OutsideTheModel("Same(a) && b"));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SEL1101");
        StringAssert.StartsWith(line, fixture.SourcePath + "(8,24)", "The diagnostic points at the method.");
        StringAssert.Contains(line, "uses the address of a variable or a field for something else than reading a struct of the assembly or a Nullable<T>");
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unsupported, rule.Status);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "hull.lean")), "There is nothing to prove.");
    }

    /// <summary>1.1.0 proved this rule, although the runtime returns -48205658: the fields of a union share their bytes (issue 122).</summary>
    [TestMethod]
    public async Task StructWhoseFieldsShareTheirBytesIsUnsupportedAndNeverProven()
    {
        static string Source(string attribute) => $$"""
            using System.Runtime.InteropServices;
            using Selvage;
            namespace Unions;
            {{attribute}}
            public struct U { public int A; public int B; public U(int a, int b) { A = a; B = b; } }
            public static class P
            {
                [Verify]
                public static int K(int a, int b)
                {
                    Spec.Ensures((int r) => r == 0);
                    var u = new U(a, b);
                    return (a ^ (a >> 7)) * 16777619 + (b ^ (b >> 3)) * 40503 == 1774465779 ? u.A - a : 0;
                }
            }
            """;
        var union = Fixture.Create("Unions", Source("[ExtendedLayout(ExtendedLayoutKind.CUnion)]"));
        var outDir = union.NewOut();
        var run = await union.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        StringAssert.StartsWith(DiagnosticLine(run, "SEL1101"), union.SourcePath + "(9,23)", "The diagnostic points at the method.");
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unsupported, rule.Status, rule.Reason);
        StringAssert.Contains(rule.Reason, "U is not an ordinary class");

        // With a place of its own for every field the rule is true.
        var plain = Fixture.Create("Unions", Source("[StructLayout(LayoutKind.Sequential)]"));
        var proven = plain.NewOut();
        Assert.AreEqual(0, (await plain.RunAsync("verify", proven)).ExitCode);
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(proven).Results.Single().Status);
    }

    /// <summary>
    /// 1.1.0 proved this rule about the second DLL too, although the runtime throws: its catch names a class called System.OverflowException in a library with the
    /// name mscorlib (issue 142). The compiler writes that only with an alias, so the DLL is compiled here from another source than the project.
    /// </summary>
    [TestMethod]
    public async Task CatchOfAClassNamedLikeOneOfDotNetIsUnsupportedAndNeverProven()
    {
        static string Source(string alias, string rule, string type) => $$"""
            {{alias}}
            namespace Impostor;
            public static class P
            {
                {{rule}}
                public static int Next(int a)
                {
                    {{(rule.Length > 0 ? "Selvage.Spec.Ensures((int r) => r >= 0);" : "")}}
                    if ((a ^ (a >> 7)) * 16777619 != 445640477) return 0;
                    try { return checked(a + int.MaxValue); } catch ({{type}}) { return 0; }
                }
            }
            """;
        var fixture = Fixture.Create("Impostor", Source("", "[Selvage.Verify]", "System.OverflowException"));
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, the catch of the class of .NET: " + proven);

        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        byte[] Compile(string name, string source, params MetadataReference[] references)
        {
            using var image = new MemoryStream();
            var result = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], [core, .. references],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release)).Emit(image);
            Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
            return image.ToArray();
        }

        var library = Compile("mscorlib", "[assembly: System.Reflection.AssemblyVersion(\"99.0.0.0\")] namespace System { public class OverflowException : Exception { } }");
        const string framework = "[assembly: System.Runtime.Versioning.TargetFramework(\".NETCoreApp,Version=v11.0\")]";
        var subject = Compile("Impostor", Source("extern alias Other; " + framework, "", "Other::System.OverflowException"), MetadataReference.CreateFromImage(library).WithAliases(["Other"]));

        // The runtime takes the class from the library, so its own exception passes the catch. The search does not find this input.
        var context = E2E.NewLoadContext("Impostor");
        context.Resolving += (at, name) => name.Name == "mscorlib" ? at.LoadFromStream(new MemoryStream(library)) : null;
        var next = context.LoadFromStream(new MemoryStream(subject)).GetType("Impostor.P")!.GetMethod("Next")!;
        Assert.IsInstanceOfType<OverflowException>(Assert.ThrowsExactly<TargetInvocationException>(() => next.Invoke(null, [123456789])).InnerException);

        var directory = E2E.NewDirectory("impostor");
        await File.WriteAllBytesAsync(Path.Combine(directory, "mscorlib.dll"), library);
        var dll = Path.Combine(directory, "Impostor.dll");
        await File.WriteAllBytesAsync(dll, subject);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Impostor=" + dll);

        // The rule is refused about the DLL, and the DLL as well: it comes from another source and has no PDB.
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, Codes.SourceMismatch);
        var line = DiagnosticLine(run, "SEL1101");
        StringAssert.StartsWith(line, fixture.SourcePath + "(6,23)", "The diagnostic points at the method.");
        StringAssert.Contains(line, "Impostor.P::Next has a catch for System.OverflowException, which is not that of the core library; that is outside the profile.");
        Assert.AreEqual(ResultStatus.Unsupported, E2E.ReadResult(outDir).Results.Single().Status);
    }

    /// <summary>
    /// Selvage once proved this rule about the second DLL too, although Next returns 9 after a call of Set: the type was in a library before, which forwards it to the DLL today,
    /// and Set still writes the field through the library (issue 139). The compiler writes that only with an alias, so the DLL is compiled here from another source than the project.
    /// </summary>
    [TestMethod]
    public async Task ReadonlyFieldWrittenThroughAForwarderIsUnsupportedAndNeverProven()
    {
        static string Source(string alias, string rule, string set) => $$"""
            {{alias}}
            namespace Moved;
            public static class Limits
            {
                {{rule}}
                public static int Next(int a)
                {
                    {{(rule.Length > 0 ? "Selvage.Spec.Ensures((int r) => r == 7);" : "")}}
                    return Most;
                }
                public static readonly int Most = 7;
                public static void Set() { {{set}} }
            }
            """;
        var fixture = Fixture.Create("Moved", Source("", "[Selvage.Verify]", ""));
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, nothing writes the field: " + proven);

        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        byte[] Compile(string name, string source, params MetadataReference[] references)
        {
            using var image = new MemoryStream();
            var result = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], [core, .. references],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release)).Emit(image);
            Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
            return image.ToArray();
        }

        var before = Compile("Library", "namespace Moved { public static class Limits { public static int Most; } }");
        const string framework = "[assembly: System.Runtime.Versioning.TargetFramework(\".NETCoreApp,Version=v11.0\")]";
        var subject = Compile("Moved", Source("extern alias Old; " + framework, "", "Old::Moved.Limits.Most = 9;"), MetadataReference.CreateFromImage(before).WithAliases(["Old"]));
        var today = Compile("Library", "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Moved.Limits))]", MetadataReference.CreateFromImage(subject));

        // The search does not find that, because it calls only Next.
        var context = E2E.NewLoadContext("Moved");
        var moved = context.LoadFromStream(new MemoryStream(subject));
        context.Resolving += (at, name) => name.Name == "Library" ? at.LoadFromStream(new MemoryStream(today)) : name.Name == "Moved" ? moved : null;
        var limits = moved.GetType("Moved.Limits")!;
        Assert.AreEqual(7, limits.GetMethod("Next")!.Invoke(null, [0]));
        limits.GetMethod("Set")!.Invoke(null, null);
        Assert.AreEqual(9, limits.GetMethod("Next")!.Invoke(null, [0]));

        var dll = Path.Combine(E2E.NewDirectory("moved"), "Moved.dll");
        await File.WriteAllBytesAsync(dll, subject);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Moved=" + dll);

        // The rule is refused about the DLL, and the DLL as well: it comes from another source and has no PDB.
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, Codes.SourceMismatch);
        var line = DiagnosticLine(run, "SEL1101");
        StringAssert.StartsWith(line, fixture.SourcePath + "(6,23)", "The diagnostic points at the method.");
        StringAssert.Contains(line, "Moved.Limits::Next uses the static field Moved.Limits::Most; outside the profile is every static field but a readonly one with a constant or a new object: "
            + "not exactly one instruction of the assembly stores to it, or something can take its address.");
        Assert.AreEqual(ResultStatus.Unsupported, E2E.ReadResult(outDir).Results.Single().Status);
    }

    /// <summary>
    /// Selvage once proved both rules about the second DLL too (issue 138). There the field is static, so all objects share it, and the instructions for a field of an object ignore the object.
    /// No compiler writes that; the DLL differs from the built one in the one flag of the field.
    /// </summary>
    [TestMethod]
    public async Task StaticFieldUsedAsAFieldOfAnObjectIsUnsupportedAndNeverProven()
    {
        var fixture = Fixture.Create("Shared", """
            using Selvage;
            namespace Shared;
            public class Box { public int Held; }
            public static class Boxes
            {
                [Verify]
                public static int Fresh(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return new Box().Held;
                }

                [Verify]
                public static int Next(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return Inner(a);
                }

                public static int Inner(int a) => new Box().Held;
                public static void Set(int a) => new Box().Held = a;
            }
            """);
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, every object has the field: " + proven);

        var image = await File.ReadAllBytesAsync(fixture.AssemblyPath);
        using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image, writable: false)))
        {
            // The assembly has one field, and the flags are the first two bytes of its row (ECMA-335 II.22.15).
            var md = pe.GetMetadataReader();
            var field = md.GetFieldDefinition(md.FieldDefinitions.Single());
            var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.Field);
            BitConverter.GetBytes((ushort)(field.Attributes | FieldAttributes.Static)).CopyTo(image, row);
        }

        // The search does not find that, because it never calls Set.
        var context = E2E.NewLoadContext("Shared");
        var boxes = context.LoadFromStream(new MemoryStream(image)).GetType("Shared.Boxes")!;
        boxes.GetMethod("Set")!.Invoke(null, [5]);
        Assert.AreEqual(5, boxes.GetMethod("Fresh")!.Invoke(null, [0]));
        Assert.AreEqual(5, boxes.GetMethod("Next")!.Invoke(null, [0]));

        var dll = fixture.WithImage(image);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Shared=" + dll);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        foreach (var (place, method) in new[] { ("(7,23)", "Fresh"), ("(14,23)", "Inner") })
        {
            var line = run.Out.Split('\n').Single(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal));
            StringAssert.Contains(line, "SEL1101");
            StringAssert.Contains(line, $"Shared.Boxes::{method} uses the static field Shared.Box::Held as a field of an object; that is outside the profile.");
        }

        Assert.IsTrue(E2E.ReadResult(outDir).Results is [{ Status: ResultStatus.Unsupported }, { Status: ResultStatus.Unsupported }]);
    }

    /// <summary>
    /// Selvage once proved these rules about the DLL with the changed box too (issue 149). ECMA-335 II.23.1.15 has no flag 0x4000, and neither have the tables in the proof file; .NET calls it <c>WindowsRuntime</c>
    /// and loads no such type. <c>Serializable</c> (0x2000) says nothing about the code.
    /// </summary>
    [TestMethod]
    public async Task FlagTheModelDoesNotKnowIsUnsupportedAndNeverProven()
    {
        var fixture = Fixture.Create("Marked", """
            using System.Runtime.CompilerServices;
            using Selvage;
            namespace Marked;
            public sealed class Box { public int Held; }
            public static class Boxes
            {
                [Verify]
                public static int Fresh(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return (a ^ (a >> 7)) * 16777619 == 445640477 ? Held() : 0;
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                public static int Held() => new Box().Held;

                [Verify]
                public static bool Same(int a)
                {
                    Spec.Ensures((bool r) => r == (a == 7));
                    return a == 7;
                }
            }
            """);
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, the DLL of the compiler: " + proven);
        var image = await File.ReadAllBytesAsync(fixture.AssemblyPath);

        // The dictionary says where the diagnostic stands and what it says.
        await Check("harmless", ["Box", "Boxes"], TypeAttributes.Public | (TypeAttributes)0x2000, loads: true, ExitCodes.Fulfilled, "SEL1101", []);
        await Check("box", ["Box"], (TypeAttributes)0x4000, loads: false, ExitCodes.Open, "SEL1101", new() { ["(8,23)"] = "Marked.Box has metadata flags the model does not know (0x4000); that is outside the profile." });
        await Check("security", ["Boxes"], TypeAttributes.HasSecurity, loads: true, ExitCodes.Open, "SEL1101", new()
        {
            ["(8,23)"] = "Marked.Boxes has metadata flags the model does not know (0x40000); that is outside the profile.",
            ["(18,24)"] = "Marked.Boxes has metadata flags the model does not know (0x40000); that is outside the profile.",
        });
        // Where the class of the rules does not load, the run ends before the question whether the model covers them.
        await Check("boxes", ["Boxes"], (TypeAttributes)0x4000, loads: false, ExitCodes.TechnicalError, "SEL4010", new()
        {
            ["(8,23)"] = "Marked.Boxes has metadata flags the model does not know (0x4000); that is outside the profile.",
            ["(18,24)"] = "Marked.Boxes has metadata flags the model does not know (0x4000); that is outside the profile.",
        });

        async Task Check(string name, string[] types, TypeAttributes added, bool loads, int exitCode, string code, Dictionary<string, string> refused)
        {
            var changed = image.ToArray();
            using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image, writable: false)))
            {
                var md = pe.GetMetadataReader();
                foreach (var type in md.TypeDefinitions.Where(t => types.Contains(md.GetString(md.GetTypeDefinition(t).Name))))
                {
                    // The flags are the first four bytes of the row (ECMA-335 II.22.37).
                    var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.TypeDef) + (MetadataTokens.GetRowNumber(type) - 1) * md.GetTableRowSize(TableIndex.TypeDef);
                    BitConverter.GetBytes((int)(md.GetTypeDefinition(type).Attributes | added)).CopyTo(changed, row);
                }
            }

            var context = E2E.NewLoadContext("Marked");
            var assembly = context.LoadFromStream(new MemoryStream(changed));
            // Where only the box is changed, the runtime comes to it for one number, which the search does not find.
            object? Run() => assembly.GetType("Marked.Boxes", throwOnError: true)!.GetMethod("Fresh")!.CreateDelegate<Func<int, int>>()(123456789);
            if (loads)
            {
                Assert.AreEqual(0, Run());
            }
            else
            {
                Assert.ThrowsExactly<TypeLoadException>(Run);
            }

            var dll = fixture.WithImage(changed);
            var outDir = fixture.NewOut();
            var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Marked=" + dll);

            Assert.AreEqual(exitCode, run.ExitCode, name + ": " + run);
            var lines = run.Out.Split('\n').Where(l => l.Contains(code, StringComparison.Ordinal)).ToList();
            Assert.HasCount(refused.Count, lines, run.ToString());
            foreach (var (place, reason) in refused)
            {
                StringAssert.Contains(lines.Single(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal)), reason);
            }

            Assert.HasCount(refused.Count, E2E.ReadResult(outDir).Results.Where(r => r.Status != ResultStatus.Proven).ToList());
        }
    }

    /// <summary>
    /// The runtime reads all fields of a type when it loads it. Here only a field that nobody uses is changed, once to an access without a meaning, once to one with data in the file that is not there; both rules
    /// were proven, and both methods throw for one number, which the search does not find.
    /// </summary>
    [TestMethod]
    public async Task FlagOfAFieldNobodyUsesIsUnsupportedAndNeverProven()
    {
        var fixture = Fixture.Create("Unused", """
            using Selvage;
            namespace Unused;
            public sealed class Box { public int Held; public int Spare; }
            public sealed class Other { public int Held; public static int Shared; }
            public static class Boxes
            {
                [Verify]
                public static int Fresh(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return (a ^ (a >> 7)) * 16777619 == 445640477 ? OfBox() : 0;
                }

                [Verify]
                public static int Second(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return (a ^ (a >> 7)) * 16777619 == 445640477 ? OfOther() : 0;
                }

                // Inlined, the runtime would load the types before it runs the rule, and the search would find that.
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                private static int OfBox() => new Box().Held;

                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                private static int OfOther() => new Other().Held;
            }
            """);
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, the DLL of the compiler: " + proven);
        var changed = await File.ReadAllBytesAsync(fixture.AssemblyPath);
        using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(changed.ToArray(), writable: false)))
        {
            var md = pe.GetMetadataReader();
            foreach (var (name, flags) in new[] { ("Spare", 0x1), ("Shared", 0x100) })
            {
                // The flags are the first two bytes of the row (ECMA-335 II.22.15).
                var field = md.FieldDefinitions.Single(f => md.GetString(md.GetFieldDefinition(f).Name) == name);
                var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.Field) + (MetadataTokens.GetRowNumber(field) - 1) * md.GetTableRowSize(TableIndex.Field);
                BitConverter.GetBytes((ushort)((int)md.GetFieldDefinition(field).Attributes | flags)).CopyTo(changed, row);
            }
        }

        var context = E2E.NewLoadContext("Unused");
        var boxes = context.LoadFromStream(new MemoryStream(changed)).GetType("Unused.Boxes", throwOnError: true)!;
        int Run(string method, int a) => boxes.GetMethod(method)!.CreateDelegate<Func<int, int>>()(a);
        Assert.ThrowsExactly<TypeLoadException>(() => Run("Fresh", 123456789));
        // What the runtime throws here says that it did not find the row.
        Assert.AreEqual(unchecked((int)0x80131130), Assert.ThrowsExactly<System.Runtime.InteropServices.COMException>(() => Run("Second", 123456789)).HResult);

        var dll = fixture.WithImage(changed);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Unused=" + dll);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results is [{ Status: ResultStatus.Unsupported }, { Status: ResultStatus.Unsupported }], run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
        foreach (var (place, reason) in new[] { ("(8,23)", "Unused.Box::Spare has metadata flags the model does not know (0x7)"), ("(15,23)", "Unused.Other::Shared has metadata flags the model does not know (0x100)") })
        {
            StringAssert.Contains(lines.Single(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal)), reason);
        }
    }

    /// <summary>
    /// Selvage once proved this rule about the second DLL too (issue 141). There three rows of the table MethodImpl (ECMA-335 II.22.27) name other methods than the ones of I, for which the compiler wrote them;
    /// <c>.override</c> in IL does that. The row of the generic class G ties K and L, that of A puts X into the place of K, and what B puts into the place of L also comes into that of X.
    /// </summary>
    [TestMethod]
    public async Task ExplicitOverrideBehindAGenericClassIsUnsupportedAndNeverProven()
    {
        var fixture = Fixture.Create("Tied", """
            using System.Runtime.CompilerServices;
            using Selvage;
            namespace Tied;
            public interface I { int Go(); }
            public class Z { public virtual int K() => 8; public virtual int L() => 8; public virtual int Go() => 0; }
            public class G<T> : Z, I { public override int K() => 7; int I.Go() => 0; }
            public class A : G<int>, I { public virtual int M() => 0; public virtual int X() => 1; int I.Go() => 0; }
            public sealed class B : A, I { [PreserveBaseOverrides] public override int L() => 2; int I.Go() => 0; }
            public static class Calls
            {
                [Verify]
                public static int Above(B b, int x)
                {
                    Spec.Requires(b != null);
                    Spec.Ensures((int r) => r == 1);
                    return (x ^ (x >> 7)) * 16777619 == 445640477 ? b.X() : 1;
                }
            }
            """);
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, every row is for the interface: " + proven);

        var image = await File.ReadAllBytesAsync(fixture.AssemblyPath);
        using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image, writable: false)))
        {
            var md = pe.GetMetadataReader();
            TypeDefinition Type(string name) => md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.GetString(t.Name) == name);
            MethodDefinitionHandle Method(string type, string name) => Type(type).GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == name);
            foreach (var (type, body, of, replaced) in new[] { ("G`1", "K", "Z", "L"), ("A", "X", "Z", "K"), ("B", "L", "A", "M") })
            {
                // A row has the class, the method that takes the place and the one that had it, each in two bytes.
                var number = MetadataTokens.GetRowNumber(Type(type).GetMethodImplementations().Single());
                var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MethodImpl) + (number - 1) * md.GetTableRowSize(TableIndex.MethodImpl);
                BitConverter.GetBytes(checked((ushort)CodedIndex.MethodDefOrRef(Method(type, body)))).CopyTo(image, row + 2);
                BitConverter.GetBytes(checked((ushort)CodedIndex.MethodDefOrRef(Method(of, replaced)))).CopyTo(image, row + 4);
            }
        }

        // The search does not find the number.
        var context = E2E.NewLoadContext("Tied");
        var tied = context.LoadFromStream(new MemoryStream(image));
        Assert.AreEqual(2, tied.GetType("Tied.Calls")!.GetMethod("Above")!.Invoke(null, [Activator.CreateInstance(tied.GetType("Tied.B")!), 123456789]));

        var dll = fixture.WithImage(image);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Tied=" + dll);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        StringAssert.Contains(DiagnosticLine(run, "SEL1101"), "Tied.A::X is overridden explicitly in Tied.B; that is outside the profile.");
        Assert.AreEqual(ResultStatus.Unsupported, E2E.ReadResult(outDir).Results.Single().Status);
    }

    [TestMethod]
    public async Task MethodTheRuntimeLocksIsUnsupportedWhateverProvesIt()
    {
        var locked = Fixture.Create("Options", Sources.WithOption("Synchronized"));
        var outDir = locked.NewOut();
        var run = await locked.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
        CollectionAssert.AreEquivalent(new[] { "(9,23)", "(17,24)", "(25,23)" }, lines.Select(l => l[locked.SourcePath.Length..(l.IndexOf(')') + 1)]).ToArray(), run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        Assert.HasCount(3, results);
        foreach (var rule in results)
        {
            Assert.AreEqual(ResultStatus.Unsupported, rule.Status, rule.Reason);
            StringAssert.Contains(rule.Reason, "is generic, synchronized or has another special form");
        }

        // An option for the JIT compiler alone changes nothing about what the method does.
        var inlined = Fixture.Create("Options", Sources.WithOption("AggressiveInlining"));
        var proven = inlined.NewOut();
        Assert.AreEqual(0, (await inlined.RunAsync("verify", proven)).ExitCode);
        Assert.HasCount(3, E2E.ReadResult(proven).Results);
        CollectionAssert.AreEquivalent(new[] { "bool-cases", "program", "transition-cases" }, E2E.ReadResult(proven).Results.Select(r => ReadEvidence(proven, r.Rule).Strategy).ToArray());
    }

    [TestMethod]
    public async Task DllWithNativeCodeIsNotVerified()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, the DLL of the compiler: " + proven);

        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Ledger=" + fixture.PrecompiledCopy());

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.StartsWith(DiagnosticLine(run, "SEL4025"), fixture.SourcePath + "(8,24)", "The diagnostic points at the method.");
        var result = E2E.ReadResult(outDir);
        Assert.IsFalse(result.Released);
        var rule = result.Results.Single();
        Assert.AreEqual(ResultStatus.Error, rule.Status);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "hull.lean")), "Nothing is proven about IL that does not run.");
    }

    /// <summary>
    /// One byte of the DLL is changed so that the path the precondition excludes returns without a value. Every
    /// admissible run still gives the right result in the CIL model, but the runtime refuses the method as a whole.
    /// </summary>
    [TestMethod]
    public async Task MethodWithAnInvalidPathIsNeverProven()
    {
        var fixture = Fixture.Create("Damaged", Sources.TwoPaths);
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        byte[] il = [0x02, 0x2C, 0x02, 0x1D, 0x2A, 0x1B, 0x2A]; // ldarg.0; brfalse.s +2; ldc.i4.7; ret; ldc.i4.5; ret
        var at = image.AsSpan().IndexOf(il);
        Assert.IsGreaterThan(0, at, "The compiler wrote the expected code.");
        image[at + 3] = 0x00; // nop instead of ldc.i4.7
        var damaged = fixture.WithImage(image);

        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--no-probe", "--format", "msbuild", "--assembly", "Damaged=" + damaged);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        StringAssert.Contains(DiagnosticLine(run, "SEL1101"), "The method Damaged.Choice::Pick has an invalid path: the instruction finds other values than it needs, or one of a type outside the profile (IL offset 4).");
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Unsupported, rule.Status);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule, "hull.lean")), "There is nothing to prove.");

        // With the probe the runtime itself refutes the rule.
        var probed = await fixture.RunAsync("verify", fixture.NewOut("probed"), "--assembly", "Damaged=" + damaged);
        Assert.AreEqual(ExitCodes.Refuted, probed.ExitCode, probed.ToString());
        StringAssert.Contains(probed.All, "InvalidProgramException");
    }

    /// <summary>
    /// The operands of three instructions are changed in the DLL. The literal on the path that the precondition of <c>Check</c> excludes gets the token of the method <c>Name</c>:
    /// that one was replaced in the model, and <c>Check</c> was proven although it returns false for 123456789. The other two tokens name nothing, and the run ended at them without a result
    /// for any rule. Without a program the search does not make objects, so nothing hides the refusal of the first two methods; the third one it runs.
    /// </summary>
    [TestMethod]
    public async Task TokensThatNameSomethingElseAreRefusedAndTheOtherRulesGetTheirResults()
    {
        var fixture = Fixture.Create("Tokens", """
            using System;
            using Selvage;

            public static class Shop
            {
                public static string Empty() => "";
                public static string Free() => "free";
                public static string Name() => "paid";
                public static int Two(int a) => a > 3 ? 2 : 2;

                [Verify]
                public static bool Check(Box? b, int x)
                {
                    Spec.Requires(x >= 0);
                    Spec.Ensures((bool r) => r);

                    if (x < 0) throw new ArgumentException("MARK");
                    return x * 7 != 864197523 || Name() == "free";
                }

                [Verify]
                public static int Read(Box b)
                {
                    Spec.Requires(b != null);
                    Spec.Ensures((int r) => r == b.A);

                    return b.A;
                }

                [Verify]
                public static int Call(int x)
                {
                    Spec.Ensures((int r) => r == 2);

                    return Two(x);
                }

                [Verify]
                public static int Same(int x)
                {
                    Spec.Ensures((int r) => r == x);

                    return x;
                }
            }

            public sealed class Box { public int A; }
            """);
        string[] Statuses(string outDir) => E2E.ReadResult(outDir).Results.Select(r => $"{r.Title} {r.Status}").ToArray();
        var (compiledOut, changedOut) = (fixture.NewOut("compiled"), fixture.NewOut("changed"));
        var compiled = await fixture.RunAsync("verify", compiledOut);
        CollectionAssert.AreEquivalent(new[] { "Check Unknown", "Read Proven", "Call Proven", "Same Proven" }, Statuses(compiledOut), "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        void Replace(int token, int at, params byte[] il)
        {
            var found = image.AsSpan().IndexOf(il);
            Assert.IsGreaterThan(0, found, "The compiler wrote the expected code.");
            BitConverter.GetBytes(token).CopyTo(image, found + at);
        }

        Replace(0x06000003, 5, 0x03, 0x16, 0x2F, 0x0B, 0x72); // ldarg.1; ldc.i4.0; bge.s; ldstr
        Replace(0x7A000004, 2, 0x02, 0x7B, 0x01, 0x00, 0x00, 0x04, 0x2A); // ldarg.0; ldfld Box::A; ret
        Replace(0x7A000004, 2, 0x02, 0x28, 0x04, 0x00, 0x00, 0x06, 0x2A); // ldarg.0; call Two; ret
        var changed = fixture.WithImage(image);

        var run = await fixture.RunAsync("verify", changedOut, "--format", "msbuild", "--assembly", "Tokens=" + changed);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        CollectionAssert.AreEquivalent(new[] { "Check Unsupported", "Read Unsupported", "Call Refuted", "Same Proven" }, Statuses(changedOut), run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
        Assert.HasCount(2, lines);
        foreach (var (place, reason) in new[]
        {
            ("(12,24)", "Shop::Check loads a string with the token 0x06000003, which names no string; that is not valid code."),
            ("(22,23)", "Shop::Read uses the token 0x7A000004 (IL offset 1), which names nothing in the assembly; that is not valid code."),
        })
        {
            Assert.IsTrue(lines.Exists(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal) && l.Contains(reason, StringComparison.Ordinal)), place + " " + run);
        }

        StringAssert.Contains(DiagnosticLine(run, "SEL2001"), "BadImageFormatException");
    }

    /// <summary>
    /// <c>Kind</c> has no rule, but it stands in a class with <c>Spec.Always</c>, so the DLL is read for writes in it. Its <c>switch</c> gets a number of targets that the method has no room for.
    /// The run ended there without a result for any rule.
    /// </summary>
    [TestMethod]
    public async Task DamagedMethodInAClassWithARuleLeavesOnlyTheRulesOfThisClassOpen() // issue 479
    {
        var fixture = Fixture.Create("DamagedClass", """
            using System;
            using Selvage;

            public sealed class Meter
            {
                private long _count;

                private void Holds() { Spec.Always(_count >= 0L); }

                [Verify]
                public Meter(long count)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(count < 0);
                    if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
                    _count = count;
                }

                [Verify]
                public long Read()
                {
                    Spec.Ensures((long r) => r >= 0);

                    return _count;
                }

                public int Kind(int n)
                {
                    switch (n) { case 0: return 5; case 1: return 77; case 2: return 9; default: return 1; }
                }
            }

            public static class Other
            {
                [Verify]
                public static int Same(int n)
                {
                    Spec.Ensures((int r) => r == n);

                    return n;
                }
            }
            """);
        var compiledOut = fixture.NewOut("compiled");
        var compiled = await fixture.RunAsync("verify", compiledOut);
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        byte[] il = [0x03, 0x45, 0x03, 0x00, 0x00, 0x00]; // ldarg.1; switch with three targets
        var at = image.AsSpan().IndexOf(il);
        Assert.IsGreaterThan(0, at, "The compiler wrote the expected code.");
        image[at + 2] = 100;
        var changedOut = fixture.NewOut("changed");
        var run = await fixture.RunAsync("verify", changedOut, "--format", "msbuild", "--assembly", "DamagedClass=" + fixture.WithImage(image));

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(2, run.Out.Split('\n').Count(l => l.Contains("error SEL3004: ", StringComparison.Ordinal)
            && l.Contains("Spec.Always of the class cannot be relied on: 'Kind' of Meter has code that this check does not read.", StringComparison.Ordinal)), run.ToString());
        var results = E2E.ReadResult(changedOut).Results;
        Assert.HasCount(3, results, run.ToString());
        foreach (var rule in results)
        {
            Assert.AreEqual(rule.Title == "Same" ? ResultStatus.Proven : ResultStatus.Unknown, rule.Status, rule.Title + " " + run);
        }
    }

    /// <summary>
    /// In the DLL one token of each method is replaced by that of another method, so that it takes a <c>Nullable</c> or a struct for one of another type. Lean does not tell them apart: every rule was
    /// proven, and for 123456789 each of the methods returns something else on .NET. The search does not come to that input.
    /// </summary>
    [TestMethod]
    public async Task NullableAndStructInThePlaceOfAnotherAreRefused()
    {
        var fixture = Fixture.Create("Lengths", """
            using System; using System.Runtime.CompilerServices;
            using Selvage;

            public struct Small { public int X; public Small(int x) { X = x; } public int Get() => X; }
            public struct Big { public int A; public int B; public int C; public Big(int a) { A = a; B = a; C = a; } public int Last() => C; }
            public delegate long OfInt(int? x, long y);
            public delegate long OfLong(long? x, long y);

            public static class Shop
            {
                [Verify]
                public static int Reset(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    if (a * 7 != 864197523) return 0;
                    int? n = a;
                    n = null;
                    return n.GetValueOrDefault();
                }

                [Verify]
                public static long Read(int a)
                {
                    Spec.Ensures((long r) => r == 0);
                    if (a * 7 != 864197523) return 0;
                    int? n = null;
                    return n.GetValueOrDefault();
                }

                [Verify]
                public static int Store(int a)
                {
                    Spec.Ensures((int r) => r == 5);
                    if (a * 7 != 864197523) return 5;
                    var s = NewSmall();
                    return s.Get();
                }

                [Verify]
                public static long Call(int a)
                {
                    Spec.Ensures((long r) => r == 0);
                    if (a * 7 != 864197523) return 0;
                    return RunLong(new OfLong(First), 77);
                }

                [Verify]
                public static long Give(int a)
                {
                    Spec.Ensures((long r) => r == 0);
                    if (a * 7 != 864197523) return 0;
                    return RunRow(new OfRow(Second), 77);
                }

                [Verify]
                public static bool Both(int a)
                {
                    Spec.Ensures((bool r) => r);
                    Func<int?, bool> f = x => x.HasValue;
                    Func<long?, bool> g = x => x.HasValue;
                    return f(a) && g(a);
                }

                [MethodImpl(MethodImplOptions.NoInlining)] public static Small NewSmall() => new Small(5);
                [MethodImpl(MethodImplOptions.NoInlining)] public static Big NewBig() => new Big(5);
                [MethodImpl(MethodImplOptions.NoInlining)] public static long First(long? x, long y) => x.GetValueOrDefault();
                [MethodImpl(MethodImplOptions.NoInlining)] public static long RunLong(OfLong f, long y) => f(null, y);
                [MethodImpl(MethodImplOptions.NoInlining)] public static long RunInt(OfInt f, long y) => f(null, y);
                [MethodImpl(MethodImplOptions.NoInlining)] public static long Second(Row x, long y) => x == null ? 0 : 1;
                [MethodImpl(MethodImplOptions.NoInlining)] public static long RunRow(OfRow f, long y) => f(null, y);

                public static void OtherReset(byte? n) { n = null; }
                public static long OtherRead(long? n) => n.GetValueOrDefault();
                public static int OtherStore() { var b = NewBig(); return b.Last(); }
                public static long OtherCall(OfInt f) => RunInt(f, 1);
                public static long OtherRunRow(OfOnly f, long y) => f(default, y);
            }

            public sealed class Row { }
            public struct Only { public long A; public long B; public long C; }
            public delegate long OfRow(Row x, long y);
            public delegate long OfOnly(Only x, long y);
            """);
        string[] Statuses(string outDir) => E2E.ReadResult(outDir).Results.Select(r => $"{r.Title} {r.Status}").ToArray();
        var (compiledOut, changedOut) = (fixture.NewOut("compiled"), fixture.NewOut("changed"));
        var compiled = await fixture.RunAsync("verify", compiledOut);
        CollectionAssert.AreEquivalent(new[] { "Reset Proven", "Read Proven", "Store Proven", "Call Proven", "Give Proven", "Both Proven" }, Statuses(compiledOut), "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var shop = System.Reflection.Assembly.Load(image).GetType("Shop")!;
        // Every operand behind the opcode, in their order.
        void Replace(string method, params byte[] opcode)
        {
            byte[] Code(string name) => shop.GetMethod(name)!.GetMethodBody()!.GetILAsByteArray()!;
            foreach (var (to, from) in Places(Code(method), opcode).Zip(Places(Code("Other" + method), opcode)))
            {
                Code("Other" + method).AsSpan(from, 4).CopyTo(image.AsSpan(image.AsSpan().IndexOf(Code(method)) + to));
            }
        }

        static IEnumerable<int> Places(byte[] il, byte[] opcode) => Enumerable.Range(0, il.Length - 4 - opcode.Length).Where(at => il.AsSpan(at, opcode.Length).SequenceEqual(opcode)).Select(at => at + opcode.Length);

        Replace("Reset", 0xFE, 0x15);
        Replace("Read", 0x28);
        Replace("Store", 0x28);
        Replace("Call", 0x28);
        // Of the struct this delegate takes nothing else in the program says what it is.
        Replace("RunRow", 0x6F);
        var changed = fixture.WithImage(image);
        Assert.AreEqual(123456789, System.Reflection.Assembly.Load(image).GetType("Shop")!.GetMethod("Reset")!.Invoke(null, [123456789]), "The rule is false for the changed DLL.");

        var run = await fixture.RunAsync("verify", changedOut, "--format", "msbuild", "--assembly", "Lengths=" + changed);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        CollectionAssert.AreEquivalent(new[] { "Reset Unsupported", "Read Unsupported", "Store Unsupported", "Call Unsupported", "Give Unsupported", "Both Proven" }, Statuses(changedOut), run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
        foreach (var (place, reason) in new[]
        {
            ("(12,23)", "Shop::Reset clears a variable with an initobj for another type (IL offset 22); that is outside the profile."),
            ("(22,24)", "The method Shop::Read uses a Nullable, an ImmutableArray or a struct as one of another type (IL offset "),
            ("(31,23)", "The method Shop::Store uses a Nullable, an ImmutableArray or a struct as one of another type (IL offset "),
            ("(40,24)", "The method Shop::RunInt calls a delegate, and the program makes one of Shop::First, which takes another Nullable or struct (IL offset "),
            ("(48,24)", "The method Shop::RunRow has an invalid path: the instruction finds other values than it needs"),
        })
        {
            Assert.IsTrue(lines.Exists(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal) && l.Contains(reason, StringComparison.Ordinal)), place + " " + run);
        }
    }

    /// <summary>
    /// In the DLL the constructor in the <c>try</c> writes to the variable the handler reads. It stores 1 in <c>A</c> and then throws. The model said that the old value stays: both rules were proven, and
    /// for 1234003719 the methods return 1 on .NET. The search does not come to that input.
    /// </summary>
    [TestMethod]
    public async Task VariableAConstructorHasLeftHalfWrittenIsRefused()
    {
        var fixture = Fixture.Create("Halves", """
            using System;
            using Selvage;

            public readonly struct Half { public readonly int A; public readonly int B; public Half(int a) { A = 1; B = checked(a + a); } }

            public static class Shop
            {
                [Verify]
                public static int Local(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    if (a % 1000003 != 17 || a / 1000003 != 1234) return 0;
                    Half t = default;
                    try { var s = new Half(int.MaxValue); return s.A - s.B; } catch (OverflowException) { return t.A; }
                }

                [Verify]
                public static int Parameter(Half p, int a)
                {
                    Spec.Ensures((int r) => r == 0 || r == p.A);
                    if (a % 1000003 != 17 || a / 1000003 != 1234) return 0;
                    try { var s = new Half(int.MaxValue); return s.A - s.B; } catch (OverflowException) { return p.A; }
                }
            }
            """);
        string[] Statuses(string outDir) => E2E.ReadResult(outDir).Results.Select(r => $"{r.Title} {r.Status}").ToArray();
        var (compiledOut, changedOut) = (fixture.NewOut("compiled"), fixture.NewOut("changed"));
        var compiled = await fixture.RunAsync("verify", compiledOut);
        CollectionAssert.AreEquivalent(new[] { "Local Proven", "Parameter Proven" }, Statuses(compiledOut), "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var shop = System.Reflection.Assembly.Load(image).GetType("Shop")!;
        // The address in front of the constructor, and the loads in front of the two fields.
        void Replace(string method, byte[] address, byte load, byte[] otherAddress, byte otherLoad)
        {
            var code = shop.GetMethod(method)!.GetMethodBody()!.GetILAsByteArray()!;
            var body = image.AsSpan(image.AsSpan().IndexOf(code), code.Length);
            byte[] call = [.. address, 0x20, 0xFF, 0xFF, 0xFF, 0x7F], field = [load, 0x7B];
            otherAddress.CopyTo(body[body.IndexOf(call)..]);
            for (var next = body.IndexOf(field); next >= 0; next = body.IndexOf(field))
            {
                body[next] = otherLoad;
            }
        }

        Replace("Local", [0x12, 1], 0x07, [0x12, 0], 0x06);
        Replace("Parameter", [0x12, 0], 0x06, [0x0F, 0], 0x02);
        var changed = fixture.WithImage(image);
        var other = System.Reflection.Assembly.Load(image).GetType("Shop")!;
        Assert.AreEqual(1, other.GetMethod("Local")!.Invoke(null, [1234003719]), "The rule is false for the changed DLL.");
        Assert.AreEqual(1, other.GetMethod("Parameter")!.Invoke(null, [null, 1234003719]), "The rule is false for the changed DLL.");

        var run = await fixture.RunAsync("verify", changedOut, "--format", "msbuild", "--assembly", "Halves=" + changed);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        CollectionAssert.AreEquivalent(new[] { "Local Unsupported", "Parameter Unsupported" }, Statuses(changedOut), run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
        foreach (var (place, reason) in new[]
        {
            ("(9,23)", "The method Shop::Local reads a struct in a local variable that it has not set on every path (IL offset 64)."),
            ("(18,23)", "The method Shop::Parameter reads a struct in a parameter that a constructor may have left half written (IL offset 57)."),
        })
        {
            Assert.IsTrue(lines.Exists(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal) && l.Contains(reason, StringComparison.Ordinal)), place + " " + run);
        }
    }

    /// <summary>
    /// In the DLL one token of each method is replaced by that of another method, so that <c>SequenceEqual</c>, the comparer or the delegate is one for another class than the arrays have. The model knows
    /// arrays and comparers without their types: every rule was proven, but for 123456789 three of the methods throw, because the runtime does not find the interface in the comparer. The search does not come to that input.
    /// In the fourth, only the delegate is one for another class.
    /// </summary>
    [TestMethod]
    public async Task SequenceEqualOnEntriesOfAnotherClassIsRefused()
    {
        var fixture = Fixture.Create("Classes", """
            using System; using System.Collections.Generic; using System.Linq;
            using Selvage;

            public interface IKey { }
            public sealed class Row : IKey { public int A; }
            public sealed class Cell { public int A; }

            public static class Shop
            {
                static bool SameRow(Row? x, Row? y) => x is null ? y is null : y is not null && x.A == y.A;
                static bool SameCell(Cell? x, Cell? y) => x is null ? y is null : y is not null && x.A == y.A;
                static bool SameObject(object? x, object? y) => SameRow(x as Row, y as Row);

                [Verify]
                public static bool Entries(Row?[] a, Row?[] b, int n)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => unchecked(n * 7) != 864197523 || r == Spec.SameValues(a, b));
                    if (unchecked(n * 7) != 864197523) return true;
                    return Enumerable.SequenceEqual(a, b, EqualityComparer<Row?>.Create(SameRow));
                }

                [Verify]
                public static bool Compared(Row?[] a, Row?[] b, int n)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => unchecked(n * 7) != 864197523 || r == Spec.SameValues(a, b));
                    if (unchecked(n * 7) != 864197523) return true;
                    return Enumerable.SequenceEqual(a, b, EqualityComparer<Row?>.Create(SameRow));
                }

                [Verify]
                public static bool Made(Row?[] a, Row?[] b, int n)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => unchecked(n * 7) != 864197523 || r == Spec.SameValues(a, b));
                    if (unchecked(n * 7) != 864197523) return true;
                    return Enumerable.SequenceEqual(a, b, EqualityComparer<Row?>.Create(new Func<Row?, Row?, bool>(SameRow)));
                }

                [Verify]
                public static bool Handed(Row?[] a, Row?[] b, int n)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => unchecked(n * 7) != 864197523 || r == Spec.SameValues(a, b));
                    if (unchecked(n * 7) != 864197523) return true;
                    return OfRows(a, b, EqualityComparer<Row?>.Create(SameRow));
                }

                [Verify]
                public static bool Base(Row?[] a, Row?[] b)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => r == Spec.SameValues(a, b));
                    IReadOnlyList<Row?> list = b;
                    return Enumerable.SequenceEqual<IKey?>(a, list, EqualityComparer<object?>.Create(SameObject));
                }

                static bool OfRows(Row?[] a, Row?[] b, IEqualityComparer<Row?> c) => Enumerable.SequenceEqual(a, b, c);
                static bool OfCells(Cell?[] a, Cell?[] b, IEqualityComparer<Cell?> c) => Enumerable.SequenceEqual(a, b, c);

                public static bool Others(Cell?[] a, Cell?[] b, bool c)
                    => c ? Enumerable.SequenceEqual(a, b, EqualityComparer<Cell?>.Create(new Func<Cell?, Cell?, bool>(SameCell))) : OfCells(a, b, null!);
            }
            """);
        string[] Statuses(string outDir) => E2E.ReadResult(outDir).Results.Select(r => $"{r.Title} {r.Status}").ToArray();
        var (compiledOut, changedOut) = (fixture.NewOut("compiled"), fixture.NewOut("changed"));
        var compiled = await fixture.RunAsync("verify", compiledOut);
        CollectionAssert.AreEquivalent(new[] { "Entries Proven", "Compared Proven", "Made Proven", "Handed Proven", "Base Proven" }, Statuses(compiledOut), "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var shop = System.Reflection.Assembly.Load(image).GetType("Shop")!;
        byte[] Code(string name) => shop.GetMethod(name)!.GetMethodBody()!.GetILAsByteArray()!;
        // The operands of the calls or of the newobj: a token of a method, a member or a generic method.
        static int[] Operands(byte[] il, byte opcode) => [.. Enumerable.Range(1, il.Length - 4).Where(at => il[at - 1] == opcode && il[at + 3] is 0x06 or 0x0A or 0x2B)];
        void Replace(string method, byte opcode, int to, int from)
            => Code("Others").AsSpan(Operands(Code("Others"), opcode)[from], 4).CopyTo(image.AsSpan(image.AsSpan().IndexOf(Code(method)) + Operands(Code(method), opcode)[to]));

        const byte call = 0x28, create = 0x73;
        // In the method Others the call of OfCells comes first.
        Replace("Entries", call, 1, 2);
        Replace("Compared", call, 0, 1);
        Replace("Made", create, 0, 0);
        Replace("Handed", call, 1, 0);
        var changed = fixture.WithImage(image);
        var loaded = System.Reflection.Assembly.Load(image);
        var rows = Array.CreateInstance(loaded.GetType("Row")!, 1);
        foreach (var name in new[] { "Entries", "Compared", "Handed" })
        {
            var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => loaded.GetType("Shop")!.GetMethod(name)!.Invoke(null, [rows, rows, 123456789]), name);
            Assert.IsInstanceOfType<EntryPointNotFoundException>(thrown.InnerException, "The rule is false for the changed DLL.");
        }

        var run = await fixture.RunAsync("verify", changedOut, "--format", "msbuild", "--assembly", "Classes=" + changed);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        CollectionAssert.AreEquivalent(new[] { "Entries Unsupported", "Compared Unsupported", "Made Unsupported", "Handed Unsupported", "Base Proven" }, Statuses(changedOut), run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
        foreach (var (place, method) in new[] { ("(15,24)", "Entries"), ("(24,24)", "Compared"), ("(33,24)", "Made"), ("(42,24)", "Handed") })
        {
            Assert.IsTrue(lines.Exists(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal)
                && l.Contains($"The method Shop::{method} uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset ", StringComparison.Ordinal)), place + " " + run);
        }
    }

    /// <summary>
    /// The object a delegate is made on becomes the first argument of its method, and nothing compares its class. One changed token makes the delegate on the comparer of another class, and the method hands that to
    /// <c>SequenceEqual</c>: the rule was proven and .NET throws for 123456789. About the DLL of the compiler the rule stays open, because the model does not know what a comparer class of the assembly does; that the
    /// method is not refused there is in the unit tests.
    /// </summary>
    [TestMethod]
    public async Task DelegateOnAnObjectOfAnotherClassIsRefused()
    {
        var fixture = Fixture.Create("Bound", """
            using System; using System.Collections.Generic; using System.Linq;
            using Selvage;

            public sealed class Row { public int A; }
            public sealed class Cell { public int A; }
            public sealed class ByRow : IEqualityComparer<Row?>
            {
                public bool Equals(Row? x, Row? y) => true; public int GetHashCode(Row? x) => 0;
                public bool Go(Row?[] a, Row?[] b) => Enumerable.SequenceEqual(a, b, this);
            }

            public static class Shop
            {
                static bool SameRow(Row? x, Row? y) => x is null ? y is null : y is not null && x.A == y.A;
                static bool SameObject(object? x, object? y) => SameRow(x as Row, y as Row);
                static ByRow OfRow() => new ByRow();
                static EqualityComparer<Cell?> OfCell() => EqualityComparer<Cell?>.Create(SameObject);

                [Verify]
                public static bool Bound(Row?[] a, Row?[] b, int n)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => unchecked(n * 7) != 864197523 || r == Spec.SameValues(a, b));
                    if (unchecked(n * 7) != 864197523) return true;
                    Func<Row?[], Row?[], bool> f = OfRow().Go;
                    return f(a, b);
                }

                public static object Uses() => OfCell();
            }
            """);
        var build = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["build", fixture.ProjectPath, "-c", "Release", "-nologo", "-v:q"], fixture.Directory, TimeSpan.FromMinutes(5)));
        Assert.AreEqual(0, build.ExitCode, build.ToString());

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var shop = System.Reflection.Assembly.Load(image).GetType("Shop")!;
        int Token(string name) => shop.GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.MetadataToken;
        var code = shop.GetMethod("Bound")!.GetMethodBody()!.GetILAsByteArray()!;
        byte[] Call(string name) => [0x28, .. BitConverter.GetBytes(Token(name))];
        Call("OfCell").CopyTo(image, image.AsSpan().IndexOf(code) + code.AsSpan().IndexOf(Call("OfRow")));
        var changed = fixture.WithImage(image);
        var loaded = System.Reflection.Assembly.Load(image);
        var rows = Array.CreateInstance(loaded.GetType("Row")!, 1);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => loaded.GetType("Shop")!.GetMethod("Bound")!.Invoke(null, [rows, rows, 123456789]));
        Assert.IsInstanceOfType<EntryPointNotFoundException>(thrown.InnerException, "The rule is false for the changed DLL.");

        var run = await fixture.RunAsync("verify", fixture.NewOut("changed"), "--format", "msbuild", "--assembly", "Bound=" + changed);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.Contains(l => l.StartsWith(fixture.SourcePath + "(20,24)", StringComparison.Ordinal)
            && l.Contains("SEL1101", StringComparison.Ordinal) && l.Contains("The method Shop::Bound uses an object, an array, a list, a comparer or a delegate as one of another type", StringComparison.Ordinal), run.Out.Split('\n'), run.ToString());
    }

    /// <summary>
    /// One changed token hands an object of one sealed class to a method for another one. The optimizing compiler of the runtime believes the signature: it calls the method of the other class, and answers <c>is</c>
    /// without a look at the object. The model asks the object, so the rules were proven and are false for 123456789. The DLL of the compiler stays proven.
    /// </summary>
    [TestMethod]
    public async Task ObjectOfAnotherClassIsRefused()
    {
        var fixture = Fixture.Create("Sealed", """
            using System.Runtime.CompilerServices;
            using Selvage;

            public abstract class Shape { public int Id; public abstract int Get(); }
            public sealed class One : Shape { public override int Get() => 1; }
            public sealed class Two : Shape { public override int Get() => 2; }

            public static class Case
            {
                const MethodImplOptions Optimized = MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization;
                [MethodImpl(Optimized)] static int OfOne(One s) => s.Get();
                [MethodImpl(Optimized)] static int OfTwo(Two s) => s.Get();
                [MethodImpl(Optimized)] static int AsOne(One s) => (object)s is Two ? 2 : 1;
                [MethodImpl(Optimized)] static int AsTwo(Two s) => (object)s is Two ? 2 : 1;

                [Verify]
                public static int Virtual(Two? t, int n)
                {
                    Spec.Requires(t is not null);
                    Spec.Ensures((int r) => r == 2);

                    // An input the search does not find: only n = 123456789 gets to the call.
                    if (unchecked(n * 7) != 864197523) return 2;
                    return OfTwo(t!);
                }

                [Verify]
                public static int Asked(Two? t, int n)
                {
                    Spec.Requires(t is not null);
                    Spec.Ensures((int r) => r == 2);

                    if (unchecked(n * 7) != 864197523) return 2;
                    return AsTwo(t!);
                }

                public static int Others(One o) => OfOne(o) + AsOne(o);
            }
            """);
        string[] Statuses(string outDir) => E2E.ReadResult(outDir).Results.Select(r => $"{r.Title} {r.Status}").ToArray();
        var (compiledOut, changedOut) = (fixture.NewOut("compiled"), fixture.NewOut("changed"));
        var compiled = await fixture.RunAsync("verify", compiledOut);
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, compiled.ToString());
        CollectionAssert.AreEquivalent(new[] { "Virtual Proven", "Asked Proven" }, Statuses(compiledOut), "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var type = System.Reflection.Assembly.Load(image).GetType("Case")!;
        byte[] Call(string name) => [0x28, .. BitConverter.GetBytes(type.GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.MetadataToken)];
        int Replace(string method, string from, string to)
        {
            var code = type.GetMethod(method)!.GetMethodBody()!.GetILAsByteArray()!;
            var at = code.AsSpan().IndexOf(Call(from));
            Call(to).CopyTo(image, image.AsSpan().IndexOf(code) + at);
            return at;
        }

        var offsets = new[] { ("(17,", "Virtual", Replace("Virtual", "OfTwo", "OfOne")), ("(28,", "Asked", Replace("Asked", "AsTwo", "AsOne")) };
        var changed = fixture.WithImage(image);
        var loaded = System.Reflection.Assembly.Load(image);
        foreach (var name in new[] { "Virtual", "Asked" })
        {
            Assert.AreEqual(1, loaded.GetType("Case")!.GetMethod(name)!.Invoke(null, [Activator.CreateInstance(loaded.GetType("Two")!), 123456789]), $"The rule of {name} is false for the changed DLL.");
        }

        var run = await fixture.RunAsync("verify", changedOut, "--format", "msbuild", "--assembly", "Sealed=" + changed);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        CollectionAssert.AreEquivalent(new[] { "Virtual Unsupported", "Asked Unsupported" }, Statuses(changedOut), run.ToString());
        foreach (var (line, method, offset) in offsets)
        {
            Assert.Contains(l => l.StartsWith(fixture.SourcePath + line, StringComparison.Ordinal) && l.Contains("SEL1101", StringComparison.Ordinal)
                && l.Contains($"The method Case::{method} uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset {offset})", StringComparison.Ordinal), run.Out.Split('\n'), method + " " + run);
        }
    }

    /// <summary>
    /// A reference to <c>Func.Invoke</c> that names the class instead of the type parameter names a method .NET does not have. The model saw the same kinds of value in both, the rule was proven, and .NET throws
    /// for 123456789.
    /// </summary>
    [TestMethod]
    public async Task CallOfAMemberWithASignatureNetDoesNotHaveIsRefused()
    {
        var fixture = Fixture.Create("Invoked", """
            using System;
            using Selvage;

            public sealed class Row { public int A; }

            public static class Shop
            {
                static bool IsNull(Row? x) => x is null;
                static bool Call(Row? x) { Func<Row?, bool> f = IsNull; return f(x); }

                [Verify]
                public static bool Invoked(Row? x, int n)
                {
                    Spec.Ensures((bool r) => unchecked(n * 7) != 864197523 || r == (x == null));
                    if (unchecked(n * 7) != 864197523) return true;
                    return Call(x);
                }
            }
            """);
        var compiled = await fixture.RunAsync("verify", fixture.NewOut("compiled"));
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, "Neighbouring case, the DLL of the compiler: " + compiled);

        // An instance method with one parameter: the result !1, then !0 (ECMA-335 II.23.2.2), which becomes the class Row, as a TypeDefOrRef.
        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var row = System.Reflection.Assembly.Load(image).GetType("Row")!.MetadataToken & 0xFFFFFF;
        byte[] signature = [0x20, 1, 0x13, 1, 0x13, 0];
        new byte[] { 0x12, checked((byte)(row << 2)) }.CopyTo(image, image.AsSpan().IndexOf(signature) + 4);
        var changed = fixture.WithImage(image);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => System.Reflection.Assembly.Load(image).GetType("Shop")!.GetMethod("Invoked")!.Invoke(null, [null, 123456789]));
        Assert.IsInstanceOfType<MissingMethodException>(thrown.InnerException, "The rule is false for the changed DLL.");

        var run = await fixture.RunAsync("verify", fixture.NewOut("changed"), "--format", "msbuild", "--assembly", "Invoked=" + changed);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.Contains(l => l.StartsWith(fixture.SourcePath + "(12,24)", StringComparison.Ordinal)
            && l.Contains("SEL1101", StringComparison.Ordinal) && l.Contains("Shop::Call uses System.Func`2::Invoke with parameters or a result that .NET does not have there (IL offset ", StringComparison.Ordinal), run.Out.Split('\n'), run.ToString());
    }

    /// <summary>
    /// The neighbouring case of the refused <c>SequenceEqual</c>: a collection of .NET goes to <c>string.Join</c> and into a parameter for an interface, next to a <c>SequenceEqual</c> that has nothing to do with it. Its type is not
    /// known, but nothing asks for it.
    /// </summary>
    [TestMethod]
    public async Task CollectionOfAnUnknownTypeNextToSequenceEqualStaysProven()
    {
        var fixture = Fixture.Create("Names", """
            using System; using System.Collections.Generic; using System.Linq;
            using Selvage;

            public sealed class Row { public int A; }

            public static class Shop
            {
                static readonly HashSet<string> Known = new();
                static readonly HashSet<int> Numbers = new();
                static bool SameRow(Row? x, Row? y) => x is null ? y is null : y is not null && x.A == y.A;
                static bool Has(IReadOnlyCollection<int>? x) => x is not null;

                [Verify]
                public static bool Guarded(Row?[] a, Row?[] b, int n)
                {
                    Spec.Requires(a is not null && b is not null && n >= 0);
                    Spec.Ensures((bool r) => r == Spec.SameValues(a, b));
                    if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), "Known are " + string.Join(", ", Known));
                    return Enumerable.SequenceEqual(a, b, EqualityComparer<Row?>.Create(SameRow));
                }

                [Verify]
                public static bool Helper(Row?[] a, Row?[] b)
                {
                    Spec.Requires(a is not null && b is not null);
                    Spec.Ensures((bool r) => r == Spec.SameValues(a, b));
                    return Has(Numbers) && Enumerable.SequenceEqual(a, b, EqualityComparer<Row?>.Create(SameRow));
                }
            }
            """);
        var run = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "2 of 2 required rules proven");
    }

    [TestMethod]
    public async Task ProjectInTheNewestLanguageWithMethodsOfTheSameNameIsProven()
    {
        var fixture = Fixture.Create("Modern", Sources.Modern);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        Assert.HasCount(3, results);
        Assert.HasCount(3, results.Select(r => r.Rule).Distinct());
        Assert.HasCount(3, results.Select(r => r.Subject!.Signature).Distinct());
        Assert.IsTrue(results.All(r => r.Title == "Next"));
    }

    [TestMethod]
    public async Task LanguageVersionSelvageCannotReadStopsTheRun()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        // The DLL is there; now the project asks for a version from the future. It is read without being built.
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", "<PropertyGroup><LangVersion>99.0</LangVersion></PropertyGroup></Project>"));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Ledger=" + fixture.AssemblyPath);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, $"{Codes.CatalogInvalid}: The compiler inputs of '{fixture.ProjectPath}' cannot be read as the compiler reads them: error CS1617");
        StringAssert.Contains(run.All, "This version of Selvage reads up to C# 15.0.");
    }

    [TestMethod]
    public async Task RuleAboutAnEnumIsProvenForAllValues()
    {
        var fixture = Fixture.Create("Signal", Sources.Signal("Light.Red"));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual("Signal.Light Signal.Lights::Next(Signal.Light)", E2E.ReadResult(outDir).Results.Single().Subject!.Signature);
    }

    [TestMethod]
    public async Task EnumValueWithoutANameRefutesARuleThatForgotIt()
    {
        // Right for every named value; only a value like (Light)3 comes back unchanged.
        var fixture = Fixture.Create("Signal", Sources.Signal("current == Light.Green || current == Light.Yellow ? Light.Red : current"));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(DiagnosticLine(run, "SEL2001"), "(no name in Light)");
    }

    [TestMethod]
    public async Task ConstantOfTheOwnNamespaceIsNotMistakenForOneOfTheSameNameOutside()
    {
        var fixture = Fixture.Create("Decoy", """
            using Selvage;
            namespace N
            {
                public static class Limits { public const short Max = 5; }
                public static class Decoy
                {
                    [Verify] public static int Five(int a) { Spec.Ensures((int r) => r == Limits.Max); return 99; }
                }
            }
            public static class Limits { public const short Max = 99; }
            """);

        var run = await fixture.RunAsync("verify", fixture.NewOut());

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
    }

    [TestMethod]
    public async Task FieldNamedLikeTheReturnValueIsRejectedAndNotProven()
    {
        var fixture = Fixture.Create("Tautology", """
            using Selvage;
            public static class Tautology
            {
                internal static int result;
                [Verify, Transition(InitialState = 0, StateCount = 4, ActionCount = 2)]
                public static int Decide(int state, int action) { Spec.Step(result); return state; }
            }
            """);

        var run = await fixture.RunAsync("verify", fixture.NewOut());

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, fixture.SourcePath + "(6,65): error SEL1004");
    }

    /// <summary>The rule was proven although one call throws: the search does not get to the type, because one input in 2^32 needs it (issue 130).</summary>
    [TestMethod]
    [DataRow("[StructLayout(LayoutKind.Explicit)] public struct Mixed { [FieldOffset(0)] public object Text; [FieldOffset(0)] public int Number; }", false)]
    [DataRow("public struct Mixed { public object Text; public int Number; }", true, DisplayName = "the same struct with bytes of its own for every field")]
    public async Task MethodThatNeedsATypeTheRuntimeDoesNotLoadIsNotProven(string type, bool proven)
    {
        var source = $$"""
            using System.Runtime.InteropServices;
            using Selvage;

            namespace Loading;

            {{type}}

            public sealed class Holder { public Mixed Value; public int Count; }

            public static class Case
            {
                static int Rare() => new Holder().Count;

                [Verify]
                public static int Counted(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return unchecked(a * 7 + 3) == 123456 ? Rare() : 0;
                }
            }
            """;
        var fixture = Fixture.Create("Loading", source);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(proven ? ResultStatus.Proven : ResultStatus.Unsupported, rule.Status, run.ToString());
        if (!proven)
        {
            Assert.AreEqual(Codes.UnsupportedExtraction, rule.Code);
            StringAssert.Contains(rule.Reason, "Loading.Case::Rare needs Loading.Holder, a type that may not load");
        }
    }

    [TestMethod]
    public async Task MethodBehindAStaticConstructorIsNotProven()
    {
        var fixture = Fixture.Create("Early", Sources.StaticConstructor);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.UnsupportedExtraction, rule.Code);
        StringAssert.Contains(rule.Reason, "static constructor");
    }

    [TestMethod]
    public async Task WrongMethodOutsideTheCilModelIsStillRefutedWithInputs()
    {
        var fixture = Fixture.Create("Outside", Sources.OutsideTheModel("Same(a) || b"));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Refuted, rule.Status);
        Assert.HasCount(2, rule.Counterexample!.Args);
    }

    // issue 207
    [TestMethod]
    public async Task OneMethodIsProvenWithoutADecisionAboutTheProject()
    {
        var fixture = Fixture.Create("Mixed", Sources.Mixed.Replace("[Verify]\n    public static long SumTo", """
            [Verify]
                public static int Sign(int a)
                {
                    Spec.Ensures((int r) => r >= 0);
                    return a < 0 ? 0 : 1;
                }

                [Verify]
                public static int Twin(int a)
                {
                    Spec.Ensures((int r) => r == 0);
                    return 0;
                }

                [Verify]
                public static int Twin(long a)
                {
                    Spec.Ensures((int r) => r == 1);
                    return 1;
                }

                public static int Unmarked(int a) => a;

                [Verify]
                public static long SumTo
            """, StringComparison.Ordinal));
        var output = Path.Combine(Path.GetDirectoryName(fixture.ProjectPath)!, "obj", "selvage");
        Task<CliResult> Prove(string method) => Cli.RunAsync("prove", method, "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot);

        async Task Ends(string method, int code, string status)
        {
            var run = await Prove(method);
            Assert.AreEqual(code, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, status);
            StringAssert.EndsWith(run.Out, "It is no release: run a Release build for the whole project.\n");
            var others = new[] { "Sign", "Twin", "SumTo", "Outstanding" }.Where(m => !method.Contains(m, StringComparison.Ordinal));
            Assert.DoesNotContain(m => run.Out.Contains(m, StringComparison.Ordinal), others, run.ToString());
        }

        await Ends("Sign", 0, "Sign  Proven\n");
        await Ends("Amounts.Outstanding", ExitCodes.Refuted, "Counterexample: (");
        await Ends("Mixed.Amounts.SumTo", ExitCodes.Open, "SEL3001");
        await Ends("System.Int32 Mixed.Amounts::Twin(System.Int64)", 0, "Twin  Proven\n");
        var proved = Directory.GetFiles(Path.Combine(output, "prove", "net11-release"));
        Assert.IsEmpty(proved, "No result, no report and no receipt.");
        Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(fixture.ProjectPath)!, ProofIndex.FileName)));

        async Task Refused(string method, params string[] parts)
        {
            var run = await Prove(method);
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Error, Codes.InvalidArguments);
            foreach (var part in parts)
            {
                StringAssert.Contains(run.Error, part);
            }
        }

        await Refused("Twin", "Twin(System.Int32)", "Twin(System.Int64)");
        await Refused("Unmarked", "has no [Verify]");
        await Refused("Gone", "no method 'Gone'");

        // What a release run left stays as it is, and nothing of prove counts for a check.
        var check = await fixture.RunAsync("check", output);
        Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, check.ToString());
        await fixture.RunAsync("verify", output);
        var profile = Path.Combine(output, "net11-release");
        Dictionary<string, string> State() => Directory.GetFiles(profile, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
        var before = State();
        await Ends("Sign", 0, "Sign  Proven\n");
        CollectionAssert.AreEquivalent(before, State());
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

        var unknown = await fixture.RunAsync("verify", all, "--rule", "NONEXISTING");
        Assert.AreEqual(ExitCodes.TechnicalError, unknown.ExitCode, unknown.ToString());
        StringAssert.Contains(unknown.Out, "NONEXISTING");
        Assert.IsNull(refuted.FreshProof, "Nothing was proven for a refuted rule.");

        // One rule is checked again and the decision is about both. It names its own run, the other rule keeps that of its evidence.
        var again = await fixture.RunAsync("verify", all, "--rule", refuted.Rule, "--run", "again");
        Assert.AreEqual(ExitCodes.Refuted, again.ExitCode, again.ToString());
        var decided = E2E.ReadResult(all);
        Assert.AreEqual("again", decided.Run);
        Assert.AreEqual("again", decided.Results.Single(r => r.Rule == refuted.Rule).Run);
        Assert.IsNotNull(open.Run);
        Assert.AreEqual(open.Run, decided.Results.Single(r => r.Rule == open.Rule).Run);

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

    /// <summary>What a process leaves that is stopped while it works on a rule: any of its files, and what Lean had not finished writing.</summary>
    private static string Interrupt(string profile, string directory, bool evidence = false)
    {
        var job = Directory.CreateDirectory(Path.Combine(profile, directory)).FullName;
        foreach (var name in JobFile.All.Where(n => evidence || n != JobFile.Evidence).Append("hull.olean.tmp.4711"))
        {
            File.AppendAllText(Path.Combine(job, name), "");
        }

        return job;
    }

    [TestMethod]
    public async Task InterruptedRunOfARenamedRuleLeavesNothingBehind()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut();
        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var profile = E2E.ProfileDirectory(outDir);
        var renamed = Interrupt(profile, E2E.ReadResult(outDir).Results.Single().Rule, evidence: true);
        var interrupted = Interrupt(profile, "OLD123");
        var comparison = Directory.CreateDirectory(Path.Combine(profile, "comparison")).FullName;
        File.WriteAllText(Path.Combine(comparison, "comparison.lean"), "");
        var empty = Directory.CreateDirectory(Path.Combine(profile, "EMPTY1")).FullName;
        string[] foreign = [Path.Combine(profile, "NOTES1", "notes.txt"), Path.Combine(profile, "mine", "subject.json")];
        foreach (var file in foreign)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "keep");
        }

        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken, method: "Remaining"));
        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", outDir)).ExitCode);

        foreach (var directory in new[] { renamed, interrupted, comparison })
        {
            Assert.IsFalse(Directory.Exists(directory), directory);
        }

        Assert.IsTrue(Directory.Exists(empty), "Nobody can tell whose an empty directory is.");
        Assert.IsTrue(foreign.All(f => File.ReadAllText(f) == "keep"), "What no run wrote stays.");
        Assert.IsEmpty(E2E.ReadResult(outDir).Problems);
    }

    [TestMethod]
    public async Task ReleaseRunClearsInterruptedRunsBeforeItReadsTheProject()
    {
        var fixture = Fixture.Create("Uncompilable", Sources.Uncompilable);
        var outDir = fixture.NewOut();
        var interrupted = new[] { "run-1", "run-2" }.Select(run => Interrupt(E2E.ProfileDirectory(Path.Combine(outDir, run)), "OLD123")).ToList();

        var accept = await fixture.RunAsync("accept", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, accept.ExitCode, accept.ToString());
        Assert.DoesNotContain(Directory.Exists, interrupted);
    }

    [TestMethod]
    public async Task EveryFileInTheDirectoryOfARuleIsKnownToTheCleanUp()
    {
        // One rule is proven and has branches the prover is asked about. The other is right, but stays open: the solver and the parts are asked as well.
        var fixture = Fixture.Create("Files", """
            using Selvage;

            namespace Files;

            public static class Amounts
            {
                [Verify]
                public static long Outstanding(long total, long paid)
                {
                    Spec.Requires(total >= 0L && paid >= 0L);
                    Spec.Ensures((long result) => result >= 0L);

                    return total > paid ? checked(total - paid) : 0L;
                }

                [Verify]
                public static bool Square(long a, long b)
                {
                    Spec.Requires(a >= 0L && a <= 1000L && b >= 0L && b <= 1000L);
                    Spec.Ensures((bool r) => r);

                    return checked((a - b) * (a - b)) % 4L != 2L;
                }
            }
            """);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--second-kernel");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        CollectionAssert.AreEquivalent(new[] { ("Outstanding", ResultStatus.Proven), ("Square", ResultStatus.Unknown) }, results.Select(r => (r.Title, r.Status)).ToArray());
        foreach (var rule in results.Select(r => r.Rule))
        {
            var files = Directory.EnumerateFileSystemEntries(Path.Combine(E2E.ProfileDirectory(outDir), rule)).Select(f => Path.GetFileName(f)).ToList();
            CollectionAssert.IsSubsetOf(files, JobFile.All.ToList());
            CollectionAssert.IsSubsetOf(new[] { "evidence.json", "subject.json", "hull.lean", "lean.raw.json", "probe-input.txt" }, files);
        }
    }

    [TestMethod]
    public async Task TransitionMethodIsProven()
    {
        var fixture = Fixture.Create("Door", Sources.Door());
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.StartsWith(run.Out, "Selvage: 1 rule proven.");
        Assert.DoesNotContain("SEL", run.Out.Replace("Selvage", "", StringComparison.Ordinal), "Proven rules produce no build diagnostic.");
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
        var line = DiagnosticLine(run, "SEL2001");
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
        Assert.AreEqual("Code.cs", rule.SourceFile);
        Assert.AreEqual(11, rule.SourceLine, "The first postcondition is not shown.");
        var job = Path.Combine(E2E.ProfileDirectory(outDir), rule.Rule);
        var evidence = ReadEvidence(outDir, rule.Rule);
        Assert.IsNull(evidence.Observations, "No probing happened.");
        Assert.IsFalse(evidence.Verifier!.Verified, "The prover itself rejected the proof of the false statement.");
        Assert.IsTrue(File.Exists(Path.Combine(job, "lean.raw.json")));
    }

    [TestMethod]
    public async Task WithoutProbingAProofAloneIsNoRelease()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.Fixture.NewOut("no-probe");

        var path = Path.Join(outDir, ProofIndex.FileName);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var run = await sample.Fixture.RunAsync("verify", outDir, "--no-probe", "--reuse", path);

            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            var result = E2E.ReadResult(outDir);
            Assert.IsFalse(result.Released);
            Assert.IsTrue(result.Results.All(r => r.Code == Codes.EmptyDomain && r.Status == ResultStatus.Error), run.Out);
            Assert.IsEmpty(E2E.ReadJson(path)["proofs"]!.AsObject());
        }
    }

    /// <summary>Many build servers hand over a variable that is not defined as an empty one.</summary>
    [TestMethod]
    public async Task EmptyVariableForLakeCountsAsNotSet()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());

        var run = await Cli.RunAsync(new Dictionary<string, string?> { ["SELVAGE_LAKE"] = "" }, fixture.Args("verify", fixture.NewOut("a")));

        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
    }

    [TestMethod]
    public async Task MissingProverIsReportedAsMissingComponent()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var missing = Path.Combine(E2E.NewDirectory("no-tool"), "lake");
        var outDir = fixture.NewOut("a");

        var byOption = await fixture.RunAsync("verify", outDir, "--lake", missing);
        var byEnvironment = await Cli.RunAsync(new Dictionary<string, string?> { ["SELVAGE_LAKE"] = missing }, fixture.Args("verify", fixture.NewOut("b")));

        foreach (var run in new[] { byOption, byEnvironment })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, Codes.MissingComponent);
        }

        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.MissingComponent, rule.Code);
        Assert.IsNull(rule.Tool, "Without the prover there is no tool identity.");
        Assert.IsNotNull(rule.Subject, "The assembly was identified before the prover was needed.");
    }

    [TestMethod]
    public async Task ProofPackageWhoseLibraryDoesNotBuildIsATechnicalError()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var proofs = E2E.NewProofRoot("broken-library");
        File.AppendAllText(Path.Combine(proofs, "Selvage", "Cil", "Semantics.lean"), "\ntheorem broken : False := trivial\n");
        var outDir = fixture.NewOut();

        var run = await Cli.RunAsync("verify", "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--proofs", proofs, "--out", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.ToolFailure, rule.Code);
        StringAssert.Contains(rule.Reason, "lake build Selvage exited with code 1: error: Selvage/Cil/Semantics.lean:", "The place of the error, not only that the build failed.");
    }

    [TestMethod]
    public async Task ToolThatIsNotTheProverIsATechnicalError()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();

        // dotnet knows no 'env lean' and ends with an error code.
        var run = await fixture.RunAsync("verify", outDir, "--lake", "dotnet");

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(Codes.ToolFailure, rule.Code);
        Assert.AreEqual(ResultStatus.Error, rule.Status);
    }

    /// <summary>A handwritten proof module is refused with its violations before anything is proven; also an open one is no open rule.</summary>
    [TestMethod]
    [DataRow("theorem obligation : True := by\n  sorry\n", new[] { "2: 'sorry' is not allowed in proof modules." }, DisplayName = "open proof")]
    [DataRow("axiom cheat : False\n", new[] { "1: The declaration 'axiom' is not allowed in proof modules." }, DisplayName = "one forbidden declaration")]
    [DataRow("theorem a : True := trivial\naxiom cheat : False\n#eval 1\n", new[] { "2: The declaration 'axiom' is not allowed in proof modules.", "3: '#eval' is not allowed in proof modules." }, DisplayName = "several violations")]
    public async Task ForbiddenConstructInAProofModuleEndsTheRun(string lean, string[] violations)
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
            CollectionAssert.AreEqual(violations.Select(v => $"Error: {Codes.ProofPolicy}: Ledger/Outstanding.lean:{v}").ToArray(), PolicyErrors(run), run.ToString());
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "result.json")), "No rule was judged.");
        }
        finally
        {
            Directory.Delete(module, recursive: true);
        }
    }

    /// <summary>
    /// The library itself (issue 154). It has a proof root of its own, so that the shared one stays as it is. A tactic and a higher limit for
    /// the search are what the library consists of; an implementation in place of a definition and a theorem the kernel never saw are not.
    /// </summary>
    [TestMethod]
    public async Task ForbiddenConstructInTheLibraryEndsEveryCommand()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var proofs = E2E.NewProofRoot("library-policy");
        var library = Path.Combine(proofs, "Selvage", "Program.lean");
        File.AppendAllText(library, "\nmacro \"library_policy\" : tactic => `(tactic| trivial)\n\nset_option maxHeartbeats 400000 in\ntheorem libraryPolicy : True := by library_policy\n");
        var outDir = fixture.NewOut();
        string[] Args(string command) => [command, "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--proofs", proofs, "--out", command == "accept" ? Path.Combine(outDir, "accept") : outDir];

        foreach (var command in new[] { "verify", "check" })
        {
            var released = await Cli.RunAsync(Args(command));
            Assert.AreEqual(0, released.ExitCode, released.ToString());
            Assert.IsTrue(E2E.ReadResult(outDir).Released);
        }

        var line = File.ReadAllLines(library).Length;
        File.AppendAllText(library, "def slowPolicy (n : Nat) : Nat := n\n@[implemented_by slowPolicy] def fastPolicy (n : Nat) : Nat := n\n\nset_option debug.skipKernelTC true in\ntheorem uncheckedPolicy : True := trivial\n");
        string[] expected = [$"Error: {Codes.ProofPolicy}: Selvage/Program.lean:{line + 2}: 'implemented_by' is not allowed in proof modules.", $"Error: {Codes.ProofPolicy}: Selvage/Program.lean:{line + 4}: 'set_option debug' is not allowed in proof modules."];
        foreach (var command in new[] { "check", "verify", "accept" })
        {
            var refused = await Cli.RunAsync(Args(command));

            Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
            CollectionAssert.AreEqual((command == "accept" ? expected.Concat(expected) : expected).ToArray(), PolicyErrors(refused), "accept says it in each of its two runs.\n" + refused);
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "result.json")), command);
        }
    }

    private static string[] PolicyErrors(CliResult run)
        => run.Out.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Contains(Codes.ProofPolicy, StringComparison.Ordinal)).ToArray();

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
        foreach (var relative in new[] { "Selvage.lean", "Top.lean", "Selvage/Expr.lean", "SelvageGenerated/R1.lean", ".lake/packages/x/Y.lean", "App/A.lean", "App/Deep/B.lean", "App/readme.txt" })
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }

        Assert.AreEqual(3, ProofDirectory.ApplicationProofFiles(root), "Top.lean, App/A.lean and App/Deep/B.lean.");
        Assert.AreEqual(0, ProofDirectory.ApplicationProofFiles(Path.Combine(root, "missing")));
    }

    [TestMethod]
    [DataRow("System.Int64 N.T::M(System.Int64,System.Boolean)", 2, "N.T", "M")]
    // issue 351
    [DataRow("System.Int64 N.T::M(System.Double)", 1, "N.T", "M")]
    [DataRow("System.Int32 N.T::M()", 0, "N.T", "M")]
    [DataRow("System.Boolean N.Outer/Inner::Check(System.Int32)", 1, "N.Outer/Inner", "Check")]
    public void SignatureOfTheProfileIsParsed(string signature, int parameters, string type, string method)
    {
        var parsed = MethodSignature.Parse(signature);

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
    [DataRow("System.Int64 N.T::M(System.Half)", DisplayName = "parameter type outside the profile")]
    public void SignatureOutsideTheProfileIsNotParsed(string signature)
        => Assert.IsNull(MethodSignature.Parse(signature).Parameters);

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
        var otherSchema = E2E.LockWith(l => l["schema"] = "selvage.toolchain-lock/0");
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
        StringAssert.StartsWith(noProjectBuild.Out, "Selvage: error " + Codes.ToolFailure + ":", "An error without its own code is a tool failure in the build.");
        StringAssert.Contains(noProjectBuild.Out, missingProject);
        StringAssert.StartsWith(unknownProfile.Out, "Selvage: error " + Codes.CatalogInvalid + ":");
        StringAssert.Contains(unknownProfile.Out, "net9-debug");
        StringAssert.Contains(unknownProfile.Out, E2E.Profile);
        StringAssert.Contains(missingLock.Out, Codes.ToolchainMismatch);
        StringAssert.Contains(unreadableLock.Out, Codes.ToolchainMismatch);
        StringAssert.Contains(foreignLock.Out, Codes.ToolchainMismatch);
        StringAssert.Contains(foreignLock.Out, "selvage.toolchain-lock/0");
        StringAssert.Contains(nothing.Out, Codes.CatalogInvalid);
        Assert.IsFalse(Directory.Exists(outDir), "Without loadable inputs nothing is written.");
    }

    /// <summary>A rule whose clause has a condition under a symbol that only the file defines; the return statement is line 16.</summary>
    private static string Defines(string requires, string body) => $$"""
        #define STRICT
        using Selvage;

        public static class Defines
        {
            [Verify]
            public static int F(int x)
            {
                {{requires}}
                Spec.Ensures((int r) => r >= 0
        #if STRICT
                    && r == x
        #endif
                    && r <= 100);

                {{body}}
            }
        }
        """;

    [TestMethod]
    public async Task ConditionUnderASymbolOfTheFileIsPartOfTheRule()
    {
        // Without "r == x" the constant 7 would satisfy the rule (issue 132).
        var fixture = Fixture.Create("Defines", Defines("", "return 7;"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var rule = E2E.ReadResult(outDir).Results.Single();
        Assert.AreEqual(ResultStatus.Refuted, rule.Status);
        var input = int.Parse(rule.Counterexample!.Args.Single(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.AreNotEqual(7, input);
        var line = DiagnosticLine(run, "SEL2001");
        StringAssert.StartsWith(line, $"{fixture.SourcePath}(16,9)");
        StringAssert.Contains(line, $"Input (x = {input})");
    }

    [TestMethod]
    public async Task RuleWithAConditionUnderASymbolOfTheFileIsProvenWhereItHolds()
    {
        var fixture = Fixture.Create("DefinesKept", Defines("Spec.Requires(x >= 0 && x <= 100);", "return x;"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(outDir).Results.Single().Status);
    }

    [TestMethod]
    public async Task ApprovalWithoutTheConditionUnderASymbolIsRejectedAndNamesNoWrongReason()
    {
        // 1.1.0 did not see the #define of the file: its approval has the clauses of the file and the contract that the file has here without the #define (issue 132).
        var strict = Defines("Spec.Requires(x >= 0 && x <= 100);", "return x;");
        var fixture = Fixture.Create("DefinesApproved", strict);
        async Task<RequiredSet> ApprovedAsync(string source, string name)
        {
            fixture.WriteSource(source);
            var file = Path.Combine(fixture.Directory, name);
            var approve = await fixture.RunAsync("approve", fixture.NewOut(name), "--required", file);
            Assert.AreEqual(0, approve.ExitCode, approve.ToString());
            return EvidenceJson.Read<RequiredSet>(File.ReadAllText(file));
        }

        var without = await ApprovedAsync(strict.Replace("#define STRICT", "", StringComparison.Ordinal), "without.json");
        var kept = await ApprovedAsync(strict, "with.json");
        Assert.AreNotEqual(kept.Rules.Single().ContractSha256, without.Rules.Single().ContractSha256);
        var old = Path.Combine(fixture.Directory, "selvage.required.json");
        File.WriteAllText(old, EvidenceJson.Write(without with { Rules = [without.Rules.Single() with { Clauses = kept.Rules.Single().Clauses }] }));

        var changed = await fixture.RunAsync("check", fixture.NewOut("changed"), "--required", old);
        Assert.AreEqual(ExitCodes.TechnicalError, changed.ExitCode, changed.ToString());
        StringAssert.Contains(changed.Out, Codes.ContractMismatch + ": The contract of F");
        StringAssert.Contains(changed.Out, "or the way this version of Selvage reads them. It is at least as strong: Lean proved");
    }

    /// <summary>One rule about the identity, in a class named like its project.</summary>
    private static string Identity(string name, string result) => $$"""
        using Selvage;

        public static class {{name}}
        {
            [Verify]
            public static int Id(int x)
            {
                Spec.Ensures((int r) => r == x);

                return {{result}};
            }
        }
        """;

    [TestMethod]
    public async Task RuleNextToALibraryWithItsOwnVerifyAttributeIsChecked()
    {
        // The library carries a merged, internal copy of the attribute (issue 137).
        var library = Fixture.Create("Dep", "namespace Selvage { [System.AttributeUsage(System.AttributeTargets.Method)] internal sealed class VerifyAttribute : System.Attribute { } }");
        var app = Fixture.Create("App", Identity("App", "x + 1"));
        File.WriteAllText(app.ProjectPath, File.ReadAllText(app.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{library.ProjectPath}\" />", StringComparison.Ordinal));
        var other = Fixture.Create("Ext", Identity("Ext", "x"));
        var outDir = app.NewOut();

        var run = await app.RunAsync("verify", outDir, "--project", other.ProjectPath, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = DiagnosticLine(run, "SEL2001");
        StringAssert.StartsWith(line, $"{app.SourcePath}(10,9)");
        StringAssert.Contains(line, "Method Id is refuted. Input (x = ");
        Assert.DoesNotContain("carries [Verify]", run.Out, "Both projects have a rule.");
        var results = E2E.ReadResult(outDir).Results;
        Assert.AreEqual(ResultStatus.Refuted, results.Single(r => r.Subject!.AssemblyName == "App").Status);
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r.Subject!.AssemblyName == "Ext").Status);
    }

    /// <summary>A rule of the second notation that is false: nothing but SEL1017 says that it was not checked.</summary>
    private static string FalseChain(string name) => $$"""

        public static class {{name}}Rules
        {
            private static int Next(int x) => x == int.MaxValue ? x : x + 1;

            public static readonly Selvage.Contracts.IRule Wrong = Selvage.Contracts.Verify.For<int, int>(Next)
                .Rule("W01")
                .Ensures((x, r) => r == x);
        }
        """;

    [TestMethod]
    public async Task RuleWrittenAsAChainNeverStandsBesideAGreenRun()
    {
        // Issue 250: the false rule of the chain was bound and then dropped, and the run ended with "1 rule proven".
        var fixture = Fixture.Create("Mixed", Identity("Mixed", "x"));
        var outDir = fixture.NewOut();
        var alone = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, alone.ExitCode, alone.ToString());
        var catalog = Path.Combine(E2E.NewDirectory("mixed"), "catalog.json");
        Assert.AreEqual(0, (await Cli.RunAsync("catalog", "--project", fixture.ProjectPath, "--out", catalog)).ExitCode);
        fixture.WriteSource(Identity("Mixed", "x") + FalseChain("Mixed"));
        var place = $"{fixture.SourcePath}(17,60): error SEL1017: Verify.For has no effect here";

        foreach (var command in new[] { "verify", "check", "accept" })
        {
            var run = await fixture.RunAsync(command, fixture.NewOut(command), "--format", "msbuild");
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            // The build takes file, line and code from the start of the line. accept makes two runs, and each of them says it.
            var said = run.Out.Split('\n').Where(l => l.Contains("SEL1017", StringComparison.Ordinal)).ToList();
            Assert.HasCount(command == "accept" ? 2 : 1, said, run.Out);
            Assert.IsTrue(said.TrueForAll(l => l.StartsWith(place, StringComparison.Ordinal)), run.Out);
            Assert.DoesNotContain("proven.", run.Out);
        }

        // The other ways to read the same project say it as well: its catalog names no rule for the chain.
        var derived = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);
        var bound = await Cli.RunAsync("bind", "--contracts", fixture.ProjectPath);
        var protectedRun = await Cli.RunAsync("verify", "--catalog", catalog, "--contracts", fixture.ProjectPath, "--assembly", "Mixed=" + fixture.AssemblyPath,
            "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot, "--out", fixture.NewOut("catalog"));
        foreach (var run in new[] { derived, bound, protectedRun })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            Assert.Contains(place, run.All);
        }
    }

    [TestMethod]
    public async Task ContractProjectIsRefusedAmongTheProjectsWhoseMethodsAreVerified()
    {
        var chain = Fixture.Create("Chain", FalseChain("Chain"));
        var marked = Fixture.Create("Beside", Identity("Beside", "x"));

        // Read as a contract project it is bound as before; read with --project its rule would only be noted as "no method carries [Verify]".
        var bound = await Cli.RunAsync("bind", "--contracts", chain.ProjectPath);
        var run = await marked.RunAsync("verify", marked.NewOut(), "--project", chain.ProjectPath, "--format", "msbuild");

        Assert.AreEqual(0, bound.ExitCode, bound.ToString());
        StringAssert.StartsWith(bound.Out, "W01  ");
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.StartsWith(DiagnosticLine(run, "SEL1017"), chain.SourcePath + "(6,60): error SEL1017");
    }

    [TestMethod]
    public async Task ContractProjectBesideTheProjectsIsRefusedAndNotDropped()
    {
        // The false rule of the contract project was not read at all, and the run ended with "1 rule proven".
        var chain = Fixture.Create("Aside", FalseChain("Aside"));
        var marked = Fixture.Create("Judged", Identity("Judged", "x"));

        foreach (var command in new[] { "verify", "check", "accept" })
        {
            var run = await marked.RunAsync(command, marked.NewOut(command), "--contracts", chain.ProjectPath, "--format", "msbuild");
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.StartsWith(run.Error, $"Error: {Codes.InvalidArguments}: --contracts cannot stand beside --project");
            Assert.DoesNotContain("proven", run.Out);
        }
    }

    [TestMethod]
    public async Task ProjectWithoutARuleIsNamedAndDecidesNothing()
    {
        var unmarked = Fixture.Create("Unmarked", Sources.Unmarked);
        var marked = Fixture.Create("Marked", Identity("Marked", "x"));
        var outDir = marked.NewOut();
        const string note = "Selvage: no method in Unmarked.csproj carries [Verify].";

        var run = await marked.RunAsync("verify", outDir, "--project", unmarked.ProjectPath);
        var catalog = await Cli.RunAsync("catalog", "--project", unmarked.ProjectPath, "--project", marked.ProjectPath);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.ContainsSingle(l => l.TrimEnd() == note, run.Out.Split('\n'), run.Out);
        Assert.DoesNotContain("Marked.csproj carries", run.Out);
        var result = E2E.ReadResult(outDir);
        Assert.IsTrue(result.Released);
        Assert.AreEqual("Id", result.Results.Single().Title);
        Assert.IsEmpty(result.Problems);
        Assert.DoesNotContain(n => n.Contains("Unmarked", StringComparison.Ordinal), result.Notes, "The note is no part of the decision.");

        // Standard output is the catalog alone, so the note stands on standard error.
        Assert.AreEqual(0, catalog.ExitCode, catalog.ToString());
        Assert.HasCount(1, CatalogLoader.Load(catalog.Out).Catalog!.Rules);
        Assert.AreEqual(note, catalog.Error.Trim());
    }

    /// <summary>
    /// Letters outside ASCII, also written as an escape, which C# allows and a catalog does not, and keywords with '@', in a namespace, a nested type, a field and a
    /// parameter. The first method starts at line 10, each of the others is one line from 21 on.
    /// </summary>
    private static string Named(string relation) => $$"""
        using Selvage;

        namespace Bücher.@event;

        public sealed class Konto
        {
            private int größe;

            [Verify]
            public void Überweisen(int @int)
            {
                Spec.Ensures(() => größe {{relation}} @int);
                größe = @int;
            }
        }

        public static class Hülle
        {
            public static class Äußere
            {
                [Verify] public static int Größe(int maß) { Spec.Ensures((int r) => r {{relation}} maß); return maß; }
                [Verify] public static int Grüße(int maß) { Spec.Ensures((int r) => r {{relation}} maß); return maß; }
                [Verify] public static int Caf\u00e9(int x) { Spec.Ensures((int r) => r {{relation}} x); return x; }
                [Verify] public static int @end(int @class) { Spec.Ensures((int r) => r {{relation}} @class); return @class; }
            }
        }
        """;

    [TestMethod]
    public async Task NamesThatACatalogDoesNotAdmitAreProvenEachWithATheoremOfItsOwn()
    {
        var fixture = Fixture.Create("Names", Named("=="));
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        Assert.HasCount(5, results);
        foreach (var result in results)
        {
            Assert.AreEqual(ResultStatus.Proven, result.Status, result.Reason);
            var evidence = ReadEvidence(outDir, result.Rule);
            Assert.AreEqual(result.Title == "end" ? "Names.end.obligation" : evidence.HullTheorem, evidence.ProofTheorem);
            Assert.AreEqual(evidence.ProofTheorem[..evidence.ProofTheorem.LastIndexOf('.')], evidence.ProofModule);
        }

        Assert.HasCount(5, results.Select(r => ReadEvidence(outDir, r.Rule).ProofModule).Distinct().ToList());
        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(0, check.ExitCode, check.ToString());
    }

    [TestMethod]
    public async Task FalseRulesWithNamesThatACatalogDoesNotAdmitAreRefuted()
    {
        var fixture = Fixture.Create("my-names", Named(">"));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var lines = run.Out.Split('\n').Where(l => l.Contains("error SEL2001", StringComparison.Ordinal)).ToList();
        Assert.HasCount(5, lines, run.ToString());
        foreach (var (line, column, method, input) in new[]
        {
            (10, 17, "Überweisen", "int = "), (21, 87, "Größe", "maß = "), (22, 87, "Grüße", "maß = "), (23, 87, "Café", "x = "), (24, 92, "end", "class = "),
        })
        {
            Assert.HasCount(1, lines.Where(l => l.StartsWith($"{fixture.SourcePath}({line},{column}): error SEL2001: Method {method} is refuted. Input (", StringComparison.Ordinal)
                && l.Contains(input, StringComparison.Ordinal)).ToList(), $"{method} at line {line}: {run}");
        }
    }
}
