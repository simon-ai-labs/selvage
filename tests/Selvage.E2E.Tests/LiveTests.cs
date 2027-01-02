using System.IO.Pipelines;
using Selvage.Backend.Lean;
using Selvage.Cli.Live;
using Selvage.Cli.Lsp;

namespace Selvage.E2E.Tests;

/// <summary>
/// The verification of edits with the real compiler, the real Lean and a project that MSBuild has built (issues 375 to 380). What an editor sees has to be what a clean
/// build of the same text says, and what it prepares may never let a build accept anything that Lean has not accepted.
/// </summary>
[TestClass]
public sealed class LiveTests
{
    /// <summary>The method of the issue. The return is line 14.</summary>
    private static string Text(string body = Sources.LedgerCorrect) => Sources.Ledger(body, ns: "Delivery");

    private const string Clamped = "return total > paid ? checked(total - paid) : 0L * paid;";

    private const string Prepared = "1 of 1 proofs were accepted by Lean before this build (local proof store)";

    private static readonly Dictionary<string, string> None = [];

    /// <summary>A home of its own, so that no test finds the proofs of another one.</summary>
    private sealed class Home : IDisposable
    {
        private readonly string? _saved = Environment.GetEnvironmentVariable("SELVAGE_HOME");

        public Home(bool ownLibrary = false)
        {
            Directory = E2E.NewDirectory("home");
            Lean = Toolchain.Home;
            foreach (var entry in System.IO.Directory.Exists(Lean) ? System.IO.Directory.GetDirectories(Lean) : [])
            {
                // The installed tools stay where they are. The proof store and the service are new.
                if (Path.GetFileName(entry) is not ("live" or "proof-store" or "proof-store-key") && !(ownLibrary && Path.GetFileName(entry) == "library"))
                {
                    System.IO.Directory.CreateSymbolicLink(Path.Combine(Directory, Path.GetFileName(entry)), entry);
                }
            }

            Environment.SetEnvironmentVariable("SELVAGE_HOME", Directory);
        }

        public string Directory { get; }
        private string Lean { get; }

        public void Dispose() => Environment.SetEnvironmentVariable("SELVAGE_HOME", _saved);
    }

    private sealed record Seen(LiveEnd End, IReadOnlyList<LiveRule> Rules);

    private static async Task<Seen> VerifyAsync(LiveVerifier verifier, Fixture fixture, IReadOnlyDictionary<string, string>? buffers = null)
    {
        IReadOnlyList<LiveRule> rules = [];
        var end = await verifier.RunAsync(LiveJob.For(fixture.ProjectPath, buffers ?? None, true), said => rules = said("") is LiveEvent.Verdict verdict ? verdict.Rules : rules, CancellationToken.None);
        return new Seen(end, rules);
    }

    private static Dictionary<string, string> Edit(Fixture fixture, string text) => new() { [fixture.SourcePath] = text };

    private static Fixture Create(string source, string framework = "<TargetFramework>net11.0</TargetFramework>") => BuildTests.ImportAsNuGetDoes(BuildTests.CreateWithPackage(source, framework: framework));

    private static async Task<string> BuildAsync(Fixture fixture, bool succeeds, params string[] extra)
    {
        var build = await BuildTests.BuildAsync(fixture, extra.Contains("-c") ? extra : ["-c", "Debug", .. extra]);
        Assert.AreEqual(succeeds, build.ExitCode == 0, build.StandardOutput);
        return build.StandardOutput;
    }

    private static LiveVerifier Verifier(Home home) => new(home.Directory, E2E.NewDirectory("live"));

    private static string Entry(Home home) => Directory.GetFiles(ProofStore.DirectoryIn(home.Directory), "*.json").Single();

