namespace Selvage.Cli.Pipeline;

/// <summary>
/// The business meaning that <c>selvage approve</c> recorded: for every required rule the digest of its
/// contract. A clause that was removed, added or changed no longer matches (SEL4004), however the
/// implementation behaves; a change of the implementation alone keeps the approval.
/// </summary>
public static class ApprovedContracts
{
    /// <summary>What the approved set of a project is called where nobody names it: it lies next to the project.</summary>
    public const string FileName = "selvage.required.json";

    /// <summary>
    /// The files with the approved rules of a run: the named one, whether it is there or not, otherwise the one next to each project that has one. The
    /// build looks in the same places (_SelvageApprovedSets in Selvage.Build.targets) and refuses a receipt that does not name each of them.
    /// </summary>
    public static IReadOnlyList<string> Files(string? named, IEnumerable<string> projects)
        => named is not null ? [named] : [.. projects.Select(p => Path.Join(Path.GetDirectoryName(Path.GetFullPath(p)), FileName)).Distinct(StringComparer.Ordinal).Where(File.Exists)];

    /// <summary>Digest of target and clauses. The rule ID is left out: it is a name derived from the method, not part of the meaning.</summary>
    public static string Digest(IrRule rule) => Hashing.Sha256Hex(Text(rule));

    /// <summary>The text behind the digest, recorded so that a later change can be compared.</summary>
    public static string Text(IrRule rule) => IrJsonWriter.WriteRule(new IrRule("APPROVED", rule.Target, rule.Requires, rule.Ensures, rule.Observations, rule.Throws, rule.Storage));

    /// <summary>Reads an approval. An unknown schema, another profile or a rule without a digest is an error, never an approval of less.</summary>
    public static (RequiredSet? Set, string? Problem) Read(string json, string path, string profile)
    {
        RequiredSet set;
        try
        {
            set = EvidenceJson.Read<RequiredSet>(json);
        }
        catch (System.Text.Json.JsonException e)
        {
            return (null, $"{Codes.CatalogInvalid}: The required set '{path}' is not readable: {e.Message}");
        }

        if (set.Schema is not (RequiredSet.SchemaId or RequiredSet.DigestSchemaId or RequiredSet.LegacySchemaId))
        {
            return (null, $"{Codes.CatalogInvalid}: The required set '{path}' has the unknown schema '{set.Schema}'.");
        }

        if (set.Profile != profile)
        {
            return (null, $"{Codes.CatalogInvalid}: The required set '{path}' was approved for the profile '{set.Profile}', not for '{profile}'.");
        }

        // An approval of nothing protects nothing: a missing, empty or damaged list is refused in both schemas.
        if (set.Rules is not { Count: > 0 })
        {
            return (null, $"{Codes.CatalogInvalid}: The required set '{path}' names no rule. Approve it again with 'selvage approve'.");
        }

        if (set.Rules.Any(r => r is null || string.IsNullOrWhiteSpace(r.Signature) || r.Clauses is null)
            || set.Rules.Select(r => r.Signature).Distinct(StringComparer.Ordinal).Count() != set.Rules.Count)
        {
            return (null, $"{Codes.CatalogInvalid}: The required set '{path}' has an entry without a signature or two entries for the same method.");
        }

        return set.Schema != RequiredSet.LegacySchemaId && set.Rules.FirstOrDefault(r => string.IsNullOrEmpty(r.ContractSha256)) is { } open
            ? (null, $"{Codes.CatalogInvalid}: The required set '{path}' records no contract for {open.Title ?? open.Id}. Approve it again with 'selvage approve'.")
            : (set, null);
    }

