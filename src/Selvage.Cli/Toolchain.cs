using System.Text.RegularExpressions;
using Selvage.Backend.Lean;

namespace Selvage.Cli;

/// <summary>
/// Finds the tools of the verifier without any action by the caller. Anyone who set up Lean via
/// <c>selvage setup</c> does not have to maintain a search path: Lean and the
/// .NET SDK of the running build are put first for the process and all child processes.
/// A tool that is already on the search path does not keep precedence: the build that
/// triggers the verification determines the SDK.
/// </summary>
public static partial class Toolchain
{
    /// <summary>Directory of the Selvage tools; <c>SELVAGE_HOME</c> overrides it.</summary>
    public static string Home =>
        Environment.GetEnvironmentVariable("SELVAGE_HOME") is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".selvage");

    /// <summary>Platform of this process in the notation of the toolchain lock, for example <c>win-x64</c>.</summary>
    public static string Platform =>
        (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsMacOS() ? "osx" : "other")
        + "-" + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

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
        var elan = Path.Combine(profile, ".elan", "bin");
        if (!OnPath("lake", current) && Directory.Exists(elan))
        {
            front.Add(elan);
        }

        // Lake starts one Lean process per worker. Without a limit as many processes start as there are
        // cores; on machines with many cores and little memory a build can then fail with "failed to read
        // file". A value that is set is kept.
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

    [GeneratedRegex(@"^leanprover/lean4:(v[0-9]+(?:\.[0-9]+)*(?:-[0-9A-Za-z]+)?)$")]
    private static partial Regex PinnedLean();

    /// <summary>
    /// Directory into which <c>selvage setup</c> puts the pinned Lean, one per version; <see langword="null"/>
    /// if the lock names no release of Lean (<c>leanprover/lean4:v4.35.0</c>), because the name becomes a path.
    /// </summary>
    public static string? LeanDirectory(string leanToolchain)
        => PinnedLean().Match(leanToolchain) is { Success: true } pinned ? Path.Combine(Home, "lean", pinned.Groups[1].Value) : null;

    /// <summary>
    /// The installed distribution of exactly this toolchain: the one of <c>selvage setup</c>, otherwise the
    /// one of elan. <see langword="null"/> if neither has it; another version is never taken instead.
    /// </summary>
    public static string? FindLean(string leanToolchain)
    {
        if (LeanDirectory(leanToolchain) is not { } own)
        {
            return null;
        }

        var elan = Environment.GetEnvironmentVariable("ELAN_HOME") is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".elan");
        var name = leanToolchain.Replace("/", "--", StringComparison.Ordinal).Replace(":", "---", StringComparison.Ordinal);
        string[] candidates = [own, Path.Combine(elan, "toolchains", name)];
        return candidates.FirstOrDefault(LeanInstaller.HasLake);
    }

    /// <summary>
    /// Puts the pinned Lean first for this process and its child processes. If it is not installed,
    /// the search path stays as it is, and the version check of the run decides.
    /// </summary>
    public static void UseLean(string leanToolchain)
    {
        if (FindLean(leanToolchain) is { } lean)
        {
            Environment.SetEnvironmentVariable("PATH", Path.Combine(lean, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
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
