using System.Text.Json.Serialization;

namespace Sizzle.Evidence;

/// <summary>Result status of a required rule (section 18 of the implementation plan).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResultStatus>))]
public enum ResultStatus
{
    /// <summary>Exactly the required theorem was checked for the named artifact under approved assumptions.</summary>
    Proven,

    /// <summary>A counterexample reproducible on the corresponding DLL violates the rule.</summary>
    Refuted,

    /// <summary>Proof open, time budget exhausted or analysis undecidable in the chosen strategy.</summary>
    Unknown,

    /// <summary>A required type, call or opcode lies outside the approved profile.</summary>
    Unsupported,

    /// <summary>Missing results, tool crash, ambiguous assignment, stale evidence or invalid format.</summary>
    Error,
}

/// <summary>Proven level. Tests and bounded search are observations and never raise a level.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EvidenceLevel>))]
public enum EvidenceLevel
{
    None = 0,

    /// <summary>Theorem about an abstract model.</summary>
    Model = 1,

    /// <summary>Evidence for the extracted CIL entry point.</summary>
    Cil = 2,

    /// <summary>Model statement, connected to the CIL entry point by a proven refinement theorem.</summary>
    CilRefinement = 3,
}

/// <summary>How the evidence for a rule is produced.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProofKind>))]
public enum ProofKind
{
    /// <summary>Standard tactic from proofs/Sizzle/Tactics.lean.</summary>
    Automated,

    /// <summary>Proof written by hand and checked in review.</summary>
    Manual,
}

/// <summary>Stable diagnostic codes of the CLI. The first digit maps to the status.</summary>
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
    public const string InvalidArguments = "SIZ4021";
    public const string Timeout = "SIZ3001";
    public const string EmptyDomain = "SIZ1003";
}

/// <summary>Exit codes of Sizzle's own CLI. Precedence: 4 before 2 before 3.</summary>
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