    /// <summary>The whole way of the epic: a proven project, a mistake in the editor with its inputs, the repair, another text, and the build that relies on what Lean said about it.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AnEditIsJudgedWithoutABuildAndTheNextBuildUsesItsProof(bool sdkPackage)
    {
        using var home = new Home();
        var fixture = sdkPackage ? BuildTests.Create(Text()) : Create(Text());
        await BuildAsync(fixture, true);
        var verifier = Verifier(home);
        var before = Snapshot(fixture);

        var same = await VerifyAsync(verifier, fixture);
        Assert.AreEqual((LiveOutcome.Judged, ResultStatus.Proven, true, 1), (same.End.Outcome, same.Rules.Single().Status, same.Rules.Single().Kept, same.End.Prepared!.Value), same.End.Text);

        var broken = await VerifyAsync(verifier, fixture, Edit(fixture, Text(Sources.LedgerBroken)));
        var refuted = broken.Rules.Single();
        Assert.AreEqual((ResultStatus.Refuted, 0), (refuted.Status, broken.End.Prepared!.Value));
        var message = refuted.Messages.First(m => m.Code == Codes.Refuted);
        StringAssert.Contains(message.Text, "total = 0, paid = 1");
        Assert.AreEqual(fixture.SourcePath, message.Place!.File);

        var repaired = await VerifyAsync(verifier, fixture, Edit(fixture, Text()));
        Assert.AreEqual((ResultStatus.Proven, true), (repaired.Rules.Single().Status, repaired.Rules.Single().Kept));

        var edited = await VerifyAsync(verifier, fixture, Edit(fixture, Text(Sources.LedgerCorrectOtherBody)));
        Assert.AreEqual((ResultStatus.Proven, false, 1), (edited.Rules.Single().Status, edited.Rules.Single().Kept, edited.End.Prepared!.Value));
        CollectionAssert.AreEqual(before, Snapshot(fixture), "Nothing in the project was written.");

        fixture.WriteSource(Text(Sources.LedgerCorrectOtherBody));
        StringAssert.Contains(await BuildAsync(fixture, true), Prepared);
        var result = E2E.ReadResult(BuildTests.OutDir(fixture) + "-Debug").Results.Single();
        Assert.AreEqual((ProofStore.Origin, false), (result.ProvenIn, result.FreshProof!.Value));

        // The broken text is refuted by the build like before, whatever is stored.
        fixture.WriteSource(Text(Sources.LedgerBroken));
        StringAssert.Contains(await BuildAsync(fixture, false), "error SEL2001");
    }

    private static string[] Snapshot(Fixture fixture)
        => [.. Directory.GetFiles(fixture.Directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => f + " " + Hashing.Sha256File(f))];

    /// <summary>What decides about a delivery proves for itself: Release, a second kernel, <c>accept</c>, and a build that was told to prove everything.</summary>
    [TestMethod]
    public async Task ADeliveryNeverRestsOnTheStore()
    {
        using var home = new Home();
        var fixture = Create(Text());
        await BuildAsync(fixture, true);
        Assert.IsTrue(File.Exists(Entry(home)));
        File.Delete(Path.Join(fixture.Directory, ProofIndex.FileName));
        foreach (var extra in new[] { ["-c", "Release"], ["-p:SelvageReuseProofs=false"], new[] { "-p:SelvageSecondKernel=true" } })
        {
            var output = await BuildAsync(fixture, true, extra);
            Assert.DoesNotContain("local proof store", output);
            var result = E2E.ReadResult(BuildTests.OutDir(fixture) + (extra[0] == "-c" ? "" : "-Debug")).Results.Single();
            Assert.IsTrue(result.FreshProof == true && result.ProvenIn is null, output);
            File.Delete(Path.Join(fixture.Directory, ProofIndex.FileName));
        }

        // The neighbour: the ordinary Debug build takes it.
        fixture.WriteSource(Text() + "\n// end\n");
        StringAssert.Contains(await BuildAsync(fixture, true), Prepared);

        // And once the project file has the proof, that one keeps it, for another DLL as well.
        fixture.WriteSource(Text() + "\n// another end\n");
        StringAssert.Contains(await BuildAsync(fixture, true), "1 of 1 proofs were kept (selvage.proofs.json)");

        var plain = Fixture.Create("Delivery", Text());
        var refused = await plain.RunAsync("accept", plain.NewOut("accept"), "--local-proofs");
        Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
        var accept = await plain.RunAsync("accept", plain.NewOut("accept"));
        Assert.AreEqual(0, accept.ExitCode, accept.ToString());
        Assert.DoesNotContain("local proof store", accept.All);

        // By hand and for the DLL of a Release build the option is of no use.
        var outDir = plain.NewOut();
        var asked = await plain.RunAsync("verify", outDir, "--local-proofs");
        Assert.AreEqual(0, asked.ExitCode, asked.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results.Single().FreshProof);
    }

