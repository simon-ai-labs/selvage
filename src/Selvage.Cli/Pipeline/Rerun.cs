namespace Selvage.Cli.Pipeline;

/// <summary>What an earlier run left about a rule, read before this run deletes it.</summary>
/// <param name="Found">Whether there was evidence.</param>
/// <param name="Evidence">Null if it cannot be read.</param>
/// <param name="Hull">The proof file, if it is still there.</param>
public sealed record EarlierRun(bool Found, JobEvidence? Evidence, string? Hull)
{
    /// <summary>
    /// The evidence whose search for hints holds for a kept proof: that of a proven rule with the same proof file. The offsets are those of its bytes, wherever the method stands now. Otherwise null.
    /// </summary>
    /// <param name="hullSha256">The digest of the proof file of this run.</param>
    public static JobEvidence? Searched(JobEvidence? before, string? hullSha256)
        => before is { Schema: JobEvidence.SchemaId, FreshProof: not null, HullSha256: not null } && before.HullSha256 == hullSha256 ? before : null;

    public static async Task<EarlierRun> ReadAsync(string jobDirectory, CancellationToken ct)
    {
        var (evidence, hull) = (Path.Combine(jobDirectory, JobFile.Evidence), Path.Combine(jobDirectory, JobFile.Hull));
        if (!File.Exists(evidence))
        {
            return new EarlierRun(false, null, null);
        }

        JobEvidence? read;
        try
        {
            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the directory of the rule
            read = EvidenceJson.Read<JobEvidence>(await File.ReadAllTextAsync(evidence, ct).ConfigureAwait(false));
        }
        catch (JsonException)
        {
            read = null;
        }

        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the directory of the rule
        return new EarlierRun(true, read, File.Exists(hull) ? await File.ReadAllTextAsync(hull, ct).ConfigureAwait(false) : null);
    }
}

/// <summary>
/// Why a proof is run although proofs are kept where they can be. It explains a decision that is made: only the digests in <see cref="ProofIndex"/> keep a proof. In particular two proof files
/// that differ only in tokens are two theorems.
/// </summary>
public static partial class Rerun
{
    public const string New = "new";
    public const string Format = "format";
    public const string NotProven = "not-proven";
    public const string Contract = "contract";
    public const string Library = "library";
    public const string Tools = "tools";
    public const string Tokens = "tokens";
    public const string Program = "program";
    public const string Unlisted = "unlisted";

    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        [New] = "is new",
        [Format] = "the evidence is of another version of Selvage",
        [NotProven] = "was not proven before",
        [Contract] = "the contract changed",
        [Library] = "the proof library changed",
        [Tools] = "the tools changed",
        [Tokens] = "only metadata tokens moved",
        [Program] = "the method or something it uses changed",
        [Unlisted] = ProofIndex.FileName + " does not list this proof",
    };

    /// <summary>A line that names a file of the base library with its digest (<see cref="ProgramText.BaseLibrary"/>).</summary>
    [GeneratedRegex(@"^-- .+ SHA-256 [0-9a-f]{64}$", RegexOptions.Multiline)]
    private static partial Regex Runtime();

    [GeneratedRegex(@"0x[0-9A-F]{8}(?![0-9A-F])|0x[0-9A-F]{2}(?:,\s*0x[0-9A-F]{2}(?![0-9A-F]))*(?![0-9A-F])")]
    private static partial Regex Numbers();

    [GeneratedRegex(@"^def proofSha256 : String := "".*""$", RegexOptions.Multiline)]
    private static partial Regex Digest();

    /// <summary>The first reason that applies.</summary>
    /// <param name="named">Whether the file with the digests has a line for the method, or is one of other tools.</param>
    /// <param name="now">What this run states about the rule so far.</param>
    /// <param name="hull">The proof file of this run.</param>
    public static string Reason(EarlierRun earlier, bool named, JobEvidence now, string hull)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(now);
        if (!earlier.Found)
        {
            return named ? Unlisted : New;
        }

        if (earlier.Evidence is not { Schema: JobEvidence.SchemaId } before)
        {
            return Format;
        }

        if (before.FreshProof is null)
        {
            return NotProven;
        }

        return before.ContractSha256 != now.ContractSha256 ? Contract
            : before.ProofTreeSha256 is { } tree && tree != now.ProofTreeSha256 ? Library // A kept proof names none.
            : before.Tool != now.Tool || (earlier.Hull is { } old && !Runtimes(old).SequenceEqual(Runtimes(hull))) ? Tools
            : earlier.Hull == hull ? Unlisted
            : earlier.Hull is { } moved && Normalised(moved) == Normalised(hull) ? Tokens : Program;
    }

    private static IEnumerable<string> Runtimes(string hull) => Runtime().Matches(hull).Select(m => m.Value);

    /// <summary>
    /// A proof file with every metadata token replaced by the place at which this token occurs first, also where the bytes of a body hold one, and without its digest. A
    /// coincidence in the bytes can at worst give a wrong reason.
    /// </summary>
    public static string Normalised(string hull)
    {
        var tokens = Numbers().Matches(hull).Where(m => m.Length == 10 && !m.Value.Contains(',', StringComparison.Ordinal)).Select(m => Convert.ToUInt32(m.Value[2..], 16)).ToHashSet();
        var places = new Dictionary<uint, int>();
        string Place(uint token) => "<" + (places.TryGetValue(token, out var place) ? place : places[token] = places.Count).ToString(CultureInfo.InvariantCulture) + ">";
        return Numbers().Replace(Digest().Replace(hull, ""), m =>
        {
            if (m.Length == 10 && !m.Value.Contains(',', StringComparison.Ordinal))
            {
                return Place(Convert.ToUInt32(m.Value[2..], 16));
            }

            var bytes = m.Value.Split(',', StringSplitOptions.TrimEntries).Select(b => Convert.ToByte(b[2..], 16)).ToArray();
            var text = new StringBuilder();
            for (var i = 0; i < bytes.Length; i++)
            {
                if (i + 4 <= bytes.Length && BitConverter.ToUInt32(bytes, i) is var token && tokens.Contains(token))
                {
                    text.Append(Place(token));
                    i += 3;
                }
                else
                {
                    text.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
                }
            }

            return text.ToString();
        });
    }

    /// <summary>As it stands behind the title of a rule.</summary>
    public static string Text(string reason) => Texts[reason];

    /// <summary>One line about all proofs that were run again, the most frequent reason first. None if all of them are new.</summary>
    public static string? Summary(IReadOnlyCollection<string> reasons)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        var groups = reasons.GroupBy(r => r, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        return groups.All(g => g.Key == New) ? null
            : $"{reasons.Count} {(reasons.Count == 1 ? "proof was" : "proofs were")} run: " + string.Join(", ", groups.Select(g => $"{g.Count()} because {(g.Key is New or NotProven ? "the rule " : "")}{Text(g.Key)}")) + ".";
    }
}
