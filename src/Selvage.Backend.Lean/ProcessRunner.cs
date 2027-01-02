namespace Selvage.Backend.Lean;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut, TimeSpan Elapsed, string CommandLine)
{
    public bool Started { get; init; } = true;

    /// <summary>The tool was ended because it wrote more than is kept. Only the beginning of its error output is here, after a sentence that says so.</summary>
    public bool WroteTooMuch { get; init; }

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

    /// <summary>Null after a success, otherwise what went wrong. A used-up time limit and a tool that could not be started are always named.</summary>
    /// <param name="failed">What is said about a tool that ran to its end and reported an error.</param>
    public string? Problem(string what, Func<ProcessResult, string> failed) => Outcome switch
    {
        ToolOutcome.Ok => null,
        ToolOutcome.NotFound => $"{what} could not be started: {StandardError.Trim()}",
        ToolOutcome.TimedOut => $"Timeout after {Elapsed.TotalSeconds:F0} s in {what}; the process tree was terminated.",
        _ => failed(this),
    };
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

    /// <summary>How many characters of each stream are kept, about 32 MB of memory. No tool is known that comes near it.</summary>
    public const int MostCharacters = 16_000_000;

    /// <summary>How long is waited for the rest of the output once the tool has ended. Only a process that it left behind can need it.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(5);

    /// <summary>One stream of a tool. It can still be read from when the result is made, because a process that the tool left behind holds it open.</summary>
    private sealed class Captured
    {
        private readonly Lock _lock = new();
        private readonly StringBuilder _text = new();

        /// <returns>False as soon as there is more than is kept.</returns>
        public async Task<bool> ReadAsync(TextReader from)
        {
            var buffer = new char[4096];
            while (await from.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false) is > 0 and var read)
            {
                lock (_lock)
                {
                    if (read > MostCharacters - _text.Length)
                    {
                        return false;
                    }

                    _text.Append(buffer, 0, read);
                }
            }

            return true;
        }

        /// <summary>The first lines. A tool that writes without end, such as Lean with every call on its stack, has said why before.</summary>
        public string Beginning()
        {
            lock (_lock)
            {
                return string.Join('\n', _text.ToString(0, Math.Min(_text.Length, 1000)).ReplaceLineEndings("\n").Split('\n').Take(4)).TrimEnd();
            }
        }

        /// <summary>What has been read so far. Every line ends with a line feed, also the last one.</summary>
        public string Text()
        {
            lock (_lock)
            {
                var lines = _text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                return lines.Length == 0 || lines[^1] == '\n' ? lines : lines + "\n";
            }
        }
    }

    public static Task<ProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
        => RunToFileAsync(null, fileName, arguments, workingDirectory, timeout, environment, cancellationToken);

    /// <summary>
    /// As above, but the tool writes its output into a file itself, and only the error output is in the result. An export for the second kernel has a hundred megabytes that only another program reads.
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
        string? refused;
        using var process = new Process { StartInfo = start };
        using (var file = outputFile is null ? null : RunFiles.Use(outputFile, path => File.OpenHandle(path, FileMode.Create, FileAccess.Write)))
        {
            if (file is not null)
            {
                (start.RedirectStandardOutput, start.StandardOutputEncoding, start.StandardOutputHandle) = (false, null, file);
            }

            refused = Start(process);
        }

        if (refused is not null)
        {
            return new ProcessResult(-1, "", refused, false, watch.Elapsed, commandLine) { Started = false };
        }

        process.StandardInput.Close();
        var (output, error) = (new Captured(), new Captured());
        List<Task<bool>> streams = [error.ReadAsync(process.StandardError), .. outputFile is null ? new[] { output.ReadAsync(process.StandardOutput) } : []];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var timedOut = false;
        try
        {
            var exited = process.WaitForExitAsync(limit.Token);
            await foreach (var ended in Task.WhenEach([exited, .. streams]).ConfigureAwait(false))
            {
                // The end of a stream says nothing about the end of the tool, and the other way round.
                if (ended == exited || ended is Task<bool> { IsCompletedSuccessfully: true, Result: false })
                {
                    await ended.ConfigureAwait(false);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
        }

        // Nothing is left to end after a tool that ended by itself.
        await EndAsync(process).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await Task.WhenAll(streams).WaitAsync(Rest, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A process that the tool left behind holds the output open. What the tool itself wrote is there, and how it ended decides.
        }

        if (streams.Exists(s => s is { IsCompletedSuccessfully: true, Result: false }))
        {
            return new ProcessResult(-1, "", $"'{fileName}' wrote more than {MostCharacters / 1_000_000} million characters and was ended.\n{error.Beginning()}".TrimEnd(), false, watch.Elapsed, commandLine) { WroteTooMuch = true };
        }

        return new ProcessResult(timedOut ? -1 : process.ExitCode, output.Text(), error.Text(), timedOut, watch.Elapsed, commandLine);
    }

    /// <summary>Ends the tool with everything below it, unless it has ended, and waits until it is gone.</summary>
    private static async Task EndAsync(Process process)
    {
        if (process.HasExited)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // The process has exited in the meantime.
        }

        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Starts a process that is given its input while it runs. Whoever asks for it ends it. What it writes to the error output goes nowhere.</summary>
    /// <param name="outlives">It goes on when this process ends, as the live service does.</param>
    /// <returns>Null if it cannot be started.</returns>
    public static Process? StartOpen(string fileName, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string?>? environment = null, bool outlives = false)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (Locate(fileName) is not { } executable)
        {
            return null;
        }

        using var nowhere = File.OpenNullHandle();
        var start = StartInfo(executable, arguments, workingDirectory, environment, outlives);
        (start.RedirectStandardError, start.StandardErrorEncoding, start.StandardErrorHandle) = (false, null, nowhere);
        var process = new Process { StartInfo = start };
        if (Start(process) is null)
        {
            return process;
        }

        process.Dispose();
        return null;
    }

    /// <summary>Starts a tool and counts it.</summary>
    /// <returns>Null, or why it cannot be started.</returns>
    private static string? Start(Process process)
    {
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            return e.Message;
        }

        ProcessCount.Started();
        Counts.AddOrUpdate(Path.GetFileNameWithoutExtension(process.StartInfo.FileName), 1, (_, n) => n + 1);
        return null;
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
