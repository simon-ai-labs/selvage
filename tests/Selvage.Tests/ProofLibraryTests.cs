namespace Selvage.Tests;

/// <summary>
/// The library in <c>--proofs</c> has to be the one of the tool, because it defines what a rule means. No test needs Lean: a run with
/// another library stops before it, and the neighbouring cases name a tool that does not exist or a stand-in. The same holds for a run with
/// an SDK that the toolchain lock does not admit.
/// </summary>
[TestClass]
public sealed class ProofLibraryTests
{
    private const string ProfileName = "net11-release";
    private const string Expr = "Selvage/Expr.lean";
    private const string Original = "-- One.\ndef a := 1\n";

    private static readonly string LeanVersion = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json"))).LeanToolchain.Split(":v")[1];

    private TempDirectory _directory = null!;
    private string _lock = "";

    [TestInitialize]
    public void WriteLibraryAndPackage()
    {
        _directory = new TempDirectory();
        _lock = Repo.LockWithTheSdkOf(_directory.Path, _directory.Path);
        foreach (var directory in new[] { Library, Proofs })
        {
            Directory.CreateDirectory(Path.Combine(directory, "Selvage"));
            File.WriteAllText(Path.Combine(directory, "Selvage.lean"), "import Selvage.Expr\n");
            File.WriteAllText(Path.Combine(directory, Expr), Original);
        }

        File.WriteAllText(Path.Combine(_directory.Path, "Rules.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Selvage.Contracts">
                  <HintPath>{System.Security.SecurityElement.Escape(typeof(Selvage.VerifyAttribute).Assembly.Location)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(Proofs, "lakefile.toml"), ProofWorkspace.Lakefile("Rules"));
        WriteRule("result == value");
    }

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private string Library => Path.Combine(_directory.Path, "lean");

    private string Proofs => Path.Combine(_directory.Path, "proofs");

    /// <summary>What a tool from a checkout has in place of a library.</summary>
    private string None => Path.Combine(_directory.Path, "none");

    private string Out => Path.Combine(_directory.Path, "out");

    private string Required => Path.Combine(_directory.Path, "selvage.required.json");

    private string Profile => Path.Combine(Out, ProfileName);

    private void WriteRule(string clause) => File.WriteAllText(Path.Combine(_directory.Path, "Rules.cs"), $$"""
        using Selvage;

        namespace Rules;

        public static class Target
        {
            [Verify]
            public static int Same(int value)
            {
                Spec.Ensures((int result) => {{clause}});
                return value;
            }
        }
        """);

    private async Task<(int Exit, string[] Lines)> RunAsync(string command, string format = "msbuild", string lake = "lake-gibt-es-nicht", string? library = null, string? required = null, string run = "r1")
    {
        using var state = new ProcessState();
        // issue 452: the caller provides Lean. Without that a release run fetches it before it looks at anything else.
        Environment.SetEnvironmentVariable("SELVAGE_LAKE", Path.Combine(_directory.Path, "own-lake"));
        var output = new StringWriter { NewLine = "\n" };
        var options = new VerifyOptions
        {
            Projects = [Path.Combine(_directory.Path, "Rules.csproj")],
            LockPath = _lock,
            Profile = ProfileName,
            ProofRoot = Proofs,
            Library = library ?? Library,
            OutDir = Out,
            RunName = run,
            RequiredPath = required,
            Format = format,
            Lake = lake,
            Probe = false,
            Out = output,
        };
        var exit = await (command switch
        {
            "verify" => VerifyPipeline.RunAsync(options, CancellationToken.None),
            "check" => Decision.DecideAsync(options, CancellationToken.None),
            "accept" => VerifyPipeline.AcceptAsync(options, CancellationToken.None),
            _ => VerifyPipeline.ApproveAsync(options, CancellationToken.None),
        });
        return (exit, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private ResultDocument Result() => EvidenceJson.Read<ResultDocument>(File.ReadAllText(Path.Combine(Profile, "result.json")));

    private string Repair => $" Run 'selvage init --proofs \"{Proofs}\" --name <Assembly>' and verify again. If Selvage.Build has another version than this tool, bring both to the same one first.";

    private string Changed => $"'{Path.Combine(Proofs, Expr)}' is not the file of Selvage {VerifyPipeline.ToolVersion}, so a proof would be about another meaning of the rules.{Repair}";

    private string Missing => $"'{Path.Combine(Proofs, Expr)}' of the proof library of Selvage {VerifyPipeline.ToolVersion} is missing.{Repair}";

    [TestMethod]
    [DataRow("verify", true, "text")]
    [DataRow("verify", false, "msbuild")]
    [DataRow("check", true, "msbuild")]
    [DataRow("accept", true, "msbuild")]
    [DataRow("approve", true, "text")]
    [DataRow("approve", false, "msbuild")]
    public async Task AnotherLibraryStopsEveryCommandThatRestsOnIt(string command, bool changed, string format)
    {
        var own = Path.Combine(Proofs, Expr);
        if (changed)
        {
            File.AppendAllText(own, "-- changed\n");
        }
        else
        {
            File.Delete(own);
        }

        // What an earlier run left: a decision and a receipt.
        var decisions = (command == "accept" ? new[] { "run-1", "run-2" } : [""]).SelectMany(run => new[] { "result.json", EvidenceStore.ReceiptFile }.Select(f => Path.Combine(Out, run, ProfileName, f))).ToList();
        foreach (var file in decisions)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "{}");
        }

        var (exit, lines) = await RunAsync(command, format, required: command == "approve" ? Required : null);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var expected = (format == "msbuild" ? "Selvage: error SEL4029: " : "Error: SEL4029: ") + (changed ? Changed : Missing);
        CollectionAssert.AreEqual(Enumerable.Repeat(expected, command == "accept" ? 2 : 1).ToArray(), lines.Where(l => l.Contains("SEL40", StringComparison.Ordinal) && !l.Contains(Codes.ReportInvalid, StringComparison.Ordinal)).ToArray(),
            "accept says it in each of its two runs.\n" + string.Join('\n', lines));
        Assert.IsFalse(File.Exists(Required), "Nothing is approved.");
        Assert.AreEqual(changed, File.Exists(own), "Only 'selvage init' changes the library of a project.");
        if (command == "accept")
        {
            Assert.IsFalse(JsonNode.Parse(File.ReadAllText(Path.Combine(Out, "acceptance.json")))!["accepted"]!.GetValue<bool>());
        }

        if (command != "approve")
        {
            Assert.DoesNotContain(File.Exists, decisions, "No decision of an earlier run is left.");
        }
    }

    /// <summary>The run goes on, here until the tool that does not exist and the evidence that was never written.</summary>
    [TestMethod]
    [DataRow("verify", "SEL4001")]
    [DataRow("check", "SEL4018")]
    [DataRow("approve", null)]
    public async Task LineEndingsAndFurtherFilesMakeNoOtherLibrary(string command, string? next)
    {
        File.WriteAllText(Path.Combine(Proofs, Expr), Original.Replace("\n", "\r\n", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(Proofs, "Selvage", "Own.lean"), "");

        var (exit, lines) = await RunAsync(command, required: command == "approve" ? Required : null);

        var output = string.Join('\n', lines);
        Assert.AreEqual(next is null ? 0 : ExitCodes.TechnicalError, exit, output);
        StringAssert.Contains(output, next ?? "1 required rules recorded");
        Assert.DoesNotContain(Codes.LibraryMismatch, output);
        Assert.DoesNotContain(ProofWorkspace.NotCompared, output, "It was compared.");
    }

    /// <summary>
    /// Lean follows links, so the comparison, the source rules and the digest see what lies behind them (issue 231): behind one to the whole
    /// package, to the library or to a file of it.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow("proofs")]
    [DataRow("proofs/Selvage")]
    [DataRow("proofs/Selvage/Expr.lean")]
    public async Task LibraryBehindALinkIsTheOneThatLeanReads(string linked)
    {
        var digest = ProofDirectory.ProofTreeDigest(Proofs);
        var link = Path.Join(_directory.Path, linked);
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(_directory.Path, "store", "deep")).FullName, "real");
        Directory.Move(link, target);
        File.CreateSymbolicLink(link, target);

        var same = string.Join('\n', (await RunAsync("check")).Lines);

        StringAssert.Contains(same, "SEL4018", "The run goes on until the evidence that was never written.");
        Assert.DoesNotContain(Codes.LibraryMismatch, same);
        Assert.AreEqual(digest, ProofDirectory.ProofTreeDigest(Proofs));
        Assert.AreEqual(0, ProofDirectory.ApplicationProofFiles(Proofs));

        var real = linked switch { "proofs" => Path.Combine(target, Expr), "proofs/Selvage" => Path.Combine(target, "Expr.lean"), _ => target };
        File.AppendAllText(real, "axiom b : False\n");
        var handwritten = Directory.CreateDirectory(Path.Combine(_directory.Path, "store", "handwritten")).FullName;
        File.WriteAllText(Path.Combine(handwritten, "Own.lean"), "\naxiom c : False\n");
        Directory.CreateSymbolicLink(Path.Combine(Proofs, "Own"), handwritten);

        var (exit, lines) = await RunAsync("verify");

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        const string Forbidden = "The declaration 'axiom' is not allowed in proof modules.";
        CollectionAssert.AreEqual(new[] { $"Selvage: error SEL4029: {Changed}", $"Selvage: error SEL4011: Own/Own.lean:2: {Forbidden}", $"Selvage: error SEL4011: Selvage/Expr.lean:3: {Forbidden}" }, lines);
        Assert.AreNotEqual(digest, ProofDirectory.ProofTreeDigest(Proofs));
        Assert.AreEqual(1, ProofDirectory.ApplicationProofFiles(Proofs));
    }

    /// <summary>
    /// The decision would refuse every rule for this SDK, so nothing is proven for it, and Lean is not asked about the changed contract either:
    /// the stand-in stays untouched.
    /// </summary>
    [TestMethod]
    [DataRow("verify", "text")]
    [DataRow("verify", "msbuild")]
    [DataRow("accept", "msbuild")]
    public async Task SdkTheLockDoesNotAdmitStopsTheRunBeforeLean(string command, string format)
    {
        Assert.AreEqual(0, (await RunAsync("approve", required: Required)).Exit);
        WriteRule("result >= value");
        var sdk = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(_lock)).VerifierSdk.Version;
        _lock = Repo.LockWithSdk("99.0.100", _directory.Path);

        using var tool = new FakeTool().Prints("");
        var (exit, lines) = await RunAsync(command, format, tool.Executable, required: Required);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var expected = (format == "msbuild" ? "Selvage: error SEL4009: " : "Error: SEL4009: ")
            + $"This build runs with the .NET SDK {sdk}; the toolchain lock admits 99.0.100 (rollForward patch). Install such an SDK if there is none, and select it with a global.json: "
            + """{ "sdk": { "version": "99.0.100", "rollForward": "patch" } }.""";
        CollectionAssert.AreEqual(Enumerable.Repeat(expected, command == "accept" ? 2 : 1).ToArray(), lines.Where(l => l.Contains(Codes.ToolchainMismatch, StringComparison.Ordinal)).ToArray(),
            "accept says it in each of its two runs.\n" + string.Join('\n', lines));
        Assert.IsFalse(tool.WasAsked);
        Assert.IsEmpty(Directory.GetFiles(_directory.Path, "result.json", SearchOption.AllDirectories));
    }

