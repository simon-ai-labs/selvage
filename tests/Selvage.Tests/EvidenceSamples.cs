namespace Selvage.Tests;

/// <summary>Valid evidence of every origin of a proof, what fits to it, and the assertion for evidence that is refused. A test changes one thing in it.</summary>
internal static class EvidenceSamples
{
    internal const string Sha = "b284200316caec88a74e0c0d0dc8f1f13018c11af75249c7de17170187db2aa9";
    internal const string OtherSha = "c5e3c93dfea4d18b11a984a3bac7c4acd27cee9299b731cf92abb325404de122";
    internal const string ContractSha = "813550dadeb5bd62851c9a147aae5aadf409a7fba41178b96dd727010ebeea22";
    internal const string Signature = "System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)";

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
    internal static EvidenceBundle Kept(Func<JobEvidence, JobEvidence>? change = null) => WithoutReport(change: e =>
    {
        var kept = e with { FreshProof = false, ProvenIn = ProofIndex.FileName, ProofTreeSha256 = null };
        return change is null ? kept : change(kept);
    });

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

    /// <summary>Evidence without a report of Lean: what a run leaves that did not get to an answer.</summary>
    internal static EvidenceBundle WithoutReport(PipelineFailure? failure = null, Func<JobEvidence, JobEvidence>? change = null) => Bundle(change: e =>
    {
        var without = e with { Verifier = null, RawReport = null, RawReportSha256 = null, Failure = failure };
        return change is null ? without : change(without);
    }) with
    { RawReportText = null };

    internal const string KernelAnswer = "theorem SelvageGenerated.I01.required :\n  Selvage.Program.Contract.Obligation SelvageGenerated.I01.contract\n    SelvageGenerated.I01.Extracted.body :=\n  _\n\n"
        + "theorem SelvageGenerated.I01.satisfiable :\n  Selvage.Program.Contract.Satisfiable SelvageGenerated.I01.contract\n    SelvageGenerated.I01.Extracted.body :=\n  _\n\n"
        + "def SelvageGenerated.I01.proofSha256 :\n  String :=\n  \"" + Sha + "\"\n\naxiom propext {a b : Prop} : Iff a b → Eq a b\n\naxiom Quot.sound.{u} {α : Sort u} : a\n\n";

    internal static EvidenceBundle WithKernel(string answer, int exit = 0, string id = "I01") => Answered(Bundle(id), answer, exit);

    /// <summary>The same evidence with an answer of the second kernel. With <see cref="KernelAnswer"/> it is one that counts.</summary>
    internal static EvidenceBundle Answered(EvidenceBundle bundle, string answer, int exit = 0) => bundle with
    {
        Evidence = bundle.Evidence with { SecondKernel = new() { Name = "nanoda", Version = "0.4", Exporter = "e 1", ExitCode = exit, AnswerSha256 = Hashing.Sha256Hex(answer) } },
        KernelAnswer = answer,
    };

    /// <summary>The same evidence with an answer of the comparison of the definitions that counts.</summary>
    internal static EvidenceBundle Compared(EvidenceBundle bundle) => bundle with
    {
        Evidence = bundle.Evidence with { Definitions = new() { Name = "con-leche", AnswerSha256 = Hashing.Sha256Hex(SameDefinitions) } },
        DefinitionsAnswer = SameDefinitions,
    };

    internal const string SameDefinitions = "con-leche: theorem SelvageGenerated.I01.required justified by the solution\ncon-leche: theorem SelvageGenerated.I01.satisfiable justified by the solution\n";

    /// <summary>Evidence whose proof comes from the local store (issue 378). Its report is the one of the build that proved it.</summary>
    internal static EvidenceBundle Stored(Func<JobEvidence, JobEvidence>? change = null, string? raw = null) => Bundle(raw: raw, change: e =>
    {
        var stored = e with { FreshProof = false, ProvenIn = JobEvidence.LocalStore, ProvenFor = OtherSha };
        return change is null ? stored : change(stored);
    });

    /// <summary>The decision about the profile of the samples. Without other expectations it is the one about the rule I01.</summary>
    internal static ResultDocument Evaluate(IReadOnlyList<EvidenceBundle> bundles, ReleaseExpectations? expectations = null, Catalog? catalog = null, Func<string, VerifierFacts?>? decode = null)
        => ReleaseEvaluator.Evaluate(catalog ?? Catalog("I01"), "p", expectations ?? Expectations(), bundles, decode ?? Decision.DecodeRaw);

    internal static ResultDocument Evaluate(EvidenceBundle bundle, ReleaseExpectations? expectations = null, Catalog? catalog = null, Func<string, VerifierFacts?>? decode = null)
        => Evaluate([bundle], expectations, catalog, decode);

    /// <summary>The decision where I01 and I02 are required.</summary>
    internal static ResultDocument OfTwoRules(params IReadOnlyList<EvidenceBundle> bundles) => Evaluate(bundles, Expectations(ids: ["I01", "I02"]), Catalog("I01", "I02"));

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
}
