using System.Collections.Concurrent;

namespace Selvage.Backend.Lean;

/// <summary>
/// Lean for the verification of an edit (ADR-51). The state behind the imports of a proof file is written once and read by
/// every later process. Each proof still has a process of its own, so no job sees a declaration, an option or a message of another one.
/// The files lie in a directory of this process alone and are compared with their digests before each use. What a proof checked in this way says is shown in the
/// editor. A build never relies on it: the proof store takes only reports of the ordinary call.
/// </summary>
/// <param name="lean">The Lean of the proof package and its search path, as Lake names them.</param>
/// <param name="environment">Further variables for the process, or null.</param>
/// <param name="directory">A directory of this process alone, for the states.</param>
public sealed class PreparedLean(LeanEnvironment lean, IReadOnlyDictionary<string, string?>? environment, string directory)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<(string Path, string Digest)?>>> _imports = new(StringComparer.Ordinal);

    /// <summary>
    /// The beginning of a proof file up to its first command, with every comment and line end; empty if it imports nothing. Lean compares the text to the letter, and for another one it
    /// reads the state and then imports the modules all the same, which takes longer than without a state.
    /// </summary>
    public static string Header(string proofFile)
    {
        var end = 0;
        var imports = false;
        while (end < proofFile.Length)
        {
            var next = proofFile.IndexOf('\n', end) + 1;
            var line = proofFile.AsSpan(end, (next == 0 ? proofFile.Length : next) - end);
            var import = line.StartsWith("import ", StringComparison.Ordinal);
            if (!import && !line.StartsWith("--", StringComparison.Ordinal) && !line.IsWhiteSpace())
            {
                break;
            }

            imports |= import;
            end += line.Length;
        }

        return imports ? proofFile[..end] : "";
    }

    /// <summary>
    /// The file with the state behind the imports of this proof file, or null if there is none or if it is no longer the one that this process had written. Then Lean imports
    /// the modules itself, as in every build.
    /// </summary>
    public async Task<string?> ImportsAsync(string proofRoot, string proofFile, TimeSpan timeout, CancellationToken ct)
    {
        var header = Header(proofFile);
        if (header.Length == 0)
        {
            return null;
        }

        // Several rules can ask at the same time. Whoever cancels stops waiting and not the work, which the others need as well.
        var written = await _imports.GetOrAdd(header, h => new Lazy<Task<(string, string)?>>(() => WriteAsync(proofRoot, h, timeout))).Value.WaitAsync(ct).ConfigureAwait(false);
        return written is { } state && await DigestAsync(state.Path, ct).ConfigureAwait(false) == state.Digest ? state.Path : null;
    }

    private async Task<(string Path, string Digest)?> WriteAsync(string proofRoot, string header, TimeSpan timeout)
    {
        var name = Path.Combine(Directory.CreateDirectory(directory).FullName, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(header)))[..16]);
        await File.WriteAllTextAsync(name + ".lean", header).ConfigureAwait(false);
        var run = await ProcessRunner.RunAsync(lean.Lean, ["--incr-header-save=" + name + ".state", name + ".lean"], proofRoot, timeout,
            new Dictionary<string, string?>([.. environment ?? new Dictionary<string, string?>(), .. lean.Variables])).ConfigureAwait(false);
        return run.Outcome == ToolOutcome.Ok && await DigestAsync(name + ".state", CancellationToken.None).ConfigureAwait(false) is { } digest ? (name + ".state", digest) : null;
    }

    /// <summary>The digest of the state and of the list of the modules it rests on, which Lean writes beside it.</summary>
    private static async Task<string?> DigestAsync(string path, CancellationToken ct)
    {
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var file in new[] { path, path + ".deps" })
            {
                hash.AppendData(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false));
            }

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
