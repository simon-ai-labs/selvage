using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>
/// The second kernel asked once for all proofs of a run (issue 460). The programs of the toolchain are scripts: each prints for the rules it is asked about what the test has put into their directories.
/// </summary>
[TestClass]
public sealed class KernelRunTests
{
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private readonly FakeTool _tool = new();
    private readonly List<string> _said = [];
    private readonly List<string> _timed = [];

    [TestInitialize]
    public void NeedsScripts()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Needs a script without an ending.");
        }

        var bin = Directory.CreateDirectory(Path.Combine(_tool.Home, "toolchain", "bin")).FullName;
        void Script(string name, string body)
        {
            var file = Path.Combine(bin, name);
            File.WriteAllText(file, $"#!/bin/sh\nhome='{_tool.Home}'\n{body}\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        // The export names the modules, so the programs that read it know which rules it is about.
        Script("leanexport", "echo \"$@\"");
        Script("nanoda_bin", """
            if [ "$1" = --help ]; then echo 'nanoda_bin 0.4.0'; exit 0; fi
            code=0; asked=
            for module in $(cat "$(dirname "$1")/kernel.export"); do
              rule=${module%.hull}
              if [ "$module" = -- ]; then break; fi
              asked="$asked $rule"; cat "$home/$rule/says.txt"
              if [ -f "$home/$rule/refused.txt" ]; then echo "refused in $rule.hull" >&2; code=1; fi
            done
            echo "kernel$asked" >> "$home/calls.txt"
            exit $code
            """);
        Script("lean", "if [ -f \"$(dirname \"$2\")/broken.txt\" ]; then echo \"error in $3\"; exit 1; fi; echo compiled > \"$2\"");
        Script("con-leche", """
            code=0; asked=
            for module in $(cat "$3"); do
              rule=${module%.hull}
              if [ "$module" = -- ]; then break; fi
              asked="$asked $rule"
              echo "con-leche: theorem SelvageGenerated.$rule.required justified by the solution"
              echo "con-leche: theorem SelvageGenerated.$rule.satisfiable justified by the solution"
              if [ -f "$home/$rule/other.txt" ]; then echo "con-leche: invalid: $rule" >&2; code=1; fi
            done
            echo "comparison$asked" >> "$home/calls.txt"
            exit $code
            """);
    }

    [TestCleanup]
    public void Clean() => _tool.Dispose();

    private static string Accepted(string rule) => $"theorem SelvageGenerated.{rule}.required : Selvage.Program.Contract.Obligation SelvageGenerated.{rule}.contract SelvageGenerated.{rule}.Extracted.body := _\n\n"
        + $"theorem SelvageGenerated.{rule}.satisfiable : Selvage.Program.Contract.Satisfiable SelvageGenerated.{rule}.contract SelvageGenerated.{rule}.Extracted.body := _\n\ndef SelvageGenerated.{rule}.proofSha256 : String := \"{Digest}\"\n\n";

    private KernelQuestion Rule(string rule, string? says = null, string? mark = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_tool.Home, rule)).FullName;
        File.WriteAllText(Path.Combine(directory, "says.txt"), says ?? Accepted(rule));
        File.WriteAllText(Path.Combine(directory, SecondKernel.ProofModule), "compiled");
        if (mark is not null)
        {
            File.WriteAllText(Path.Combine(directory, mark + ".txt"), "");
        }

        var theorem = $"SelvageGenerated.{rule}.required";
        return new KernelQuestion(new KernelProof(rule, SecondKernelCheck.Shown(theorem), "what to show"), new ExpectedProof(theorem, "", Digest));
    }

    private async Task<IReadOnlyList<ToolCall<KernelReport>>> CheckAsync(bool compared, params KernelQuestion[] questions)
    {
        var run = new KernelRun(new SecondKernel(_tool.Runner(), TimeSpan.FromMinutes(1)), _tool.Home, _tool.Home, ["propext"], compared ? _tool.Home : null, _said.Add);
        var answers = await run.CheckAsync(questions, (which, ask) =>
        {
            lock (_timed)
            {
                _timed.Add(string.Join(' ', which.Select(q => q.Proof.Rule)));
            }

            return ask();
        }, default);
        Assert.HasCount(questions.Length, answers);
        Assert.IsEmpty(Directory.GetFiles(_tool.Home, "*.olean", SearchOption.AllDirectories), "The compiled proofs are not needed any more.");
        return answers;
    }

    /// <summary>What the programs were started for. The rules that are asked alone come in any order.</summary>
    private string[] Calls => File.Exists(Path.Combine(_tool.Home, "calls.txt")) ? File.ReadAllLines(Path.Combine(_tool.Home, "calls.txt")) : [];

    /// <summary>The second kernel and the comparison read exactly what the exporter wrote: nothing on the way decodes it, changes the ends of its lines or adds one.</summary>
    // issue 564
    [TestMethod]
    public async Task ExportReachesTheKernelByteForByte()
    {
        var bin = Path.Combine(_tool.Home, "toolchain", "bin");
        File.WriteAllText(Path.Combine(bin, "leanexport"), "#!/bin/sh\ncase \"$1\" in *.challenge) printf 'stated\\r\\n\\377' ;; *) printf '{\"meta\":{\"exporter\":{\"name\":\"e\",\"version\":\"1\"}}}\\nproof\\r\\n\\376' ;; esac\n");
        File.WriteAllText(Path.Combine(bin, "nanoda_bin"), $"#!/bin/sh\nif [ \"$1\" = --help ]; then echo 'nanoda_bin 0.4.0'; exit 0; fi\ncat \"$(dirname \"$1\")/kernel.export\" > '{_tool.Home}/kernel.seen'\n");
        File.WriteAllText(Path.Combine(bin, "con-leche"), $"#!/bin/sh\ncat \"$2\" > '{_tool.Home}/stated.seen'; cat \"$3\" > '{_tool.Home}/proof.seen'\n");

        var asked = Rule("A");
        var run = await new SecondKernel(_tool.Runner(), TimeSpan.FromMinutes(1)).CheckAsync(_tool.Home, _tool.Home, [asked.Proof], [], _tool.Home);

        Assert.AreEqual(ToolOutcome.Ok, run.Outcome, run.Diagnostic);
        Assert.AreEqual("e 1", run.Value!.Exporter);
        byte[] proof = [.. "{\"meta\":{\"exporter\":{\"name\":\"e\",\"version\":\"1\"}}}\nproof\r\n"u8, 0xFE];
        CollectionAssert.AreEqual(proof, File.ReadAllBytes(Path.Combine(_tool.Home, "kernel.seen")));
        CollectionAssert.AreEqual(proof, File.ReadAllBytes(Path.Combine(_tool.Home, "proof.seen")));
        CollectionAssert.AreEqual((byte[])[.. "stated\r\n"u8, 0xFF], File.ReadAllBytes(Path.Combine(_tool.Home, "stated.seen")));
    }

    // issue 460
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CleanAnswerIsAskedForOnceAndBelongsToEveryRule(bool compared)
    {
        var answers = await CheckAsync(compared, Rule("A1"), Rule("B2"), Rule("C3"));

        CollectionAssert.AreEqual(compared ? ["kernel A1 B2 C3", "comparison A1 B2 C3"] : new[] { "kernel A1 B2 C3" }, Calls);
        Assert.IsTrue(answers.All(a => ReferenceEquals(a, answers[0])));
        Assert.AreEqual(Accepted("A1") + Accepted("B2") + Accepted("C3"), answers[0].Value!.Output);
        Assert.AreEqual(compared ? 6 : 0, answers[0].Value!.Definitions?.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length ?? 0);
        CollectionAssert.AreEqual(new[] { "A1 B2 C3" }, _timed);
        Assert.IsEmpty(_said);
    }

    /// <summary>A refusal, a statement that is not the required one, another definition: the shared answer does not say reliably whose they are, so each rule is asked alone and has an answer of its own.</summary>
    // issue 460
    [TestMethod]
    [DataRow("refused", null, DisplayName = "refused by the kernel")]
    [DataRow("other", null, DisplayName = "another definition")]
    [DataRow(null, "", DisplayName = "not named")]
    [DataRow(null, "axiom sorryAx : False\n\n", DisplayName = "an axiom that is not allowed")]
    public async Task AnswerThatIsNotCleanIsDroppedAndEachRuleAskedAlone(string? mark, string? says)
    {
        var answers = await CheckAsync(true, Rule("A1"), Rule("B2", says, mark), Rule("C3"));

        CollectionAssert.AreEquivalent(new[] { "kernel A1 B2 C3", "kernel A1", "kernel B2", "kernel C3" }, Calls.Where(c => c.StartsWith("kernel", StringComparison.Ordinal)).ToArray());
        CollectionAssert.AreEquivalent(new[] { "A1 B2 C3", "A1", "B2", "C3" }, _timed);
        Assert.AreEqual((Accepted("A1"), Accepted("C3")), (answers[0].Value!.Output, answers[2].Value!.Output));
        Assert.AreEqual((0, 0), (answers[0].Value!.Definitions!.ExitCode, answers[2].Value!.Definitions!.ExitCode));
        var wrong = answers[1].Value!;
        Assert.AreEqual((mark == "refused" ? 1 : 0, mark == "refused" ? null : mark == "other" ? 1 : (int?)0), (wrong.ExitCode, wrong.Definitions?.ExitCode));
        Assert.AreEqual(mark == "refused" ? "refused in the generated proof file" : says ?? Accepted("B2"), wrong.Output);
        Assert.AreEqual("Selvage: the second kernel did not accept all of them at once; checking each on its own.", _said.Single());
    }

    // issue 460
    [TestMethod]
    public async Task ProgramThatFailsForOneRuleCostsTheOthersNothing()
    {
        var answers = await CheckAsync(true, Rule("A1"), Rule("B2", mark: "broken"), Rule("C3"));

        Assert.IsNotNull(answers[0].Value?.Definitions);
        Assert.IsNotNull(answers[2].Value?.Definitions);
        Assert.IsNull(answers[1].Value);
        Assert.AreEqual(ToolOutcome.Failed, answers[1].Outcome);
        Assert.AreEqual("The second kernel could not be run: lean with the statement alone exited with code 1: error in the generated proof file", answers[1].Diagnostic);
    }

    // issue 460
    [TestMethod]
    public async Task SingleRuleIsNotAskedTwice()
    {
        var answers = await CheckAsync(true, Rule("A1", mark: "refused"));

        CollectionAssert.AreEqual(new[] { "kernel A1" }, Calls);
        Assert.AreEqual(1, answers[0].Value!.ExitCode);
        Assert.IsEmpty(_said);
    }

    /// <summary>The names of the proofs stand on a command line, which is short on Windows.</summary>
    // issue 460
    [TestMethod]
    public async Task ManyProofsAreCheckedInSeveralCalls()
    {
        KernelQuestion[] rules = [.. Enumerable.Range(0, KernelRun.Together + 1).Select(i => Rule($"R{i}"))];
        var answers = await CheckAsync(false, rules);

        CollectionAssert.AreEqual(new[] { KernelRun.Together, 1 }, _timed.Select(t => t.Split(' ').Length).ToArray());
        Assert.HasCount(2, Calls);
        Assert.AreEqual(Accepted($"R{KernelRun.Together}"), answers[^1].Value!.Output);
        Assert.IsEmpty(_said);

        // The longest names there can be: 16 characters for the rule, and a statement about other threads.
        var id = new string('A', 16);
        var line = string.Join(' ', [$"{id}.hull", .. SecondKernelCheck.Shown($"SelvageGenerated.{id}.required", independent: true)]);
        Assert.IsLessThan(32_767 - 2_000, KernelRun.Together * (line.Length + 1), "On Windows a command line has 32,767 characters, and the path of the program needs some of them.");
    }

    // issue 460
    [TestMethod]
    public async Task WithoutProofsNothingIsStarted()
    {
        Assert.IsEmpty(await CheckAsync(true));
        Assert.IsEmpty(Calls);
    }
}
