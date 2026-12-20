using Sizzle.Evidence;
using Sizzle.Frontend.Ir;

namespace Sizzle.Cli.Pipeline;

/// <summary>Ergebnis der Ableitung: Katalog, zusammengefuehrte Vertraege, Assemblies und Fundstellen.</summary>
public sealed record CodeCatalogResult(
    Catalog? Catalog,
    BoundContracts Contracts,
    IReadOnlyDictionary<string, string> Assemblies,
    IReadOnlyDictionary<string, CodeRule> Sources,
    IReadOnlyList<string> Errors);

/// <summary>
/// Leitet die Sollmenge aus dem Quelltext ab: Jede Methode mit <c>[Verify]</c> ist eine Pflichtregel.
/// Der Katalog entsteht bei jedem Lauf neu und ist nicht mehr von Hand zu pflegen. Die
/// Katalogversion ist ein Hash ueber alle Regeln; jede Aenderung an einem Vertrag aendert sie.
/// </summary>
public static class CodeCatalog
{
    /// <summary>Profile, fuer die der festgelegte Werkzeugstand einen CIL-Nachweis liefert.</summary>
    public static readonly IReadOnlyDictionary<string, CatalogProfile> KnownProfiles = new Dictionary<string, CatalogProfile>(StringComparer.Ordinal)
    {
        ["net11-release"] = new() { TargetFramework = "net11.0", Configuration = "Release" },
    };

    public static async Task<CodeCatalogResult> BuildAsync(IReadOnlyList<string> projects, string profile, CancellationToken ct = default)
    {
        var errors = new List<string>();
        var empty = new BoundContracts(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), [], "");
        if (!KnownProfiles.TryGetValue(profile, out var facts))
        {
            errors.Add($"{Codes.CatalogInvalid}: Das Profil '{profile}' ist nicht bekannt. Bekannt: {string.Join(", ", KnownProfiles.Keys)}.");
            return new CodeCatalogResult(null, empty, new Dictionary<string, string>(), new Dictionary<string, CodeRule>(), errors);
        }

        var rules = new Dictionary<string, IrRule>(StringComparer.Ordinal);
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        var assemblies = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new Dictionary<string, CodeRule>(StringComparer.Ordinal);
        var entries = new List<CatalogRule>();
        foreach (var project in projects)
        {
            var bound = await ContractProject.BindAsync(project, facts.Configuration, facts.TargetFramework, ct).ConfigureAwait(false);
            errors.AddRange(bound.Errors);
            if (bound.Errors.Count > 0)
            {
                continue;
            }

            if (bound.TargetPath is not null && bound.AssemblyName is not null)
            {
                assemblies[bound.AssemblyName] = bound.TargetPath;
            }

            foreach (var (id, rule) in bound.Rules)
            {
                if (!rules.TryAdd(id, rule))
                {
                    errors.Add($"{Codes.CatalogInvalid}: Die Regel-ID {id} ist in mehreren Projekten vergeben.");
                }

                digests[id] = bound.Digests[id];
            }

            foreach (var code in bound.CodeRules)
            {
                if (!sources.TryAdd(code.Id, code))
                {
                    errors.Add($"{Codes.CatalogInvalid}: Die Regel-ID {code.Id} ist mehrfach vergeben.");
                    continue;
                }

                var entry = Entry(code, profile, digests, errors);
                if (entry is not null)
                {
                    entries.Add(entry);
                }
            }
        }

        var contracts = new BoundContracts(rules, digests, [], IrJsonWriter.Write(rules.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Value).ToList()));
        if (errors.Count > 0)
        {
            return new CodeCatalogResult(null, contracts, assemblies, sources, errors);
        }

        if (entries.Count == 0)
        {
            errors.Add($"{Codes.CatalogInvalid}: In den angegebenen Projekten traegt keine Methode ein [Verify]-Attribut.");
            return new CodeCatalogResult(null, contracts, assemblies, sources, errors);
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        var draft = new Catalog
        {
            Schema = Catalog.SchemaId,
            CatalogVersion = "code",
            Profiles = new Dictionary<string, CatalogProfile>(StringComparer.Ordinal) { [profile] = facts },
            Rules = entries,
        };
        var catalog = draft with { CatalogVersion = "code-" + Hashing.Sha256Hex(EvidenceJson.Write(draft))[..12] };

        // Dieselbe Pruefung wie fuer einen Katalog aus einer Datei.
        var loaded = CatalogLoader.Load(EvidenceJson.Write(catalog));
        errors.AddRange(loaded.Errors.Select(e => $"{Codes.CatalogInvalid}: {e}"));
        return new CodeCatalogResult(errors.Count == 0 ? loaded.Catalog : null, contracts, assemblies, sources, errors);
    }

    private static CatalogRule? Entry(CodeRule code, string profile, Dictionary<string, string> digests, List<string> errors)
    {
        // Ohne Angabe gilt die Konvention <Assembly>.<Methode>.obligation.
        var method = code.Signature[(code.Signature.IndexOf("::", StringComparison.Ordinal) + 2)..code.Signature.IndexOf('(')];
        var theorem = code.Proof ?? $"{code.Assembly}.{method}.obligation";
        var cut = theorem.LastIndexOf('.');
        if (cut <= 0)
        {
            errors.Add($"{Codes.CatalogInvalid}: Regel {code.Id}: Proof muss ein voll qualifizierter Lean-Name sein, zum Beispiel Invoice.Outstanding.obligation.");
            return null;
        }

        var level = EvidenceLevel.Cil;
        if (code.Level is not null && !Enum.TryParse(code.Level, ignoreCase: false, out level))
        {
            errors.Add($"{Codes.CatalogInvalid}: Regel {code.Id}: unbekannte Ebene '{code.Level}'. Erlaubt: Cil, CilRefinement.");
            return null;
        }

        CatalogStatement statement;
        if (code.IsContract)
        {
            statement = new CatalogStatement { Kind = "contract", ContractSha256 = digests[code.Id] };
        }
        else
        {
            var split = code.Statement!.LastIndexOf('.');
            if (split <= 0)
            {
                errors.Add($"{Codes.CatalogInvalid}: Regel {code.Id}: Statement muss ein voll qualifizierter Lean-Name unter Spec.* sein.");
                return null;
            }

            statement = new CatalogStatement { Kind = "named", Module = code.Statement[..split], Definition = code.Statement };
        }

        return new CatalogRule
        {
            Id = code.Id,
            ContractVersion = code.Version,
            Title = code.Title ?? method,
            Owner = code.Owner ?? "nicht benannt",
            Target = new CatalogTarget { Assembly = code.Assembly, Signature = code.Signature },
            Profiles = [profile],
            Level = level,
            Statement = statement,
            Proof = new CatalogProof { Module = theorem[..cut], Theorem = theorem, Kind = code.IsContract && code.Examples.Count == 0 ? ProofKind.Automated : ProofKind.Manual },
            Examples = code.Examples,
        };
    }
}
