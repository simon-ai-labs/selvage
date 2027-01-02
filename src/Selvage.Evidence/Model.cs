namespace Selvage.Evidence;

/// <summary>Result status of a required rule (section 18 of the implementation plan).</summary>
[JsonConverter(typeof(EnumNameConverter<ResultStatus>))]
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
[JsonConverter(typeof(EnumNameConverter<EvidenceLevel>))]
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
[JsonConverter(typeof(EnumNameConverter<ProofKind>))]
public enum ProofKind
{
    /// <summary>Standard tactic from proofs/Selvage/Tactics.lean.</summary>
    Automated,

    /// <summary>Proof written by hand and checked in review.</summary>
    Manual,
}

/// <summary>Stable diagnostic codes of the CLI. The first digit maps to the status.</summary>
public static class Codes
{
    public const string UnsupportedExtraction = "SEL1101";
    public const string Refuted = "SEL2001";
    public const string ExampleViolated = "SEL2002";
    public const string CallRefuted = "SEL2003";
    public const string CallOpen = "SEL3003";
    public const string ProofOpen = "SEL3001";
    public const string ProofResourceLimit = "SEL3002";

    /// <summary>The proof of the rule starts from the rule of its class, and a constructor or a method that writes its fields is not proven to keep that.</summary>
    public const string ClassRuleOpen = "SEL3004";
    public const string MissingComponent = "SEL4001";
    public const string MissingResult = "SEL4018";
    public const string SubjectMismatch = "SEL4002";
    public const string RequiredMissing = "SEL4003";
    public const string CatalogInvalid = "SEL4019";
    public const string ContractMismatch = "SEL4004";
    public const string TargetNotFound = "SEL4005";
    public const string TargetAmbiguous = "SEL4006";
    public const string ReportInvalid = "SEL4007";
    public const string AxiomNotAllowed = "SEL4008";
    public const string ToolchainMismatch = "SEL4009";
    public const string ToolFailure = "SEL4010";
    public const string ProofPolicy = "SEL4011";
    public const string StatementMismatch = "SEL4012";
    public const string LevelInsufficient = "SEL4013";
    public const string WitnessMissing = "SEL4014";
    public const string ContractMissing = "SEL4015";
    public const string ProfileMismatch = "SEL4016";
    public const string EvidenceTampered = "SEL4017";
    public const string InvalidArguments = "SEL4022";
    public const string NativeCode = "SEL4025";
    public const string RuntimeDiverges = "SEL4026";
    public const string SourceMismatch = "SEL4027";
    public const string SecondKernel = "SEL4028";
    public const string DefinitionsDiffer = "SEL4033";
    public const string NotApproved = "SEL4034";
    public const string LibraryMismatch = "SEL4029";
    /// <summary>Only the editor and builds without Optimize ask the store.</summary>
    public const string StoreUnusable = "SEL1105";

    /// <summary>selvage.config cannot be read.</summary>
    public const string BuildConfiguration = "SEL4031";

    /// <summary>The service for the verification of edits cannot be used.</summary>
    public const string LiveUnavailable = "SEL4032";

    /// <summary>A signal ended the command before it was done.</summary>
    public const string Stopped = "SEL4035";
    public const string NeverReached = "SEL5001";
    public const string NeverOverflows = "SEL5002";
    public const string ReadTwice = "SEL5003";
    public const string Timeout = "SEL3001";
    public const string EmptyDomain = "SEL1003";
}

/// <summary>Exit codes of Selvage's own CLI. Precedence: 4 before 2 before 3.</summary>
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
            code = ReleaseDecisions.Worse(code, ReleaseDecisions.ExitCode(status));
        }

        return code;
    }
}
