namespace Selvage.Cli.Pipeline;

/// <summary>Loads what every phase of a run rests on: the catalog, the contracts, the toolchain lock and the approved rules.</summary>
public static class InputLoader
{
    private static readonly string[] This = ["this"];

    /// <param name="mayBuild">False for a decision about an existing delivery: then no project is built.</param>
    /// <param name="library">Whether the proof directory is looked at now. A run looks at it only when it has to prove something, or to say how a changed contract relates to the approved one.</param>
    /// <param name="needsProofs">False for <c>approve</c>, which proves no rule and works without the proof directory. The approved rules are not compared either: it records them.</param>
    internal static async Task<(Inputs? Inputs, List<string> Errors, int? Missing)> LoadAsync(VerifyOptions o, bool mayBuild, bool needsProofs, bool library, CancellationToken ct)
    {
        var errors = new List<string>();
        var supplied = new Dictionary<string, string>(o.Assemblies, StringComparer.Ordinal);
        var before = supplied.Values.Concat(o.Delivered.Values).Distinct().Where(File.Exists).ToDictionary(p => p, p => RunFiles.Use(p, Hashing.Sha256File));
        var access = new ProjectAccess(mayBuild, supplied.Concat(o.Delivered.Where(d => !supplied.ContainsKey(d.Key))).ToDictionary(), o.Compilations);
        var (catalog, code) = await ReadRulesAsync(o, access, errors, ct).ConfigureAwait(false);
        foreach (var (path, digest) in before.Where(b => !File.Exists(b.Key) || RunFiles.Use(b.Key, Hashing.Sha256File) != b.Value))
        {
            errors.Add($"{Codes.SubjectMismatch}: The supplied DLL '{path}' (SHA-256 {digest[..12]}) was changed while the project was read. Build first, then supply the DLL.");
        }

        var approvals = needsProofs ? ApprovedContracts.Files(o.RequiredPath, o.ContractsProject is null ? o.Projects : [o.ContractsProject]) : [];
        errors.AddRange(approvals.Where(f => !File.Exists(f)).Select(f => $"{Codes.CatalogInvalid}: The required set '{f}' was not found."));

        var libraryErrors = new Lazy<List<string>>(() => ReadLibrary(o, needsProofs).Errors);
        if (library)
        {
            errors.AddRange(libraryErrors.Value);
        }

        var read = await ToolchainLockFile.ReadAsync(o.LockPath, ct).ConfigureAwait(false);
        var toolLock = read.Lock;
        List<string> lockErrors = (toolLock is null ? read.Message : LockProblem(toolLock)) is { } unusable ? [unusable]
            : mayBuild && needsProofs ? [.. RefusedSdks(o, toolLock!, catalog, code)] : [];
        int? missing = null;
        ToolchainLock? ToCompareWith()
        {
            if (lockErrors.Count > 0 || (o.AsksForLean && (missing = Preparation.Missing(o, toolLock!)) is not null))
            {
                return null;
            }

            if (!library && !libraryErrors.IsValueCreated)
            {
                errors.AddRange(libraryErrors.Value);
            }

            return libraryErrors.Value.Count == 0 ? toolLock : null;
        }

        var (approved, approvedSha256) = await ReadApprovedAsync(o, approvals, (catalog, code), ToCompareWith, errors, ct).ConfigureAwait(false);
        errors.AddRange(lockErrors.Select(p => $"{Codes.ToolchainMismatch}: {p}"));

        var contracts = new BoundContracts(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), [], "");
        if (code is not null)
        {
            contracts = code.Contracts;
        }
        else if (catalog is not null && CatalogLoader.RequiredSet(catalog, o.Profile).Any(r => r.Rule.Statement.Kind == "contract"))
        {
            errors.Add($"{Codes.CatalogInvalid}: The catalog contains contract rules, and a proof is generated from their source code; --contracts <project> is required.");
        }

