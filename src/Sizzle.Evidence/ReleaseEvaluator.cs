namespace Sizzle.Evidence;

/// <summary>Ein Nachweis samt Originalbericht, wie er aus dem Artefaktverzeichnis gelesen wurde.</summary>
public sealed record EvidenceBundle(JobEvidence Evidence, string? RawReportText, string? Location = null);

/// <summary>Unabhaengig erhobene Sollwerte, gegen die jeder Nachweis geprueft wird.</summary>
public sealed record ReleaseExpectations
{
    /// <summary>Digests der tatsaechlich auszuliefernden DLLs: Assemblyname ohne Endung auf SHA-256.</summary>
    public required IReadOnlyDictionary<string, string> DeliveredAssemblies { get; init; }

    /// <summary>Digests der gebundenen Referenzen (Dateiname auf SHA-256). Leer: Referenzen werden nicht geprueft.</summary>
    public IReadOnlyDictionary<string, string> References { get; init; } = new Dictionary<string, string>();
    public required ToolchainLock Lock { get; init; }

    /// <summary>Digest je Regel der aktuell gebundenen Vertragsdarstellung.</summary>
    public required IReadOnlyDictionary<string, string> ContractDigests { get; init; }

    /// <summary>Digest des Beweisbaums, der freigegeben werden soll. Null: nicht geprueft.</summary>
    public string? ProofTreeSha256 { get; init; }
}

/// <summary>
/// Der Soll-Ist-Abgleich (LS-18, Abschnitt 25). Er fordert jede Regel der Sollmenge und bindet das
/// Urteil an Methodensignatur, Zielprofil, Beweissatz, Werkzeugstand und ausgelieferte Bytes.
/// Reine Funktion: keine Dateien, keine Prozesse, kein Netzwerk.
/// </summary>
public static class ReleaseEvaluator
{
    /// <param name="decodeRaw">Dekodiert einen Originalbericht neu. Null oder Ausnahme bedeutet ungueltiges Format.</param>
    public static ResultDocument Evaluate(
        Catalog catalog,
        string profile,
        ReleaseExpectations expectations,
        IReadOnlyList<EvidenceBundle> bundles,
        Func<string, VerifierFacts?> decodeRaw)
    {
        var problems = new List<string>();
        var results = new List<RuleResult>();
        if (!catalog.Profiles.TryGetValue(profile, out var catalogProfile))
        {
            problems.Add($"Profil '{profile}' ist im Katalog nicht definiert.");
        }

        var required = CatalogLoader.RequiredSet(catalog, profile);
        if (required.Count == 0)
        {
            problems.Add($"Die Sollmenge fuer Profil '{profile}' ist leer. Eine leere Pruefung ist keine Freigabe.");
        }

        var requiredIds = required.Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var stray in bundles.Where(b => b.Evidence.Profile == profile && !requiredIds.Contains(b.Evidence.Rule)))
        {
            problems.Add($"Nachweis fuer {stray.Evidence.Rule} gehoert nicht zur Sollmenge und wird ignoriert.");
        }

        foreach (var (rule, _) in required)
        {
            var matching = bundles.Where(b => b.Evidence.Rule == rule.Id && b.Evidence.Profile == profile).ToList();
            results.Add(matching.Count switch
            {
                0 => Fail(rule, profile, ResultStatus.Error, Codes.MissingResult, "Fuer diese Pflichtregel liegt kein Ergebnis vor."),
                1 => EvaluateRule(catalog, rule, profile, catalogProfile, expectations, matching[0], decodeRaw),
                _ => Fail(rule, profile, ResultStatus.Error, Codes.MissingResult, $"Fuer diese Pflichtregel liegen {matching.Count} Ergebnisse vor; die Zuordnung ist uneindeutig."),
            });
        }

        var exit = ExitCodes.From(results.Select(r => r.Status));
        if (problems.Count > 0 && (required.Count == 0 || catalogProfile is null))
        {
            exit = ExitCodes.TechnicalError;
        }

