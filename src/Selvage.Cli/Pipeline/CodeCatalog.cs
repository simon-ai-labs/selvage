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

    /// <summary>DLLs whose PDB names other sources or options than those read, or that have none although one is needed, each with its code. They refuse the release, but not the run.</summary>
    public IReadOnlyList<string> ForeignAssemblies { get; init; } = [];

    /// <summary>
    /// SHA-256 of the DLL that was compared with the sources, by assembly name. Only these bytes are known to come from them: a later project of the run
    /// or another process can write the file again. A DLL that was not there or could not be read has no entry.
    /// </summary>
    public IReadOnlyDictionary<string, string> Compared { get; init; } = new Dictionary<string, string>();

    /// <summary>For the DLL a project built, by full path, the directory with the DLLs it refers to (<see cref="CompilationInputs.Beside"/>). One that somebody handed over from another place is not here.</summary>
    public IReadOnlyDictionary<string, string> Besides { get; init; } = new Dictionary<string, string>();

    /// <summary>The assemblies that are the optimised form of a build without Optimize (<see cref="OptimisedForm"/>), by name.</summary>
    public IReadOnlySet<string> OptimisedForms { get; init; } = new HashSet<string>();

    /// <summary>The given projects that contribute no rule to a required set, one sentence each. That can be meant, so it is said and decides nothing.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Every project was read without an error, and none has a rule. Whatever could not be read may have one, so this is false then.</summary>
    public bool NoRule { get; init; }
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
        => BuildAsync(projects, profile, Defaults.Configuration, ProjectAccess.Build, ct);

    public static async Task<CodeCatalogResult> BuildAsync(IReadOnlyList<string> projects, string profile, string configuration, ProjectAccess access, CancellationToken ct = default)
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
        var foreign = new List<string>();
        var compared = new Dictionary<string, string>(StringComparer.Ordinal);
        var besides = new Dictionary<string, string>(StringComparer.Ordinal);
        var forms = new HashSet<string>(StringComparer.Ordinal);
        var notes = new List<string>();
        var entries = new List<CatalogRule>();
        var captured = Captured(projects, "--project", access, errors);
        if (errors.Count > 0)
        {
            return new CodeCatalogResult(null, empty, assemblies, sources, errors);
        }

        foreach (var project in projects)
        {
            var bound = access.Snapshot ?? await ContractProject.BindAsync(project, configuration, facts.TargetFramework,
                captured.GetValueOrDefault(Path.GetFullPath(project)), access, ct).ConfigureAwait(false);

            // Read with --project, only marked methods are required, also where none is: a Verify.For would be dropped without a word.
            var problems = bound.Errors.Union(bound.Chains).ToList();
            errors.AddRange(problems);
            if (problems.Count > 0)
            {
                continue;
            }

            if (bound.TargetPath is not null && bound.AssemblyName is not null)
            {
                assemblies[bound.AssemblyName] = bound.TargetPath;
            }

            AddBeside(bound, besides);
            if (bound is { IsOptimisedForm: true, AssemblyName: { } optimised })
            {
                forms.Add(optimised);
            }

            if (bound is { AssemblyName: { } name, Compilation: { } compilation })
            {
                if (!sdks.TryAdd(name, bound.SdkVersion ?? ""))
                {
                    // One DLL stands for a name, so the rules of one project would be proven about the DLL of the other.
                    errors.Add($"{Codes.CatalogInvalid}: Several projects build an assembly with the name '{name}', the last of them is '{project}'. Verify each of them in a run of its own.");
                }

                if (access.Snapshot is null)
                {
                    Compare(name, compilation, bound, access, errors, foreign, compared, ct);
                }
                else
                {
                    compared[name] = Hashing.Sha256File(bound.TargetPath!);
                }
            }

            if (bound.CodeRules.Count == 0)
            {
                notes.Add($"no method in {Path.GetFileName(project)} carries [Verify].");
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
            errors.Add($"{Codes.CatalogInvalid}: No method in the given projects carries a [Verify] attribute, so there is nothing to prove. Write a rule at a method, or take Selvage out of a project that has none.");
            return new CodeCatalogResult(null, contracts, assemblies, sources, errors) { NoRule = true };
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
        return new CodeCatalogResult(errors.Count == 0 ? loaded.Catalog : null, contracts, assemblies, sources, errors) { Sdks = sdks, ForeignAssemblies = foreign, Compared = compared, Besides = besides, OptimisedForms = forms, Notes = notes };
    }

    /// <summary>
    /// The sources behind a catalog from a file: the contract project is read like a project of the derived
    /// required set, but the catalog decides which rules are required and which contract each of them has.
    /// </summary>
    public static async Task<CodeCatalogResult> ForCatalogAsync(Catalog? catalog, string project, string configuration, string? targetFramework, string profile,
        ProjectAccess access, CancellationToken ct = default)
    {
        var errors = new List<string>();
        var captured = Captured([project], "--contracts", access, errors);
        var bound = await ContractProject.BindAsync(project, configuration, targetFramework, captured.GetValueOrDefault(project), access, ct).ConfigureAwait(false);
        errors.AddRange(bound.Errors);
        var foreign = new List<string>();
        var compared = new Dictionary<string, string>(StringComparer.Ordinal);
        if (bound is { Errors.Count: 0, AssemblyName: { } name, Compilation: { } compilation })
        {
            Compare(name, compilation, bound, access, errors, foreign, compared, ct);
        }

        if (catalog is not null)
        {
            if (catalog.Profiles.TryGetValue(profile, out var stated) && KnownProfiles.TryGetValue(profile, out var facts) && stated != facts)
            {
                errors.Add($"{Codes.CatalogInvalid}: The catalog describes the profile '{profile}' as {stated.TargetFramework}/{stated.Configuration}; it is {facts.TargetFramework}/{facts.Configuration}.");
            }

            // The DLL is looked up under the name in the catalog, but compared with the sources of the project that the contract is read from.
            errors.AddRange(catalog.Rules.Select(r => (r.Id, r.Target.Assembly, Contract: bound.Rules.GetValueOrDefault(r.Id)?.Target.Assembly)).Where(r => r.Contract is not null && r.Contract != r.Assembly)
                .Select(r => $"{Codes.CatalogInvalid}: The catalog names the rule {r.Id} for the assembly '{r.Assembly}', but its contract is one of the assembly '{r.Contract}'. Write the catalog again with 'selvage catalog'."));

            // A method marked after the catalog was written would otherwise be released without a word about it, and so would one whose rule the catalog
            // gives to another profile or marks as superseded: this run proves neither. So the question is what the run requires, not what the file contains.
            var required = CatalogLoader.RequiredSet(catalog, profile).Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
            errors.AddRange(bound.CodeRules.Where(r => !required.Contains(r.Id))
                .Select(r => $"{Codes.CatalogInvalid}: The method '{r.Signature}' carries [Verify], but the catalog requires no rule {r.Id} for it in the profile '{profile}'. Write the catalog again with 'selvage catalog'."));

            // A chain is never proven, but one the catalog does not require would not even be mentioned as open.
            errors.AddRange((bound.Errors.Count > 0 ? [] : bound.Rules.Keys).Except(bound.CodeRules.Select(r => r.Id)).Where(id => !required.Contains(id)).Order(StringComparer.Ordinal)
                .Select(id => $"{Codes.CatalogInvalid}: The contract project declares the rule {id} with Verify.For, but the catalog does not require it in the profile '{profile}'. Write it in the method, with [Verify] and Spec.Ensures."));
        }

        // The binder reports an ID that is assigned twice; then the rules are not used.
        var sources = bound.Errors.Count > 0 ? [] : bound.CodeRules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var besides = new Dictionary<string, string>(StringComparer.Ordinal);
        AddBeside(bound, besides);
        return new CodeCatalogResult(catalog, bound, new Dictionary<string, string>(), sources, errors) { ForeignAssemblies = foreign, Compared = compared, Besides = besides, OptimisedForms = bound is { IsOptimisedForm: true, AssemblyName: { } optimised } ? new HashSet<string> { optimised } : new HashSet<string>() };
    }

    private static void AddBeside(BoundContracts bound, Dictionary<string, string> besides)
    {
        if (bound is { TargetPath: { } path, Beside: { } directory })
        {
            besides[Path.GetFullPath(path)] = directory;
        }
    }

    /// <summary>The captured compiler inputs by project. Inputs of a project that <paramref name="option"/> does not name are an error.</summary>
    private static Dictionary<string, CompilationInputs> Captured(IReadOnlyList<string> projects, string option, ProjectAccess access, List<string> errors)
    {
        var captured = new Dictionary<string, CompilationInputs>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in access.Compilations)
        {
            var (inputs, problem) = CompilationInputs.Read(file);
            if (inputs is null || !projects.Any(p => string.Equals(Path.GetFullPath(p), inputs.Project, StringComparison.OrdinalIgnoreCase)) || !captured.TryAdd(inputs.Project, inputs))
            {
                errors.Add($"{Codes.CatalogInvalid}: {problem ?? $"'{file}' describes '{inputs!.Project}', which is not named once with {option}."}");
            }
        }

        return captured;
    }

    /// <summary>
    /// Compares the bound sources with the DLL handed over for the assembly, otherwise with the one the project builds: its methods, and the sources and compiler options its PDB records.
    /// The files are read after the build, so a target of the project or an editor can have changed them in between, and the list of them. Without a PDB, or without the compiler to compare it with, a DLL is refused, except for a check:
    /// that proves nothing and accepts only evidence for this DLL and this contract. The DLL is read once, and the digest of what was read goes to <paramref name="compared"/>.
    /// </summary>
    private static void Compare(string assembly, Microsoft.CodeAnalysis.Compilation compilation, BoundContracts bound, ProjectAccess access,
        List<string> errors, List<string> foreign, Dictionary<string, string> compared, CancellationToken ct)
    {
        if ((access.Supplied.GetValueOrDefault(assembly) ?? bound.TargetPath) is not { } dll || !File.Exists(dll))
        {
            return;
        }

        byte[] image;
        try
        {
            image = File.ReadAllBytes(dll);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreign.Add($"{Codes.SourceMismatch}: The DLL '{dll}' cannot be compared with the project: {e.Message}");
            return;
        }

        compared[assembly] = Hashing.Sha256Hex(image);
        if (ContractProject.UndeclaredMethod(compilation, dll, image, ct) is { } undeclared)
        {
            errors.Add(undeclared);
        }

        // Only the inputs of an earlier build can name a compiler that is not there: MSBuild names the SDK it has just run from.
        var compiler = PdbOrigin.VersionOf(bound.CompilerPath);
        var difference = compiler is null && access.MayBuild
            ? $"the version of the compiler of its .NET SDK cannot be read from '{bound.CompilerPath}', so nothing says whether the DLL was compiled with it. Build the project again"
            : PdbOrigin.Difference(dll, compilation, compiler, bound.CodePage, bound.OwnCompilation, required: access.MayBuild, bytes: image);
        if (difference is not null)
        {
            foreign.Add($"{Codes.SourceMismatch}: The DLL '{dll}' does not come from the project as it was read: {difference}.");
        }
    }

    private static CatalogRule? Entry(CodeRule code, string profile, Dictionary<string, string> digests, List<string> errors)
    {
        // Without an explicit value the convention <Assembly>.<Method>.obligation applies. C# and MSBuild allow names that a catalog does not, such
        // as my-app or Größe. Replacing characters could give two of them one name; the theorem that is generated has one of its own for every rule ID.
        var method = code.Signature[(code.Signature.IndexOf("::", StringComparison.Ordinal) + 2)..code.Signature.IndexOf('(')];
        var named = $"{code.Assembly}.{method}.obligation";
        var theorem = code.Proof ?? (CatalogLoader.IsLeanName(named) ? named : LeanEmitter.HullTheorem(code.Id));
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
