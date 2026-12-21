namespace Sizzle.Cli;

/// <summary>
/// Finds the tools of the verifier without any action by the caller. Anyone who set up Sizzle via
/// <c>eng/setup</c> does not have to maintain a search path: Lean (elan), LeanCIL and the
/// .NET SDK of the running build are put first for the process and all child processes.
/// A tool that is already on the search path does not keep precedence: the build that
/// triggers the verification determines the SDK.
/// </summary>
public static class Toolchain
{
    /// <summary>Directory of the Sizzle tools; <c>SIZZLE_HOME</c> overrides it.</summary>
    public static string Home =>
        Environment.GetEnvironmentVariable("SIZZLE_HOME") is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sizzle");

    public static void Prepare()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var front = new List<string>();

        // The SDK this process runs under (in a build: the SDK of the build).
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? Environment.ProcessPath;
        if (host is not null && Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            front.Add(Path.GetDirectoryName(host)!);
        }
        else if (Directory.Exists(Path.Combine(Home, "dotnet")))
        {
            front.Add(Path.Combine(Home, "dotnet"));
        }

        var current = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var (tool, directory) in new[]
        {
            ("lake", Path.Combine(profile, ".elan", "bin")),
            ("leancil", Path.Combine(Home, "LeanCIL", ".tools")),
        })
        {
            if (!OnPath(tool, current) && Directory.Exists(directory))
            {
                front.Add(directory);
            }
        }

        // The checked LeanCIL library (about 1.2 GB, built once) is kept with the Sizzle tools,
        // so that build, command line and IDE use the same cache.
        if (Environment.GetEnvironmentVariable("LEANCIL_CACHE_DIR") is null or "" && Directory.Exists(Home))
        {
            Environment.SetEnvironmentVariable("LEANCIL_CACHE_DIR", Path.Combine(Home, "cache", "leancil"));
        }

        // Lake starts one Lean process per worker, and each takes about 3 GB while building the LeanCIL
        // library. Without a limit as many processes start as there are cores; on machines with many cores
        // and little memory the build then fails with "failed to read file". A value that is set is kept.
        if (Environment.GetEnvironmentVariable("LEAN_NUM_THREADS") is null or "")
        {
            Environment.SetEnvironmentVariable("LEAN_NUM_THREADS", LeanWorkers(
                Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (front.Count > 0)
        {
            Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, front.Concat(current)));
        }

        if (front.Count > 0 && File.Exists(Path.Combine(front[0], OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet")))
        {
            Environment.SetEnvironmentVariable("DOTNET_ROOT", front[0]);
        }
    }

    /// <summary>One worker per 4 GB of memory, at least one, at most one per core.</summary>
    public static int LeanWorkers(int processors, long memoryBytes)
        => (int)Math.Clamp(memoryBytes / (4L << 30), 1, Math.Max(1, processors));

    private static bool OnPath(string tool, IEnumerable<string> path)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat"] : [string.Empty];
        return path.Any(d => extensions.Any(e => File.Exists(Path.Combine(d, tool + e))));
    }
}
