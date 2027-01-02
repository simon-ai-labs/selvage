namespace Selvage.E2E.Tests;

/// <summary>
/// check decides on existing evidence and proves nothing anew. The evidence of the proven sample
/// is copied and tampered with; every manipulation must be rejected with its specific code.
/// </summary>
[TestClass]
public sealed class CheckTests
{
    private static async Task<(ProvenProject Sample, RuleEvidence Evidence)> EvidenceCopyAsync(string name)
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence(name);
        var rule = E2E.ReadResult(sample.OutDir).Results.Single(r => r.Title == "Outstanding").Rule;
        return (sample, new RuleEvidence(outDir, rule));
    }

    /// <summary>The digest in it says what may be delivered without a build. So it has to be exactly the one of the evidence just confirmed.</summary>
    [TestMethod]
    public async Task ConfirmedCheckKeepsOnlyTheReceiptOfTheRunItConfirms()
    {
        var (sample, evidence) = await EvidenceCopyAsync("receipt");
        var receipt = File.ReadAllBytes(evidence.Receipt);
        async Task<bool> Kept()
        {
            var run = await sample.Fixture.RunAsync("check", evidence.OutDir);
            Assert.AreEqual(0, run.ExitCode, run.ToString());
            Assert.IsTrue(E2E.ReadResult(evidence.OutDir).Released);
            return File.Exists(evidence.Receipt);
        }

        Assert.IsTrue(await Kept());
        CollectionAssert.AreEqual(receipt, File.ReadAllBytes(evidence.Receipt));

        var line = File.ReadAllText(evidence.Receipt).TrimEnd();
        var words = line.Split(' ');
        foreach (var altered in new[] { line[..^64] + new string('0', 64), line + "\n" + line[..^64] + new string('0', 64), "other " + string.Join(' ', words[1..]), "" })
        {
            File.WriteAllText(evidence.Receipt, altered);
            Assert.IsFalse(await Kept(), altered);
        }

        Assert.IsFalse(await Kept(), "Where there is none, none is written.");
    }

    [TestMethod]
    public async Task ExistingEvidenceIsAcceptedWithoutANewProof()
    {
        var (sample, evidence) = await EvidenceCopyAsync("check");
        var raw = Path.Combine(evidence.Job, "lean.raw.json");
        var written = File.GetLastWriteTimeUtc(raw);
        var proven = E2E.ReadResult(evidence.OutDir).Run;
        File.Delete(Path.Combine(E2E.ProfileDirectory(evidence.OutDir), "result.json"));

        var text = await sample.Fixture.RunAsync("check", evidence.OutDir);
        var build = await sample.Fixture.RunAsync("check", evidence.OutDir, "--format", "msbuild", "--run", "later");

        Assert.AreEqual(0, text.ExitCode, text.ToString());
        Assert.AreEqual(0, build.ExitCode, build.ToString());
        StringAssert.Contains(build.Out, "Selvage: 2 rules proven.");
        Assert.DoesNotContain("SEL", build.Out.Replace("Selvage", "", StringComparison.Ordinal).Replace("message SEL5002", "", StringComparison.Ordinal), "Proven rules produce no warning and no error; information is allowed.");
        var result = E2E.ReadResult(evidence.OutDir);
        Assert.IsTrue(result.Released);
        Assert.IsTrue(result.Results.All(r => r.Status == ResultStatus.Proven));
        Assert.AreEqual("later", result.Run, "The check made this decision.");
        Assert.IsNotNull(proven);
        Assert.IsTrue(result.Results.All(r => r.Run == proven), "It proved nothing: the rules name the run of their evidence.");
        CollectionAssert.Contains(result.Notes, ProofWorkspace.NotCompared, "The tool of a checkout brings no library, and says so.");
        Assert.AreEqual(written, File.GetLastWriteTimeUtc(raw), "check does not run the prover.");
        Assert.IsFalse(text.Out.Split('\n').Any(l => l.StartsWith('[')), "check does not start a job per rule.");
    }

    [TestMethod]
    public async Task WithoutEvidenceEveryRequiredRuleIsMissing()
    {
        var sample = await Shared.SampleAsync();
        var outDir = Path.Combine(E2E.NewDirectory("no-evidence"), "out");

        var run = await sample.Fixture.RunAsync("check", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.HasCount(2, result.Results);
        Assert.IsTrue(result.Results.All(r => r.Code == Codes.MissingResult && r.Status == ResultStatus.Error));
    }

    [TestMethod]
    public async Task AlteredRawReportIsRejectedAsTampered()
    {
        var (sample, evidence) = await EvidenceCopyAsync("raw");
        File.AppendAllText(Path.Combine(evidence.Job, "lean.raw.json"), " ");

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        evidence.IsRejected(run, Codes.EvidenceTampered);
    }

    [TestMethod]
    public async Task ReportOfAProofOfAnotherStatementIsRejected()
    {
        // The attacker adapts the digest as well; the report itself no longer states the obligation.
        var (sample, evidence) = await EvidenceCopyAsync("statement");
        var raw = Path.Combine(evidence.Job, "lean.raw.json");
        File.WriteAllText(raw, File.ReadAllText(raw).Replace(".contract.Obligation", ".contract.Satisfiable", StringComparison.Ordinal));
        evidence.Edit(e => e["rawReportSha256"] = Hashing.Sha256Hex(File.ReadAllText(raw)));

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        evidence.IsRejected(run, Codes.ReportInvalid);
    }

    [TestMethod]
    public async Task AlteredNormalizedEvidenceIsRejectedAsTampered()
    {
        var (sample, evidence) = await EvidenceCopyAsync("normalized");
        evidence.Edit(e => e["verifier"]!["axioms"] = new JsonArray());

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        evidence.IsRejected(run, Codes.EvidenceTampered);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "raw report deleted")]
    [DataRow(false, DisplayName = "raw report referenced outside the evidence directory")]
    public async Task EvidenceWithoutItsRawReportIsAMissingResult(bool delete)
    {
        var (sample, evidence) = await EvidenceCopyAsync("no-raw");
        if (delete)
        {
            File.Delete(Path.Combine(evidence.Job, "lean.raw.json"));
        }
        else
        {
            evidence.Edit(e => e["rawReport"] = "../" + evidence.Rule + "/lean.raw.json");
        }

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        evidence.IsRejected(run, Codes.MissingResult);
    }

    [TestMethod]
    public async Task UnreadableAndStrayEvidenceAreReportedAsProblems()
    {
        var (sample, evidence) = await EvidenceCopyAsync("unreadable");
        var profile = E2E.ProfileDirectory(evidence.OutDir);
        var stray = Path.Combine(profile, "STRAY01");
        E2E.CopyTree(evidence.Job, stray, _ => true);
        new RuleEvidence(evidence.OutDir, "STRAY01").Edit(e => e["rule"] = "STRAY01");
        File.WriteAllText(Path.Combine(evidence.Job, "evidence.json"), "{ \"schema\": ");
        Directory.CreateDirectory(Path.Combine(profile, "empty"));

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir, "--format", "msbuild");

        evidence.IsRejected(run, Codes.MissingResult);
        var result = E2E.ReadResult(evidence.OutDir);
        var problems = result.Problems;
        Assert.HasCount(1, problems, string.Join("\n", problems));
        CollectionAssert.AreEqual(new[] { ProofWorkspace.NotCompared }, result.Notes.Where(n => !n.Contains("STRAY01", StringComparison.Ordinal)).ToArray(), "The tool of a checkout brings no library.");
        Assert.HasCount(2, result.Notes);
        Assert.IsTrue(problems.Any(p => p.StartsWith(Codes.ReportInvalid, StringComparison.Ordinal) && p.Contains(evidence.Rule + "/evidence.json", StringComparison.Ordinal)));
        var lines = run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(1, lines.Count(l => l.StartsWith("Selvage: error " + Codes.ReportInvalid + ":", StringComparison.Ordinal)), run.Out);
        Assert.AreEqual(1, lines.Count(l => l.StartsWith("Selvage: Evidence for STRAY01", StringComparison.Ordinal)), run.Out);
        Assert.IsTrue(lines.Any(l => l.StartsWith(sample.Fixture.SourcePath + "(", StringComparison.Ordinal) && l.Contains(Codes.MissingResult, StringComparison.Ordinal)), run.Out);
    }

    [TestMethod]
    public async Task SwappedDeliveredAssemblyIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("swapped");
        var other = Path.Combine(E2E.NewDirectory("delivered"), "Sample.dll");
        File.WriteAllBytes(other, [.. File.ReadAllBytes(sample.Fixture.AssemblyPath), 0]);

        var same = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", "Sample=" + sample.Fixture.AssemblyPath);
        var swapped = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", "Sample=" + other);

        Assert.AreEqual(0, same.ExitCode, same.ToString());
        evidence.IsRejected(swapped, Codes.SubjectMismatch);
    }

    [TestMethod]
    public async Task DeliveredAssemblyWithNativeCodeIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("native");
        var native = "Sample=" + sample.Fixture.PrecompiledCopy();

        evidence.IsRejected(await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", native), Codes.NativeCode);
        evidence.IsRejected(await sample.Fixture.RunAsync("check", evidence.OutDir, "--assembly", native), Codes.NativeCode);
        var own = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", "Sample=" + sample.Fixture.AssemblyPath);
        Assert.AreEqual(0, own.ExitCode, own.ToString());

        // A file that is no assembly has no header to ask; it is another DLL than the proven one.
        var text = Path.Combine(E2E.NewDirectory("delivered"), "Sample.dll");
        File.WriteAllText(text, "not an assembly");
        evidence.IsRejected(await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", "Sample=" + text), Codes.SubjectMismatch);
    }

    [TestMethod]
    public async Task MissingDeliveredAssemblyIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("undelivered");
        var absent = Path.Combine(E2E.NewDirectory("delivered"), "Sample.dll");

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", "Sample=" + absent);

        evidence.IsRejected(run, Codes.SubjectMismatch);
        Assert.IsTrue(E2E.ReadResult(evidence.OutDir).Problems.Any(p => p.Contains(absent, StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task EveryDeclaredDeliveryMustExistAndBelongToTheRules()
    {
        var (sample, evidence) = await EvidenceCopyAsync("two-deliveries");
        var own = "Sample=" + sample.Fixture.AssemblyPath;
        var absent = Path.Combine(E2E.NewDirectory("delivered"), "Unused.dll");

        var alone = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", own);
        var missing = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", own, "--delivered", "Sample.Unused=" + absent);
        var foreign = await sample.Fixture.RunAsync("check", evidence.OutDir, "--delivered", own, "--delivered", "Unused=" + E2E.ContractsDll, "--format", "msbuild");

        Assert.AreEqual(0, alone.ExitCode, alone.ToString());
        Assert.AreEqual(ExitCodes.TechnicalError, missing.ExitCode, missing.ToString());
        StringAssert.Contains(missing.Out, "Release: NO (code 4)");
        Assert.AreEqual(ExitCodes.TechnicalError, foreign.ExitCode, foreign.ToString());
        StringAssert.Contains(foreign.Out, "Selvage: error " + Codes.SubjectMismatch + ": --delivered names the assembly 'Unused'");
        var result = E2E.ReadResult(evidence.OutDir);
        Assert.IsFalse(result.Released);
        Assert.IsTrue(result.Results.All(r => r.Status == ResultStatus.Proven), "The rules themselves are proven; the unchecked input refuses the release.");
        Assert.HasCount(1, result.Problems);
        StringAssert.Contains(File.ReadAllText(Path.Combine(E2E.ProfileDirectory(evidence.OutDir), "report.sarif")), Codes.SubjectMismatch);
    }

    [TestMethod]
    public async Task EverySuppliedAssemblyMustExistAndBelongToTheRules()
    {
        var (sample, evidence) = await EvidenceCopyAsync("assemblies");
        var own = "Sample=" + sample.Fixture.AssemblyPath;
        var copy = Path.Combine(E2E.NewDirectory("supplied"), "Sample.dll");
        File.Copy(sample.Fixture.AssemblyPath, copy);
        var swapped = Path.Combine(E2E.NewDirectory("supplied"), "Sample.dll");
        File.WriteAllBytes(swapped, [.. File.ReadAllBytes(copy), 0]);
        var absent = Path.Combine(E2E.NewDirectory("supplied"), "Sample.dll");

        foreach (var valid in new string[][] { ["--assembly", own], ["--assembly", "Sample=" + copy], ["--assembly", own, "--delivered", "Sample=" + copy] })
        {
            var run = await sample.Fixture.RunAsync("check", evidence.OutDir, valid);
            Assert.AreEqual(0, run.ExitCode, run.ToString());
        }

        foreach (var invalid in new string[][]
        {
            ["--assembly", own, "--assembly", "Unused=" + E2E.ContractsDll], ["--assembly", "Sample=" + absent], ["--assembly", "Sample=" + swapped],
            ["--assembly", "Sample=" + swapped, "--delivered", own], ["--assembly", "sample=" + copy],
        })
        {
            var run = await sample.Fixture.RunAsync("check", evidence.OutDir, invalid);
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, string.Join(' ', invalid) + run);
            StringAssert.Contains(run.Out, Codes.SubjectMismatch, string.Join(' ', invalid));
        }
    }

    [TestMethod]
    [DataRow(null, DisplayName = "not recorded")]
    [DataRow("10.0.405", DisplayName = "another SDK")]
    public async Task EvidenceWithoutTheSdkOfTheLockIsRejected(string? sdk)
    {
        var (sample, evidence) = await EvidenceCopyAsync("sdk");
        evidence.Edit(e =>
        {
            e["tool"]!.AsObject().Remove("sdkVersion");
            if (sdk is not null)
            {
                e["tool"]!["sdkVersion"] = sdk;
            }
        });

        evidence.IsRejected(await sample.Fixture.RunAsync("check", evidence.OutDir), Codes.ToolchainMismatch);
    }

    [TestMethod]
    public async Task EvidenceOfAnotherSchemaIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("schema");
        evidence.Edit(e => e["schema"] = "selvage.evidence/2");

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Error, E2E.ReadResult(evidence.OutDir).Results.Single(r => r.Rule == evidence.Rule).Status);
    }

    [TestMethod]
    public async Task LockWithAnotherSdkRejectsVerifyAndCheckAlike()
    {
        var sample = await Shared.SampleAsync();
        var other = E2E.LockWith(l => l["verifierSdk"]!["version"] = "99.0.100");
        async Task<(CliResult Run, string OutDir)> RunAsync(string command)
        {
            var outDir = sample.CopyEvidence("lock-sdk");
            var run = await Cli.RunAsync(command, "--project", sample.Fixture.ProjectPath, "--lock", other, "--proofs", E2E.ProofRoot, "--out", outDir);
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            return (run, outDir);
        }

        // The decision is about each rule and the SDK in its evidence.
        var (check, decided) = await RunAsync("check");
        var results = E2E.ReadResult(decided).Results;
        Assert.HasCount(2, results);
        Assert.IsTrue(results.All(r => r.Code == Codes.ToolchainMismatch), check.ToString());

        // A run that would be refused proves nothing and says so once.
        var (verify, stopped) = await RunAsync("verify");
        Assert.HasCount(1, verify.Out.Split('\n').Where(l => l.Contains(Codes.ToolchainMismatch, StringComparison.Ordinal)), verify.ToString());
        StringAssert.Contains(verify.Out, "Error: SEL4009: This build runs with the .NET SDK ");
        StringAssert.Contains(verify.Out, "the toolchain lock admits 99.0.100 (rollForward ");
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(stopped), "result.json")));
    }

    [TestMethod]
    public async Task CheckBuildsNothingAndLeavesEveryDeliveryUnchanged()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        var verify = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, verify.ExitCode, verify.ToString());
        var verified = Hashing.Sha256File(fixture.AssemblyPath);
        var copy = Path.Combine(E2E.NewDirectory("shipped"), "Ledger.dll");
        File.Copy(fixture.AssemblyPath, copy);

        // Another build of the same project now lies at the place the build writes to.
        var build = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet",
            ["build", fixture.ProjectPath, "-c", "Release", "-p:Version=2.0.0", "-nologo", "-v:q"], fixture.Directory, TimeSpan.FromMinutes(5)));
        Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
        var other = Hashing.Sha256File(fixture.AssemblyPath);
        Assert.AreNotEqual(verified, other);

        var atTarget = await fixture.RunAsync("check", outDir, "--delivered", "Ledger=" + fixture.AssemblyPath);
        Assert.AreEqual(other, Hashing.Sha256File(fixture.AssemblyPath), "check only reads the delivery.");
        new RuleEvidence(outDir, E2E.ReadResult(outDir).Results.Single().Rule).IsRejected(atTarget, Codes.SubjectMismatch);

        var implicitTarget = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(ExitCodes.TechnicalError, implicitTarget.ExitCode, implicitTarget.ToString());
        Assert.AreEqual(other, Hashing.Sha256File(fixture.AssemblyPath));

        var shipped = await fixture.RunAsync("check", outDir, "--delivered", "Ledger=" + copy);
        Assert.AreEqual(0, shipped.ExitCode, shipped.ToString());
        Assert.AreEqual(verified, Hashing.Sha256File(copy));

        // verify with a supplied DLL proves exactly that DLL and does not build over it either.
        var supplied = await fixture.RunAsync("verify", fixture.NewOut("supplied"), "--assembly", "Ledger=" + fixture.AssemblyPath);
        Assert.AreEqual(0, supplied.ExitCode, supplied.ToString());
        Assert.AreEqual(other, Hashing.Sha256File(fixture.AssemblyPath));
    }

    [TestMethod]
    public async Task SuppliedDllIsComparedWithTheSourcesThroughItsPdb()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var directory = E2E.NewDirectory("shipped-pdb");
        var copy = Path.Combine(directory, "Ledger.dll");
        var pdb = Path.ChangeExtension(copy, ".pdb");
        File.Copy(fixture.AssemblyPath, copy);
        File.Copy(Path.ChangeExtension(fixture.AssemblyPath, ".pdb"), pdb);

        // Neighbour: the same sources, the same compiler.
        var same = await fixture.RunAsync("check", outDir, "--delivered", "Ledger=" + copy);
        Assert.AreEqual(0, same.ExitCode, same.ToString());

        // A comment changes neither the contract nor the IL, but it is another state of the source.
        var source = fixture.SourcePath;
        File.AppendAllText(source, "// later\n");
        var changed = await fixture.RunAsync("check", outDir, "--delivered", "Ledger=" + copy);
        Assert.AreEqual(ExitCodes.TechnicalError, changed.ExitCode, changed.ToString());
        StringAssert.Contains(changed.Out, Codes.SourceMismatch);
        StringAssert.Contains(changed.Out, $"another state of '{Path.GetFileName(source)}'");

        // Without a PDB it stays an assumption.
        File.Delete(pdb);
        var without = await fixture.RunAsync("check", outDir, "--delivered", "Ledger=" + copy);
        Assert.AreEqual(0, without.ExitCode, without.ToString());
    }

    /// <summary>A constant is changed after the compilation, and with it the rule. The older DLL breaks the rule it was compiled with; without its PDB nothing would tell (issue 239).</summary>
    [TestMethod]
    public async Task DllWithoutItsPdbIsNotVerified()
    {
        const string limit = "public static class Limits { public const int Max = 100; }\n";
        const string rules = """
            using Selvage;

            public static class Orders
            {
                [Verify]
                public static int Clamp(int amount)
                {
                    Spec.Ensures((int r) => r <= Limits.Max);
                    return amount > 1000 ? 1000 : amount;
                }
            }
            """;
        var fixture = Fixture.Create("Orders", rules);
        var constants = Path.Combine(fixture.Directory, "Limits.cs");
        File.WriteAllText(constants, limit);
        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var dll = Path.Combine(E2E.NewDirectory("older"), "Orders.dll");
        File.Copy(fixture.AssemblyPath, dll);
        File.WriteAllText(constants, limit.Replace("100", "1000", StringComparison.Ordinal));

        var outDir = fixture.NewOut();
        var without = await fixture.RunAsync("verify", outDir, "--assembly", "Orders=" + dll);

        Assert.AreEqual(ExitCodes.TechnicalError, without.ExitCode, without.ToString());
        StringAssert.Contains(without.All, $"{Codes.SourceMismatch}: The DLL '{dll}' does not come from the project as it was read: there is no portable PDB of it next to it or inside it");
        Assert.IsFalse(E2E.ReadResult(outDir).Released);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "verified.txt")));

        // Neighbour: with the PDB the DLL of the changed source is proven, and that of the older one names the file.
        File.Copy(Path.ChangeExtension(fixture.AssemblyPath, ".pdb"), Path.ChangeExtension(dll, ".pdb"));
        var older = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Orders=" + dll);
        Assert.AreEqual(ExitCodes.TechnicalError, older.ExitCode, older.ToString());
        StringAssert.Contains(older.All, "it was compiled from another state of 'Limits.cs'");
        Assert.AreEqual(0, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var current = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Orders=" + fixture.AssemblyPath);
        Assert.AreEqual(0, current.ExitCode, current.ToString());
    }

    private const string Capped = """
        using Selvage;

        public static class Orders
        {
            [Verify]
            public static int Clamp(int amount)
            {
                Spec.Ensures((int r) => r <= Limits.Max);
                return amount > 1000 ? 1000 : amount;
            }
        }
        """;

    private static void WriteLimit(Fixture fixture, int max)
        => File.WriteAllText(Path.Combine(fixture.Directory, "Limits.cs"), $"public static class Limits {{ public const int Max = {max}; }}\n");

    /// <summary>The arguments of verify for a catalog file and the project its contracts are read from.</summary>
    private static string[] FromCatalog(string catalog, Fixture contracts, string outDir, string assembly)
        => ["verify", "--catalog", catalog, "--contracts", contracts.ProjectPath, "--assembly", assembly, "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot, "--out", outDir];

    private static async Task<string> CatalogOfAsync(Fixture fixture)
    {
        var catalog = Path.Combine(E2E.NewDirectory("catalog"), "catalog.json");
        var written = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath, "--out", catalog);
        Assert.AreEqual(0, written.ExitCode, written.ToString());
        return catalog;
    }

    /// <summary>The compiler names the assembly after the file it writes, so TargetName decides and not AssemblyName. An older DLL is found under that name and compared (issue 239).</summary>
    [TestMethod]
    [DataRow("Shop", false, false)]
    [DataRow("Shop", true, false)]
    [DataRow("Lib", false, false)]
    [DataRow("Lib", true, false)]
    [DataRow("Lib", false, true)]
    [DataRow("Lib", true, true)]
    public async Task DllIsComparedUnderTheNameTheCompilerGaveIt(string assemblyName, bool fromCatalog, bool withPdb)
    {
        var fixture = Fixture.Create("Shop", Capped);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath)
            .Replace("<AssemblyName>Shop</AssemblyName>", $"<AssemblyName>{assemblyName}</AssemblyName><TargetName>Shop</TargetName>", StringComparison.Ordinal));
        WriteLimit(fixture, 100);
        Assert.AreEqual(ExitCodes.Refuted, (await fixture.RunAsync("verify", fixture.NewOut())).ExitCode);
        var older = fixture.WithImage(File.ReadAllBytes(fixture.AssemblyPath));
        if (!withPdb)
        {
            File.Delete(Path.ChangeExtension(older, ".pdb"));
        }

        WriteLimit(fixture, 1000);
        var catalog = await CatalogOfAsync(fixture);
        Task<CliResult> Verify(string outDir, string dll)
            => fromCatalog ? Cli.RunAsync(FromCatalog(catalog, fixture, outDir, "Shop=" + dll)) : fixture.RunAsync("verify", outDir, "--assembly", "Shop=" + dll);

        var outDir = fixture.NewOut();
        var run = await Verify(outDir, older);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, $"{Codes.SourceMismatch}: The DLL '{older}' does not come from the project as it was read: "
            + (withPdb ? "it was compiled from another state of 'Limits.cs'" : "there is no portable PDB of it"));
        Assert.IsFalse(E2E.ReadResult(outDir).Released);

        var current = await Verify(fixture.NewOut(), fixture.AssemblyPath);
        Assert.AreEqual(0, current.ExitCode, "Neighbouring case, the DLL of the sources that are read. " + current);
    }

    /// <summary>The rule comes from the contract project, so it holds for the assembly of that project and for no other one with such a method: that one is compared with no sources.</summary>
    [TestMethod]
    public async Task CatalogCannotNameAnotherAssemblyThanTheOneOfTheContract()
    {
        var shop = Fixture.Create("Shop", Capped);
        WriteLimit(shop, 1000);
        var other = Fixture.Create("Other", Capped);
        WriteLimit(other, 100);
        Assert.AreEqual(ExitCodes.Refuted, (await other.RunAsync("verify", other.NewOut())).ExitCode);
        var catalog = await CatalogOfAsync(shop);
        var same = await Cli.RunAsync(FromCatalog(catalog, shop, shop.NewOut(), "Shop=" + shop.AssemblyPath));
        Assert.AreEqual(0, same.ExitCode, "Neighbouring case, the assembly of the contract. " + same);
        File.WriteAllText(catalog, File.ReadAllText(catalog).Replace("\"Shop\"", "\"Other\"", StringComparison.Ordinal));

        var run = await Cli.RunAsync(FromCatalog(catalog, shop, shop.NewOut(), "Other=" + other.AssemblyPath));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, $"{Codes.CatalogInvalid}: ");
        StringAssert.Contains(run.All, "for the assembly 'Other', but its contract is one of the assembly 'Shop'");
    }

    /// <summary>One DLL stands for a name. If two projects give it, the rule of one would be proven about the DLL of the other.</summary>
    [TestMethod]
    [DataRow("Shop", false)]
    [DataRow("Other", true)]
    public async Task TwoProjectsCannotBuildAssembliesOfOneName(string name, bool accepted)
    {
        var broken = Fixture.Create("Shop", Capped.Replace("return amount > 1000 ? 1000 : amount;", "return amount;", StringComparison.Ordinal));
        WriteLimit(broken, 1000);
        var unmarked = Fixture.Create(name, Capped.Replace("[Verify]", "", StringComparison.Ordinal).Replace("Spec.Ensures((int r) => r <= Limits.Max);", "", StringComparison.Ordinal));

        var run = await broken.RunAsync("verify", broken.NewOut(), "--project", unmarked.ProjectPath);

        Assert.AreEqual(accepted ? ExitCodes.Refuted : ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(!accepted, run.All.Contains($"{Codes.CatalogInvalid}: Several projects build an assembly with the name 'Shop'", StringComparison.Ordinal), run.ToString());
    }

    [TestMethod]
    public async Task ProjectIsBuiltWhenAnotherDllIsSuppliedAndMustNotChangeThatDll()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var other = Path.Combine(E2E.NewDirectory("other"), "Other.dll");
        File.Copy(E2E.ContractsDll, other);

        // The rules are proven, but no rule speaks about the supplied DLL: it was not checked.
        var outDir = fixture.NewOut();
        var built = await fixture.RunAsync("verify", outDir, "--assembly", "Other=" + other);
        Assert.AreEqual(ExitCodes.TechnicalError, built.ExitCode, built.ToString());
        StringAssert.Contains(built.Out, Codes.SubjectMismatch);
        StringAssert.Contains(built.Out, "--assembly names the assembly 'Other'");
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(outDir).Results.Single().Status);
        Assert.IsFalse(File.Exists(Path.Combine(E2E.ProfileDirectory(outDir), "verified.txt")), "No receipt for a run that is not released.");
        Assert.IsTrue(File.Exists(fixture.AssemblyPath));

        // A build step of the project writes over the supplied file.
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>",
            $"""<Target Name="Overwrite" AfterTargets="CoreBuild"><WriteLinesToFile File="{other}" Lines="x" Overwrite="true" /></Target></Project>""", StringComparison.Ordinal));
        var changed = await fixture.RunAsync("verify", fixture.NewOut(), "--assembly", "Other=" + other);
        Assert.AreEqual(ExitCodes.TechnicalError, changed.ExitCode, changed.ToString());
        StringAssert.Contains(changed.Out, Codes.SubjectMismatch);
        StringAssert.Contains(changed.Out, other);
    }

    [TestMethod]
    public async Task CompilerInputsMustDescribeANamedProject()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence("inputs");
        var file = Path.Combine(outDir, "compilation.txt");
        File.WriteAllLines(file, ["project=" + sample.Fixture.ProjectPath + ".other", "configuration=Release", "assemblyName=Sample", "targetPath=", "sdk=11.0.100", "compilerPath=csc.dll", "output=" + Path.Combine(outDir, "Sample.dll"),
            "generatedDirectory=" + outDir, "form=build", "beside=" + outDir, "argument=/target:library", "argument=/warnaserror+:CS8784,CS8785", "argument=/out:" + Path.Combine(outDir, "Sample.dll"), "argument=/generatedfilesout:" + outDir,
            "argument=/reference:" + E2E.ContractsDll, "argument=" + sample.Fixture.SourcePath]);

        var foreign = await sample.Fixture.RunAsync("check", outDir, "--compilation", file);
        var absent = await sample.Fixture.RunAsync("check", outDir, "--compilation", file + ".gone");

        foreach (var run in new[] { foreign, absent })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.Out, Codes.CatalogInvalid);
        }

        StringAssert.Contains(foreign.Out, "not named once with --project");
    }

    [TestMethod]
    public async Task ReportOfTheOtherMethodOfTheSameAssemblyIsRejected()
    {
        var sample = await Shared.SampleAsync();
        var rules = E2E.ReadResult(sample.OutDir).Results.Select(r => r.Rule).ToList();
        foreach (var (rule, other) in new[] { (rules[0], rules[1]), (rules[1], rules[0]) })
        {
            // The evidence keeps its method and contract but takes over the genuine proof of the other method.
            var evidence = new RuleEvidence(sample.CopyEvidence("swap"), rule);
            var source = evidence with { Rule = other };
            var foreign = E2E.ReadJson(Path.Combine(source.Job, "evidence.json"));
            File.Copy(Path.Combine(source.Job, "lean.raw.json"), Path.Combine(evidence.Job, "lean.raw.json"), overwrite: true);
            evidence.Edit(e =>
            {
                foreach (var name in new[] { "verifier", "rawReportSha256", "hullTheorem" })
                {
                    e[name] = foreign[name]!.DeepClone();
                }
            });

            var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

            evidence.IsRejected(run, Codes.StatementMismatch);
        }
    }

    [TestMethod]
    public async Task ProofFileOfAnotherContractAboutTheSameMethodIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("other-hull");
        evidence.Edit(e => e["hullSha256"] = Hashing.Sha256Hex(File.ReadAllText(Path.Combine(evidence.Job, "hull.lean")).Replace("contract", "earlier", StringComparison.Ordinal)));

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        evidence.IsRejected(run, Codes.StatementMismatch);
    }

    [TestMethod]
    public async Task EvidenceWithAnIncompleteFailureIsNoVerdict()
    {
        var (sample, evidence) = await EvidenceCopyAsync("empty-failure");
        File.Delete(Path.Combine(evidence.Job, "lean.raw.json"));
        evidence.Edit(e => e["failure"] = new JsonObject());

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

        evidence.IsRejected(run, Codes.MissingResult);
        StringAssert.StartsWith(E2E.ReadResult(evidence.OutDir).Problems.Single(), Codes.ReportInvalid);
    }

    [TestMethod]
    public async Task DecisionThatCannotBeMadeLeavesNoEarlierDecisionBehind()
    {
        var (sample, evidence) = await EvidenceCopyAsync("stale-decision");
        var result = Path.Combine(E2E.ProfileDirectory(evidence.OutDir), "result.json");
        Assert.IsTrue(File.Exists(result));
        Assert.IsTrue(File.Exists(evidence.Receipt));

        var run = await sample.Fixture.RunAsync("check", evidence.OutDir, "--required", Path.Combine(evidence.OutDir, "missing.required.json"));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, Codes.CatalogInvalid);
        StringAssert.Contains(run.Out, "missing.required.json");
        Assert.IsFalse(File.Exists(result));
        Assert.IsFalse(File.Exists(evidence.Receipt));
    }

    [TestMethod]
    public async Task EvidenceFromAnotherToolchainThanTheLockIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("lock");
        var otherLock = E2E.LockWith(l => l["leanToolchain"] = "leanprover/lean4:v0.0.1");

        var run = await Cli.RunAsync("check", "--project", sample.Fixture.ProjectPath, "--lock", otherLock, "--proofs", E2E.ProofRoot, "--out", evidence.OutDir);

        evidence.IsRejected(run, Codes.ToolchainMismatch);
    }

    [TestMethod]
    public async Task AxiomOutsideTheLockIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("axioms");
        var strict = E2E.LockWith(l => l["allowedAxioms"] = new JsonArray());

        var run = await Cli.RunAsync("check", "--project", sample.Fixture.ProjectPath, "--lock", strict, "--proofs", E2E.ProofRoot, "--out", evidence.OutDir);

        evidence.IsRejected(run, Codes.AxiomNotAllowed);
    }

    [TestMethod]
    public async Task ProofPackageChangedAfterTheProofIsRejected()
    {
        var (sample, evidence) = await EvidenceCopyAsync("tree");
        var added = Path.Combine(E2E.ProofRoot, "Selvage", "Later.lean");
        try
        {
            File.WriteAllText(added, "theorem later : True := trivial\n");

            var run = await sample.Fixture.RunAsync("check", evidence.OutDir);

            evidence.IsRejected(run, Codes.EvidenceTampered);
        }
        finally
        {
            File.Delete(added);
        }
    }
}
