namespace Selvage.Evidence;

/// <summary>
/// The protected required catalog (catalog.json, spec/manifest-v1.schema.json).
/// It fixes the required set of rule, method and target profile before the build and is
/// maintained independently of the contract project.
/// </summary>
public sealed record Catalog
{
    public const string SchemaId = "selvage.catalog/1";

    [JsonRequired] public string Schema { get; init; } = "";
    [JsonRequired] public string CatalogVersion { get; init; } = "";
    [JsonRequired] public Dictionary<string, CatalogProfile> Profiles { get; init; } = [];
    [JsonRequired] public List<CatalogRule> Rules { get; init; } = [];
}

public sealed record CatalogProfile
{
    [JsonRequired] public string TargetFramework { get; init; } = "";
    [JsonRequired] public string Configuration { get; init; } = "";
}

public sealed record CatalogRule
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public int ContractVersion { get; init; }
    [JsonRequired] public string Title { get; init; } = "";

    /// <summary>Role responsible for the business approval.</summary>
    [JsonRequired] public string Owner { get; init; } = "";
    [JsonRequired] public CatalogTarget Target { get; init; } = new();
    [JsonRequired] public List<string> Profiles { get; init; } = [];

    /// <summary>Required evidence level.</summary>
    [JsonRequired] public EvidenceLevel Level { get; init; }
    [JsonRequired] public CatalogStatement Statement { get; init; } = new();
    [JsonRequired] public CatalogProof Proof { get; init; } = new();

    /// <summary>Business cases: at least one admissible input with an expected value (LS-25).</summary>
    [JsonRequired] public List<CatalogExample> Examples { get; init; } = [];

    /// <summary>Optional: if this rule is replaced, its successor is named here. Superseded rules do not count towards the required set.</summary>
    public string? SupersededBy { get; init; }
}

public sealed record CatalogTarget
{
    [JsonRequired] public string Assembly { get; init; } = "";

    /// <summary>Canonical signature of the target method, for example <c>System.Int64 N.T::M(System.Int64)</c>.</summary>
    [JsonRequired] public string Signature { get; init; } = "";
}

public sealed record CatalogStatement
{
    /// <summary><c>contract</c>: required type from the contract representation. <c>named</c>: required type is a protected Lean definition.</summary>
    [JsonRequired] public string Kind { get; init; } = "";

    /// <summary>For <c>contract</c>: SHA-256 of the canonical rule in contract.ir.json. Binds the approved statement.</summary>
    public string? ContractSha256 { get; init; }

    /// <summary>For <c>named</c>: module of the protected definition, for example <c>Spec.Filing</c>.</summary>
    public string? Module { get; init; }

    /// <summary>For <c>named</c>: fully qualified name, applied to <c>Extracted.program 0</c>.</summary>
    public string? Definition { get; init; }
}

public sealed record CatalogProof
{
    [JsonRequired] public string Module { get; init; } = "";
    [JsonRequired] public string Theorem { get; init; } = "";
    [JsonRequired] public ProofKind Kind { get; init; }
}

public sealed record CatalogExample
{
    /// <summary>Inputs as decimal strings in parameter order.</summary>
    [JsonRequired] public List<string> Args { get; init; } = [];

    /// <summary>Expected value. <c>null</c> means: the input lies outside the contract and must be excluded by the precondition.</summary>
    public string? Expect { get; init; }
    public string? Note { get; init; }
}

public sealed record CatalogLoadResult(Catalog? Catalog, IReadOnlyList<string> Errors)
{
    public bool Ok => Catalog is not null && Errors.Count == 0;
}

/// <summary>
/// Strict reader for the catalog (LS-13): unknown fields and duplicate keys are
/// rejected, an empty release list is not allowed, rule IDs are unique.
/// </summary>
public static partial class CatalogLoader
{
    public static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    [GeneratedRegex("^[A-Z][A-Z0-9]{0,15}\\z")]
    private static partial Regex RuleIdPattern();

