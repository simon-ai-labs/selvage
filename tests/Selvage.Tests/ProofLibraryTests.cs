namespace Selvage.Tests;

/// <summary>
/// The library in <c>--proofs</c> has to be the one of the tool, because it defines what a rule means. No test needs Lean: a run with
/// another library stops before it, and the neighbouring cases name a tool that does not exist or a stand-in.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ProofLibraryTests
{
    private const string ProfileName = "net11-release";
    private const string Expr = "Selvage/Expr.lean";
    private const string Original = "-- One.\ndef a := 1\n";

    private static readonly string LockPath = Path.Combine(Repo.Root, "eng", "toolchain.lock.json");
    private static readonly string LeanVersion = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(LockPath)).LeanToolchain.Split(":v")[1];

    private TempDirectory _directory = null!;

    [TestInitialize]
    public void WriteLibraryAndPackage()
    {
        _directory = new TempDirectory();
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
        WriteRule("result == value");
    }

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private string Library => Path.Combine(_directory.Path, "lean");

    private string Proofs => Path.Combine(_directory.Path, "proofs");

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

    private async Task<(int Exit, string[] Lines)> RunAsync(string command, string format = "msbuild", string lake = "lake-gibt-es-nicht", string? library = null, string? required = null)
    {
        using var state = new ProcessState();
        var output = new StringWriter { NewLine = "\n" };
        var options = new VerifyOptions
        {
            Projects = [Path.Combine(_directory.Path, "Rules.csproj")],
            LockPath = LockPath,
            Profile = ProfileName,
            ProofRoot = Proofs,
            Library = library ?? Library,
            OutDir = Out,
            RequiredPath = required,
            Format = format,
            Lake = lake,
            Probe = false,
            Out = output,
        };
        var exit = await (command switch
        {
            "verify" => VerifyPipeline.RunAsync(options),
            "check" => VerifyPipeline.DecideAsync(options),
            "accept" => VerifyPipeline.AcceptAsync(options),
            _ => VerifyPipeline.ApproveAsync(options),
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
        var decisions = (command == "accept" ? new[] { "run-1", "run-2" } : [""]).SelectMany(run => new[] { "result.json", VerifyPipeline.ReceiptFile }.Select(f => Path.Combine(Out, run, ProfileName, f))).ToList();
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
            Assert.IsFalse(decisions.Any(File.Exists), "No decision of an earlier run is left.");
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

        var (exit, lines) = await RunAsync(command, library: Path.Combine(_directory.Path, "none"));

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.AreEqual(next, Result().Results.Single().Code, "The code is the one of the run, not of the comparison.");
        CollectionAssert.AreEqual(new[] { ProofWorkspace.NotCompared }, Result().Notes);
        CollectionAssert.Contains(lines, "Selvage: " + ProofWorkspace.NotCompared);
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
        Assert.IsNull(ProofWorkspace.OtherThan(Proofs, Path.Combine(_directory.Path, "none")), "Nothing to compare with.");
        Assert.IsNull(ProofWorkspace.LibraryProblem(Proofs, Path.Combine(_directory.Path, "none"), "1.0.0", mayLack: false));
    }

    [TestMethod]
    public void DoctorSaysWhetherTheLibraryWasCompared()
    {
        Assert.AreEqual("Selvage library of this version present (otherwise: 'selvage init')", ProofWorkspace.Description(Library));
        Assert.AreEqual("Selvage library present; not compared, because this tool brings none", ProofWorkspace.Description(Path.Combine(_directory.Path, "none")));
    }
}
