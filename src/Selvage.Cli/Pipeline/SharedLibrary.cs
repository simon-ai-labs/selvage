namespace Selvage.Cli.Pipeline;

/// <summary>
/// The compiled Lean library, one for each toolchain and content on a machine (ADR-55). Every proof is checked against it where it lies; a project has no copy. Before Lean loads it, every
/// compiled file is compared with the list that came with the release (<see cref="ReleaseList"/>). What differs is compiled again, and what still differs then is never used.
/// </summary>
/// <param name="build">Compiles the library in the directory it is given.</param>
public sealed class SharedLibrary(string leanToolchain, Func<string, Task<ProcessResult>> build, TextWriter output)
{
    /// <summary>Lake takes the name of the package into the compiled files, so only a package of this name has the ones of the list.</summary>
    public const string PackageName = "selvage_proofs";

    /// <summary>The list of the release beside the sources of the library: the digest and the path of every file that Lean loads. A tool from a checkout has none.</summary>
    public const string ReleaseList = "compiled.sha256";

    /// <summary>The list that the compilation leaves in the directory. Without a list of the release it is the only one to compare with.</summary>
    private const string OwnList = "files.sha256";

    private const string Compiled = ".lake/build/";

    /// <summary>Where Lake puts what Lean loads, below the package.</summary>
    public const string Loaded = Compiled + "lib/lean";

    /// <summary>
    /// The directory of the library: in <paramref name="home"/>, or below <paramref name="otherwise"/> if nothing can be written there and it does not have it either.
    /// </summary>
    public static string Place(string home, string? otherwise, string library, string leanToolchain)
    {
        var name = Key(library, leanToolchain);
        var shared = Path.Combine(home, "library");
        return otherwise is null || Directory.Exists(Path.Combine(shared, name)) || IsWritable(shared) ? Path.Combine(shared, name) : Path.Combine(otherwise, "library", name);
    }