    /// <summary>A check asks for the SDK of the evidence, which is missing here. An approval proves nothing.</summary>
    [TestMethod]
    [DataRow("check", "SEL4018")]
    [DataRow("approve", null)]
    public async Task SdkTheLockDoesNotAdmitIsNoErrorWhereNothingIsProven(string command, string? next)
    {
        _lock = Repo.LockWithSdk("99.0.100", _directory.Path);

        var (exit, lines) = await RunAsync(command, required: command == "approve" ? Required : null);

        var output = string.Join('\n', lines);
        Assert.AreEqual(next is null ? 0 : ExitCodes.TechnicalError, exit, output);
        StringAssert.Contains(output, next ?? "1 required rules recorded");
        Assert.DoesNotContain(Codes.ToolchainMismatch, output);
    }

    [TestMethod]
    public async Task ApprovalNeedsNoLibrary()
    {
        Directory.Delete(Proofs, recursive: true);
        Directory.CreateDirectory(Proofs);

        var (exit, lines) = await RunAsync("approve", required: Required);

        Assert.AreEqual(0, exit, string.Join('\n', lines));
        CollectionAssert.AreEqual(new[] { $"Selvage: 1 required rules recorded in {Required}." }, lines);

        var (verified, stopped) = await RunAsync("verify");
        Assert.AreEqual(ExitCodes.TechnicalError, verified);
        StringAssert.Contains(string.Join('\n', stopped), $"SEL4029: '{Path.Combine(Proofs, "Selvage.lean")}' of the proof library", "The neighbouring case: a proof needs one.");
    }

