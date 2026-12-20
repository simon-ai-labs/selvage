using System.Text.Json.Serialization;

namespace Sizzle.Evidence;

/// <summary>Ergebnisstatus einer Pflichtregel (Abschnitt 18 des Umsetzungsplans).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResultStatus>))]
public enum ResultStatus
{
    /// <summary>Genau der verlangte Satz wurde fuer das bezeichnete Artefakt unter freigegebenen Annahmen geprueft.</summary>
    Proven,

    /// <summary>Ein auf der zugehoerigen DLL reproduzierbarer Gegenfall verletzt die Regel.</summary>
    Refuted,

    /// <summary>Beweis offen, Zeitbudget erschoepft oder Analyse im gewaehlten Verfahren unentscheidbar.</summary>
    Unknown,

    /// <summary>Ein benoetigter Typ, Aufruf oder Opcode liegt ausserhalb des freigegebenen Profils.</summary>
    Unsupported,

    /// <summary>Fehlende Ergebnisse, Toolabsturz, uneindeutige Zuordnung, veralteter Nachweis oder ungueltiges Format.</summary>
    Error,
}

/// <summary>Nachgewiesene Ebene. Tests und begrenzte Suche sind Beobachtungen und heben nie eine Ebene an.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EvidenceLevel>))]
public enum EvidenceLevel
{
    None = 0,

    /// <summary>Theorem ueber ein abstraktes Modell.</summary>
    Model = 1,

    /// <summary>Nachweis zum extrahierten CIL-Einstieg.</summary>
    Cil = 2,

    /// <summary>Modellaussage, ueber einen bewiesenen Uebergangssatz mit dem CIL-Einstieg verbunden.</summary>
    CilRefinement = 3,
}

/// <summary>Wie der Nachweis einer Regel entsteht.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProofKind>))]
public enum ProofKind
{
    /// <summary>Standardtaktik aus proofs/Sizzle/Tactics.lean.</summary>
    Automated,

    /// <summary>Von Hand gefuehrter und im Review geprueften Beweis.</summary>
    Manual,
}

/// <summary>Stabile Diagnosekennungen der CLI. Die erste Ziffer ordnet den Status zu.</summary>
public static class Codes
{
    public const string UnsupportedExtraction = "SZ1101";
    public const string Refuted = "SZ2001";
    public const string ExampleViolated = "SZ2002";
    public const string ProofOpen = "SZ3001";
    public const string ProofResourceLimit = "SZ3002";
    public const string MissingResult = "SZ4001";
    public const string SubjectMismatch = "SZ4002";
    public const string CatalogInvalid = "SZ4003";
    public const string ContractMismatch = "SZ4004";
    public const string TargetNotFound = "SZ4005";
    public const string TargetAmbiguous = "SZ4006";
    public const string ReportInvalid = "SZ4007";
    public const string AxiomNotAllowed = "SZ4008";
    public const string ToolchainMismatch = "SZ4009";
    public const string ToolFailure = "SZ4010";
    public const string ProofPolicy = "SZ4011";
    public const string StatementMismatch = "SZ4012";
    public const string LevelInsufficient = "SZ4013";
    public const string WitnessMissing = "SZ4014";
    public const string ContractMissing = "SZ4015";
    public const string ProfileMismatch = "SZ4016";
    public const string EvidenceTampered = "SZ4017";
    public const string Timeout = "SZ3003";
}

/// <summary>Rueckgabecodes der eigenen CLI. Vorrang 4 vor 2 vor 3.</summary>
public static class ExitCodes
{
    public const int Fulfilled = 0;
    public const int Refuted = 2;
    public const int Open = 3;
    public const int TechnicalError = 4;

    public static int From(IEnumerable<ResultStatus> statuses)
    {
        var code = Fulfilled;
        foreach (var status in statuses)
        {
            var next = status switch
            {
                ResultStatus.Proven => Fulfilled,
                ResultStatus.Refuted => Refuted,
                ResultStatus.Unknown or ResultStatus.Unsupported => Open,
                _ => TechnicalError,
            };
            code = Rank(next) > Rank(code) ? next : code;
        }

        return code;

        static int Rank(int c) => c switch { TechnicalError => 3, Refuted => 2, Open => 1, _ => 0 };
    }
}