    private static bool IsWritable(string directory)
    {
        var probe = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Sees to it that the library lies in <paramref name="directory"/> as it should.</summary>
    /// <returns>Null, or why no proof can be checked against it.</returns>
    public async Task<string?> ProvideAsync(string directory, string library, CancellationToken ct = default)
    {
        if (Directory.Exists(directory) && Difference(directory, library) is null)
        {
            return null;
        }

        var parent = Directory.CreateDirectory(Path.GetDirectoryName(directory)!).FullName;
        using var only = await DirectoryLock.EnterAsync(Path.Combine(parent, ".lock"), "Selvage: another build is preparing the Lean library; waiting for it ...", output, ct).ConfigureAwait(false);
        if (Directory.Exists(directory))
        {
            if (Difference(directory, library) is not { } file)
            {
                return null;
            }

            output.WriteLine($"Selvage: '{file}' in the compiled Lean library {directory} is not the file that belongs there; the library is compiled again.");
            Directory.Delete(directory, recursive: true);
        }

        // Whoever holds the lock is the only one working here: what lies there is from an interrupted run.
        var work = Path.Combine(parent, ".incomplete");
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        output.WriteLine($"Selvage: compiling the Lean library in {directory} (once for this machine) ...");
        await WriteSourcesAsync(work, library, leanToolchain, ct).ConfigureAwait(false);
        var built = await build(work).ConfigureAwait(false);
        if (built.ExitCode != 0)
        {
            output.WriteLine(built.StandardOutput);
            return $"{Codes.ToolFailure}: lake build Selvage failed. {built.StandardError.Trim()}";
        }

        await ProofWorkspace.WriteAsync(Path.Combine(work, OwnList), string.Concat(LoadedFiles(work).Order(StringComparer.Ordinal).Select(f => $"{Hashing.Sha256File(f)} {Relative(work, f)}\n"))).ConfigureAwait(false);
        if (Difference(work, library) is { } other)
        {
            return $"{Codes.ToolFailure}: '{other}' of the proof library, compiled on this machine, is not the file that Selvage {VerifyPipeline.ToolVersion} was released with. No proof is checked against it. "
                + "Install the package of Selvage again; if this stays, please report it with the platform.";
        }

        Directory.Move(work, directory);
        return null;
    }

    /// <summary>The digest of the sources that this library is compiled from, as of a package with them. Nothing has to be compiled for it.</summary>
    public static async Task<string> SourcesDigestAsync(string library, string leanToolchain, CancellationToken ct = default)
    {
        var directory = Directory.CreateTempSubdirectory("selvage-library-").FullName;
        try
        {
            await WriteSourcesAsync(directory, library, leanToolchain, ct).ConfigureAwait(false);
            return ProofDirectory.ProofTreeDigest(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task WriteSourcesAsync(string directory, string library, string leanToolchain, CancellationToken ct)
    {
        foreach (var file in ProofWorkspace.LibraryFiles(library))
        {
            await ProofWorkspace.WriteAsync(Path.Combine(directory, Path.GetRelativePath(library, file)), await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)).ConfigureAwait(false);
        }

        await ProofWorkspace.WriteAsync(Path.Combine(directory, "lakefile.toml"), ProofWorkspace.Lakefile("Selvage")).ConfigureAwait(false);
        // Lake would write it while it compiles, and the sources would be others afterwards.
        await ProofWorkspace.WriteAsync(Path.Combine(directory, "lake-manifest.json"), ProofWorkspace.Manifest).ConfigureAwait(false);
        await ProofWorkspace.WriteAsync(Path.Combine(directory, "lean-toolchain"), leanToolchain + "\n").ConfigureAwait(false);
    }

    /// <summary>
    /// The first file of the directory that is not as it should be, or null: a source that is not the one of <paramref name="library"/>, and a file that Lean loads which is changed, missing or
    /// not in the list. One file more counts, because Lean looks for its own modules here first. Other files count for nothing.
    /// </summary>
    public static string? Difference(string directory, string library)
    {
        if (ProofWorkspace.OtherThan(directory, library) is { } source)
        {
            return source;
        }

        if (ProofWorkspace.LibraryProblem(directory, library, "", mayLack: false) is not null)
        {
            return "lakefile.toml";
        }

        var release = Path.Combine(library, ReleaseList);
        var own = Path.Combine(directory, OwnList);
        var list = File.Exists(release) ? release : own;
        if (!File.Exists(list))
        {
            return OwnList;
        }

        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - one of two fixed names
        foreach (var line in File.ReadAllLines(list))
        {
            var relative = line.Length > 65 ? line[65..] : "";
            if (relative.Length == 0)
            {
                return Path.GetFileName(list);
            }

            if (IsLoaded(relative))
            {
                expected[relative] = line[..64];
            }
        }

        var there = LoadedFiles(directory).ToDictionary(f => Relative(directory, f), StringComparer.Ordinal);
        return expected.Count == 0 ? Path.GetFileName(list)
            : expected.Keys.Concat(there.Keys).Distinct(StringComparer.Ordinal).AsParallel()
                .Where(name => !there.TryGetValue(name, out var file) || !expected.TryGetValue(name, out var digest) || Hashing.Sha256File(file) != digest)
                .Order(StringComparer.Ordinal).FirstOrDefault();
    }

    private static IEnumerable<string> LoadedFiles(string directory)
    {
        var loaded = Path.Combine(directory, Loaded);
        return Directory.Exists(loaded) ? Directory.EnumerateFiles(loaded, "*", SearchOption.AllDirectories).Where(f => IsLoaded(Relative(directory, f))) : [];
    }

    /// <summary>The compiled modules, also in the parts into which Lean can divide one, and the code of its interpreter.</summary>
    private static bool IsLoaded(string relative)
        => relative.StartsWith(Loaded + "/", StringComparison.Ordinal) && Path.GetFileName(relative) is var name && !name.EndsWith(".hash", StringComparison.Ordinal)
            && (name.Contains(".olean", StringComparison.Ordinal) || name.EndsWith(".ir", StringComparison.Ordinal));

    /// <summary>Lake names a directory without the links on the way to it. On a Mac already the directory for temporary files lies behind one.</summary>
    public static bool IsSamePlace(string one, string other)
        => string.Equals(WithoutLinks(one), WithoutLinks(other), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string WithoutLinks(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(full) is not { } parent)
        {
            return full;
        }

        var place = Path.Combine(WithoutLinks(parent), Path.GetFileName(full));
        // The target can lie behind a link itself.
        return Directory.Exists(place) && Directory.ResolveLinkTarget(place, returnFinalTarget: true) is { } target ? WithoutLinks(target.FullName) : place;
    }

    private static string Relative(string directory, string file) => Path.GetRelativePath(directory, file).Replace('\\', '/');

    /// <summary>Whatever decides about the result: the version of Lean, the platform and every source file.</summary>
    private static string Key(string library, string leanToolchain)
    {
        var text = new StringBuilder(leanToolchain).Append('\n').Append(Toolchain.Platform).Append('\n');
        foreach (var file in ProofWorkspace.LibraryFiles(library).Order(StringComparer.Ordinal))
        {
            var content = File.ReadAllText(file).ReplaceLineEndings("\n");
            text.Append(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)))).Append(' ').Append(Relative(library, file)).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Copies what was compiled into a package of its own, as a checkout of Selvage and its tests have one.</summary>
    public static async Task CopyAsync(string directory, string proofs, CancellationToken ct = default)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(directory, Compiled), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(proofs, Path.GetRelativePath(directory, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - file enumerated in the compiled library
            await File.WriteAllBytesAsync(target, await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        }
    }
}
