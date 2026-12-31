namespace Selvage.E2E.Tests;

/// <summary>Only a matching line keeps a proof. Observations belong to one DLL.</summary>
[TestClass]
public sealed class ReuseTests
{
    private static async Task<IReadOnlyList<RuleResult>> VerifyAsync(Fixture fixture, string outDir, int kept, params string[] extra)
    {
        var run = await fixture.RunAsync("verify", outDir, ["--reuse", .. extra]);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.AreEqual(kept, result.Results.Count(r => r.FreshProof == false), run.ToString());
        Assert.AreEqual(kept > 0, result.Notes.Any(n => n.StartsWith($"{kept} of {result.Results.Count} proofs were kept (selvage.proofs.json)", StringComparison.Ordinal)), run.ToString());
        // issue 198: every proof that was run although proofs are kept has a reason, and the line about them names each.
        var reasons = Reasons(outDir);
        var fresh = extra.Contains("--second-kernel") ? 0 : result.Results.Count - kept;
        Assert.HasCount(fresh, reasons, run.ToString());
        Assert.AreEqual(reasons.Values.Any(r => r != Rerun.New), result.Notes.Any(n => n.StartsWith($"{fresh} proof", StringComparison.Ordinal) && n.Contains(" run: ", StringComparison.Ordinal)), run.ToString());
        foreach (var (rule, reason) in reasons)
        {
            Assert.IsTrue(run.Out.Split('\n').Any(l => l.StartsWith($"[{rule}] ", StringComparison.Ordinal) && l.TrimEnd().EndsWith($"({Rerun.Text(reason)})", StringComparison.Ordinal)), run.ToString());
        }

        return result.Results;
    }

