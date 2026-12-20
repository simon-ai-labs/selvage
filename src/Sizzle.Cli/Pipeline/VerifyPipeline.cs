using System.Diagnostics;
using System.Reflection;
using Sizzle.Backend.LeanCil;
using Sizzle.Cli.Identity;
using Sizzle.Evidence;
using Sizzle.Frontend.Emit;
using Sizzle.Frontend.Ir;
using Sizzle.Reporting;

namespace Sizzle.Cli.Pipeline;

public sealed record VerifyOptions
{
    /// <summary>Katalogdatei. Entfaellt, wenn die Sollmenge mit <see cref="Projects"/> aus dem Quelltext kommt.</summary>
    public string? CatalogPath { get; init; }

    /// <summary>Projekte, deren Methoden per <c>[Rule]</c> Pflichtregeln erklaeren.</summary>
    public List<string> Projects { get; init; } = [];

    /// <summary><c>text</c> oder <c>msbuild</c> (Meldungen im Format <c>Datei(Zeile,Spalte): error LSxxxx: ...</c>).</summary>
    public string Format { get; init; } = "text";

    /// <summary>Offene Beweise (Unknown, Unsupported) nur warnen. Widerlegte Regeln und Fehler bleiben Fehler.</summary>
    public bool Unproved { get; init; }

    /// <summary>Vor der Pruefung die Editor-Module der Methoden auffrischen und fehlende Beweisdateien anlegen.</summary>
    public bool Editor { get; init; }

    /// <summary>Mit <see cref="Editor"/>: fuer Regeln ohne Beweisdatei ein Geruest zum Schreiben von Hand anlegen.</summary>
    public bool Scaffold { get; init; }
    public required string LockPath { get; init; }
    public required string Profile { get; init; }
    public string? ContractsProject { get; init; }

    /// <summary>Zielframework, mit dem ein mehrfach zielendes Vertragsprojekt gebunden wird.</summary>
    public string? ContractsFramework { get; init; }
    public required string ProofRoot { get; init; }
    public required string OutDir { get; init; }

    /// <summary>Gepruefte DLLs: Assemblyname auf Pfad.</summary>
    public Dictionary<string, string> Assemblies { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Auszuliefernde DLLs. Leer: dieselben Pfade wie <see cref="Assemblies"/>, bei der Entscheidung neu gelesen.</summary>
    public Dictionary<string, string> Delivered { get; init; } = new(StringComparer.Ordinal);
    public string LeanCil { get; init; } = Environment.GetEnvironmentVariable("SIZZLE_LEANCIL") ?? "leancil";
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(60);
    public bool Fresh { get; init; }
    public bool Probe { get; init; } = true;
    public HashSet<string>? OnlyRules { get; init; }
    public string ContractsConfiguration { get; init; } = "Release";
    public TextWriter Out { get; init; } = Console.Out;
}

/// <summary>
/// Die Pruefkette (LS-18 bis LS-28): Katalog laden, Vertraege binden, je Pflichtregel die DLL
/// identifizieren, extrahieren, den Huellsatz erzeugen, Fachfaelle ausfuehren, den Satz pruefen
/// lassen und den Nachweis ablegen. Die Freigabeentscheidung faellt danach getrennt in
/// <see cref="DecideAsync(VerifyOptions, CancellationToken)"/> und liest alle Nachweise neu von der Platte.
/// </summary>
public static class VerifyPipeline
{
    public static string ToolVersion { get; } =
        typeof(VerifyPipeline).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public static string ProfileDirectory(VerifyOptions o) => Path.Combine(o.OutDir, o.Profile);

    /// <summary>Nur die Editor-Module auffrischen; prueft nichts und entscheidet nichts.</summary>
    public static async Task<int> EditorAsync(VerifyOptions o, CancellationToken ct = default)
    {
        var (inputs, errors) = await LoadAsync(o, ct).ConfigureAwait(false);
        if (inputs is null)
        {
            foreach (var error in errors)
            {
                o.Out.WriteLine("Fehler: " + error);
            }

            return ExitCodes.TechnicalError;
        }

        var problems = await EditorWorkspace.RefreshAsync(o, inputs.Catalog, inputs.Contracts, new LeanCilClient(o.LeanCil, o.Timeout), ct).ConfigureAwait(false);
        return problems == 0 ? 0 : ExitCodes.TechnicalError;
    }

