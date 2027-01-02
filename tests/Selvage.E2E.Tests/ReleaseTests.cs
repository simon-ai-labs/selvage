namespace Selvage.E2E.Tests;

/// <summary>approve records the required set, accept is the release run of two fresh proofs.</summary>
[TestClass]
public sealed class ReleaseTests
{
    private static JsonObject Acceptance(string outDir) => E2E.ReadJson(Path.Combine(outDir, "acceptance.json"));

    // issue 164
    [TestMethod]
    public async Task DemandedApprovalStopsVerifyAcceptAndCheckAtEveryRuleNobodyApproved()
    {
        var both = Sources.Ledger().TrimEnd()[..^1] + "    [Verify]\n    public static int One(int a)\n    {\n        Spec.Ensures((int r) => r == 1);\n        return 1;\n    }\n}\n";
        var fixture = Fixture.Create("Ledger", both);
        var file = Path.Combine(Path.GetDirectoryName(fixture.ProjectPath)!, "selvage.required.json");
        async Task<string> Run(string command, string outDir, int code, params string[] extra)
        {
            var run = await fixture.RunAsync(command, outDir, extra);
            Assert.AreEqual(code, run.ExitCode, run.ToString());
            return run.Out;
        }

        // A run that is not released names the command that explains its codes at the end.
        static int Missing(string text) => text.Split('\n').Where(l => !l.Contains("Explanations:", StringComparison.Ordinal)).Sum(l => l.Split(Codes.NotApproved).Length - 1);
        var outDir = fixture.NewOut();
        Assert.AreEqual(2, Missing(await Run("verify", outDir, ExitCodes.TechnicalError, "--require-approval")), "without a file");
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), EvidenceStore.ReceiptFile)));
        StringAssert.Contains(await Run("check", outDir, 0), "No approved rules are recorded", "Not demanded, it is a note.");
        Assert.AreEqual(2, Missing(await Run("check", outDir, ExitCodes.TechnicalError, "--require-approval")));
        Assert.AreEqual(4, Missing(await Run("accept", fixture.NewOut("accept"), ExitCodes.TechnicalError, "--require-approval")), "in both runs");

        fixture.WriteSource(Sources.Ledger());
        await Run("approve", fixture.NewOut("approve"), 0, "--required", file);
        fixture.WriteSource(both);
        Assert.AreEqual(1, Missing(await Run("verify", outDir, ExitCodes.TechnicalError, "--require-approval")));
        StringAssert.Contains(await Run("verify", outDir, 0), "Not approved yet");
        // issue 489: whoever reads the approval meanwhile gets all of the old one.
        var earlier = await File.ReadAllTextAsync(file);
        using (var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
        {
            await Run("approve", fixture.NewOut("approve"), 0, "--required", file);
            Assert.AreEqual(earlier, await reader.ReadToEndAsync());
            Assert.AreNotEqual(earlier, await File.ReadAllTextAsync(file));
        }

        await Run("verify", outDir, 0, "--require-approval");

        // Neighbouring case: a refuted rule keeps its own code.
        File.Delete(file);
        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken));
        var refuted = await Run("verify", outDir, ExitCodes.Refuted, "--require-approval");
        Assert.AreEqual(0, Missing(refuted));
        StringAssert.Contains(refuted, "SEL2001");
    }

    [TestMethod]
    public async Task ApprovedRequiredSetRejectsALaterRunWithoutOneOfItsRules()
    {
        var fixture = Fixture.Create("Mixed", Sources.Mixed);
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        var outDir = fixture.NewOut();

        var approve = await fixture.RunAsync("approve", outDir, "--required", required);

        Assert.AreEqual(0, approve.ExitCode, approve.ToString());
        StringAssert.Contains(approve.Out, required);
        var set = E2E.ReadJson(required);
        Assert.AreEqual("selvage.required/3", set["schema"]!.GetValue<string>());
        Assert.AreEqual(E2E.Profile, set["profile"]!.GetValue<string>());
        var rules = set["rules"]!.AsArray();
        CollectionAssert.AreEqual(new[] { "Outstanding", "SumTo" }, rules.Select(r => r!["title"]!.GetValue<string>()).ToList());
        Assert.AreEqual("System.Int64 Mixed.Amounts::SumTo(System.Int64)", rules[1]!["signature"]!.GetValue<string>());
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "result.json")), "approve proves nothing and decides nothing.");

        // Unchanged project: the required set is met, the run reaches its verdict on the rules.
        var unchanged = await fixture.RunAsync("verify", outDir, "--required", required);
        Assert.AreEqual(ExitCodes.Refuted, unchanged.ExitCode, unchanged.ToString());

        // Only [Verify] removed from SumTo: the clauses that stay behind are reported where they are.
        var unmarked = Sources.Mixed.Remove(Sources.Mixed.LastIndexOf("[Verify]", StringComparison.Ordinal), "[Verify]".Length);
        fixture.WriteSource(unmarked);
        var orphaned = await fixture.RunAsync("check", fixture.NewOut("orphaned"), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, orphaned.ExitCode, orphaned.ToString());
        StringAssert.Contains(orphaned.Out, "SEL1013");
        Assert.IsFalse(orphaned.Out.Contains(Codes.RequiredMissing, StringComparison.Ordinal), orphaned.Out);

        // The whole rule removed from SumTo: the project still builds, but the required rule is gone.
        fixture.WriteSource(unmarked.Replace("Spec.Requires(n >= 0L && n <= 1000L);", "", StringComparison.Ordinal).Replace("Spec.Ensures((long r) => r >= 0L);", "", StringComparison.Ordinal));
        var removedOut = fixture.NewOut("removed");
        var removed = await fixture.RunAsync("verify", removedOut, "--required", required);
        var removedBuild = await fixture.RunAsync("check", removedOut, "--required", required, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.TechnicalError, removed.ExitCode, removed.ToString());
        StringAssert.Contains(removed.Out, Codes.RequiredMissing);
        StringAssert.Contains(removed.Out, "SumTo");
        StringAssert.Contains(removed.Out, "selvage.required.json");
        Assert.IsFalse(removed.Out.Contains("Outstanding", StringComparison.Ordinal), "Only the missing rule is reported.");
        Assert.IsFalse(Directory.Exists(E2E.ProfileDirectory(removedOut)), "No rule is checked while a required rule is missing.");
        Assert.AreEqual(ExitCodes.TechnicalError, removedBuild.ExitCode, removedBuild.ToString());
        StringAssert.StartsWith(removedBuild.Out, "Selvage: error " + Codes.RequiredMissing + ":");
    }

    [TestMethod]
    public async Task ApprovalBindsTheContractButNotTheImplementation()
    {
        const string exact = "Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L)";
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        var approve = await fixture.RunAsync("approve", fixture.NewOut(), "--required", required);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());
        var approved = File.ReadAllText(required);

        // A clause is deleted so that a wrong implementation satisfies the rest: the approval no longer holds.
        fixture.WriteSource(Sources.Ledger("return 0L;").Replace(exact + ";", "", StringComparison.Ordinal));
        var weakened = await fixture.RunAsync("accept", fixture.NewOut("weakened"), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, weakened.ExitCode, weakened.ToString());
        StringAssert.Contains(weakened.Out, Codes.ContractMismatch);
        StringAssert.Contains(weakened.Out, "Approved and now missing: " + exact);

        // A narrower precondition is a weaker rule as well.
        fixture.WriteSource(Sources.Ledger().Replace("total >= 0L && paid >= 0L", "total >= 0L && paid == 0L", StringComparison.Ordinal));
        var narrowed = await fixture.RunAsync("check", fixture.NewOut("narrowed"), "--required", required);
        StringAssert.Contains(narrowed.Out, Codes.ContractMismatch);
        StringAssert.Contains(narrowed.Out, "It is weaker: the approved contract admits the input (total = 0, paid = 1), the new one does not.");

        // A stronger or an equivalent contract is named as such, proven by Lean, and still has to be approved.
        foreach (var (requires, verdict) in new[] { ("total >= 0L && paid >= -5L", "It is at least as strong: Lean proved"), ("paid >= 0L && total > -1L", "It is equivalent: Lean proved") })
        {
            fixture.WriteSource(Sources.Ledger().Replace("total >= 0L && paid >= 0L", requires, StringComparison.Ordinal));
            var compared = await fixture.RunAsync("check", fixture.NewOut("compared"), "--required", required);
            Assert.AreEqual(ExitCodes.TechnicalError, compared.ExitCode, compared.ToString());
            StringAssert.Contains(compared.Out, Codes.ContractMismatch);
            StringAssert.Contains(compared.Out, verdict);
        }

        // Another layout of the same clauses and another correct body keep the approval.
        fixture.WriteSource(Sources.Ledger(Sources.LedgerCorrectOtherBody).Replace("total >= 0L && paid >= 0L", "total   >= 0L\n && paid >= 0L", StringComparison.Ordinal));
        var harmless = await fixture.RunAsync("verify", fixture.NewOut("harmless"), "--required", required);
        Assert.AreEqual(0, harmless.ExitCode, harmless.ToString());
        Assert.AreEqual(approved, File.ReadAllText(required));

        // The change is possible, but only as an approval that shows it.
        fixture.WriteSource(Sources.Ledger("return 0L;").Replace(exact + ";", "", StringComparison.Ordinal));
        var again = await fixture.RunAsync("approve", fixture.NewOut(), "--required", required);
        Assert.AreEqual(0, again.ExitCode, again.ToString());
        StringAssert.Contains(again.Out, "newly approved: Outstanding");
        StringAssert.Contains(again.Out, exact);
        StringAssert.Contains(again.Out, "It is weaker: for the input (");
    }

    // issue 474
    [TestMethod]
    public async Task AWeakerContractOnDoubleIsShownWithAnInput()
    {
        static string Source(string clause) => $$"""
            using Selvage;
            namespace Prices;
            public static class Price
            {
                [Verify]
                public static bool Cheaper(double a, double b)
                {
                    Spec.Ensures((bool r) => {{clause}});
                    return a < b;
                }
            }
            """;
        var fixture = Fixture.Create("Prices", Source("r == (a < b)"));
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        var approve = await fixture.RunAsync("approve", fixture.NewOut(), "--required", required);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());

        fixture.WriteSource(Source("!r || a <= b"));
        var weakened = await fixture.RunAsync("check", fixture.NewOut("weakened"), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, weakened.ExitCode, weakened.ToString());
        StringAssert.Contains(weakened.Out, Codes.ContractMismatch);
        StringAssert.Contains(weakened.Out, "It is weaker: for the input (a = ");
        StringAssert.Contains(weakened.Out, "it admits result = true, which the approved contract does not.");

        var again = await fixture.RunAsync("approve", fixture.NewOut(), "--required", required);
        Assert.AreEqual(0, again.ExitCode, again.ToString());
        fixture.WriteSource(Source("r == (a < b)"));
        var strengthened = await fixture.RunAsync("check", fixture.NewOut("strengthened"), "--required", required);
        StringAssert.Contains(strengthened.Out, "Lean does not compare contracts about float or double.");
    }

    /// <summary>The missing clause forbids the result 7 for the kind 98765. The search does not try that kind, and Lean gives up on the comparison.</summary>
    [TestMethod]
    public async Task WeakerContractOnWhichTheProverGivesUpIsNotCalledEquivalent()
    {
        const string missing = "Spec.Ensures((int r) => kind * 7 != 691355 || r == 0);";
        static string Source(string more) => $$"""
            using Selvage;
            namespace Mapping;
            public static class Map
            {
                [Verify]
                public static int Of(int kind)
                {
                    Spec.Ensures((int r) => (r == 3) == (kind == 1) && (r == 4) == (kind == 2) && (r == 5) == (kind == 3));
                    {{more}}
                    return kind == 1 ? 3 : kind == 2 ? 4 : kind == 3 ? 5 : 0;
                }
            }
            """;
        var fixture = Fixture.Create("Mapping", Source(missing));
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        var approve = await fixture.RunAsync("approve", fixture.NewOut(), "--required", required);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());

        fixture.WriteSource(Source(""));
        var compared = await fixture.RunAsync("check", fixture.NewOut("compared"), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, compared.ExitCode, compared.ToString());
        StringAssert.Contains(compared.Out, Codes.ContractMismatch);
        StringAssert.Contains(compared.Out, "Whether it is stronger or weaker is not decided.");
        Assert.IsFalse(compared.Out.Contains("Lean proved", StringComparison.Ordinal), compared.Out);
    }

    [TestMethod]
    public async Task AcceptTakesNoFilterAndNoResultOfAnEarlierRelease()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut("accept");
        var release = await fixture.RunAsync("accept", outDir);
        Assert.AreEqual(0, release.ExitCode, release.ToString());
        var rule = E2E.ReadResult(Path.Combine(outDir, "run-1")).Results.Single().Rule;
        var noProver = Path.Combine(E2E.NewDirectory("no-tool"), "lake");

        foreach (var filter in new[] { "NONEXISTING", rule })
        {
            var filtered = await fixture.RunAsync("accept", outDir, "--rule", filter, "--lake", noProver);
            Assert.AreEqual(ExitCodes.TechnicalError, filtered.ExitCode, filtered.ToString());
            StringAssert.Contains(filtered.Error, "--rule");
        }

        // Without the prover nothing can be proven anew, and the earlier proofs do not count.
        var stale = await fixture.RunAsync("accept", outDir, "--lake", noProver);
        Assert.AreEqual(ExitCodes.TechnicalError, stale.ExitCode, stale.ToString());
        Assert.IsFalse(Acceptance(outDir)["accepted"]!.GetValue<bool>());
        Assert.AreEqual(Codes.MissingComponent, E2E.ReadResult(Path.Combine(outDir, "run-1")).Results.Single().Code);
        Assert.IsNull(E2E.ReadResult(Path.Combine(outDir, "run-1")).Results.Single().FreshProof);

        // A run that cannot even load the project leaves no earlier release behind either.
        File.WriteAllText(Path.Combine(outDir, "acceptance.json"), """{ "accepted": true }""");
        File.Move(fixture.ProjectPath, fixture.ProjectPath + ".gone");
        var unloadable = await fixture.RunAsync("accept", outDir);
        Assert.AreEqual(ExitCodes.TechnicalError, unloadable.ExitCode, unloadable.ToString());
        Assert.IsFalse(Acceptance(outDir)["accepted"]!.GetValue<bool>());
    }

    [TestMethod]
    public async Task RequiredRulesAreRecognisedByTheirSignatureNotByTheirId()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var required = Path.Combine(fixture.Directory, "selvage.required.json");
        static string Set(string signature) => $$"""{ "schema": "selvage.required/1", "profile": "net11-release", "rules": [ { "id": "OUTSTANDINGE681", "signature": "{{signature}}", "title": "Outstanding" } ] }""";

        // A set approved before the IDs changed still names the same method.
        File.WriteAllText(required, Set("System.Int64 Ledger.Amounts::Outstanding(System.Int64,System.Int64)"));
        var older = await fixture.RunAsync("verify", fixture.NewOut("older"), "--required", required);
        // The same name in another type is another method and does not satisfy the approval.
        File.WriteAllText(required, Set("System.Int64 Ledger.Other::Outstanding(System.Int64,System.Int64)"));
        var moved = await fixture.RunAsync("verify", fixture.NewOut("moved"), "--required", required);

        Assert.AreEqual(0, older.ExitCode, older.ToString());
        Assert.AreEqual(ExitCodes.TechnicalError, moved.ExitCode, moved.ToString());
        StringAssert.Contains(moved.Out, Codes.RequiredMissing);
    }

    [TestMethod]
    public async Task RequiredSetThatIsUnreadableOrNamesUnknownRulesStopsTheRun()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var directory = E2E.NewDirectory("required");
        var unreadable = Path.Combine(directory, "unreadable.json");
        File.WriteAllText(unreadable, "{ \"schema\": ");
        var untitled = Path.Combine(directory, "untitled.json");
        File.WriteAllText(untitled, """{ "schema": "selvage.required/1", "profile": "net11-release", "rules": [ { "id": "GONE01", "signature": "System.Int64 Ledger.Amounts::Gone(System.Int64)" } ] }""");
        var outDir = Path.Combine(directory, "out");

        var broken = await fixture.RunAsync("verify", outDir, "--required", unreadable);
        var gone = await fixture.RunAsync("verify", outDir, "--required", untitled);
        var otherProfile = Path.Combine(directory, "other-profile.json");
        File.WriteAllText(otherProfile, File.ReadAllText(untitled).Replace(E2E.Profile, "net9-debug", StringComparison.Ordinal));
        var wrongProfile = await fixture.RunAsync("verify", outDir, "--required", otherProfile);

        Assert.AreEqual(ExitCodes.TechnicalError, broken.ExitCode, broken.ToString());
        StringAssert.Contains(broken.Out, Codes.CatalogInvalid);
        StringAssert.Contains(broken.Out, unreadable);
        Assert.AreEqual(ExitCodes.TechnicalError, gone.ExitCode, gone.ToString());
        StringAssert.Contains(gone.Out, Codes.RequiredMissing);
        StringAssert.Contains(gone.Out, "GONE01");
        StringAssert.Contains(gone.Out, "Ledger.Amounts::Gone");
        Assert.AreEqual(ExitCodes.TechnicalError, wrongProfile.ExitCode, wrongProfile.ToString());
        StringAssert.Contains(wrongProfile.Out, "approved for the profile 'net9-debug'");
        Assert.IsFalse(Directory.Exists(outDir));
    }

    [TestMethod]
    public async Task ApproveNeedsATargetFileAndALoadableProject()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var directory = E2E.NewDirectory("approve");
        var required = Path.Combine(directory, "selvage.required.json");
        var outDir = Path.Combine(directory, "out");

        var noFile = await fixture.RunAsync("approve", outDir);
        var noProject = await Cli.RunAsync("approve", "--project", Path.Combine(directory, "None.csproj"), "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot, "--out", outDir, "--required", required);

        Assert.AreEqual(ExitCodes.TechnicalError, noFile.ExitCode, noFile.ToString());
        StringAssert.Contains(noFile.Error, "--required");
        Assert.AreEqual(ExitCodes.TechnicalError, noProject.ExitCode, noProject.ToString());
        StringAssert.Contains(noProject.Out, "None.csproj");
        Assert.IsFalse(File.Exists(required), "Nothing is recorded for a project that cannot be loaded.");
    }

    [TestMethod]
    public async Task AcceptProvesEveryRuleTwiceFromScratch()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut("accept");

        var run = await fixture.RunAsync("accept", outDir);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var acceptance = Acceptance(outDir);
        Assert.AreEqual("selvage.acceptance/1", acceptance["schema"]!.GetValue<string>());
        Assert.IsTrue(acceptance["accepted"]!.GetValue<bool>());
        Assert.IsEmpty(acceptance["differences"]!.AsArray());
        var runs = acceptance["runs"]!.AsArray();
        Assert.HasCount(2, runs);
        var documents = new[] { E2E.ReadResult(Path.Combine(outDir, "run-1")), E2E.ReadResult(Path.Combine(outDir, "run-2")) };
        var first = documents[0].Results.Single();
        var second = documents[1].Results.Single();
        foreach (var (summary, document) in runs.Zip(documents))
        {
            var result = document.Results.Single();
            Assert.AreEqual(0, summary!["exitCode"]!.GetValue<int>());
            Assert.IsTrue(summary["released"]!.GetValue<bool>());
            Assert.AreEqual(1, summary["proven"]!.GetValue<int>());
            Assert.AreEqual(1, summary["rules"]!.GetValue<int>());
            Assert.AreEqual(ResultStatus.Proven, result.Status, result.Reason);
            Assert.IsTrue(result.FreshProof);
            StringAssert.StartsWith(result.SecondKernel, "nanoda ");
            Assert.AreEqual(summary["run"]!.GetValue<string>(), result.Run);
            Assert.AreEqual(result.Run, document.Run, "Each document names its own run, not the release run.");
        }

        Assert.AreNotEqual(first.Run, second.Run);
        StringAssert.EndsWith(first.Run!, "-1");
        StringAssert.EndsWith(second.Run!, "-2");
        Assert.AreEqual(first.Statement, second.Statement);
        Assert.AreEqual(first.Subject!.AssemblySha256, second.Subject!.AssemblySha256);
    }

    /// <summary>
    /// The tool and the library lie next to each other as in the package. A project whose library says something else is not released,
    /// even if only a comment differs; after 'init' it is, also with other line endings and one more file.
    /// </summary>
    [TestMethod]
    public async Task OnlyTheLibraryOfTheToolIsReleased()
    {
        var package = E2E.NewDirectory("package");
        E2E.CopyTree(AppContext.BaseDirectory, Path.Combine(package, "tools"), _ => true);
        E2E.CopyTree(E2E.NewLibrary(), Path.Combine(package, "lean"), _ => true);
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var proofs = E2E.NewProofRoot("own-library");
        var changed = Path.Combine(proofs, "Selvage", "Program.lean");
        File.AppendAllText(changed, "\n-- changed\n");
        var outDir = fixture.NewOut("accept");
        var firstRun = Path.Combine(outDir, "run-1");
        Task<ProcessResult> Tool(params string[] args)
            => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["exec", "--roll-forward", "LatestMajor", Path.Combine(package, "tools", "selvage.dll"), .. args], fixture.Directory, TimeSpan.FromMinutes(30)));
        string[] Args(string command, string directory) => [command, "--project", fixture.ProjectPath, "--lock", E2E.LockPath, "--proofs", proofs, "--out", directory];

        foreach (var (command, directory) in new[] { ("accept", outDir), ("check", firstRun), ("verify", firstRun) })
        {
            var refused = await Tool(Args(command, directory));

            Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.StandardOutput);
            StringAssert.Contains(refused.StandardOutput, $"Error: {Codes.LibraryMismatch}: '{changed}' is not the file of Selvage {VerifyPipeline.ToolVersion}");
            StringAssert.Contains(refused.StandardOutput, $"selvage init --proofs \"{proofs}\"");
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(firstRun), "result.json")), command);
            Assert.IsFalse(Acceptance(outDir)["accepted"]!.GetValue<bool>());
        }

        // Some editors put a byte order mark before the text. Lean refuses such a file, so 'init' has to write it anew.
        var marked = Path.Combine(proofs, "Selvage", "Expr.lean");
        var text = File.ReadAllText(marked);
        File.WriteAllText(marked, text, new UTF8Encoding(true));
        var init = await Tool("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath);
        Assert.AreEqual(0, init.ExitCode, init.StandardOutput + init.StandardError);
        CollectionAssert.AreEqual(new UTF8Encoding(false).GetBytes(text), File.ReadAllBytes(marked));
        File.WriteAllText(changed, File.ReadAllText(changed).ReplaceLineEndings("\r\n"));
        File.WriteAllText(Path.Combine(proofs, "Selvage", "Further.lean"), "-- in no file of the library\n");

        var release = await Tool(Args("accept", outDir));
        Assert.AreEqual(0, release.ExitCode, release.StandardOutput);
        Assert.IsTrue(Acceptance(outDir)["accepted"]!.GetValue<bool>());
        Assert.IsTrue(File.Exists(Path.Combine(E2E.ProfileDirectory(firstRun), EvidenceStore.ReceiptFile)));
        var check = await Tool(Args("check", firstRun));
        Assert.AreEqual(0, check.ExitCode, check.StandardOutput);
        Assert.DoesNotContain(ProofWorkspace.NotCompared, E2E.ReadResult(firstRun).Notes, "It was compared.");

        // The same proof, and now the library changes: neither the decision nor the receipt of the release run survives.
        File.AppendAllText(changed, "\r\n-- changed\r\n");
        foreach (var command in new[] { "check", "accept" })
        {
            var refused = await Tool(Args(command, command == "check" ? firstRun : outDir));

            Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.StandardOutput);
            StringAssert.Contains(refused.StandardOutput, $"Error: {Codes.LibraryMismatch}: ");
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(firstRun), "result.json")), command);
            Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(firstRun), EvidenceStore.ReceiptFile)), command);
        }

        Assert.IsFalse(Acceptance(outDir)["accepted"]!.GetValue<bool>());
    }

    [TestMethod]
    public async Task AcceptRejectsAProjectWithARefutedRule()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut("accept");

        var run = await fixture.RunAsync("accept", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var acceptance = Acceptance(outDir);
        Assert.IsFalse(acceptance["accepted"]!.GetValue<bool>());
        var rule = E2E.ReadResult(Path.Combine(outDir, "run-1")).Results.Single().Rule;
        var difference = acceptance["differences"]!.AsArray().Single()!.GetValue<string>();
        StringAssert.StartsWith(difference, rule + ":");
        StringAssert.Contains(difference, "Refuted");
        Assert.AreEqual(ExitCodes.Refuted, acceptance["runs"]![0]!["exitCode"]!.GetValue<int>());
        Assert.AreEqual(0, acceptance["runs"]![1]!["proven"]!.GetValue<int>());
        StringAssert.Contains(run.Out, "Selvage: error " + Codes.ReportInvalid + ": " + rule);
    }

    [TestMethod]
    public async Task AcceptRejectsRunsThatWroteNoResult()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut("accept");
        File.Move(fixture.ProjectPath, fixture.ProjectPath + ".gone");

        var run = await fixture.RunAsync("accept", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var acceptance = Acceptance(outDir);
        Assert.IsFalse(acceptance["accepted"]!.GetValue<bool>());
        Assert.HasCount(1, acceptance["differences"]!.AsArray());
        Assert.IsNull(acceptance["runs"]![0]!["exitCode"]);
        StringAssert.Contains(run.Out, fixture.ProjectPath);
    }

    [TestMethod]
    public async Task AcceptRejectsRunsOverDifferentRules()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger(Sources.LedgerBroken));
        var outDir = fixture.NewOut("accept");

        // The method is renamed between the two runs: each run knows a rule the other does not.
        var output = new TriggerWriter("Z-2)", () => fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken, method: "Remaining")));
        var run = await Cli.RunAsync(null, output, fixture.Args("accept", outDir));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var first = E2E.ReadResult(Path.Combine(outDir, "run-1")).Results.Single().Rule;
        var second = E2E.ReadResult(Path.Combine(outDir, "run-2")).Results.Single().Rule;
        Assert.AreNotEqual(first, second);
        var differences = Acceptance(outDir)["differences"]!.AsArray().Select(d => d!.GetValue<string>()).ToList();
        Assert.HasCount(2, differences);
        StringAssert.StartsWith(differences[0], first + ":");
        StringAssert.StartsWith(differences[1], second + ":");
        Assert.IsFalse(Acceptance(outDir)["accepted"]!.GetValue<bool>());
    }

    [TestMethod]
    public async Task AcceptRejectsTwoProofsAboutDifferentAssemblies()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut("accept");

        // The body changes between the two runs. Both versions are correct and proven, but the
        // second proof is about other bytes: this is no release of one assembly.
        var output = new TriggerWriter("Z-2)", () => fixture.WriteSource(Sources.Ledger(Sources.LedgerCorrectOtherBody)));
        var run = await Cli.RunAsync(null, output, fixture.Args("accept", outDir));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var first = E2E.ReadResult(Path.Combine(outDir, "run-1")).Results.Single();
        var second = E2E.ReadResult(Path.Combine(outDir, "run-2")).Results.Single();
        Assert.AreEqual(ResultStatus.Proven, first.Status, first.Reason);
        Assert.AreEqual(ResultStatus.Proven, second.Status, second.Reason);
        Assert.AreEqual(first.Rule, second.Rule);
        Assert.AreNotEqual(first.Subject!.AssemblySha256, second.Subject!.AssemblySha256);
        var acceptance = Acceptance(outDir);
        Assert.IsFalse(acceptance["accepted"]!.GetValue<bool>());
        StringAssert.StartsWith(acceptance["differences"]!.AsArray().Single()!.GetValue<string>(), first.Rule + ":");
        Assert.AreEqual(0, acceptance["runs"]![1]!["exitCode"]!.GetValue<int>(), "Each run alone is fulfilled; only the pair is rejected.");
    }
}
