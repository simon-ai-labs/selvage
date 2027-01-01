namespace Selvage.E2E.Tests;

/// <summary>SEL5001 and SEL5002: information about a proven method, at the line, and nothing else.</summary>
[TestClass]
public sealed class HintTests
{
    private static string Source(string requires) => $$"""
        using Selvage;
        namespace Fees;
        public static class Fee
        {
            [Verify]
            public static long Of(long amount)
            {
                Spec.Requires({{requires}});
                Spec.Ensures((long r) => r >= 0L);
                if (amount <= 0L)
                {
                    return 0L;
                }

                return checked(amount + 1L);
            }

            [Verify]
            public static int Quarter(int month)
            {
                Spec.Requires(month >= 1 && month <= 6);
                Spec.Ensures((int r) => r >= 1 && r <= 2);
                if (month > 9)
                {
                    return 4;
                }

                return month > 3 ? 2 : 1;
            }
        }
        """;

    [TestMethod]
    public async Task UnreachedBranchIsNamedAtItsLineAndOnlyThere()
    {
        var fixture = Fixture.Create("Fees", Source("amount > 0L && amount < 1000L"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, fixture.SourcePath + "(12,13): message SEL5001: This statement is never reached under Spec.Requires.");
        StringAssert.Contains(run.Out, fixture.SourcePath + "(15,9): message SEL5002: ");
        StringAssert.Contains(run.Out, fixture.SourcePath + "(25,13): message SEL5001: ");
        Assert.AreEqual(3, run.Out.Split("message SEL500").Length - 1, run.ToString());

        // The decision over the evidence repeats them; they can be switched off and change nothing.
        StringAssert.Contains((await fixture.RunAsync("check", outDir)).Out, "Hint SEL5001");
        var silent = await fixture.RunAsync("verify", fixture.NewOut("silent"), "--format", "msbuild", "--no-hints");
        Assert.AreEqual(0, silent.ExitCode, silent.ToString());
        Assert.IsFalse(silent.Out.Contains("SEL500", StringComparison.Ordinal), silent.Out);

        // The neighbouring case: the branch is taken for amount = 0.
        fixture.WriteSource(Source("amount >= 0L && amount < 1000L"));
        var reached = await fixture.RunAsync("verify", fixture.NewOut("reached"), "--format", "msbuild");
        Assert.AreEqual(0, reached.ExitCode, reached.ToString());
        Assert.IsFalse(reached.Out.Contains("(12,13)", StringComparison.Ordinal), reached.Out);
    }

    [TestMethod]
    public async Task MethodOnNumbersThatReturnsNoneIsAskedAboutLikeAnyOther()
    {
        var fixture = Fixture.Create("Terms", """
            using Selvage;
            namespace Terms;
            public static class Term
            {
                [Verify]
                public static int? Quarter(int month)
                {
                    Spec.Requires(month >= 1 && month <= 6);
                    Spec.Ensures((int? r) => r.GetValueOrDefault() >= 1 && r.GetValueOrDefault() <= 2);
                    if (month > 9)
                    {
                        return 4;
                    }

                    if (month > 3)
                    {
                        return 2;
                    }

                    return 1;
                }
            }
            """);
        var (lake, asked) = LakeThatKeepsTheQuestions();
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild", "--lake", lake);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, fixture.SourcePath + "(12,13): message SEL5001: This statement is never reached under Spec.Requires.");
        Assert.AreEqual(1, run.Out.Split("message SEL5001").Length - 1, "The branch at line 17 is taken for 4. " + run);

        // The hints are the same without the inputs, only later. So what Lean was given is looked at.
        var question = File.ReadAllLines(asked).Single(l => l.StartsWith("sel_never ", StringComparison.Ordinal));
        var inputs = question.Split('"')[1].Split(';').Select(i => int.Parse(i, CultureInfo.InvariantCulture)).ToList();
        CollectionAssert.IsSubsetOf(new[] { 1, 4, 6 }, inputs, question);
        Assert.IsTrue(inputs.TrueForAll(i => i is >= 1 and <= 6), "Only inputs that the precondition admits. " + question);
    }

    /// <summary>
    /// In place of Lake: the real one gets every call, but the Lean it names is one of the test. That passes every call on as well, and the file with the questions for the hints stays under the second path.
    /// </summary>
    private static (string Lake, string Asked) LakeThatKeepsTheQuestions()
    {
        var directory = E2E.NewDirectory("asked");
        var asked = Path.Combine(directory, "asked.lean");
        if (OperatingSystem.IsWindows())
        {
            var command = Path.Combine(directory, "keep.cmd");
            File.WriteAllText(Path.Combine(directory, "lean.cmd"), "@echo off\r\nset /p real=<\"%~dp0real\"\r\necho %*| findstr hints.lean >nul || goto lean\r\nfor %%a in (%*) do set last=%%~a\r\ncopy /y \"%last%\" \"%~dp0asked.lean\" >nul\r\n:lean\r\n\"%real%\" %*\r\n");
            File.WriteAllText(command, "@echo off\r\nif not \"%*\"==\"env\" (lake %* & exit /b)\r\nfor /f \"tokens=1* delims==\" %%a in ('lake env') do if \"%%a\"==\"LEAN\" (>\"%~dp0real\" echo %%b& echo LEAN=%~dp0lean.cmd) else echo %%a=%%b\r\n");
            return (command, asked);
        }

        var (script, lean) = (Path.Combine(directory, "keep"), Path.Combine(directory, "lean"));
        File.WriteAllText(lean, "#!/bin/sh\nfor last; do :; done\ncase \"$last\" in\n*hints.lean) cp \"$last\" \"$(dirname \"$0\")/asked.lean\" ;;\nesac\nexec \"$(cat \"$(dirname \"$0\")/real\")\" \"$@\"\n");
        File.WriteAllText(script, "#!/bin/sh\n[ \"$*\" = env ] || exec lake \"$@\"\nhere=$(dirname \"$0\")\nlake env > \"$here/env\" || exit\nsed -n 's/^LEAN=//p' \"$here/env\" > \"$here/real\"\nsed \"s|^LEAN=.*|LEAN=$here/lean|\" \"$here/env\"\n");
        foreach (var file in new[] { script, lean })
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return (script, asked);
    }

    // issue 166
    [TestMethod]
    public async Task OnlyTheBranchThatNoObjectTakesIsAskedAbout()
    {
        var fixture = Fixture.Create("Parcels", """
            using Selvage;
            namespace Parcels;
            public sealed class Parcel { public int Weight; public Parcel Next; }
            public static class Fees
            {
                [Verify]
                public static int Of(Parcel p, int? discount, int[] sides)
                {
                    Spec.Requires(p != null && p.Weight <= 20);
                    Spec.Ensures((int r) => r >= 0 && r <= 3);
                    if (p.Weight > 30)
                    {
                        return 3;
                    }

                    if (p.Weight > 10 && p.Next == p)
                    {
                        return 2;
                    }

                    return discount == null && sides != null && sides.Length > 1 ? 1 : 0;
                }
            }
            """);
        var (lake, asked) = LakeThatKeepsTheQuestions();
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild", "--lake", lake);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, fixture.SourcePath + "(13,13): message SEL5001: This statement is never reached under Spec.Requires.");
        Assert.AreEqual(1, run.Out.Split("message SEL5001").Length - 1, "The branches behind it are taken. " + run);

        // Lean is asked about this one branch and about no other: a theorem about another one was never stated.
        var text = await File.ReadAllTextAsync(asked);
        StringAssert.Contains(text, " from [⟨[");
        Assert.IsGreaterThanOrEqualTo(4, text.Split("\n#print axioms ").Length - 1, "All branches are named. " + text);
        var answers = await AnswersAsync(asked);
        Assert.AreEqual(1, answers.Split("' depends on axioms").Length - 1, answers);
        Assert.IsFalse(answers.Contains("a path stays open", StringComparison.Ordinal), answers);
    }

    /// <summary>
    /// <c>sel_never</c> starts with null in every static field where it gets only numbers, and no input finds that in one that always holds an object. Such a run would take the first branch
    /// and hide the hint, both for a result that is a number and for one that is none. So it gets the object here (issue 166).
    /// </summary>
    [TestMethod]
    public async Task BranchForNullInAStaticFieldWithAnObjectIsNamed()
    {
        var fixture = Fixture.Create("Items", """
            using Selvage;
            namespace Items;
            public sealed class Item { }
            public static class Store
            {
                private static readonly Item Default = new Item();
                [Verify]
                public static Item Get(int i)
                {
                    Spec.Ensures((Item r) => r != null);
                    if (Default is null)
                    {
                        return new Item();
                    }

                    return i > 1 ? Default : new Item();
                }

                [Verify]
                public static int Count(int i)
                {
                    Spec.Ensures((int r) => r >= 1 && r <= 2);
                    if (Default is null)
                    {
                        return 1;
                    }

                    return i > 1 ? 2 : 1;
                }
            }
            """);
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, fixture.SourcePath + "(13,13): message SEL5001: This statement is never reached for any input.");
        StringAssert.Contains(run.Out, fixture.SourcePath + "(25,13): message SEL5001: This statement is never reached for any input.");
        Assert.AreEqual(2, run.Out.Split("message SEL5001").Length - 1, "The branches of the last line are taken. " + run);
    }