    private static bool LibraryCacheIsEmpty()
    {
        var cache = Environment.GetEnvironmentVariable("LEANCIL_CACHE_DIR") is { Length: > 0 } set
            ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LeanCIL", "libraries");
        return !Directory.Exists(cache) || !Directory.EnumerateDirectories(cache).Any();
    }

    public static string ProofTreeDigest(string proofRoot)
        => Hashing.TreeSha256(proofRoot, ProofPolicy.IsProofSource);

    public static VerifierFacts ToFacts(VerifyReport report) => new()
    {
        Verified = report.Verified,
        Stage = report.Stage,
        Theorem = report.Theorem,
        Statement = report.Statement,
        Axioms = report.Axioms.ToList(),
        AssemblySha256 = report.AssemblySha256,
        Entry = report.Entry,
        FailureKind = report.FailureKind,
        FailureMessage = report.FailureMessage,
        FailureFile = report.FailureFile,
        FailureLine = report.FailureLine,
        Binding = report.Binding.Select(b => new BindingFact(b.Id, b.Status)).ToList(),
    };

    public static VerifierFacts? DecodeRaw(string raw) => ToFacts(LeanCilClient.DecodeVerifyReport(raw));

    private sealed record Inputs(Catalog Catalog, ToolchainLock Lock, BoundContracts Contracts)
    {
        public IReadOnlyDictionary<string, CodeRule> Sources { get; init; } = new Dictionary<string, CodeRule>();
    }

    private static async Task<(Inputs? Inputs, List<string> Errors)> LoadAsync(VerifyOptions o, CancellationToken ct)
    {
        var errors = new List<string>();
        Catalog? catalog = null;
        ToolchainLock? toolLock = null;
        CodeCatalogResult? code = null;
        if (o.Projects.Count > 0)
        {
            // Sollmenge aus dem Quelltext: jede Methode mit [Rule] ist eine Pflichtregel.
            code = await CodeCatalog.BuildAsync(o.Projects, o.Profile, ct).ConfigureAwait(false);
            errors.AddRange(code.Errors);
            catalog = code.Catalog;
            foreach (var (name, path) in code.Assemblies)
            {
                o.Assemblies.TryAdd(name, path);
            }
        }
        else if (o.CatalogPath is null)
        {
            errors.Add($"{Codes.CatalogInvalid}: Es fehlt --project <Projekt> oder --catalog <Datei>.");
        }
        else if (!File.Exists(o.CatalogPath))
        {
            errors.Add($"{Codes.CatalogInvalid}: Der Katalog '{o.CatalogPath}' wurde nicht gefunden.");
        }
        else
        {
            var loaded = CatalogLoader.Load(await File.ReadAllTextAsync(o.CatalogPath, ct).ConfigureAwait(false));
            errors.AddRange(loaded.Errors.Select(e => $"{Codes.CatalogInvalid}: {e}"));
            catalog = loaded.Catalog;
        }

        try
        {
            toolLock = EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(o.LockPath, ct).ConfigureAwait(false));
            if (toolLock.Schema != ToolchainLock.SchemaId)
            {
                errors.Add($"{Codes.ToolchainMismatch}: Unbekanntes Schema der Werkzeugfestlegung '{toolLock.Schema}'.");
            }
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            errors.Add($"{Codes.ToolchainMismatch}: Die Werkzeugfestlegung '{o.LockPath}' ist nicht lesbar: {e.Message}");
        }

        var contracts = new BoundContracts(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), [], "");
        if (code is not null)
        {
            contracts = code.Contracts;
        }
        else if (o.ContractsProject is not null)
        {
            contracts = await ContractProject.BindAsync(Path.GetFullPath(o.ContractsProject), o.ContractsConfiguration, o.ContractsFramework, ct).ConfigureAwait(false);
            errors.AddRange(contracts.Errors);
        }
        else if (catalog is not null && CatalogLoader.RequiredSet(catalog, o.Profile).Any(r => r.Rule.Statement.Kind == "contract"))
        {
            errors.Add("Der Katalog enthaelt Vertragsregeln; --contracts <Projekt> ist erforderlich.");
        }

