namespace Sizzle.Cli;

/// <summary>
/// Findet die Werkzeuge des Pruefers ohne Zutun des Aufrufers. Wer Sizzle ueber
/// <c>eng/setup</c> eingerichtet hat, muss keinen Suchpfad pflegen: Lean (elan), LeanCIL und das
/// .NET SDK des laufenden Builds werden dem Prozess und allen Kindprozessen vorangestellt.
/// Ein Werkzeug, das schon im Suchpfad steht, behaelt den Vorrang nicht: der Build, der die
/// Pruefung ausloest, bestimmt das SDK.
/// </summary>
public static class Toolchain
{
    /// <summary>Verzeichnis der Sizzle-Werkzeuge; <c>SIZZLE_HOME</c> ueberschreibt es.</summary>
    public static string Home =>
        Environment.GetEnvironmentVariable("SIZZLE_HOME") is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sizzle");

    public static void Prepare()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var front = new List<string>();

        // Das SDK, unter dem dieser Prozess laeuft (bei einem Build: das SDK des Builds).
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

        // Die gepruefte LeanCIL-Bibliothek (rund 1,2 GB, einmal gebaut) liegt bei den Sizzle-Werkzeugen,
        // damit Build, Kommandozeile und Entwicklungsumgebung denselben Vorrat benutzen.
        if (Environment.GetEnvironmentVariable("LEANCIL_CACHE_DIR") is null or "" && Directory.Exists(Home))
        {
            Environment.SetEnvironmentVariable("LEANCIL_CACHE_DIR", Path.Combine(Home, "cache", "leancil"));
        }

        // Lake startet je Arbeiter einen Lean-Prozess, und jeder belegt beim Bau der LeanCIL-Bibliothek
        // rund 3 GB. Ohne Grenze starten so viele Prozesse wie Kerne; auf Rechnern mit vielen Kernen
        // und wenig Speicher scheitert der Bau dann mit "failed to read file". Ein gesetzter Wert gilt.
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

    /// <summary>Ein Arbeiter je 4 GB Arbeitsspeicher, mindestens einer, hoechstens einer je Kern.</summary>
    public static int LeanWorkers(int processors, long memoryBytes)
        => (int)Math.Clamp(memoryBytes / (4L << 30), 1, Math.Max(1, processors));

    private static bool OnPath(string tool, IEnumerable<string> path)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat"] : [string.Empty];
        return path.Any(d => extensions.Any(e => File.Exists(Path.Combine(d, tool + e))));
    }
}
