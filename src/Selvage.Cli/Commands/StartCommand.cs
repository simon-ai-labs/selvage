using System.Net.Http;
using System.Security.Cryptography;

namespace Selvage.Cli.Commands;

/// <summary>What <see cref="StartCommand"/> touches outside of this process, so that a test can answer for it.</summary>
/// <param name="Input">Where the answers come from.</param>
/// <param name="Output">Where questions and results go.</param>
/// <param name="Interactive">A person can answer.</param>
/// <param name="Directory">Where the user stands.</param>
/// <param name="Run">Starts a tool with its arguments in a directory.</param>
/// <param name="Locate">Finds a tool on the search path.</param>
/// <param name="Download">Fetches a file.</param>
/// <param name="Lean">Installs the pinned Lean; the exit code of <c>selvage setup</c>.</param>
/// <param name="Home">Directory of the Selvage tools.</param>
public sealed record StartHost(TextReader Input, TextWriter Output, bool Interactive, string Directory, Func<string, IReadOnlyList<string>, string, CancellationToken, Task<ProcessResult>> Run,
    Func<string, string?> Locate, Func<Uri, CancellationToken, Task<byte[]>> Download, Func<CancellationToken, Task<int>> Lean, string Home)
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>The machine of the user.</summary>
    public static StartHost Machine() => new(Console.In, Console.Out, !Console.IsInputRedirected, Environment.CurrentDirectory,
        (tool, arguments, directory, ct) => ProcessRunner.RunAsync(tool, arguments, directory, TimeSpan.FromHours(1), null, ct),
        ProcessRunner.Locate, (address, ct) => Client.GetByteArrayAsync(address, ct), ct => SetupCommand.RunAsync(Arguments.Parse([]), ct), Toolchain.Home);
}

/// <summary>
/// Sets up a project and the editor of its developer in one go (issue 379): the package, the tool in the repository, Lean, the extension and an example. All questions come
/// first, so an answer that is missing leaves everything as it was. It never says that a workspace is trusted: that is a decision of the person in the editor.
/// </summary>
public static class StartCommand
{
    public const string ExampleFile = "SelvageExample.cs";
    private const string Releases = "https://github.com/simon-ai-labs/selvage/releases/download/v";
    private const string Quickstart = "https://github.com/simon-ai-labs/selvage/blob/main/docs/quickstart.md";
    private const string Guide = "https://github.com/simon-ai-labs/selvage/blob/main/editors/README.md";

    private const string Example = """
        using Selvage;

        namespace SelvageExample;

        public static class Amounts
        {
            // For every total and every payment that is not negative, the rest is not negative.
            [Verify]
            public static long Outstanding(long total, long paid)
            {
                Spec.Requires(total >= 0L && paid >= 0L);
                Spec.Ensures((long result) => result >= 0L);

                return total > paid ? checked(total - paid) : 0L;
            }
        }

        """;

    private sealed record Editor(string Option, string Name, string File, string HowTo);

    private static readonly Editor[] Editors =
    [
        new("vscode", "VS Code", "Selvage.VSCode.{0}.vsix", "Extensions, ..., Install from VSIX"),
        new("rider", "Rider", "Selvage.Rider.{0}.zip", "Settings, Plugins, Install Plugin from Disk"),
        new("visualstudio", "Visual Studio", "Selvage.VisualStudio.{0}.vsix", Guide + "#visual-studio"),
    ];

    /// <summary>What the answers come to.</summary>
    /// <param name="Root">The directory with the tools of the repository.</param>
    /// <param name="Example">Where the example goes, or null for none.</param>
    /// <param name="Extension">The file of the one extension, if the user has fetched it already.</param>
    private sealed record Plan(string Project, string Root, string Version, string? Example, IReadOnlyList<Editor> Editors, string? Extension);

    /// <summary>A step did not work. The message is for the user.</summary>
    private sealed class StepFailedException(string message) : Exception(message);

    public static Task<int> RunAsync(Arguments a, CancellationToken ct) => RunAsync(a, StartHost.Machine(), ct);