    [TestMethod]
    [DataRow("verify", "SEL4001")]
    [DataRow("check", "SEL4018")]
    public async Task ToolWithoutALibrarySaysThatNothingWasCompared(string command, string next)
    {
        File.AppendAllText(Path.Combine(Proofs, Expr), "-- changed\n");

        var (exit, lines) = await RunAsync(command, library: None);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.AreEqual(next, Result().Results.Single().Code, "The code is the one of the run, not of the comparison.");
        CollectionAssert.AreEqual(new[] { ProofWorkspace.NotCompared }, Result().Notes);
        CollectionAssert.Contains(lines, "Selvage: " + ProofWorkspace.NotCompared);
    }

    /// <summary>Also evidence that ended before a proof file was generated says which run it is from, and a later check does not take it over (issue 162).</summary>
    [TestMethod]
    public async Task RuleThatIsNotProvenNamesTheRunOfItsEvidence()
    {
        await RunAsync("verify", run: "first");

        Assert.AreEqual(Codes.MissingComponent, Result().Results.Single().Code);
        Assert.AreEqual("first", Result().Run);
        Assert.AreEqual("first", Result().Results.Single().Run);

        await RunAsync("check", run: "later");

        Assert.AreEqual(Codes.MissingComponent, Result().Results.Single().Code);
        Assert.AreEqual("later", Result().Run);
        Assert.AreEqual("first", Result().Results.Single().Run);
    }