        return errors.Count == 0 && catalog is not null && toolLock is not null
            ? (new Inputs(catalog, toolLock, contracts) { Sources = code?.Sources ?? new Dictionary<string, CodeRule>(), DeclaredAssemblies = supplied, Sdks = code?.Sdks ?? new Dictionary<string, string>(), ForeignAssemblies = code?.ForeignAssemblies ?? [], Compared = code?.Compared ?? new Dictionary<string, string>(), Besides = code?.Besides ?? new Dictionary<string, string>(), OptimisedForms = code?.OptimisedForms ?? new HashSet<string>(), LockDigest = read.Digest, Approved = approved, ApprovedSha256 = approvedSha256 }, errors, missing)
            : (null, errors, missing);
    }

    /// <summary>The required rules, from the source code or from a catalog.</summary>
    private static async Task<(Catalog? Catalog, CodeCatalogResult? Code)> ReadRulesAsync(VerifyOptions o, ProjectAccess access, List<string> errors, CancellationToken ct)
    {
        Catalog? catalog = null;
        CodeCatalogResult? code = null;
        if (o.Projects.Count > 0)
        {
            // Required set from the source code: every method with [Verify] is a required rule.
            code = await CodeCatalog.BuildAsync(o.Projects, o.Profile, o.Configuration, access, ct).ConfigureAwait(false);
            errors.AddRange(code.Errors);
            catalog = code.Catalog;
            foreach (var note in code.Notes)
            {
                o.Out.WriteLine("Selvage: " + note);
            }

            foreach (var (name, path) in code.Assemblies)
            {
                o.Assemblies.TryAdd(name, path);
            }
        }
        else if (o.CatalogPath is null)
        {
            errors.Add($"{Codes.CatalogInvalid}: --project <project> or --catalog <file> is missing.");
        }
        else if (!File.Exists(o.CatalogPath))
        {
            errors.Add($"{Codes.CatalogInvalid}: The catalog '{o.CatalogPath}' was not found.");
        }
        else
        {
            var loaded = CatalogLoader.Load(await RunFiles.ReadAsync(o.CatalogPath, ct).ConfigureAwait(false));
            errors.AddRange(loaded.Errors.Select(e => $"{Codes.CatalogInvalid}: {e}"));
            catalog = loaded.Catalog;
            if (o.ContractsProject is not null)
            {
                // The catalog names the rules; their source code comes from the contract project.
                code = await CodeCatalog.ForCatalogAsync(catalog, Path.GetFullPath(o.ContractsProject), o.Configuration, o.ContractsFramework, o.Profile, access, ct).ConfigureAwait(false);
                errors.AddRange(code.Errors);
            }
        }

        return (catalog, code);
    }

    /// <summary>
    /// The sources of the library in the proof directory, and why no proof can rest on it. The digest comes first: a change after it, before or after
    /// the comparison, is noticed when the library is built. A tool from a checkout cannot compare the library; there only the source rule looks at its sources.
    /// </summary>
    /// <param name="provided">The library of this machine was just compared. Before that nothing is said about it: it may be missing, and the run compiles it.</param>
    internal static (string Sources, List<string> Errors) ReadLibrary(VerifyOptions o, bool needsProofs, bool provided = false)
    {
        if (o.Shares && !provided)
        {
            return ("", []);
        }

        if (!Directory.Exists(o.ProofRoot))
        {
            return ("", !needsProofs ? [] : [File.Exists(o.ProofRoot)
                ? $"{Codes.ToolFailure}: --proofs names the file '{o.ProofRoot}', not a directory. Name the directory that 'selvage init' created."
                : $"{Codes.ToolFailure}: The proof directory '{o.ProofRoot}' was not found. Create it with 'selvage init --proofs \"{o.ProofRoot}\" --name <Assembly>'; a build with Selvage.Build creates the one of its project when it has to prove a rule."]);
        }

        var (about, unreadable) = ProofDirectory.AskProofs<(string Sources, string? Foreign, IReadOnlyList<PolicyViolation> Forbidden)>(o.ProofRoot, root => (
            needsProofs ? ProofDirectory.LibrarySources(root) : "",
            ProofWorkspace.LibraryProblem(root, o.Library, VerifyPipeline.ToolVersion, mayLack: !needsProofs),
            ProofPolicy.Check(root)));
        return unreadable is not null ? ("", [$"{Codes.ToolFailure}: {unreadable}"])
            : (about.Sources, [.. about.Foreign is null ? Array.Empty<string>() : [$"{Codes.LibraryMismatch}: {about.Foreign}"], .. about.Forbidden.Select(v => $"{Codes.ProofPolicy}: {v.File}:{v.Line}: {v.Message}")]);
    }

    /// <summary>
    /// The approved required set: a required rule that disappeared is noticed, even if the code builds, and so is a contract that is no longer the approved one.
    /// </summary>
    /// <param name="toolLock">Asked only when a contract changed. Null if Lean cannot be asked how two contracts relate.</param>
    private static async Task<(RequiredSet? Approved, List<string> Sha256)> ReadApprovedAsync(VerifyOptions o, IEnumerable<string> approvals, (Catalog? Catalog, CodeCatalogResult? Code) rules, Func<ToolchainLock?> toolLock, List<string> errors, CancellationToken ct)
    {
        var (catalog, code) = rules;
        RequiredSet? approved = null;
        var approvedSha256 = new List<string>();

        foreach (var file in approvals.Where(File.Exists))
        {
            var bytes = await RunFiles.UseAsync(file, path => File.ReadAllBytesAsync(path, ct)).ConfigureAwait(false);
            using var text = new StreamReader(new MemoryStream(bytes, writable: false));
            var (required, problem) = ApprovedContracts.Read(await text.ReadToEndAsync(ct).ConfigureAwait(false), file, o.Profile);
            if (required is null)
            {
                errors.Add(problem!);
                continue;
            }

            approved = required with { Rules = [.. approved?.Rules ?? [], .. required.Rules] };
            approvedSha256.Add(Hashing.Sha256Hex(bytes));
            if (catalog is not null)
            {
                // Without a catalog the project could not be read; that error says more than every rule as missing.
                // The signature names the method completely; the ID is only a short name for people and files.
                var present = CatalogLoader.RequiredSet(catalog, o.Profile).Select(r => r.Rule.Target.Signature).ToHashSet(StringComparer.Ordinal);
                foreach (var rule in required.Rules.Where(r => !present.Contains(r.Signature)))
                {
                    errors.Add($"{Codes.RequiredMissing}: The required rule {rule.Title ?? rule.Id} ({rule.Signature}) from {o.RequiredName} is no longer marked in the project. If [Verify] was removed or the signature changed, the required set must be approved again.");
                }

                if (code is not null)
                {
                    errors.AddRange(await ApprovedContracts.CompareAsync(required, code, o.RequiredName, (before, now, source) => VerdictAsync(o, toolLock(), before, now, source, ct)).ConfigureAwait(false));
                    if (required.Schema == RequiredSet.LegacySchemaId)
                    {
                        o.Out.WriteLine($"Selvage: {o.RequiredName} has the old schema and protects only the presence of the rules, not their contracts. Record them with 'selvage approve', see the quickstart.");
                    }
                }
            }
        }

        return (approved, approvedSha256);
    }

    /// <summary>How a changed contract relates to the approved one. Without the pinned Lean only a search answers.</summary>
    internal static async Task<string> VerdictAsync(VerifyOptions o, ToolchainLock? toolLock, RequiredRule approved, IrRule current, CodeRule? source, CancellationToken ct)
    {
        LeanRunner? lean = null;
        if (toolLock is not null)
        {
            Toolchain.UseLean(toolLock.LeanToolchain);
            // The answer decides about a message only, so nothing is compiled for it.
            var usable = !o.Shares || (Directory.Exists(o.ProofRoot) && SharedLibrary.Difference(o.ProofRoot, o.Library) is null);
            var runner = new LeanRunner(o.Lake, o.Timeout);
            if (usable && (await runner.ToolchainAsync(o.ProofRoot, ct).ConfigureAwait(false)).Value == toolLock.LeanToolchain
                && (o.Shares || (await runner.BuildLibraryAsync(o.ProofRoot, ct).ConfigureAwait(false)).Value))
            {
                lean = runner;
            }
        }

        var names = (current.Target.IsInstance ? This : []).Concat(source?.ParameterNames ?? current.Target.Declared.Select((_, i) => $"argument {i + 1}")).ToList();
        return await ContractComparison.VerdictAsync(approved, current, names, lean, o.ProofRoot,
            Path.Combine(EvidenceStore.ProfileDirectory(o), JobFile.ComparisonDirectory), toolLock?.AllowedAxioms ?? [], ct).ConfigureAwait(false);
    }

    /// <summary>What makes a toolchain lock unusable for this version of Selvage, the same for setup, doctor, verify and check.</summary>
    public static string? LockProblem(ToolchainLock toolLock)
        => toolLock.Schema != ToolchainLock.SchemaId ? $"Unknown schema of the toolchain lock '{toolLock.Schema}'."
            : toolLock.VerifyReportSchema != LeanRunner.ReportSchema ? $"The toolchain lock demands reports in the schema '{toolLock.VerifyReportSchema}'; this version writes {LeanRunner.ReportSchema}."
            : !toolLock.VerifierSdk.Accepts(toolLock.VerifierSdk.Version) ? $"The toolchain lock pins no readable .NET SDK version: '{toolLock.VerifierSdk.Version}'."
            : null;

    /// <summary>
    /// Why the SDK of a build is refused, null if the lock admits it. Setup and verify ask before Lean is fetched or started;
    /// the decision asks again for every rule, about the SDK its evidence names.
    /// </summary>
    public static string? SdkProblem(ToolchainLock toolLock, string sdk)
        => toolLock.VerifierSdk.Accepts(sdk) ? null
            : $"This build runs with the .NET SDK {(sdk.Length > 0 ? sdk : "(not recorded)")}; the toolchain lock admits {toolLock.VerifierSdk.Version} (rollForward {toolLock.VerifierSdk.RollForward}). {SdkAdvice(toolLock)}";

    /// <summary>How a build gets an SDK that the lock admits. The values mean the same in the lock and in global.json.</summary>
    public static string SdkAdvice(ToolchainLock toolLock)
        => "Install such an SDK if there is none, and select it with a global.json: "
            + $$"""{ "sdk": { "version": "{{toolLock.VerifierSdk.Version}}", "rollForward": "{{toolLock.VerifierSdk.RollForward}}" } }.""";

    /// <summary>
    /// Every SDK that the evidence of this run would name and the lock does not admit, each once. A check does not ask: it proves nothing,
    /// and its evidence names the SDK it was produced with.
    /// </summary>
    private static IEnumerable<string> RefusedSdks(VerifyOptions o, ToolchainLock toolLock, Catalog? catalog, CodeCatalogResult? code)
        => catalog is null || code is null ? []
            : CatalogLoader.RequiredSet(catalog, o.Profile).Where(r => o.OnlyRules is null || o.OnlyRules.Contains(r.Rule.Id))
                .Select(r => Sdk(code.Sdks, code.Contracts, r.Rule.Target.Assembly)).OfType<string>().Distinct(StringComparer.Ordinal)
                .Select(sdk => SdkProblem(toolLock, sdk)).OfType<string>();

    /// <summary>The .NET SDK that supplied the compiler inputs of an assembly.</summary>
    internal static string? Sdk(IReadOnlyDictionary<string, string> sdks, BoundContracts contracts, string assembly)
        => sdks.GetValueOrDefault(assembly) ?? contracts.SdkVersion;

    internal static Inputs WithIndex(VerifyOptions o, Inputs inputs, string path, bool reuse)
    {
        var root = ProofWorkspace.Brings(o.Library) ? o.Library : o.ProofRoot;
        var (library, problem) = ProofDirectory.AskProofs(root, ProofContext.LibraryDigest);
        if (library is null)
        {
            o.Out.WriteLine($"Selvage: warning SEL1103: Cannot compare the proof library. {problem}");
            return inputs;
        }

        var context = new ProofContext(VerifyPipeline.ToolVersion, inputs.Lock.LeanToolchain, library, inputs.LockDigest);
        return inputs with { Index = new ProofIndex(path, context, o.Out, reuse, o.Projects.Count == 0 ? inputs.Catalog.CatalogVersion : null) };
    }
}
