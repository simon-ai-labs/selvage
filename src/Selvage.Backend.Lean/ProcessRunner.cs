namespace Selvage.Backend.Lean;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut, TimeSpan Elapsed, string CommandLine)
{
    public bool Started { get; init; } = true;

    /// <summary>How the run ended: <c>Ok</c> only if the tool was found, ran to its end and reported success.</summary>
    public ToolOutcome Outcome
    {
        [Verify]
        get
        {
            Spec.Ensures((ToolOutcome r) => (r == ToolOutcome.Ok) == (Started && !TimedOut && ExitCode == 0));
            Spec.Ensures((ToolOutcome r) => (r == ToolOutcome.NotFound) == !Started);
            Spec.Ensures((ToolOutcome r) => (r == ToolOutcome.TimedOut) == (Started && TimedOut));
            Spec.Ensures((ToolOutcome r) => (r == ToolOutcome.Failed) == (Started && !TimedOut && ExitCode != 0));

            return ToolRun.Outcome(Started, TimedOut, ExitCode);
        }
    }
}

/// <summary>
/// Starts a tool as a separate process (LS-16). Arguments are passed individually,
/// never through a shell and never as a concatenated string; spaces and
/// special characters in paths are therefore harmless. On timeout or cancellation
/// the entire process tree is terminated.
/// </summary>
public static class ProcessRunner
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> Counts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How often this process has started a tool, by the name of its file without an extension.</summary>
    public static long Starts(string tool) => Counts.GetValueOrDefault(tool);

    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
    {
        var commandLine = fileName + " " + string.Join(" ", arguments.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));

        // A bare tool name is looked up on the search path only. Process.Start would otherwise look in
        // the directory of the running executable (and on Unix in the working directory) first, so that
        // a test host started as .../dotnet/dotnet finds dotnet even when it is not on the search path.
        var executable = Locate(fileName);
        if (executable is null)
        {
            return new ProcessResult(-1, "", $"'{fileName}' was not found on the search path.", false, TimeSpan.Zero, commandLine) { Started = false };
        }

        var watch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = StartInfo(executable, arguments, workingDirectory, environment) };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (stdout) { stdout.Append(e.Data).Append('\n'); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (stderr) { stderr.Append(e.Data).Append('\n'); } } };
        try
        {
            process.Start();
            Counts.AddOrUpdate(Path.GetFileNameWithoutExtension(executable), 1, (_, n) => n + 1);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            return new ProcessResult(-1, "", e.Message, false, watch.Elapsed, commandLine) { Started = false };
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process has exited in the meantime.
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (!timedOut)
            {
                throw;
            }
        }

        // Wait for pending output of the asynchronous readers.
        process.WaitForExit();
        return new ProcessResult(timedOut ? -1 : process.ExitCode, stdout.ToString(), stderr.ToString(), timedOut, watch.Elapsed, commandLine);
    }

    /// <summary>Starts a process that goes on when this one ends. Its input is closed, and nobody reads what it writes.</summary>
    /// <returns>Whether it was started.</returns>
    public static bool StartAlone(string fileName, IReadOnlyList<string> arguments, string workingDirectory)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (Locate(fileName) is not { } executable)
        {
            return false;
        }

        using var process = new Process { StartInfo = StartInfo(executable, arguments, workingDirectory, null) };

        // On Windows it would otherwise hold the output of its caller open, and whoever reads that to its end would wait until it ends.
        process.StartInfo.InheritedHandles = [];
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }

        process.StandardInput.Close();
        return true;
    }

    private static ProcessStartInfo StartInfo(string executable, IReadOnlyList<string> arguments, string? workingDirectory, IReadOnlyDictionary<string, string?>? environment)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (workingDirectory is not null)
        {
            start.WorkingDirectory = workingDirectory;
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                start.Environment[key] = value;
            }
        }

        return start;
    }

    /// <summary>
    /// The path of a tool: a path with a directory is returned unchanged, a bare name is searched in the
    /// directories of PATH (on Windows also with the extensions .exe, .cmd and .bat). Null if not found. An entry
    /// that is no full path, such as <c>.</c>, does not count: a program is never one of the current directory.
    /// </summary>
    public static string? Locate(string fileName)
    {
        if (fileName.IndexOfAny(['/', '\\']) >= 0)
        {
            return fileName;
        }

        string[] extensions = OperatingSystem.IsWindows() ? ["", ".exe", ".cmd", ".bat"] : [""];
        var path = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return path.Where(Path.IsPathFullyQualified).SelectMany(d => extensions.Select(e => Path.Combine(d, fileName + e))).FirstOrDefault(File.Exists);
    }
}
