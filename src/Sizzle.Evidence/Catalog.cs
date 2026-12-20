using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sizzle.Evidence;

/// <summary>
/// Der geschuetzte Pflichtkatalog (catalog.json, spec/manifest-v1.schema.json).
/// Er legt die Sollmenge aus Regel, Methode und Zielprofil vor dem Build fest und wird
/// unabhaengig vom Vertragsprojekt gepflegt.
/// </summary>
public sealed record Catalog
{
    public const string SchemaId = "sizzle.catalog/1";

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

    /// <summary>Verantwortliche Rolle fuer die fachliche Freigabe.</summary>
    [JsonRequired] public string Owner { get; init; } = "";
    [JsonRequired] public CatalogTarget Target { get; init; } = new();
    [JsonRequired] public List<string> Profiles { get; init; } = [];

    /// <summary>Verlangte Nachweisebene.</summary>
    [JsonRequired] public EvidenceLevel Level { get; init; }
    [JsonRequired] public CatalogStatement Statement { get; init; } = new();
    [JsonRequired] public CatalogProof Proof { get; init; } = new();

    /// <summary>Fachfaelle: mindestens ein zulaessiger Eingang mit Sollwert (LS-25).</summary>
    [JsonRequired] public List<CatalogExample> Examples { get; init; } = [];

    /// <summary>Optional: wird diese Regel ersetzt, steht hier die Nachfolgerin. Veraltete Regeln zaehlen nicht zur Sollmenge.</summary>
    public string? SupersededBy { get; init; }
}

public sealed record CatalogTarget
{
    [JsonRequired] public string Assembly { get; init; } = "";

    /// <summary>Kanonische Signatur wie in <c>leancil list</c>.</summary>
    [JsonRequired] public string Signature { get; init; } = "";
}

public sealed record CatalogStatement
{
    /// <summary><c>contract</c>: Solltyp aus der Vertragsdarstellung. <c>named</c>: Solltyp ist eine geschuetzte Lean-Definition.</summary>
    [JsonRequired] public string Kind { get; init; } = "";

    /// <summary>Bei <c>contract</c>: SHA-256 der kanonischen Regel in contract.ir.json. Bindet die freigegebene Aussage.</summary>
    public string? ContractSha256 { get; init; }

    /// <summary>Bei <c>named</c>: Modul der geschuetzten Definition, zum Beispiel <c>Spec.Filing</c>.</summary>
    public string? Module { get; init; }

    /// <summary>Bei <c>named</c>: voll qualifizierter Name, angewandt auf <c>Extracted.program 0</c>.</summary>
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
    /// <summary>Eingaben als dezimale Zeichenfolgen in Parameterreihenfolge.</summary>
    [JsonRequired] public List<string> Args { get; init; } = [];

    /// <summary>Sollwert. <c>null</c> bedeutet: Eingabe liegt ausserhalb des Vertrags und muss von der Vorbedingung ausgeschlossen sein.</summary>
    public string? Expect { get; init; }
    public string? Note { get; init; }
}

public sealed record CatalogLoadResult(Catalog? Catalog, IReadOnlyList<string> Errors)
{
    public bool Ok => Catalog is not null && Errors.Count == 0;
}

