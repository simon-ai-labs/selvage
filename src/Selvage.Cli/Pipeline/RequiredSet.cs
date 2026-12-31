namespace Selvage.Cli.Pipeline;

/// <summary>The approved required set of a project.</summary>
public sealed record RequiredSet
{
    /// <summary>Since version 2 the approval binds the contract of every rule, not only its presence.</summary>
    public const string DigestSchemaId = "selvage.required/2";

    /// <summary>Since version 3 it also holds the contract, so that a change can be judged as stronger or weaker.</summary>
    public const string SchemaId = "selvage.required/3";

    /// <summary>Records only which rules exist. Still read, so that existing projects keep building.</summary>
    public const string LegacySchemaId = "selvage.required/1";

    public string Schema { get; init; } = "";
    public string Profile { get; init; } = "";
    public List<RequiredRule> Rules { get; init; } = [];
}

public sealed record RequiredRule
{
    public string Id { get; init; } = "";
    public string Signature { get; init; } = "";
    public string? Title { get; init; }

    /// <summary>Digest of target and contract without the rule ID. Required since version 2.</summary>
    public string? ContractSha256 { get; init; }

    /// <summary>
    /// The contract behind the digest. It only serves the message about a change. It is no <see cref="JsonNode"/>: for that the reader
    /// ends with an <see cref="ArgumentException"/> instead of a <see cref="JsonException"/> if a name stands twice in an object.
    /// </summary>
    public JsonElement? Contract { get; init; }

    /// <summary>The clauses as written, for the reader and for the message about a change. The digest decides.</summary>
    public List<string> Clauses { get; init; } = [];
}