        return new ResultDocument
        {
            Schema = ResultDocument.SchemaId,
            CatalogVersion = catalog.CatalogVersion,
            Profile = profile,
            ExitCode = exit,
            Released = exit == ExitCodes.Fulfilled && results.Count > 0 && results.All(r => r.Status == ResultStatus.Proven),
            Results = results,
            Problems = problems,
        };
    }

    private static RuleResult EvaluateRule(Catalog catalog, CatalogRule rule, string profile, CatalogProfile? catalogProfile,
        ReleaseExpectations expectations, EvidenceBundle bundle, Func<string, VerifierFacts?> decodeRaw)
    {
        var e = bundle.Evidence;
        RuleResult Error(string code, string reason) => Fail(rule, profile, ResultStatus.Error, code, reason, e, bundle.Location);

        if (e.Schema != JobEvidence.SchemaId)
        {
            return Error(Codes.ReportInvalid, $"Unbekanntes Nachweisschema '{e.Schema}'.");
        }

        if (e.CatalogVersion != catalog.CatalogVersion || e.ContractVersion != rule.ContractVersion)
        {
            return Error(Codes.EvidenceTampered, "Der Nachweis entstand gegen einen anderen Katalogstand oder eine andere Vertragsversion und ist veraltet.");
        }

        // 1. Aussage: der Nachweis muss die im Katalog freigegebene Aussage betreffen.
        if (e.StatementKind != rule.Statement.Kind)
        {
            return Error(Codes.StatementMismatch, "Die Art der Sollaussage weicht vom Katalog ab.");
        }

        if (rule.Statement.Kind == "contract")
        {
            if (!expectations.ContractDigests.TryGetValue(rule.Id, out var current))
            {
                return Error(Codes.ContractMissing, "Das Vertragsprojekt enthaelt diese Regel nicht. Das Loeschen einer Regel ist ein eigener Fehler.");
            }

            if (current != rule.Statement.ContractSha256)
            {
                return Error(Codes.ContractMismatch, "Der Vertrag im Vertragsprojekt weicht von der freigegebenen Fassung im Katalog ab. Jede Aenderung der Aussage braucht eine neue fachliche Freigabe.");
            }

            if (e.ContractSha256 != rule.Statement.ContractSha256)
            {
                return Error(Codes.StatementMismatch, "Der Nachweis wurde fuer eine andere Fassung des Vertrags gefuehrt.");
            }
        }
        else if (e.StatementDefinition != rule.Statement.Definition)
        {
            return Error(Codes.StatementMismatch, "Der Nachweis betrifft eine andere benannte Sollaussage.");
        }

        if (e.ProofModule != rule.Proof.Module || e.ProofTheorem != rule.Proof.Theorem)
        {
            return Error(Codes.StatementMismatch, "Der Nachweis verwendet ein anderes Beweislemma als im Katalog zugeordnet.");
        }

        // 2. Fehler der Pipeline vor dem Pruefwerkzeug (Aufloesung, Extraktion, Politik).
        if (e.Failure is { } failure && failure.Status is ResultStatus.Error or ResultStatus.Unsupported)
        {
            return Fail(rule, profile, failure.Status, failure.Code, failure.Message, e, bundle.Location);
        }

        // 3. Bindung an die ausgelieferten Bytes.
        if (e.Subject is not { } subject)
        {
            return Error(Codes.SubjectMismatch, "Der Nachweis nennt keine Identitaet des geprueften Artefakts.");
        }

        if (subject.Signature != rule.Target.Signature || subject.AssemblyName != rule.Target.Assembly)
        {
            return Error(Codes.SubjectMismatch, "Der Nachweis betrifft eine andere Methode als im Katalog festgelegt.");
        }

        if (!expectations.DeliveredAssemblies.TryGetValue(subject.AssemblyName, out var delivered))
        {
            return Error(Codes.SubjectMismatch, $"Fuer die Assembly {subject.AssemblyName} liegt kein Digest der Auslieferung vor.");
        }

        if (!string.Equals(delivered, subject.AssemblySha256, StringComparison.Ordinal))
        {
            return Error(Codes.SubjectMismatch, "Identitaet der Auslieferungs-DLL weicht ab: der Nachweis gilt fuer andere Bytes.");
        }

        if (catalogProfile is not null && (subject.TargetFramework != catalogProfile.TargetFramework
            || !string.Equals(subject.Configuration, catalogProfile.Configuration, StringComparison.OrdinalIgnoreCase)))
        {
            return Error(Codes.ProfileMismatch, $"Das Artefakt ist {subject.TargetFramework}/{subject.Configuration}, das Profil verlangt {catalogProfile.TargetFramework}/{catalogProfile.Configuration}.");
        }

        foreach (var reference in expectations.References)
        {
            if (!subject.References.TryGetValue(reference.Key, out var bound))
            {
                return Error(Codes.SubjectMismatch, $"Der Digest der gebundenen Referenz {reference.Key} fehlt im Nachweis.");
            }

            if (bound != reference.Value)
            {
                return Error(Codes.SubjectMismatch, $"Die gebundene Referenz {reference.Key} wurde vertauscht.");
            }
        }

        // 4. Werkzeugstand.
        if (e.Tool is not { } tool)
        {
            return Error(Codes.ToolchainMismatch, "Der Nachweis nennt keinen Werkzeugstand.");
        }

        if (tool.LeanCilRevision != expectations.Lock.LeanCil.Revision || tool.LeanToolchain != expectations.Lock.LeanToolchain
            || (expectations.Lock.LeanCil.PackageVersion is { } pinned && pinned != tool.LeanCilVersion))
        {
            return Error(Codes.ToolchainMismatch, "Der Nachweis entstand mit einem anderen als dem festgelegten Werkzeugstand.");
        }

        if (expectations.ProofTreeSha256 is { } tree && tree != e.ProofTreeSha256)
        {
            return Error(Codes.EvidenceTampered, "Der Beweisbaum des Nachweises stimmt nicht mit dem freizugebenden Stand ueberein.");
        }

        // Anwendungsspezifische Beweisdateien sind kein zulaessiger Weg zu einem Nachweis.
        if (e.ApplicationProofFiles is > 0)
        {
            return Error(Codes.ProofPolicy, $"Im Beweisverzeichnis liegen {e.ApplicationProofFiles} anwendungsspezifische Lean-Dateien. Sizzle erzeugt jeden Beweis selbst; handgeschriebene Beweise sind nicht zugelassen.");
        }

        // 5. Beobachtungen auf der DLL: eine bestaetigte Abweichung widerlegt die Regel.
        if (e.Observations?.ExampleConflict is { } conflict)
        {
            return Error(Codes.WitnessMissing, "Fachfall und Vertrag widersprechen sich: " + conflict);
        }

        if (e.Observations?.Counterexample is { } counterexample)
        {
            var code = counterexample.Source == "catalog-example" ? Codes.ExampleViolated : Codes.Refuted;
            var expected = counterexample.Expected is null ? "die Nachbedingung" : "Sollwert " + counterexample.Expected;
            return Fail(rule, profile, ResultStatus.Refuted, code,
                $"Eingabe ({string.Join(", ", counterexample.Args)}): erwartet {expected}, die DLL liefert {counterexample.Actual}.", e, bundle.Location) with { Counterexample = counterexample };
        }

        // 6. Originalbericht: vorhanden, unveraendert, dekodierbar und deckungsgleich mit den normalisierten Feldern.
        if (e.Verifier is not { } normalized || bundle.RawReportText is null || e.RawReportSha256 is null)
        {
            return e.Failure is { } open
                ? Fail(rule, profile, open.Status, open.Code, open.Message, e, bundle.Location)
                : Error(Codes.MissingResult, "Der Originalbericht des Pruefwerkzeugs fehlt.");
        }

        if (Hashing.Sha256Hex(bundle.RawReportText) != e.RawReportSha256)
        {
            return Error(Codes.EvidenceTampered, "Der Originalbericht wurde nach der Pruefung veraendert.");
        }

        VerifierFacts? decoded;
        try
        {
            decoded = decodeRaw(bundle.RawReportText);
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Error(Codes.ReportInvalid, "Ungueltiges Berichtsformat: " + ex.Message);
        }

        if (decoded is null)
        {
            return Error(Codes.ReportInvalid, "Ungueltiges Berichtsformat des Pruefwerkzeugs.");
        }

        if (decoded.Verified != normalized.Verified || decoded.Theorem != normalized.Theorem
            || !decoded.Axioms.SequenceEqual(normalized.Axioms) || decoded.AssemblySha256 != normalized.AssemblySha256)
        {
            return Error(Codes.EvidenceTampered, "Normalisierte Felder und Originalbericht stimmen nicht ueberein.");
        }

        if (!decoded.Verified)
        {
            return decoded.FailureKind switch
            {
                "unsolved-goal" or "elaboration-error" => Open(Codes.ProofOpen, "Beweis offen: " + FirstLine(decoded.FailureMessage)),
                "resource-limit" => Open(Codes.ProofResourceLimit, "Zeit- oder Speicherbudget des Beweises erreicht."),
                "unsupported-extraction" => Fail(rule, profile, ResultStatus.Unsupported, Codes.UnsupportedExtraction, "Die Methode liegt ausserhalb des CIL-Modells: " + FirstLine(decoded.FailureMessage), e, bundle.Location),
                "stale-input" => Error(Codes.SubjectMismatch, "Die Eingaben haben sich waehrend der Pruefung geaendert."),
                _ => Error(Codes.ToolFailure, $"Pruefwerkzeug meldet {decoded.FailureKind ?? "einen Fehler"} in Stufe {decoded.Stage}: " + FirstLine(decoded.FailureMessage)),
            };

            RuleResult Open(string code, string reason) => Fail(rule, profile, ResultStatus.Unknown, code, reason, e, bundle.Location) with
            {
                SourceFile = decoded.FailureFile is null ? null : Path.GetFileName(decoded.FailureFile),
                SourceLine = decoded.FailureLine,
            };
        }

        if (decoded.Theorem != e.HullTheorem || e.HullSha256 is null)
        {
            return Error(Codes.StatementMismatch, "Geprueft wurde nicht der von der Pipeline erzeugte Huellsatz.");
        }

        if (decoded.AssemblySha256 != subject.AssemblySha256)
        {
            return Error(Codes.SubjectMismatch, "Das Pruefwerkzeug hat andere Bytes geprueft als im Auftrag genannt.");
        }

        var forbidden = decoded.Axioms.Where(a => !expectations.Lock.AllowedAxioms.Contains(a, StringComparer.Ordinal)).ToList();
        if (forbidden.Count > 0)
        {
            return Error(Codes.AxiomNotAllowed, "Nicht zugelassene Axiome: " + string.Join(", ", forbidden));
        }

        // 7. Sinnlose Vertraege: mindestens ein zulaessiger Fachfall muss auf der DLL bestaetigt sein.
        if (rule.Proof.Kind == ProofKind.Automated && rule.Examples.Count == 0)
        {
            if (e.Observations is not { InDomain: > 0 })
            {
                return Error(Codes.EmptyDomain, "Unter den geprueften Eingaben erfuellt keine die Vorbedingung. Widersprechen sich die Spec.Requires-Bedingungen, waere die Regel leer wahr.");
            }
        }
        else if (e.Observations is not { ExamplesConfirmed: > 0 })
        {
            return Error(Codes.EmptyDomain, "Kein zulaessiger Eingang wurde bestaetigt. Eine unerfuellbare Vorbedingung besteht die Abnahme nicht.");
        }

        // 8. Ebene. Ein Vertragssatz ueber den extrahierten Einstieg ist Cil; benannte Aussagen tragen die
        //    im Katalog geschuetzte Ebene, weil ihre Definition den Uebergangssatz einschliesst.
        var level = rule.Statement.Kind == "contract" ? EvidenceLevel.Cil : rule.Level;
        if (level < rule.Level)
        {
            return Error(Codes.LevelInsufficient, $"Nachgewiesen ist die Ebene {level}, verlangt ist {rule.Level}.");
        }

        return new RuleResult
        {
            Rule = rule.Id,
            Profile = profile,
            Title = rule.Title,
            Status = ResultStatus.Proven,
            Level = level,
            RequiredLevel = rule.Level,
            Code = "SIZ0000",
            Reason = "Der verlangte Satz ist fuer das bezeichnete Artefakt geprueft.",
            ProofKind = rule.Proof.Kind.ToString(),
            Subject = subject,
            Theorem = decoded.Theorem,
            Statement = decoded.Statement,
            Axioms = decoded.Axioms,
            Binding = decoded.Binding,
            Tool = tool,
            Evidence = bundle.Location,
            DurationMs = e.DurationMs,
            Run = e.Run,
            ContractSha256 = e.ContractSha256,
            ProofSource = e.ProofSource,
            Strategy = e.Strategy,
            StrategySha256 = e.StrategySha256,
            ApplicationProofFiles = e.ApplicationProofFiles,
            OpenGoals = 0,
            KernelReplayed = true,
            GoalMatched = true,
            FreshProof = e.FreshProof,
        };
    }

    private static RuleResult Fail(CatalogRule rule, string profile, ResultStatus status, string code, string reason, JobEvidence? e = null, string? location = null)
        => new()
        {
            Rule = rule.Id,
            Profile = profile,
            Title = rule.Title,
            Status = status,
            Level = EvidenceLevel.None,
            RequiredLevel = rule.Level,
            Code = code,
            Reason = reason,
            ProofKind = rule.Proof.Kind.ToString(),
            Subject = e?.Subject,
            Tool = e?.Tool,
            Evidence = location,
            DurationMs = e?.DurationMs ?? 0,
            Run = e?.Run,
            ContractSha256 = e?.ContractSha256,
            ProofSource = e?.ProofSource,
            Strategy = e?.Strategy,
            StrategySha256 = e?.StrategySha256,
            ApplicationProofFiles = e?.ApplicationProofFiles,
            OpenGoals = status == ResultStatus.Unknown ? 1 : null,
            FreshProof = e?.FreshProof,
        };

    private static string FirstLine(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "keine Meldung";
        }

        var line = message.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 240 ? line[..240] + "..." : line;
    }
}