/// <summary>
/// Strenger Leser fuer den Katalog (LS-13): unbekannte Felder und doppelte Schluessel werden
/// abgelehnt, eine leere Freigabeliste ist unzulaessig, Regel-IDs sind eindeutig.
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

    [GeneratedRegex("^[A-Z][A-Z0-9]{0,15}$")]
    private static partial Regex RuleIdPattern();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$")]
    private static partial Regex LeanNamePattern();

    public static CatalogLoadResult Load(string json)
    {
        Catalog? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<Catalog>(json, Strict);
        }
        catch (JsonException e)
        {
            return new CatalogLoadResult(null, ["Katalog ist kein gueltiges Dokument: " + e.Message]);
        }

        if (catalog is null)
        {
            return new CatalogLoadResult(null, ["Katalog ist leer."]);
        }

        var errors = new List<string>();
        if (catalog.Schema != Catalog.SchemaId)
        {
            errors.Add($"Unbekanntes Katalogschema '{catalog.Schema}', erwartet '{Catalog.SchemaId}'.");
            return new CatalogLoadResult(null, errors);
        }

        if (string.IsNullOrWhiteSpace(catalog.CatalogVersion))
        {
            errors.Add("catalogVersion fehlt.");
        }

        if (catalog.Profiles.Count == 0)
        {
            errors.Add("Der Katalog definiert kein Profil.");
        }

        var active = catalog.Rules.Where(r => r.SupersededBy is null).ToList();
        if (active.Count == 0)
        {
            errors.Add("Eine leere Freigabeliste ist unzulaessig: der Katalog enthaelt keine aktive Regel.");
        }

        foreach (var duplicate in catalog.Rules.GroupBy(r => r.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            errors.Add($"Regel-ID {duplicate.Key} ist {duplicate.Count()}-mal vergeben.");
        }

        var ids = catalog.Rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var rule in catalog.Rules)
        {
            var at = $"Regel {rule.Id}: ";
            if (!RuleIdPattern().IsMatch(rule.Id))
            {
                errors.Add(at + "ungueltige Regel-ID.");
            }

            if (rule.ContractVersion < 1)
            {
                errors.Add(at + "contractVersion muss mindestens 1 sein.");
            }

            if (rule.SupersededBy is not null && !ids.Contains(rule.SupersededBy))
            {
                errors.Add(at + $"supersededBy verweist auf die unbekannte Regel {rule.SupersededBy}.");
            }

            if (rule.SupersededBy is not null)
            {
                continue;
            }

            if (rule.Profiles.Count == 0)
            {
                errors.Add(at + "kein Pflichtprofil angegeben.");
            }

            foreach (var profile in rule.Profiles.Where(p => !catalog.Profiles.ContainsKey(p)))
            {
                errors.Add(at + $"Profil '{profile}' ist im Katalog nicht definiert.");
            }

            if (rule.Profiles.Distinct(StringComparer.Ordinal).Count() != rule.Profiles.Count)
            {
                errors.Add(at + "ein Profil ist doppelt aufgefuehrt.");
            }

            if (rule.Level is EvidenceLevel.None)
            {
                errors.Add(at + "die verlangte Nachweisebene darf nicht None sein.");
            }

            if (string.IsNullOrWhiteSpace(rule.Target.Signature) || !rule.Target.Signature.Contains("::", StringComparison.Ordinal))
            {
                errors.Add(at + "die Zielsignatur fehlt oder ist nicht kanonisch.");
            }

            switch (rule.Statement.Kind)
            {
                case "contract":
                    if (rule.Statement.ContractSha256 is null || !Sha256Pattern().IsMatch(rule.Statement.ContractSha256))
                    {
                        errors.Add(at + "statement.contractSha256 fehlt oder ist kein SHA-256 in Kleinbuchstaben.");
                    }

                    if (rule.Statement.Module is not null || rule.Statement.Definition is not null)
                    {
                        errors.Add(at + "module und definition sind nur bei statement.kind = named erlaubt.");
                    }

                    break;
                case "named":
                    if (rule.Statement.Module is null || rule.Statement.Definition is null
                        || !LeanNamePattern().IsMatch(rule.Statement.Module) || !LeanNamePattern().IsMatch(rule.Statement.Definition))
                    {
                        errors.Add(at + "statement.module und statement.definition muessen gueltige Lean-Namen sein.");
                    }
                    else if (!rule.Statement.Module.StartsWith("Spec.", StringComparison.Ordinal))
                    {
                        errors.Add(at + "benannte Sollaussagen muessen im geschuetzten Modulbaum Spec.* liegen.");
                    }

                    if (rule.Statement.ContractSha256 is not null)
                    {
                        errors.Add(at + "contractSha256 ist nur bei statement.kind = contract erlaubt.");
                    }

                    break;
                default:
                    errors.Add(at + $"unbekannte statement.kind '{rule.Statement.Kind}'.");
                    break;
            }

            if (!LeanNamePattern().IsMatch(rule.Proof.Module) || !LeanNamePattern().IsMatch(rule.Proof.Theorem))
            {
                errors.Add(at + "proof.module und proof.theorem muessen gueltige Lean-Namen sein.");
            }

            // Regeln ohne eigene Fachfaelle sind nur mit automatischem Beweis zulaessig; dort sucht die
            // Pruefung selbst nach Eingaben, die die Vorbedingung erfuellen.
            if (rule.Proof.Kind != ProofKind.Automated && !rule.Examples.Any(e => e.Expect is not null))
            {
                errors.Add(at + "mindestens ein zulaessiger Eingang mit Sollwert ist erforderlich.");
            }
        }

        return new CatalogLoadResult(errors.Count == 0 ? catalog : null, errors);
    }

    /// <summary>Die Sollmenge: jede aktive Regel in jedem ihrer Pflichtprofile.</summary>
    public static IReadOnlyList<(CatalogRule Rule, string Profile)> RequiredSet(Catalog catalog, string? profile = null)
        => [.. catalog.Rules.Where(r => r.SupersededBy is null)
            .SelectMany(r => r.Profiles.Select(p => (r, p)))
            .Where(x => profile is null || x.p == profile)
            .OrderBy(x => x.r.Id, StringComparer.Ordinal).ThenBy(x => x.p, StringComparer.Ordinal)];
}
