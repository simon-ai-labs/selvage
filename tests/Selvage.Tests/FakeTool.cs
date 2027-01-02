namespace Selvage.Tests;

/// <summary>
/// Stand-in for Lake and Lean in component tests: a small script that prints prepared
/// output and exits with a chosen code. It checks nothing and proves
/// nothing; its sole purpose is to produce the responses of the tool (missing, error code,
/// invalid report, valid report) at the runner. The real verifier only runs
/// in the acceptance tests.
/// </summary>
internal sealed class FakeTool : IDisposable
{
    private const string ExitVariable = "SELVAGE_FAKE_EXIT";
    public const string EnvironmentExitVariable = "SELVAGE_FAKE_ENVIRONMENT_EXIT";

    /// <summary>How <c>lake build</c> ends, if not as every other call.</summary>
    public const string BuildExitVariable = "SELVAGE_FAKE_BUILD_EXIT";

    private const string WindowsScript = """
        @echo off
        if not "%1"=="env" goto other
        echo asked>> "%~dp0environment-asked.txt"
        if exist "%~dp0environment.txt" type "%~dp0environment.txt"
        if exist "%~dp0environment.txt" exit %SELVAGE_FAKE_ENVIRONMENT_EXIT%
        echo LEAN=%~f0
        echo LEAN_PATH=%~dp0compiled
        echo LEAN_SYSROOT=%~dp0toolchain
        exit 0
        :other
        echo %LEAN_PATH%> "%~dp0leanpath.txt"
        echo %* > "%~dp0args.txt"
        cd > "%~dp0cwd.txt"
        if exist "%~dp0echoes.txt" for %%a in (%*) do set "question=%%~a"
        if exist "%~dp0echoes.txt" type "%question%"
        if exist "%~dp0echoes.txt" type "%question%" >> "%~dp0questions.txt"
        if exist "%~dp0stdout.txt" type "%~dp0stdout.txt"
        if exist "%~dp0stderr.txt" type "%~dp0stderr.txt" 1>&2
        if "%1"=="build" if exist "%~dp0target.txt" for /f "usebackq delims=" %%f in ("%~dp0target.txt") do echo -- built>> "%%f"
        if "%1"=="build" if exist "%~dp0compiles.txt" mkdir .lake\build\lib\lean
        if "%1"=="build" if exist "%~dp0compiles.txt" copy /y Selvage.lean .lake\build\lib\lean\Selvage.olean > nul
        if "%1"=="build" if defined SELVAGE_FAKE_BUILD_EXIT exit %SELVAGE_FAKE_BUILD_EXIT%
        exit %SELVAGE_FAKE_EXIT%
        """;

    private const string UnixScript = """
        #!/bin/sh
        dir=$(dirname "$0")
        if [ "$1" = env ]; then
          echo asked >> "$dir/environment-asked.txt"
          if [ -f "$dir/environment.txt" ]; then cat "$dir/environment.txt"; exit "${SELVAGE_FAKE_ENVIRONMENT_EXIT:-0}"; fi
          printf 'LEAN=%s\nLEAN_PATH=%s\nLEAN_SYSROOT=%s\n' "$0" "$dir/compiled" "$dir/toolchain"
          exit 0
        fi
        echo "$LEAN_PATH" > "$dir/leanpath.txt"
        echo "$@" > "$dir/args.txt"
        pwd > "$dir/cwd.txt"
        if [ -f "$dir/echoes.txt" ]; then for question; do :; done; tee -a "$dir/questions.txt" < "$question"; fi
        if [ -f "$dir/stdout.txt" ]; then cat "$dir/stdout.txt"; fi
        if [ -f "$dir/stderr.txt" ]; then cat "$dir/stderr.txt" >&2; fi
        if [ "$1" = build ] && [ -f "$dir/target.txt" ]; then echo "-- built" >> "$(cat "$dir/target.txt")"; fi
        if [ "$1" = build ] && [ -f "$dir/link.txt" ]; then ln -s gone "$(cat "$dir/link.txt")"; fi
        if [ "$1" = build ] && [ -f "$dir/compiles.txt" ]; then mkdir -p .lake/build/lib/lean; cp Selvage.lean .lake/build/lib/lean/Selvage.olean; fi
        if [ "$1" = build ]; then exit "${SELVAGE_FAKE_BUILD_EXIT:-${SELVAGE_FAKE_EXIT:-0}}"; fi
        exit "${SELVAGE_FAKE_EXIT:-0}"
        """;