        return errors.Count == 0 && catalog is not null && toolLock is not null
            ? (new Inputs(catalog, toolLock, contracts) { Sources = code?.Sources ?? new Dictionary<string, CodeRule>() }, errors)
            : (null, errors);
    }

    public static async Task<int> RunAsync(VerifyOptions o, CancellationToken ct = default)
    {
        var (inputs, errors) = await LoadAsync(o, ct).ConfigureAwait(false);
        if (inputs is null)
        {
            foreach (var error in errors)
            {
                o.Out.WriteLine("Fehler: " + error);
            }

            return ExitCodes.TechnicalError;
        }

        var directory = ProfileDirectory(o);
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "contract.ir.json"), inputs.Contracts.IrJson, ct).ConfigureAwait(false);
        if (o.Projects.Count > 0)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "catalog.generated.json"), EvidenceJson.Write(inputs.Catalog), ct).ConfigureAwait(false);
        }

        // Erster Lauf auf diesem Rechner: LeanCIL baut einmalig seine gepruefte Bibliothek. Das
        // dauert laenger als jede einzelne Pruefung und darf nicht am Zeitlimit der Regel scheitern.
        if (LibraryCacheIsEmpty() && o.Timeout < TimeSpan.FromHours(2))
        {
            o.Out.WriteLine("Sizzle: erster Lauf auf diesem Rechner. LeanCIL baut einmalig seine gepruefte Bibliothek (rund 1,2 GB, je nach Rechner 10 bis 40 Minuten); spaetere Laeufe benutzen sie.");
            o = o with { Timeout = TimeSpan.FromHours(2) };
        }

        var client = new LeanCilClient(o.LeanCil, o.Timeout);
        var version = await client.VersionAsync(ct).ConfigureAwait(false);
        var tool = version.Value is null ? null : new ToolIdentity
        {
            LeanCilVersion = version.Value.Version,
            LeanCilRevision = version.Value.Revision,
            LeanToolchain = version.Value.LeanToolchain,
            SizzleVersion = ToolVersion,
        };
        if (o.Editor)
        {
            await EditorWorkspace.RefreshAsync(o, inputs.Catalog, inputs.Contracts, client, ct).ConfigureAwait(false);
        }

        var policy = ProofPolicy.Check(o.ProofRoot);
        var proofTree = ProofTreeDigest(o.ProofRoot);
        var inspected = new Dictionary<string, AssemblyFacts>(StringComparer.Ordinal);

        // Nachweise von Regeln, die es im Quelltext nicht mehr gibt (umbenannt, entfernt), raeumt der
        // Lauf selbst weg. Nur bei aus dem Projekt abgeleiteter Sollmenge: dort kann ein Entfernen
        // keine Pflichtregel verstecken, die ein geschuetzter Katalog verlangt.
        if (o.Projects.Count > 0 && Directory.Exists(directory))
        {
            var current = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var stale in Directory.EnumerateDirectories(directory).Where(d => !current.Contains(Path.GetFileName(d)) && File.Exists(Path.Combine(d, "evidence.json"))))
            {
                Directory.Delete(stale, recursive: true);
            }
        }

        foreach (var (rule, profile) in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile))
        {
            if (o.OnlyRules is not null && !o.OnlyRules.Contains(rule.Id))
            {
                continue;
            }

            var watch = Stopwatch.StartNew();
            var jobDirectory = Path.Combine(directory, rule.Id);
            if (Directory.Exists(jobDirectory))
            {
                Directory.Delete(jobDirectory, recursive: true);
            }

            Directory.CreateDirectory(jobDirectory);
            if (o.Format != "msbuild")
            {
                o.Out.WriteLine($"[{rule.Id}] {rule.Title}");
            }

            var evidence = await RunJobAsync(o, inputs, rule, profile, client, version, tool, policy, proofTree, inspected, jobDirectory, ct).ConfigureAwait(false);
            evidence = evidence with { DurationMs = watch.ElapsedMilliseconds };
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, "evidence.json"), EvidenceJson.Write(evidence), ct).ConfigureAwait(false);
            if (evidence.Subject is not null)
            {
                await File.WriteAllTextAsync(Path.Combine(jobDirectory, "subject.json"), EvidenceJson.Write(evidence.Subject), ct).ConfigureAwait(false);
            }
        }

        return await DecideAsync(o, inputs, ct).ConfigureAwait(false);
    }

    private static async Task<JobEvidence> RunJobAsync(VerifyOptions o, Inputs inputs, CatalogRule rule, string profile, LeanCilClient client,
        ToolCall<LeanCilVersion> version, ToolIdentity? tool, IReadOnlyList<PolicyViolation> policy, string proofTree,
        Dictionary<string, AssemblyFacts> inspected, string jobDirectory, CancellationToken ct)
    {
        var isContract = rule.Statement.Kind == "contract";
        inputs.Contracts.Rules.TryGetValue(rule.Id, out var bound);
        var evidence = new JobEvidence
        {
            Schema = JobEvidence.SchemaId,
            Rule = rule.Id,
            Profile = profile,
            ContractVersion = rule.ContractVersion,
            CatalogVersion = inputs.Catalog.CatalogVersion,
            StatementKind = rule.Statement.Kind,
            ContractSha256 = isContract && bound is not null ? inputs.Contracts.Digests[rule.Id] : null,
            StatementDefinition = isContract ? null : rule.Statement.Definition,
            ProofModule = rule.Proof.Module,
            ProofTheorem = rule.Proof.Theorem,
            ProofTreeSha256 = proofTree,
            Tool = tool,
        };
        JobEvidence Fail(ResultStatus status, string code, string message) => evidence with { Failure = new PipelineFailure(status, code, message) };

        if (isContract && bound is null)
        {
            return Fail(ResultStatus.Error, Codes.ContractMissing, "Das Vertragsprojekt enthaelt diese Regel nicht.");
        }

        if (isContract && bound!.Target.Signature != rule.Target.Signature)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"Der Vertrag zielt auf '{bound.Target.Signature}', der Katalog verlangt '{rule.Target.Signature}'.");
        }

        if (!o.Assemblies.TryGetValue(rule.Target.Assembly, out var assemblyPath) || !File.Exists(assemblyPath))
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"Fuer die Assembly '{rule.Target.Assembly}' wurde keine gebaute DLL angegeben oder gefunden.");
        }

        if (!inspected.TryGetValue(assemblyPath, out var facts))
        {
            try
            {
                facts = AssemblyInspector.Inspect(assemblyPath);
            }
            catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
            {
                return Fail(ResultStatus.Error, Codes.TargetNotFound, $"'{assemblyPath}' ist keine lesbare .NET-Assembly: {e.Message}");
            }

            inspected[assemblyPath] = facts;
        }

        if (facts.Name != rule.Target.Assembly)
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, $"Die Datei '{assemblyPath}' ist die Assembly '{facts.Name}', verlangt ist '{rule.Target.Assembly}'.");
        }

        var resolution = AssemblyInspector.Resolve(facts, rule.Target.Signature);
        if (resolution.Subject is null)
        {
            return Fail(resolution.Code == Codes.UnsupportedExtraction ? ResultStatus.Unsupported : ResultStatus.Error, resolution.Code!, resolution.Message!);
        }

        evidence = evidence with { Subject = resolution.Subject };
        // Nur Verstoesse in Dateien, die der Beweis dieser Regel importiert, betreffen diese Regel.
        var violations = ProofPolicy.Relevant(policy, o.ProofRoot, [rule.Proof.Module, rule.Statement.Module]);
        if (violations.Count > 0)
        {
            var first = violations[0];
            var where = $"{first.File}:{first.Line}";
            // Ein offenes sorry ist ein unfertiger Beweis, kein Angriff: die Regel ist nicht bewiesen.
            return violations.All(v => v.Message.Contains("'sorry'", StringComparison.Ordinal))
                ? Fail(ResultStatus.Unknown, Codes.ProofOpen, $"Beweis offen: sorry in {where}.")
                : Fail(ResultStatus.Error, Codes.ProofPolicy, $"{where}: {first.Message}" + (violations.Count > 1 ? $" (und {violations.Count - 1} weitere)" : ""));
        }

        if (tool is null)
        {
            return Fail(ResultStatus.Error, Codes.ToolFailure, version.Diagnostic);
        }

        // Extraktion der Methode aus genau diesen Bytes.
        var extraction = Path.Combine(jobDirectory, "extraction");
        var extracted = await client.ExtractAsync(assemblyPath, rule.Target.Signature, extraction, ct).ConfigureAwait(false);
        if (extracted.Value is null)
        {
            return extracted.Outcome switch
            {
                ToolOutcome.TimedOut => Fail(ResultStatus.Unknown, Codes.Timeout, extracted.Diagnostic),
                ToolOutcome.Failed when extracted.Diagnostic.Contains("nsupported", StringComparison.Ordinal)
                    => Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, extracted.Diagnostic),
                ToolOutcome.InvalidReport => Fail(ResultStatus.Error, Codes.ReportInvalid, extracted.Diagnostic),
                _ => Fail(ResultStatus.Error, Codes.ToolFailure, extracted.Diagnostic),
            };
        }

        if (extracted.Value.AssemblySha256 != facts.Sha256 || extracted.Value.Entry != rule.Target.Signature)
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, "Die Extraktion nennt andere Bytes oder einen anderen Einstieg als der Auftrag.");
        }

        // Huellsatz: der Solltyp entsteht aus Vertragsdaten oder aus der geschuetzten Katalogdefinition.
        // Liegt zu einer Vertragsregel kein Beweis im Projekt, erzeugt Sizzle ihn selbst.
        var proofFile = Path.Combine(o.ProofRoot, Path.Combine(rule.Proof.Module.Split('.')) + ".lean");
        string? automatic = null;
        var preamble = "";
        if (isContract && !File.Exists(proofFile))
        {
            inputs.Sources.TryGetValue(rule.Id, out var source);
            automatic = source?.AutoProof;
            preamble = source?.AutoProofPreamble ?? "";
            if (automatic is null)
            {
                return Fail(ResultStatus.Unknown, Codes.ProofOpen,
                    "Beweis offen: die Automatik deckt diese Methode noch nicht ab (" + (source?.AutoProofReason ?? "kein Quelltext zur Regel") + ").");
            }
        }

        var hull = automatic is not null
            ? LeanEmitter.AutoHull(bound!, automatic, preamble)
            : isContract
            ? LeanEmitter.ContractHull(bound!, rule.Proof.Module, rule.Proof.Theorem)
            : LeanEmitter.NamedHull(rule.Id, rule.Statement.Module!, rule.Statement.Definition!, rule.Proof.Module, rule.Proof.Theorem);
        var generated = Path.Combine(o.ProofRoot, LeanEmitter.GeneratedNamespace);
        Directory.CreateDirectory(generated);
        var hullPath = Path.Combine(generated, rule.Id + ".lean");
        await File.WriteAllTextAsync(hullPath, hull, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(jobDirectory, "hull.lean"), hull, ct).ConfigureAwait(false);
        evidence = evidence with { HullTheorem = LeanEmitter.HullTheorem(rule.Id), HullSha256 = Hashing.Sha256Hex(hull) };

        // Fachfaelle und Grenzwerte auf der DLL.
        if (o.Probe)
        {
            var (parameters, returns, declaringType, method) = ParseSignature(rule.Target.Signature);
            if (parameters is null)
            {
                return Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Die Signatur enthaelt Typen ausserhalb des freigegebenen Profils (bool, int, long).");
            }

            var candidates = bound is not null
                ? Prober.Candidates(bound, rule.Examples)
                : rule.Examples.Where(e => e.Args.Count == parameters.Count).Select(e => (IReadOnlyList<string>)e.Args).ToList();
            var (outcomes, probeError) = await Prober.ExecuteAsync(assemblyPath, declaringType, method, parameters, candidates, jobDirectory, o.ProbeTimeout, ct).ConfigureAwait(false);
            if (outcomes is null)
            {
                return evidence with { Observations = new Observations { ProbeError = probeError }, Failure = new PipelineFailure(ResultStatus.Error, Codes.ToolFailure, probeError!) };
            }

            var observations = Prober.Judge(bound, parameters, returns, rule.Examples, candidates, outcomes);
            evidence = evidence with { Observations = observations };
            if (observations.Counterexample is not null || observations.ExampleConflict is not null)
            {
                // Eine widerlegte Regel braucht keinen Beweisversuch.
                return evidence;
            }
        }

        var verified = await client.VerifyAsync(extraction, hullPath, o.ProofRoot, LeanEmitter.HullTheorem(rule.Id), o.Fresh, null, ct).ConfigureAwait(false);
        if (verified.Process is { Started: true, TimedOut: false } process && process.StandardOutput.Length > 0)
        {
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, "verify.raw.json"), process.StandardOutput, ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, "verify.stderr.txt"),
                string.Join('\n', process.StandardError.Split('\n').Where(l => !l.StartsWith("PROGRESS", StringComparison.Ordinal))), ct).ConfigureAwait(false);
            evidence = evidence with { RawReport = "verify.raw.json", RawReportSha256 = Hashing.Sha256Hex(process.StandardOutput) };
        }

        if (verified.Value is null)
        {
            return verified.Outcome switch
            {
                ToolOutcome.TimedOut => evidence with { Failure = new PipelineFailure(ResultStatus.Unknown, Codes.Timeout, verified.Diagnostic) },
                ToolOutcome.InvalidReport => evidence with { Failure = new PipelineFailure(ResultStatus.Error, Codes.ReportInvalid, verified.Diagnostic) },
                _ => evidence with { Failure = new PipelineFailure(ResultStatus.Error, Codes.ToolFailure, verified.Diagnostic) },
            };
        }

        return evidence with
        {
            Verifier = ToFacts(verified.Value),
            CacheKey = Hashing.CacheKey(new Dictionary<string, string>
            {
                ["assembly"] = facts.Sha256,
                ["signature"] = rule.Target.Signature,
                ["hull"] = evidence.HullSha256!,
                ["proofs"] = proofTree,
                ["leancil"] = tool.LeanCilRevision + "/" + tool.LeanCilVersion,
                ["lean"] = tool.LeanToolchain,
                ["sizzle"] = tool.SizzleVersion,
                ["profile"] = profile,
            }),
        };
    }

    /// <summary>
    /// Die Freigabeentscheidung. Liest Nachweise neu, erhebt die Digests der Auslieferung selbst
    /// und uebergibt alles an den reinen <see cref="ReleaseEvaluator"/>.
    /// </summary>
    public static async Task<int> DecideAsync(VerifyOptions o, CancellationToken ct = default)
    {
        var (inputs, errors) = await LoadAsync(o, ct).ConfigureAwait(false);
        if (inputs is null)
        {
            foreach (var error in errors)
            {
                o.Out.WriteLine("Fehler: " + error);
            }

            return ExitCodes.TechnicalError;
        }

        return await DecideAsync(o, inputs, ct).ConfigureAwait(false);
    }

    private static async Task<int> DecideAsync(VerifyOptions o, Inputs inputs, CancellationToken ct)
    {
        var directory = ProfileDirectory(o);
        var bundles = new List<EvidenceBundle>();
        var problems = new List<string>();
        if (Directory.Exists(directory))
        {
            foreach (var jobDirectory in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
            {
                var file = Path.Combine(jobDirectory, "evidence.json");
                if (!File.Exists(file))
                {
                    continue;
                }

                try
                {
                    var evidence = EvidenceJson.Read<JobEvidence>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
                    string? raw = null;
                    if (evidence.RawReport is { } name && name == Path.GetFileName(name) && File.Exists(Path.Combine(jobDirectory, name)))
                    {
                        raw = await File.ReadAllTextAsync(Path.Combine(jobDirectory, name), ct).ConfigureAwait(false);
                    }

                    bundles.Add(new EvidenceBundle(evidence, raw, Path.GetRelativePath(o.OutDir, jobDirectory).Replace('\\', '/')));
                }
                catch (System.Text.Json.JsonException e)
                {
                    problems.Add($"{Codes.ReportInvalid}: {Path.GetFileName(jobDirectory)}/evidence.json ist ungueltig: {e.Message}");
                }
            }
        }

        var delivered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, path) in o.Delivered.Count > 0 ? o.Delivered : o.Assemblies)
        {
            if (File.Exists(path))
            {
                delivered[name] = Hashing.Sha256File(path);
            }
            else
            {
                problems.Add($"{Codes.SubjectMismatch}: Die Auslieferungs-DLL '{path}' wurde nicht gefunden.");
            }
        }

        var expectations = new ReleaseExpectations
        {
            DeliveredAssemblies = delivered,
            Lock = inputs.Lock,
            ContractDigests = inputs.Contracts.Digests,
            ProofTreeSha256 = ProofTreeDigest(o.ProofRoot),
        };
        var result = ReleaseEvaluator.Evaluate(inputs.Catalog, o.Profile, expectations, bundles, DecodeRaw);
        result.Problems.AddRange(problems);
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), EvidenceJson.Write(result), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "report.md"), Reports.Markdown(result), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "report.sarif"), Reports.Sarif(result, ToolVersion), ct).ConfigureAwait(false);
        if (o.Format == "msbuild")
        {
            WriteBuildDiagnostics(o, inputs, result);
        }
        else
        {
            o.Out.Write(Reports.Console(result));
        }

        // --unproved: offene Beweise brechen den Build nicht. result.json bleibt unveraendert "nicht freigegeben".
        return o.Unproved && result.ExitCode == ExitCodes.Open ? 0 : result.ExitCode;
    }

    /// <summary>
    /// Meldungen im MSBuild-Format, damit Editor und Build sie an der Methode anzeigen. Bewiesene
    /// Regeln erzeugen keine Zeile.
    /// </summary>
    private static void WriteBuildDiagnostics(VerifyOptions o, Inputs inputs, ResultDocument result)
    {
        foreach (var r in result.Results)
        {
            if (r.Status == ResultStatus.Proven)
            {
                continue;
            }

            var open = r.Status is ResultStatus.Unknown or ResultStatus.Unsupported;
            var severity = open && o.Unproved ? "warning" : "error";
            var origin = inputs.Sources.TryGetValue(r.Rule, out var source) && source.File.Length > 0
                ? $"{source.File}({source.Line},{source.Column})"
                : "Sizzle";
            var reason = r.Reason.ReplaceLineEndings(" ");
            // Bei [Verify] ist die Kennung intern; der Entwickler kennt die Methode.
            var subject = source is { IsContract: true, Examples.Count: 0, Title: not null } ? $"Methode {source.Title}" : $"Regel {r.Rule}";
            o.Out.WriteLine($"{origin}: {severity} {r.Code}: {subject} ist {Label(r.Status)}. {reason}");
        }

        foreach (var problem in result.Problems)
        {
            o.Out.WriteLine($"Sizzle: error {Codes.ToolFailure}: {problem.ReplaceLineEndings(" ")}");
        }
    }

    private static string Label(ResultStatus status) => status switch
    {
        ResultStatus.Refuted => "widerlegt",
        ResultStatus.Unknown => "nicht bewiesen",
        ResultStatus.Unsupported => "nicht unterstuetzt",
        ResultStatus.Error => "nicht pruefbar",
        _ => status.ToString(),
    };

    /// <summary>Zerlegt eine kanonische Signatur des freigegebenen Profils.</summary>
    public static (IReadOnlyList<IrType>? Parameters, IrType Returns, string DeclaringType, string Method) ParseSignature(string signature)
    {
        var space = signature.IndexOf(' ');
        var separator = signature.IndexOf("::", StringComparison.Ordinal);
        var open = signature.IndexOf('(');
        if (space < 0 || separator < space || open < separator || !signature.EndsWith(')'))
        {
            return (null, IrType.Bool, "", "");
        }

        static IrType? Map(string name) => name switch
        {
            "System.Boolean" => IrType.Bool,
            "System.Int32" => IrType.Int32,
            "System.Int64" => IrType.Int64,
            _ => null,
        };
        var returns = Map(signature[..space]);
        var inner = signature[(open + 1)..^1];
        var parameters = inner.Length == 0 ? [] : inner.Split(',').Select(Map).ToList();
        if (returns is null || parameters.Any(p => p is null))
        {
            return (null, IrType.Bool, "", "");
        }

        return (parameters.Select(p => p!.Value).ToList(), returns.Value, signature[(space + 1)..separator], signature[(separator + 2)..open]);
    }
}