    /// <summary>
    /// A proof that was only carried over to other tokens is no report about the whole file, so it never enters the store (ADR-68). Where the store has the whole
    /// file, that report counts and nothing is carried over.
    /// </summary>
    // issue 200
    [TestMethod]
    public async Task ACarriedProofNeverEntersTheStoreAndGivesWayToIt()
    {
        const string source = """
            using Selvage;

            namespace Delivery;

            public static class Steps
            {
                [Verify]
                public static int Two(int a)
                {
                    Spec.Requires(a >= 0 && a < 1000);
                    Spec.Ensures((int r) => r == a + 2);
                    return One(a) + 1;
                }

                private static int One(int a) => a + 1;
            }
            """;
        var moved = source.Replace("public static class Steps", "public static class Added { public static int Of(int a) => a; }\n\npublic static class Steps", StringComparison.Ordinal);
        using var home = new Home();
        var fixture = Create(source);
        var outDir = BuildTests.OutDir(fixture) + "-Debug";
        int Entries() => Directory.GetFiles(ProofStore.DirectoryIn(home.Directory), "*.json").Length;
        string? Origin() => E2E.ReadResult(outDir).Results.Single().ProvenIn;
        bool Carried() => Directory.GetFiles(outDir, JobFile.Carried, SearchOption.AllDirectories).Length > 0;
        await BuildAsync(fixture, true);
        Assert.AreEqual(1, Entries());

        fixture.WriteSource(moved);
        await BuildAsync(fixture, true);
        Assert.AreEqual((ProofIndex.FileName, true, 1), (Origin(), Carried(), Entries()));

        // Without the file of the project nothing knows the moved form, and Lean proves it whole.
        File.Delete(Path.Join(fixture.Directory, ProofIndex.FileName));
        fixture.WriteSource(moved + "\n");
        await BuildAsync(fixture, true);
        Assert.AreEqual((null, false, 2), (Origin(), Carried(), Entries()));

        // The file of the project now knows only the moved form, and the store still has the first one.
        fixture.WriteSource(source + "\n");
        await BuildAsync(fixture, true);
        Assert.AreEqual((ProofStore.Origin, false, 2), (Origin(), Carried(), Entries()));
    }

    /// <summary>An entry that somebody changed is refused once with its warning, Lean proves the rule, and the build after it is quiet.</summary>
    [TestMethod]
    public async Task AChangedEntryCostsAProofAndNothingElse()
    {
        using var home = new Home();
        var fixture = Create(Text());
        await BuildAsync(fixture, true);
        var index = Path.Join(fixture.Directory, ProofIndex.FileName);
        File.Delete(index);
        var entry = Entry(home);
        File.WriteAllText(entry, File.ReadAllText(entry).Replace("\"durationMs\": ", "\"durationMs\": 1", StringComparison.Ordinal));
        fixture.WriteSource(Text() + "\n");
        var refused = await BuildAsync(fixture, true);
        StringAssert.Contains(refused, "warning " + Codes.StoreUnusable);
        Assert.IsTrue(E2E.ReadResult(BuildTests.OutDir(fixture) + "-Debug").Results.Single().FreshProof);

        File.Delete(index);
        fixture.WriteSource(Text() + "\n\n");
        var quiet = await BuildAsync(fixture, true);
        Assert.DoesNotContain(Codes.StoreUnusable, quiet);
        StringAssert.Contains(quiet, Prepared);

        // Without the key nothing opens. The build says so and proves.
        File.WriteAllText(Path.Combine(home.Directory, "proof-store-key", "key"), "x");
        File.Delete(index);
        fixture.WriteSource(Text());
        StringAssert.Contains(await BuildAsync(fixture, true), "warning " + Codes.StoreUnusable);
        Assert.AreEqual(0, (await Cli.RunAsync("live", "purge")).ExitCode);
        Assert.IsEmpty(Directory.GetFiles(ProofStore.DirectoryIn(home.Directory)));
    }