    /// <summary>
    /// A tool without a library cannot compare, so the source rules are what is left (issue 154). Lean is not asked about a changed contract
    /// either: the stand-in stays untouched.
    /// </summary>
    [TestMethod]
    [DataRow("verify", "text")]
    [DataRow("verify", "msbuild")]
    [DataRow("check", "msbuild")]
    [DataRow("accept", "msbuild")]
    [DataRow("approve", "msbuild")]
    public async Task ForbiddenConstructInTheLibraryStopsEveryCommand(string command, string format)
    {
        Assert.AreEqual(0, (await RunAsync("approve", library: None, required: Required)).Exit);
        var approved = File.ReadAllText(Required);
        WriteRule("result >= value");
        File.AppendAllText(Path.Combine(Proofs, Expr), "@[implemented_by a] def b := 1\n\nset_option debug.skipKernelTC true in\ntheorem c : True := trivial\n");

        using var tool = new FakeTool().Prints("");
        var (exit, lines) = await RunAsync(command, format, tool.Executable, None, Required);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var start = format == "msbuild" ? "Selvage: error SEL4011: " : "Error: SEL4011: ";
        var expected = new[] { start + "Selvage/Expr.lean:3: 'implemented_by' is not allowed in proof modules.", start + "Selvage/Expr.lean:5: 'set_option debug' is not allowed in proof modules." };
        CollectionAssert.AreEqual((command == "accept" ? expected.Concat(expected) : expected).ToArray(), lines.Where(l => l.Contains(Codes.ProofPolicy, StringComparison.Ordinal)).ToArray(), string.Join('\n', lines));
        Assert.IsFalse(tool.WasAsked);
        Assert.IsFalse(File.Exists(Path.Combine(Profile, "result.json")));
        Assert.AreEqual(approved, File.ReadAllText(Required), "Nothing new is approved.");
    }

