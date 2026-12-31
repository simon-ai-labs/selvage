using System.Runtime.InteropServices;

namespace Selvage.Cli.Pipeline;

/// <summary>A proof that Lean accepted in an earlier run, with everything a later one needs to judge it again (ADR-50).</summary>
public sealed record StoredProof
{
    public const string SchemaId = "selvage.proof-store/1";

    [JsonRequired] public string Schema { get; init; } = "";
    [JsonRequired] public string Theorem { get; init; } = "";
    [JsonRequired] public string HullSha256 { get; init; } = "";
    [JsonRequired] public string ProofSha256 { get; init; } = "";

    /// <summary>The digest over Selvage, Lean, the proof library and the lock (<see cref="ProofContext"/>), and so over the allowed axioms.</summary>
    [JsonRequired] public string Context { get; init; } = "";

    /// <summary>The original report of the ordinary call of Lean.</summary>
    [JsonRequired] public string RawReport { get; init; } = "";

    /// <summary>The run that proved it, and the assembly it looked at. Provenance only: no build relies on them.</summary>
    [JsonRequired] public string Run { get; init; } = "";
    [JsonRequired] public string AssemblySha256 { get; init; } = "";
    [JsonRequired] public long DurationMs { get; init; }

    /// <summary>What the search saw when it ran these instructions with its inputs.</summary>
    public Observations? Observations { get; init; }

    /// <summary>The runtime it ran them on. Another one could do something else, so the search runs again there.</summary>
    [JsonRequired] public string Runtime { get; init; } = "";

    /// <summary>Made with the key of this user. An entry from another machine or user, or one that was changed, has another.</summary>
    [JsonRequired] public string Seal { get; init; } = "";
}

public enum StoreOutcome
{
    /// <summary>A complete entry of this user for exactly this proof file and these tools, whose report was read again.</summary>
    Hit,

    /// <summary>Nothing is known about this proof file.</summary>
    Miss,

    /// <summary>Another version of Selvage wrote it.</summary>
    Incompatible,

    /// <summary>It is incomplete, changed, from somebody else, or does not say what it has to.</summary>
    Rejected,

    /// <summary>The place cannot be read.</summary>
    Unavailable,
}

/// <summary>
/// Proofs of this user on this machine, by the digest of the proof file. Losing them costs time and nothing else. A build regenerates the proof file from its own DLL
/// first, and only then asks whether Lean has accepted exactly this file already. The report is decoded and judged again on every use, here and in the release decision.
/// </summary>
public sealed class ProofStore
{
    /// <summary>What the evidence says about the place such a proof comes from.</summary>
    public const string Origin = JobEvidence.LocalStore;

    /// <summary>Megabytes that stay. The oldest entries go first.</summary>
    public const int Kept = 64;

