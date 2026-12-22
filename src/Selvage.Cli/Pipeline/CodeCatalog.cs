using Selvage.Evidence;
using Selvage.Frontend.Ir;
using static Selvage.Cli.Constants;

namespace Selvage.Cli.Pipeline;

/// <summary>Result of the derivation: catalog, merged contracts, assemblies and source locations.</summary>
public sealed record CodeCatalogResult(
    Catalog? Catalog,
    BoundContracts Contracts,
    IReadOnlyDictionary<string, string> Assemblies,
    IReadOnlyDictionary<string, CodeRule> Sources,
    IReadOnlyList<string> Errors)
{
    /// <summary>The .NET SDK that supplied the compiler inputs, by assembly name.</summary>
    public IReadOnlyDictionary<string, string> Sdks { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Derives the required set from the source code: every method with <c>[Verify]</c> is a required rule.
/// The catalog is created anew on every run and no longer has to be maintained by hand. The
/// catalog version is a hash over all rules; every change to a contract changes it.
/// </summary>
public static class CodeCatalog
{
    /// <summary>Profiles for which the pinned toolchain revision provides CIL evidence.</summary>
    public static readonly IReadOnlyDictionary<string, CatalogProfile> KnownProfiles = new Dictionary<string, CatalogProfile>(StringComparer.Ordinal)
    {
        [Defaults.Profile] = new() { TargetFramework = "net11.0", Configuration = Defaults.Configuration },
    };

    /// <summary>The error for a profile without evidence, otherwise null.</summary>
    public static string? UnknownProfile(string profile)
        => KnownProfiles.ContainsKey(profile) ? null : $"{Codes.CatalogInvalid}: The profile '{profile}' is not known. Known: {string.Join(", ", KnownProfiles.Keys)}.";

    public static Task<CodeCatalogResult> BuildAsync(IReadOnlyList<string> projects, string profile, CancellationToken ct = default)
        => BuildAsync(projects, profile, ProjectAccess.Build, ct);

    public static async Task<CodeCatalogResult> BuildAsync(IReadOnlyList<string> projects, string profile, ProjectAccess access, CancellationToken ct = default)
    {
        var errors = new List<string>();
        var empty = new BoundContracts(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), [], "");
        if (!KnownProfiles.TryGetValue(profile, out var facts))
        {
            errors.Add(UnknownProfile(profile)!);
            return new CodeCatalogResult(null, empty, new Dictionary<string, string>(), new Dictionary<string, CodeRule>(), errors);
        }

        var rules = new Dictionary<string, IrRule>(StringComparer.Ordinal);
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        var assemblies = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new Dictionary<string, CodeRule>(StringComparer.Ordinal);
        var sdks = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new List<CatalogRule>();
        var captured = new Dictionary<string, CompilationInputs>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in access.Compilations)
        {
            var (inputs, problem) = CompilationInputs.Read(file);
            if (inputs is null || !projects.Any(p => string.Equals(Path.GetFullPath(p), inputs.Project, StringComparison.OrdinalIgnoreCase)) || !captured.TryAdd(inputs.Project, inputs))
            {
                errors.Add($"{Codes.CatalogInvalid}: {problem ?? $"'{file}' describes '{inputs!.Project}', which is not named once with --project."}");
            }
        }

        foreach (var project in projects)
        {
            var bound = await ContractProject.BindAsync(project, facts.Configuration, facts.TargetFramework,
                captured.GetValueOrDefault(Path.GetFullPath(project)), access, ct).ConfigureAwait(false);
            errors.AddRange(bound.Errors);
            if (bound.Errors.Count > 0)
            {
                continue;
            }

            if (bound.TargetPath is not null && bound.AssemblyName is not null)
            {
                assemblies[bound.AssemblyName] = bound.TargetPath;
            }

            if (bound is { AssemblyName: { } name, Compilation: { } compilation })
            {
                sdks[name] = bound.SdkVersion ?? "";
                if ((access.Supplied.GetValueOrDefault(name) ?? bound.TargetPath) is { } dll && ContractProject.UndeclaredMethod(compilation, dll, ct) is { } undeclared)
                {
                    errors.Add(undeclared);
                }
            }

            foreach (var (id, rule) in bound.Rules)
            {
                if (!rules.TryAdd(id, rule))
                {
                    errors.Add($"{Codes.CatalogInvalid}: The rule ID {id} is assigned in several projects.");
                }

                digests[id] = bound.Digests[id];
            }

            foreach (var code in bound.CodeRules)
            {
                if (!sources.TryAdd(code.Id, code))
                {
                    errors.Add($"{Codes.CatalogInvalid}: The rule ID {code.Id} is assigned more than once.");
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
            errors.Add($"{Codes.CatalogInvalid}: No method in the given projects carries a [Verify] attribute.");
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

        // The same check as for a catalog from a file.
        var loaded = CatalogLoader.Load(EvidenceJson.Write(catalog));
        errors.AddRange(loaded.Errors.Select(e => $"{Codes.CatalogInvalid}: {e}"));
        return new CodeCatalogResult(errors.Count == 0 ? loaded.Catalog : null, contracts, assemblies, sources, errors) { Sdks = sdks };
    }

    private static CatalogRule? Entry(CodeRule code, string profile, Dictionary<string, string> digests, List<string> errors)
    {
        // Without an explicit value the convention <Assembly>.<Method>.obligation applies.
        var method = code.Signature[(code.Signature.IndexOf("::", StringComparison.Ordinal) + 2)..code.Signature.IndexOf('(')];
        var theorem = code.Proof ?? $"{code.Assembly}.{method}.obligation";
        var cut = theorem.LastIndexOf('.');
        if (cut <= 0)
        {
            errors.Add($"{Codes.CatalogInvalid}: Rule {code.Id}: Proof must be a fully qualified Lean name, for example Invoice.Outstanding.obligation.");
            return null;
        }

        var level = EvidenceLevel.Cil;
        if (code.Level is not null && !Enum.TryParse(code.Level, ignoreCase: false, out level))
        {
            errors.Add($"{Codes.CatalogInvalid}: Rule {code.Id}: unknown level '{code.Level}'. Allowed: Cil, CilRefinement.");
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
                errors.Add($"{Codes.CatalogInvalid}: Rule {code.Id}: Statement must be a fully qualified Lean name under Spec.*.");
                return null;
            }

            statement = new CatalogStatement { Kind = "named", Module = code.Statement[..split], Definition = code.Statement };
        }

        return new CatalogRule
        {
            Id = code.Id,
            ContractVersion = code.Version,
            Title = code.Title ?? method,
            Owner = code.Owner ?? "unnamed",
            Target = new CatalogTarget { Assembly = code.Assembly, Signature = code.Signature },
            Profiles = [profile],
            Level = level,
            Statement = statement,
            Proof = new CatalogProof { Module = theorem[..cut], Theorem = theorem, Kind = code.IsContract && code.Examples.Count == 0 ? ProofKind.Automated : ProofKind.Manual },
            Examples = code.Examples,
        };
    }
}
