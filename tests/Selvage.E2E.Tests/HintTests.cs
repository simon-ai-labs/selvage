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

    /// <summary>In place of Lake: the real one gets every call, and the file with the questions for the hints stays under the second path.</summary>
    private static (string Lake, string Asked) LakeThatKeepsTheQuestions()
    {
        var directory = E2E.NewDirectory("asked");
        var asked = Path.Combine(directory, "asked.lean");
        if (OperatingSystem.IsWindows())
        {
            var command = Path.Combine(directory, "keep.cmd");
            File.WriteAllText(command, "@echo off\r\necho %*| findstr /e hints.lean >nul || goto lake\r\nfor %%a in (%*) do set last=%%~a\r\ncopy /y \"%last%\" \"%~dp0asked.lean\" >nul\r\n:lake\r\nlake %*\r\n");
            return (command, asked);
        }

        var script = Path.Combine(directory, "keep");
        File.WriteAllText(script, "#!/bin/sh\nfor last; do :; done\ncase \"$last\" in\n*hints.lean) cp \"$last\" \"$(dirname \"$0\")/asked.lean\" ;;\nesac\nexec lake \"$@\"\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return (script, asked);
    }

    /// <summary>
    /// <c>sel_never</c> starts with null in every static field, and no input finds that in one that always holds an object. Its runs would take the first branch and hide the hint,
    /// both for a result that is a number and for one that is none.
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

    [TestMethod]
    public async Task RulesSideBySideGiveTheSameAsOneAfterTheOther()
    {
        // Two proven rules with hints, and between them in the catalog one that is refuted.
        var source = Source("amount > 0L && amount < 1000L").Replace("return month > 3 ? 2 : 1;", """
            return month > 3 ? 2 : 1;
                }

                [Verify]
                public static int Half(int month)
                {
                    Spec.Requires(month >= 1 && month <= 12);
                    Spec.Ensures((int r) => r >= 1 && r <= 2);
                    return month > 6 ? 3 : 1;
            """, StringComparison.Ordinal);
        var fixture = Fixture.Create("Fees", source);
        async Task<string> Run(string workers, string name)
        {
            var run = await Cli.RunAsync(new Dictionary<string, string?> { ["LEAN_NUM_THREADS"] = workers }, fixture.Args("verify", fixture.NewOut(name)));
            Assert.AreEqual(2, run.ExitCode, run.ToString());
            return run.Out.Replace(name, "", StringComparison.Ordinal);
        }

        var single = await Run("1", "single");
        StringAssert.Contains(single, "SEL2001");
        StringAssert.Contains(single, "SEL5001");
        Assert.AreEqual(single, await Run("3", "beside"));
    }
}
