namespace Selvage.Cli.Pipeline;

/// <summary>
/// The compiled Lean library, built once on a machine for each toolchain and content (ADR-17). A project gets a copy. The entry is built in a
/// directory of its own, never taken from a project, and carries the digest of every file; a file that does not match is never copied. Whether the
/// copy fits the sources of the project is decided by Lake afterwards, as for a library built there.
/// </summary>
public sealed class SharedLibrary(string home, string leanToolchain, Func<string, Task<ProcessResult>> build, TextWriter output)
{
    /// <summary>Lake takes the name of the package into the traces, so only packages of this name can share what was built.</summary>
    public const string PackageName = "selvage_proofs";

    private const string Manifest = "files.sha256";
    private static readonly string Compiled = Path.Combine(".lake", "build");

    /// <summary>
    /// Copies the compiled library into the package <paramref name="proofs"/> and builds it before that if this machine does not have it.
    /// </summary>
    /// <returns>The failed build of the library, otherwise <see langword="null"/>.</returns>
    public async Task<ProcessResult?> ProvideAsync(string proofs, string library, CancellationToken ct = default)
    {
        var parent = Directory.CreateDirectory(Path.Combine(home, "library")).FullName;
        using var only = await DirectoryLock.EnterAsync(Path.Combine(parent, ".lock"), "Selvage: another build is preparing the Lean library; waiting for it ...", output, ct).ConfigureAwait(false);
        var entry = Path.Combine(parent, await KeyAsync(library, ct).ConfigureAwait(false));
        if (Directory.Exists(entry))
        {
            if (await CopyAsync(entry, proofs, ct).ConfigureAwait(false))
            {
                return null;
            }

            output.WriteLine($"Selvage: the compiled Lean library in {entry} is not the one that was built there; it is built again.");
            Directory.Delete(entry, recursive: true);
        }

        // Whoever holds the lock is the only one working here: what lies there is from an interrupted run.
        var work = Path.Combine(parent, ".incomplete");
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        output.WriteLine($"Selvage: building the Lean library in {entry} (once for this machine) ...");
        foreach (var file in ProofWorkspace.LibraryFiles(library))
        {
            await ProofWorkspace.WriteAsync(Path.Combine(work, Path.GetRelativePath(library, file)), await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)).ConfigureAwait(false);
        }

        await ProofWorkspace.WriteAsync(Path.Combine(work, "lakefile.toml"), ProofWorkspace.Lakefile("Selvage")).ConfigureAwait(false);
        await ProofWorkspace.WriteAsync(Path.Combine(work, "lean-toolchain"), leanToolchain + "\n").ConfigureAwait(false);
        var built = await build(work).ConfigureAwait(false);
        if (built.ExitCode != 0)
        {
            return built;
        }

        var files = new StringBuilder();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(work, Compiled), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var digest = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false)));
            files.Append(digest).Append(' ').Append(Path.GetRelativePath(work, file).Replace('\\', '/')).Append('\n');
        }

        await ProofWorkspace.WriteAsync(Path.Combine(work, Manifest), files.ToString()).ConfigureAwait(false);
        Directory.Move(work, entry);
        if (!await CopyAsync(entry, proofs, ct).ConfigureAwait(false))
        {
            throw new InvalidDataException($"The Lean library in {entry} changed while it was copied.");
        }

        return null;
    }

    /// <summary>Whatever decides about the result: the version of Lean, the platform and every source file.</summary>
    private async Task<string> KeyAsync(string library, CancellationToken ct)
    {
        var text = new StringBuilder(leanToolchain).Append('\n').Append(Toolchain.Platform).Append('\n');
        foreach (var file in ProofWorkspace.LibraryFiles(library).Order(StringComparer.Ordinal))
        {
            var content = (await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)).ReplaceLineEndings("\n");
            text.Append(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)))).Append(' ')
                .Append(Path.GetRelativePath(library, file).Replace('\\', '/')).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Copies the files the manifest names. The bytes that are written are the ones whose digest was compared.</summary>
    private static async Task<bool> CopyAsync(string entry, string proofs, CancellationToken ct)
    {
        var manifest = Path.Combine(entry, Manifest);
        if (!File.Exists(manifest))
        {
            return false;
        }

        foreach (var line in await File.ReadAllLinesAsync(manifest, ct).ConfigureAwait(false))
        {
            var (digest, relative) = (line[..Math.Min(64, line.Length)], line.Length > 65 ? line[65..] : "");
            if (!relative.StartsWith(".lake/build/", StringComparison.Ordinal) || relative.Contains("..", StringComparison.Ordinal) || !File.Exists(Path.Combine(entry, relative)))
            {
                return false;
            }

            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - checked above: below .lake/build of the entry
            var bytes = await File.ReadAllBytesAsync(Path.Combine(entry, relative), ct).ConfigureAwait(false);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != digest)
            {
                return false;
            }

            var target = Path.Combine(proofs, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - checked above: below .lake/build of the package
            await File.WriteAllBytesAsync(target, bytes, ct).ConfigureAwait(false);
        }

        return true;
    }
}
