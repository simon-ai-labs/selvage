using Sizzle.Backend.LeanCil;

namespace Sizzle.Tests;

/// <summary>
/// Stand-in for the external verifier in component tests: a small script that prints prepared
/// output, exits with a chosen code or hangs. It checks nothing and proves
/// nothing; its sole purpose is to produce every response of the tool (missing, timeout, error code,
/// invalid report, valid report) at the client. The real verifier only runs
/// in the acceptance tests.
/// </summary>
internal sealed class FakeTool : IDisposable
{
    private const string ExitVariable = "SIZZLE_FAKE_EXIT";

    private const string WindowsScript = """
        @echo off
        echo %* > "%~dp0args.txt"
        cd > "%~dp0cwd.txt"
        if exist "%~dp0hang" ping -n 60 127.0.0.1 > nul
        if exist "%~dp0stdout.txt" type "%~dp0stdout.txt"
        if exist "%~dp0stderr.txt" type "%~dp0stderr.txt" 1>&2
        exit %SIZZLE_FAKE_EXIT%
        """;

    private const string UnixScript = """
        #!/bin/sh
        dir=$(dirname "$0")
        echo "$@" > "$dir/args.txt"
        pwd > "$dir/cwd.txt"
        if [ -f "$dir/hang" ]; then sleep 60; fi
        if [ -f "$dir/stdout.txt" ]; then cat "$dir/stdout.txt"; fi
        if [ -f "$dir/stderr.txt" ]; then cat "$dir/stderr.txt" >&2; fi
        exit "${SIZZLE_FAKE_EXIT:-0}"
        """;

    public FakeTool()
    {
        Home = Directory.CreateTempSubdirectory("sizzle-fake-tool").FullName;
        if (OperatingSystem.IsWindows())
        {
            Executable = Path.Combine(Home, "leancil.cmd");
            File.WriteAllText(Executable, WindowsScript.ReplaceLineEndings("\r\n") + "\r\n");
        }
        else
        {
            Executable = Path.Combine(Home, "leancil");
            File.WriteAllText(Executable, UnixScript.ReplaceLineEndings("\n") + "\n");
            File.SetUnixFileMode(Executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Directory of the script; the prepared outputs are stored here as well.</summary>
    public string Home { get; }

    public string Executable { get; }

    public FakeTool Prints(string standardOutput)
    {
        File.WriteAllText(Path.Combine(Home, "stdout.txt"), standardOutput);
        return this;
    }

    public FakeTool Complains(string standardError)
    {
        File.WriteAllText(Path.Combine(Home, "stderr.txt"), standardError);
        return this;
    }

    /// <summary>The tool does not respond until it is terminated.</summary>
    public FakeTool Hangs()
    {
        File.WriteAllText(Path.Combine(Home, "hang"), "");
        return this;
    }

    /// <summary>The arguments of the last invocation, as they arrived at the tool.</summary>
    public string Arguments => File.ReadAllText(Path.Combine(Home, "args.txt")).Trim();

    /// <summary>The working directory of the last invocation.</summary>
    public string WorkingDirectory => File.ReadAllText(Path.Combine(Home, "cwd.txt")).Trim();

    public static IReadOnlyDictionary<string, string?> ExitCode(int code)
        => new Dictionary<string, string?> { [ExitVariable] = code.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    public LeanCilClient Client(int exitCode = 0, TimeSpan? timeout = null)
        => new(Executable, timeout ?? TimeSpan.FromMinutes(1), ExitCode(exitCode));

    public void Dispose()
    {
        // After a terminated process tree, Windows occasionally releases the files only shortly afterwards.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                Directory.Delete(Home, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
