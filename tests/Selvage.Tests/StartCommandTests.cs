using System.Net.Http;
using System.Security.Cryptography;
using Selvage.Cli.Commands;

namespace Selvage.Tests;

/// <summary>The guided setup: what it asks, what it starts, and that a step that fails is never reported as done (issue 379).</summary>
[TestClass]
public sealed class StartCommandTests
{
    private static readonly string Version = VerifyPipeline.ToolVersion;

    private const string Rule = "[Verify] int M() => 1;";

    private sealed class Machine : IDisposable
    {
        private readonly TempDirectory _directory = new();

        public Machine(params string[] projects)
        {
            Directory.CreateDirectory(Path.Combine(Root, ".git"));
            foreach (var project in projects)
            {
                var file = Path.Combine(Root, project);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "<Project />");
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(file)!, "Rule.cs"), Rule);
            }
        }

        public string Root => Path.Combine(Directory.CreateDirectory(Path.Combine(_directory.Path, "repo")).FullName);
        public string Home => Path.Combine(_directory.Path, "home");
        public List<string> Started { get; } = [];
        public Dictionary<string, byte[]> Release { get; } = [];
        public string? Fails { get; init; }

        /// <summary>What a tool that <see cref="Fails"/> leaves behind: an error of its own, a used-up time limit, or that it could not be started.</summary>
        public ToolOutcome Ends { get; init; } = ToolOutcome.Failed;
        public bool Code { get; init; }
        public int Lean { get; init; }
        public bool Interactive { get; init; } = true;
        public CancellationToken Stop { get; init; }

        /// <summary>How every download ends, if not with an answer.</summary>
        public Func<CancellationToken, Task<byte[]>>? Unreachable { get; init; }

        public void Publish(string file, string? sum = null)
        {
            Release[file] = Encoding.UTF8.GetBytes("content of " + file);
            Release["SHA256SUMS"] = Encoding.UTF8.GetBytes($"{new string('0', 64)}  other\n{sum ?? Convert.ToHexStringLower(SHA256.HashData(Release[file]))}  {file}\n");
        }

        public (int Exit, string Out) Run(string answers, params string[] arguments)
        {
            using var output = new StringWriter();
            var host = new StartHost(new StringReader(answers), output, Interactive, Root, (tool, args, _, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                var line = Path.GetFileName(tool) + " " + string.Join(' ', args);
                Started.Add(line.Replace(Root, "~", StringComparison.Ordinal).Replace(Home, "HOME", StringComparison.Ordinal).Replace('\\', '/'));
                var failed = Fails is not null && line.Contains(Fails, StringComparison.Ordinal);
                return Task.FromResult(failed
                    ? new ProcessResult(Ends == ToolOutcome.Failed ? 1 : -1, "", "the tool says why", Ends == ToolOutcome.TimedOut, TimeSpan.FromHours(1), line) { Started = Ends != ToolOutcome.NotFound }
                    : new ProcessResult(0, "", "", false, TimeSpan.Zero, line));
            }, tool => Code && tool == "code" ? "/usr/bin/code" : null,
                (address, ct) => Unreachable is not null ? Unreachable(ct) : Release.TryGetValue(address.Segments[^1], out var file) && address.AbsoluteUri.Contains($"/v{Version}/", StringComparison.Ordinal) ? Task.FromResult(file) : Task.FromException<byte[]>(new HttpRequestException("404")),
                _ => Task.FromResult(Lean), Home);
            var exit = StartCommand.RunAsync(Arguments.Parse(arguments), host, Stop).GetAwaiter().GetResult();
            return (exit, output.ToString().ReplaceLineEndings("\n"));
        }

        public void Dispose() => _directory.Dispose();
    }

    /// <summary>The time limit of the client ends a download like a cancellation. Only when somebody stopped the command, nothing goes on.</summary>
    [TestMethod] // issue 485
    [DataRow(true)]
    [DataRow(false)]
    public void AStoppedDownloadEndsTheCommandAndASlowOneDoesNot(bool stopped)
    {
        using var state = new ProcessState();
        using var stop = new CancellationTokenSource();
        using var machine = new Machine("App.csproj")
        {
            Code = true,
            Stop = stop.Token,
            Unreachable = ct =>
            {
                if (stopped)
                {
                    stop.Cancel();
                }

                return Task.FromException<byte[]>(new TaskCanceledException("too slow", null, ct));
            },
        };

        var (exit, output) = machine.Run("\n\n\n");

        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        Assert.AreEqual(stopped, state.Error.StartsWith($"Error: {Codes.Stopped}: ", StringComparison.Ordinal), state.Error);
        Assert.AreEqual(!stopped, output.Contains("cannot be fetched from the release", StringComparison.Ordinal), output);
        Assert.AreEqual(!stopped, machine.Started.Contains("dotnet build ~/App.csproj"));
    }

    /// <summary>The questions start nothing. What is stopped is the work after the last of them.</summary>
    [TestMethod] // issue 485
    public void AStoppedStartStartsNothing()
    {
        using var state = new ProcessState();
        using var machine = new Machine("App.csproj") { Stop = new CancellationToken(canceled: true) };
        var (exit, output) = machine.Run("\n\n\n");
        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        StringAssert.Contains(output, "Go on?");
        StringAssert.StartsWith(state.Error, $"Error: {Codes.Stopped}: ");
        Assert.IsEmpty(machine.Started);
    }

    /// <summary>Only a tool that ran to its end has said why it failed. Everything else the message says itself.</summary>
    [TestMethod] // issue 487
    [DataRow("dotnet build", ToolOutcome.Failed, "the tool says why\nError: SEL4010: 'dotnet build {0}' failed; the reason is above.\n")]
    [DataRow("dotnet build", ToolOutcome.TimedOut, "the tool says why\nError: SEL4010: Timeout after 3600 s in 'dotnet build {0}'; the process tree was terminated.\n")]
    [DataRow("dotnet build", ToolOutcome.NotFound, " some minutes ...\nError: SEL4010: 'dotnet build {0}' could not be started: the tool says why\n")]
    [DataRow("code --install", ToolOutcome.Failed, "the tool says why\n           'code --install-extension' failed; the reason is above.\n  TO DO ")]
    [DataRow("code --install", ToolOutcome.TimedOut, "the tool says why\n           Timeout after 3600 s in 'code --install-extension'; the process tree was terminated.\n  TO DO ")]
    [DataRow("code --install", ToolOutcome.NotFound, "\n           'code --install-extension' could not be started: the tool says why\n  TO DO ")]
    public void TheMessageSaysHowAToolEnded(string tool, ToolOutcome ends, string said)
    {
        using var machine = new Machine("App.csproj") { Code = true, Fails = tool, Ends = ends };
        machine.Publish($"Selvage.VSCode.{Version}.vsix");
        var (exit, output) = machine.Run("\n\n\n");
        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        StringAssert.Contains(output, string.Format(System.Globalization.CultureInfo.InvariantCulture, said, Path.Combine(machine.Root, "App.csproj")));
        Assert.AreEqual(ends == ToolOutcome.Failed, output.Contains("the reason is above", StringComparison.Ordinal), output);
    }

    [TestMethod]
    public void TheSuggestedAnswersSetUpEverything()
    {
        using var machine = new Machine("App.csproj") { Code = true };
        machine.Publish($"Selvage.VSCode.{Version}.vsix");
        var (exit, output) = machine.Run("\n\n\n");
        Assert.AreEqual(ExitCodes.Fulfilled, exit, output);
        CollectionAssert.AreEqual(new[]
        {
            $"dotnet add ~/App.csproj package Selvage.Build --version {Version}", "dotnet new tool-manifest --output ~", $"dotnet tool update selvage --local --version {Version} --allow-downgrade",
            $"code --install-extension HOME/editors/Selvage.VSCode.{Version}.vsix --force", "dotnet build ~/App.csproj",
        }, machine.Started);
        StringAssert.Contains(File.ReadAllText(Path.Combine(machine.Root, StartCommand.ExampleFile)), "[Verify]");
        StringAssert.Contains(output, "Everything is set up.");
        StringAssert.Contains(output, "trust it");
    }

    [TestMethod]
    public void ASecondRunKeepsTheExampleTheListOfToolsAndTheSdk()
    {
        using var machine = new Machine("App.csproj");
        File.WriteAllText(Path.Combine(machine.Root, "App.csproj"), "<Project Sdk=\"Selvage.Sdk\" />");
        File.WriteAllText(Path.Combine(machine.Root, StartCommand.ExampleFile), "mine");
        Directory.CreateDirectory(Path.Combine(machine.Root, ".config"));
        File.WriteAllText(Path.Combine(machine.Root, ".config", "dotnet-tools.json"), "{}");
        var (exit, output) = machine.Run("\n\n");
        Assert.AreEqual(ExitCodes.Fulfilled, exit, output);
        Assert.HasCount(2, machine.Started);
        Assert.AreEqual("mine", File.ReadAllText(Path.Combine(machine.Root, StartCommand.ExampleFile)));
    }

    [TestMethod]
    public void OneProjectOfSeveralIsChosenAndAWrongAnswerIsAskedAgain()
    {
        using var machine = new Machine("a/A.csproj", "b/B.csproj", "b/obj/Hidden.csproj");
        var (exit, output) = machine.Run("3\nx\n2\n9\n2,3\nmaybe\nn\ny\n");
        Assert.AreEqual(ExitCodes.TechnicalError, exit, "Nothing is published for the two editors.");
        Assert.DoesNotContain("Hidden", output);
        Assert.AreEqual("dotnet build ~/b/B.csproj", machine.Started[^1]);
        Assert.IsFalse(File.Exists(Path.Combine(machine.Root, "b", StartCommand.ExampleFile)));
        StringAssert.Contains(output, "Extension for Rider");
        StringAssert.Contains(output, "Extension for Visual Studio");
        StringAssert.Contains(output, "the editor is not; see above");
        Assert.IsFalse(output.Contains("Everything is set up", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ARefusalChangesNothing()
    {
        using var machine = new Machine("App.csproj");
        var (exit, output) = machine.Run("4\nn\nn\n");
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.EndsWith(output, "Nothing was changed.\n");
        Assert.IsEmpty(machine.Started);
    }

    [TestMethod]
    public void AnInputThatEndsChangesNothing()
    {
        using var machine = new Machine("App.csproj");
        StringAssert.Contains(Assert.ThrowsExactly<UsageException>(() => machine.Run("4\n")).Message, "Nothing was changed.");
        Assert.IsEmpty(machine.Started);
    }

    [TestMethod]
    public void WithoutATerminalTheSuggestedAnswersHaveToBeWanted()
    {
        using var machine = new Machine("App.csproj") { Interactive = false, Code = true };
        StringAssert.Contains(Assert.ThrowsExactly<UsageException>(() => machine.Run("")).Message, "--yes");
        machine.Publish($"Selvage.VSCode.{Version}.vsix");
        var (exit, output) = machine.Run("", "--yes");
        Assert.AreEqual(ExitCodes.Fulfilled, exit, output);
        Assert.HasCount(5, machine.Started);
        Assert.IsFalse(File.Exists(Path.Combine(machine.Root, StartCommand.ExampleFile)), "Nobody asked for a new source file.");
    }

    [TestMethod]
    [DataRow("--editor", "vim", "--editor expects vscode, rider, visualstudio or none: 'vim'.")]
    [DataRow("--project", "No.csproj", "--project names no C# project: 'No.csproj'.")]
    [DataRow("--project", "a", "--project names no C# project: 'a'.")]
    [DataRow("--yes", null, "There are 2 projects here. Name one with --project.")]
    public void AWrongArgumentIsRefused(string option, string? value, string message)
    {
        using var machine = new Machine("a/A.csproj", "b/B.csproj");
        Assert.AreEqual(message, Assert.ThrowsExactly<UsageException>(() => machine.Run("", value is null ? [option] : [option, value])).Message);
    }

    // issue 510
    [TestMethod]
    public void ALinkToADirectoryAboveMakesNoSecondProject()
    {
        using var machine = new Machine("a/A.csproj");
        Directory.CreateDirectory(Path.Combine(machine.Root, "a", "src"));
        Directory.CreateSymbolicLink(Path.Combine(machine.Root, "a", "src", "up"), "..");
        var (exit, output) = machine.Run("", "--yes");
        Assert.AreEqual(0, exit, output);
    }

    [TestMethod]
    public void WithoutAProjectItSaysHowToGetOne()
    {
        using var machine = new Machine();
        StringAssert.Contains(Assert.ThrowsExactly<UsageException>(() => machine.Run("")).Message, "dotnet new classlib");
    }

    [TestMethod]
    [DataRow("add", 1)]
    [DataRow("tool-manifest", 2)]
    [DataRow("tool update", 3)]
    [DataRow("build", 4)]
    public void AStepThatFailsEndsTheSetup(string step, int started)
    {
        using var machine = new Machine("App.csproj") { Fails = step };
        var (exit, output) = machine.Run("", "--yes", "--project", "App.csproj");
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.HasCount(started, machine.Started);
        StringAssert.Contains(output, "the tool says why");
        StringAssert.Contains(output, $"Error: {Codes.ToolFailure}: 'dotnet ");
        Assert.IsFalse(output.Contains("set up.", StringComparison.Ordinal));
    }

    [TestMethod]
    public void WithoutLeanNothingIsBuilt()
    {
        using var machine = new Machine("App.csproj") { Lean = 4 };
        var (exit, output) = machine.Run("", "--yes");
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.HasCount(3, machine.Started);
        StringAssert.Contains(output, $"Error: {Codes.ToolFailure}: Lean is not installed");
    }

    [TestMethod]
    public void AFileThatIsNotTheOneOfTheReleaseIsNotKept()
    {
        using var machine = new Machine("App.csproj") { Code = true };
        machine.Publish($"Selvage.VSCode.{Version}.vsix", sum: new string('1', 64));
        var (exit, output) = machine.Run("", "--yes");
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.Contains(output, "is not the file of the release");
        Assert.IsFalse(Directory.Exists(Path.Combine(machine.Home, "editors")));
        Assert.IsFalse(machine.Started.Exists(s => s.StartsWith("code", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow("rider", "Selvage.Rider.{0}.zip", "Install Plugin from Disk", ExitCodes.Fulfilled)]
    [DataRow("visualstudio", "Selvage.VisualStudio.{0}.vsix", "#visual-studio", ExitCodes.Fulfilled)]
    [DataRow("vscode", "Selvage.VSCode.{0}.vsix", "Install from VSIX", ExitCodes.TechnicalError)]
    public void WhatNoCommandInstallsIsLeftToTheUserWithTheFile(string editor, string file, string way, int expected)
    {
        using var machine = new Machine("App.csproj") { Code = true, Fails = "--install-extension" };
        var name = string.Format(System.Globalization.CultureInfo.InvariantCulture, file, Version);
        machine.Publish(name);
        var (exit, output) = machine.Run("", "--yes", "--editor", editor);
        Assert.AreEqual(expected, exit, output);
        Assert.IsTrue(File.Exists(Path.Combine(machine.Home, "editors", name)));
        StringAssert.Contains(output, "TO DO");
        StringAssert.Contains(output, way);
    }

    [TestMethod]
    public void AnExtensionFetchedBeforehandNeedsNoNetwork()
    {
        using var machine = new Machine("App.csproj") { Code = true };
        var file = Path.Combine(machine.Root, "own.vsix");
        File.WriteAllText(file, "own");
        var (exit, output) = machine.Run("", "--yes", "--editor", "vscode", "--extension", file);
        Assert.AreEqual(ExitCodes.Fulfilled, exit, output);
        CollectionAssert.Contains(machine.Started, "code --install-extension ~/own.vsix --force");
        Assert.IsFalse(Directory.Exists(Path.Combine(machine.Home, "editors")));
    }

    [TestMethod]
    [DataRow("--extension names no file: 'none.vsix'.", "--editor", "vscode")]
    [DataRow("--extension belongs to exactly one --editor.", "--editor", "vscode", "--editor", "rider")]
    [DataRow("--extension belongs to exactly one --editor.", "--editor", "none")]
    [DataRow("--extension belongs to exactly one --editor.")]
    public void AnExtensionWithoutItsFileOrItsEditorIsRefused(string message, params string[] editors)
    {
        using var machine = new Machine("App.csproj");
        Assert.AreEqual(message, Assert.ThrowsExactly<UsageException>(() => machine.Run("", ["--yes", "--extension", "none.vsix", .. editors])).Message);
        Assert.IsEmpty(machine.Started);
    }

    [TestMethod]
    public void AFileThatCannotBeWrittenIsAnError()
    {
        using var machine = new Machine("App.csproj");
        machine.Publish($"Selvage.Rider.{Version}.zip");
        File.WriteAllText(machine.Home, "a file where the directory should be");
        var (exit, output) = machine.Run("", "--yes", "--editor", "rider");
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.Contains(output, $"Error: {Codes.ToolFailure}: ");
    }

    /// <summary>A build of a project with the package and without a rule is an error, so the setup leaves it to the user.</summary>
    [TestMethod]
    public void WithoutARuleNothingIsBuilt()
    {
        using var machine = new Machine("App.csproj");
        File.WriteAllText(Path.Combine(machine.Root, "Rule.cs"), "class C;");
        Directory.CreateDirectory(Path.Combine(machine.Root, "obj"));
        File.WriteAllText(Path.Combine(machine.Root, "obj", "Left.cs"), Rule);
        var (exit, output) = machine.Run("", "--yes");
        Assert.AreEqual(ExitCodes.Fulfilled, exit, output);
        Assert.HasCount(3, machine.Started);
        StringAssert.Contains(output, "The project has no rule yet, so it was not built.");
        Assert.IsFalse(output.Contains("Project built", StringComparison.Ordinal));
    }

    [TestMethod]
    public void NoEditorIsAnAnswerToo()
    {
        using var machine = new Machine("App.csproj") { Code = true };
        var (exit, output) = machine.Run("", "--yes", "--editor", "none");
        Assert.AreEqual(ExitCodes.Fulfilled, exit, output);
        Assert.HasCount(4, machine.Started);
        StringAssert.Contains(output, "leave your editor as it is");
    }
}