    /// <summary>What a search runs on at present.</summary>
    public static string CurrentRuntime { get; } = $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}";

    private const string Extension = ".json";
    private readonly string _directory;
    private readonly byte[] _key;
    private readonly string _context;
    private readonly IReadOnlyList<string> _axioms;

    private ProofStore(string directory, byte[] key, string context, IReadOnlyList<string> axioms)
    {
        _directory = directory;
        _key = key;
        _context = context;
        _axioms = axioms;
    }

    /// <summary>The directory of the entries below the home of Selvage.</summary>
    public static string DirectoryIn(string home) => Path.Combine(home, "proof-store", "v1");

    private const string KeyName = "key";

    /// <summary>The key has a directory that only the user can enter.</summary>
    private static string KeyIn(string home) => Path.Combine(home, "proof-store-key", KeyName);

    /// <summary>Opens the store of this user and makes its key if there is none. The key lies outside of the directory, so a copy of that one is worth nothing elsewhere.</summary>
    public static (ProofStore? Store, string? Problem) Open(string home, ProofContext context, IReadOnlyList<string> allowedAxioms)
    {
        try
        {
            Private(home);
            var path = KeyIn(home);
            var place = Path.GetDirectoryName(path)!;
            if (!Directory.Exists(place))
            {
                // Two processes can get here together. A directory with something in it is never replaced by another one, so only one name wins, and both read that one afterwards.
                var own = place + "." + Guid.NewGuid().ToString("N");
                Private(own);
                File.WriteAllBytes(Path.Combine(own, KeyName), RandomNumberGenerator.GetBytes(32));
                try
                {
                    Directory.Move(own, place);
                }
                catch (IOException) when (Directory.Exists(place))
                {
                    Directory.Delete(own, recursive: true);
                }
            }

            var key = File.ReadAllBytes(path);
            return key.Length == 32
                ? (new ProofStore(DirectoryIn(home), key, context.Line(""), allowedAxioms), null)
                : (null, $"'{path}' is not a key of Selvage. Delete it together with '{DirectoryIn(home)}'.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }
    }

    private static void Private(string directory)
    {
        if (!Directory.Exists(directory))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(directory);
            }
            else
            {
                Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    private string PathOf(string proofSha256)
        => Path.Combine(_directory, Hashing.CacheKey(new Dictionary<string, string> { ["context"] = _context, ["proof"] = proofSha256 }) + Extension);

    private string SealOf(StoredProof entry)
        => Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(EvidenceJson.Write(entry with { Seal = "" }))));

    /// <summary>The proof of exactly this file, or why there is none.</summary>
    /// <param name="expected">The proof file that was generated anew from the assembly at hand.</param>
    /// <returns>With a rejected entry the file is gone: nothing in it can become right again.</returns>
    public (StoreOutcome Outcome, StoredProof? Entry, string? Problem) Find(ExpectedProof expected)
    {
        var found = Look(expected);
        if (found.Outcome == StoreOutcome.Rejected)
        {
            Delete(PathOf(expected.ProofSha256));
        }

        return found;
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Somebody reads it. The next one who meets it tries again.
        }
    }

    private (StoreOutcome Outcome, StoredProof? Entry, string? Problem) Look(ExpectedProof expected)
    {
        string text;
        try
        {
            // A writer may replace the entry meanwhile. Windows refuses that to everybody who does not allow it here.
            using var stream = new FileStream(PathOf(expected.ProofSha256), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return (StoreOutcome.Miss, null, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (StoreOutcome.Unavailable, null, "cannot be read: " + e.Message);
        }

        StoredProof entry;
        try
        {
            entry = EvidenceJson.Read<StoredProof>(text);
        }
        catch (JsonException e)
        {
            return (StoreOutcome.Rejected, null, "is incomplete: " + e.Message);
        }

        if (entry.Schema != StoredProof.SchemaId)
        {
            return (StoreOutcome.Incompatible, null, $"has the schema '{entry.Schema}'");
        }

        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(SealOf(entry)), Encoding.UTF8.GetBytes(entry.Seal)))
        {
            return (StoreOutcome.Rejected, null, "was changed, or another user or machine wrote it");
        }

        return entry.Context != _context || entry.ProofSha256 != expected.ProofSha256 || entry.HullSha256 != expected.HullSha256 ? (StoreOutcome.Rejected, null, "belongs to another proof file or to other tools")
            : Problem(entry.RawReport, expected) is { } problem ? (StoreOutcome.Rejected, null, problem)
            : (StoreOutcome.Hit, entry, null);
    }

    /// <summary>What keeps a report from showing the expected proof, null if nothing does. The release decision asks the same again.</summary>
    private string? Problem(string raw, ExpectedProof expected)
    {
        VerifyReport report;
        try
        {
            report = LeanRunner.Decode(raw);
        }
        catch (FormatException e)
        {
            return e.Message;
        }

        return !report.Verified ? "has a report that does not say that Lean accepted the proof"
            : report.Theorem != expected.Theorem || report.ProofSha256 != expected.ProofSha256 || !report.Satisfiable || report.Independent != expected.Independent
                || string.Join(' ', report.Statement!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) != expected.Statement ? "has a report about another theorem or proof file"
            : report.Axioms.FirstOrDefault(a => !_axioms.Contains(a, StringComparer.Ordinal)) is { } axiom ? $"rests on the axiom {axiom}, which is not allowed"
            : null;
    }

    /// <summary>
    /// Keeps a proof whose report says that Lean accepted it. A reader sees all of the entry or nothing of it, because the file gets its name at the end, and of two writers the
    /// last one wins with the same content. Null if it was written, otherwise the reason.
    /// </summary>
    public string? Put(ExpectedProof expected, string raw, string run, string assemblySha256, long durationMs, Observations? observations)
    {
        if (Problem(raw, expected) is { } problem)
        {
            return problem;
        }

        if (Look(expected) is { Outcome: StoreOutcome.Hit, Entry: { } known } && known.Runtime == CurrentRuntime && (known.Observations is not null || observations is null))
        {
            // Another one was faster and says the same. An entry that nobody replaces is never in the way of a reader.
            return null;
        }

        var entry = new StoredProof
        {
            Schema = StoredProof.SchemaId, Theorem = expected.Theorem, HullSha256 = expected.HullSha256, ProofSha256 = expected.ProofSha256, Context = _context,
            RawReport = raw, Run = run, AssemblySha256 = assemblySha256, DurationMs = durationMs, Observations = observations, Runtime = CurrentRuntime,
        };
        var path = PathOf(expected.ProofSha256);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Private(Path.GetDirectoryName(_directory)!);
            Private(_directory);
            File.WriteAllText(temporary, EvidenceJson.Write(entry with { Seal = SealOf(entry) }));
            File.Move(temporary, path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Delete(temporary);
            // On Windows two that write the same entry at the same moment can hinder each other. Then the other one has stored it.
            return Look(expected).Outcome == StoreOutcome.Hit ? null : e.Message;
        }
    }

    /// <summary>
    /// Deletes the oldest entries until no more than this many bytes are left, and what an interrupted writer left behind. A reader that has opened one reads it to its end; one that comes
    /// later proves again.
    /// </summary>
    /// <returns>The entries and bytes that are left.</returns>
    public static (int Entries, long Bytes) Trim(string home, long bytes)
    {
        var directory = new DirectoryInfo(DirectoryIn(home));
        if (!directory.Exists)
        {
            return (0, 0);
        }

        var (entries, total) = (0, 0L);
        foreach (var file in directory.EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToList())
        {
            if (file.Extension == Extension && total + file.Length <= bytes)
            {
                (entries, total) = (entries + 1, total + file.Length);
                continue;
            }

            // The unfinished file of a writer that is at work is younger than this.
            if (file.Extension == Extension || file.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1) || bytes == 0)
            {
                Delete(file.FullName);
            }
        }

        return (entries, total);
    }
}