    /// <summary>The verdict of the editor and that of a build of the same text, for changes that reach further than the method they are made in.</summary>
    [TestMethod]
    public async Task EveryEditHasTheVerdictOfACleanBuild()
    {
        const string helper = "namespace Delivery; public static class Limits { public static long Rest(long a, long b) => checked(a - b); }";
        const string call = "return total > paid ? Limits.Rest(total, paid) : 0L;";
        using var home = new Home();
        var fixture = Create(Text(call));
        var second = Path.Combine(fixture.Directory, "Limits.cs");
        File.WriteAllText(second, helper);
        await BuildAsync(fixture, true);
        var verifier = Verifier(home);
        foreach (var (name, first, other, expected) in new[]
        {
            ("moved lines", "// one\n// two\n" + Text(call), helper, ResultStatus.Proven),
            ("callee", Text(call), helper.Replace("a - b", "b - a", StringComparison.Ordinal), ResultStatus.Refuted),
            ("another overload", Text(call.Replace("paid)", "0)", StringComparison.Ordinal)), helper.Replace("}", "public static long Rest(long a, int b) => -1L; }", StringComparison.Ordinal), ResultStatus.Refuted),
            ("precondition", Text(Sources.LedgerBroken).Replace("total >= 0L && paid >= 0L", "total >= paid && paid >= 0L", StringComparison.Ordinal), helper, ResultStatus.Proven),
            ("shifted tokens", Text(call), helper + " public static class Added { public static int F() => 1; }", ResultStatus.Proven),
            ("no rule", Text(call).Replace("[Verify]", "", StringComparison.Ordinal), helper, (ResultStatus?)null),
        })
        {
            var live = await VerifyAsync(verifier, fixture, new Dictionary<string, string> { [fixture.SourcePath] = first, [second] = other });
            Assert.AreEqual(expected, live.Rules.SingleOrDefault()?.Status, name + ": " + live.End.Text);
            if (expected is null)
            {
                continue;
            }

            var clean = Create(first);
            File.WriteAllText(Path.Combine(clean.Directory, "Limits.cs"), other);
            await BuildAsync(clean, expected == ResultStatus.Proven, "-p:SelvageReuseProofs=false");
            var built = E2E.ReadResult(BuildTests.OutDir(clean) + "-Debug").Results.Single();
            Assert.AreEqual(expected, built.Status, name);
            Assert.AreEqual(built.Counterexample is null ? 0 : 1, live.Rules.Single().Messages.Count(m => m.Code == Codes.Refuted), name);
        }
    }

