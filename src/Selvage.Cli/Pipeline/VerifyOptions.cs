namespace Selvage.Cli.Pipeline;

public sealed record VerifyOptions
{
    /// <summary>Catalog file. Omitted if the required set comes from the source code via <see cref="Projects"/>.</summary>
    public string? CatalogPath { get; init; }

    /// <summary>Projects whose methods declare required rules via <c>[Verify]</c>.</summary>
    public List<string> Projects { get; init; } = [];

    /// <summary>
    /// Captured compiler inputs of a build that has already run (<see cref="CompilationInputs"/>). The project
    /// each file names is bound against exactly these inputs and is not built again.
    /// </summary>
    public List<string> Compilations { get; init; } = [];

    /// <summary><c>text</c> or <c>msbuild</c> (messages in the format <c>File(line,column): error LSxxxx: ...</c>).</summary>
    public string Format { get; init; } = Formats.Text;

    public required string LockPath { get; init; }
    public required string Profile { get; init; }
    public string? ContractsProject { get; init; }

    /// <summary>Target framework with which a multi-targeting contract project is bound.</summary>
    public string? ContractsFramework { get; init; }
    /// <summary>The Lean package with the compiled library: the one named with <c>--proofs</c>, otherwise the one of this machine.</summary>
    public required string ProofRoot { get; init; }

    /// <summary>The proofs are checked against the library of this machine (<see cref="SharedLibrary"/>), and nothing was named with <c>--proofs</c>.</summary>
    public bool Shares { get; init; }

    /// <summary>The library the proofs must rest on: the one this version brings. No option of the command line names another one.</summary>
    public string Library { get; init; } = ProofWorkspace.DefaultLibrary;
    public required string OutDir { get; init; }

    /// <summary>Verified DLLs: assembly name to path.</summary>
    public Dictionary<string, string> Assemblies { get; init; } = new(StringComparer.Ordinal);

    /// <summary>DLLs to be delivered. Empty: the same paths as <see cref="Assemblies"/>, read again at decision time.</summary>
    public Dictionary<string, string> Delivered { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Take proofs that Lean accepted for this user before (<see cref="ProofStore"/>). Only for the optimised form of a build, whose DLL is not delivered, and only while
    /// proofs may be kept at all.
    /// </summary>
    public bool LocalProofs { get; init; }

    /// <summary>The Lake executable that runs Lean in the proof package.</summary>
    public string Lake { get; init; } = Toolchain.Lake;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The name of this run; <see cref="RunId"/> is what stands in the evidence.</summary>
    public string RunName { get; init; } = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The approved required set. Null: the one next to each project of the run, if there is one. If a rule of it is missing in the project, SEL4003 blocks.</summary>
    public string? RequiredPath { get; init; }

    /// <summary>How a message calls the approved set.</summary>
    public string RequiredName => Path.GetFileName(RequiredPath) ?? ApprovedContracts.FileName;
    public bool Probe { get; init; } = true;
    public HashSet<string>? OnlyRules { get; init; }

    /// <summary>Keeps a proof of an earlier run whose evidence still satisfies the release decision for the current inputs and tools (ADR-09).</summary>
    public bool Reuse { get; init; }
    public string? ProofFile { get; init; }

    /// <summary>Have every finished proof checked by a second kernel as well (ADR-11). A release run always does.</summary>
    public bool SecondKernel { get; init; }

    /// <summary>One child process may run the methods of several rules (ADR-53). A release run observes each rule alone.</summary>
    public bool SharesProbes { get; init; } = true;

    /// <summary>The build provides Lean and the library itself. If a proof has to be run and one of them is missing, the run ends with an exit code of <see cref="Preparation"/> and nothing is changed.</summary>
    public bool AsksForLean { get; init; }

    /// <summary>Refuse a proven rule whose contract nobody has approved (<see cref="ApprovedContracts"/>).</summary>
    public bool RequireApproval { get; init; }

    /// <summary>Say what a finished proof tells about the code besides the rule (SEL5001, SEL5002, SEL5003).</summary>
    public bool Hints { get; init; } = true;

    /// <summary>How long the run may search for branches that are never taken, after all its proofs.</summary>
    public TimeSpan HintTime { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Print where the time went at the end of the run. The file with the times is written in any case.</summary>
    public bool Timings { get; init; }

    /// <summary>The configuration in which a project is read or built whose compiler inputs are not in <see cref="Compilations"/>. The DLL decides whether it is optimised (SEL4016), not this name.</summary>
    public string Configuration { get; init; } = Defaults.Configuration;

    /// <summary>
    /// Identifier of this run; recorded in every piece of evidence and in the receipt. It says in which configuration the rules were read, for all but
    /// Release as a hash: the same bytes can be accepted in one and refused in another, and the build delivers with a receipt of its own alone
    /// (_SelvageReceiptPath in Selvage.Build.targets makes the same hash, also with only the letters a to z in upper case: the tables of MSBuild and of this
    /// tool differ for others). No name given with <c>--run</c> contains the character before it.
    /// </summary>
    public string RunId => string.Equals(Configuration, Defaults.Configuration, StringComparison.OrdinalIgnoreCase) ? RunName : RunName + "@" + Hashing.Sha256Hex(string.Concat(Configuration.Select(c => char.IsAsciiLetterLower(c) ? char.ToUpperInvariant(c) : c)));

    /// <summary>Nearest policy allowing warnings for this build only.</summary>
    public string? WarningFile { get; init; }

    /// <summary>A second place for the receipt, in a directory of this run alone. Another run may already have replaced the receipt beside the evidence when the build looks for that of this one.</summary>
    public string? OwnReceipt { get; init; }

    public TextWriter Out { get; init; } = Console.Out;
}