    [TestMethod]
    [DataRow("verify", "SEL4001")]
    [DataRow("check", "SEL4018")]
    [DataRow("approve", null)]
    public async Task TacticsAndTheEffortOfTheSearchAreNoForbiddenConstruct(string command, string? next)
    {
        File.AppendAllText(Path.Combine(Proofs, Expr), "macro \"m\" : tactic => `(tactic| omega)\nset_option maxHeartbeats 400000 in\ntheorem c : True := trivial\n");

        var (exit, lines) = await RunAsync(command, library: None, required: command == "approve" ? Required : null);

        var output = string.Join('\n', lines);
        Assert.AreEqual(next is null ? 0 : ExitCodes.TechnicalError, exit, output);
        StringAssert.Contains(output, next ?? "1 required rules recorded");
        Assert.DoesNotContain(Codes.ProofPolicy, output);
    }

    /// <summary>The stand-in writes a file while it builds the library: one that Lean reads, or the manifest that Lake keeps itself.</summary>
    [TestMethod]
    [DataRow(Expr, true)]
    [DataRow("lakefile.toml", true)]
    [DataRow("lake-manifest.json", false)]
    public async Task SourceThatChangesWhileTheLibraryIsCompiledIsAFailedBuild(string file, bool counts)
    {
        var written = Path.Join(Proofs, file);
        using var tool = new FakeTool().Prints($"Lean (version {LeanVersion}, x86_64-unknown-linux-gnu, commit 0123456789ab, Release)\n").Changes(written);

        var (exit, _) = await RunAsync("verify", lake: tool.Executable);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.Contains(File.ReadAllText(written), "-- built", "The build of the library ran.");
        var rule = Result().Results.Single();
        Assert.AreEqual(counts ? Codes.ToolFailure : Codes.ReportInvalid, rule.Code, rule.Reason);
        Assert.AreEqual(counts, rule.Reason == $"The proof directory '{Proofs}' changed while the library was compiled. Verify again.", rule.Reason);
    }

    private async Task<(LiveTools? Tools, string? Problem)> PrepareForEditsAsync(FakeTool tool, LeanGate? gate = null)
        => await VerifyPipeline.PrepareAsync(Edits(tool), Path.Combine(_directory.Path, "lean-1"), gate ?? new LeanGate(1), CancellationToken.None);

    private VerifyOptions Edits(FakeTool tool) => new() { LockPath = _lock, Profile = ProfileName, ProofRoot = Proofs, Library = Library, OutDir = Out, Lake = tool.Executable, Out = TextWriter.Null };

    private static FakeTool Lake() => new FakeTool().Prints($"Lean (version {LeanVersion}, x86_64-unknown-linux-gnu, commit 0123456789ab, Release)\n");

    /// <summary>The live service looks at the library as a build does. Otherwise a proof made with a changed library would be stored under the digest of the clean one.</summary>
    // issue 478
    [TestMethod]
    [DataRow(Expr, true)]
    [DataRow("lakefile.toml", true)]
    [DataRow("lake-manifest.json", false)]
    public async Task SourceThatChangesWhileTheLibraryIsCompiledGivesNoToolsForEdits(string file, bool counts)
    {
        using var tool = Lake().Changes(Path.Join(Proofs, file));
        var (tools, problem) = await PrepareForEditsAsync(tool);
        StringAssert.Contains(File.ReadAllText(Path.Join(Proofs, file)), "-- built", "The build of the library ran.");
        Assert.AreEqual(counts ? $"SEL4010: The proof directory '{Proofs}' changed while the library was compiled. Verify again." : null, problem);
        Assert.AreEqual(counts, tools is null);
    }

    // issue 478
    [TestMethod]
    public async Task EveryLeanProcessOfAnEditWaitsAtTheGateOfTheService()
    {
        using var tool = Lake();
        var gate = new LeanGate(1);
        var (tools, problem) = await PrepareForEditsAsync(tool, gate);
        Assert.IsNotNull(tools, problem);
        Assert.AreSame(gate, tools.Fast.Gate);
        Assert.AreSame(gate, tools.Ordinary.Gate);
    }

