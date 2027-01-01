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

    public static Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
        => RunToFileAsync(null, fileName, arguments, workingDirectory, timeout, environment, cancellationToken);

    /// <summary>
    /// As above, but what the tool writes to its output goes to a file, byte for byte, and not into the result. An export for the second kernel has some ten megabytes that only another program reads;
    /// line by line in strings it costs the tool seconds and several times the memory.
    /// </summary>
    /// <param name="outputFile">Is written anew. Null: the output is in the result.</param>
    public static async Task<ProcessResult> RunToFileAsync(
        string? outputFile,
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var commandLine = fileName + " " + string.Join(" ", arguments.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));

        // A bare tool name is looked up on the search path only. Process.Start would otherwise look in
        // the directory of the running executable (and on Unix in the working directory) first, so that
        // a test host started as .../dotnet/dotnet finds dotnet even when it is not on the search path.
        var executable = Locate(fileName);
        if (executable is null)
        {
            return new ProcessResult(-1, "", $"'{fileName}' was not found on the search path.", false, TimeSpan.Zero, commandLine) { Started = false };
        }

        var start = StartInfo(executable, arguments, workingDirectory, environment, outlives: false);
        var watch = Stopwatch.StartNew();
        await using var file = outputFile is null ? null : File.Create(outputFile);
        using var process = new Process { StartInfo = start };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (stdout) { stdout.Append(e.Data).Append('\n'); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (stderr) { stderr.Append(e.Data).Append('\n'); } } };
        try
        {
            process.Start();
            ProcessCount.Started();
            Counts.AddOrUpdate(Path.GetFileNameWithoutExtension(executable), 1, (_, n) => n + 1);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            return new ProcessResult(-1, "", e.Message, false, watch.Elapsed, commandLine) { Started = false };
        }

        process.StandardInput.Close();
        var copied = Task.CompletedTask;
        if (file is null)
        {
            process.BeginOutputReadLine();
        }
        else
        {
#pragma warning disable CA2025 // The task is awaited below, after the process has ended, also if the run is cancelled.
            copied = CopyAsync(process.StandardOutput.BaseStream, file);
#pragma warning restore CA2025
        }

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
                // The output has ended with the process, and nothing may write to the file any more when the caller closes it. What went wrong here is the cancellation.
                await copied.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                throw;
            }
        }

        // Wait for pending output of the asynchronous readers.
        process.WaitForExit();
        await copied.ConfigureAwait(false);
        return new ProcessResult(timedOut ? -1 : process.ExitCode, stdout.ToString(), stderr.ToString(), timedOut, watch.Elapsed, commandLine);
    }

    /// <summary>If the file cannot be written, the output is closed: the tool then ends instead of waiting for somebody to read on.</summary>
    private static async Task CopyAsync(Stream output, FileStream file)
    {
        await using (output.ConfigureAwait(false))
        {
            await output.CopyToAsync(file, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Starts a process that is given its input while it runs. Whoever asks for it ends it. What it writes to the error output is read and dropped.</summary>
    /// <param name="outlives">It goes on when this process ends, as the live service does.</param>
    /// <returns>Null if it cannot be started.</returns>
    public static Process? StartOpen(string fileName, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, bool outlives = false)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (Locate(fileName) is not { } executable)
        {
            return null;
        }

        var process = new Process { StartInfo = StartInfo(executable, arguments, workingDirectory, environment, outlives) };
        try
        {
            process.Start();
            ProcessCount.Started();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            process.Dispose();
            return null;
        }

        process.BeginErrorReadLine();
        return process;
    }

    /// <summary>How every tool is started. The system ends it when this process ends, however that happens.</summary>
    /// <param name="outlives">It goes on then.</param>
    public static ProcessStartInfo StartInfo(string executable, IReadOnlyList<string> arguments, string? workingDirectory, IReadOnlyDictionary<string, string?>? environment, bool outlives)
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
            // Otherwise a child that stays would on Windows hold the output of the caller of Selvage open, and whoever reads that to its end would wait for the child, too.
            InheritedHandles = [],
        };
        // macOS has no such thing; there only the token ends the children. On Linux it does not reach what the child itself has started.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            start.KillOnParentExit = !outlives;
        }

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