    public static async Task<int> RunAsync(Arguments a, StartHost host, CancellationToken ct)
    {
        var named = a.SinglePath(OptionNames.Project);
        var editors = a.Many(OptionNames.Editor);
        var fetched = a.SinglePath(OptionNames.Extension) is { } own ? Path.GetFullPath(own, host.Directory) : null;
        var yes = a.Flag(OptionNames.Yes);
        a.RejectUnused();
        if (editors.FirstOrDefault(e => e != "none" && !Array.Exists(Editors, known => known.Option == e)) is { } unknown)
        {
            throw new UsageException($"--{OptionNames.Editor} expects vscode, rider, visualstudio or none: '{unknown}'.");
        }

        if (fetched is not null && editors is not [not "none"])
        {
            throw new UsageException($"--{OptionNames.Extension} belongs to exactly one --{OptionNames.Editor}.");
        }

        if (fetched is not null && !File.Exists(fetched))
        {
            throw new UsageException($"--{OptionNames.Extension} names no file: '{a.Single(OptionNames.Extension)}'.");
        }

        if (!yes && !host.Interactive)
        {
            throw new UsageException($"'selvage start' asks questions and needs a terminal. --{OptionNames.Yes} takes the suggested answers; behind 'dotnet tool exec selvage' write '--' before 'start', or dotnet takes the option.");
        }

        var ask = new Questions(host, yes);
        var project = Project(host, named, ask);
        var directory = Path.GetDirectoryName(project)!;
        var chosen = editors.Count > 0 ? [.. Editors.Where(e => editors.Contains(e.Option))] : ask.Editors();
        var example = Path.Combine(directory, ExampleFile);
        var writes = !File.Exists(example) && ask.YesNo($"Add an example with a rule ({ExampleFile})?", suggested: !yes);
        var version = VerifyPipeline.ToolVersion;
        var root = RepositoryOf(directory);
        host.Output.WriteLine($"""

            This will
              - reference Selvage.Build {version} in {Path.GetRelativePath(host.Directory, project)}
              - install the tool selvage {version} for the repository {root}
              - install Lean for you, if it is missing (about 3 GB)
              {(chosen.Count == 0 ? "- leave your editor as it is" : $"- fetch the extension for {string.Join(", ", chosen.Select(e => e.Name))}")}
              - build the project once, if it has a rule

            """);
        if (!ask.YesNo("Go on?", suggested: true))
        {
            host.Output.WriteLine("Nothing was changed.");
            return ExitCodes.TechnicalError;
        }

        var plan = new Plan(project, root, version, writes ? example : null, chosen, fetched);
        return await StopSignal.RunAsync(stop => SetUpAsync(host, plan, stop), ct).ConfigureAwait(false);
    }