    // issue 478
    [TestMethod]
    public async Task ForbiddenConstructGivesNoToolsForEditsAndTheSentenceOfTheBuild()
    {
        foreach (var directory in new[] { Library, Proofs })
        {
            File.WriteAllText(Path.Combine(directory, Expr), Original + "@[implemented_by a] def b := 1\n");
        }

        using var tool = Lake();
        var (tools, problem) = await PrepareForEditsAsync(tool);
        Assert.IsNull(tools);
        StringAssert.StartsWith(problem, $"{Codes.ProofPolicy}: {Expr}:3: ");
        var (_, lines) = await RunAsync("verify", "text", tool.Executable);
        CollectionAssert.Contains(lines, "Error: " + problem);
        Assert.IsFalse(tool.WasAsked);
    }

    // issue 478
    [TestMethod]
    public async Task ToolsForEditsFitUntilTheLockOrTheLibraryChanges()
    {
        using var tool = Lake();
        var (tools, problem) = await PrepareForEditsAsync(tool);
        Assert.IsNotNull(tools, problem);
        bool Fit() => VerifyPipeline.StillFit(tools, Edits(tool));
        Assert.IsTrue(Fit());

        var (toolLock, library) = (File.ReadAllText(_lock), Path.Combine(Proofs, Expr));
        File.WriteAllText(_lock, toolLock.ReplaceLineEndings("\r\n"));
        Assert.IsTrue(Fit(), "Git may write other line endings.");

        File.WriteAllText(_lock, toolLock + " ");
        Assert.IsFalse(Fit());
        File.WriteAllText(_lock, toolLock);
        File.WriteAllText(library, Original + "-- Two.\n");
        Assert.IsFalse(Fit());

        File.WriteAllText(library, Original.ReplaceLineEndings("\r\n"));
        Assert.IsFalse(Fit(), "The digest of the directory counts every byte of the library. The tools are only prepared once more.");
    }

