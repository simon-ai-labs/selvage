using Selvage.Evidence;
using Selvage.Frontend.Ir;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// The business meaning that <c>selvage approve</c> recorded: for every required rule the digest of its
/// contract. A clause that was removed, added or changed no longer matches (SEL4004), however the
/// implementation behaves; a change of the implementation alone keeps the approval.
/// </summary>
public static class ApprovedContracts
{
    /// <summary>Digest of target and clauses. The rule ID is left out: it is a name derived from the method, not part of the meaning.</summary>
    public static string Digest(IrRule rule)
        => Hashing.Sha256Hex(IrJsonWriter.WriteRule(new IrRule("APPROVED", rule.Target, rule.Requires, rule.Ensures, rule.Observations, rule.Storage)));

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

        if (set.Schema is not (RequiredSet.SchemaId or RequiredSet.LegacySchemaId))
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

        return set.Schema == RequiredSet.SchemaId && set.Rules.FirstOrDefault(r => string.IsNullOrEmpty(r.ContractSha256)) is { } open
            ? (null, $"{Codes.CatalogInvalid}: The required set '{path}' records no contract for {open.Title ?? open.Id}. Approve it again with 'selvage approve'.")
            : (set, null);
    }

    /// <summary>Errors for every approved rule whose contract in the project is another one. A missing rule is reported elsewhere (SEL4003).</summary>
    public static IEnumerable<string> Compare(RequiredSet approved, CodeCatalogResult code, string file)
    {
        foreach (var rule in approved.Rules.Where(r => r.ContractSha256 is not null))
        {
            var source = code.Sources.Values.FirstOrDefault(s => s.Signature == rule.Signature);
            if (source is not null && code.Contracts.Rules.TryGetValue(source.Id, out var current) && Digest(current) != rule.ContractSha256)
            {
                yield return $"{Codes.ContractMismatch}: The contract of {rule.Title ?? rule.Id} ({rule.Signature}) is not the one approved in {file}. "
                    + Difference(rule.Clauses, source.Clauses) + " If the change is intended, record it with 'selvage approve'.";
            }
        }
    }

    /// <summary>What a new approval changes against the previous one, one line per rule.</summary>
    public static IEnumerable<string> Changes(RequiredSet previous, IReadOnlyList<RequiredRule> rules)
    {
        foreach (var rule in rules)
        {
            var before = previous.Rules.FirstOrDefault(r => r.Signature == rule.Signature);
            if (before is null)
            {
                yield return $"{rule.Title} ({rule.Signature}) is new.";
            }
            else if (before.ContractSha256 != rule.ContractSha256)
            {
                yield return $"{rule.Title} ({rule.Signature}). " + (before.ContractSha256 is null ? "Its contract was not recorded before." : Difference(before.Clauses, rule.Clauses));
            }
        }

        foreach (var gone in previous.Rules.Where(p => rules.All(r => r.Signature != p.Signature)))
        {
            yield return $"{gone.Title ?? gone.Id} ({gone.Signature}) is no longer required.";
        }
    }

    private static string Difference(IReadOnlyList<string> approved, IReadOnlyList<string> current)
    {
        var removed = approved.Except(current, StringComparer.Ordinal).ToList();
        var added = current.Except(approved, StringComparer.Ordinal).ToList();
        return removed.Count + added.Count == 0
            ? "The clauses read the same; a constant they use has another value."
            : string.Join(" ", new[] { ("Approved and now missing", removed), ("Not approved", added) }
                .Where(p => p.Item2.Count > 0).Select(p => p.Item1 + ": " + string.Join(" ", p.Item2)));
    }
}