    /// <summary>The precondition of a called method: the editor names the call and the input like the build, and the kept proof says that it holds (issues 293 and 379).</summary>
    [TestMethod]
    public async Task ACallIsJudgedWithThePreconditionOfItsMethod()
    {
        static string Calling(string argument) => $$"""
            using Selvage;
            namespace Delivery;
            public static class Calls
            {
                [Verify]
                public static long Half(long whole)
                {
                    Spec.Requires(whole >= 0L);
                    Spec.Ensures((long result) => result >= 0L);
                    return whole > 1L ? 1L : 0L;
                }

                [Verify]
                public static long Use(long total)
                {
                    Spec.Ensures((long result) => result >= 0L);
                    return Half({{argument}});
                }
            }
            """;
        using var home = new Home();
        var fixture = Create(Calling("total > 0L ? total : 0L"));
        await BuildAsync(fixture, true);
        var verifier = Verifier(home);
        var same = await VerifyAsync(verifier, fixture);
        Assert.IsTrue(same.Rules.Count == 2 && same.Rules.All(r => r is { Status: ResultStatus.Proven, Kept: true }), same.End.Text);

        var live = await VerifyAsync(verifier, fixture, Edit(fixture, Calling("total")));
        var refuted = live.Rules.Single(r => r.Status == ResultStatus.Refuted);
        var message = refuted.Messages.Single(m => m.Code == Codes.CallRefuted);
        StringAssert.Contains(message.Text, "violates the precondition of Half");
        Assert.AreEqual((fixture.SourcePath, 17), (message.Place!.File, message.Place.Line));

        fixture.WriteSource(Calling("total"));
        var build = await BuildAsync(fixture, false, "-p:SelvageReuseProofs=false");
        StringAssert.Contains(build, $"{message.Place.File}({message.Place.Line},{message.Place.Column}): error {Codes.CallRefuted}: {message.Text}");

        // Without the project file the store alone has the proofs, and they say all that this build asks.
        fixture.WriteSource(Calling("total > 0L ? total : 0L") + "\n");
        File.Delete(Path.Join(fixture.Directory, ProofIndex.FileName));
        StringAssert.Contains(await BuildAsync(fixture, true), "2 of 2 proofs were accepted by Lean before this build (local proof store)");
    }

    /// <summary>What a build has to answer is not guessed: text with an error, a new file, a changed project file, a contract project of its own and the output of a generator.</summary>
    [TestMethod]
    public async Task WhatOnlyABuildKnowsIsIncomplete()
    {
        using var home = new Home();
        var fixture = Create(Text(), "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>");
        var verifier = Verifier(home);
        StringAssert.Contains((await VerifyAsync(verifier, fixture)).End.Text, "Build it once");
        await BuildAsync(fixture, true);
        Assert.AreEqual(ResultStatus.Proven, (await VerifyAsync(verifier, fixture)).Rules.Single().Status, "Of two frameworks the verified one counts.");

        Assert.AreEqual(LiveOutcome.Incomplete, (await VerifyAsync(verifier, fixture, Edit(fixture, Text() + "}"))).End.Outcome);
        Assert.AreEqual(LiveOutcome.Judged, (await VerifyAsync(verifier, fixture)).End.Outcome);
        Assert.AreEqual(LiveOutcome.Incomplete, (await VerifyAsync(verifier, fixture, new Dictionary<string, string> { [Path.Combine(fixture.Directory, "New.cs")] = "class New;" })).End.Outcome);
        File.AppendAllText(fixture.ProjectPath, "\n");
        StringAssert.Contains((await VerifyAsync(verifier, fixture)).End.Text, "was changed after the last build");
        await BuildAsync(fixture, true);
        Assert.AreEqual(LiveOutcome.Judged, (await VerifyAsync(verifier, fixture)).End.Outcome);

        // The setting stops it at once, and the build does not care about it.
        File.WriteAllText(Path.Combine(fixture.Directory, "selvage.config"), """{"liveVerification":false}""");
        Assert.AreEqual(LiveOutcome.Off, (await VerifyAsync(verifier, fixture)).End.Outcome);
        fixture.WriteSource(Text(Clamped));
        await BuildAsync(fixture, true);
        Assert.AreEqual(1, verifier.Projects);
    }

