namespace Selvage.Tests;

/// <summary>
/// Decision matrix of the required-versus-actual comparison (LS-18, LS-23, LS-27, tests/EvidenceIntegrity).
/// Every test changes exactly one field of otherwise valid evidence and expects
/// that the rule no longer appears as Proven.
/// </summary>
[TestClass]
public sealed class EvaluatorTests
{
    private const string Sha = "b284200316caec88a74e0c0d0dc8f1f13018c11af75249c7de17170187db2aa9";
    private const string OtherSha = "c5e3c93dfea4d18b11a984a3bac7c4acd27cee9299b731cf92abb325404de122";
    private const string ContractSha = "813550dadeb5bd62851c9a147aae5aadf409a7fba41178b96dd727010ebeea22";
    private const string Signature = "System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)";

    internal static Catalog Catalog(params string[] ids) => new()
    {
        Schema = Selvage.Evidence.Catalog.SchemaId,
        CatalogVersion = "1",
        Profiles = new() { ["p"] = new CatalogProfile { TargetFramework = "net11.0", Configuration = "Release" } },
        Rules = ids.Select(id => new CatalogRule
        {
            Id = id,
            ContractVersion = 1,
            Title = "Rule " + id,
            Owner = "Business",
            Target = new CatalogTarget { Assembly = "Invoice", Signature = Signature },
            Profiles = ["p"],
            Level = EvidenceLevel.Cil,
            Statement = new CatalogStatement { Kind = "contract", ContractSha256 = ContractSha },
            Proof = new CatalogProof { Module = "Invoice.Outstanding", Theorem = "Invoice.Outstanding.obligation", Kind = ProofKind.Manual },
            Examples = [new CatalogExample { Args = ["100", "30"], Expect = "70" }],
        }).ToList(),
    };

    internal static ToolchainLock Lock() => new()
    {
        Schema = ToolchainLock.SchemaId,
        LeanToolchain = "leanprover/lean4:v4.35.0",
        VerifierSdk = new LockedSdk { Version = "11.0.100", RollForward = "patch" },
        Platform = new LockedPlatform { Os = "linux", Architecture = "x64" },
        AllowedAxioms = ["propext", "Quot.sound", "Classical.choice"],
        VerifyReportSchema = LeanRunner.ReportSchema,
    };