    /// <summary>Errors for every approved rule whose contract in the project is another one. A missing rule is reported elsewhere (SEL4003).</summary>
    public static async Task<List<string>> CompareAsync(RequiredSet approved, CodeCatalogResult code, string file, Func<RequiredRule, IrRule, CodeRule, Task<string>> verdict)
    {
        var errors = new List<string>();
        foreach (var rule in approved.Rules.Where(r => r.ContractSha256 is not null))
        {
            var source = code.Sources.Values.FirstOrDefault(s => s.Signature == rule.Signature);
            if (source is not null && code.Contracts.Rules.TryGetValue(source.Id, out var current) && Digest(current) != rule.ContractSha256)
            {
                errors.Add($"{Codes.ContractMismatch}: The contract of {rule.Title ?? rule.Id} ({rule.Signature}) is not the one approved in {file}. "
                    + Difference(rule.Clauses, source.Clauses) + " " + await verdict(rule, current, source).ConfigureAwait(false) + " If the change is intended, record it with 'selvage approve'.");
            }
        }

        return errors;
    }

    /// <summary>What a new approval changes against the previous one, one line per rule.</summary>
    public static async Task<List<string>> ChangesAsync(RequiredSet previous, IReadOnlyList<RequiredRule> rules, Func<RequiredRule, RequiredRule, Task<string>> verdict)
    {
        var changes = new List<string>();
        foreach (var rule in rules)
        {
            var before = previous.Rules.FirstOrDefault(r => r.Signature == rule.Signature);
            if (before is null)
            {
                changes.Add($"{rule.Title} ({rule.Signature}) is new.");
            }
            else if (before.ContractSha256 != rule.ContractSha256)
            {
                changes.Add($"{rule.Title} ({rule.Signature}). " + (before.ContractSha256 is null ? "Its contract was not recorded before."
                    : Difference(before.Clauses, rule.Clauses) + " " + await verdict(before, rule).ConfigureAwait(false)));
            }
        }

        foreach (var gone in previous.Rules.Where(p => rules.All(r => r.Signature != p.Signature)))
        {
            changes.Add($"{gone.Title ?? gone.Id} ({gone.Signature}) is no longer required.");
        }

        return changes;
    }

    /// <summary>The methods of a result that the approved set does not name. They are recognised by their signature; the title is for people.</summary>
    public static List<string> NotYetApproved(RequiredSet approved, Catalog catalog, ResultDocument result)
    {
        var signatures = approved.Rules.Select(r => r.Signature).ToHashSet(StringComparer.Ordinal);
        var rules = result.Results.Select(r => r.Rule).ToHashSet(StringComparer.Ordinal);
        return [.. catalog.Rules.Where(r => rules.Contains(r.Id) && !signatures.Contains(r.Target.Signature)).Select(r => r.Title)];
    }

    /// <summary>
    /// The signatures whose contract is approved. An entry without a contract, as all of the old schema are, protects only the presence of a rule and does not count.
    /// </summary>
    /// <param name="approved">Null without an approved set.</param>
    public static IReadOnlySet<string> Signatures(RequiredSet? approved)
        => (approved?.Rules ?? []).Where(r => r.ContractSha256 is not null).Select(r => r.Signature).ToHashSet(StringComparer.Ordinal);

    /// <summary>The line about a release.</summary>
    /// <param name="open">How many of the proven rules the approved set does not name, null without such a set.</param>
    public static string Summary(int proven, int? open, string? file)
        => $"{proven} {(proven == 1 ? "rule" : "rules")} proven" + open switch
        {
            null => ".",
            0 => $", all approved in {file}.",
            { } missing => $", {proven - missing} of them approved in {file}.",
        };

    /// <summary>
    /// The clauses that are missing or new. If they read the same, the reason is not known: the approval records what a clause means,
    /// not what gave it this meaning, and another version of Selvage can read a clause in another way. So no single reason is named.
    /// </summary>
    private static string Difference(IReadOnlyList<string> approved, IReadOnlyList<string> current)
    {
        var removed = approved.Except(current, StringComparer.Ordinal).ToList();
        var added = current.Except(approved, StringComparer.Ordinal).ToList();
        return removed.Count + added.Count == 0
            ? "The clauses read the same. What changed is their order, something they use, for example the value or type of a constant or the overflow check of the project, "
                + "or the way this version of Selvage reads them."
            : string.Join(" ", new[] { ("Approved and now missing", removed), ("Not approved", added) }
                .Where(p => p.Item2.Count > 0).Select(p => p.Item1 + ": " + string.Join(" ", p.Item2)));
    }
}
