namespace Selvage.Cli.Pipeline;

/// <summary>
/// Creates the Lean package of a project: lakefile, the pinned toolchain and the Lean library
/// Selvage (contract semantics, CIL model, tactics). The library comes from the SDK and is
/// replaced whenever it differs; the package's own files are never overwritten, except a lakefile
/// from before ADR-04 that still requires LeanCIL.
/// </summary>
public static class ProofWorkspace
{
    /// <summary>Directory of the bundled Lean library: in the SDK package <c>lean/</c> next to <c>tools/</c>.</summary>
    public static string DefaultLibrary => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "lean"));

    /// <summary>
    /// Whether the package holds the library in the given directory unchanged. Without a bundled library, as in a
    /// checkout of Selvage, only the presence can be judged.
    /// </summary>
    public static bool HasLibrary(string proofs, string library)
    {
        if (!File.Exists(Path.Combine(library, "Selvage.lean")))
        {
            return File.Exists(Path.Combine(proofs, "Selvage.lean")) && File.Exists(Path.Combine(proofs, "Selvage", "Program.lean"));
        }

        return LibraryFiles(library).All(file =>
        {
            var own = Path.Combine(proofs, Path.GetRelativePath(library, file));
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - file enumerated in the library
            return File.Exists(own) && File.ReadAllText(own).ReplaceLineEndings("\n") == File.ReadAllText(file).ReplaceLineEndings("\n");
        });
    }

    /// <summary>Only the library itself: a library directory used for development also holds build output.</summary>
    internal static IEnumerable<string> LibraryFiles(string library)
    {
        var modules = Path.Combine(library, "Selvage");
        var files = Directory.Exists(modules) ? Directory.EnumerateFiles(modules, "*.lean", SearchOption.AllDirectories) : [];
        return files.Prepend(Path.Combine(library, "Selvage.lean"));
    }

    /// <summary>Writes a text file of a Lean package: UTF-8 without a mark and with line feeds only.</summary>
    internal static async Task WriteAsync(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed names and names from the library
        await File.WriteAllTextAsync(path, content.ReplaceLineEndings("\n"), new UTF8Encoding(false)).ConfigureAwait(false);
    }

    /// <summary>The lakefile of the package for the assembly <paramref name="name"/>.</summary>
    internal static string Lakefile(string name)
    {
        var root = name.Split('.')[0];
        // An assembly named Selvage.* would name the library a second time, and Lean refuses such a package.
        var own = string.Equals(root, "Selvage", StringComparison.OrdinalIgnoreCase) ? "" : $"""
            # Proofs about the methods of {name}: {root}/<Method>.lean, theorem {root}.<Method>.obligation.
            # They are built only by the verification.
            [[lean_lib]]
            name = "{root}"
            defaultFacets = []

            """;
        return $"""
            # Lean package of the evidence for {name}. Created by 'selvage init'.
            # The name is the same for every project: only then can they share the compiled library.
            name = "{SharedLibrary.PackageName}"
            version = "0.1.0"
            defaultTargets = ["Selvage"]

            # Contract semantics, CIL model and tactics. Do not change; comes from the Selvage SDK.
            [[lean_lib]]
            name = "Selvage"

            {own}
            """;
    }

    /// <param name="home">Where the compiled library is kept for every project of this machine.</param>
    public static async Task<int> InitAsync(string proofs, string name, ToolchainLock toolLock, string library, TextWriter output, string home)
    {
        if (name.Length == 0 || !char.IsLetter(name[0]) || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
        {
            throw new ArgumentException($"'{name}' is not a valid name for a Lean library.");
        }

        if (!File.Exists(Path.Combine(library, "Selvage.lean")))
        {
            throw new ArgumentException($"Lean library Selvage not found under '{library}' (--library).");
        }

        Directory.CreateDirectory(proofs);
        var created = new List<string>();

        async Task Write(string relative, string content, bool replace = false)
        {
            var path = Path.Combine(proofs, relative);
            content = content.ReplaceLineEndings("\n");
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed names and names from the library
            if (File.Exists(path) && (!replace || await File.ReadAllTextAsync(path).ConfigureAwait(false) == content))
            {
                return;
            }

            await WriteAsync(path, content).ConfigureAwait(false);
            created.Add(relative);
        }

        var lakefile = Path.Combine(proofs, "lakefile.toml");
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the proof directory
        var outdated = File.Exists(lakefile) && (await File.ReadAllTextAsync(lakefile).ConfigureAwait(false)).Contains("name = \"leancil\"", StringComparison.Ordinal);
        await Write("lakefile.toml", Lakefile(name), replace: outdated).ConfigureAwait(false);
        if (outdated)
        {
            await Write("lake-manifest.json", """
                {"version": "1.3.0",
                 "packagesDir": ".lake/packages",
                 "packages": [],
                 "name": "{package}",
                 "lakeDir": ".lake",
                 "fixedToolchain": false}

                """.Replace("{package}", SharedLibrary.PackageName, StringComparison.Ordinal), replace: true).ConfigureAwait(false);
        }

        await Write("lean-toolchain", toolLock.LeanToolchain + "\n").ConfigureAwait(false);
        await Write(".gitignore", ".lake/\nSelvageGenerated/\n").ConfigureAwait(false);

        foreach (var file in LibraryFiles(library))
        {
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - file enumerated in the library
            await Write(Path.GetRelativePath(library, file), await File.ReadAllTextAsync(file).ConfigureAwait(false), replace: true).ConfigureAwait(false);
        }

        output.WriteLine(created.Count == 0
            ? $"Lean package {proofs} already exists; nothing changed."
            : $"Lean package {proofs} created: {string.Join(", ", created.Order(StringComparer.Ordinal))}");

        static Task<ProcessResult> Build(string directory) => ProcessRunner.RunAsync(Tools.Lake, ["build", "Selvage"], directory, TimeSpan.FromHours(2));
        ProcessResult? failed = null;
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the proof directory
        if ((await File.ReadAllTextAsync(lakefile).ConfigureAwait(false)).Contains($"name = \"{SharedLibrary.PackageName}\"", StringComparison.Ordinal))
        {
            try
            {
                failed = await new SharedLibrary(home, toolLock.LeanToolchain, Build, output).ProvideAsync(proofs, library).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                output.WriteLine($"Selvage: the compiled Lean library cannot be shared through '{home}': {e.Message} It is built in this package.");
            }
        }

        // Lake compares the sources with what was compiled, and compiles what does not fit.
        output.WriteLine("Building the Lean library ...");
        var build = failed ?? await Build(proofs).ConfigureAwait(false);
        if (build.ExitCode != 0)
        {
            output.WriteLine(build.StandardOutput);
            Console.Error.WriteLine("Error: lake build Selvage failed. " + build.StandardError.Trim());
            return ExitCodes.TechnicalError;
        }

        return 0;
    }
}