    /// <summary>
    /// A file that cannot be read ends each command with a diagnostic, not with an exception. Nothing is known about the library then, so Lean
    /// is not asked about the changed contract either.
    /// </summary>
    [TestMethod]
    [DataRow("verify", "text")]
    [DataRow("verify", "msbuild")]
    [DataRow("check", "msbuild")]
    [DataRow("accept", "msbuild")]
    [DataRow("approve", "msbuild")]
    public async Task UnreadableFileInTheProofDirectoryStopsEveryCommand(string command, string format)
    {
        Assert.AreEqual(0, (await RunAsync("approve", required: Required)).Exit);
        var approved = File.ReadAllText(Required);
        WriteRule("result >= value");
        var held = Path.Join(Proofs, "Selvage", ".#Expr.lean");
        using var tool = new FakeTool().Prints("");
        using var holder = new FileStream(held, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var (exit, lines) = await RunAsync(command, format, tool.Executable, required: Required);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var expected = (format == "msbuild" ? "Selvage: error SEL4010: " : "Error: SEL4010: ") + $"A file in the proof directory '{Proofs}' cannot be read: ";
        var said = lines.Where(l => l.StartsWith(expected, StringComparison.Ordinal)).ToArray();
        Assert.HasCount(command == "accept" ? 2 : 1, said, string.Join('\n', lines));
        StringAssert.Contains(said[0], held);
        Assert.IsFalse(tool.WasAsked);
        Assert.IsFalse(File.Exists(Path.Combine(Profile, "result.json")));
        Assert.AreEqual(approved, File.ReadAllText(Required), "Nothing new is approved.");
    }

    /// <summary>The same while Lake compiles the library: the run is already going on, so every rule says it.</summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task FileThatBecomesUnreadableWhileTheLibraryIsCompiledIsAFailedBuild()
    {
        var link = Path.Join(Proofs, "Selvage", ".#Expr.lean");
        using var tool = new FakeTool().Prints($"Lean (version {LeanVersion}, x86_64-unknown-linux-gnu, commit 0123456789ab, Release)\n").Links(link);

        var (exit, _) = await RunAsync("verify", lake: tool.Executable);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.IsNotNull(new FileInfo(link).LinkTarget, "The build of the library ran.");
        var result = Result();
        var rule = result.Results.Single();
        Assert.AreEqual(Codes.ToolFailure, rule.Code, rule.Reason);
        StringAssert.StartsWith(rule.Reason, $"A file in the proof directory '{Proofs}' cannot be read: ");
        StringAssert.Contains(rule.Reason, link);
        Assert.IsEmpty(result.Problems, "The rule says it. Without a report of Lean nothing else rests on the directory (issue 265).");
        Assert.IsFalse(result.Released);
    }

    /// <summary>How a changed contract relates to the approved one is a question to Lean, and the answer would rest on the wrong library.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ChangedContractIsNotJudgedWithAnotherLibrary(bool same)
    {
        Assert.AreEqual(0, (await RunAsync("approve", required: Required)).Exit);
        WriteRule("result >= value");
        if (!same)
        {
            File.AppendAllText(Path.Combine(Proofs, Expr), "-- changed\n");
        }

        using var tool = new FakeTool().Prints("");
        var (exit, lines) = await RunAsync("verify", lake: tool.Executable, required: Required);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var output = string.Join('\n', lines);
        StringAssert.Contains(output, "error SEL4004: ");
        Assert.AreEqual(!same, output.Contains("error SEL4029: ", StringComparison.Ordinal), output);
        Assert.AreEqual(same, tool.WasAsked);
    }

    [TestMethod]
    public void FirstDifferenceIsNamed()
    {
        var own = Path.Combine(Proofs, Expr);
        Assert.IsNull(ProofWorkspace.OtherThan(Proofs, Library));

        // Lean ends a comment only at a line feed: with this character the definition is part of it.
        File.WriteAllText(own, "-- One.\u2028def a := 1\n");
        Assert.AreEqual(Path.Combine("Selvage", "Expr.lean"), ProofWorkspace.OtherThan(Proofs, Library));
        Assert.IsFalse(ProofWorkspace.HasLibrary(Proofs, Library));

        // .NET reads the same text from both, and Lean reads neither.
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true), new UnicodeEncoding(false, true) })
        {
            File.WriteAllText(own, Original, encoding);
            Assert.AreEqual(Original, File.ReadAllText(own));
            Assert.AreEqual(Path.Combine("Selvage", "Expr.lean"), ProofWorkspace.OtherThan(Proofs, Library), encoding.WebName);
        }

        File.Delete(own);
        Assert.AreEqual(Path.Combine("Selvage", "Expr.lean"), ProofWorkspace.OtherThan(Proofs, Library));

        File.WriteAllText(Path.Combine(Proofs, "Selvage.lean"), "");
        Assert.AreEqual("Selvage.lean", ProofWorkspace.OtherThan(Proofs, Library), "The first one, always in the same order.");
        Assert.IsNull(ProofWorkspace.OtherThan(Proofs, None), "Nothing to compare with.");
        Assert.IsNull(ProofWorkspace.LibraryProblem(Proofs, None, "1.0.0", mayLack: false));
    }

    // issue 281
    [TestMethod]
    [DataRow("verify")]
    [DataRow("accept")]
    [DataRow("check")]
    public async Task ChangedLakefileStopsBeforeLake(string command)
    {
        var path = Path.Combine(Proofs, "lakefile.toml");
        foreach (var option in new[] { "srcDir = \"other\"", "leanOptions = { debug.skipKernelTC = true }" })
        {
            var changed = ProofWorkspace.Lakefile("Rules").Replace("[[lean_lib]]", "[[lean_lib]]\n" + option, StringComparison.Ordinal);
            File.WriteAllText(path, changed);

            var (exit, lines) = await RunAsync(command);
            var output = string.Join('\n', lines);
            Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
            StringAssert.Contains(output, Codes.LibraryMismatch, output);
            StringAssert.Contains(output, path);
            StringAssert.Contains(output, "selvage init");
            Assert.DoesNotContain("lake-gibt-es-nicht", output);
            Assert.IsEmpty(Directory.GetFiles(_directory.Path, "result.json", SearchOption.AllDirectories));
        }
    }

    // issue 281
    [TestMethod]
    public void LakefileMatchesOnlyKnownTemplatesEvenWithoutABundledLibrary()
    {
        var path = Path.Combine(Proofs, "lakefile.toml");
        foreach (var text in new[] { Written("Orders.Core", "Orders", false), ProofWorkspace.Lakefile("Ledger"),
            ProofWorkspace.Lakefile("Lean.Tools"), ProofWorkspace.Lakefile("No Spaces"), File.ReadAllText(Path.Combine(Repo.Root, "proofs", "lakefile.toml")) })
        {
            File.WriteAllText(path, text.ReplaceLineEndings("\r\n"));
            Assert.IsNull(ProofWorkspace.LibraryProblem(Proofs, None, "test", false), text);
            File.AppendAllText(path, "srcDir = \"other\"\n");
            StringAssert.Contains(ProofWorkspace.LibraryProblem(Proofs, None, "test", false), path);
        }

        File.Delete(path);
        StringAssert.Contains(ProofWorkspace.LibraryProblem(Proofs, Library, "test", false), path);
        File.WriteAllText(path, ProofWorkspace.Lakefile("Rules"));
        var alternative = Path.Combine(Proofs, "lakefile.lean");
        File.WriteAllText(alternative, "-- alternative");
        StringAssert.Contains(ProofWorkspace.LibraryProblem(Proofs, Library, "test", false), alternative);
    }

    /// <summary>The lakefile as 1.1.0 wrote it, or 1.0.1, which named the package after the assembly.</summary>
    private static string Written(string name, string root, bool shared) => $"""
        # Lean package of the evidence for {name}. Created by 'selvage init'.
        {(shared ? "# The name is the same for every project: only then can they share the compiled library.\nname = \"selvage_proofs\"" : $"name = \"{root.ToLowerInvariant()}_proofs\"")}
        version = "0.1.0"
        defaultTargets = ["Selvage"]

        # Contract semantics, CIL model and tactics. Do not change; comes from the Selvage SDK.
        [[lean_lib]]
        name = "Selvage"

        # Proofs about the methods of {name}: {root}/<Method>.lean, theorem {root}.<Method>.obligation.
        # They are built only by the verification.
        [[lean_lib]]
        name = "{root}"
        defaultFacets = []

        """.ReplaceLineEndings("\n");

    /// <summary>Only a lakefile that names a library a second time is replaced, and only as it was written: evidence is bound to every other one, or it belongs to the user.</summary>
    [TestMethod]
    [DataRow("Lean.Tools", "Lean", true)]
    [DataRow("Init", "Init", true)]
    [DataRow("Std.Größe", "Std", true)]
    [DataRow("Selvage.Evidence", "Selvage", true)]
    [DataRow("Ledger", "Ledger", false)]
    [DataRow("Leaner.Tools", "Leaner", false)]
    [DataRow("selvage.Tools", "selvage", false)]
    [DataRow("Ledger.Lean", "Ledger", false)]
    public void OnlyALakefileWithWhichTheLibraryCannotBeBuiltIsReplaced(string name, string root, bool replaced)
    {
        foreach (var written in new[] { Written(name, root, shared: true), Written(name, root, shared: false) })
        {
            Assert.AreEqual(replaced, ProofWorkspace.CannotBuild(written), written);
            Assert.AreEqual(replaced, ProofWorkspace.CannotBuild(written.Replace("\n", "\r\n", StringComparison.Ordinal)), "Git may have changed the line endings.");
            Assert.IsFalse(ProofWorkspace.CannotBuild(written + "# mine\n"), "A file that somebody has edited stays.");
            Assert.IsFalse(ProofWorkspace.CannotBuild("# mine\n" + written), "A file that somebody has edited stays.");
        }

        Assert.IsFalse(ProofWorkspace.CannotBuild(ProofWorkspace.Lakefile(name)), "What this version writes stays.");
    }

    /// <summary>The lakefile is part of the proof tree that evidence is bound to, so the text stays the one of 1.1.0.</summary>
    [TestMethod]
    public void LakefileOfAnOrdinaryAssemblyIsTheOneOfTheVersionBefore()
        => Assert.AreEqual(Written("Orders.Core", "Orders", shared: true), ProofWorkspace.Lakefile("Orders.Core").ReplaceLineEndings("\n"));

    [TestMethod]
    public void DoctorSaysWhetherTheLibraryWasCompared()
    {
        Assert.AreEqual("Selvage library of this version present (otherwise: 'selvage init')", ProofWorkspace.Description(Library));
        Assert.AreEqual("Selvage library present; not compared, because this tool brings none", ProofWorkspace.Description(None));
    }
}