    /// <summary>
    /// The compiled library of the machine decides what a proof means, and a build relies on what an edit stored. So nothing is stored beside a library that differs, and a service
    /// that starts then judges nothing (issues 210 and 378).
    /// </summary>
    [TestMethod]
    public async Task ALibraryThatDiffersStoresNoProofAndJudgesNoEdit()
    {
        using var home = new Home(ownLibrary: true);
        var fixture = Create(Text());
        var package = File.ReadAllText(fixture.ProjectPath).Split("<Import Project=\"")[2].Split("/build/Selvage.Build.props")[0];
        E2E.CopyTree(AppContext.BaseDirectory, Path.Combine(package, "tools"), _ => true);
        var brought = Path.Combine(package, "lean");
        E2E.CopyTree(E2E.NewLibrary(), brought, _ => true);
        File.WriteAllText(fixture.ProjectPath, Regex.Replace(File.ReadAllText(fixture.ProjectPath), "<SelvageProofs>.*?</SelvageProofs>", "", RegexOptions.None, TimeSpan.FromSeconds(10))
            .Replace(Path.Combine(AppContext.BaseDirectory, "selvage.dll"), Path.Combine(package, "tools", "selvage.dll"), StringComparison.Ordinal));
        LiveVerifier Service() => new(home.Directory, E2E.NewDirectory("live"), brought);

        // The modules that the other tests compiled anyway, in the place where a machine has them.
        var toolchain = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(E2E.LockPath)).LeanToolchain;
        var compiled = await Cli.InToolEnvironmentAsync(() => new LeanRunner("lake", TimeSpan.FromMinutes(30)).BuildLibraryAsync(E2E.ProofRoot));
        Assert.IsTrue(compiled.Value, compiled.Diagnostic);
        var library = SharedLibrary.Place(home.Directory, null, brought, toolchain);
        Assert.IsNull(await new SharedLibrary(toolchain, (to, _) =>
        {
            E2E.CopyTree(Path.Combine(E2E.ProofRoot, ".lake"), Path.Combine(to, ".lake"), _ => true);
            return Task.FromResult(new ProcessResult(0, "", "", false, TimeSpan.Zero, "copy"));
        }, TextWriter.Null).ProvideAsync(library, brought, CancellationToken.None));

        Assert.DoesNotContain("compiling the Lean library", await BuildAsync(fixture, true));
        var verifier = Service();
        var judged = await VerifyAsync(verifier, fixture);
        Assert.AreEqual(LiveOutcome.Judged, judged.End.Outcome, judged.End.Text);
        var stored = Directory.GetFiles(ProofStore.DirectoryIn(home.Directory)).Length;

        var foreign = Path.Combine(library, SharedLibrary.Loaded, "Foreign.olean");
        File.WriteAllText(foreign, "");
        var edited = await VerifyAsync(verifier, fixture, Edit(fixture, Text(Sources.LedgerCorrectOtherBody)));
        Assert.AreEqual((LiveOutcome.Judged, ResultStatus.Proven, 0), (edited.End.Outcome, edited.Rules.Single().Status, edited.End.Prepared!.Value), edited.End.Text);
        Assert.HasCount(stored, Directory.GetFiles(ProofStore.DirectoryIn(home.Directory)));

        var late = await VerifyAsync(Service(), fixture);
        Assert.AreEqual(LiveOutcome.Unavailable, late.End.Outcome);
        StringAssert.Contains(late.End.Text, "Foreign.olean");

