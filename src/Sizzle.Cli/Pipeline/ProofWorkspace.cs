using System.Text;
using Sizzle.Backend.LeanCil;
using Sizzle.Evidence;

namespace Sizzle.Cli.Pipeline;

/// <summary>
/// Creates the Lean package of a project: lakefile with the pinned LeanCIL revision, the
/// toolchain and the Lean library Sizzle (contract semantics and tactics). Existing files
/// are never overwritten.
/// </summary>
public static class ProofWorkspace
{
    /// <summary>Directory of the bundled Lean library: in the SDK package <c>lean/</c> next to <c>tools/</c>.</summary>
    public static string DefaultLibrary => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "lean"));

    public static async Task<int> InitAsync(string proofs, string name, ToolchainLock toolLock, string library, TextWriter output)
    {
        if (name.Length == 0 || !char.IsLetter(name[0]) || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
        {
            throw new ArgumentException($"'{name}' is not a valid name for a Lean library.");
        }

        if (!File.Exists(Path.Combine(library, "Sizzle.lean")))
        {
            throw new ArgumentException($"Lean library Sizzle not found under '{library}' (--library).");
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
            # Lean package of the evidence for {name}. Created by 'sizzle init'.
            name = "{root.ToLowerInvariant()}_proofs"
            version = "0.1.0"
            defaultTargets = ["Sizzle"]

            [[require]]
            name = "leancil"
            git = "{(toolLock.LeanCil.Repository.EndsWith(".git", StringComparison.Ordinal) ? toolLock.LeanCil.Repository : toolLock.LeanCil.Repository + ".git")}"
            rev = "{toolLock.LeanCil.Revision}"

            # Contract semantics and tactics. Do not change; comes from the Sizzle SDK.
            [[lean_lib]]
            name = "Sizzle"

            # Proofs about the methods of {name}: {root}/<Method>.lean, theorem {root}.<Method>.obligation.
            # They import `Extracted` and are therefore built only by the verification.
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
            ? $"Lean package {proofs} already exists; nothing changed."
            : $"Lean package {proofs} created: {string.Join(", ", created.Order(StringComparer.Ordinal))}");

        // Resolve the dependency and build the library. A prebuilt state from
        // SIZZLE_HOME/cache saves the long first compilation of LeanCIL.
        var lake = Path.Combine(proofs, ".lake");
        var cache = Path.Combine(Toolchain.Home, "cache", toolLock.LeanCil.Revision, ".lake");
        if (!Directory.Exists(lake) && Directory.Exists(cache))
        {
            output.WriteLine("Reusing the prebuilt LeanCIL library ...");
            CopyTree(cache, lake);
        }

        output.WriteLine("Building the Lean library (the first time without a cache: several minutes) ...");
        var build = await ProcessRunner.RunAsync("lake", ["build", "Sizzle"], proofs, TimeSpan.FromHours(2)).ConfigureAwait(false);
        if (build.ExitCode != 0)
        {
            output.WriteLine(build.StandardOutput);
            Console.Error.WriteLine("Error: lake build Sizzle failed. " + build.StandardError.Trim());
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
