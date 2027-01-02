namespace Selvage.E2E.Tests;

/// <summary>The calls into the real tools below the pipeline: the Lean runner and the project build.</summary>
[TestClass]
public sealed class ToolTests
{
    internal static async Task<LeanCheck> CheckAsync(string name, string text, string theorem = "required")
    {
        var file = Path.Combine(E2E.NewDirectory("hull"), "hull.lean");
        await File.WriteAllTextAsync(file, text);
        try
        {
            var runner = new LeanRunner("lake", TimeSpan.FromMinutes(5));
            var library = await Cli.InToolEnvironmentAsync(() => runner.BuildLibraryAsync(E2E.ProofRoot));
            Assert.IsTrue(library.Value, library.Diagnostic);
            var call = await Cli.InToolEnvironmentAsync(() => runner.CheckAsync(E2E.ProofRoot, file, "SelvageGenerated." + name + "." + theorem));
            Assert.AreEqual(ToolOutcome.Ok, call.Outcome, call.Diagnostic);
            return call.Value!;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>The generated proof file of a proven rule, moved to another rule name and changed.</summary>
    private static async Task<string> HullAsync(string name, string from, string to)
    {
        var sample = await Shared.SampleAsync();
        var rule = E2E.ReadResult(sample.OutDir).Results.Single(r => r.Title == "Outstanding").Rule;
        var hull = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(sample.OutDir), rule, "hull.lean")).Replace(rule, name, StringComparison.Ordinal);
        Assert.IsTrue(from.Length == 0 || hull.Contains(from, StringComparison.Ordinal), hull);
        return from.Length == 0 ? hull : hull.Replace(from, to, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task UnchangedProofFileIsVerifiedAgain()
        => Assert.IsTrue((await CheckAsync("SAME01", await HullAsync("SAME01", "", ""))).Report.Verified);

    [TestMethod]
    public async Task LeanRejectsAMethodThatDoesNotDecodeFromTheBytes()
    {
        // The proof over finite cases also carries the method in readable form. It reads another argument there, the bytes do not: the decoding theorem fails.
        var fixture = Fixture.Create("Door", Sources.Door());
        var outDir = fixture.NewOut();
        Assert.AreEqual(0, (await fixture.RunAsync("verify", outDir)).ExitCode);
        var rule = E2E.ReadResult(outDir).Results.Single().Rule;
        var hull = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), rule, "hull.lean")).Replace(rule, "DECODE01", StringComparison.Ordinal);
        Assert.IsTrue((await CheckAsync("DECODE01", hull)).Report.Verified);
        var altered = hull.Replace(".ldarg 0,", ".ldarg 1,", StringComparison.Ordinal);
        Assert.AreNotEqual(hull, altered);
        var check = await CheckAsync("DECODE01", altered);
        Assert.IsFalse(check.Report.Verified);
        Assert.AreEqual("elaboration-error", check.Report.FailureKind);
    }

    [TestMethod]
    public async Task LeanRejectsAProgramWithOtherBytes()
    {
        // The checked subtraction becomes an addition: the rule does not hold for the changed method.
        var check = await CheckAsync("BYTES01", await HullAsync("BYTES01", "0xDA", "0x58"));
        Assert.IsFalse(check.Report.Verified);
    }

    [TestMethod]
    public async Task ProofWithSorryNamesTheForbiddenAxiom()
    {
        var hull = await HullAsync("SORRY01", "", "");
        var start = hull.IndexOf("theorem required", StringComparison.Ordinal);
        var end = hull.IndexOf("theorem satisfiable", start, StringComparison.Ordinal);
        var check = await CheckAsync("SORRY01", hull[..start] + "theorem required : contract.Obligation Extracted.body := by\n  sorry\n\n" + hull[end..]);
        CollectionAssert.Contains(check.Report.Axioms.ToList(), "sorryAx", "The release decision rejects this axiom.");
    }

    [TestMethod]
    public async Task UnsafeCodeNextToARuleIsLeftToTheCompiler()
    {
        var fixture = Fixture.Create("Raw", """
            using Selvage;

            namespace Raw;

            public static class Memory
            {
                [Verify]
                public static long Twice(long x)
                {
                    Spec.Requires(x >= 0L && x <= 1000L);
                    Spec.Ensures((long result) => result == x + x);
                    return x + x;
                }

                public static unsafe long First(long* p) => *p;
            }
            """);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<Nullable>", "<AllowUnsafeBlocks>true</AllowUnsafeBlocks><Nullable>"));

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "Raw.Memory::Twice");
    }

    [TestMethod]
    public async Task ProjectWhoseSourceNamesAReferenceByItsAliasIsRead()
    {
        var fixture = Fixture.Create("Raw", """
            extern alias terminal;
            using Selvage;

            namespace Raw
            {
                public static class Numbers
                {
                    [Verify]
                    public static long Twice(long x)
                    {
                        Spec.Requires(x >= 0L && x <= 1000L);
                        Spec.Ensures((long result) => result == x + x);
                        return x + x;
                    }
                }
            }
            """);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("</Project>", """
              <Target Name="Alias" BeforeTargets="CoreCompile">
                <ItemGroup>
                  <ReferencePathWithRefAssemblies Condition="'%(Filename)' == 'System.Console'" Aliases="global,terminal" />
                </ItemGroup>
              </Target>
            </Project>
            """));

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "System.Int64 Raw.Numbers::Twice(System.Int64)");
    }

    [TestMethod]
    [DataRow("editorconfig", DisplayName = "switched off in .editorconfig, which is not read")]
    [DataRow("project", DisplayName = "switched off in the project")]
    public async Task ProjectThatBuildsButCannotBeReadIsReportedWithThePlace(string where)
    {
        // The use of an experimental class is an error unless it is switched off.
        var fixture = Fixture.Create("Raw", """
            using Selvage;

            namespace Raw;

            [System.Diagnostics.CodeAnalysis.Experimental("RAW001")]
            public static class Limits { public const long Max = 1000L; }

            public static class Numbers
            {
                [Verify]
                public static long Twice(long x)
                {
                    Spec.Requires(x >= 0L && x <= Limits.Max);
                    Spec.Ensures((long result) => result == x + x);
                    return x + x;
                }
            }
            """);
        var project = where == "project";
        await File.WriteAllTextAsync(Path.Combine(fixture.Directory, ".editorconfig"), project ? "" : "root = true\n[*.cs]\ndotnet_diagnostic.RAW001.severity = none\n");
        if (project)
        {
            File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<Nullable>", "<NoWarn>$(NoWarn);RAW001</NoWarn><Nullable>", StringComparison.Ordinal));
        }

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.IsTrue(File.Exists(fixture.AssemblyPath), "The build itself succeeded.");
        Assert.AreEqual(project ? ExitCodes.Fulfilled : ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(project, run.Out.Contains("Raw.Numbers::Twice", StringComparison.Ordinal), run.ToString());
        Assert.AreEqual(!project, run.Error.Contains(fixture.SourcePath + "(13,39): error RAW001", StringComparison.Ordinal), run.ToString());
    }

    [TestMethod]
    public async Task RuleInAProgramWithTopLevelStatementsIsFound()
    {
        // Statements outside a type need an executable; the rules next to them are bound all the same.
        var fixture = Fixture.Create("Raw", """
            using Selvage;

            System.Console.WriteLine(Raw.Numbers.Twice(2L));

            namespace Raw
            {
                public static class Numbers
                {
                    [Verify]
                    public static long Twice(long x)
                    {
                        Spec.Requires(x >= 0L && x <= 1000L);
                        Spec.Ensures((long result) => result == x + x);
                        return x + x;
                    }
                }
            }
            """);
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<Nullable>", "<OutputType>Exe</OutputType><Nullable>"));

        var run = await Cli.RunAsync("catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "System.Int64 Raw.Numbers::Twice(System.Int64)");
    }

    [TestMethod]
    public async Task WithoutTheDotnetHostAProjectIsNeitherRestoredNorBuilt()
    {
        var sample = await Shared.SampleAsync();
        var saved = Environment.GetEnvironmentVariable("PATH");
        BoundContracts built, restored;
        try
        {
            Environment.SetEnvironmentVariable("PATH", E2E.NewDirectory("empty-path"));
            built = await ContractProject.BindAsync(sample.Fixture.ProjectPath, "Release", CancellationToken.None);
            restored = await ContractProject.BindAsync(sample.Fixture.ProjectPath, "Release", "net11.0", CancellationToken.None);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", saved);
        }

        foreach (var bound in new[] { built, restored })
        {
            Assert.HasCount(1, bound.Errors);
            Assert.IsEmpty(bound.Rules);
            Assert.IsEmpty(bound.CodeRules);
            Assert.IsNull(bound.TargetPath);
        }

        Assert.AreNotEqual(built.Errors[0], restored.Errors[0], "Restore and build fail with their own message.");
    }

    [TestMethod]
    public async Task SecondKernelRefusesAProofOverAnAxiomThatIsNotAllowed()
    {
        var directory = E2E.NewDirectory("hull");
        var proof = await CompileAsync(directory, "KERNEL01", await HullAsync("KERNEL01", "", ""));
        async Task<KernelReport> AskAsync(params string[] axioms)
        {
            var call = await Cli.InToolEnvironmentAsync(() => new SecondKernel(new LeanRunner("lake", TimeSpan.FromMinutes(5)), TimeSpan.FromMinutes(5)).CheckAsync(E2E.ProofRoot, directory, [proof.Proof], axioms));
            Assert.AreEqual(ToolOutcome.Ok, call.Outcome, call.Diagnostic);
            CollectionAssert.AreEquivalent(new[] { "hull.lean", "hull.olean" }, Directory.GetFiles(Path.Combine(directory, "KERNEL01")).Select(Path.GetFileName).ToArray());
            return call.Value!;
        }

        var accepted = await AskAsync("propext", "Classical.choice", "Quot.sound");
        Assert.AreEqual(0, accepted.ExitCode, accepted.Output);
        StringAssert.StartsWith(accepted.Exporter, "lean4export ");
        Assert.AreNotEqual("unknown", accepted.Version);
        var refused = await AskAsync("propext", "Quot.sound");
        Assert.AreNotEqual(0, refused.ExitCode, refused.Output);
        StringAssert.Contains(refused.Output, "unpermitted axiom \"Classical.choice\"");
    }

    /// <summary>A proof of another statement under the required name. The text of the statement is the same in both; only what stands behind its names differs.</summary>
    // issue 363
    [TestMethod]
    public async Task ProofOfAnotherStatementIsFoundByItsDefinitions()
    {
        var hull = await HullAsync("COMPARE1", "", "");
        const string theorem = "SelvageGenerated.COMPARE1.required";
        var stated = Frontend.Emit.LeanEmitter.Challenge(hull);
        Assert.DoesNotContain("sel_", stated);
        async Task<DefinitionsReport> CompareAsync(string challenge)
        {
            var directory = E2E.NewDirectory("hull");
            var proof = await CompileAsync(directory, "COMPARE1", hull);
            var call = await Cli.InToolEnvironmentAsync(() => new SecondKernel(new LeanRunner("lake", TimeSpan.FromMinutes(5)), TimeSpan.FromMinutes(5)).CheckAsync(
                E2E.ProofRoot, directory, [proof.Proof with { Challenge = challenge }], ["propext", "Classical.choice", "Quot.sound"], E2E.ProofRoot));
            Assert.AreEqual(ToolOutcome.Ok, call.Outcome, call.Diagnostic);
            Assert.AreEqual(0, call.Value!.ExitCode, "The kernel sees no difference.");
            return call.Value.Definitions!;
        }

        Assert.IsNull(Problem(await CompareAsync(stated), theorem));
        var other = stated.Replace("requires :=", "requires := Selvage.Expr.unary Selvage.Op1.not false <| Selvage.Expr.unary Selvage.Op1.not false <|", StringComparison.Ordinal);
        Assert.AreNotEqual(stated, other);
        var differs = await CompareAsync(other);
        Assert.AreEqual(1, differs.ExitCode, differs.Output);
        StringAssert.Contains(Problem(differs, theorem), "SelvageGenerated.COMPARE1.contract, which the solution does not declare alike");
    }

    /// <summary>Three proofs in one call. One of them is a proof the kernel refuses, or shows something else than it has to: the shared answer does not count then, and only that rule is refused.</summary>
    // issue 460
    [TestMethod]
    [DataRow("", DisplayName = "all are right")]
    [DataRow("kernel", DisplayName = "one proof is refused")]
    [DataRow("definitions", DisplayName = "one definition is another one")]
    public async Task OneWrongProofAmongSeveralIsFoundAndTheOthersAreAccepted(string wrong)
    {
        var directory = E2E.NewDirectory("hull");
        var questions = new List<KernelQuestion>();
        foreach (var rule in new[] { "SHARED01", "SHARED02", "SHARED03" })
        {
            var hull = await HullAsync(rule, "", "");
            questions.Add(await CompileAsync(directory, rule, hull));
        }

        if (wrong == "kernel")
        {
            // Lean compiles this as well. The report about it would name the axiom, and the module is what the second kernel gets to see.
            var hull = await HullAsync("SHARED02", "", "");
            var (start, end) = (hull.IndexOf("theorem required", StringComparison.Ordinal), hull.IndexOf("theorem satisfiable", StringComparison.Ordinal));
            await LeanAsync(directory, "SHARED02", hull[..start] + "axiom cheat : contract.Obligation Extracted.body\n\ntheorem required : contract.Obligation Extracted.body := cheat\n\n" + hull[end..]);
        }
        else if (wrong == "definitions")
        {
            var stated = questions[1].Proof.Challenge;
            var other = stated.Replace("requires :=", "requires := Selvage.Expr.unary Selvage.Op1.not false <| Selvage.Expr.unary Selvage.Op1.not false <|", StringComparison.Ordinal);
            Assert.AreNotEqual(stated, other);
            questions[1] = questions[1] with { Proof = questions[1].Proof with { Challenge = other } };
        }

        string[] axioms = ["propext", "Classical.choice", "Quot.sound"];
        List<int> asked = [];
        var answers = await Cli.InToolEnvironmentAsync(() => new KernelRun(new SecondKernel(new LeanRunner("lake", TimeSpan.FromMinutes(5)), TimeSpan.FromMinutes(5)), E2E.ProofRoot, directory, axioms, E2E.ProofRoot)
            .CheckAsync(questions, (which, ask) =>
            {
                lock (asked)
                {
                    asked.Add(which.Count);
                }

                return ask();
            }, default));

        CollectionAssert.AreEqual(wrong.Length == 0 ? [3] : new[] { 3, 1, 1, 1 }, asked);
        for (var i = 0; i < 3; i++)
        {
            var (theorem, report) = (questions[i].Expected.Theorem, answers[i].Value!);
            var refusal = new SecondKernelCheck { ExitCode = report.ExitCode }.Problem(report.Output, questions[i].Expected, axioms, [.. questions.Select(q => q.Expected.Theorem)]);
            var difference = report.Definitions is null ? "not compared" : Problem(report.Definitions, theorem);
            Assert.AreEqual((i != 1 || wrong != "kernel", i != 1 || wrong.Length == 0), (refusal is null, difference is null), $"{i}: {refusal} {difference}");
        }

        if (wrong == "kernel")
        {
            StringAssert.Contains(answers[1].Value!.Output, "SelvageGenerated.SHARED02.cheat");
        }
        else if (wrong == "definitions")
        {
            StringAssert.Contains(answers[1].Value!.Definitions!.Output, "SelvageGenerated.SHARED02.contract, which the solution does not declare alike");
        }
    }

    /// <summary>A proof file that Lean has checked and compiled, as the second kernel is asked about it.</summary>
    private static async Task<KernelQuestion> CompileAsync(string directory, string rule, string hull)
    {
        var theorem = $"SelvageGenerated.{rule}.required";
        return new KernelQuestion(new KernelProof(rule, SecondKernelCheck.Shown(theorem), Frontend.Emit.LeanEmitter.Challenge(hull)), new ExpectedProof(theorem, "", (await LeanAsync(directory, rule, hull)).ProofSha256!));
    }

    /// <summary>Has Lean check and compile a proof file, in a directory named after the rule.</summary>
    private static async Task<VerifyReport> LeanAsync(string directory, string rule, string hull)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(directory, rule)).FullName, "hull.lean");
        await File.WriteAllTextAsync(file, hull);
        var lean = await Cli.InToolEnvironmentAsync(() => new LeanRunner("lake", TimeSpan.FromMinutes(5)).CheckAsync(E2E.ProofRoot, file, $"SelvageGenerated.{rule}.required", default, Path.ChangeExtension(file, ".olean")));
        Assert.IsTrue(lean.Value!.Report.Verified);
        return lean.Value.Report;
    }

    /// <summary>
    /// What the pinned Lean says at each of its own limits, and how it ends when its stack is used up: only the first ones are about the rule (ADR-72).
    /// The sentences stand in no interface of Lean, so a new version of it has to show here that they are the same.
    /// </summary>
    // issue 575
    [TestMethod]
    [DataRow("theorem t : ∀ n : Fin 3000, ∀ m : Fin 3000, n.val * m.val = m.val * n.val := by decide", ToolOutcome.Ok, "resource-limit", "maximum recursion depth has been reached", DisplayName = "depth of the search")]
    [DataRow("set_option maxHeartbeats 1 in\ntheorem t (a b c d : Nat) (h : a < b) (i : b < c) (j : c < d) : a < d := by omega", ToolOutcome.Ok, "resource-limit", "heartbeats", DisplayName = "steps")]
    [DataRow("open Lean in\nrun_cmd do\n  let mut e := mkConst ``Nat.zero\n  for _ in [0:100000] do e := mkApp (mkConst ``Nat.succ) e\n  Elab.Command.liftCoreM <| addDecl (.defnDecl { name := `t, levelParams := [], type := mkConst ``Nat, value := e, hints := .abbrev, safety := .safe })",
        ToolOutcome.Ok, "resource-limit", "(kernel) deep recursion detected", DisplayName = "depth of the kernel")]
    [DataRow("def grow : Nat → List Nat → List Nat\n  | 0, all => all\n  | n + 1, all => grow n (n :: all)\n#eval (grow 400000000 []).length", ToolOutcome.Ok, "memory-limit", "", DisplayName = "memory")]
    [DataRow("def deep : Nat → Nat\n  | 0 => 0\n  | n + 1 => deep n + 1\n#eval deep 100000000", ToolOutcome.Failed, "tool-error", "deep recursion was detected at 'interpreter'", DisplayName = "stack")]
    public async Task LimitsOfLeanAreToldFromAFailure(string text, ToolOutcome outcome, string kind, string said)
    {
        var file = Path.Combine(E2E.NewDirectory("limit"), "hull.lean");
        await File.WriteAllTextAsync(file, $"import Lean\n{text}\n#check (True.intro : True)\n");
        var call = await Cli.InToolEnvironmentAsync(() => new LeanRunner("lake", TimeSpan.FromMinutes(5)).CheckAsync(E2E.ProofRoot, file, "SelvageGenerated.LIMIT.required"));
        Assert.AreEqual(outcome, call.Outcome, call.Diagnostic);
        Assert.IsFalse(call.Value!.Report.Verified);
        Assert.AreEqual(kind, call.Value.Report.FailureKind, call.Value.Raw);
        StringAssert.Contains(call.Diagnostic + call.Value.Report.FailureMessage, said);
    }

    private static string? Problem(DefinitionsReport report, string theorem) => new DefinitionsCheck { Name = report.Name, ExitCode = report.ExitCode }.Problem(report.Output, new ExpectedProof(theorem, "", ""));

    [TestMethod]
    public async Task SecondKernelThatCannotBeRunIsNoAcceptance()
    {
        // Lean is there, but the compiled file is not.
        var directory = E2E.NewDirectory("hull");
        Directory.CreateDirectory(Path.Combine(directory, "MISSING1"));
        var call = await Cli.InToolEnvironmentAsync(() => new SecondKernel(new LeanRunner("lake", TimeSpan.FromMinutes(5)), TimeSpan.FromMinutes(5)).CheckAsync(E2E.ProofRoot, directory, [new KernelProof("MISSING1", ["A"], "")], []));
        Assert.AreEqual(ToolOutcome.Failed, call.Outcome);
        StringAssert.Contains(call.Diagnostic, "leanexport");
        Assert.DoesNotContain("MISSING1", call.Diagnostic);
    }
}
