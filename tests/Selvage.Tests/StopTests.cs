using Selvage.Cli;

namespace Selvage.Tests;

/// <summary>
/// What a command does when it is stopped (issue 485). The token stands for the signal: that a signal cancels it, only a process shows that gets one (docs/status.md).
/// </summary>
[TestClass]
public sealed class StopTests
{
    private const string ProfileName = "net11-release";

    private static readonly string Lock = Path.Combine(Repo.Root, "eng", "toolchain.lock.json");

    private readonly TempDirectory _directory = new();

    /// <summary>Cancels as soon as a command writes this text. That is how far the command gets.</summary>
    private sealed class CancelsAt(string text, CancellationTokenSource stop, TextWriter next) : StringWriter
    {
        public override void WriteLine(string? value)
        {
            next.WriteLine(value);
            if (value?.Contains(text, StringComparison.Ordinal) == true)
            {
                stop.Cancel();
            }
        }
    }

    [TestCleanup]
    public void Remove() => _directory.Dispose();

    private string At(params string[] path) => Path.Combine([_directory.Path, .. path]);

    private string[] Arguments(string command)
    {
        Directory.CreateDirectory(At("lean"));
        File.WriteAllText(At("lean", "Selvage.lean"), "-- library\n");
        File.WriteAllText(At("Rules.csproj"), """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");
        string[] run = ["--project", At("Rules.csproj"), "--lock", Lock, "--proofs", At("proofs"), "--out", At("out")];
        // If the token did not reach the download, it would find nobody here, instead of the release of Lean.
        var locked = JsonNode.Parse(File.ReadAllText(Lock))!;
        foreach (var (_, archive) in locked["leanArchives"]!.AsObject())
        {
            archive!["url"] = "https://127.0.0.1:1/lean.zip";
        }

        File.WriteAllText(At("lock.json"), locked.ToJsonString());
        return [command, .. command switch
        {
            "bind" => ["--contracts", At("Rules.csproj")],
            "init" => ["--lock", Lock, "--library", At("lean"), "--out", At("out")],
            "doctor" => ["--lock", Lock],
            "setup" => ["--lock", At("lock.json")],
            _ => run,
        }];
    }

    private static (int Exit, string Out, string Error) Stop(string[] arguments, CancellationToken ct)
    {
        using var state = new ProcessState();
        var exit = CommandLine.RunAsync(arguments, ct).GetAwaiter().GetResult();
        return (exit, state.Out, state.Error);
    }

    [TestMethod]
    [DataRow("verify")]
    [DataRow("check")]
    [DataRow("bind")]
    [DataRow("init")]
    [DataRow("doctor")]
    public void AStoppedCommandStartsNothingAndLeavesNoReceipt(string command)
    {
        var receipt = Path.Combine(Directory.CreateDirectory(At("out", ProfileName)).FullName, EvidenceStore.ReceiptFile);
        File.WriteAllText(receipt, "r0 net11-release Rules " + new string('0', 64) + "\n");
        using var started = ProcessCount.Begin();

        var (exit, _, error) = Stop(Arguments(command), new CancellationToken(canceled: true));

        Assert.AreEqual(ExitCodes.TechnicalError, exit, error);
        StringAssert.Matches(error, new System.Text.RegularExpressions.Regex($@"\AError: {Codes.Stopped}: [^\n]+\n\z"));
        Assert.AreEqual(0, started.Count);
        Assert.AreEqual(command is not ("verify" or "check"), File.Exists(receipt));
    }

    /// <summary>The token reaches the step that starts a tool or fetches Lean, and not only the first file that is read.</summary>
    [TestMethod]
    [DataRow("doctor", "Toolchain lock read")]
    [DataRow("init", "compiling the Lean library")]
    [DataRow("setup", "downloading Lean")]
    public void ACommandThatIsStoppedLaterStartsNoFurtherTool(string command, string at)
    {
        using var state = new ProcessState();
        using var stop = new CancellationTokenSource();
        using var output = new CancelsAt(at, stop, Console.Out);
        Console.SetOut(output);
        Environment.SetEnvironmentVariable("SELVAGE_HOME", At("home"));
        Environment.SetEnvironmentVariable("ELAN_HOME", At("elan"));
        Environment.SetEnvironmentVariable("SELVAGE_LAKE", command == "setup" ? null : At("no-lake"));
        using var started = ProcessCount.Begin();

        Assert.AreEqual(ExitCodes.TechnicalError, CommandLine.RunAsync(Arguments(command), stop.Token).GetAwaiter().GetResult(), state.Out + state.Error);

        StringAssert.Contains(state.Out, at);
        StringAssert.StartsWith(state.Error, $"Error: {Codes.Stopped}: ");
        Assert.AreEqual(0, started.Count);
    }

    [TestMethod]
    public async Task ACancellationThatNobodyAskedForPassesUnchanged()
    {
        using var state = new ProcessState();
        var mistake = new OperationCanceledException();
        Assert.AreSame(mistake, await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => CommandLine.RunAsync(["verify"], (_, _, _) => Task.FromException<int>(mistake), CancellationToken.None)));
        Assert.AreSame(mistake, await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => StopSignal.RunAsync(_ => Task.FromException<int>(mistake), CancellationToken.None)));
        Assert.AreEqual("", state.Error);
    }

    /// <summary>It starts nothing that has to be ended, so it takes no signal either: the first one ends it.</summary>
    [TestMethod]
    public void ACommandThatStartsNothingIsNotStoppedByTheToken()
    {
        var (exit, output, error) = Stop(["explain", Codes.Stopped], new CancellationToken(canceled: true));
        Assert.AreEqual(ExitCodes.Fulfilled, exit, error);
        StringAssert.Contains(output, Codes.Stopped);
        Assert.AreEqual("", error);
    }
}