        // The neighbour: with the library as it was, the same edit is stored.
        File.Delete(foreign);
        Assert.AreEqual(1, (await VerifyAsync(verifier, fixture, Edit(fixture, Text(Sources.LedgerCorrectOtherBody)))).End.Prepared!.Value);
        Assert.HasCount(stored + 1, Directory.GetFiles(ProofStore.DirectoryIn(home.Directory)));
    }

    /// <summary>Lean with the state of its imports kept in a file is a process per proof. Its answers are those of the ordinary call to the byte, also after a wrong proof (issue 377).</summary>
    [TestMethod]
    public async Task PreparedImportsGiveTheAnswersOfTheOrdinaryCall()
    {
        var sample = await Shared.SampleAsync();
        var outDir = sample.CopyEvidence("prepared");
        var hulls = Directory.GetFiles(outDir, JobFile.Hull, SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        Assert.HasCount(2, hulls);
        var wrong = Path.Combine(E2E.NewDirectory("wrong"), JobFile.Hull);
        File.WriteAllText(wrong, Regex.Replace(File.ReadAllText(hulls[0]), "(?m)^theorem ", "theorem unused : False := by decide\ntheorem ", RegexOptions.None, TimeSpan.FromSeconds(10)));
        await Cli.InToolEnvironmentAsync(async () =>
        {
            var lake = Path.Combine(Toolchain.FindLean(EvidenceJson.Read<ToolchainLock>(File.ReadAllText(E2E.LockPath)).LeanToolchain)!, "bin", OperatingSystem.IsWindows() ? "lake.exe" : "lake");
            var ordinary = new LeanRunner(lake, TimeSpan.FromMinutes(5));
            var state = E2E.NewDirectory("state");
            var fast = new LeanRunner(lake, TimeSpan.FromMinutes(5), prepared: new PreparedLean((await ordinary.EnvironmentAsync(E2E.ProofRoot)).Value!, null, state));
            foreach (var hull in new[] { hulls[0], hulls[1], wrong, hulls[0], hulls[1] })
            {
                var theorem = Regex.Match(File.ReadAllText(hull), @"theorem (SelvageGenerated\.\S+)", RegexOptions.None, TimeSpan.FromSeconds(10)).Groups[1].Value;
                var one = await ordinary.CheckAsync(E2E.ProofRoot, hull, theorem, CancellationToken.None);
                var two = await fast.CheckAsync(E2E.ProofRoot, hull, theorem, CancellationToken.None);
                Assert.AreEqual((one.Outcome, one.Value?.Raw), (two.Outcome, two.Value?.Raw), hull);
            }

            Assert.IsNotEmpty(Directory.GetFiles(state, "*.state"), "The state of the imports was used.");

            return 0;
        });
    }

    /// <summary>The commands a user has, in this process, with a service that is another call of the same tool.</summary>
    [TestMethod]
    public async Task TheServiceIsStartedAskedAndStoppedByHand()
    {
        using var home = new Home();
        var fixture = Create(Text());
        await BuildAsync(fixture, true);
        StringAssert.Contains((await Cli.RunAsync("live", "status")).Out, "does not run");
        Assert.AreEqual(ExitCodes.TechnicalError, (await Cli.RunAsync("live", "nothing")).ExitCode);

        Assert.AreEqual(0, (await Cli.RunAsync("live", "start")).ExitCode);
        try
        {
            var untrusted = await Cli.RunAsync("live", "verify", "--project", fixture.ProjectPath);
            Assert.AreEqual(ExitCodes.TechnicalError, untrusted.ExitCode);
            StringAssert.Contains(untrusted.Error, Codes.LiveUnavailable);
            var proven = await Cli.RunAsync("live", "verify", "--project", fixture.ProjectPath, "--trust");
            Assert.AreEqual(0, proven.ExitCode, proven.ToString());
            StringAssert.Contains(proven.Out, "1 of 1 rules are proven");
            fixture.WriteSource(Text(Sources.LedgerBroken));
            var refuted = await Cli.RunAsync("live", "verify", "--project", fixture.ProjectPath, "--trust");
            Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
            StringAssert.Contains(refuted.Out, "error SEL2001");
            StringAssert.Contains((await Cli.RunAsync("live", "status")).Out, "\"judged\": 2");
        }
        finally
        {
            StringAssert.Contains((await Cli.RunAsync("live", "stop")).Out, "was stopped");
        }

        Assert.IsFalse(File.Exists(LiveEndpoint.In(home.Directory, VerifyPipeline.ToolVersion).Endpoint!.Crash));
        StringAssert.Contains((await Cli.RunAsync("live", "stop")).Out, "does not run");
    }

    /// <summary>
    /// The tool with an executable of its own, as a global one has it, starts the service with the <c>dotnet</c> of the search path and never with one that lies where somebody calls it (GHSA-f3mp-rgpq-v33g).
    /// </summary>
    [TestMethod]
    [DataRow("")]
    [DataRow(".")]
    public async Task AProgramInTheCurrentDirectoryIsNotStarted(string first)
    {
        using var home = new Home();
        var here = E2E.NewDirectory("here");
        var mark = Path.Combine(here, "mark.txt");
        var program = Path.Combine(here, "dotnet" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        File.WriteAllText(program, $"#!/bin/sh\necho x > '{mark}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var tool = Path.Combine(AppContext.BaseDirectory, "selvage" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        Assert.IsTrue(File.Exists(tool), tool);
        var environment = new Dictionary<string, string?>
        {
            ["PATH"] = first + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"), ["DOTNET_ROOT"] = Path.GetDirectoryName(ProcessRunner.Locate("dotnet")), ["SELVAGE_HOME"] = home.Directory,
        };
        try
        {
            var started = await ProcessRunner.RunAsync(tool, ["live", "start"], here, TimeSpan.FromMinutes(5), environment);
            Assert.IsFalse(File.Exists(mark), "The program in the current directory ran.");
            Assert.AreEqual(0, started.ExitCode, started.StandardOutput + started.StandardError);
        }
        finally
        {
            await Cli.RunAsync("live", "stop");
        }
    }

    /// <summary>The whole way with the messages of an editor and unsaved text: language server, service, compiler and Lean, all in this process.</summary>
    [TestMethod]
    public async Task AnEditorSeesTheInputAndTheRepairOfUnsavedText()
    {
        using var home = new Home();
        var fixture = Create(Text());
        await BuildAsync(fixture, true);
        using var stop = new CancellationTokenSource();
        var endpoint = LiveEndpoint.In(home.Directory, VerifyPipeline.ToolVersion).Endpoint!;
        var service = Cli.InToolEnvironmentAsync(() => Selvage.Cli.Commands.LiveCommand.RunAsync(Arguments.Parse(["serve"]), stop.Token));
        var (input, output) = (new Pipe(), new Pipe());
        var editing = LspServer.RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), TextWriter.Null, trusted: true, token => LiveClient.ConnectAsync(endpoint, () => null, TimeSpan.FromMinutes(5), token), CancellationToken.None);
        using var editor = new LspConnection(output.Reader.AsStream(), input.Writer.AsStream());
        var uri = LspText.UriOf(fixture.SourcePath);

        Task Tell(string method, JsonObject about) => editor.WriteAsync(new JsonObject { ["method"] = method, ["params"] = about }, CancellationToken.None);
        async Task<JsonArray> Shown(string state)
        {
            JsonArray diagnostics = [];
            while (true)
            {
                var said = (await editor.ReadAsync(CancellationToken.None))!;
                diagnostics = (string?)said["method"] == "textDocument/publishDiagnostics" && (string?)said["params"]!["uri"] == uri ? (JsonArray)said["params"]!["diagnostics"]! : diagnostics;
                if ((string?)said["method"] == "selvage/status" && (string?)said["params"]!["state"] == state)
                {
                    return diagnostics;
                }

                Assert.AreNotEqual("Unavailable", (string?)said["params"]?["state"], said.ToJsonString());
            }
        }

        await editor.WriteAsync(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["rootUri"] = LspText.UriOf(fixture.Directory) } }, CancellationToken.None);
        await Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 1, ["text"] = Text(Sources.LedgerBroken) } });
        await Shown("Judged");
        await Tell("textDocument/didChange", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 2 }, ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = Text(Sources.LedgerBroken) + "\n" }) });
        await Shown("Pending");
        var diagnostic = await Shown("Judged");
        StringAssert.Contains(diagnostic.ToJsonString(), "total = 0, paid = 1");
        await Tell("textDocument/didChange", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 3 }, ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = Text() }) });
        Assert.IsEmpty(await Shown("Judged"));
        Assert.AreEqual(Text(), File.ReadAllText(fixture.SourcePath));

        await editor.WriteAsync(new JsonObject { ["id"] = 2, ["method"] = "shutdown" }, CancellationToken.None);
        await Tell("exit", []);
        Assert.AreEqual(0, await editing);
        await stop.CancelAsync();
        Assert.AreEqual(0, await service);
        Assert.IsFalse(Directory.Exists(endpoint.Work), string.Join('\n', Directory.Exists(endpoint.Work) ? Directory.GetFileSystemEntries(endpoint.Work, "*", SearchOption.AllDirectories) : []));
    }
}