    /// <summary>
    /// The branch for 1 is taken, for example for the kind 5777, but by none of the inputs that are run in the model. So the question about it is asked, and Lean finds no proof.
    /// </summary>
    [TestMethod]
    public async Task BranchThatNoTriedInputTakesIsNotCalledUnreached()
    {
        var fixture = Fixture.Create("Rare", """
            using Selvage;
            namespace Rare;
            public sealed class Node { public int Kind; }
            public static class Map
            {
                [Verify]
                public static int Of(Node n)
                {
                    Spec.Requires(n != null && n.Kind >= 0);
                    Spec.Ensures((int r) => r >= 0 && r <= 1);
                    return n.Kind % 1000 == 777 && n.Kind > 5000 ? 1 : 0;
                }
            }
            """);
        var (lake, asked) = LakeThatKeepsTheQuestions();
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild", "--lake", lake);
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.IsFalse(run.Out.Contains("SEL5001", StringComparison.Ordinal), run.Out);
        StringAssert.Contains(await AnswersAsync(asked), "a path stays open");
    }

    private static async Task<string> AnswersAsync(string asked)
        => (await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("lake", ["env", "lean", "--json", asked], E2E.ProofRoot, TimeSpan.FromMinutes(10)))).StandardOutput;

    /// <summary>The jump to the last arm is taken, for example for the kind 0. An object with this kind is among the starts of the model (issue 166), so nothing has to be proven for it.</summary>
    [TestMethod]
    public async Task ArmsOfASwitchOverAFieldAreNotCalledUnreached()
    {
        var fixture = Fixture.Create("Mapping", """
            using Selvage;
            namespace Mapping;
            public enum Op { None, Not, Neg, Add, Sub, Mul, Div, Rem, Eq, Ne, Lt, Le, Gt, Ge, And, Or, BitAnd, BitOr, BitXor }
            public sealed class Node { public int Kind; public bool Integers; }
            public static class Map
            {
                [Verify]
                public static Op? Of(Node n)
                {
                    Spec.Requires(n != null);
                    Spec.Ensures((Op? r) => r.GetValueOrDefault() >= Op.None && r.GetValueOrDefault() <= Op.BitXor);
                    Spec.Ensures((Op? r) => (r.GetValueOrDefault() == Op.Add) == (n.Kind == 1) && (r.GetValueOrDefault() == Op.Sub) == (n.Kind == 2)
                        && (r.GetValueOrDefault() == Op.Mul) == (n.Kind == 3) && (r.GetValueOrDefault() == Op.Div) == (n.Kind == 4) && (r.GetValueOrDefault() == Op.Rem) == (n.Kind == 6));
                    Spec.Ensures((Op? r) => (r.GetValueOrDefault() == Op.And) == (n.Kind == 14) && (r.GetValueOrDefault() == Op.Or) == (n.Kind == 15)
                        && (r.GetValueOrDefault() == Op.BitAnd) == (n.Integers && n.Kind == 10) && (r.GetValueOrDefault() == Op.BitOr) == (n.Integers && n.Kind == 11)
                        && (r.GetValueOrDefault() == Op.BitXor) == (n.Integers && n.Kind == 12));
                    return n.Kind switch
                    {
                        1 => Op.Add, 2 => Op.Sub, 3 => Op.Mul, 16 => Op.Eq, 17 => Op.Ne, 20 => Op.Lt, 21 => Op.Le, 22 => Op.Gt, 23 => Op.Ge,
                        14 => Op.And, 15 => Op.Or, 4 => Op.Div, 6 => Op.Rem,
                        10 when n.Integers => Op.BitAnd, 11 when n.Integers => Op.BitOr, 12 when n.Integers => Op.BitXor,
                        _ => null,
                    };
                }
            }
            """);
        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");
        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "1 rule proven.");
        Assert.IsFalse(run.Out.Contains("SEL5001", StringComparison.Ordinal), run.Out);
    }

    /// <summary>
    /// What Lean says about a theorem that did not get through, whatever the tactics of the library need: the heartbeats are used up by a tactic of the test. This test also shows when
    /// another version of Lean no longer prints what a wrong answer rested on.
    /// </summary>
    [TestMethod]
    public async Task TheoremThatTheKernelNeverGotIsNotProven()
    {
        string[] names = ["lost", "stuck", "refused", "assumed", "proven"];
        var file = Path.Combine(E2E.NewDirectory("asked"), "asked.lean");
        await File.WriteAllTextAsync(file, """
            import Lean
            open Lean Meta Elab Tactic
            def Three (a : Nat) : Prop := a = 3
            def Follows (a : Nat) : Prop := ∀ b, Three b → Three a
            elab "exhaust" : tactic => do IO.addHeartbeats 1000000000
            elab "another" : tactic => do (← getMainGoal).assign (← mkEqRefl (mkNatLit 1))
            axiom four : Follows 4
            theorem lost : Follows 1 := by intro b h; exhaust; omega
            theorem stuck : Follows 1 := by intro b h; omega
            theorem refused : Follows 1 := by another
            theorem assumed : Follows 4 := four
            theorem proven : Follows 3 := by intro b h; rfl

            """.ReplaceLineEndings("\n") + string.Concat(names.Select(n => LeanRunner.Asking(n, n == "assumed" ? "Follows 4" : n == "proven" ? "Follows 3" : "Follows 1"))));
        var run = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("lake", ["env", "lean", "--json", file], E2E.ProofRoot, TimeSpan.FromMinutes(10)));
        StringAssert.Contains(run.StandardOutput, "'lost' does not depend on any axioms", run.StandardError);
        StringAssert.Contains(run.StandardOutput, "maximum number of heartbeats (200000) has been reached");
        bool Proven(string name, int number) => LeanRunner.Proves(run.StandardOutput, name, "Follows " + number.ToString(CultureInfo.InvariantCulture), ["propext"]);
        Assert.IsFalse(Proven("lost", 1), run.StandardOutput);
        Assert.IsFalse(Proven("stuck", 1), run.StandardOutput);
        Assert.IsFalse(Proven("refused", 1), run.StandardOutput);
        Assert.IsFalse(Proven("assumed", 4), run.StandardOutput);
        Assert.IsTrue(Proven("proven", 3), run.StandardOutput);
    }

    [TestMethod]
    public async Task RulesSideBySideGiveTheSameAsOneAfterTheOther()
    {
        // issue 168: two proven rules with hints, and later between them in the catalog one that is refuted.
        string With(string half) => Source("amount > 0L && amount < 1000L").Replace("return month > 3 ? 2 : 1;", $$"""
            return month > 3 ? 2 : 1;
                }

                [Verify]
                public static int Half(int month)
                {
                    Spec.Requires(month >= 1 && month <= 12);
                    Spec.Ensures((int r) => r >= 1 && r <= 2);
                    return month > 6 ? {{half}} : 1;
            """, StringComparison.Ordinal);
        var fixture = Fixture.Create("Fees", With("2"));
        async Task<string> Run(string workers, string name, int code)
        {
            var outDir = fixture.NewOut(name);
            var run = await Cli.RunAsync(new Dictionary<string, string?> { ["LEAN_NUM_THREADS"] = workers }, fixture.Args("verify", outDir));
            Assert.AreEqual(code, run.ExitCode, run.ToString());
            var rules = E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName))["rules"]!.AsArray()
                .SelectMany(r => r!["phases"]!.AsArray()).Select(p => (Name: (string)p!["name"]!, Start: (long)p["startMs"]!, End: (long)p["startMs"]! + (long)p["ms"]!)).ToList();
            var hints = rules.Where(p => p.Name == PhaseName.Hints).ToList();
            Assert.AreEqual(code == 0, hints.Count > 0);
            Assert.IsTrue(hints.All(h => rules.Where(p => p.Name == PhaseName.Lean).All(p => p.End <= h.Start)), "No search starts before the last proof has ended.");
            return run.Out.Replace(name, "", StringComparison.Ordinal);
        }

        var single = await Run("1", "single", 0);
        StringAssert.Contains(single, "SEL5001");
        Assert.AreEqual(single, await Run("3", "beside", 0));

        fixture.WriteSource(With("3"));
        var refuted = await Run("1", "refused", 2);
        StringAssert.Contains(refuted, "SEL2001");
        Assert.DoesNotContain("SEL5001", refuted);
        Assert.AreEqual(refuted, await Run("3", "together", 2));
    }

    // issue 461
    [TestMethod]
    public async Task SeveralRulesShareAProcessOfTheSearchAndKeepTheirHints()
    {
        const int rules = 8;
        var methods = Enumerable.Range(1, rules).Select(i => $$"""
                [Verify]
                public static int Fee{{i}}(int month)
                {
                    Spec.Requires(month >= 1 && month <= 12);
                    Spec.Ensures((int r) => r >= 0 && r <= {{i}});
                    if (month > {{(i == 1 ? 11 : 12)}})
                    {
                        return 0;
                    }

                    return {{i}};
                }
            """);
        var fixture = Fixture.Create("Fees", $$"""
            using Selvage;

            public static class Fees
            {
            {{string.Join("\n\n", methods)}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await Cli.RunAsync(new Dictionary<string, string?> { ["LEAN_NUM_THREADS"] = "2" }, fixture.Args("verify", outDir));

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        // The first method has a month that takes its branch, the others have none.
        var hints = E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!.Split('.')[^1], r => (r.Hints ?? []).Where(h => h.Code == "SEL5001").Select(h => h.Place.Line).ToList());
        for (var i = 1; i <= rules; i++)
        {
            CollectionAssert.AreEqual(i == 1 ? [] : new[] { 5 + (i - 1) * 13 + 7 }, hints[$"Fee{i}"], $"Fee{i}: " + run);
        }

        var phases = E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName))["rules"]!.AsArray().SelectMany(r => r!["phases"]!.AsArray()).ToList();
        int Processes(string phase) => phases.Where(p => (string)p!["name"]! == phase).Sum(p => (int)p!["processes"]!);
        Assert.AreEqual(rules, Processes(PhaseName.Lean), "A proof never shares its process (ADR-15).");
        Assert.AreEqual(2, Processes(PhaseName.Hints), "One for each place.");
        Assert.AreEqual(rules, phases.Count(p => (string)p!["name"]! == PhaseName.Hints), "Every rule says what its part took.");
    }

    // issue 168
    [TestMethod]
    public async Task SearchThatWasLeftOutIsMadeUpForWithAKeptProof()
    {
        var fixture = Fixture.Create("Fees", Source("amount > 0L && amount < 1000L"));
        var (outDir, file) = (fixture.NewOut(), Path.Combine(fixture.Directory, ProofIndex.FileName));
        async Task<string> Run(params string[] extra)
        {
            var run = await fixture.RunAsync("verify", outDir, ["--reuse", file, .. extra]);
            Assert.AreEqual(0, run.ExitCode, run.ToString());
            return run.Out;
        }

        bool Asked() => E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName))["rules"]!.AsArray().SelectMany(r => r!["phases"]!.AsArray()).Any(p => (string)p!["name"]! == PhaseName.Hints);
        Assert.DoesNotContain("SEL5001", await Run("--no-hints"));
        Assert.IsFalse(Asked());
        StringAssert.Contains(await Run(), "SEL5001");
        Assert.IsTrue(Asked());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.All(r => r.FreshProof == false));
        StringAssert.Contains(await Run(), "SEL5001");
        Assert.IsFalse(Asked(), "The search was complete.");
    }
}
