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

    /// <summary>Evidence whose proof selvage.proofs.json keeps: no report of Lean, and nothing that only a run of Lean leaves behind.</summary>
    internal static EvidenceBundle Kept(Func<JobEvidence, JobEvidence>? change = null) => Bundle(change: e =>
    {
        var kept = e with { FreshProof = false, ProvenIn = ProofIndex.FileName, Verifier = null, RawReport = null, RawReportSha256 = null, ProofTreeSha256 = null };
        return change is null ? kept : change(kept);
    }) with
    { RawReportText = null };

    /// <summary>A build of the same version of Selvage, for which the file has the generated proof.</summary>
    internal static ReleaseExpectations KeptExpectations()
    {
        var expected = Expectations();
        return expected with { SelvageVersion = "0.1.0", ExpectedProofs = new Dictionary<string, ExpectedProof> { ["I01"] = expected.ExpectedProofs["I01"] with { Listed = true } } };
    }

    /// <summary>Evidence whose proof is kept for other tokens (issue 200). Its report is about the file that carries it over.</summary>
    internal static EvidenceBundle CarriedOver(Func<JobEvidence, JobEvidence>? change = null, string axioms = "propext")
        => Bundle(raw: CarriedReport(CarriedStatement("SelvageGenerated.I01"), axioms), change: e =>
        {
            var carried = e with { FreshProof = false, ProvenIn = ProofIndex.FileName, PortableSha256 = new string('c', 64), CarriedSha256 = new string('d', 64) };
            return change is null ? carried : change(carried);
        });

    internal static ReleaseExpectations CarriedExpectations(Func<ExpectedProof, ExpectedProof>? change = null, bool listed = true)
    {
        const string space = "SelvageGenerated.I01";
        var proof = new ExpectedProof(space + ".required", new string('a', 64), OtherSha) { PortableSha256 = new string('c', 64), Carried = new ExpectedProof(space + ".carried", new string('d', 64), Sha) { Carries = true, Listed = listed } };
        return Expectations() with { SelvageVersion = "0.1.0", ExpectedProofs = new Dictionary<string, ExpectedProof> { ["I01"] = change is null ? proof : change(proof) } };
    }

    internal static string CarriedStatement(string to)
    {
        const string space = "SelvageGenerated.I01";
        return $"{space}.carried : {space}.Portable.contract.Obligation {space}.Portable.Extracted.body →\n  {space}.contract.Obligation {to}.Extracted.body";
    }

    internal static string CarriedReport(string statement, string axioms = "propext")
    {
        const string space = "SelvageGenerated.I01", theorem = space + ".carried";
        return Report(theorem, 0, Message("information", 40, statement), Message("information", 41, $"def {space}.proofSha256 : String :=\n\"{Sha}\""),
            Message("information", 42, $"'{theorem}' depends on axioms: [{axioms}]"), Message("information", 43, $"{space}.satisfiable : {space}.contract.Satisfiable {space}.Extracted.body"), Message("information", 44, $"'{space}.satisfiable' does not depend on any axioms"));
    }

    private static ResultDocument Evaluate(EvidenceBundle bundle, ReleaseExpectations? expectations = null, Catalog? catalog = null)
        => ReleaseEvaluator.Evaluate(catalog ?? Catalog("I01"), "p", expectations ?? Expectations(), [bundle], Decision.DecodeRaw);

    /// <summary>One refusal for its own reason. Several checks answer with the same code, so the code alone does not tell which of them refused.</summary>
    /// <param name="reason">The part of the message that only this check writes.</param>
    internal static RuleResult Rejected(ResultDocument doc, ResultStatus status, string code, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var result = doc.Results.Single();
        Assert.AreEqual((status, code), (result.Status, result.Code), result.Reason);
        Assert.Contains(reason, result.Reason);
        Assert.AreEqual(EvidenceLevel.None, result.Level);
        Assert.AreEqual(ExitCodes.From([status]), doc.ExitCode);
        Assert.IsFalse(doc.Released);
        Assert.IsNull(result.KernelChecked);
        Assert.IsNull(result.GoalMatched);
        return result;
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
        Rejected(doc, ResultStatus.Error, Codes.NativeCode, "The delivered DLL contains native code");

        // A published DLL has other bytes as well. The native code is the cause to name.
        var published = Evaluate(Bundle(), Expectations(delivered: new string('9', 64)) with { NativeCode = new HashSet<string> { "Invoice" } });
        Rejected(published, ResultStatus.Error, Codes.NativeCode, "The delivered DLL contains native code");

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

        Rejected(Evaluate(Bundle(), demanded), ResultStatus.Error, Codes.DefinitionsDiffer, "were not compared with those of this version of Selvage");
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
            Rejected(Evaluate(With(refused)), ResultStatus.Error, Codes.DefinitionsDiffer, says);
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

        Rejected(Evaluate(said), ResultStatus.Error, Codes.StatementMismatch, "does not agree with the required proof file on whether the rule holds");
        Rejected(Evaluate(Bundle(), Expected(p => p with { Independent = true })), ResultStatus.Error, Codes.StatementMismatch, "does not agree with the required proof file on whether the rule holds");
        Rejected(Evaluate(Bundle(change: e => e with { Verifier = e.Verifier! with { Independent = true } })), ResultStatus.Error, Codes.EvidenceTampered, "Normalized fields and original report do not match.");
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

        Rejected(Evaluate(Bundle(), demanded), ResultStatus.Error, Codes.SecondKernel, "was not checked by the second kernel");
        const string statement = "its answer does not name the required statement in this proof file", more = "it names something other than the allowed axioms: ";
        foreach (var (refused, says) in new[]
        {
            (WithKernel("panicked", 101), "it ended with code 101: panicked"), (WithKernel(KernelAnswer, 1), "it ended with code 1: "), (WithKernel(""), statement),
            (WithKernel(KernelAnswer.Replace("I01.contract", "I02.contract")), statement), (WithKernel(KernelAnswer.Replace("Contract.Obligation", "Trivial")), statement),
            (WithKernel(KernelAnswer.Replace("Contract.Satisfiable", "Trivial")), statement), (WithKernel(KernelAnswer.Replace(Sha, new string('0', 64))), statement),
            (WithKernel(KernelAnswer + "axiom sorryAx.{u} (a : Sort u) : a\n\n"), more + "axiom sorryAx"), (WithKernel(KernelAnswer + "axiom propextra : False\n\n"), more + "axiom propextra"),
        })
        {
            // It counts also where nobody asked for it.
            Rejected(Evaluate(refused), ResultStatus.Error, Codes.SecondKernel, says);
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
            Rejected(result, ResultStatus.Error, code, says);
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
            Rejected(Evaluate(Bundle(), demanded), ResultStatus.Error, Codes.NotApproved, "this contract is not in the approved set");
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
        Rejected(With(null), ResultStatus.Error, Codes.ToolchainMismatch, "with .NET SDK (not recorded); the toolchain lock pins 11.0.100 (rollForward patch).");
        Rejected(With("11.0.200"), ResultStatus.Error, Codes.ToolchainMismatch, "with .NET SDK 11.0.200; the toolchain lock pins 11.0.100");
        Rejected(With("10.0.405"), ResultStatus.Error, Codes.ToolchainMismatch, "with .NET SDK 10.0.405; the toolchain lock pins 11.0.100");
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
        Assert.AreEqual((ResultStatus.Error, Codes.MissingResult, "There is no result for this required rule."), (doc.Results[1].Status, doc.Results[1].Code, doc.Results[1].Reason));
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
    }

    [TestMethod]
    public void DuplicateResultIsAmbiguous()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01"), "p", Expectations(), [Bundle(), Bundle()], Decision.DecodeRaw);
        Rejected(doc, ResultStatus.Error, Codes.MissingResult, "There are 2 results for this required rule");
    }

    [TestMethod]
    public void EmptyRequiredSetIsNeverARelease()
    {
        var doc = ReleaseEvaluator.Evaluate(Catalog("I01"), "other", Expectations(), [Bundle()], Decision.DecodeRaw);
        Assert.AreEqual(ExitCodes.TechnicalError, doc.ExitCode);
        Assert.IsFalse(doc.Released);
        Assert.AreEqual(0, doc.Results.Count);
        Assert.Contains("The required set for profile 'other' is empty. An empty check is not a release.", string.Join('\n', doc.Problems));
    }

    [TestMethod]
    public void OtherDeliveredBytesAreRejected()
        => Rejected(Evaluate(Bundle(), Expectations(delivered: OtherSha)), ResultStatus.Error, Codes.SubjectMismatch, "The identity of the delivered DLL differs");

    [TestMethod]
    public void VerifierCheckedAnotherProofFile()
        => Rejected(Evaluate(Bundle(raw: Raw(sha: OtherSha))), ResultStatus.Error, Codes.StatementMismatch, "is about another proof file than the one");

    [TestMethod]
    public void OtherMethodIsRejected()
        => Rejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { Signature = "System.Int64 Invoice.Amounts::Gross(System.Int64,System.Int64)" } })),
            ResultStatus.Error, Codes.SubjectMismatch, "concerns a different method than the one fixed in the catalog");

    [TestMethod]
    public void WrongProfileIsRejected()
        => Rejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { TargetFramework = "net10.0" } })), ResultStatus.Error, Codes.ProfileMismatch, "The artifact is net10.0/Release, the profile requires net11.0/Release.");

    [TestMethod]
    public void DebugBuildIsRejected()
        => Rejected(Evaluate(Bundle(change: e => e with { Subject = e.Subject! with { Configuration = "Debug" } })), ResultStatus.Error, Codes.ProfileMismatch, "The artifact is net11.0/Debug, the profile requires net11.0/Release.");

    [TestMethod]
    public void ChangedContractNeedsNewApproval()
        => Rejected(Evaluate(Bundle(), Expectations(contract: new string('c', 64))), ResultStatus.Error, Codes.ContractMismatch, "differs from the approved version in the catalog");

    [TestMethod]
    public void DeletedContractIsItsOwnError()
    {
        var expectations = Expectations() with { ContractDigests = new Dictionary<string, string>() };
        Rejected(Evaluate(Bundle(), expectations), ResultStatus.Error, Codes.ContractMissing, "The contract project does not contain this rule.");
    }

    [TestMethod]
    public void EvidenceForOtherContractVersionIsStale()
        => Rejected(Evaluate(Bundle(change: e => e with { ContractSha256 = new string('d', 64) })), ResultStatus.Error, Codes.StatementMismatch, "was produced for a different version of the contract");

    [TestMethod]
    public void OtherProofLemmaIsRejected()
        => Rejected(Evaluate(Bundle(change: e => e with { ProofTheorem = "Adversarial.Statement.trueProof" })), ResultStatus.Error, Codes.StatementMismatch, "uses a different proof lemma");

    // issue 527: the message names the theorem that differs, whatever the report of Lean is about.
    [TestMethod]
    public void OtherTheoremThanHullIsRejected() => NamesTheOtherTheorem(Bundle(change: AnotherTheorem), Expectations());

    // issue 527: there is no report.
    [TestMethod]
    public void OtherTheoremBesideAKeptProofIsNamed() => NamesTheOtherTheorem(Kept(AnotherTheorem), KeptExpectations());

    // issue 527: the report is about the theorem that carries the proof over, and not about the required one.
    [TestMethod]
    public void OtherTheoremBesideAProofCarriedOverIsNamed() => NamesTheOtherTheorem(CarriedOver(AnotherTheorem), CarriedExpectations());

    [TestMethod]
    public void EvidenceWithoutATheoremSaysSo()
        => Rejected(Evaluate(Bundle(change: e => e with { HullTheorem = null })), ResultStatus.Error, Codes.StatementMismatch, "The evidence names the theorem (not recorded), required is SelvageGenerated.I01.required.");

    private static JobEvidence AnotherTheorem(JobEvidence e) => e with { HullTheorem = "Invoice.Outstanding.returns" };

    private static void NamesTheOtherTheorem(EvidenceBundle bundle, ReleaseExpectations expectations)
        => Rejected(Evaluate(bundle, expectations), ResultStatus.Error, Codes.StatementMismatch, "The evidence names the theorem Invoice.Outstanding.returns, required is SelvageGenerated.I01.required.");

    [TestMethod]
    public void TamperedRawReportIsRejected()
    {
        var bundle = Bundle();
        Rejected(Evaluate(bundle with { RawReportText = bundle.RawReportText + " " }), ResultStatus.Error, Codes.EvidenceTampered, "The original report was changed after the check.");
    }

    [TestMethod]
    public void NormalizedFieldsMustMatchRawReport()
    {
        var failed = Raw(failureKind: "unsolved-goal");
        var forged = Bundle(raw: failed, change: e => e with { Verifier = Decision.DecodeRaw(Raw()) });
        Rejected(Evaluate(forged), ResultStatus.Error, Codes.EvidenceTampered, "Normalized fields and original report do not match.");
    }

    [TestMethod]
    public void MissingRawReportIsRejected()
    {
        var bundle = Bundle();
        Rejected(Evaluate(bundle with { RawReportText = null }), ResultStatus.Error, Codes.MissingResult, "The verifier's original report is missing.");
    }

    [TestMethod]
    public void UnknownReportSchemaIsRejected()
    {
        const string raw = "{\"schema\": \"selvage.lean-run/2\"}";
        Rejected(Evaluate(Bundle(raw: Raw(), change: e => e with { RawReportSha256 = Hashing.Sha256Hex(raw) }) with { RawReportText = raw }),
            ResultStatus.Error, Codes.ReportInvalid, "Invalid report format: Report schema 'selvage.lean-run/2' is not supported");
    }

    [TestMethod]
    public void ForbiddenAxiomIsRejected()
        => Rejected(Evaluate(Bundle(raw: Raw(axioms: "propext, sorryAx"))), ResultStatus.Error, Codes.AxiomNotAllowed, "Axioms not allowed: sorryAx");

    [TestMethod]
    public void OtherLeanToolchainIsRejected()
        => Rejected(Evaluate(Bundle(change: e => e with { Tool = e.Tool! with { LeanToolchain = "leanprover/lean4:v4.36.0" } })), ResultStatus.Error, Codes.ToolchainMismatch, "a toolchain state other than the pinned one");

    [TestMethod]
    public void OtherProofTreeIsStale()
        => Rejected(Evaluate(Bundle(change: e => e with { ProofTreeSha256 = new string('e', 64) })), ResultStatus.Error, Codes.EvidenceTampered, "The proof tree of the evidence does not match");

    [TestMethod]
    public void OpenProofIsUnknown()
    {
        var doc = Evaluate(Bundle(raw: Raw(failureKind: "unsolved-goal")));
        Rejected(doc, ResultStatus.Unknown, Codes.ProofOpen, "Proof open: not shown is ");
        Assert.IsNull(doc.Results[0].SourceFile, "The generated proof file is no place in the source.");
        Assert.IsNull(doc.Results[0].SourceLine);
    }

    [TestMethod]
    public void ResourceLimitIsUnknown()
    {
        foreach (var kind in new[] { "resource-limit", "memory-limit" })
        {
            var doc = Evaluate(Bundle(raw: Raw(failureKind: kind)));
            Rejected(doc, ResultStatus.Unknown, Codes.ProofResourceLimit, "A larger time budget does not help");
            Assert.AreEqual(kind == "memory-limit", doc.Results[0].Reason.Contains("memory", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void UnsupportedExtractionIsUnsupported()
        => Rejected(Evaluate(Bundle(change: e => e with
        {
            Verifier = null,
            RawReport = null,
            RawReportSha256 = null,
            Failure = new PipelineFailure(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The method has local variables."),
        }) with
        { RawReportText = null }), ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The method has local variables.");

    [TestMethod]
    public void ProofOfAnotherStatementIsRejected()
    {
        const string space = "SelvageGenerated.I01";
        var raw = Report(space + ".required", 0,
            Message("information", 40, space + ".required : True"),
            Message("information", 41, $"def {space}.proofSha256 : String :=\n\"{Sha}\""),
            Message("information", 42, $"'{space}.required' does not depend on any axioms"));
        Rejected(Evaluate(Bundle(change: e => e with { RawReportSha256 = Hashing.Sha256Hex(raw) }) with { RawReportText = raw }),
            ResultStatus.Error, Codes.ReportInvalid, "Invalid report format: The statement checked is not the required one.");
    }

    [TestMethod]
    public void ToolCrashIsAnError()
        => Rejected(Evaluate(Bundle(raw: Raw(failureKind: "tool-error"))), ResultStatus.Error, Codes.ToolFailure, "Verifier reports ");

    [TestMethod]
    public void CounterexampleRefutesEvenWithVerifiedReport()
    {
        var doc = Evaluate(Bundle(change: e => e with
        {
            Observations = new Observations { Counterexample = new Counterexample { Args = ["30", "100"], Expected = "0", Actual = "-70", Source = "catalog-example" } },
        }));
        Rejected(doc, ResultStatus.Refuted, Codes.ExampleViolated, "Input (30, 100): expected value 0, the DLL returns -70.");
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
        Rejected(unresolved, ResultStatus.Unknown, Codes.CallOpen, failure.Message);
        Assert.AreEqual(site, unresolved.Results.Single().CallSite);
        Assert.IsNull(unresolved.Results.Single().Counterexample);

        var violation = new Counterexample
        {
            Args = ["101"], Actual = "101", Source = "call-precondition",
            FailedPrecondition = "Percent (Spec.Requires(x <= 100))", Leaves = site,
        };
        var refuted = Evaluate(Bundle(raw: raw, change: e => e with { Observations = new Observations { Counterexample = violation } }));
        Rejected(refuted, ResultStatus.Refuted, Codes.CallRefuted, "Input (101) violates the precondition of Percent");
        Assert.AreEqual(site, refuted.Results.Single().CallSite);

        var ordinary = Evaluate(Bundle(raw: raw));
        Rejected(ordinary, ResultStatus.Unknown, Codes.ProofOpen, "Proof open: not shown is ");
        Assert.IsNull(ordinary.Results.Single().CallSite);
        var proven = Evaluate(Bundle());
        Assert.IsTrue(proven.Released);
        Assert.IsNull(proven.Results.Single().CallSite);
    }

    [TestMethod]
    public void CounterexampleOutranksAnOpenProof()
    {
        const string left = "The prover left it open.";
        var open = WithoutReport(new PipelineFailure(ResultStatus.Unknown, Codes.ProofOpen, left));
        var counterexample = new Counterexample { Args = ["1", "0"], Actual = "1", Source = "boundary-search" };
        EvidenceBundle With(Observations observations) => open with { Evidence = open.Evidence with { Observations = observations } };

        Rejected(Evaluate(With(new Observations { CandidatesTried = 5, InDomain = 5, Counterexample = counterexample })), ResultStatus.Refuted, Codes.Refuted, "Input (1, 0): expected the postcondition, the DLL returns 1.");
        Rejected(Evaluate(With(new Observations { CandidatesTried = 5, InDomain = 5 })), ResultStatus.Unknown, Codes.ProofOpen, left);
        Rejected(Evaluate(With(new Observations())), ResultStatus.Unknown, Codes.ProofOpen, left);
    }

    [TestMethod]
    public void ObservationsAloneNeverProve()
    {
        var doc = Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null }) with { RawReportText = null });
        Rejected(doc, ResultStatus.Error, Codes.MissingResult, "The verifier's original report is missing.");
    }

    [TestMethod]
    public void UnsatisfiablePreconditionFailsAcceptance()
        => Rejected(Evaluate(Bundle(change: e => e with { Observations = new Observations { CandidatesTried = 100, InDomain = 0, ExamplesConfirmed = 0 } })),
            ResultStatus.Error, Codes.EmptyDomain, "No admissible input was confirmed.");

    [TestMethod]
    public void PreconditionWithoutAProofThatItCanBeMetFailsAcceptance()
    {
        // An input was tried, but the proof file does not say that there is one.
        Rejected(Evaluate(Bundle(raw: Raw(satisfiable: false))), ResultStatus.Error, Codes.EmptyDomain, "It is not proven that any input satisfies the precondition.");
        Rejected(Evaluate(Bundle(change: e => e with { Verifier = e.Verifier! with { Satisfiable = false } })), ResultStatus.Error, Codes.EvidenceTampered, "Normalized fields and original report do not match.");
    }

    [TestMethod]
    public void HandwrittenProofFilesBlockTheRelease()
        => Rejected(Evaluate(Bundle(change: e => e with { ApplicationProofFiles = 1 })), ResultStatus.Error, Codes.ProofPolicy, "The proof directory contains 1 application-specific Lean files.");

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
        Rejected(Evaluate(WithoutReport(new PipelineFailure(status, code, message!))), ResultStatus.Error, Codes.ReportInvalid, "The failure record of the evidence is incomplete or contradictory.");
        Rejected(Evaluate(Bundle(change: e => e with { Failure = new PipelineFailure(status, code, message!) })), ResultStatus.Error, Codes.ReportInvalid, "The failure record of the evidence is incomplete or contradictory.");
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
        var failure = new PipelineFailure(ResultStatus.Unknown, Codes.ProofOpen, "The prover left it open.");
        Rejected(Evaluate(WithoutReport(failure)), ResultStatus.Unknown, Codes.ProofOpen, failure.Message);
        Rejected(Evaluate(Bundle(change: e => e with { Failure = failure })), ResultStatus.Error, Codes.EvidenceTampered, "names a failure and a successful check at the same time");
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
        Rejected(Evaluate(swapped, expectations, Catalog(rule)), ResultStatus.Error, Codes.StatementMismatch, $"The theorem checked is SelvageGenerated.{other}.required, required is SelvageGenerated.{rule}.required.");
        Assert.IsTrue(Evaluate(Bundle(rule), expectations, Catalog(rule)).Released, "The own report of the rule passes.");
    }

    [TestMethod]
    public void ProofFileThatIsNotTheExpectedOneIsRejected()
    {
        // For example the proof of an earlier contract about the same method bytes.
        Rejected(Evaluate(Bundle(change: e => e with { HullSha256 = new string('f', 64) })), ResultStatus.Error, Codes.StatementMismatch, "The proof file checked is not the one");
        Rejected(Evaluate(Bundle(change: e => e with { HullSha256 = null })), ResultStatus.Error, Codes.StatementMismatch, "The proof file checked is not the one");
        Rejected(Evaluate(Bundle(), Expectations() with { ExpectedProofs = new Dictionary<string, ExpectedProof>() }), ResultStatus.Error, Codes.StatementMismatch, "Selvage generates no proof for this rule");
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
            Rejected(Evaluate(Bundle(change: gap)), ResultStatus.Error, Codes.EvidenceTampered, "does not state completely how the proof was produced");
        }
    }

    [TestMethod]
    public void OnlyTheCurrentIndexCanKeepAProof()
    {
        var old = Bundle(change: e => e with { FreshProof = false, ProvenIn = "r-1", ProvenFor = OtherSha });
        Rejected(Evaluate(old), ResultStatus.Error, Codes.EvidenceTampered, "does not state completely how the proof was produced");
        var listed = Kept();
        var current = KeptExpectations();
        Rejected(Evaluate(listed, current with { SelvageVersion = "next" }), ResultStatus.Error, Codes.StatementMismatch, "The regenerated proof does not match selvage.proofs.json.");
        Rejected(Evaluate(listed, Expectations() with { SelvageVersion = "0.1.0" }), ResultStatus.Error, Codes.StatementMismatch, "The regenerated proof does not match selvage.proofs.json.");
        // The directory is compared first and has the same code. Without an expected one the text gets to the check about it (issue 527).
        Rejected(Evaluate(listed with { RawReportText = Raw("I01") }, current with { ProofTreeSha256 = null }), ResultStatus.Error, Codes.EvidenceTampered, "A kept proof cannot claim");
        // issue 265: it used no proof directory, and none has to be there.
        Rejected(Evaluate(listed with { Evidence = listed.Evidence with { ProofTreeSha256 = Sha } }, current), ResultStatus.Error, Codes.EvidenceTampered, "A kept proof cannot claim");
        Assert.IsTrue(Evaluate(listed, current with { ProofTreeSha256 = Sha }).Released);
        Rejected(Evaluate(listed, current with { SecondKernel = true }), ResultStatus.Error, Codes.SecondKernel, "was not checked by the second kernel");
        Rejected(Evaluate(listed with { Evidence = listed.Evidence with { Definitions = new() } }, current), ResultStatus.Error, Codes.EvidenceTampered, "A kept proof cannot claim");
        var doc = Evaluate(listed, current);
        Assert.IsTrue(doc.Released);
        Assert.IsFalse(doc.Results[0].FreshProof);
        Assert.AreEqual(ProofIndex.FileName, doc.Results[0].ProvenIn);
        Assert.AreEqual(current.ExpectedProofs["I01"].Statement, doc.Results[0].Statement);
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
        var doc = Evaluate(CarriedOver(), CarriedExpectations());
        Assert.IsTrue(doc.Released, doc.Results[0].Reason);
        Assert.AreEqual((false, ProofIndex.FileName, space + ".required", null), (doc.Results[0].FreshProof, doc.Results[0].ProvenIn, doc.Results[0].Theorem, doc.Results[0].Axioms));
        Assert.AreEqual($"{space}.required : {space}.contract.Obligation {space}.Extracted.body", doc.Results[0].Statement);

        void Refused(string code, string says, EvidenceBundle evidence, ReleaseExpectations expectations) => Rejected(Evaluate(evidence, expectations), ResultStatus.Error, code, says);
        const string tokens = "The regenerated proof about the program without tokens does not match selvage.proofs.json.", over = "The file that carries the kept proof over is not the one",
            claims = "A proof carried over to other tokens names the file that keeps it and claims neither to be fresh nor a second kernel.";
        Refused(Codes.StatementMismatch, tokens, CarriedOver(), CarriedExpectations(listed: false));
        Refused(Codes.StatementMismatch, tokens, CarriedOver(), CarriedExpectations(p => p with { Carried = null }));
        Refused(Codes.StatementMismatch, tokens, CarriedOver(), CarriedExpectations() with { SelvageVersion = "next" });
        Refused(Codes.StatementMismatch, tokens, CarriedOver(e => e with { PortableSha256 = OtherSha }), CarriedExpectations());
        Refused(Codes.StatementMismatch, over, CarriedOver(e => e with { CarriedSha256 = OtherSha }), CarriedExpectations());
        Refused(Codes.StatementMismatch, $"The theorem checked is {theorem}, required is {space}.required.", CarriedOver(), CarriedExpectations(p => p with { Carried = p.Carried! with { Theorem = space + ".required" } }));
        Refused(Codes.StatementMismatch, "The statement checked is not the required one: ", CarriedOver(), CarriedExpectations(p => p with { Carried = p.Carried! with { Throws = true } }));
        Refused(Codes.StatementMismatch, "is about another proof file than the one", CarriedOver(), CarriedExpectations(p => p with { Carried = p.Carried! with { ProofSha256 = OtherSha } }));
        Refused(Codes.EvidenceTampered, claims, CarriedOver(e => e with { FreshProof = true }), CarriedExpectations());
        Refused(Codes.EvidenceTampered, claims, CarriedOver(e => e with { ProvenIn = "elsewhere" }), CarriedExpectations());
        Refused(Codes.EvidenceTampered, claims, CarriedOver(e => e with { SecondKernel = new() }), CarriedExpectations());
        Refused(Codes.EvidenceTampered, claims, CarriedOver(e => e with { Definitions = new() }), CarriedExpectations());
        Refused(Codes.AxiomNotAllowed, "Axioms not allowed: sorryAx", CarriedOver(axioms: "sorryAx"), CarriedExpectations());
        Refused(Codes.SecondKernel, "was not checked by the second kernel", CarriedOver(), CarriedExpectations() with { SecondKernel = true });
        Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(CarriedReport(CarriedStatement(space + ".Portable"))), "It says nothing about the DLL.");
        Assert.ThrowsExactly<FormatException>(() => LeanRunner.Decode(CarriedReport($"{theorem} : {space}.contract.Obligation {space}.Extracted.body")));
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

        Rejected(Evaluate(Bundle(change: Stored), allowed with { LocalProofs = false }), ResultStatus.Error, Codes.EvidenceTampered, "A proof of the local proof store does not count here.");
        Rejected(Evaluate(Bundle(change: Stored), allowed with { SelvageVersion = "next" }), ResultStatus.Error, Codes.EvidenceTampered, "A proof of the local proof store does not count here.");
        Rejected(Evaluate(Bundle(change: Stored), allowed with { SecondKernel = true }), ResultStatus.Error, Codes.SecondKernel, "was not checked by the second kernel");
        foreach (var gap in new Func<JobEvidence, JobEvidence>[] { e => Stored(e) with { FreshProof = true }, e => Stored(e) with { FreshProof = null }, e => Stored(e) with { ProvenFor = null }, e => Stored(e) with { ProvenIn = "store" } })
        {
            Rejected(Evaluate(Bundle(change: gap), allowed), ResultStatus.Error, Codes.EvidenceTampered, "does not state completely how the proof was produced");
        }

        // Everything that a fresh proof has to show.
        Rejected(Evaluate(Bundle(change: Stored) with { RawReportText = null }, allowed), ResultStatus.Error, Codes.MissingResult, "The verifier's original report is missing.");
        Rejected(Evaluate(Bundle(raw: Raw("I02"), change: Stored), allowed), ResultStatus.Error, Codes.StatementMismatch, "The theorem checked is SelvageGenerated.I02.required, required is SelvageGenerated.I01.required.");
        Rejected(Evaluate(Bundle(change: e => Stored(e) with { HullSha256 = new string('f', 64) }), allowed), ResultStatus.Error, Codes.StatementMismatch, "The proof file checked is not the one");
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
            Rejected(Evaluate(With(other), expectations), ResultStatus.Error, Codes.SubjectMismatch, "The rule speaks about an enum of Domain.dll");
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
        => Rejected(Evaluate(Bundle(change: e => e with { Observations = new Observations { ExampleConflict = "Business case contradicts the precondition." } })),
            ResultStatus.Error, Codes.WitnessMissing, "Business case and contract contradict each other: Business case contradicts the precondition.");

    [TestMethod]
    public void PipelineTimeoutIsUnknown()
        => Rejected(Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, "The proof did not end in time.") }) with { RawReportText = null }),
            ResultStatus.Unknown, Codes.Timeout, "The proof did not end in time.");

    [TestMethod]
    public void DivergenceOfTheRuntimeIsAnError()
        => Rejected(Evaluate(Bundle(change: e => e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = new PipelineFailure(ResultStatus.Error, Codes.RuntimeDiverges, "The runtime computes another result.") }) with { RawReportText = null }),
            ResultStatus.Error, Codes.RuntimeDiverges, "The runtime computes another result.");

    [TestMethod]
    public void RequiredLevelAboveProvenLevelIsRejected()
    {
        var catalog = Catalog("I01");
        catalog.Rules[0] = catalog.Rules[0] with { Level = EvidenceLevel.CilRefinement };
        Rejected(Evaluate(Bundle(), catalog: catalog), ResultStatus.Error, Codes.LevelInsufficient, "The proven level is Cil, the required level is CilRefinement.");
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
        Rejected(doc, ResultStatus.Unknown, Codes.ClassRuleOpen, "written elsewhere");
        Assert.IsNull(doc.Results[0].Cause);
    }
}
