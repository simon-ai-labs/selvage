namespace Selvage.Cli.Pipeline;

/// <summary>A merge must not give an old line a new header.</summary>
public sealed record ProofContext(string SelvageVersion, string LeanToolchain, string ProofLibrarySha256, string LockSha256)
{
    public static string LibraryDigest(string root)
        => Hashing.CacheKey(ProofWorkspace.LibraryFiles(root).Select(file => KeyValuePair.Create(
            Path.GetRelativePath(root, file).Replace('\\', '/'), Hashing.Sha256Hex(File.ReadAllText(file).ReplaceLineEndings("\n")))));

    public string Line(string proofSha256) => Hashing.CacheKey(new Dictionary<string, string>
    {
        ["selvageVersion"] = SelvageVersion, ["leanToolchain"] = LeanToolchain,
        ["proofLibrarySha256"] = ProofLibrarySha256, ["lockSha256"] = LockSha256, ["proofSha256"] = proofSha256,
    });
}

/// <summary>A snapshot for one verification. Only the release decision changes the committed file.</summary>
public sealed class ProofIndex
{
    public const string FileName = "selvage.proofs.json";
    private const string Schema = "selvage.proofs/1";
    private sealed record Document(string Schema, string SelvageVersion, string LeanToolchain, string ProofLibrarySha256,
        string LockSha256, Dictionary<string, string> Proofs);
    private readonly string _path;
    private readonly ProofContext _context;
    private readonly TextWriter _output;
    private readonly Dictionary<string, string> _initial;
    private readonly bool _reuse;
    private readonly string? _catalog;
    private bool _refused;

    public ProofIndex(string path, ProofContext context, TextWriter output, bool reuse, string? catalog = null)
    {
        _path = Path.GetFullPath(path);
        _context = context;
        _output = output;
        _reuse = reuse;
        _catalog = catalog;
        _initial = Read(true, out _);
    }

    // A manually versioned catalog can withdraw its own earlier approvals.
    private string Digest(string digest) => _context.Line(_catalog is null ? digest : Hashing.Sha256Hex(_catalog + "\n" + digest));

    public bool Matches(string signature, string proofSha256)
        => _reuse && _initial.TryGetValue(signature, out var line) && line == Digest(proofSha256);

    /// <summary>Whether an earlier run recorded a proof for the method. A file that cannot be used may hold one.</summary>
    public bool Names(string signature) => _refused || _initial.ContainsKey(signature);

    private Dictionary<string, string> Read(bool warn, out string? original)
    {
        original = null;
        try
        {
            original = File.ReadAllText(_path);
            var file = EvidenceJson.Read<Document>(original);
            if (file.Schema != Schema)
            {
                throw new JsonException("Unknown schema.");
            }

            if (new ProofContext(file.SelvageVersion, file.LeanToolchain, file.ProofLibrarySha256, file.LockSha256) != _context)
            {
                throw new JsonException("The Selvage version, Lean toolchain, proof library or lock changed.");
            }

            if (file.Proofs is null || file.Proofs.Any(p => p.Value is not { Length: 64 } || !p.Value.All(char.IsAsciiHexDigitLower)))
            {
                throw new JsonException("Invalid proof digest.");
            }

            return file.Proofs;
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            if (warn)
            {
                _refused = true;
                _output.WriteLine($"Selvage: warning SEL1103: Cannot reuse {_path}. {e.Message.ReplaceLineEndings(" ")} Proving every rule again.");
            }

            return [];
        }
    }

    public async Task UpdateAsync(IReadOnlyDictionary<string, string?> decisions, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(_path)!;
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var locks = Directory.CreateDirectory(Path.Combine(directory, "obj")).FullName;
            using var held = await DirectoryLock.EnterAsync(Path.Join(locks, FileName + ".lock"),
                "Selvage: waiting for another build to finish updating the proof file.", _output, ct).ConfigureAwait(false);
            var lines = Read(false, out var original);
            foreach (var old in _initial.Keys.Except(decisions.Keys, StringComparer.Ordinal))
            {
                lines.Remove(old);
            }

            foreach (var (name, digest) in decisions)
            {
                if (digest is null)
                {
                    lines.Remove(name);
                }
                else
                {
                    lines[name] = Digest(digest);
                }
            }

            var text = EvidenceJson.Write(new Document(Schema, _context.SelvageVersion, _context.LeanToolchain,
                _context.ProofLibrarySha256, _context.LockSha256, lines.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary()));
            if (text == original)
            {
                return;
            }

            try
            {
                await File.WriteAllTextAsync(temporary, text, ct).ConfigureAwait(false);
                File.Move(temporary, _path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine($"Selvage: warning SEL1104: Cannot update {_path}. {e.Message.ReplaceLineEndings(" ")}");
        }
    }
}