    /// <summary>Everything after the last question. From here on a signal stops the tool that runs; before it only the question would be there to stop.</summary>
    private static async Task<int> SetUpAsync(StartHost host, Plan plan, CancellationToken ct)
    {
        try
        {
            await PrepareAsync(host, plan, ct).ConfigureAwait(false);
            if (plan.Example is { } example)
            {
                await File.WriteAllTextAsync(example, Example, ct).ConfigureAwait(false);
                host.Output.WriteLine($"  ok       {ExampleFile} written");
            }

            // A project without its extension is set up all the same, so the build still runs. The end is no success then.
            var complete = true;
            foreach (var editor in plan.Editors)
            {
                complete &= await InstallAsync(host, editor, plan.Extension ?? await FetchAsync(host, editor, plan.Version, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            }

            // The package makes a build without any rule an error, which would be a bad start.
            var directory = Path.GetDirectoryName(plan.Project)!;
            var ruled = await HasRuleAsync(directory, ct).ConfigureAwait(false);
            if (ruled)
            {
                await StepAsync(host, "Project built", "The first build on a machine also compiles the Lean library, which takes some minutes ...", Tools.Dotnet, ["build", plan.Project], directory, ct).ConfigureAwait(false);
            }

            host.Output.WriteLine($"""

                {(complete ? "Everything is set up." : "The project is set up, the editor is not; see above.")}
                Next: open the project in the editor and trust it. A verification runs its code, as a build does.
                {(ruled ? "Then change a method with [Verify]: a rule" : "The project has no rule yet, so it was not built. Write one at a method, as in " + Quickstart + ", and build. From then on a rule")} that no longer holds is marked at its return before you save. Only a build confirms a proof.
                Commit the project file, dotnet-tools.json and selvage.proofs.json.
                """);
            return complete ? ExitCodes.Fulfilled : ExitCodes.TechnicalError;
        }
        catch (StepFailedException e)
        {
            return Fail(host, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail(host, e.Message);
        }
    }

    private static int Fail(StartHost host, string why)
    {
        host.Output.WriteLine($"Error: {Codes.ToolFailure}: {why}\nAfter the repair, start 'selvage start' again: what is done already stays.");
        return ExitCodes.TechnicalError;
    }

    private static async Task PrepareAsync(StartHost host, Plan plan, CancellationToken ct)
    {
        var (project, root, version) = (plan.Project, plan.Root, plan.Version);
        var directory = Path.GetDirectoryName(project)!;
        // A project with the SDK of Selvage has the package already.
        if (!(await File.ReadAllTextAsync(project, ct).ConfigureAwait(false)).Contains("Selvage.Sdk", StringComparison.Ordinal))
        {
            await StepAsync(host, $"Selvage.Build {version} referenced", null, Tools.Dotnet, ["add", project, "package", "Selvage.Build", "--version", version], directory, ct).ConfigureAwait(false);
        }

        if (!File.Exists(Path.Combine(root, ".config", "dotnet-tools.json")) && !File.Exists(Path.Combine(root, "dotnet-tools.json")))
        {
            await StepAsync(host, "List of tools created", null, Tools.Dotnet, ["new", "tool-manifest", "--output", root], root, ct).ConfigureAwait(false);
        }

        await StepAsync(host, $"Tool selvage {version} installed", null, Tools.Dotnet, ["tool", "update", "selvage", "--local", "--version", version, "--allow-downgrade"], root, ct).ConfigureAwait(false);
        if (await host.Lean(ct).ConfigureAwait(false) != 0)
        {
            throw new StepFailedException("Lean is not installed; the reason is above.");
        }

        host.Output.WriteLine("  ok       Lean is there");
    }

    private static async Task StepAsync(StartHost host, string done, string? before, string tool, IReadOnlyList<string> arguments, string directory, CancellationToken ct)
    {
        if (before is not null)
        {
            host.Output.WriteLine($"           {before}");
        }

        var run = await host.Run(tool, arguments, directory, ct).ConfigureAwait(false);
        var what = $"'{Path.GetFileNameWithoutExtension(tool)} {string.Join(' ', arguments)}'";
        if (run.Problem(what, _ => $"{what} failed; the reason is above.") is { } problem)
        {
            WriteSaid(host, run);
            throw new StepFailedException(problem);
        }

        host.Output.WriteLine($"  ok       {done}");
    }

    /// <summary>What a tool has written before it failed. A tool that could not be started has written nothing, and its problem says why.</summary>
    private static void WriteSaid(StartHost host, ProcessResult run)
    {
        var said = run.Started ? (run.StandardOutput + run.StandardError).TrimEnd() : "";
        if (said.Length > 0)
        {
            host.Output.WriteLine(said);
        }
    }

    /// <returns>The file of the extension, or null if the release has none or another one than its checksums say. The output says so then.</returns>
    private static async Task<string?> FetchAsync(StartHost host, Editor editor, string version, CancellationToken ct)
    {
        var name = string.Format(CultureInfo.InvariantCulture, editor.File, version);
        string? Missing(string why)
        {
            host.Output.WriteLine($"  MISSING  Extension for {editor.Name}: {name} cannot be fetched from the release {version}: {why}");
            return null;
        }

        byte[] content;
        try
        {
            var sums = Encoding.UTF8.GetString(await host.Download(new Uri(Releases + version + "/SHA256SUMS"), ct).ConfigureAwait(false));
            content = await host.Download(new Uri(Releases + version + "/" + name), ct).ConfigureAwait(false);
            var digest = Convert.ToHexStringLower(SHA256.HashData(content));
            if (!sums.Split('\n').Any(l => l.Split(' ', 2) is [var sum, var file] && sum == digest && file.TrimStart(' ', '*').TrimEnd() == name))
            {
                host.Output.WriteLine($"  MISSING  Extension for {editor.Name}: {name} is not the file of the release (SHA-256 {digest}). It was not kept.");
                return null;
            }
        }
        catch (HttpRequestException e)
        {
            return Missing(e.Message);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            // The time limit of the client. If the command was stopped, nothing goes on.
            return Missing(e.Message);
        }

        var file = Path.Combine(System.IO.Directory.CreateDirectory(Path.Combine(host.Home, "editors")).FullName, name);
        await File.WriteAllBytesAsync(file, content, ct).ConfigureAwait(false);
        return file;
    }

    /// <summary>Puts the extension into VS Code. The other two editors have no command for a file that was tried, so the user gets the file and the way.</summary>
    private static async Task<bool> InstallAsync(StartHost host, Editor editor, string? file, CancellationToken ct)
    {
        if (file is null)
        {
            return false;
        }

        if (editor.Option == "vscode" && host.Locate("code") is { } code)
        {
            var run = await host.Run(code, ["--install-extension", file, "--force"], host.Directory, ct).ConfigureAwait(false);
            if (run.Problem("'code --install-extension'", _ => "'code --install-extension' failed; the reason is above.") is not { } problem)
            {
                host.Output.WriteLine("  ok       Extension installed in VS Code");
                return true;
            }

            WriteSaid(host, run);
            host.Output.WriteLine("           " + problem);
        }

        host.Output.WriteLine($"  TO DO    Install the extension in {editor.Name} yourself: {editor.HowTo}\n           File: {file}");
        return editor.Option != "vscode";
    }

    private static string Project(StartHost host, string? named, Questions ask)
    {
        if (named is not null)
        {
            var full = Path.GetFullPath(named, host.Directory);
            return File.Exists(full) && full.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? full : throw new UsageException($"--{OptionNames.Project} names no C# project: '{named}'.");
        }

        var here = System.IO.Directory.GetFiles(host.Directory, "*.csproj");
        if (here.Length == 0)
        {
            here = [.. Below(host.Directory, "*.csproj")];
        }

        Array.Sort(here, StringComparer.Ordinal);
        return here switch
        {
            [] => throw new UsageException("There is no C# project here. Go to the directory of one, or create one with 'dotnet new classlib'."),
            [var only] => only,
            _ => here[ask.Choice("Which project?", [.. here.Select(f => Path.GetRelativePath(host.Directory, f))])],
        };
    }

    private static IEnumerable<string> Below(string directory, string pattern)
    {
        string[] skipped = ["bin", "obj", "node_modules"];
        return System.IO.Directory.EnumerateFiles(directory, pattern, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 12 })
            .Where(f => !Path.GetRelativePath(directory, f).Split(Path.DirectorySeparatorChar).Any(skipped.Contains));
    }

    /// <summary>Whether a source file names the attribute. This only decides about the first build; what a rule is, the build decides.</summary>
    private static async Task<bool> HasRuleAsync(string directory, CancellationToken ct)
    {
        foreach (var file in Below(directory, "*.cs"))
        {
            if ((await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)).Contains("[Verify", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The directory with the tools of the repository: the one that lists tools already, otherwise the one of Git, otherwise that of the project.</summary>
    private static string RepositoryOf(string directory)
    {
        for (var at = new DirectoryInfo(directory); at is not null; at = at.Parent)
        {
            if (File.Exists(Path.Combine(at.FullName, ".config", "dotnet-tools.json")) || File.Exists(Path.Combine(at.FullName, "dotnet-tools.json")) || Path.Exists(Path.Combine(at.FullName, ".git")))
            {
                return at.FullName;
            }
        }

        return directory;
    }

    private sealed class Questions(StartHost host, bool yes)
    {
        public bool YesNo(string question, bool suggested)
        {
            while (!yes)
            {
                host.Output.Write($"{question} {(suggested ? "[Y/n]" : "[y/N]")} ");
                switch (Answer().ToUpperInvariant())
                {
                    case "": return suggested;
                    case "Y" or "YES": return true;
                    case "N" or "NO": return false;
                }
            }

            return suggested;
        }

        public int Choice(string question, IReadOnlyList<string> options)
        {
            if (yes)
            {
                throw new UsageException($"There are {options.Count} projects here. Name one with --{OptionNames.Project}.");
            }

            List(question, options);
            while (true)
            {
                host.Output.Write($"1-{options.Count}: ");
                if (Number(Answer(), options.Count) is { } number)
                {
                    return number;
                }
            }
        }

        /// <summary>Only VS Code can be found and filled by a command, so it alone is suggested.</summary>
        public IReadOnlyList<Editor> Editors()
        {
            var found = host.Locate("code") is not null;
            if (yes)
            {
                return found ? [StartCommand.Editors[0]] : [];
            }

            List("Which editors do you use?", [.. StartCommand.Editors.Select(e => e.Name + (found && e.Option == "vscode" ? " (found)" : "")), "none of them"]);
            var none = StartCommand.Editors.Length;
            while (true)
            {
                host.Output.Write($"Numbers, with commas between them [{(found ? 1 : none + 1)}]: ");
                var answer = Answer();
                var numbers = answer.Length == 0 ? [found ? 0 : none] : answer.Split(',').Select(n => Number(n.Trim(), none + 1)).ToList();
                if (!numbers.Contains(null))
                {
                    return [.. StartCommand.Editors.Where((_, i) => numbers.Contains(i))];
                }
            }
        }

        private void List(string question, IReadOnlyList<string> options)
        {
            host.Output.WriteLine(question);
            for (var i = 0; i < options.Count; i++)
            {
                host.Output.WriteLine($"  {i + 1}  {options[i]}");
            }
        }

        private static int? Number(string text, int count)
            => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= count ? number - 1 : null;

        private string Answer() => host.Input.ReadLine()?.Trim() ?? throw new UsageException("The input ended before every question was answered. Nothing was changed.");
    }
}
