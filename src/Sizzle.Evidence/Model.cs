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
    public const string UnsupportedExtraction = "SIZ1101";
    public const string Refuted = "SIZ2001";
    public const string ExampleViolated = "SIZ2002";
    public const string ProofOpen = "SIZ3001";
    public const string ProofResourceLimit = "SIZ3002";
    public const string MissingComponent = "SIZ4001";
    public const string MissingResult = "SIZ4018";
    public const string SubjectMismatch = "SIZ4002";
    public const string RequiredMissing = "SIZ4003";
    public const string CatalogInvalid = "SIZ4019";
    public const string ContractMismatch = "SIZ4004";
    public const string TargetNotFound = "SIZ4005";
    public const string TargetAmbiguous = "SIZ4006";
    public const string ReportInvalid = "SIZ4007";
    public const string AxiomNotAllowed = "SIZ4008";
    public const string ToolchainMismatch = "SIZ4009";
    public const string ToolFailure = "SIZ4010";
    public const string ProofPolicy = "SIZ4011";
    public const string StatementMismatch = "SIZ4012";
    public const string LevelInsufficient = "SIZ4013";
    public const string WitnessMissing = "SIZ4014";
    public const string ContractMissing = "SIZ4015";
    public const string ProfileMismatch = "SIZ4016";
    public const string EvidenceTampered = "SIZ4017";
    public const string Timeout = "SIZ3001";
    public const string EmptyDomain = "SIZ1003";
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