    /// <summary>
    /// An original report as <see cref="LeanRunner.CheckAsync"/> writes it. <paramref name="failureKind"/>
    /// names the failure the output of Lean stands for; without one the three report messages are present.
    /// </summary>
    internal static string Raw(string id = "I01", string sha = Sha, string axioms = "propext, Quot.sound", string? failureKind = null, bool satisfiable = true)
    {
        var space = "SelvageGenerated." + id;
        return failureKind switch
        {
            null => Report(space + ".required", 0,
                [Message("information", 40, $"{space}.required : {space}.contract.Obligation\n  {space}.Extracted.body"),
                    Message("information", 41, $"def {space}.proofSha256 : String :=\n\"{sha}\""),
                    Message("information", 42, $"'{space}.required' depends on axioms: [{axioms}]"),
                    .. satisfiable ? new[] { Message("information", 43, $"{space}.satisfiable : {space}.contract.Satisfiable {space}.Extracted.body"), Message("information", 44, $"'{space}.satisfiable' does not depend on any axioms") } : []]),
            "unsolved-goal" => Report(space + ".required", 1, Message("error", 7, "unsolved goals")),
            "resource-limit" => Report(space + ".required", 1, Message("error", 7, "(kernel) deterministic timeout")),
            "memory-limit" => Report(space + ".required", 1, Message("error", 7, "(kernel) excessive memory consumption detected")),
            "elaboration-error" => Report(space + ".required", 1, Message("error", 7, "Type mismatch")),
            "tool-error" => Report(space + ".required", 1),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind)),
        };
    }

    /// <summary>One message of <c>lean --json</c>.</summary>
    internal static string Message(string severity, int line, string data)
        => new JsonObject
        {
            ["severity"] = severity, ["pos"] = new JsonObject { ["line"] = line, ["column"] = 0 }, ["kind"] = "[anonymous]",
            ["fileName"] = "SelvageGenerated/Proof.lean", ["data"] = data,
        }.ToJsonString();

    /// <summary>The report around the output of Lean; the report commands start at line 40.</summary>
    internal static string Report(string theorem, int exitCode, params string[] messages)
        => new JsonObject
        {
            ["schema"] = LeanRunner.ReportSchema, ["theorem"] = theorem, ["file"] = "SelvageGenerated/Proof.lean",
            ["checkLine"] = 40, ["exitCode"] = exitCode, ["output"] = string.Concat(messages.Select(m => m + "\n")),
        }.ToJsonString();

    internal static EvidenceBundle Bundle(string id = "I01", string? raw = null, Func<JobEvidence, JobEvidence>? change = null)
    {
        raw ??= Raw(id);
        var evidence = new JobEvidence
        {
            Schema = JobEvidence.SchemaId,
            Rule = id,
            Profile = "p",
            ContractVersion = 1,
            CatalogVersion = "1",
            Subject = new SubjectIdentity
            {
                AssemblyName = "Invoice",
                AssemblySha256 = Sha,
                Mvid = "35b9bf06-60b6-4bd5-afa0-097c9032789a",
                Signature = Signature,
                MethodToken = "0x06000001",
                TargetFramework = "net11.0",
                Configuration = "Release",
            },
            StatementKind = "contract",
            ContractSha256 = ContractSha,
            HullTheorem = $"SelvageGenerated.{id}.required",
            HullSha256 = new string('a', 64),
            ProofModule = "Invoice.Outstanding",
            ProofTheorem = "Invoice.Outstanding.obligation",
            ProofTreeSha256 = new string('b', 64),
            Tool = new ToolIdentity { LeanToolchain = "leanprover/lean4:v4.35.0", SelvageVersion = "0.1.0", SdkVersion = "11.0.100" },
            Verifier = Decision.DecodeRaw(raw),
            RawReport = "lean.raw.json",
            RawReportSha256 = Hashing.Sha256Hex(raw),
            Observations = new Observations { CandidatesTried = 10, InDomain = 4, ExamplesConfirmed = 1 },
            ProofSource = "SelvageGenerated",
            Strategy = "program",
            StrategySha256 = Hashing.Sha256Hex("program\n0.1.0"),
            ApplicationProofFiles = 0,
            FreshProof = true,
            Run = "r0",
        };
        return new EvidenceBundle(change is null ? evidence : change(evidence), raw, "p/" + id);
    }

    internal static ReleaseExpectations Expectations(string delivered = Sha, string contract = ContractSha, params string[] ids) => new()
    {
        DeliveredAssemblies = new Dictionary<string, string> { ["Invoice"] = delivered },
        NativeCode = new HashSet<string>(),
        Lock = Lock(),
        ContractDigests = (ids.Length == 0 ? ["I01"] : ids).ToDictionary(i => i, _ => contract),
        ExpectedProofs = (ids.Length == 0 ? ["I01"] : ids).ToDictionary(i => i, i => new ExpectedProof($"SelvageGenerated.{i}.required", new string('a', 64), Sha)),
        ProofTreeSha256 = new string('b', 64),
    };

    private static ResultDocument Evaluate(EvidenceBundle bundle, ReleaseExpectations? expectations = null, Catalog? catalog = null)
        => ReleaseEvaluator.Evaluate(catalog ?? Catalog("I01"), "p", expectations ?? Expectations(), [bundle], Decision.DecodeRaw);

    private static void AssertRejected(ResultDocument doc, ResultStatus status, string code, int exit)
    {
        Assert.AreEqual(1, doc.Results.Count);
        Assert.AreEqual(status, doc.Results[0].Status, doc.Results[0].Reason);
        Assert.AreEqual(code, doc.Results[0].Code, doc.Results[0].Reason);
        Assert.AreEqual(EvidenceLevel.None, doc.Results[0].Level);
        Assert.AreEqual(exit, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void ValidEvidenceIsProven()
    {
        var doc = Evaluate(Bundle());
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status, doc.Results[0].Reason);
        Assert.AreEqual(EvidenceLevel.Cil, doc.Results[0].Level);
        Assert.AreEqual(0, doc.ExitCode);
        Assert.IsTrue(doc.Released);
        CollectionAssert.AreEqual(new[] { "Quot.sound", "propext" }, doc.Results[0].Axioms);
    }

    [TestMethod]
    public void EvidenceAboutADllWithNativeCodeIsNoProof()
    {
        // The bytes are the proven ones; what runs is the native code in them.
        var doc = Evaluate(Bundle(), Expectations() with { NativeCode = new HashSet<string> { "Invoice" } });
        AssertRejected(doc, ResultStatus.Error, Codes.NativeCode, ExitCodes.TechnicalError);

        // A published DLL has other bytes as well. The native code is the cause to name.
        var published = Evaluate(Bundle(), Expectations(delivered: new string('9', 64)) with { NativeCode = new HashSet<string> { "Invoice" } });
        AssertRejected(published, ResultStatus.Error, Codes.NativeCode, ExitCodes.TechnicalError);

        Assert.IsTrue(Evaluate(Bundle(), Expectations() with { NativeCode = new HashSet<string> { "Other" } }).Released, "Another assembly does not concern the rule.");
    }

    // issue 363
    [TestMethod]
    public void DefinitionsBehindTheStatementHaveToBeThoseOfThisVersion()
    {
        const string same = "con-leche: accepted 4185 declarations, 2 axioms justified by the solution x (7676 declarations accepted) (--verified)\n"
            + "con-leche: theorem SelvageGenerated.I01.required justified by the solution\ncon-leche: theorem SelvageGenerated.I01.satisfiable justified by the solution\n";
        static (string Text, DefinitionsCheck Check) Answer(string output, int exit = 0) => (output, new() { Name = "con-leche", ExitCode = exit, AnswerSha256 = Hashing.Sha256Hex(output) });
        static EvidenceBundle With((string Text, DefinitionsCheck Check) answer) => Bundle(change: e => e with { Definitions = answer.Check }) with { DefinitionsAnswer = answer.Text };
        var demanded = Expectations() with { Definitions = true };
        Assert.IsTrue(Evaluate(With(Answer(same)), demanded).Released);
        Assert.IsTrue(Evaluate(With(Answer(same.Replace("\n", "\r\n"))), demanded).Released);

        AssertRejected(Evaluate(Bundle(), demanded), ResultStatus.Error, Codes.DefinitionsDiffer, ExitCodes.TechnicalError);
        foreach (var (refused, says) in new[]
        {
            (Answer("reads Lib.limit", 1), "are not those of this version of Selvage (con-leche): reads Lib.limit"),
            (Answer("unknown", 2), "could not be compared"),
            (Answer("panicked", 3), "failed with code 3"),
            (Answer(same, 134), "failed with code 134"),
            (Answer("con-leche: accepted 0 declarations, 0 axioms justified by the solution x"), "does not name required"),
            (Answer(same.Replace("I01.satisfiable", "I02.satisfiable")), "does not name satisfiable"),
        })
        {
            // It counts also where nobody asked for it.
            var result = Evaluate(With(refused));
            AssertRejected(result, ResultStatus.Error, Codes.DefinitionsDiffer, ExitCodes.TechnicalError);
            StringAssert.Contains(result.Results[0].Reason, says);
        }

        // Where the proof file also speaks of other threads (issue 352), that statement was compared as well.
        var check = Answer(same).Check;
        Assert.IsNull(check.Problem(same, "SelvageGenerated.I01.required"));
        StringAssert.EndsWith(check.Problem(same, "SelvageGenerated.I01.required", independent: true), "does not name independent.");
        Assert.IsNull(check.Problem(same + "con-leche: theorem SelvageGenerated.I01.independent justified by the solution\n", "SelvageGenerated.I01.required", independent: true));
    }

    // issue 352
    [TestMethod]
    public void VerdictAboutOtherThreadsComesFromTheReportAndTheRequiredProofFile()
    {
        const string space = "SelvageGenerated.I01";
        var raw = JsonNode.Parse(Raw("I01"))!.AsObject();
        raw["output"] = raw["output"]!.GetValue<string>() + Message("information", 45, $"{space}.independent : Selvage.Program.Independent {space}.Extracted.body") + "\n"
            + Message("information", 46, $"'{space}.independent' does not depend on any axioms") + "\n";
        var said = Bundle(raw: raw.ToJsonString());
        ReleaseExpectations Expected(Func<ExpectedProof, ExpectedProof> change) => Expectations() with { ExpectedProofs = new Dictionary<string, ExpectedProof> { ["I01"] = change(Expectations().ExpectedProofs["I01"]) } };

        Assert.IsTrue(Evaluate(Bundle()).Results[0].NeedsA14, "Needed is the default.");
        var free = Evaluate(said, Expected(p => p with { Independent = true }));
        Assert.IsTrue(free.Released, free.Results[0].Reason);
        Assert.IsFalse(free.Results[0].NeedsA14);
        Assert.IsFalse(Evaluate(Bundle(), Expected(p => p with { WithoutMemory = true })).Results[0].NeedsA14);

        AssertRejected(Evaluate(said), ResultStatus.Error, Codes.StatementMismatch, ExitCodes.TechnicalError);
        AssertRejected(Evaluate(Bundle(), Expected(p => p with { Independent = true })), ResultStatus.Error, Codes.StatementMismatch, ExitCodes.TechnicalError);
        AssertRejected(Evaluate(Bundle(change: e => e with { Verifier = e.Verifier! with { Independent = true } })), ResultStatus.Error, Codes.EvidenceTampered, ExitCodes.TechnicalError);
        Assert.IsNull(Evaluate(Bundle(raw: Raw("I01", failureKind: "unsolved-goal"))).Results[0].NeedsA14, "An open rule has no verdict.");

        StringAssert.Contains(Reports.Markdown(free), "- Other threads: assumption A14 is not needed.");
        StringAssert.Contains(Reports.Markdown(Evaluate(Bundle())), "- Other threads: the rule holds only if none of them changes during the call what the method reads (assumption A14).");
    }

    private const string KernelAnswer = "theorem SelvageGenerated.I01.required :\n  Selvage.Program.Contract.Obligation SelvageGenerated.I01.contract\n    SelvageGenerated.I01.Extracted.body :=\n  _\n\n"
        + "theorem SelvageGenerated.I01.satisfiable :\n  Selvage.Program.Contract.Satisfiable SelvageGenerated.I01.contract\n    SelvageGenerated.I01.Extracted.body :=\n  _\n\n"
        + "def SelvageGenerated.I01.proofSha256 :\n  String :=\n  \"" + Sha + "\"\n\naxiom propext {a b : Prop} : Iff a b → Eq a b\n\naxiom Quot.sound.{u} {α : Sort u} : a\n\n";

    [TestMethod]
    public void SecondKernelHasToAcceptThisTheoremInThisProofFile()
    {
        var demanded = Expectations() with { SecondKernel = true };
        var accepted = Evaluate(WithKernel(KernelAnswer), demanded);
        Assert.AreEqual(ResultStatus.Proven, accepted.Results[0].Status, accepted.Results[0].Reason);
        Assert.AreEqual("nanoda 0.4", accepted.Results[0].SecondKernel);
        Assert.IsTrue(Evaluate(WithKernel(KernelAnswer.Replace("Program.", "").Replace("Satisfiable SelvageGenerated.I01.contract\n    SelvageGenerated.I01.Extracted.body", "Satisfiable SelvageGenerated.I01.contract")), demanded).Released, "Rules about values use the other model.");

        AssertRejected(Evaluate(Bundle(), demanded), ResultStatus.Error, Codes.SecondKernel, ExitCodes.TechnicalError);
        foreach (var refused in new[]
        {
            WithKernel("panicked", 101), WithKernel(KernelAnswer, 1), WithKernel(""), WithKernel(KernelAnswer.Replace("I01.contract", "I02.contract")), WithKernel(KernelAnswer.Replace("Contract.Obligation", "Trivial")), WithKernel(KernelAnswer.Replace("Contract.Satisfiable", "Trivial")),
            WithKernel(KernelAnswer.Replace(Sha, new string('0', 64))), WithKernel(KernelAnswer + "axiom sorryAx.{u} (a : Sort u) : a\n\n"), WithKernel(KernelAnswer + "axiom propextra : False\n\n"),
        })
        {
            // It counts also where nobody asked for it.
            AssertRejected(Evaluate(refused), ResultStatus.Error, Codes.SecondKernel, ExitCodes.TechnicalError);
        }
    }

    private static EvidenceBundle WithKernel(string answer, int exit = 0, string id = "I01")
        => Bundle(id, change: e => e with { SecondKernel = new() { Name = "nanoda", Version = "0.4", Exporter = "e 1", ExitCode = exit, AnswerSha256 = Hashing.Sha256Hex(answer) } }) with { KernelAnswer = answer };

    /// <summary>The proofs of a run are checked together. Each rule looks for its own part of the answer, and everything else in it has to be explained.</summary>
    // issue 460
    [TestMethod]
    public void AnswerOfTheSecondKernelMayBeAboutSeveralRules()
    {
        var first = KernelAnswer[..KernelAnswer.IndexOf("axiom", StringComparison.Ordinal)];
        var axioms = KernelAnswer[first.Length..];
        var second = first.Replace("I01", "I02", StringComparison.Ordinal);
        var demanded = Expectations(ids: ["I01", "I02"]) with { SecondKernel = true };
        ResultDocument Both(string answer) => ReleaseEvaluator.Evaluate(Catalog("I01", "I02"), "p", demanded, [WithKernel(answer), WithKernel(answer, id: "I02")], Decision.DecodeRaw);
        foreach (var answer in new[] { first + second + axioms, second + first + axioms, axioms + second + first })
        {
            var both = Both(answer);
            Assert.IsTrue(both.Released, string.Join(" | ", both.Results.Select(r => r.Reason)));
        }

        const string names = "does not name the required statement", more = "names something other than the allowed axioms: ";
        string[] parts = first.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var (answer, says) in new[]
        {
            (second + axioms, names),
            (second + first.Replace(Sha, new string('0', 64), StringComparison.Ordinal) + axioms, names),
            // The digest of the proof file stands with another statement.
            (string.Join("\n\n", parts[0], parts[1], second.TrimEnd('\n'), parts[2], axioms), names),
            (string.Join("\n\n", parts[1], parts[0], parts[2], second, axioms), names),
            // The same theorem once more, as a rule nobody knows, and under a name the kernel was not asked about.
            (first + first.Replace("Contract.Obligation", "Trivial", StringComparison.Ordinal) + second + axioms, more + "theorem SelvageGenerated.I01.required"),
            (first + second + second.Replace("I02", "I03", StringComparison.Ordinal) + axioms, more + "theorem SelvageGenerated.I03.required"),
            (first + second + "theorem SelvageGenerated.I02.other : False := _\n\n" + axioms, more + "theorem SelvageGenerated.I02.other"),
            (first + second + "axiom SelvageGenerated.I02.required : False\n\n" + axioms, more + "axiom SelvageGenerated.I02.required"),
            (first + second + axioms + "axiom sorryAx.{u} (a : Sort u) : a\n\n", more + "axiom sorryAx"),
        })
        {
            var result = Both(answer).Results[0];
            Assert.AreEqual(Codes.SecondKernel, result.Code, answer);
            StringAssert.Contains(result.Reason, says);
        }

        // What is wrong with one rule does not touch the other.
        Assert.AreEqual(ResultStatus.Proven, Both(second + axioms).Results[1].Status);
    }

    // issue 460
    [TestMethod]
    public void AnswersThatAreMissingOrChangedAreRefused()
    {
        const string same = "con-leche: theorem SelvageGenerated.I01.required justified by the solution\ncon-leche: theorem SelvageGenerated.I01.satisfiable justified by the solution\n";
        var whole = WithKernel(KernelAnswer);
        whole = whole with { Evidence = whole.Evidence with { Definitions = new() { Name = "con-leche", AnswerSha256 = Hashing.Sha256Hex(same) } }, DefinitionsAnswer = same };
        Assert.IsTrue(Evaluate(whole).Released);
        foreach (var (bundle, code, says) in new[]
        {
            (whole with { KernelAnswer = null }, Codes.MissingResult, "The original answer of the second kernel is missing."),
            (whole with { KernelAnswer = KernelAnswer + "\n" }, Codes.EvidenceTampered, "The original answer of the second kernel was changed after the check."),
            (whole with { DefinitionsAnswer = null }, Codes.MissingResult, "The original answer of the comparison of the definitions is missing."),
            (whole with { DefinitionsAnswer = same + "\n" }, Codes.EvidenceTampered, "The original answer of the comparison of the definitions was changed after the check."),
        })
        {
            var result = Evaluate(bundle);
            AssertRejected(result, ResultStatus.Error, code, ExitCodes.TechnicalError);
            Assert.AreEqual(says, result.Results[0].Reason);
        }
    }

    // issue 164
    [TestMethod]
    public void DemandedApprovalRefusesOnlyAProvenRuleThatNobodyApproved()
    {
        var signature = Catalog("I01").Rules.Single().Target.Signature;
        foreach (var none in new[] { new HashSet<string>(), new HashSet<string> { "another" } })
        {
            var demanded = Expectations() with { ApprovedSignatures = none };
            AssertRejected(Evaluate(Bundle(), demanded), ResultStatus.Error, Codes.NotApproved, ExitCodes.TechnicalError);
            foreach (var change in new Func<JobEvidence, JobEvidence>[] { Refuted, Open })
            {
                var (plain, still) = (Evaluate(Bundle(change: change)), Evaluate(Bundle(change: change), demanded));
                Assert.AreEqual((plain.Results[0].Code, plain.ExitCode), (still.Results[0].Code, still.ExitCode), "It has to be corrected before anybody approves it.");
                Assert.AreNotEqual(Codes.NotApproved, still.Results[0].Code);
            }
        }

        Assert.IsTrue(Evaluate(Bundle(), Expectations() with { ApprovedSignatures = new HashSet<string> { signature } }).Released);
        Assert.IsTrue(Evaluate(Bundle(), Expectations() with { ApprovedSignatures = null }).Released, "It is not demanded.");

        static JobEvidence Refuted(JobEvidence e) => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Observations = new Observations { InDomain = 1, Counterexample = new Counterexample { Args = ["1"], Actual = "0", Source = "search" } } };
        static JobEvidence Open(JobEvidence e) => e with { Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "m") };
    }

    [TestMethod]
    public void EvidenceNeedsTheSdkTheLockAdmits()
    {
        ResultDocument With(string? sdk) => Evaluate(Bundle(change: e => e with { Tool = e.Tool! with { SdkVersion = sdk } }));

        Assert.IsTrue(With("11.0.107").Released, "A patch of the pinned feature band is admitted by rollForward patch.");
        AssertRejected(With(null), ResultStatus.Error, Codes.ToolchainMismatch, ExitCodes.TechnicalError);
        StringAssert.Contains(With(null).Results[0].Reason, "(not recorded)");
        AssertRejected(With("11.0.200"), ResultStatus.Error, Codes.ToolchainMismatch, ExitCodes.TechnicalError);
        AssertRejected(With("10.0.405"), ResultStatus.Error, Codes.ToolchainMismatch, ExitCodes.TechnicalError);
    }

    [TestMethod]
    [DataRow("11.0.105", "patch", "11.0.105", true)]
    [DataRow("11.0.105", "patch", "11.0.199", true)]
    [DataRow("11.0.105", "patch", "11.0.104", false, DisplayName = "older patch")]
    [DataRow("11.0.105", "patch", "11.0.200", false, DisplayName = "next feature band")]
    [DataRow("11.0.105", "latestPatch", "11.0.110", true)]
    [DataRow("11.0.105", "disable", "11.0.105", true)]
    [DataRow("11.0.105", "disable", "11.0.106", false)]
    [DataRow("11.0.105", "feature", "11.0.200", true)]
    [DataRow("11.0.105", "latestFeature", "11.1.100", false)]
    [DataRow("11.0.105", "minor", "11.1.100", true)]
    [DataRow("11.0.105", "latestMinor", "12.0.100", false)]
    [DataRow("11.0.105", "major", "12.0.100", true)]
    [DataRow("11.0.105", "latestMajor", "10.0.400", false)]
    [DataRow("11.0.105", "sometimes", "11.0.106", false, DisplayName = "unknown policy")]
    [DataRow("11.0.105", "latestMajor", "12.0.100-preview.1", false, DisplayName = "preview that is not pinned")]
    [DataRow("11.0.100-rc.1", "patch", "11.0.100-rc.1", true)]
    [DataRow("11.0.100-rc.1", "patch", "11.0.100-rc.2", false)]
    [DataRow("11.0.100-rc.1", "patch", "11.0.100", true)]
    [DataRow("11.0.105", "patch", null, false)]
    [DataRow("11.0.105", "patch", "", false)]
    [DataRow("11.0.105", "patch", "11.0", false)]
    [DataRow("11.0", "major", "11.0.100", false, DisplayName = "unreadable lock")]
    [DataRow("11.0", "major", "11.0", false, DisplayName = "unreadable lock and SDK")]
    public void LockedSdkAdmitsWhatItsRollForwardSays(string pinned, string rollForward, string? sdk, bool admitted)
        => Assert.AreEqual(admitted, new LockedSdk { Version = pinned, RollForward = rollForward }.Accepts(sdk));

    [TestMethod]
    public void MissingResultIsAnError()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01", "I02"), "p", Expectations(ids: ["I01", "I02"]), [Bundle()], Decision.DecodeRaw);
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status);
        Assert.AreEqual(Codes.MissingResult, doc.Results[1].Code);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void DuplicateResultIsAmbiguous()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01"), "p", Expectations(), [Bundle(), Bundle()], Decision.DecodeRaw);
        AssertRejected(doc, ResultStatus.Error, Codes.MissingResult, 4);
    }

    [TestMethod]
    public void EmptyRequiredSetIsNeverARelease()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01"), "other", Expectations(), [Bundle()], Decision.DecodeRaw);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        Assert.AreEqual(0, doc.Results.Count);
    }

    [TestMethod]
    public void OtherDeliveredBytesAreRejected()
        => AssertRejected(Evaluate(Bundle(), Expectations(delivered: OtherSha)), ResultStatus.Error, Codes.SubjectMismatch, 4);

    [TestMethod]
    public void VerifierCheckedAnotherProofFile()
        => AssertRejected(Evaluate(Bundle(raw: Raw(sha: OtherSha))), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void OtherMethodIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { Signature = "System.Int64 Invoice.Amounts::Gross(System.Int64,System.Int64)" } })),
            ResultStatus.Error, Codes.SubjectMismatch, 4);

    [TestMethod]
    public void WrongProfileIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { TargetFramework = "net10.0" } })), ResultStatus.Error, Codes.ProfileMismatch, 4);

    [TestMethod]
    public void DebugBuildIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { Configuration = "Debug" } })), ResultStatus.Error, Codes.ProfileMismatch, 4);

    [TestMethod]
    public void ChangedContractNeedsNewApproval()
        => AssertRejected(Evaluate(Bundle(), Expectations(contract: new string('c', 64))), ResultStatus.Error, Codes.ContractMismatch, 4);

    [TestMethod]
    public void DeletedContractIsItsOwnError()
    {
        var expectations = Expectations() with { ContractDigests = new Dictionary<string, string>() };
        AssertRejected(Evaluate(Bundle(), expectations), ResultStatus.Error, Codes.ContractMissing, 4);
    }

    [TestMethod]
    public void EvidenceForOtherContractVersionIsStale()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ContractSha256 = new string('d', 64) })), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void OtherProofLemmaIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ProofTheorem = "Adversarial.Statement.trueProof" })), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void OtherTheoremThanHullIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { HullTheorem = "Invoice.Outstanding.returns" })), ResultStatus.Error, Codes.StatementMismatch, 4);

    [TestMethod]
    public void TamperedRawReportIsRejected()
    {
        var bundle = Bundle();
        AssertRejected(Evaluate(bundle with { RawReportText = bundle.RawReportText + " " }), ResultStatus.Error, Codes.EvidenceTampered, 4);
    }

    [TestMethod]
    public void NormalizedFieldsMustMatchRawReport()
    {
        var failed = Raw(failureKind: "unsolved-goal");
        var forged = Bundle(raw: failed, change: e => e with { Verifier = Decision.DecodeRaw(Raw()) });
        AssertRejected(Evaluate(forged), ResultStatus.Error, Codes.EvidenceTampered, 4);
    }

    [TestMethod]
    public void MissingRawReportIsRejected()
    {
        var bundle = Bundle();
        AssertRejected(Evaluate(bundle with { RawReportText = null }), ResultStatus.Error, Codes.MissingResult, 4);
    }

    [TestMethod]
    public void UnknownReportSchemaIsRejected()
    {
        const string raw = "{\"schema\": \"selvage.lean-run/2\"}";
        AssertRejected(Evaluate(Bundle(raw: Raw(), change: e => e with { RawReportSha256 = Hashing.Sha256Hex(raw) }) with { RawReportText = raw }),
            ResultStatus.Error, Codes.ReportInvalid, 4);
    }

    [TestMethod]
    public void ForbiddenAxiomIsRejected()
        => AssertRejected(Evaluate(Bundle(raw: Raw(axioms: "propext, sorryAx"))), ResultStatus.Error, Codes.AxiomNotAllowed, 4);

    [TestMethod]
    public void OtherLeanToolchainIsRejected()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Tool = e.Tool! with { LeanToolchain = "leanprover/lean4:v4.36.0" } })), ResultStatus.Error, Codes.ToolchainMismatch, 4);

    [TestMethod]
    public void OtherProofTreeIsStale()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ProofTreeSha256 = new string('e', 64) })), ResultStatus.Error, Codes.EvidenceTampered, 4);

    [TestMethod]
    public void OpenProofIsUnknown()
    {
        var doc = Evaluate(Bundle(raw: Raw(failureKind: "unsolved-goal")));
        AssertRejected(doc, ResultStatus.Unknown, Codes.ProofOpen, 3);
        Assert.IsNull(doc.Results[0].SourceFile, "The generated proof file is no place in the source.");
        Assert.IsNull(doc.Results[0].SourceLine);
    }

    [TestMethod]
    public void ResourceLimitIsUnknown()
    {
        foreach (var kind in new[] { "resource-limit", "memory-limit" })
        {
            var doc = Evaluate(Bundle(raw: Raw(failureKind: kind)));
            AssertRejected(doc, ResultStatus.Unknown, Codes.ProofResourceLimit, 3);
            StringAssert.Contains(doc.Results[0].Reason, "A larger time budget does not help");
            Assert.AreEqual(kind == "memory-limit", doc.Results[0].Reason.Contains("memory", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void UnsupportedExtractionIsUnsupported()
        => AssertRejected(Evaluate(Bundle(change: e => e with
        {
            Verifier = null,
            RawReport = null,
            RawReportSha256 = null,
            Failure = new PipelineFailure(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The method has local variables."),
        }) with
        { RawReportText = null }), ResultStatus.Unsupported, Codes.UnsupportedExtraction, 3);

    [TestMethod]
    public void ProofOfAnotherStatementIsRejected()
    {
        const string space = "SelvageGenerated.I01";
        var raw = Report(space + ".required", 0,
            Message("information", 40, space + ".required : True"),
            Message("information", 41, $"def {space}.proofSha256 : String :=\n\"{Sha}\""),
            Message("information", 42, $"'{space}.required' does not depend on any axioms"));
        AssertRejected(Evaluate(Bundle(change: e => e with { RawReportSha256 = Hashing.Sha256Hex(raw) }) with { RawReportText = raw }),
            ResultStatus.Error, Codes.ReportInvalid, 4);
    }

    [TestMethod]
    public void ToolCrashIsAnError()
        => AssertRejected(Evaluate(Bundle(raw: Raw(failureKind: "tool-error"))), ResultStatus.Error, Codes.ToolFailure, 4);

    [TestMethod]
    public void CounterexampleRefutesEvenWithVerifiedReport()
    {
        var doc = Evaluate(Bundle(change: e => e with
        {
            Observations = new Observations { Counterexample = new Counterexample { Args = ["30", "100"], Expected = "0", Actual = "-70", Source = "catalog-example" } },
        }));
        AssertRejected(doc, ResultStatus.Refuted, Codes.ExampleViolated, 2);
        Assert.IsNotNull(doc.Results[0].Counterexample);
    }

    // issue 293
    [TestMethod]
    public void CallDiagnosticsKeepTheInvocationAndDistinguishOpenFromRefuted()
    {
        var site = new SourcePlace("Rates.cs", 16, 23, "Percent");
        var raw = Raw(failureKind: "unsolved-goal");
        var failure = new PipelineFailure(ResultStatus.Unknown, Codes.CallOpen, "Percent remains open.") { CallSite = site };
        var open = Bundle(raw: raw, change: e => e with { Failure = failure });
        var unresolved = Evaluate(open);
        AssertRejected(unresolved, ResultStatus.Unknown, Codes.CallOpen, 3);
        Assert.AreEqual(site, unresolved.Results.Single().CallSite);
        Assert.IsNull(unresolved.Results.Single().Counterexample);

        var violation = new Counterexample
        {
            Args = ["101"], Actual = "101", Source = "call-precondition",
            FailedPrecondition = "Percent (Spec.Requires(x <= 100))", Leaves = site,
        };
        var refuted = Evaluate(Bundle(raw: raw, change: e => e with { Observations = new Observations { Counterexample = violation } }));
        AssertRejected(refuted, ResultStatus.Refuted, Codes.CallRefuted, 2);
        Assert.AreEqual(site, refuted.Results.Single().CallSite);
        StringAssert.Contains(refuted.Results.Single().Reason, "101");
        StringAssert.Contains(refuted.Results.Single().Reason, "Percent");

        var ordinary = Evaluate(Bundle(raw: raw));
        AssertRejected(ordinary, ResultStatus.Unknown, Codes.ProofOpen, 3);
        Assert.IsNull(ordinary.Results.Single().CallSite);
        var proven = Evaluate(Bundle());
        Assert.IsTrue(proven.Released);
        Assert.IsNull(proven.Results.Single().CallSite);
    }

    [TestMethod]
    public void CounterexampleOutranksAnOpenProof()
    {
        var open = WithoutReport(new PipelineFailure(ResultStatus.Unknown, Codes.ProofOpen, "open"));
        var counterexample = new Counterexample { Args = ["1", "0"], Actual = "1", Source = "boundary-search" };
        EvidenceBundle With(Observations observations) => open with { Evidence = open.Evidence with { Observations = observations } };

        AssertRejected(Evaluate(With(new Observations { CandidatesTried = 5, InDomain = 5, Counterexample = counterexample })), ResultStatus.Refuted, Codes.Refuted, 2);
        AssertRejected(Evaluate(With(new Observations { CandidatesTried = 5, InDomain = 5 })), ResultStatus.Unknown, Codes.ProofOpen, 3);
        AssertRejected(Evaluate(With(new Observations())), ResultStatus.Unknown, Codes.ProofOpen, 3);
    }

    [TestMethod]
    public void ObservationsAloneNeverProve()
    {
        var doc = Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null }) with { RawReportText = null });
        AssertRejected(doc, ResultStatus.Error, Codes.MissingResult, 4);
    }

    [TestMethod]
    public void UnsatisfiablePreconditionFailsAcceptance()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Observations = new Observations { CandidatesTried = 100, InDomain = 0, ExamplesConfirmed = 0 } })),
            ResultStatus.Error, Codes.EmptyDomain, 4);

    [TestMethod]
    public void PreconditionWithoutAProofThatItCanBeMetFailsAcceptance()
    {
        // An input was tried, but the proof file does not say that there is one.
        AssertRejected(Evaluate(Bundle(raw: Raw(satisfiable: false))), ResultStatus.Error, Codes.EmptyDomain, 4);
        AssertRejected(Evaluate(Bundle(change: e => e with { Verifier = e.Verifier! with { Satisfiable = false } })), ResultStatus.Error, Codes.EvidenceTampered, 4);
    }

    [TestMethod]
    public void HandwrittenProofFilesBlockTheRelease()
        => AssertRejected(Evaluate(Bundle(change: e => e with { ApplicationProofFiles = 1 })), ResultStatus.Error, Codes.ProofPolicy, 4);

    [TestMethod]
    public void ProvenResultCarriesTheFactsOfTheProof()
    {
        var doc = Evaluate(Bundle(change: e => e with { Run = "r1" }));
        var rule = doc.Results.Single(r => r.Status == ResultStatus.Proven);
        Assert.AreEqual(ResultDocument.SchemaId, doc.Schema);
        Assert.AreEqual("SelvageGenerated", rule.ProofSource);
        Assert.AreEqual("program", rule.Strategy);
        Assert.AreEqual(0, rule.OpenGoals);
        Assert.IsTrue(rule.KernelChecked == true && rule.GoalMatched == true && rule.FreshProof == true);
    }

    private static EvidenceBundle WithoutReport(PipelineFailure failure)
        => Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = failure }) with { RawReportText = null };

    [TestMethod]
    [DataRow(ResultStatus.Proven, "SEL0000", "done", DisplayName = "success as a failure")]
    [DataRow(ResultStatus.Refuted, "SEL2001", "refuted", DisplayName = "refuted without a counterexample")]
    [DataRow((ResultStatus)99, "SEL4010", "crash", DisplayName = "undefined status")]
    [DataRow(ResultStatus.Unknown, "", "open", DisplayName = "no code")]
    [DataRow(ResultStatus.Unknown, "SEL3001", null, DisplayName = "no message")]
    public void ContradictoryOrIncompleteFailureIsNeverAVerdict(ResultStatus status, string code, string? message)
    {
        AssertRejected(Evaluate(WithoutReport(new PipelineFailure(status, code, message!))), ResultStatus.Error, Codes.ReportInvalid, 4);
        AssertRejected(Evaluate(Bundle(change: e => e with { Failure = new PipelineFailure(status, code, message!) })), ResultStatus.Error, Codes.ReportInvalid, 4);
    }

    // issue 214
    [TestMethod]
    public void CauseOfAnOpenRuleFollowsFromItsEvidence()
    {
        static OpenCause? Cause(EvidenceBundle bundle) => Evaluate(bundle).Results.Single(r => r.Rule == "I01").Cause;
        static OpenCause? Parts(OpenParts? open) => Cause(Bundle(raw: Raw(failureKind: "unsolved-goal"), change: e => e with { Open = open }));
        static OpenCause? Failed(ResultStatus status, bool generated, string kind = "contract") => Cause(Bundle(change: e => e with
        {
            Verifier = null,
            RawReport = null,
            RawReportSha256 = null,
            HullSha256 = generated ? e.HullSha256 : null,
            StatementKind = kind,
            Failure = new PipelineFailure(status, status == ResultStatus.Unknown ? Codes.ProofOpen : Codes.ToolFailure, "why"),
        }) with
        { RawReportText = null });
        var clause = new OpenClause(new SourcePlace("A.cs", 1, 2, "r > 0"), null);

        Assert.AreEqual(OpenCause.Loop, Parts(new OpenParts(true, [clause]) { Loops = true }));
        Assert.AreEqual(OpenCause.Return, Parts(new OpenParts(true, [clause])));
        Assert.AreEqual(OpenCause.Clause, Parts(new OpenParts(false, [clause]) { Loops = true }), "The loops are shown, the clause is not.");
        Assert.IsNull(Parts(new OpenParts(false, [])));
        // issue 215: no clause of a loop can help the code before it.
        OpenParts Of(LoopPart part) => new(true, []) { Loops = true, OpenLoops = [new OpenLoop(clause.Place, part, null)] };
        Assert.AreEqual(OpenCause.Return, Parts(Of(LoopPart.Before)));
        Assert.AreEqual(OpenCause.Loop, Parts(Of(LoopPart.Start)));
        Assert.AreEqual(OpenCause.Loop, Parts(Of(LoopPart.Body)));
        Assert.IsNull(Parts(null));
        Assert.AreEqual(OpenCause.Size, Cause(Bundle(raw: Raw(failureKind: "resource-limit"))));
        Assert.AreEqual(OpenCause.Size, Cause(Bundle(raw: Raw(failureKind: "memory-limit"))));
        Assert.AreEqual(OpenCause.Budget, Failed(ResultStatus.Unknown, true));
        Assert.AreEqual(OpenCause.Uncovered, Failed(ResultStatus.Unknown, false));
        Assert.IsNull(Failed(ResultStatus.Unknown, false, "named"), "A rule that names a statement has nothing to take out of the method.");
        Assert.IsNull(Failed(ResultStatus.Error, true));
        Assert.IsNull(Cause(Bundle()));
    }

    [TestMethod]
    public void OpenFailureNextToASuccessfulReportIsAContradiction()
    {
        var failure = new PipelineFailure(ResultStatus.Unknown, Codes.ProofOpen, "open");
        AssertRejected(Evaluate(WithoutReport(failure)), ResultStatus.Unknown, Codes.ProofOpen, 3);
        AssertRejected(Evaluate(Bundle(change: e => e with { Failure = failure })), ResultStatus.Error, Codes.EvidenceTampered, 4);
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("""{ "code": "SEL3001", "message": "open" }""")]
    [DataRow("""{ "status": "Unknown", "message": "open" }""")]
    [DataRow("""{ "status": "Unknown", "code": "SEL3001" }""")]
    public void FailureRecordWithoutOneOfItsFieldsIsNotReadable(string json)
        => Assert.ThrowsExactly<System.Text.Json.JsonException>(() => EvidenceJson.Read<PipelineFailure>(json));

    [TestMethod]
    [DataRow("I01", "I02")]
    [DataRow("I02", "I01")]
    public void ReportOfAnotherMethodOfTheSameAssemblyIsRejected(string rule, string other)
    {
        // Everything inside the evidence fits together; only the independently derived theorem does not.
        var swapped = Bundle(rule, Raw(other), e => e with { HullTheorem = $"SelvageGenerated.{other}.required" });
        var expectations = Expectations(ids: ["I01", "I02"]);
        AssertRejected(Evaluate(swapped, expectations, Catalog(rule)), ResultStatus.Error, Codes.StatementMismatch, 4);
        Assert.IsTrue(Evaluate(Bundle(rule), expectations, Catalog(rule)).Released, "The own report of the rule passes.");
    }

    [TestMethod]
    public void ProofFileThatIsNotTheExpectedOneIsRejected()
    {
        // For example the proof of an earlier contract about the same method bytes.
        AssertRejected(Evaluate(Bundle(change: e => e with { HullSha256 = new string('f', 64) })), ResultStatus.Error, Codes.StatementMismatch, 4);
        AssertRejected(Evaluate(Bundle(change: e => e with { HullSha256 = null })), ResultStatus.Error, Codes.StatementMismatch, 4);
        AssertRejected(Evaluate(Bundle(), Expectations() with { ExpectedProofs = new Dictionary<string, ExpectedProof>() }), ResultStatus.Error, Codes.StatementMismatch, 4);
    }

    [TestMethod]
    public void EveryStatementAboutTheOriginOfTheProofIsRequired()
    {
        Func<JobEvidence, JobEvidence>[] gaps =
        [
            e => e with { ProofSource = null }, e => e with { ProofSource = "Handwritten" }, e => e with { Strategy = null }, e => e with { Strategy = "other" },
            e => e with { StrategySha256 = null }, e => e with { ApplicationProofFiles = null }, e => e with { FreshProof = null }, e => e with { FreshProof = false },
            e => e with { Run = null }, e => e with { ProvenIn = "r-1" }, e => e with { FreshProof = false, ProvenIn = "", ProvenFor = OtherSha },
            e => e with { FreshProof = null, ProvenIn = "r-1", ProvenFor = OtherSha }, e => e with { ProvenFor = OtherSha }, e => e with { ProvenIn = "r-1", ProvenFor = OtherSha },
            e => e with { FreshProof = false, ProvenIn = "r-1" }, e => e with { FreshProof = false, ProvenFor = OtherSha }, e => e with { FreshProof = false, ProvenIn = "r-1", ProvenFor = "" },
        ];
        foreach (var gap in gaps)
        {
            AssertRejected(Evaluate(Bundle(change: gap)), ResultStatus.Error, Codes.EvidenceTampered, 4);
        }
    }

    [TestMethod]
    public void OnlyTheCurrentIndexCanKeepAProof()
    {
        var old = Bundle(change: e => e with { FreshProof = false, ProvenIn = "r-1", ProvenFor = OtherSha });
        AssertRejected(Evaluate(old), ResultStatus.Error, Codes.EvidenceTampered, 4);
        var listed = Bundle(change: e => e with
        {
            FreshProof = false,
            ProvenIn = ProofIndex.FileName,
            Verifier = null,
            RawReport = null,
            RawReportSha256 = null,
            ProofTreeSha256 = null,
        }) with
        { RawReportText = null };
        var proof = Expectations().ExpectedProofs["I01"] with { Listed = true };
        var current = Expectations() with
        {
            SelvageVersion = "0.1.0",
            ExpectedProofs = new Dictionary<string, ExpectedProof> { ["I01"] = proof },
        };
        AssertRejected(Evaluate(listed, current with { SelvageVersion = "next" }), ResultStatus.Error, Codes.StatementMismatch, 4);
        AssertRejected(Evaluate(listed, Expectations() with { SelvageVersion = "0.1.0" }), ResultStatus.Error, Codes.StatementMismatch, 4);
        AssertRejected(Evaluate(listed with { RawReportText = Raw("I01") }, current), ResultStatus.Error, Codes.EvidenceTampered, 4);
        // issue 265: it used no proof directory, and none has to be there.
        AssertRejected(Evaluate(listed with { Evidence = listed.Evidence with { ProofTreeSha256 = Sha } }, current), ResultStatus.Error, Codes.EvidenceTampered, 4);
        Assert.IsTrue(Evaluate(listed, current with { ProofTreeSha256 = Sha }).Released);
        AssertRejected(Evaluate(listed, current with { SecondKernel = true }), ResultStatus.Error, Codes.SecondKernel, 4);
        AssertRejected(Evaluate(listed with { Evidence = listed.Evidence with { Definitions = new() } }, current), ResultStatus.Error, Codes.EvidenceTampered, 4);
        var doc = Evaluate(listed, current);
        Assert.IsTrue(doc.Released);
        Assert.IsFalse(doc.Results[0].FreshProof);
        Assert.AreEqual(ProofIndex.FileName, doc.Results[0].ProvenIn);
        Assert.AreEqual(proof.Statement, doc.Results[0].Statement);
        Assert.IsNull(doc.Results[0].ProvenFor);
        Assert.IsNull(doc.Results[0].Axioms);
        Assert.IsNull(EvidenceJson.Read<ResultDocument>(EvidenceJson.Write(doc)).Results[0].Axioms);
        Assert.IsNull(Evaluate(Bundle()).Results[0].ProvenIn);
        Assert.IsNull(Evaluate(Bundle()).Results[0].ProvenFor);
    }

    // issue 200
    [TestMethod]
    public void ProofCarriedOverToOtherTokensNeedsTheListedProgramAndTheReportAboutItsOwnFile()
    {
        const string space = "SelvageGenerated.I01", theorem = space + ".carried";
        var (whole, portable, file) = (new string('a', 64), new string('c', 64), new string('d', 64));
        static string Statement(string to) => $"{theorem} : {space}.Portable.contract.Obligation {space}.Portable.Extracted.body →\n  {space}.contract.Obligation {to}.Extracted.body";
        static string Carried(string statement, string axioms = "propext") => Report(theorem, 0, Message("information", 40, statement), Message("information", 41, $"def {space}.proofSha256 : String :=\n\"{Sha}\""),
            Message("information", 42, $"'{theorem}' depends on axioms: [{axioms}]"), Message("information", 43, $"{space}.satisfiable : {space}.contract.Satisfiable {space}.Extracted.body"), Message("information", 44, $"'{space}.satisfiable' does not depend on any axioms"));
        EvidenceBundle Evidence(Func<JobEvidence, JobEvidence>? change = null, string axioms = "propext") => Bundle(raw: Carried(Statement(space), axioms), change: e =>
        {
            var carried = e with { HullTheorem = space + ".required", FreshProof = false, ProvenIn = ProofIndex.FileName, PortableSha256 = portable, CarriedSha256 = file };
            return change is null ? carried : change(carried);
        });
        ReleaseExpectations Expected(Func<ExpectedProof, ExpectedProof>? change = null, bool listed = true)
        {
            var proof = new ExpectedProof(space + ".required", whole, OtherSha) { PortableSha256 = portable, Carried = new ExpectedProof(theorem, file, Sha) { Carries = true, Listed = listed } };
            return Expectations() with { SelvageVersion = "0.1.0", ExpectedProofs = new Dictionary<string, ExpectedProof> { ["I01"] = change is null ? proof : change(proof) } };
        }

        var doc = Evaluate(Evidence(), Expected());
        Assert.IsTrue(doc.Released, doc.Results[0].Reason);
        Assert.AreEqual((false, ProofIndex.FileName, space + ".required", null), (doc.Results[0].FreshProof, doc.Results[0].ProvenIn, doc.Results[0].Theorem, doc.Results[0].Axioms));
        Assert.AreEqual($"{space}.required : {space}.contract.Obligation {space}.Extracted.body", doc.Results[0].Statement);

        void Refused(string code, EvidenceBundle evidence, ReleaseExpectations expectations) => AssertRejected(Evaluate(evidence, expectations), ResultStatus.Error, code, 4);
        Refused(Codes.StatementMismatch, Evidence(), Expected(listed: false));
        Refused(Codes.StatementMismatch, Evidence(), Expected(p => p with { Carried = null }));
        Refused(Codes.StatementMismatch, Evidence(), Expected() with { SelvageVersion = "next" });
        Refused(Codes.StatementMismatch, Evidence(e => e with { PortableSha256 = OtherSha }), Expected());
        Refused(Codes.StatementMismatch, Evidence(e => e with { CarriedSha256 = OtherSha }), Expected());
        Refused(Codes.StatementMismatch, Evidence(), Expected(p => p with { Carried = p.Carried! with { Theorem = space + ".required" } }));
        Refused(Codes.StatementMismatch, Evidence(), Expected(p => p with { Carried = p.Carried! with { Throws = true } }));
        Refused(Codes.StatementMismatch, Evidence(), Expected(p => p with { Carried = p.Carried! with { ProofSha256 = OtherSha } }));
        Refused(Codes.EvidenceTampered, Evidence(e => e with { FreshProof = true }), Expected());
        Refused(Codes.EvidenceTampered, Evidence(e => e with { ProvenIn = "elsewhere" }), Expected());
        Refused(Codes.EvidenceTampered, Evidence(e => e with { SecondKernel = new() }), Expected());
        Refused(Codes.EvidenceTampered, Evidence(e => e with { Definitions = new() }), Expected());
        Refused(Codes.AxiomNotAllowed, Evidence(axioms: "sorryAx"), Expected());
        Refused(Codes.SecondKernel, Evidence(), Expected() with { SecondKernel = true });
        Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(Carried(Statement(space + ".Portable"))), "It says nothing about the DLL.");
        Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(Carried($"{theorem} : {space}.contract.Obligation {space}.Extracted.body")));
    }

    /// <summary>A proof of the local store (issue 378) counts for the optimised form of a build alone, and its report is judged like that of a fresh one.</summary>
    [TestMethod]
    public void AProofOfTheLocalStoreCountsOnlyWhereItIsAllowed()
    {
        static JobEvidence Stored(JobEvidence e) => e with { FreshProof = false, ProvenIn = JobEvidence.LocalStore, ProvenFor = OtherSha };
        var allowed = Expectations() with { LocalProofs = true, SelvageVersion = "0.1.0" };
        var kept = Evaluate(Bundle(change: Stored), allowed);
        Assert.IsTrue(kept.Released, kept.Results[0].Reason);
        Assert.AreEqual((JobEvidence.LocalStore, OtherSha, false), (kept.Results[0].ProvenIn, kept.Results[0].ProvenFor, kept.Results[0].FreshProof));

        AssertRejected(Evaluate(Bundle(change: Stored), allowed with { LocalProofs = false }), ResultStatus.Error, Codes.EvidenceTampered, 4);
        AssertRejected(Evaluate(Bundle(change: Stored), allowed with { SelvageVersion = "next" }), ResultStatus.Error, Codes.EvidenceTampered, 4);
        AssertRejected(Evaluate(Bundle(change: Stored), allowed with { SecondKernel = true }), ResultStatus.Error, Codes.SecondKernel, 4);
        foreach (var gap in new Func<JobEvidence, JobEvidence>[] { e => Stored(e) with { FreshProof = true }, e => Stored(e) with { FreshProof = null }, e => Stored(e) with { ProvenFor = null }, e => Stored(e) with { ProvenIn = "store" } })
        {
            AssertRejected(Evaluate(Bundle(change: gap), allowed), ResultStatus.Error, Codes.EvidenceTampered, 4);
        }

        // Everything that a fresh proof has to show.
        AssertRejected(Evaluate(Bundle(change: Stored) with { RawReportText = null }, allowed), ResultStatus.Error, Codes.MissingResult, 4);
        AssertRejected(Evaluate(Bundle(raw: Raw("I02"), change: Stored), allowed), ResultStatus.Error, Codes.StatementMismatch, 4);
        AssertRejected(Evaluate(Bundle(change: e => Stored(e) with { HullSha256 = new string('f', 64) }), allowed), ResultStatus.Error, Codes.StatementMismatch, 4);
    }

    /// <summary>The time in the result is that of the run that proved the rule, so a rejected rule has to name that run too (issue 192).</summary>
    [TestMethod]
    public void RejectedRuleWithAProofOfAnEarlierRunStillNamesThatRun()
    {
        var kept = Evaluate(Bundle(change: e => e with { FreshProof = false, ProvenIn = "r-1", ProvenFor = OtherSha, DurationMs = 42, Strategy = null }));
        Assert.IsFalse(kept.Released);
        Assert.AreEqual(("r-1", OtherSha, 42L), (kept.Results[0].ProvenIn, kept.Results[0].ProvenFor, kept.Results[0].DurationMs));

        var fresh = Evaluate(Bundle(change: e => e with { DurationMs = 43, Strategy = null }));
        Assert.IsFalse(fresh.Released);
        Assert.AreEqual((null, null, 43L), (fresh.Results[0].ProvenIn, fresh.Results[0].ProvenFor, fresh.Results[0].DurationMs));
    }

    [TestMethod]
    public void EnumOfAnotherDllBindsTheProofToTheBytesOfThatDll()
    {
        EvidenceBundle With(string? digest) => Bundle(change: e => e with
        {
            Subject = e.Subject! with { References = digest is null ? [] : new(StringComparer.Ordinal) { ["Domain.dll"] = digest } },
        });
        var proof = Expectations().ExpectedProofs["I01"] with { References = new Dictionary<string, string> { ["Domain.dll"] = "aa" } };
        var expectations = Expectations() with { ExpectedProofs = new Dictionary<string, ExpectedProof> { ["I01"] = proof } };

        Assert.IsTrue(Evaluate(With("aa"), expectations).Released);
        foreach (var other in new[] { "bb", null })
        {
            var doc = Evaluate(With(other), expectations);
            AssertRejected(doc, ResultStatus.Error, Codes.SubjectMismatch, 4);
            StringAssert.Contains(doc.Results[0].Reason, "an enum of Domain.dll");
        }

        Assert.IsTrue(Evaluate(With("bb")).Released, "A DLL the statement does not speak about may change.");
    }

    [TestMethod]
    public void ErrorInADeclaredInputRefusesTheReleaseOfProvenRules()
    {
        var doc = Evaluate(Bundle(), Expectations() with { InputProblems = ["SEL4002: The delivery DLL 'x.dll' was not found."] });
        Assert.AreEqual(ResultStatus.Proven, doc.Results[0].Status);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        CollectionAssert.AreEqual(new[] { "SEL4002: The delivery DLL 'x.dll' was not found." }, doc.Problems);
        StringAssert.Contains(Selvage.Reporting.Reports.Console(doc), "  Error: SEL4002: The delivery DLL");
        StringAssert.Contains(Selvage.Reporting.Reports.Markdown(doc), "**Error:** SEL4002: The delivery DLL");
        var run = JsonNode.Parse(Selvage.Reporting.Reports.Sarif(doc, "1"))!["runs"]![0]!;
        Assert.AreEqual("SEL4002", run["results"]![0]!["ruleId"]!.GetValue<string>());
        Assert.AreEqual("SEL4002", run["tool"]!["driver"]!["rules"]![0]!["id"]!.GetValue<string>());
    }

    [TestMethod]
    public void ExampleConflictIsAnError()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Observations = new Observations { ExampleConflict = "Business case contradicts the precondition." } })),
            ResultStatus.Error, Codes.WitnessMissing, 4);

    [TestMethod]
    public void PipelineTimeoutIsUnknown()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "time") }) with { RawReportText = null }),
            ResultStatus.Unknown, Codes.Timeout, 3);

    [TestMethod]
    public void DivergenceOfTheRuntimeIsAnError()
        => AssertRejected(Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = new PipelineFailure(ResultStatus.Error, Codes.RuntimeDiverges, "differs") }) with { RawReportText = null }),
            ResultStatus.Error, Codes.RuntimeDiverges, 4);

    [TestMethod]
    public void RequiredLevelAboveProvenLevelIsRejected()
    {
        var catalog = Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Level = EvidenceLevel.CilRefinement };
        AssertRejected(Evaluate(Bundle(), catalog: catalog), ResultStatus.Error, Codes.LevelInsufficient, 4);
    }

    [TestMethod]
    public void ExitCodePriorityIsFourThenTwoThenThree()
    {
        Assert.AreEqual(0, ExitCodes.From([ResultStatus.Proven, ResultStatus.Proven]));
        Assert.AreEqual(3, ExitCodes.From([ResultStatus.Proven, ResultStatus.Unknown]));
        Assert.AreEqual(3, ExitCodes.From([ResultStatus.Unsupported]));
        Assert.AreEqual(2, ExitCodes.From([ResultStatus.Unknown, ResultStatus.Refuted, ResultStatus.Unsupported]));
        Assert.AreEqual(4, ExitCodes.From([ResultStatus.Refuted, ResultStatus.Error, ResultStatus.Unknown]));
        Assert.AreEqual(0, ExitCodes.From([]));
    }

    /// <summary>I01 to I03 start from the rule of a class that I01 and I02 have to keep; I04 has nothing to do with it.</summary>
    // issue 354
    [TestMethod]
    [DataRow("", "Proven Proven Proven Proven", DisplayName = "all keep it")]
    [DataRow("I02", "Unknown Open Unknown Proven", DisplayName = "one is open")]
    [DataRow("I03", "Proven Proven Open Proven", DisplayName = "one that only relies on it is open")]
    [DataRow("I04", "Proven Proven Proven Open", DisplayName = "one of another class is open")]
    [DataRow("-I02", "Unknown Error Unknown Proven", DisplayName = "one has no result")]
    public void WhatStartsFromTheRuleOfAClassHoldsOnlyIfAllKeepIt(string broken, string expected)
    {
        string[] ids = ["I01", "I02", "I03", "I04"];
        var bundles = ids.Where(i => "-" + i != broken).Select(i => Bundle(i, Raw(i, failureKind: i == broken ? "unsolved-goal" : null))).ToList();
        IReadOnlyList<string> keepers = ["I01", "I02"];
        var doc = ReleaseEvaluator.Evaluate(Catalog(ids), "p", Expectations(ids: ids) with { RestsOn = new Dictionary<string, IReadOnlyList<string>> { ["I01"] = keepers, ["I02"] = keepers, ["I03"] = keepers } }, bundles, Decision.DecodeRaw);
        Assert.AreEqual(expected, string.Join(' ', doc.Results.Select(r => r.Code == Codes.ProofOpen ? "Open" : r.Status.ToString())), string.Join('\n', doc.Results.Select(r => r.Reason)));
        Assert.AreEqual(broken == "", doc.Released);
        foreach (var result in doc.Results.Where(r => expected.StartsWith("Unknown", StringComparison.Ordinal) && r.Rule is "I01" or "I03" && r.Code != Codes.ProofOpen && r.Status != ResultStatus.Proven))
        {
            Assert.AreEqual((Codes.ClassRuleOpen, EvidenceLevel.None), (result.Code, result.Level));
            StringAssert.Contains(result.Reason, $"'{Signature}' is not proven to keep it");
            Assert.AreEqual("", Reports.NextStep(result));
        }
    }

    /// <summary>What the DLL does with the fields is no question of the automation, so no such step is named.</summary>
    // issue 354
    [TestMethod]
    public void AClassWhoseFieldsOthersWriteIsOpenWithoutAStepOfTheAutomation()
    {
        var doc = Evaluate(Bundle(change: e => e with { Failure = new PipelineFailure(ResultStatus.Unknown, Codes.ClassRuleOpen, "written elsewhere"), Verifier = null, RawReport = null, RawReportSha256 = null, HullSha256 = null, HullTheorem = null }));
        AssertRejected(doc, ResultStatus.Unknown, Codes.ClassRuleOpen, ExitCodes.Open);
        Assert.IsNull(doc.Results[0].Cause);
    }
}
