using System.Runtime.InteropServices;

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
        Environment.GetEnvironmentVariable(EnvironmentVariables.SelvageHome) is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".selvage");

    /// <summary>The Lake executable of a caller who brings Lean; <see langword="null"/> if <c>SELVAGE_LAKE</c> is missing or empty.</summary>
    public static string? OwnLake => Environment.GetEnvironmentVariable(EnvironmentVariables.SelvageLake) is { Length: > 0 } lake ? lake : null;

    /// <summary>The Lake of a command that is not told another one: the caller's own, otherwise the one on the search path.</summary>
    public static string Lake => OwnLake ?? Tools.Lake;

    /// <summary>Platform of this machine in the notation of the toolchain lock, for example <c>win-x64</c>.</summary>
    public static string Platform => PlatformName(
        OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsLinux() ? OSPlatform.Linux : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Create("OTHER"),
        RuntimeInformation.OSArchitecture);

    /// <summary>
    /// The name of a platform in the toolchain lock. The processor is that of the machine and not of this process: a Mac with an Apple processor also runs
    /// processes for x64, and Lean is installed for the machine.
    /// </summary>
    public static string PlatformName(OSPlatform system, Architecture architecture)
        => (system == OSPlatform.Windows ? "win" : system == OSPlatform.Linux ? "linux" : system == OSPlatform.OSX ? "osx" : "other") + "-" + architecture.ToString().ToLowerInvariant();

    public static void Prepare()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var front = new List<string>();

        // The SDK this process runs under (in a build: the SDK of the build).
        var host = Environment.GetEnvironmentVariable(EnvironmentVariables.DotnetHostPath) is { Length: > 0 } named ? named : Environment.ProcessPath;
        if (host is not null && Path.GetFileNameWithoutExtension(host).Equals(Tools.Dotnet, StringComparison.OrdinalIgnoreCase))
        {
            front.Add(Path.GetDirectoryName(host)!);
        }
        else if (Directory.Exists(Path.Combine(Home, Tools.Dotnet)))
        {
            front.Add(Path.Combine(Home, Tools.Dotnet));
        }

        var current = (Environment.GetEnvironmentVariable(EnvironmentVariables.Path) ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var elan = Path.Combine(profile, ".elan", "bin");
        if (!OnPath(Tools.Lake, current) && Directory.Exists(elan))
        {
            front.Add(elan);
        }

        // Lake starts one Lean process per worker. Without a limit as many processes start as there are
        // cores; on machines with many cores and little memory a build can then fail with "failed to read
        // file". A value that is set is kept.
        if (Environment.GetEnvironmentVariable(EnvironmentVariables.LeanNumThreads) is null or "")
        {
            Environment.SetEnvironmentVariable(EnvironmentVariables.LeanNumThreads, LeanWorkers(
                Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (front.Count > 0)
        {
            Environment.SetEnvironmentVariable(EnvironmentVariables.Path, string.Join(Path.PathSeparator, front.Concat(current)));
        }

        if (front.Count > 0 && File.Exists(Path.Combine(front[0], OperatingSystem.IsWindows() ? "dotnet.exe" : Tools.Dotnet)))
        {
            Environment.SetEnvironmentVariable(EnvironmentVariables.DotnetRoot, front[0]);
        }
    }

    [GeneratedRegex(@"^leanprover/lean4:(v[0-9]+(?:\.[0-9]+)*(?:-[0-9A-Za-z]+)?)\z")]
    private static partial Regex PinnedLean();

    /// <summary>
    /// Directory into which <c>selvage setup</c> puts the pinned Lean, one per version; <see langword="null"/>
    /// if the lock names no release of Lean (<c>leanprover/lean4:v4.37.1</c>), because the name becomes a path.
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

        var elan = Environment.GetEnvironmentVariable(EnvironmentVariables.ElanHome) is { Length: > 0 } home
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
            Environment.SetEnvironmentVariable(EnvironmentVariables.Path, Path.Combine(lean, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable(EnvironmentVariables.Path));
        }
    }

    /// <summary>
    /// How many Lean processes the memory allows: one may reach its limit of 4 GB, and each further one is counted with 2 GB, more than nearly every proof was measured to need (ADR-15).
    /// At least one, at most one per core.
    /// </summary>
    [Verify]
    public static int LeanWorkers(int processors, long memoryBytes)
    {
        Spec.Ensures((int r) => r >= 1 && (r == 1 || r <= processors));
        Spec.Ensures((int r) => r == 1 || 4_294_967_296L + (r - 1L) * 2_147_483_648L <= memoryBytes);
        Spec.Ensures((int r) => r >= processors || 4_294_967_296L + r * 2_147_483_648L > memoryBytes);

        var further = memoryBytes < 4L << 30 ? 0 : (memoryBytes - (4L << 30)) / (2L << 30);

        // The cast loses nothing: what is converted is below the number of cores.
        return AtMostOnePerCore(further < processors ? (int)further + 1 : processors, processors);
    }

    /// <summary>
    /// How many Lean processes a run has at the same time: <c>LEAN_NUM_THREADS</c>, which <see cref="Prepare"/> derives from cores and memory
    /// unless it is set, at least one and at most one per core.
    /// </summary>
    public static int Workers()
        => Workers(int.TryParse(Environment.GetEnvironmentVariable(EnvironmentVariables.LeanNumThreads), NumberStyles.None, CultureInfo.InvariantCulture, out var set) ? set : null,
            Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    /// <summary>The number that is set counts, within the cores; without one the memory decides.</summary>
    [Verify]
    public static int Workers(int? set, int processors, long memoryBytes)
    {
        Spec.Ensures((int r) => r >= 1 && (r == 1 || r <= processors));
        Spec.Ensures((int r) => !set.HasValue || ((r == 1 || r <= set.GetValueOrDefault()) && (r >= set.GetValueOrDefault() || r >= processors)));
        Spec.Ensures((int r) => set.HasValue || r == 1 || 4_294_967_296L + (r - 1L) * 2_147_483_648L <= memoryBytes);
        Spec.Ensures((int r) => set.HasValue || r >= processors || 4_294_967_296L + r * 2_147_483_648L > memoryBytes);

        return set is { } wanted ? AtMostOnePerCore(wanted, processors) : LeanWorkers(processors, memoryBytes);
    }

    /// <summary>The number wanted, but at least one and at most one per core.</summary>
    [Verify]
    public static int AtMostOnePerCore(int wanted, int processors)
    {
        Spec.Ensures((int r) => r >= 1 && (r == 1 || (r <= processors && r <= wanted)));
        Spec.Ensures((int r) => r >= wanted || r >= processors);

        return wanted < 1 || processors < 1 ? 1 : wanted < processors ? wanted : processors;
    }

    private static bool OnPath(string tool, IEnumerable<string> path)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat"] : [string.Empty];
        return path.Any(d => extensions.Any(e => File.Exists(Path.Combine(d, tool + e))));
    }
}
