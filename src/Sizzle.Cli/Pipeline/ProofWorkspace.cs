using System.Text;
using Sizzle.Backend.LeanCil;
using Sizzle.Evidence;

namespace Sizzle.Cli.Pipeline;

/// <summary>
/// Legt das Lean-Paket eines Projekts an: lakefile mit der festgelegten LeanCIL-Revision, die
/// Toolchain und die Lean-Bibliothek Sizzle (Vertragssemantik und Taktiken). Vorhandene Dateien
/// werden nie ueberschrieben.
/// </summary>
public static class ProofWorkspace
{
    /// <summary>Verzeichnis der mitgelieferten Lean-Bibliothek: im SDK-Paket <c>lean/</c> neben <c>tools/</c>.</summary>
    public static string DefaultLibrary => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "lean"));

    public static async Task<int> InitAsync(string proofs, string name, ToolchainLock toolLock, string library, TextWriter output)
    {
        if (name.Length == 0 || !char.IsLetter(name[0]) || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
        {
            throw new ArgumentException($"'{name}' ist kein gueltiger Name fuer eine Lean-Bibliothek.");
        }

        if (!File.Exists(Path.Combine(library, "Sizzle.lean")))
        {
            throw new ArgumentException($"Lean-Bibliothek Sizzle nicht gefunden unter '{library}' (--library).");
        }

        Directory.CreateDirectory(proofs);
        var created = new List<string>();

        async Task Write(string relative, string content)
        {
            var path = Path.Combine(proofs, relative);
            if (File.Exists(path))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, content.ReplaceLineEndings("\n"), new UTF8Encoding(false)).ConfigureAwait(false);
            created.Add(relative);
        }

        var root = name.Split('.')[0];
        await Write("lakefile.toml", $"""
            # Lean-Paket der Nachweise von {name}. Angelegt von 'sizzle init'.
            name = "{root.ToLowerInvariant()}_proofs"
            version = "0.1.0"
            defaultTargets = ["Sizzle"]

            [[require]]
            name = "leancil"
            git = "{(toolLock.LeanCil.Repository.EndsWith(".git", StringComparison.Ordinal) ? toolLock.LeanCil.Repository : toolLock.LeanCil.Repository + ".git")}"
            rev = "{toolLock.LeanCil.Revision}"

            # Vertragssemantik und Taktiken. Nicht aendern; kommt aus dem Sizzle-SDK.
            [[lean_lib]]
            name = "Sizzle"

            # Beweise ueber die Methoden von {name}: {root}/<Methode>.lean, Satz {root}.<Methode>.obligation.
            # Sie importieren `Extracted` und werden deshalb nur durch die Pruefung gebaut.
            [[lean_lib]]
            name = "{root}"
            defaultFacets = []

            """).ConfigureAwait(false);
        await Write("lean-toolchain", toolLock.LeanToolchain + "\n").ConfigureAwait(false);
        await Write(".gitignore", ".lake/\nSizzleGenerated/\n").ConfigureAwait(false);

        foreach (var file in Directory.EnumerateFiles(library, "*.lean", SearchOption.AllDirectories))
        {
            await Write(Path.GetRelativePath(library, file), await File.ReadAllTextAsync(file).ConfigureAwait(false)).ConfigureAwait(false);
        }

        output.WriteLine(created.Count == 0
            ? $"Lean-Paket {proofs} ist bereits vorhanden; nichts geaendert."
            : $"Lean-Paket {proofs} angelegt: {string.Join(", ", created.Order(StringComparer.Ordinal))}");

        // Abhaengigkeit aufloesen und die Bibliothek bauen. Ein vorgebauter Stand aus
        // SIZZLE_HOME/cache erspart die lange Erstuebersetzung von LeanCIL.
        var lake = Path.Combine(proofs, ".lake");
        var cache = Path.Combine(Toolchain.Home, "cache", toolLock.LeanCil.Revision, ".lake");
        if (!Directory.Exists(lake) && Directory.Exists(cache))
        {
            output.WriteLine("Vorgebaute LeanCIL-Bibliothek wird uebernommen ...");
            CopyTree(cache, lake);
        }

        output.WriteLine("Lean-Bibliothek wird gebaut (beim ersten Mal ohne Vorrat: mehrere Minuten) ...");
        var build = await ProcessRunner.RunAsync("lake", ["build", "Sizzle"], proofs, TimeSpan.FromHours(2)).ConfigureAwait(false);
        if (build.ExitCode != 0)
        {
            output.WriteLine(build.StandardOutput);
            Console.Error.WriteLine("Fehler: lake build Sizzle ist gescheitert. " + build.StandardError.Trim());
            return ExitCodes.TechnicalError;
        }

        return 0;
    }

    public static void CopyTree(string from, string to)
    {
        foreach (var directory in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
        }

        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
        }
    }
}