    [GeneratedRegex("^[0-9a-f]{64}\\z")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*\z")]
    private static partial Regex LeanNamePattern();

    /// <summary>Whether a catalog may name a module, definition or theorem like this: ASCII letters, digits, '_' and dots. Lean itself takes more names.</summary>
    public static bool IsLeanName(string name) => LeanNamePattern().IsMatch(name);

    public static CatalogLoadResult Load(string json)
    {
        Catalog? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<Catalog>(json, Strict);
        }
        catch (JsonException e)
        {
            return new CatalogLoadResult(null, ["The catalog is not a valid document: " + e.Message]);
        }

        if (catalog is null)
        {
            return new CatalogLoadResult(null, ["The catalog is empty."]);
        }

        // The reader refuses a null in place of a property, but not as an entry.
        if (catalog.Profiles.ContainsValue(null!) || catalog.Rules.Contains(null!)
            || catalog.Rules.Any(r => r.Profiles.Contains(null!) || r.Examples.Contains(null!) || r.Examples.Any(e => e.Args.Contains(null!))))
        {
            return new CatalogLoadResult(null, ["The catalog is not a valid document: a list or the profiles have null as an entry."]);
        }

        var errors = new List<string>();
        if (catalog.Schema != Catalog.SchemaId)
        {
            errors.Add($"Unknown catalog schema '{catalog.Schema}', expected '{Catalog.SchemaId}'.");
            return new CatalogLoadResult(null, errors);
        }

        if (string.IsNullOrWhiteSpace(catalog.CatalogVersion))
        {
            errors.Add("catalogVersion is missing.");
        }

        if (catalog.Profiles.Count == 0)
        {
            errors.Add("The catalog defines no profile.");
        }

        var active = catalog.Rules.Where(r => r.SupersededBy is null).ToList();
        if (active.Count == 0)
        {
            errors.Add("An empty release list is not allowed: the catalog contains no active rule.");
        }

        foreach (var duplicate in catalog.Rules.GroupBy(r => r.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            errors.Add($"Rule ID {duplicate.Key} is assigned {duplicate.Count()} times.");
        }

        var ids = catalog.Rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var rule in catalog.Rules)
        {
            var at = $"Rule {rule.Id}: ";
            if (!RuleIdPattern().IsMatch(rule.Id))
            {
                errors.Add(at + "invalid rule ID.");
            }

            if (rule.ContractVersion < 1)
            {
                errors.Add(at + "contractVersion must be at least 1.");
            }

            if (rule.SupersededBy is not null && !ids.Contains(rule.SupersededBy))
            {
                errors.Add(at + $"supersededBy refers to the unknown rule {rule.SupersededBy}.");
            }

            if (rule.SupersededBy is not null)
            {
                continue;
            }

            if (rule.Profiles.Count == 0)
            {
                errors.Add(at + "no required profile given.");
            }

            foreach (var profile in rule.Profiles.Where(p => !catalog.Profiles.ContainsKey(p)))
            {
                errors.Add(at + $"profile '{profile}' is not defined in the catalog.");
            }

            if (rule.Profiles.Distinct(StringComparer.Ordinal).Count() != rule.Profiles.Count)
            {
                errors.Add(at + "a profile is listed twice.");
            }

            if (rule.Level is EvidenceLevel.None)
            {
                errors.Add(at + "the required evidence level must not be None.");
            }

            if (string.IsNullOrWhiteSpace(rule.Target.Signature) || !rule.Target.Signature.Contains("::", StringComparison.Ordinal))
            {
                errors.Add(at + "the target signature is missing or not canonical.");
            }

            switch (rule.Statement.Kind)
            {
                case "contract":
                    if (rule.Statement.ContractSha256 is null || !Sha256Pattern().IsMatch(rule.Statement.ContractSha256))
                    {
                        errors.Add(at + "statement.contractSha256 is missing or not a lowercase SHA-256.");
                    }

                    if (rule.Statement.Module is not null || rule.Statement.Definition is not null)
                    {
                        errors.Add(at + "module and definition are only allowed with statement.kind = named.");
                    }

                    break;
                case "named":
                    if (rule.Statement.Module is null || rule.Statement.Definition is null
                        || !IsLeanName(rule.Statement.Module) || !IsLeanName(rule.Statement.Definition))
                    {
                        errors.Add(at + "statement.module and statement.definition must be valid Lean names.");
                    }
                    else if (!rule.Statement.Module.StartsWith("Spec.", StringComparison.Ordinal))
                    {
                        errors.Add(at + "named required statements must live in the protected module tree Spec.*.");
                    }

                    if (rule.Statement.ContractSha256 is not null)
                    {
                        errors.Add(at + "contractSha256 is only allowed with statement.kind = contract.");
                    }

                    break;
                default:
                    errors.Add(at + $"unknown statement.kind '{rule.Statement.Kind}'.");
                    break;
            }

            if (!IsLeanName(rule.Proof.Module) || !IsLeanName(rule.Proof.Theorem))
            {
                errors.Add(at + "proof.module and proof.theorem must be valid Lean names.");
            }

            // Rules without business cases of their own are only allowed with an automated proof; there the
            // check itself searches for inputs that satisfy the precondition.
            if (rule.Proof.Kind != ProofKind.Automated && !rule.Examples.Any(e => e.Expect is not null))
            {
                errors.Add(at + "at least one admissible input with an expected value is required.");
            }
        }

        return new CatalogLoadResult(errors.Count == 0 ? catalog : null, errors);
    }

    /// <summary>The required set: every active rule in each of its required profiles.</summary>
    public static IReadOnlyList<(CatalogRule Rule, string Profile)> RequiredSet(Catalog catalog, string? profile = null)
        => [.. catalog.Rules.Where(r => r.SupersededBy is null)
            .SelectMany(r => r.Profiles.Select(p => (r, p)))
            .Where(x => profile is null || x.p == profile)
            .OrderBy(x => x.r.Id, StringComparer.Ordinal).ThenBy(x => x.p, StringComparer.Ordinal)];
}
