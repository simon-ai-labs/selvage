namespace Selvage.Cli.Pipeline;

/// <summary>
/// Creates the Lean package of a project: lakefile, the pinned toolchain and the Lean library
/// Selvage (contract semantics, CIL model, tactics). The library comes from the SDK and is
/// replaced whenever it differs; the package's own files are never overwritten, except a lakefile
/// from before ADR-04 that still requires LeanCIL and one with which the library cannot be built (<see cref="CannotBuild"/>).
/// </summary>
public static partial class ProofWorkspace
{
    /// <summary>Directory of the bundled Lean library: in the SDK package <c>lean/</c> next to <c>tools/</c>.</summary>
    public static string DefaultLibrary => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "lean"));

    /// <summary>What a result says when the tool has no library to compare with, as in a checkout of Selvage.</summary>
    public const string NotCompared = "The proof library could not be compared, because this tool brings none.";

    /// <summary>Whether there is a library to compare with. A tool started from a checkout of Selvage brings none.</summary>
    public static bool Brings(string library) => File.Exists(Path.Combine(library, "Selvage.lean"));

    /// <summary>
    /// The first file of the library, relative to it, that the package does not hold unchanged, or null. Null as well if there is no
    /// library to compare with (<see cref="Brings"/>). Further files make no other library: no file of the library imports them.
    /// </summary>
    public static string? OtherThan(string proofs, string library)
        => Brings(library) ? LibraryFiles(library).Order(StringComparer.Ordinal).Select(file => Path.GetRelativePath(library, file)).FirstOrDefault(file => !IsSame(proofs, library, file)) : null;

    /// <summary>
    /// Whether the package has the file as <see cref="InitAsync"/> writes it. The bytes decide, not the text: .NET drops a byte order mark and
    /// reads UTF-16, and Lean refuses both. Only CR LF counts as another line ending, as for Lean: any other character that .NET takes for one
    /// stands inside the line for Lean, and a comment before it would swallow the declaration after it.
    /// </summary>
    private static bool IsSame(string proofs, string library, string file)
    {
        var own = Path.Combine(proofs, file);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - file enumerated in the library
        return File.Exists(own) && Encoding.Latin1.GetString(File.ReadAllBytes(own)).Replace("\r\n", "\n", StringComparison.Ordinal) == Encoding.Latin1.GetString(Encoded(File.ReadAllText(Path.Combine(library, file))));
    }

    /// <summary>
    /// Whether the package holds the library in the given directory unchanged. Without a bundled library only the presence can be judged.
    /// </summary>
    public static bool HasLibrary(string proofs, string library)
        => Brings(library)
            ? OtherThan(proofs, library) is null
            : File.Exists(Path.Combine(proofs, "Selvage.lean")) && File.Exists(Path.Combine(proofs, "Selvage", "Program.lean"));

    /// <summary>What <c>doctor</c> says about <see cref="HasLibrary"/>.</summary>
    public static string Description(string library)
        => Brings(library) ? "Selvage library of this version present (otherwise: 'selvage init')" : "Selvage library present; not compared, because this tool brings none";

    /// <summary>Why no proof can rest on the library of the package, or null: a proof of this version is one about the library of this version.</summary>
    /// <param name="mayLack">True for a command that proves no rule. A package without any file of the library is then no problem.</param>
    public static string? LibraryProblem(string proofs, string library, string version, bool mayLack)
    {
        if (OtherThan(proofs, library) is not { } file || (mayLack && !LibraryFiles(library).Any(f => File.Exists(Path.Combine(proofs, Path.GetRelativePath(library, f))))))
        {
            return LakefileProblem(proofs, mayLack);
        }

        var own = Path.Combine(proofs, file);
        return (File.Exists(own) ? $"'{own}' is not the file of Selvage {version}, so a proof would be about another meaning of the rules." : $"'{own}' of the proof library of Selvage {version} is missing.")
            + $" Run 'selvage init --proofs \"{proofs}\" --name <Assembly>' and verify again. If Selvage.Build has another version than this tool, bring both to the same one first.";
    }

    /// <summary>Lake chooses the library sources and kernel options before Lean sees a module. Accept only complete, known configurations.</summary>
    private static string? LakefileProblem(string proofs, bool mayLack)
    {
        var path = Path.Combine(proofs, "lakefile.toml");
        var alternative = Path.Combine(proofs, "lakefile.lean");
        if (File.Exists(alternative))
        {
            path = alternative;
        }
        else if (File.Exists(path) ? KnownLakefile(File.ReadAllBytes(path)) : mayLack)
        {
            return null;
        }

        return $"'{path}' is missing or is not a supported Selvage lakefile. Move any custom lakefile outside the proof directory and run 'selvage init --proofs \"{proofs}\" --name <Assembly>' before verifying again.";
    }

    private static bool KnownLakefile(byte[] bytes)
    {
        // Only CRLF and LF are interchangeable. A BOM or a different encoding changes what Lake reads.
        var text = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal);
        var name = Heading().Match(text).Groups[1].Value;
        if (text == Lakefile(name).ReplaceLineEndings("\n") || text == RepositoryLakefile.ReplaceLineEndings("\n"))
        {
            return true;
        }

        // Through 1.0.1, the package was named after the assembly. Never interpolate unchecked configuration text.
        if (!CatalogLoader.IsLeanName(name))
        {
            return false;
        }

        var root = name.Split('.')[0];
        return text == Lakefile($" for {name}", OwnLibrary(name, root), $"name = \"{root.ToLowerInvariant()}_proofs\"").ReplaceLineEndings("\n");
    }

    // The reviewed configuration used by this repository also works with a packaged verifier.
    private const string RepositoryLakefile = """
        # Lean package of the Selvage evidence.
        # The toolchain is bound to eng/toolchain.lock.json. The package has no dependencies besides
        # Lean itself (ADR-04). Changes to this file need a review.
        name = "selvage_proofs"
        version = "0.1.0"
        defaultTargets = ["Selvage"]

        # Contract semantics, CIL model, theorem binding, tactics.
        [[lean_lib]]
        name = "Selvage"

        """;

    /// <summary>Only the library itself: a library directory used for development also holds build output.</summary>
    internal static IEnumerable<string> LibraryFiles(string library)
    {
        var modules = Path.Combine(library, "Selvage");
        var files = Directory.Exists(modules) ? Directory.EnumerateFiles(modules, "*.lean", SearchOption.AllDirectories) : [];
        return files.Prepend(Path.Combine(library, "Selvage.lean"));
    }

    /// <summary>The bytes of a text file of a Lean package: UTF-8 without a mark and with line feeds only.</summary>
    private static byte[] Encoded(string content) => Encoding.UTF8.GetBytes(content.ReplaceLineEndings("\n"));

    /// <summary>Writes a text file of a Lean package (<see cref="Encoded"/>).</summary>
    internal static async Task WriteAsync(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed names and names from the library
        await File.WriteAllBytesAsync(path, Encoded(content)).ConfigureAwait(false);
    }

    /// <summary>The libraries of Lean that ours imports. Lake looks for a module in the package first, and there is none.</summary>
    private static readonly string[] ImportedLibraries = ["Init", "Lean", "Std"];

    /// <summary>
    /// The lakefile of the package for the assembly <paramref name="name"/>. The library for the assembly is always empty: every proof is generated and
    /// lies elsewhere. It stays where it was always written, because the lakefile belongs to the proof tree that evidence is bound to.
    /// </summary>
    public static string Lakefile(string name)
    {
        var root = name.Split('.')[0];
        // Any name is allowed for an assembly, also one with a line break or a quotation mark, which must not get into this file.
        var plain = CatalogLoader.IsLeanName(name);
        // An assembly named Selvage.* would name the library a second time, and Lean refuses such a package.
        var taken = string.Equals(root, "Selvage", StringComparison.OrdinalIgnoreCase) || ImportedLibraries.Contains(root, StringComparer.Ordinal);
        return Lakefile(plain ? $" for {name}" : "", !plain || taken ? "" : OwnLibrary(name, root), SharedName);
    }

    /// <summary>What Lake writes itself for a package without dependencies.</summary>
    internal const string Manifest = $$"""
        {"version": "1.3.0",
         "packagesDir": ".lake/packages",
         "packages": [],
         "name": "{{SharedLibrary.PackageName}}",
         "lakeDir": ".lake",
         "fixedToolchain": false}

        """;

    /// <summary>The Lean version for which the library was made. The package of Selvage says it beside the sources.</summary>
    // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the library
    public static string LeanToolchain(string library) => Path.Combine(library, "lean-toolchain") is var file && File.Exists(file) ? File.ReadAllText(file).Trim() : "";

    /// <summary>Where the library of this machine is or will be (<see cref="SharedLibrary.Place"/>).</summary>
    /// <param name="output">Where it lies if the home directory of Selvage cannot be used.</param>
    public static string SharedRoot(string library, string? output) => SharedLibrary.Place(Toolchain.Home, output, library, LeanToolchain(library));

    /// <summary>The lines that give every package the same name.</summary>
    private const string SharedName = $"""
        # The name is the same for every project: only then can they share the compiled library.
        name = "{SharedLibrary.PackageName}"
        """;

    [Verify]
    private static string OwnLibrary(string name, string root)
    {
        Spec.Ensures((string r) => r == "# Proofs about the methods of " + name + ": " + root + "/<Method>.lean, theorem " + root + ".<Method>.obligation.\n# They are built only by the verification.\n[[lean_lib]]\nname = \"" + root + "\"\ndefaultFacets = []\n");

        return $"""
        # Proofs about the methods of {name}: {root}/<Method>.lean, theorem {root}.<Method>.obligation.
        # They are built only by the verification.
        [[lean_lib]]
        name = "{root}"
        defaultFacets = []

        """;
    }

    [Verify]
    private static string Lakefile(string purpose, string own, string named)
    {
        Spec.Ensures((string r) => r == "# Lean package of the evidence" + purpose + ". Created by 'selvage init'.\n" + named + "\nversion = \"0.1.0\"\ndefaultTargets = [\"Selvage\"]\n\n# Contract semantics, CIL model and tactics. Do not change; comes from the Selvage SDK.\n[[lean_lib]]\nname = \"Selvage\"\n\n" + own);

        return $"""
        # Lean package of the evidence{purpose}. Created by 'selvage init'.
        {named}
        version = "0.1.0"
        defaultTargets = ["Selvage"]

        # Contract semantics, CIL model and tactics. Do not change; comes from the Selvage SDK.
        [[lean_lib]]
        name = "Selvage"

        {own}
        """;
    }

    [GeneratedRegex(@"^# Lean package of the evidence for ([\w.]+)\. Created by 'selvage init'\.\n")]
    private static partial Regex Heading();

    /// <summary>
    /// Whether this is the lakefile that an earlier version wrote for an assembly with the name of a library that is there already: up to 1.1.0 for <c>Lean.*</c>,
    /// <c>Init.*</c> and <c>Std.*</c>, until 1.0.1 for <c>Selvage.*</c> as well. Lake cannot build the library of this version with it, so no evidence that
    /// still counts is bound to it. Only the unchanged file counts: one that somebody has edited stays.
    /// </summary>
    public static bool CannotBuild(string lakefile)
    {
        var text = lakefile.ReplaceLineEndings("\n");
        var name = Heading().Match(text).Groups[1].Value;
        var root = name.Split('.')[0];
        if (root != "Selvage" && !ImportedLibraries.Contains(root, StringComparer.Ordinal))
        {
            return false;
        }

        // Until 1.0.1 the package was named after the assembly.
        return new[] { SharedName, $"name = \"{root.ToLowerInvariant()}_proofs\"" }
            .Any(named => text == Lakefile($" for {name}", OwnLibrary(name, root), named).ReplaceLineEndings("\n"));
    }

    /// <param name="name">The name of the assembly, whatever characters it has, or empty. No proof depends on it.</param>
    /// <param name="home">Where the compiled library is kept for every project of this machine.</param>
    /// <param name="lake">The Lake executable that compiles the library. Its Lean must be the pinned one.</param>
    public static async Task<int> InitAsync(string proofs, string name, ToolchainLock toolLock, string library, TextWriter output, string home, string lake, CancellationToken ct)
    {
        if (!Brings(library))
        {
            throw new UsageException($"Lean library Selvage not found under '{library}' (--library).");
        }

        Directory.CreateDirectory(proofs);
        var created = new List<string>();

        async Task Write(string relative, string content, bool replace = false)
        {
            var path = Path.Combine(proofs, relative);
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed names and names from the library
            if (File.Exists(path) && (!replace || (await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false)).AsSpan().SequenceEqual(Encoded(content))))
            {
                return;
            }

            await WriteAsync(path, content).ConfigureAwait(false);
            created.Add(relative);
        }

        var lakefile = Path.Combine(proofs, "lakefile.toml");
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the proof directory
        var before = File.Exists(lakefile) ? await File.ReadAllTextAsync(lakefile, ct).ConfigureAwait(false) : "";
        var outdated = before.Contains("name = \"leancil\"", StringComparison.Ordinal) || CannotBuild(before);
        await Write("lakefile.toml", Lakefile(name), replace: outdated).ConfigureAwait(false);
        if (outdated)
        {
            await Write("lake-manifest.json", Manifest, replace: true).ConfigureAwait(false);
        }

        await Write("lean-toolchain", toolLock.LeanToolchain + "\n").ConfigureAwait(false);
        await Write(".gitignore", ".lake/\nSelvageGenerated/\n").ConfigureAwait(false);

        foreach (var file in LibraryFiles(library))
        {
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - file enumerated in the library
            await Write(Path.GetRelativePath(library, file), await File.ReadAllTextAsync(file, ct).ConfigureAwait(false), replace: true).ConfigureAwait(false);
        }

        output.WriteLine(created.Count == 0
            ? $"Lean package {proofs} already exists; nothing changed."
            : $"Lean package {proofs} created: {string.Join(", ", created.Order(StringComparer.Ordinal))}");

        if (LakefileProblem(proofs, mayLack: false) is { } problem)
        {
            Console.Error.WriteLine($"Error: {Codes.LibraryMismatch}: lake build Selvage was not started. {problem}");
            return ExitCodes.TechnicalError;
        }

        if (await WrongLeanAsync(proofs, toolLock, lake, ct).ConfigureAwait(false) is { } wrong)
        {
            Console.Error.WriteLine("Error: " + wrong);
            return ExitCodes.TechnicalError;
        }

        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the proof directory
        if ((await File.ReadAllTextAsync(lakefile, ct).ConfigureAwait(false)).Contains($"name = \"{SharedLibrary.PackageName}\"", StringComparison.Ordinal))
        {
            var shared = SharedLibrary.Place(home, null, library, toolLock.LeanToolchain);
            try
            {
                if (await ProvideAsync(shared, library, toolLock, output, lake, ct).ConfigureAwait(false) is { } unusable)
                {
                    Console.Error.WriteLine("Error: " + unusable);
                    return ExitCodes.TechnicalError;
                }

                await SharedLibrary.CopyAsync(shared, proofs, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"Selvage: the compiled Lean library cannot be shared through '{home}': {e.Message} It is built in this package.");
            }
        }

        // Lake compares the sources with what was compiled, and compiles what does not fit.
        output.WriteLine("Building the Lean library ...");
        if (await BuildAsync(proofs, lake, output, ct).ConfigureAwait(false) is { } failed)
        {
            Console.Error.WriteLine("Error: " + failed);
            return ExitCodes.TechnicalError;
        }

        return 0;
    }

    private static readonly TimeSpan BuildLimit = TimeSpan.FromHours(2);

    /// <summary>Compares the library of this machine with the one of this version, and compiles it first if it is missing or another one (<see cref="SharedLibrary"/>).</summary>
    /// <returns>Null, or why no proof can be checked against it, with the code.</returns>
    public static Task<string?> ProvideAsync(string directory, string library, ToolchainLock toolLock, TextWriter output, string lake, CancellationToken ct)
    {
        async Task<string?> Build(string work, CancellationToken stop)
            => await WrongLeanAsync(work, toolLock, lake, stop).ConfigureAwait(false) ?? await BuildAsync(work, lake, output, stop).ConfigureAwait(false);

        return new SharedLibrary(toolLock.LeanToolchain, Build, output).ProvideAsync(directory, library, ct);
    }

    /// <summary>Compiles the library in a package. What Lake wrote goes to <paramref name="output"/> if that fails.</summary>
    /// <returns>Null, or what went wrong, with the code.</returns>
    private static async Task<string?> BuildAsync(string package, string lake, TextWriter output, CancellationToken ct)
    {
        var built = await new LeanRunner(lake, BuildLimit).BuildLibraryAsync(package, ct).ConfigureAwait(false);
        if (built.Value)
        {
            return null;
        }

        output.WriteLine(built.Process?.StandardOutput);
        return $"{Codes.ToolFailure}: {built.Diagnostic}";
    }

    /// <summary>The compiled library is shared under the version in the lock, so no other Lean may fill it. Elan may have to fetch the pinned one first.</summary>
    private static async Task<string?> WrongLeanAsync(string directory, ToolchainLock toolLock, string lake, CancellationToken ct)
    {
        var version = await new LeanRunner(lake, BuildLimit).ToolchainAsync(directory, ct, BuildLimit).ConfigureAwait(false);
        return version.Value == toolLock.LeanToolchain ? null
            : version.Value is { } other
                ? $"{Codes.ToolchainMismatch}: '{lake}' runs {other} in '{directory}'; the toolchain lock pins {toolLock.LeanToolchain}. Let {EnvironmentVariables.SelvageLake} name the Lake of the pinned version, or unset it and run 'selvage setup'."
                : $"{(version.Outcome == ToolOutcome.NotFound ? Codes.MissingComponent : Codes.ToolFailure)}: lake build Selvage was not started. {version.Diagnostic}";
    }
}
