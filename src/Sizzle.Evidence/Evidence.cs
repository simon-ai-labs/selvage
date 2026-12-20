using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sizzle.Evidence;

/// <summary>
/// Normalisierte Felder eines Pruefauftrags (evidence.json). Der Originalbericht des
/// Pruefwerkzeugs liegt getrennt daneben; <see cref="RawReportSha256"/> bindet beide.
/// </summary>
public sealed record JobEvidence
{
    public const string SchemaId = "sizzle.evidence/1";

    [JsonRequired] public string Schema { get; init; } = "";
    [JsonRequired] public string Rule { get; init; } = "";
    [JsonRequired] public string Profile { get; init; } = "";
    [JsonRequired] public int ContractVersion { get; init; }
    [JsonRequired] public string CatalogVersion { get; init; } = "";

    /// <summary>Die geprueften Bytes. Fehlt, wenn die Zielmethode nicht aufgeloest werden konnte.</summary>
    public SubjectIdentity? Subject { get; init; }
    [JsonRequired] public string StatementKind { get; init; } = "";
    public string? ContractSha256 { get; init; }
    public string? StatementDefinition { get; init; }

    /// <summary>Der von der Pipeline erzeugte Huellsatz und sein Digest.</summary>
    public string? HullTheorem { get; init; }
    public string? HullSha256 { get; init; }
    [JsonRequired] public string ProofModule { get; init; } = "";
    [JsonRequired] public string ProofTheorem { get; init; } = "";

    /// <summary>Digest des Beweisbaums, mit dem geprueft wurde.</summary>
    public string? ProofTreeSha256 { get; init; }
    public ToolIdentity? Tool { get; init; }
    public VerifierFacts? Verifier { get; init; }
    public string? RawReportSha256 { get; init; }

    /// <summary>Dateiname des Originalberichts relativ zu evidence.json.</summary>
    public string? RawReport { get; init; }
    public Observations? Observations { get; init; }

    /// <summary>Fehler der Pipeline vor oder ausserhalb des Pruefwerkzeugs.</summary>
    public PipelineFailure? Failure { get; init; }
    public long DurationMs { get; init; }
    public string? CacheKey { get; init; }

    /// <summary>Herkunft des Beweises. <c>SizzleGenerated</c>: vom SDK erzeugt, nicht von Hand geschrieben.</summary>
    public string? ProofSource { get; init; }

    /// <summary>Name und gebundene Version des gewaehlten allgemeinen Beweisverfahrens.</summary>
    public string? Strategy { get; init; }
    public string? StrategySha256 { get; init; }

    /// <summary>Anzahl anwendungsspezifischer Lean-Dateien im Beweisverzeichnis. Muss null sein.</summary>
    public int? ApplicationProofFiles { get; init; }

    /// <summary>Der Beweis wurde in diesem Lauf neu geprueft, nicht aus einem Cache uebernommen.</summary>
    public bool? FreshProof { get; init; }

    /// <summary>Kennung des Laufs.</summary>
    public string? Run { get; init; }
}

/// <summary>Aus dem Originalbericht dekodierte Tatsachen. Nie von Hand gesetzt.</summary>
public sealed record VerifierFacts
{
    [JsonRequired] public bool Verified { get; init; }
    public string? Stage { get; init; }
    [JsonRequired] public string Theorem { get; init; } = "";
    public string? Statement { get; init; }
    public List<string> Axioms { get; init; } = [];
    public string? AssemblySha256 { get; init; }
    public string? Entry { get; init; }
    public string? FailureKind { get; init; }
    public string? FailureMessage { get; init; }
    public string? FailureFile { get; init; }
    public int? FailureLine { get; init; }
    public List<BindingFact> Binding { get; init; } = [];
}

public sealed record BindingFact(string Id, string Status);

public sealed record PipelineFailure(ResultStatus Status, string Code, string Message);

/// <summary>
/// Beobachtungen aus konkreten Ausfuehrungen auf der identifizierten DLL (LS-24). Sie koennen
/// eine Regel widerlegen, aber nie beweisen.
/// </summary>
public sealed record Observations
{
    public int CandidatesTried { get; init; }
    public int InDomain { get; init; }
    public int ExamplesConfirmed { get; init; }
    public Counterexample? Counterexample { get; init; }

    /// <summary>Katalogbeispiel, das der Vertrag selbst nicht erfuellt: Fachfall und Regel widersprechen sich.</summary>
    public string? ExampleConflict { get; init; }
    public string? ProbeError { get; init; }
}

public sealed record Counterexample
{
    [JsonRequired] public List<string> Args { get; init; } = [];

    /// <summary>Sollwert aus der separaten Referenz, falls vorhanden.</summary>
    public string? Expected { get; init; }

    /// <summary>Tatsaechliches Verhalten: Rueckgabewert oder Ausnahmetyp.</summary>
    [JsonRequired] public string Actual { get; init; } = "";
    [JsonRequired] public string Source { get; init; } = "";
}

/// <summary>Ergebnis einer Pflichtregel in einem Profil.</summary>
public sealed record RuleResult
{
    [JsonRequired] public string Rule { get; init; } = "";
    [JsonRequired] public string Profile { get; init; } = "";
    [JsonRequired] public ResultStatus Status { get; init; }

    /// <summary>Tatsaechlich nachgewiesene Ebene.</summary>
    [JsonRequired] public EvidenceLevel Level { get; init; }
    [JsonRequired] public EvidenceLevel RequiredLevel { get; init; }
    [JsonRequired] public string Code { get; init; } = "";
    [JsonRequired] public string Reason { get; init; } = "";
    public string? Title { get; init; }
    public string? ProofKind { get; init; }
    public SubjectIdentity? Subject { get; init; }
    public string? Theorem { get; init; }
    public string? Statement { get; init; }
    public List<string> Axioms { get; init; } = [];
    public List<BindingFact> Binding { get; init; } = [];
    public Counterexample? Counterexample { get; init; }
    public ToolIdentity? Tool { get; init; }
    public string? Evidence { get; init; }
    public string? SourceFile { get; init; }
    public int? SourceLine { get; init; }
    public string? Rerun { get; init; }
    public long DurationMs { get; init; }

    // Schema 2: Nachweis, dass der Beweis automatisch entstanden ist.
    public string? Run { get; init; }
    public string? ContractSha256 { get; init; }
    public string? ProofSource { get; init; }
    public string? Strategy { get; init; }
    public string? StrategySha256 { get; init; }
    public int? ApplicationProofFiles { get; init; }
    public int? OpenGoals { get; init; }
    public bool? KernelReplayed { get; init; }
    public bool? GoalMatched { get; init; }
    public bool? FreshProof { get; init; }
}

/// <summary>Der eigene Freigabebericht (result.json). Unabhaengig von den Formaten von LeanCIL.</summary>
public sealed record ResultDocument
{
    public const string SchemaId = "sizzle.result/2";

    [JsonRequired] public string Schema { get; init; } = "";
    public int SchemaVersion { get; init; } = 2;
    public string? Run { get; init; }
    [JsonRequired] public string CatalogVersion { get; init; } = "";
    [JsonRequired] public string Profile { get; init; } = "";
    [JsonRequired] public int ExitCode { get; init; }
    [JsonRequired] public bool Released { get; init; }
    [JsonRequired] public List<RuleResult> Results { get; init; } = [];
    public List<string> Problems { get; init; } = [];
}

public static class EvidenceJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options) + "\n";

    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Leeres Dokument.");
}