    /// <summary>Why which proofs were run, by the ID of the rule.</summary>
    private static Dictionary<string, string> Reasons(string outDir)
        => E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName))["rules"]!.AsArray().Where(r => r!["why"] is not null).ToDictionary(r => (string)r!["rule"]!, r => (string)r!["why"]!);

    [TestMethod]
    public async Task UnchangedRulesKeepTheirProofAndNameTheRunItComesFrom()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence("kept");
        await VerifyAsync(sample.Fixture, outDir, kept: 0);

        await VerifyAsync(sample.Fixture, outDir, kept: 2, "--run", "second");
        var third = await VerifyAsync(sample.Fixture, outDir, kept: 2, "--run", "third");

        Assert.IsTrue(third.All(r => r.ProvenIn == ProofIndex.FileName && r.ProvenFor is null && r.Run == "third" && r.Axioms is null));
        var file = Path.Join(outDir, ProofIndex.FileName);
        var check = await sample.Fixture.RunAsync("check", outDir, "--reuse", file);
        Assert.AreEqual(0, check.ExitCode, check.ToString());
        File.Delete(file);
        Assert.AreEqual(ExitCodes.TechnicalError, (await sample.Fixture.RunAsync("check", outDir, "--reuse", file)).ExitCode);

        var fresh = await sample.Fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, fresh.ExitCode, fresh.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.FreshProof == true && r.ProvenIn is null), "Without the option every proof runs.");
    }

    [TestMethod]
    public async Task EvidenceAloneNeverKeepsAProof()
    {
        var sample = await Shared.SampleAsync();
        foreach (var change in new Action<JsonObject>[]
        {
            e => e["schema"] = "selvage.evidence/3",
            e => e["contractSha256"] = new string('0', 64),
            e => e["hullSha256"] = new string('0', 64),
            e => e["proofTreeSha256"] = new string('0', 64),
            e => e["tool"]!["selvageVersion"] = "0.0.1",
            e => e["freshProof"] = false,
        })
        {
            var outDir = sample.CopyEvidence("altered");
            var path = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule, "evidence.json");
            var evidence = E2E.ReadJson(path);
            change(evidence);
            File.WriteAllText(path, evidence.ToJsonString());

            await VerifyAsync(sample.Fixture, outDir, kept: 0);
        }
    }

    [TestMethod]
    public async Task ChangedMethodIsRefutedAndNotCoveredByTheEarlierProof()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);
        await VerifyAsync(fixture, outDir, kept: 1);

        fixture.WriteSource(Sources.Ledger(Sources.LedgerCorrectOtherBody));
        await VerifyAsync(fixture, outDir, kept: 0);
        var path = Path.Join(outDir, ProofIndex.FileName);
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        var signature = document["proofs"]!.AsObject().Single().Key;
        fixture.WriteSource(Sources.Ledger(Sources.LedgerBroken));
        var broken = await fixture.RunAsync("verify", outDir, "--reuse");
        Assert.AreEqual(ExitCodes.Refuted, broken.ExitCode, broken.ToString());
        Assert.IsEmpty(JsonNode.Parse(File.ReadAllText(path))!["proofs"]!.AsObject());

        Forge(outDir, path, document, signature);
        var forged = await fixture.RunAsync("verify", outDir, "--reuse");
        Assert.AreEqual(ExitCodes.Refuted, forged.ExitCode, forged.ToString());
        Assert.IsEmpty(JsonNode.Parse(File.ReadAllText(path))!["proofs"]!.AsObject());
    }

    private static void Forge(string outDir, string path, JsonNode document, string signature)
    {
        var context = new ProofContext(document["selvageVersion"]!.GetValue<string>(), document["leanToolchain"]!.GetValue<string>(),
            document["proofLibrarySha256"]!.GetValue<string>(), document["lockSha256"]!.GetValue<string>());
        var hull = Directory.GetFiles(outDir, JobFile.Hull, SearchOption.AllDirectories).Single();
        document["proofs"]![signature] = context.Line(Frontend.Emit.LeanEmitter.ProofDigest(File.ReadAllText(hull)));
        File.WriteAllText(path, document.ToJsonString());
    }

    [TestMethod]
    public async Task FreshRunsRejectAForgedLineEvenWhenTheSearchMissesTheDefect()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        var path = Path.Join(fixture.Directory, ProofIndex.FileName);
        var correct = await fixture.RunAsync("verify", outDir, "--reuse", path);
        Assert.AreEqual(0, correct.ExitCode, correct.ToString());
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        var signature = document["proofs"]!.AsObject().Single().Key;
        fixture.WriteSource(Sources.Ledger("if (checked(total - paid) == 4321L && paid == 100000L) return -1L; " + Sources.LedgerCorrect));
        var broken = await fixture.RunAsync("verify", outDir, "--refresh", path);
        Assert.AreEqual(ExitCodes.Refuted, broken.ExitCode, broken.ToString());
        Assert.AreEqual("sat-solver", E2E.ReadResult(outDir).Results.Single().Counterexample?.Source, broken.ToString());
        Forge(outDir, path, document, signature);
        var trusted = await fixture.RunAsync("verify", outDir, "--reuse", path);
        Assert.AreEqual(0, trusted.ExitCode, trusted.ToString());
        Assert.IsFalse(E2E.ReadResult(outDir).Results.Single().FreshProof!.Value);
        var forged = File.ReadAllText(path);
        var accept = await fixture.RunAsync("accept", fixture.NewOut("accept"));
        Assert.AreNotEqual(0, accept.ExitCode, accept.ToString());
        StringAssert.Contains(accept.All, "Refuted and Refuted");
        Assert.AreEqual(forged, File.ReadAllText(path));
        var fresh = await fixture.RunAsync("verify", outDir, "--refresh", path);
        Assert.AreEqual(broken.ExitCode, fresh.ExitCode, fresh.ToString());
        Assert.IsEmpty(JsonNode.Parse(File.ReadAllText(path))!["proofs"]!.AsObject());
    }

    [TestMethod]
    public async Task OnlyLocalObservationsKeepTheRecordedDuration()
    {
        // No run can measure this value, so it shows where the number comes from without comparing a time.
        const long Written = -1;
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);
        var path = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule, "evidence.json");
        var evidence = E2E.ReadJson(path);
        evidence["durationMs"] = Written;
        File.WriteAllText(path, evidence.ToJsonString());

        // The same DLL twice, then another DLL with the same proof file, then that one again.
        foreach (var source in new[] { Sources.Ledger(), Sources.Ledger(), Sources.Ledger() + "\n// end\n", Sources.Ledger() + "\n// end\n" })
        {
            fixture.WriteSource(source);
            var expected = source == Sources.Ledger() ? Written : 0L;
            Assert.AreEqual(expected, (await VerifyAsync(fixture, outDir, kept: 1))[0].DurationMs);
            Assert.AreEqual(expected, E2E.ReadJson(path)["durationMs"]!.GetValue<long>());
        }

        fixture.WriteSource(Sources.Ledger(Sources.LedgerCorrectOtherBody));
        Assert.AreNotEqual(Written, (await VerifyAsync(fixture, outDir, kept: 0))[0].DurationMs);
        Assert.AreNotEqual(Written, E2E.ReadJson(path)["durationMs"]!.GetValue<long>());
    }

    [TestMethod]
    public async Task AcceptNeverKeepsAProof()
    {
        var sample = await Shared.SampleAsync();
        var run = await sample.Fixture.RunAsync("accept", sample.Fixture.NewOut("accept"), "--reuse");
        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.All, Codes.InvalidArguments);
    }

    [TestMethod]
    public async Task MissingRequiredSetIsMentionedOnlyWhileThereIsNone()
    {
        const string Hint = "No approved rules are recorded";
        var sample = await Shared.SampleAsync();
        StringAssert.Contains(sample.Run.All, Hint);

        var required = Path.Combine(E2E.NewDirectory("required"), "selvage.required.json");
        Assert.AreEqual(0, (await sample.Fixture.RunAsync("approve", sample.CopyEvidence("approve"), "--required", required)).ExitCode);
        var approved = await sample.Fixture.RunAsync("check", sample.CopyEvidence("approved"), "--required", required, "--format", "msbuild");

        Assert.AreEqual(0, approved.ExitCode, approved.ToString());
        Assert.DoesNotContain(Hint, approved.All);
        StringAssert.Contains(approved.Out, "2 rules proven, all approved in selvage.required.json.");
        Assert.DoesNotContain("Not approved yet", approved.All);

        // A rule added after the approval is proven and released, but nobody may believe that it is approved.
        var set = E2E.ReadJson(required);
        var rules = set["rules"]!.AsArray();
        var added = rules[1]!["title"]!.GetValue<string>();
        rules.RemoveAt(1);
        File.WriteAllText(required, set.ToJsonString());
        var partly = await sample.Fixture.RunAsync("check", sample.CopyEvidence("partly"), "--required", required, "--format", "msbuild");
        Assert.AreEqual(0, partly.ExitCode, partly.ToString());
        StringAssert.Contains(partly.Out, "2 rules proven, 1 of them approved in selvage.required.json.");
        StringAssert.Contains(partly.Out, $"Not approved yet in selvage.required.json: {added}.");
    }

    [TestMethod]
    public async Task SecondKernelIsAskedOnlyOnRequestAndDemandedByTheDecision()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence("kernel");
        var missing = await sample.Fixture.RunAsync("check", outDir, "--second-kernel");
        Assert.AreEqual(4, missing.ExitCode, missing.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.Code == Codes.SecondKernel && r.SecondKernel is null), missing.ToString());

        await VerifyAsync(sample.Fixture, outDir, kept: 0);
        await VerifyAsync(sample.Fixture, outDir, kept: 2);
        // A proof that only Lean has seen is not kept where both kernels are demanded.
        Assert.IsTrue((await VerifyAsync(sample.Fixture, outDir, kept: 0, "--second-kernel")).All(r => r.SecondKernel!.StartsWith("nanoda ", StringComparison.Ordinal)));
        var directory = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule);
        Assert.IsFalse(Directory.EnumerateFiles(directory).Any(f => Path.GetFileName(f) is "hull.olean" or "kernel.export" or "kernel.json"));
        // issue 460: both proofs in one call, so its version, the export and the kernel itself are started once. Nothing is compared, because a tool from a checkout brings no library.
        var phases = E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName))["rules"]!.AsArray().SelectMany(r => r!["phases"]!.AsArray()).ToList();
        CollectionAssert.AreEquivalent(new[] { 3, 0 }, phases.Where(p => (string)p!["name"]! == PhaseName.SecondKernel).Select(p => (int)p!["processes"]!).ToArray());
        var check = await sample.Fixture.RunAsync("check", outDir, "--second-kernel");
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        // The answer lies beside the evidence, once for both.
        var answer = Directory.GetFiles(Path.Combine(E2E.ProfileDirectory(outDir), EvidenceStore.AnswerDirectory)).Single();
        var text = File.ReadAllText(answer);
        foreach (var (change, code) in new (Action Change, string Code)[] { (() => File.WriteAllText(answer, text + "\n"), Codes.EvidenceTampered), (() => File.Delete(answer), Codes.MissingResult) })
        {
            change();
            Assert.AreEqual(4, (await sample.Fixture.RunAsync("check", outDir, "--second-kernel")).ExitCode);
            Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.Code == code));
        }

        File.WriteAllText(answer, text);
        Assert.AreEqual(0, (await sample.Fixture.RunAsync("check", outDir, "--second-kernel")).ExitCode);

        var evidence = E2E.ReadJson(Path.Combine(directory, "evidence.json"));
        evidence["secondKernel"]!["exitCode"] = 1;
        File.WriteAllText(Path.Combine(directory, "evidence.json"), evidence.ToJsonString());
        Assert.AreEqual(4, (await sample.Fixture.RunAsync("check", outDir)).ExitCode);
        Assert.AreEqual(Codes.SecondKernel, E2E.ReadResult(outDir).Results[0].Code);

        // A run over one rule leaves the answer that the other one names, a run over all takes away what nobody names.
        var one = E2E.ReadResult(outDir).Results[0].Rule;
        await sample.Fixture.RunAsync("verify", outDir, "--second-kernel", "--rule", one);
        Assert.AreEqual(0, (await sample.Fixture.RunAsync("check", outDir, "--second-kernel")).ExitCode);
        Assert.HasCount(2, Directory.GetFiles(Path.GetDirectoryName(answer)!));
        await VerifyAsync(sample.Fixture, outDir, kept: 2);
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(answer)!));
    }

    /// <summary>Rules about a value, a call, a field, a virtual call and an enum. Every later test changes one line of it.</summary>
    private const string Parts = """
        using Selvage;
        namespace Parts;
        public enum Kind { Small = 1, Large = 2 }
        public class Rate { public virtual long Of() => 3L; }
        public sealed class Higher : Rate { public override long Of() => 4L; }
        public sealed class Account
        {
            public int Open;
            public Account(int open) => Open = open;
        }

        public static class Rules
        {
            [Verify]
            public static long Clamp(long value)
            {
                Spec.Requires(value >= 0L);
                Spec.Ensures((long r) => r >= 0L && r <= 100L);
                return value > 100L ? 100L : value;
            }

            [Verify]
            public static long Called(long value)
            {
                Spec.Requires(value >= 0L && value <= 1000L);
                Spec.Ensures((long r) => r >= value);
                return checked(value + Fee(value));
            }

            [Verify]
            public static bool Field(Account a)
            {
                Spec.Requires(a is not null);
                Spec.Ensures((bool r) => r == (a.Open > 0));
                return a.Open > 0;
            }

            [Verify]
            public static long Virtual(bool higher)
            {
                Spec.Ensures((long r) => r >= 3L);
                Rate rate = higher ? new Higher() : new Rate();
                return rate.Of();
            }

            [Verify]
            public static bool Member(Kind kind)
            {
                Spec.Ensures((bool r) => r == (kind == Kind.Large));
                return kind == Kind.Large;
            }

            public static long Fee(long value) => value > 100L ? 5L : 7L;
        }
        """;

    /// <summary>The name of the method starts the rule ID, in capitals.</summary>
    private static string Names(IEnumerable<RuleResult> rules) => string.Join(' ', new[] { "Clamp", "Called", "Field", "Virtual", "Member" }.Where(n => rules.Any(r => r.Rule.StartsWith(n.ToUpperInvariant(), StringComparison.Ordinal))));

    /// <summary>A kept proof is worth nothing if its rule starts the same processes as before.</summary>
    // issue 193
    [TestMethod]
    public async Task KeptProofStartsNoProver()
    {
        var fixture = Fixture.Create("Parts", Parts);
        var outDir = fixture.NewOut();
        var rules = (await VerifyAsync(fixture, outDir, kept: 0)).Count;
        async Task StartedAsync(int kept, int lean, int probe)
        {
            await VerifyAsync(fixture, outDir, kept);
            var timings = E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName));
            int With(params string[] names) => timings["rules"]!.AsArray().Count(r => r!["phases"]!.AsArray().Any(p => names.Contains((string)p!["name"]!)));
            Assert.AreEqual((lean, 0, probe), (With(PhaseName.Lean), With(PhaseName.Question, PhaseName.OpenParts, PhaseName.SecondKernel), With(PhaseName.Probe)), timings.ToJsonString());
            if (lean == 0)
            {
                Assert.AreEqual(0, With(PhaseName.Hints), timings.ToJsonString());
            }

            if (probe == 0)
            {
                Assert.AreEqual(0, timings["rules"]!.AsArray().Concat(timings["phases"]!.AsArray().Where(p => (string)p!["name"]! != PhaseName.Load)).Sum(p => (int?)p!["processes"] ?? 0), timings.ToJsonString());
            }
        }

        await StartedAsync(kept: rules, lean: 0, probe: 0);
        fixture.WriteSource(Parts.Replace("return value > 100L ? 100L : value;", "return value < 100L ? value : 100L;", StringComparison.Ordinal));
        await StartedAsync(kept: rules - 1, lean: 1, probe: rules);
        fixture.WriteSource("// A remark.\n" + Parts.Replace("return value > 100L ? 100L : value;", "return value < 100L ? value : 100L;", StringComparison.Ordinal));
        await StartedAsync(kept: rules, lean: 0, probe: rules);
    }

    [TestMethod]
    [DataRow("return value > 100L ? 100L : value;", "return value < 100L ? value : 100L;", "Clamp", Rerun.Program, DisplayName = "body")]
    [DataRow("value > 100L ? 5L : 7L", "value > 100L ? 6L : 7L", "Called", Rerun.Program, DisplayName = "body of a called method")]
    [DataRow("public int Open;", "public long Open;", "Field", Rerun.Contract, DisplayName = "type of a field")]
    [DataRow("public override long Of() => 4L;", "public override long Of() => 5L;", "Virtual", Rerun.Program, DisplayName = "override")]
    [DataRow("Large = 2", "Large = 3", "Member", Rerun.Contract, DisplayName = "value of an enum member")]
    [DataRow("r >= 0L && r <= 100L", "r >= 0L && r <= 101L", "Clamp", Rerun.Contract, DisplayName = "contract")]
    [DataRow("namespace Parts;", "namespace Parts;\n\n", "", "", DisplayName = "lines only")]
    public async Task OnlyWhatTheChangeReachesIsProvenAgain(string line, string changed, string again, string why)
    {
        var fixture = Fixture.Create("Parts", Parts);
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0, "--run", "first");
        var before = E2E.ReadResult(outDir).Results[0].Subject!.AssemblySha256;
        var path = Path.Join(outDir, ProofIndex.FileName);
        var original = File.ReadAllLines(path);

        Assert.HasCount(2, Parts.Split(line));
        fixture.WriteSource(Parts.Replace(line, changed, StringComparison.Ordinal));
        var expected = again.Length == 0 ? 0 : 1;
        var results = await VerifyAsync(fixture, outDir, kept: 5 - expected, "--run", "second");

        Assert.AreEqual(expected, original.Except(File.ReadAllLines(path)).Count());
        Assert.AreEqual(again, Names(results.Where(r => r.FreshProof == true)));
        Assert.AreEqual(why, string.Join(' ', Reasons(outDir).Values));
        var delivered = Hashing.Sha256File(fixture.AssemblyPath);
        Assert.AreNotEqual(before, delivered);
        Assert.IsTrue(results.All(r => r.Subject!.AssemblySha256 == delivered), "Every rule names the DLL of this run.");
        Assert.IsTrue(results.All(r => r.FreshProof == true ? r.ProvenFor is null : r.ProvenFor is null && r.ProvenIn == ProofIndex.FileName));
        var check = await fixture.RunAsync("check", outDir, "--reuse", Path.Join(outDir, ProofIndex.FileName));
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        // A portable proof names no originating DLL.
        fixture.WriteSource(Parts.Replace(line, changed, StringComparison.Ordinal) + "\n// end\n");
        Assert.IsTrue((await VerifyAsync(fixture, outDir, kept: 5)).All(r => r.ProvenFor is null && r.ProvenIn == ProofIndex.FileName));
    }

    // issue 199
    [TestMethod]
    public async Task NewMethodInFrontMovesTheTokensAndOnlyProofsThatNameThemRunAgain()
    {
        var fixture = Fixture.Create("Parts", Parts);
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);

        // The new class has no field, so the token of the field in the IL does not move. The IL of the other two calls a method that does.
        fixture.WriteSource(Parts.Replace("public enum Kind", "public static class Added { public static int One() => 1; }\npublic enum Kind", StringComparison.Ordinal));
        var results = await VerifyAsync(fixture, outDir, kept: 3);
        Assert.AreEqual("Clamp Field Member", Names(results.Where(r => r.FreshProof == false)));
        Assert.AreEqual("Called Virtual", Names(results.Where(r => r.FreshProof == true)));
        Assert.IsTrue(Reasons(outDir).Values.All(r => r == Rerun.Tokens));

        // Another class in front and a changed body in one step.
        fixture.WriteSource(Parts.Replace("public enum Kind", "public static class First { public static int One() => 1; }\npublic static class Second { public static int Two() => 2; }\npublic enum Kind", StringComparison.Ordinal)
            .Replace("value > 100L ? 5L : 7L", "value > 100L ? 6L : 7L", StringComparison.Ordinal));
        await VerifyAsync(fixture, outDir, kept: 3);
        var reasons = Reasons(outDir);
        Assert.AreEqual(Rerun.Program, reasons.Single(r => r.Key.StartsWith("CALLED", StringComparison.Ordinal)).Value);
        Assert.AreEqual(Rerun.Tokens, reasons.Single(r => r.Key.StartsWith("VIRTUAL", StringComparison.Ordinal)).Value);
    }

    // issue 199
    [TestMethod]
    public async Task NewMethodInFrontOfTheExamplesKeepsAllTheirProofs()
    {
        var lines = Directory.GetFiles(Path.Combine(E2E.RepoRoot, "samples", "Examples"), "*.cs").Order(StringComparer.Ordinal).SelectMany(File.ReadAllLines);
        var (usings, members) = (lines.Where(l => l.StartsWith("using ", StringComparison.Ordinal)).Distinct(), lines.Where(l => !l.StartsWith("using ", StringComparison.Ordinal) && !l.StartsWith("namespace ", StringComparison.Ordinal)));
        string With(string front) => string.Join('\n', usings.Append("namespace Examples;").Append(front).Concat(members));
        var fixture = Fixture.Create("Examples", With(""));
        var outDir = fixture.NewOut();
        var count = (await VerifyAsync(fixture, outDir, kept: 0)).Count;
        Assert.AreEqual(10, count);
        fixture.WriteSource(With("public static class Added { public static int One() => 1; }"));
        await VerifyAsync(fixture, outDir, kept: count);
    }

    // issue 198
    [TestMethod]
    public async Task ReasonIsReadFromWhatTheEarlierRunLeft()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);
        Assert.AreEqual(Rerun.New, Reasons(outDir).Values.Single());
        var job = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule);
        var (evidence, lines) = (Path.Combine(job, JobFile.Evidence), Path.Join(outDir, ProofIndex.FileName));

        foreach (var (reason, change) in new (string, Action<JsonObject>)[]
        {
            (Rerun.Unlisted, _ => { }), (Rerun.Format, e => e["schema"] = "selvage.evidence/1"), (Rerun.NotProven, e => e.Remove("freshProof")),
            (Rerun.Contract, e => e["contractSha256"] = new string('0', 64)), (Rerun.Library, e => e["proofTreeSha256"] = new string('0', 64)), (Rerun.Tools, e => e["tool"]!["leanToolchain"] = "leanprover/lean4:v4.0.0"),
        })
        {
            var document = E2E.ReadJson(evidence);
            change(document);
            File.WriteAllText(evidence, document.ToJsonString());
            File.Delete(lines);
            await VerifyAsync(fixture, outDir, kept: 0);
            Assert.AreEqual(reason, Reasons(outDir).Values.Single());
        }

        await VerifyAsync(fixture, outDir, kept: 1);
        Assert.IsEmpty(Reasons(outDir));
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        Assert.IsEmpty(Reasons(outDir), "Without --reuse nothing is kept, and there is nothing to explain.");
    }

    [TestMethod]
    public async Task NewRuleAtTheEndIsProvenNextToKeptProofs()
    {
        var fixture = Fixture.Create("Parts", Parts);
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);

        fixture.WriteSource(Parts + "\npublic static class More\n{\n    [Verify]\n    public static int Zero(int value)\n    {\n        Spec.Ensures((int r) => r == 0);\n        return 0;\n    }\n}\n");
        var results = await VerifyAsync(fixture, outDir, kept: 5);

        Assert.IsTrue(results.Single(r => r.FreshProof == true).Rule.StartsWith("ZERO", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task BrokenMethodIsRefutedNextToKeptProofs()
    {
        var fixture = Fixture.Create("Parts", Parts);
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);

        // The contract of Called stays, and so does its own body: only the method it calls is wrong now.
        fixture.WriteSource(Parts.Replace("value > 100L ? 5L : 7L", "value > 100L ? -5L : 7L", StringComparison.Ordinal));
        var run = await fixture.RunAsync("verify", outDir, "--reuse");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        var refuted = results.Single(r => r.Status == ResultStatus.Refuted);
        Assert.AreEqual("Called", Names([refuted]));
        Assert.IsNotNull(refuted.Counterexample);
        Assert.IsNull(refuted.FreshProof);
        Assert.AreEqual(4, results.Count(r => r is { Status: ResultStatus.Proven, FreshProof: false }));
    }

    [TestMethod]
    public async Task KeptProofIsObservedOnTheNewDllAndItsHintsNameTheNewLines()
    {
        const string source = """
            using Selvage;
            namespace Fees;
            public static class Fee
            {
                [Verify]
                public static long Of(long amount)
                {
                    Spec.Requires(amount > 0L && amount < 1000L);
                    Spec.Ensures((long r) => r >= 0L);
                    if (amount <= 0L)
                    {
                        return 0L;
                    }

                    return checked(amount + 1L);
                }
            }
            """;
        var fixture = Fixture.Create("Fees", source);
        var outDir = fixture.NewOut();
        Assert.IsTrue((await VerifyAsync(fixture, outDir, kept: 0, "--second-kernel"))[0].Hints!.Any(h => h is { Code: Codes.NeverReached, Place.Line: 12 }));
        var path = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule, "evidence.json");
        var evidence = E2E.ReadJson(path);
        var observed = evidence["observations"]!["inDomain"]!.GetValue<int>();
        evidence["observations"]!["inDomain"] = 1;
        File.WriteAllText(path, evidence.ToJsonString());

        fixture.WriteSource("// one line more\n" + source);
        var kept = (await VerifyAsync(fixture, outDir, kept: 0, "--second-kernel"))[0];

        CollectionAssert.AreEquivalent(new[] { (Codes.NeverReached, 13), (Codes.NeverOverflows, 16) }, kept.Hints!.Select(h => (h.Code, h.Place.Line)).ToArray());
        Assert.IsNotNull(kept.SecondKernel);
        Assert.AreEqual(observed, E2E.ReadJson(path)["observations"]!["inDomain"]!.GetValue<int>(), "What the old evidence says about inputs is not carried over.");
    }

    [TestMethod]
    public async Task ReportOfAnotherProofFileIsRefusedAndCannotInvalidateAMatchingLine()
    {
        var fixture = Fixture.Create("Ledger", Sources.Ledger());
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);
        var job = Path.Combine(E2E.ProfileDirectory(outDir), E2E.ReadResult(outDir).Results[0].Rule);
        var (evidence, report) = (E2E.ReadJson(Path.Combine(job, "evidence.json")), File.ReadAllText(Path.Combine(job, "lean.raw.json")));

        // The evidence claims the new method, down to the digest of its proof file. The report is still the one about the old method.
        fixture.WriteSource(Sources.Ledger(Sources.LedgerCorrectOtherBody));
        await VerifyAsync(fixture, outDir, kept: 0);
        var current = E2E.ReadJson(Path.Combine(job, "evidence.json"));
        evidence["subject"] = current["subject"]!.DeepClone();
        evidence["hullSha256"] = current["hullSha256"]!.DeepClone();
        void Forge()
        {
            File.WriteAllText(Path.Combine(job, "evidence.json"), evidence.ToJsonString());
            File.WriteAllText(Path.Combine(job, "lean.raw.json"), report);
        }

        Forge();
        var check = await fixture.RunAsync("check", outDir, "--reuse", Path.Join(outDir, ProofIndex.FileName));
        Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, check.ToString());
        Assert.AreEqual(Codes.StatementMismatch, E2E.ReadResult(outDir).Results[0].Code);
        Forge();
        await VerifyAsync(fixture, outDir, kept: 1);
    }

    [TestMethod]
    public async Task EvidenceOfAnEarlierDllIsNotReleasedByCheck()
    {
        var fixture = Fixture.Create("Parts", Parts);
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);
        fixture.WriteSource(Parts + "\n// end\n");
        await fixture.RunAsync("verify", fixture.NewOut("other"));

        var check = await fixture.RunAsync("check", outDir, "--reuse", Path.Join(outDir, ProofIndex.FileName));

        Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, check.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.Code == Codes.SubjectMismatch), check.ToString());
    }

    [TestMethod]
    public async Task MethodWithALoopKeepsItsProofWhenItMovesAndNotWhenItsLoopChanges()
    {
        const string source = """
            using Selvage;
            namespace Loops;
            public static class Loop
            {
                [Verify]
                public static int Count(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((int r) => r == n);
                    var i = 0;
                    while (i < n)
                    {
                        Spec.Invariant(() => 0 <= i && i <= n);
                        Spec.Decreases(() => n - i);
                        i++;
                    }

                    return i;
                }
            }
            """;
        var fixture = Fixture.Create("Loops", source);
        var outDir = fixture.NewOut();
        await VerifyAsync(fixture, outDir, kept: 0);

        fixture.WriteSource("// one line more\n" + source);
        await VerifyAsync(fixture, outDir, kept: 1);
        fixture.WriteSource(source.Replace("i++;", "i = 1 + i;", StringComparison.Ordinal));
        await VerifyAsync(fixture, outDir, kept: 0);
        fixture.WriteSource(source.Replace("while (i < n)", "while (i < n - 1)", StringComparison.Ordinal));
        var broken = await fixture.RunAsync("verify", outDir, "--reuse");
        Assert.AreEqual(ExitCodes.Refuted, broken.ExitCode, broken.ToString());
    }

    [TestMethod]
    public async Task AlteredEvidenceOfAnEarlierDllCannotReplaceTheProofFile()
    {
        var fixture = Fixture.Create("Parts", Parts);
        var origin = fixture.NewOut();
        await VerifyAsync(fixture, origin, kept: 0);
        fixture.WriteSource(Parts + "\n// end\n");

        // One rule is altered each time; the others show that the changed DLL alone is no reason.
        var changes = new (string Name, Action<string> Change)[]
        {
            ("report", d => File.AppendAllText(Path.Combine(d, "lean.raw.json"), " ")),
            ("report of another rule", d =>
            {
                var other = Directory.GetDirectories(Path.GetDirectoryName(d)!).Order(StringComparer.Ordinal).Last();
                var raw = File.ReadAllText(Path.Combine(other, "lean.raw.json"));
                File.WriteAllText(Path.Combine(d, "lean.raw.json"), raw);
                Alter(d, e => { e["rawReportSha256"] = Hashing.Sha256Hex(raw); e["verifier"] = E2E.ReadJson(Path.Combine(other, "evidence.json"))["verifier"]!.DeepClone(); });
            }),
            ("axioms", d => Alter(d, e => e["verifier"]!["axioms"] = new JsonArray("sorryAx"))),
            ("proof library", d => Alter(d, e => e["proofTreeSha256"] = new string('0', 64))),
            ("no earlier run named", d => Alter(d, e => e["freshProof"] = false)),
            ("no report", d => File.Delete(Path.Combine(d, "lean.raw.json"))),
        };
        foreach (var (name, change) in changes)
        {
            var outDir = fixture.NewOut("altered");
            E2E.CopyTree(origin, outDir, _ => true);
            var job = Directory.GetDirectories(E2E.ProfileDirectory(outDir)).Order(StringComparer.Ordinal).First();
            change(job);

            var check = await fixture.RunAsync("check", outDir);
            Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, name);
            var results = await VerifyAsync(fixture, outDir, kept: 5);

            Assert.IsTrue(results.All(r => r.ProvenIn == ProofIndex.FileName), name);
        }

        static void Alter(string job, Action<JsonNode> change)
        {
            var path = Path.Combine(job, "evidence.json");
            var evidence = E2E.ReadJson(path);
            change(evidence);
            File.WriteAllText(path, evidence.ToJsonString());
        }
    }
}