    public FakeTool()
    {
        Home = Directory.CreateTempSubdirectory("selvage-fake-tool").FullName;
        if (OperatingSystem.IsWindows())
        {
            Executable = Path.Combine(Home, "lake.cmd");
            File.WriteAllText(Executable, WindowsScript.ReplaceLineEndings("\r\n") + "\r\n");
        }
        else
        {
            Executable = Path.Combine(Home, "lake");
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

    /// <summary>Lets the tool print the file it is given, so that a question holds its own answer.</summary>
    public FakeTool Echoes()
    {
        File.WriteAllText(Path.Combine(Home, "echoes.txt"), "");
        return this;
    }

    /// <summary>All files that a tool with <see cref="Echoes"/> was given, one after the other.</summary>
    public string Questions => File.ReadAllText(Path.Combine(Home, "questions.txt"));

    /// <summary>Lets <c>lake build</c> leave a module where Lake puts one.</summary>
    public FakeTool Compiles()
    {
        File.WriteAllText(Path.Combine(Home, "compiles.txt"), "");
        return this;
    }

    public FakeTool Complains(string standardError)
    {
        File.WriteAllText(Path.Combine(Home, "stderr.txt"), standardError);
        return this;
    }

    /// <summary>What <c>lake env</c> prints. Without this it names the script itself as Lean, so that one stand-in plays both.</summary>
    public FakeTool Names(string environment)
    {
        File.WriteAllText(Path.Combine(Home, "environment.txt"), environment);
        return this;
    }

    /// <summary>How often Lake was asked for the environment.</summary>
    public int EnvironmentsAsked => File.Exists(Path.Combine(Home, "environment-asked.txt")) ? File.ReadAllLines(Path.Combine(Home, "environment-asked.txt")).Length : 0;

    /// <summary>The <c>LEAN_PATH</c> of the last invocation that was no question for the environment.</summary>
    public string SearchPath => File.ReadAllText(Path.Combine(Home, "leanpath.txt")).Trim();

    /// <summary>The command <c>build</c> appends a line to this file, as if somebody wrote it in that moment.</summary>
    public FakeTool Changes(string file)
    {
        File.WriteAllText(Path.Combine(Home, "target.txt"), file);
        return this;
    }

    /// <summary>The command <c>build</c> leaves a link to nothing here, as Emacs does next to a file that is being changed. Not on Windows.</summary>
    public FakeTool Links(string file)
    {
        File.WriteAllText(Path.Combine(Home, "link.txt"), file);
        return this;
    }

    /// <summary>Whether the tool was started at all.</summary>
    public bool WasAsked => File.Exists(Path.Combine(Home, "args.txt"));

    /// <summary>The arguments of the last invocation that was no question for the environment, as they arrived at the tool.</summary>
    public string Arguments => File.ReadAllText(Path.Combine(Home, "args.txt")).Trim();

    /// <summary>The working directory of the last invocation.</summary>
    public string WorkingDirectory => File.ReadAllText(Path.Combine(Home, "cwd.txt")).Trim();

    public static IReadOnlyDictionary<string, string?> ExitCode(int code)
        => new Dictionary<string, string?> { [ExitVariable] = code.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    public LeanRunner Runner(int exitCode = 0, TimeSpan? timeout = null)
        => new(Executable, timeout ?? TimeSpan.FromMinutes(1), ExitCode(exitCode));

    /// <summary>
    /// The runner returns only after the script has exited, so nothing holds the directory any more. If it
    /// cannot be deleted, the test fails: a process that is still running would be the finding.
    /// </summary>
    public void Dispose() => Directory.Delete(Home, recursive: true);
}

/// <summary>The cleanup of the stand-in: complete, and a failure of it is not swallowed.</summary>
[TestClass]
public sealed class FakeToolTests
{
    [TestMethod]
    public async Task DirectoryIsGoneAfterTheToolRan()
    {
        var tool = new FakeTool().Prints("out");
        var run = await ProcessRunner.RunAsync(tool.Executable, [], tool.Home, TimeSpan.FromMinutes(1), FakeTool.ExitCode(0));
        Assert.AreEqual(0, run.ExitCode, run.StandardError);
        tool.Dispose();
        Assert.IsFalse(Directory.Exists(tool.Home));
    }

    [TestMethod]
    public void FailedCleanupIsVisible()
    {
        var tool = new FakeTool();
        Directory.Delete(tool.Home, recursive: true);
        Assert.ThrowsExactly<DirectoryNotFoundException>(tool.Dispose);
    }
}
