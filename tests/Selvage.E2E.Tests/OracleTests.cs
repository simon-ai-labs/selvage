namespace Selvage.E2E.Tests;

/// <summary>A violation that needs a relation between two inputs: the search does not find it, the solver names it and the DLL confirms it.</summary>
[TestClass]
public sealed class OracleTests
{
    private static string Source(string requires = "a >= 0L && a <= 1_000_000_000L && b >= 0L && b <= 1_000_000_000L", string body = "checked(a - b) != 4_321L || b < 100_000L") => $$"""
        using Selvage;
        namespace Rare;
        public static class Pair
        {
            [Verify]
            public static bool Rare(long a, long b)
            {
                Spec.Requires({{requires}});
                Spec.Ensures((bool r) => r);
                return {{body}};
            }
        }
        """;

    [TestMethod]
    public async Task InputsThatDependOnEachOtherAreFoundAndRunOnTheDll()
    {
        var fixture = Fixture.Create("Rare", Source());
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "SEL2001");
        var found = E2E.ReadResult(outDir).Results.Single().Counterexample!;
        Assert.AreEqual("sat-solver", found.Source);
        Assert.AreEqual("false", found.Actual);
        var (a, b) = (long.Parse(found.Args[0]), long.Parse(found.Args[1]));
        Assert.IsTrue(a - b == 4_321L && b >= 100_000L, run.ToString());
    }

    /// <summary>In place of Lake: it names a Lean that ends without a message for the proof file of a rule; everything else goes to the real ones.</summary>
    private static string LakeWhoseLeanCrashes(string says)
    {
        var directory = E2E.NewDirectory("crash");
        File.WriteAllText(Path.Combine(directory, "says.txt"), says);
        if (OperatingSystem.IsWindows())
        {
            var command = Path.Combine(directory, "crash.cmd");
            var crashing = Path.Combine(directory, "lean.cmd");
            File.WriteAllText(command, "@echo off\r\nif not \"%*\"==\"env\" goto lake\r\nlake env | findstr /v /b LEAN=\r\necho LEAN=" + crashing + "\r\nexit 0\r\n:lake\r\nlake %*\r\n");
            File.WriteAllText(crashing, "@echo off\r\necho %*| findstr /e hull.lean >nul || goto lean\r\ntype \"%~dp0says.txt\" 1>&2\r\nexit 134\r\n:lean\r\n\"%LEAN_SYSROOT%\\bin\\lean\" %*\r\n");
            return command;
        }

        var script = Path.Combine(directory, "crash");
        var lean = Path.Combine(directory, "lean");
        File.WriteAllText(script, $"#!/bin/sh\n[ \"$*\" = env ] || exec lake \"$@\"\nlake env | sed 's|^LEAN=.*|LEAN={lean}|'\n");
        File.WriteAllText(lean, "#!/bin/sh\ncase \"$*\" in\n*hull.lean) cat \"$(dirname \"$0\")/says.txt\" >&2; exit 134 ;;\nesac\nexec \"$LEAN_SYSROOT/bin/lean\" \"$@\"\n");
        foreach (var file in new[] { script, lean })
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return script;
    }

    /// <summary>The proof passed the memory that Lean may use, and Lean could not say so in its output. That is about the rule and no failure of the tool.</summary>
    // issue 575
    [TestMethod]
    public async Task RuleThatNeedsTooMuchMemoryIsOpenAndHidesNoCounterexample()
    {
        const string says = "libc++abi: terminating due to uncaught exception of type lean::memory_exception: excessive memory consumption detected at 'interpreter' (potential solution: increase memory consumption threshold)\n";
        var fixture = Fixture.Create("Large", Source() + """

            public static class Single
            {
                [Verify]
                public static long Same(long a)
                {
                    Spec.Ensures((long r) => r == a);
                    return a;
                }
            }
            """);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--lake", LakeWhoseLeanCrashes(says));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "Code.cs(16,24): error SEL3002: Method Same is not proven. The proof needs more memory than the prover may use.");
        var results = E2E.ReadResult(outDir).Results;
        Assert.AreEqual(Codes.Refuted, results.Single(r => r.Title == "Rare").Code, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, results.Single(r => r.Title == "Same").Status);

        var check = await fixture.RunAsync("check", outDir);
        StringAssert.Contains(check.Out, "SEL3002", "The decision from the evidence says the same as the run.");
    }

    [TestMethod]
    public async Task CrashOfLeanIsExplainedAndHidesNoCounterexample()
    {
        const string says = "libc++abi: terminating due to uncaught exception of type lean::throwable: deep recursion was detected at 'interpreter'\n2\n3\n4\nlast\n";
        const string said = "Lean exited with code 134: libc++abi: terminating due to uncaught exception of type lean::throwable: deep recursion was detected at 'interpreter' | 2 | 3 | 4 ... (all of it is in lean.stderr.txt in the output directory of the rule)";
        var fixture = Fixture.Create("Rare", Source() + """

            public static class Single
            {
                [Verify]
                public static long Same(long a)
                {
                    Spec.Ensures((long r) => r == a);
                    return a;
                }
            }
            """);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--lake", LakeWhoseLeanCrashes(says));

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, $"Code.cs(16,24): error SEL4010: Method Same cannot be checked. {said}{Environment.NewLine}");
        var results = E2E.ReadResult(outDir).Results;
        var refuted = results.Single(r => r.Title == "Rare");
        Assert.AreEqual(Codes.Refuted, refuted.Code, run.ToString());
        Assert.AreEqual("sat-solver", refuted.Counterexample!.Source);
        var crashed = results.Single(r => r.Title == "Same");
        Assert.AreEqual(ResultStatus.Error, crashed.Status);
        var directory = Path.Combine(E2E.ProfileDirectory(outDir), crashed.Rule);
        Assert.AreEqual(says, File.ReadAllText(Path.Combine(directory, "lean.stderr.txt")));
        Assert.AreEqual(134, E2E.ReadJson(Path.Combine(directory, "lean.raw.json"))["exitCode"]!.GetValue<int>());

        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, check.ToString());
        StringAssert.Contains(check.Out, said, "The decision from the evidence says the same as the run.");
    }

    [TestMethod]
    public async Task NoAnswerOfTheSolverLeavesTheRuleOpen()
    {
        // True, but that a square divided by 4 never leaves 2 is not known; that the solver finds nothing is not said and proves nothing.
        var fixture = Fixture.Create("Rare", Source("a >= 0L && a <= 1000L && b >= 0L && b <= 1000L", "checked((a - b) * (a - b)) % 4L != 2L"));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Unknown, E2E.ReadResult(outDir).Results.Single().Status);
    }
}
