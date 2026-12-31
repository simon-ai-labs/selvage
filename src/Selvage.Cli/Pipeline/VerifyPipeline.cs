using System.Runtime.InteropServices;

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
    public required string ProofRoot { get; init; }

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

    /// <summary>Say what a finished proof tells about the code besides the rule (SEL5001, SEL5002, SEL5003).</summary>
    public bool Hints { get; init; } = true;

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

/// <summary>
/// The verification chain (LS-18 to LS-28): load the catalog, bind the contracts, and for each
/// required rule identify the DLL, extract, generate the hull theorem, run the examples, have the
/// theorem checked and store the evidence. The release decision is then made separately in
/// <see cref="DecideAsync(VerifyOptions, CancellationToken)"/> and reads all evidence again from disk.
/// </summary>
public static partial class VerifyPipeline
{
    public static string ToolVersion { get; } =
        typeof(VerifyPipeline).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>Written by a run after which every rule is proven, with the evidence of this run: run, profile, and per assembly name and digest. The build target demands it, and so does a delivery.</summary>
    public const string ReceiptFile = "verified.txt";

    /// <summary>Held open by the run that writes to the directory.</summary>
    private const string LockFile = ".lock";

    /// <summary>Stands in the receipt behind the run and before the digest of a file with approved rules that the run compared.</summary>
    public const string ApprovedMark = "approved";

    public static string ProfileDirectory(VerifyOptions o) => Path.Combine(o.OutDir, o.Profile);

    /// <summary>A name that is one directory entry on every system and cannot lead out of its directory.</summary>
    public static bool IsSimpleName(string name)
        => name.Length is > 0 and <= 100 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            && char.IsAsciiLetterOrDigit(name[0]) && char.IsAsciiLetterOrDigit(name[^1]);

    /// <summary>
    /// The profile names a directory in which results of earlier runs are deleted. It is therefore checked
    /// before the first change to a file.
    /// </summary>
    private static bool RejectProfile(VerifyOptions o)
    {
        var problem = !IsSimpleName(o.Profile)
            ? $"{Codes.CatalogInvalid}: The profile '{o.Profile}' is not a valid name; letters, digits, '.', '_' and '-' are allowed."
            : o.Projects.Count > 0 ? CodeCatalog.UnknownProfile(o.Profile) : null;
        if (problem is not null)
        {
            WriteLoadErrors(o, [problem]);
        }

        return problem is not null;
    }

    /// <summary>
    /// Lean files in the proof directory that belong neither to the bundled library nor to the
    /// proofs generated by Selvage. Each of them would be a handwritten proof.
    /// </summary>
    public static int ApplicationProofFiles(string proofRoot)
    {
        if (!Directory.Exists(proofRoot))
        {
            return 0;
        }

        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Selvage", LeanEmitter.GeneratedNamespace, ".lake" };
        var count = Directory.EnumerateFiles(proofRoot, "*.lean", SearchOption.TopDirectoryOnly).Count(f => !string.Equals(Path.GetFileName(f), "Selvage.lean", StringComparison.OrdinalIgnoreCase));
        foreach (var directory in Directory.EnumerateDirectories(proofRoot))
        {
            if (!own.Contains(Path.GetFileName(directory)))
            {
                count += Directory.EnumerateFiles(directory, "*.lean", SearchOption.AllDirectories).Count();
            }
        }

        return count;
    }

    /// <summary>
    /// Asked by the build before it fetches Lean or compiles its library, with the arguments of the verification: whether that would end at once because no project has a rule.
    /// It reads the rules as the verification does, and brings forward this one error alone. Whatever else is wrong, the verification says.
    /// </summary>
    public static async Task<int> AnyRuleAsync(VerifyOptions o, CancellationToken ct = default)
    {
        if (o.Projects.Count == 0)
        {
            return 0;
        }

        var code = await CodeCatalog.BuildAsync(o.Projects, o.Profile, o.Configuration, new ProjectAccess(true, o.Assemblies, o.Compilations), ct).ConfigureAwait(false);
        if (!code.NoRule)
        {
            return 0;
        }

        WriteLoadErrors(o, code.Errors);
        return ExitCodes.TechnicalError;
    }

    /// <summary>Record the rules of the project as the approved required set (selvage.required.json).</summary>
    public static async Task<int> ApproveAsync(VerifyOptions o, CancellationToken ct = default)
    {
        var path = o.RequiredPath ?? throw new UsageException("approve needs --required <file>.");
        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        var (inputs, errors) = await LoadAsync(o, mayBuild: true, needsProofs: false, ct).ConfigureAwait(false);
        if (inputs is null)
        {
            WriteLoadErrors(o, errors);
            return ExitCodes.TechnicalError;
        }

        var rules = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule)
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .Select(r => new RequiredRule
            {
                Id = r.Id,
                Signature = r.Target.Signature,
                Title = r.Title,
                ContractSha256 = inputs.Contracts.Rules.TryGetValue(r.Id, out var rule) ? ApprovedContracts.Digest(rule) : null,
                Contract = rule is null ? null : JsonElement.Parse(ApprovedContracts.Text(rule)),
                Clauses = inputs.Sources.TryGetValue(r.Id, out var source) ? source.Clauses : [],
            }).ToList();
        if (File.Exists(path))
        {
            // Approving again is a decision about the change, so the change is shown.
            var (previous, problem) = ApprovedContracts.Read(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), path, o.Profile);
            foreach (var change in previous is null ? [] : await ApprovedContracts.ChangesAsync(previous, rules, (before, now) => VerdictAsync(o, inputs.Lock, before,
                inputs.Contracts.Rules[now.Id], inputs.Sources.GetValueOrDefault(now.Id), ct)).ConfigureAwait(false))
            {
                o.Out.WriteLine("Selvage: newly approved: " + change);
            }

            if (problem is not null)
            {
                o.Out.WriteLine("Selvage: what changed is not known, because the earlier approval cannot be used: " + problem);
            }
        }

        await File.WriteAllTextAsync(path, EvidenceJson.Write(new RequiredSet { Schema = RequiredSet.SchemaId, Profile = o.Profile, Rules = rules }), ct).ConfigureAwait(false);
        o.Out.WriteLine($"Selvage: {rules.Count} required rules recorded in {path}.");
        return 0;
    }

    /// <summary>
    /// Release run: two separate, fresh runs over all rules in their own working directories.
    /// Both must prove every rule and establish the same statement about the same DLL.
    /// </summary>
    public static async Task<int> AcceptAsync(VerifyOptions o, CancellationToken ct = default)
    {
        if (o.OnlyRules is not null)
        {
            throw new UsageException("accept checks every required rule; --rule is only allowed with verify.");
        }

        if (o.Reuse || o.LocalProofs || o.ProofFile is not null)
        {
            throw new UsageException("accept proves every rule from scratch; --reuse, --refresh and --local-proofs are only allowed with verify.");
        }

        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        // Nothing of an earlier release run may count for this one, not even if this one ends early.
        var runs = Enumerable.Range(1, 2).Select(i => o with
        {
            OutDir = Path.Combine(o.OutDir, "run-" + i),
            RunName = o.RunName + "-" + i,
            Reuse = false,
            SecondKernel = true,
            Assemblies = new Dictionary<string, string>(o.Assemblies, StringComparer.Ordinal),
        }).ToList();
        File.Delete(Path.Combine(Directory.CreateDirectory(o.OutDir).FullName, "acceptance.json"));
        foreach (var run in runs)
        {
            DeleteDecision(run);
            foreach (var job in JobFile.Directories(ProfileDirectory(run)))
            {
                JobFile.Delete(job);
            }
        }

        var documents = new List<ResultDocument?>();
        var worst = 0;
        for (var i = 1; i <= 2; i++)
        {
            var run = runs[i - 1];
            o.Out.WriteLine($"Selvage: release run {i} of 2 ({run.RunId})");
            worst = Math.Max(worst, await RunAsync(run, ct).ConfigureAwait(false));
            var file = Path.Combine(ProfileDirectory(run), "result.json");
            documents.Add(File.Exists(file) ? EvidenceJson.Read<ResultDocument>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)) : null);
        }

        var differences = new List<string>();
        if (documents[0] is { } first && documents[1] is { } second)
        {
            var other = second.Results.ToDictionary(r => r.Rule, StringComparer.Ordinal);
            foreach (var r in first.Results)
            {
                if (!other.TryGetValue(r.Rule, out var twin))
                {
                    differences.Add($"{r.Rule}: missing in the second run");
                    continue;
                }

                if (r.Status != ResultStatus.Proven || twin.Status != ResultStatus.Proven)
                {
                    differences.Add($"{r.Rule}: {r.Status} and {twin.Status}");
                }
                else if (r.Statement != twin.Statement || r.ContractSha256 != twin.ContractSha256 || r.Subject?.AssemblySha256 != twin.Subject?.AssemblySha256)
                {
                    differences.Add($"{r.Rule}: the runs do not establish the same statement about the same DLL");
                }
                else if (r.Run != runs[0].RunId || twin.Run != runs[1].RunId)
                {
                    differences.Add($"{r.Rule}: the evidence does not come from these two runs");
                }
                else if (!RunDecisions.IsFreshlyGenerated(r.ProofSource == "SelvageGenerated", r.FreshProof, r.ApplicationProofFiles)
                    || !RunDecisions.IsFreshlyGenerated(twin.ProofSource == "SelvageGenerated", twin.FreshProof, twin.ApplicationProofFiles))
                {
                    differences.Add($"{r.Rule}: no fresh, automatically generated proof in both runs");
                }
            }

            differences.AddRange(second.Results.Where(r => first.Results.All(x => x.Rule != r.Rule)).Select(r => $"{r.Rule}: missing in the first run"));
        }
        else
        {
            differences.Add("at least one run did not write a result");
        }

        var code = RunDecisions.AcceptanceCode(worst, differences.Count);
        var accepted = code == ExitCodes.Fulfilled;
        var summary = new
        {
            schema = "selvage.acceptance/1",
            accepted,
            profile = o.Profile,
            runs = documents.Select((d, i) => new { run = runs[i].RunId, exitCode = d?.ExitCode, released = d?.Released, proven = d?.Results.Count(r => r.Status == ResultStatus.Proven), rules = d?.Results.Count }),
            differences,
        };
        await File.WriteAllTextAsync(Path.Combine(o.OutDir, "acceptance.json"), System.Text.Json.JsonSerializer.Serialize(summary, EvidenceJson.Options) + "\n", ct).ConfigureAwait(false);
        foreach (var difference in differences)
        {
            o.Out.WriteLine("Selvage: error " + Codes.ReportInvalid + ": " + difference);
        }

        o.Out.WriteLine(accepted
            ? $"Selvage: release yes. Two fresh runs, {documents[0]!.Results.Count} rules each proven automatically, same statements."
            : "Selvage: release no.");
        return code;
    }

    private static void WriteLoadErrors(VerifyOptions o, IEnumerable<string> errors)
    {
        foreach (var error in errors)
        {
            var colon = error.IndexOf(": ", StringComparison.Ordinal);
            var coded = colon > 0 && error.StartsWith("SEL", StringComparison.Ordinal);

            // A diagnostic of the binder or of the compiler starts with its file and has a code; with another one before it the build would lose both.
            var located = Path.IsPathRooted(error) && error.Contains("): error ", StringComparison.Ordinal);
            o.Out.WriteLine(o.Format == Formats.MsBuild
                ? located ? error.ReplaceLineEndings(" ") : $"Selvage: error {(coded ? error[..colon] : Codes.ToolFailure)}: {(coded ? error[(colon + 2)..] : error).ReplaceLineEndings(" ")}"
                : "Error: " + error);
        }
    }

    public static string ProofTreeDigest(string proofRoot)
        => Hashing.TreeSha256(proofRoot, ProofPolicy.IsProofSource);

    /// <summary>The sources a build of the library reads. Lake may write its manifest while it builds, so that one is left out.</summary>
    private static string LibrarySources(string proofRoot)
        => Hashing.TreeSha256(proofRoot, file => file != "lake-manifest.json" && ProofPolicy.IsProofSource(file));

    /// <summary>
    /// Asks a question about the files in the directory of the proofs. One that cannot be read, such as the link an editor leaves next to a
    /// file somebody is changing, ends the question with what to say about it. Nothing is known then, and the caller must not go on as if it were.
    /// </summary>
    internal static (T? Answer, string? Problem) AskProofs<T>(string proofRoot, Func<string, T> question)
    {
        try
        {
            return (question(proofRoot), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (default, $"A file in the proof directory '{proofRoot}' cannot be read: {e.Message}");
        }
    }

    public static VerifierFacts ToFacts(VerifyReport report) => new()
    {
        Verified = report.Verified,
        Stage = report.Stage,
        Theorem = report.Theorem,
        Statement = report.Statement,
        Axioms = report.Axioms.ToList(),
        ProofSha256 = report.ProofSha256,
        FailureKind = report.FailureKind,
        Satisfiable = report.Satisfiable,
        Independent = report.Independent,
        FailureMessage = report.FailureMessage,
        FailureFile = report.FailureFile,
        FailureLine = report.FailureLine,
    };

    public static VerifierFacts? DecodeRaw(string raw) => ToFacts(LeanRunner.Decode(raw));

    private sealed record Inputs(Catalog Catalog, ToolchainLock Lock, BoundContracts Contracts)
    {
        public IReadOnlyDictionary<string, CodeRule> Sources { get; init; } = new Dictionary<string, CodeRule>();

        /// <summary>The DLLs the caller named with <c>--assembly</c>, without those the projects contributed.</summary>
        public IReadOnlyDictionary<string, string> DeclaredAssemblies { get; init; } = new Dictionary<string, string>();

        /// <summary>What <see cref="CodeCatalogResult.ForeignAssemblies"/> says about the DLLs.</summary>
        public IReadOnlyList<string> ForeignAssemblies { get; init; } = [];

        /// <summary><see cref="CodeCatalogResult.Compared"/>: the DLLs that were compared with the sources, by assembly name.</summary>
        public IReadOnlyDictionary<string, string> Compared { get; init; } = new Dictionary<string, string>();

        /// <summary><see cref="CodeCatalogResult.Besides"/>.</summary>
        public IReadOnlyDictionary<string, string> Besides { get; init; } = new Dictionary<string, string>();

        /// <summary><see cref="CodeCatalogResult.OptimisedForms"/>.</summary>
        public IReadOnlySet<string> OptimisedForms { get; init; } = new HashSet<string>();

        /// <summary>The directory in which the DLLs lie that this one refers to: its own, unless the build that compiled it says another one.</summary>
        public string Beside(string assembly) => Path.GetFullPath(assembly) is var full && Besides.TryGetValue(full, out var directory) ? directory : Path.GetDirectoryName(full)!;

        /// <summary>The .NET SDK that supplied the compiler inputs, by assembly name. From a contract project it holds for every assembly.</summary>
        public IReadOnlyDictionary<string, string> Sdks { get; init; } = new Dictionary<string, string>();

        /// <summary><see cref="LibrarySources"/> right before the library was compared with the one of this version.</summary>
        public string LibrarySources { get; init; } = "";
        public string LockDigest { get; init; } = "";
        public ProofIndex? Index { get; init; }

        /// <summary>The proofs of this user, or null if none of them may be used.</summary>
        public ProofStore? Store { get; init; }

        /// <summary>Why entries of <see cref="Store"/> were not used.</summary>
        public ConcurrentBag<string> Refused { get; } = [];

        /// <summary>The snapshot of an editor is judged: Lean does not wait for the search, and what the search saw is kept for the next edit.</summary>
        public bool Live { get; init; }

        /// <summary>With <see cref="Live"/>: what the search saw for a proof file that selvage.proofs.json names, by its digest.</summary>
        public ConcurrentDictionary<string, Observations>? Seen { get; init; }

        /// <summary>The approved rules, those of several files together. Null without a file.</summary>
        public RequiredSet? Approved { get; init; }

        /// <summary>The digest of each file with approved rules, of the very bytes that were read.</summary>
        public IReadOnlyList<string> ApprovedSha256 { get; init; } = [];
    }

    /// <param name="mayBuild">False for a decision about an existing delivery: then no project is built.</param>
    /// <param name="needsProofs">False for <c>approve</c>, which proves no rule and works without the proof directory. The approved rules are not compared either: it records them.</param>
    private static async Task<(Inputs? Inputs, List<string> Errors)> LoadAsync(VerifyOptions o, bool mayBuild, bool needsProofs, CancellationToken ct)
    {
        var errors = new List<string>();
        var supplied = new Dictionary<string, string>(o.Assemblies, StringComparer.Ordinal);
        var before = supplied.Values.Concat(o.Delivered.Values).Distinct().Where(File.Exists).ToDictionary(p => p, Hashing.Sha256File);
        var access = new ProjectAccess(mayBuild, supplied.Concat(o.Delivered.Where(d => !supplied.ContainsKey(d.Key))).ToDictionary(), o.Compilations);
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
            var loaded = CatalogLoader.Load(await File.ReadAllTextAsync(o.CatalogPath, ct).ConfigureAwait(false));
            errors.AddRange(loaded.Errors.Select(e => $"{Codes.CatalogInvalid}: {e}"));
            catalog = loaded.Catalog;
            if (o.ContractsProject is not null)
            {
                // The catalog names the rules; their source code comes from the contract project.
                code = await CodeCatalog.ForCatalogAsync(catalog, Path.GetFullPath(o.ContractsProject), o.Configuration, o.ContractsFramework, o.Profile, access, ct).ConfigureAwait(false);
                errors.AddRange(code.Errors);
            }
        }

        foreach (var (path, digest) in before.Where(b => !File.Exists(b.Key) || Hashing.Sha256File(b.Key) != b.Value))
        {
            errors.Add($"{Codes.SubjectMismatch}: The supplied DLL '{path}' (SHA-256 {digest[..12]}) was changed while the project was read. Build first, then supply the DLL.");
        }

        var approvals = needsProofs ? ApprovedContracts.Files(o.RequiredPath, o.ContractsProject is null ? o.Projects : [o.ContractsProject]) : [];
        errors.AddRange(approvals.Where(f => !File.Exists(f)).Select(f => $"{Codes.CatalogInvalid}: The required set '{f}' was not found."));

        // The digest comes first: a change after it, before or after the comparison, is noticed when the library is built.
        // A tool from a checkout cannot compare the library; there only the source rule looks at its sources.
        var there = Directory.Exists(o.ProofRoot);
        var (about, unreadable) = !there ? (("", null, []), null) : AskProofs<(string Sources, string? Foreign, IReadOnlyList<PolicyViolation> Forbidden)>(o.ProofRoot, root => (
            needsProofs ? LibrarySources(root) : "",
            ProofWorkspace.LibraryProblem(root, o.Library, ToolVersion, mayLack: !needsProofs),
            ProofPolicy.Check(root)));
        var libraryErrors = new List<string>();
        if (unreadable is not null)
        {
            libraryErrors.Add($"{Codes.ToolFailure}: {unreadable}");
        }
        else
        {
            libraryErrors.AddRange(about.Foreign is null ? [] : [$"{Codes.LibraryMismatch}: {about.Foreign}"]);
            libraryErrors.AddRange(about.Forbidden.Select(v => $"{Codes.ProofPolicy}: {v.File}:{v.Line}: {v.Message}"));
        }

        errors.AddRange(libraryErrors);

        if (needsProofs && !there)
        {
            errors.Add(File.Exists(o.ProofRoot)
                ? $"{Codes.ToolFailure}: --proofs names the file '{o.ProofRoot}', not a directory. Name the directory that 'selvage init' created."
                : $"{Codes.ToolFailure}: The proof directory '{o.ProofRoot}' was not found. Create it with 'selvage init --proofs \"{o.ProofRoot}\" --name <Assembly>'; a build with Selvage.Build creates the one of its project.");
        }

        var read = await ToolchainLockFile.ReadAsync(o.LockPath, ct).ConfigureAwait(false);
        var toolLock = read.Lock;
        List<string> lockErrors = (toolLock is null ? read.Message : LockProblem(toolLock)) is { } unusable ? [unusable]
            : mayBuild && needsProofs ? [.. RefusedSdks(o, toolLock!, catalog, code)] : [];
        RequiredSet? approved = null;
        var approvedSha256 = new List<string>();

        // Approved required set: a required rule that disappeared is noticed, even if the code builds, and
        // so is a contract that is no longer the approved one.
        foreach (var file in approvals.Where(File.Exists))
        {
            var bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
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
                    errors.AddRange(await ApprovedContracts.CompareAsync(required, code, o.RequiredName, (before, now, source) => VerdictAsync(o, libraryErrors.Count + lockErrors.Count == 0 ? toolLock : null, before, now, source, ct)).ConfigureAwait(false));
                    if (required.Schema == RequiredSet.LegacySchemaId)
                    {
                        o.Out.WriteLine($"Selvage: {o.RequiredName} has the old schema and protects only the presence of the rules, not their contracts. Record them with 'selvage approve', see the quickstart.");
                    }
                }
            }
        }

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
            ? (new Inputs(catalog, toolLock, contracts) { Sources = code?.Sources ?? new Dictionary<string, CodeRule>(), DeclaredAssemblies = supplied, Sdks = code?.Sdks ?? new Dictionary<string, string>(), ForeignAssemblies = code?.ForeignAssemblies ?? [], Compared = code?.Compared ?? new Dictionary<string, string>(), Besides = code?.Besides ?? new Dictionary<string, string>(), OptimisedForms = code?.OptimisedForms ?? new HashSet<string>(), LockDigest = read.Digest, LibrarySources = about.Sources, Approved = approved, ApprovedSha256 = approvedSha256 }, errors)
            : (null, errors);
    }

    /// <summary>How a changed contract relates to the approved one. Without the pinned Lean only a search answers.</summary>
    private static async Task<string> VerdictAsync(VerifyOptions o, ToolchainLock? toolLock, RequiredRule approved, IrRule current, CodeRule? source, CancellationToken ct)
    {
        LeanRunner? lean = null;
        if (toolLock is not null)
        {
            Toolchain.UseLean(toolLock.LeanToolchain);
            var runner = new LeanRunner(o.Lake, o.Timeout);
            if ((await runner.ToolchainAsync(o.ProofRoot, ct).ConfigureAwait(false)).Value == toolLock.LeanToolchain
                && (await runner.BuildLibraryAsync(o.ProofRoot, ct).ConfigureAwait(false)).Value)
            {
                lean = runner;
            }
        }

        var names = (current.Target.IsInstance ? new[] { "this" } : []).Concat(source?.Trace?.ParameterNames ?? current.Target.Declared.Select((_, i) => $"argument {i + 1}")).ToList();
        return await ContractComparison.VerdictAsync(ContractComparison.Recorded(approved.Contract, approved.ContractSha256!), current, names, lean, o.ProofRoot,
            Path.Combine(ProfileDirectory(o), JobFile.ComparisonDirectory), toolLock?.AllowedAxioms ?? [], ct).ConfigureAwait(false);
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
    private static string? Sdk(IReadOnlyDictionary<string, string> sdks, BoundContracts contracts, string assembly)
        => sdks.GetValueOrDefault(assembly) ?? contracts.SdkVersion;

    private static Task<FileStream> EnterAsync(VerifyOptions o, CancellationToken ct)
        => DirectoryLock.EnterAsync(Path.Join(o.OutDir, LockFile), "Selvage: another run writes its evidence to the same directory; waiting for it ...", o.Out, ct);

    public static async Task<int> RunAsync(VerifyOptions o, CancellationToken ct = default)
    {
        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        // Two builds of one project can end up here at the same time. Each writes and reads the same files of evidence, so one waits for the other. Where there is no
        // directory yet, there is no decision to delete either, and none is made before the inputs are known to load.
        using var earlier = Directory.Exists(o.OutDir) ? await EnterAsync(o, ct).ConfigureAwait(false) : null;
        if (o.OwnReceipt is not null)
        {
            BuildDirectories.Clean(Path.GetDirectoryName(o.OwnReceipt)!);
        }

        DeleteDecision(o);
        var (inputs, errors) = await LoadAsync(o, mayBuild: true, needsProofs: true, ct).ConfigureAwait(false);
        if (inputs is not null && o.OnlyRules is not null)
        {
            var known = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
            errors.AddRange(o.OnlyRules.Where(r => !known.Contains(r)).Select(r => $"{Codes.CatalogInvalid}: --rule {r} names no required rule."));
        }

        if (inputs is null || errors.Count > 0)
        {
            WriteLoadErrors(o, errors);

            return ExitCodes.TechnicalError;
        }

        var directory = ProfileDirectory(o);
        Directory.CreateDirectory(directory);
        using var first = earlier is null ? await EnterAsync(o, ct).ConfigureAwait(false) : null;
        if (first is not null)
        {
            DeleteDecision(o);
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "contract.ir.json"), inputs.Contracts.IrJson, ct).ConfigureAwait(false);
        if (o.Projects.Count > 0)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "catalog.generated.json"), EvidenceJson.Write(inputs.Catalog), ct).ConfigureAwait(false);
        }

        Toolchain.UseLean(inputs.Lock.LeanToolchain);
        var runner = new LeanRunner(o.Lake, o.Timeout);
        var version = await runner.ToolchainAsync(o.ProofRoot, ct).ConfigureAwait(false);
        var tool = version.Value is null ? null : new ToolIdentity
        {
            LeanToolchain = version.Value,
            SelvageVersion = ToolVersion,
        };

        // The reviewed library is built once for all rules; without it no proof file can be checked.
        if (tool is not null)
        {
            var library = await runner.BuildLibraryAsync(o.ProofRoot, ct).ConfigureAwait(false);
            if (library.Value is not true)
            {
                version = new ToolCall<string>(library.Outcome, null, library.Diagnostic, library.Process);
                tool = null;
            }
        }

        // What was compared, compiled and named in the evidence is one library only if nothing changed in between.
        var ((proofTree, sources), unreadable) = AskProofs(o.ProofRoot, root => (ProofTreeDigest(root), LibrarySources(root)));
        if (tool is not null && sources != inputs.LibrarySources)
        {
            version = new ToolCall<string>(ToolOutcome.Failed, null, unreadable ?? $"The proof directory '{o.ProofRoot}' changed while the library was compiled. Verify again.", null);
            tool = null;
        }

        var inspected = new ConcurrentDictionary<string, Lazy<AssemblyFacts>>(StringComparer.Ordinal);
        var adapted = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        // The run itself clears away evidence of rules that no longer exist in the source code
        // (renamed, removed). Only when the required set is derived from the project: there a removal
        // cannot hide a required rule that a protected catalog demands.
        if (o.Projects.Count > 0 && Directory.Exists(directory))
        {
            var current = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var stale in JobFile.Directories(directory).Where(d => !current.Contains(Path.GetFileName(d))))
            {
                JobFile.Delete(stale);
            }
        }

        if (o.ProofFile is not null && tool is not null)
        {
            inputs = WithIndex(o, inputs, o.ProofFile, o.Reuse && !o.SecondKernel);
        }

        if (tool is not null)
        {
            inputs = inputs with { Store = Store(o, inputs) };
        }

        var reusable = inputs.Index is not null && o.Reuse && !o.SecondKernel && tool is not null
            ? await ObservedAsync(o, inputs, tool, ct).ConfigureAwait(false) : [];
        // Every rule has a directory and processes of its own and shares only what is read. An exception ends the run, as it would one by one (ADR-15).
        await Parallel.ForEachAsync(Announced(), new ParallelOptions { MaxDegreeOfParallelism = Toolchain.Workers(), CancellationToken = ct }, async (required, token) =>
        {
            var (rule, profile) = required;
            var watch = Stopwatch.StartNew();
            var jobDirectory = Path.Combine(directory, rule.Id);
            var kept = reusable.GetValueOrDefault(rule.Id);
            JobFile.Delete(jobDirectory);
            Directory.CreateDirectory(jobDirectory);
            var evidence = await RunJobAsync(o, inputs, rule, profile, runner, version, tool, proofTree, inspected, adapted, jobDirectory, kept, token).ConfigureAwait(false);
            // A kept proof has the time of the run that proved it, not that of looking at it again.
            evidence = evidence with { DurationMs = evidence.FreshProof == false ? evidence.DurationMs : watch.ElapsedMilliseconds };
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, JobFile.Evidence), EvidenceJson.Write(evidence), token).ConfigureAwait(false);
            if (evidence.Subject is not null)
            {
                await File.WriteAllTextAsync(Path.Combine(jobDirectory, JobFile.Subject), EvidenceJson.Write(evidence.Subject), token).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        if (inputs.Refused.TryPeek(out var refused))
        {
            WriteStoreWarning(o, $"{inputs.Refused.Count} entries of the local proof store are not used, because one {refused.TrimEnd('.')}. Their proofs do not count. 'selvage live purge' empties the store.");
        }

        // The rules of the run in the order of the catalog, each named when it is handed out. Only one worker at a time asks for the next.
        IEnumerable<(CatalogRule Rule, string Profile)> Announced()
        {
            foreach (var (rule, profile) in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Where(r => o.OnlyRules is null || o.OnlyRules.Contains(r.Rule.Id)))
            {
                if (o.Format != Formats.MsBuild && !reusable.ContainsKey(rule.Id))
                {
                    o.Out.WriteLine($"[{rule.Id}] {rule.Title}");
                }

                yield return (rule, profile);
            }
        }

        return await DecideAsync(o, inputs, ct, ownRun: true, adapted.Values).ConfigureAwait(false);
    }

    private static Inputs WithIndex(VerifyOptions o, Inputs inputs, string path, bool reuse)
    {
        var root = ProofWorkspace.Brings(o.Library) ? o.Library : o.ProofRoot;
        var (library, problem) = AskProofs(root, ProofContext.LibraryDigest);
        if (library is null)
        {
            o.Out.WriteLine($"Selvage: warning SEL1103: Cannot compare the proof library. {problem}");
            return inputs;
        }

        var context = new ProofContext(ToolVersion, inputs.Lock.LeanToolchain, library, inputs.LockDigest);
        return inputs with { Index = new ProofIndex(path, context, o.Out, reuse, o.Projects.Count == 0 ? inputs.Catalog.CatalogVersion : null) };
    }

    // Only the observations and hints can come from obj. Even a valid report never substitutes for the line.
    private static async Task<Dictionary<string, JobEvidence>> ObservedAsync(VerifyOptions o, Inputs inputs, ToolIdentity tool, CancellationToken ct)
    {
        var (result, bundles, _) = await EvaluateAsync(o, inputs, ct).ConfigureAwait(false);
        var proven = result.Results.Where(r => r.Status == ResultStatus.Proven).Select(r => r.Rule).ToHashSet(StringComparer.Ordinal);
        return bundles.Select(b => b.Evidence).Where(e => e.Profile == o.Profile && proven.Contains(e.Rule)
            && e.Tool == tool with { SdkVersion = Sdk(inputs.Sdks, inputs.Contracts, e.Subject!.AssemblyName) })
            .ToDictionary(e => e.Rule, StringComparer.Ordinal);
    }

    private static AssemblyFacts Inspect(Inputs inputs, ConcurrentDictionary<string, Lazy<AssemblyFacts>> inspected, string assembly)
        => inspected.GetOrAdd(assembly, path => new Lazy<AssemblyFacts>(() => AssemblyInspector.Inspect(path, inputs.Beside(path)))).Value;

    private static async Task<JobEvidence> RunJobAsync(VerifyOptions o, Inputs inputs, CatalogRule rule, string profile, LeanRunner runner,
        ToolCall<string> version, ToolIdentity? tool, string proofTree,
        ConcurrentDictionary<string, Lazy<AssemblyFacts>> inspected, ConcurrentDictionary<string, string> adapted, string jobDirectory, JobEvidence? kept, CancellationToken ct)
    {
        var isContract = rule.Statement.Kind == "contract";
        inputs.Contracts.Rules.TryGetValue(rule.Id, out var bound);
        var evidence = new JobEvidence
        {
            Schema = JobEvidence.SchemaId,
            Run = o.RunId,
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
            Tool = tool is null ? null : tool with { SdkVersion = Sdk(inputs.Sdks, inputs.Contracts, rule.Target.Assembly) },
        };
        JobEvidence Fail(ResultStatus status, string code, string message) => evidence with { Failure = new PipelineFailure(status, code, message) };

        if (isContract && bound is null)
        {
            return Fail(ResultStatus.Error, Codes.ContractMissing, "The contract project does not contain this rule.");
        }

        if (isContract && bound!.Target.Signature != rule.Target.Signature)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"The contract targets '{bound.Target.Signature}', the catalog requires '{rule.Target.Signature}'.");
        }

        if (!o.Assemblies.TryGetValue(rule.Target.Assembly, out var assemblyPath) || !File.Exists(assemblyPath))
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"No built DLL was given or found for the assembly '{rule.Target.Assembly}'.");
        }

        AssemblyFacts facts;
        try
        {
            facts = Inspect(inputs, inspected, assemblyPath);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"'{assemblyPath}' is not a readable .NET assembly: {e.Message}");
        }

        if (facts.Name != rule.Target.Assembly)
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, $"The file '{assemblyPath}' is the assembly '{facts.Name}', required is '{rule.Target.Assembly}'.");
        }

        if (facts.HasNativeCode)
        {
            return Fail(ResultStatus.Error, Codes.NativeCode, $"The DLL '{assemblyPath}' contains native code (ReadyToRun or mixed mode). The runtime runs that code; a proof would only be about the IL.");
        }

        var resolution = AssemblyInspector.Resolve(facts, rule.Target.Signature, bound?.Target.IsInstance ?? false);
        if (resolution.Subject is null)
        {
            return Fail(resolution.Code == Codes.UnsupportedExtraction ? ResultStatus.Unsupported : ResultStatus.Error, resolution.Code!, resolution.Message!);
        }

        evidence = evidence with { Subject = resolution.Subject };
        if (tool is null)
        {
            return Fail(ResultStatus.Error, version.Outcome == ToolOutcome.NotFound ? Codes.MissingComponent : Codes.ToolFailure, version.Diagnostic);
        }

        // Extraction of the method body from exactly these bytes, read as data (ADR-04).
        byte[] image;
        try
        {
            image = await File.ReadAllBytesAsync(assemblyPath, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"'{assemblyPath}' cannot be read: {e.Message}");
        }

        var (extraction, unreadable) = CilExtractor.Extract(image, Token(resolution.Subject));
        if (extraction is null)
        {
            return Fail(ResultStatus.Error, Codes.TargetNotFound, $"The body of '{rule.Target.Signature}' cannot be read: {unreadable}");
        }

        if (extraction.AssemblySha256 != facts.Sha256)
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, "The extraction names different bytes than the job.");
        }

        // The contract was read from the source; the types it speaks about must be those of the DLL.
        // For a rule about objects the plan below compares them with the tables of the program.
        var values = bound is { Target.IsScalar: true };
        var (parameters, returns, declaringType, method) = ParseSignature(rule.Target.Signature, facts.Enums);
        if (values && parameters is null)
        {
            return Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The signature contains types outside the released profile (bool, the integer types, decimal, BigInteger, and enums that the DLL or one next to it declares).");
        }

        if (values && (returns != bound!.Target.Returns || !parameters!.SequenceEqual(bound.Target.Parameters)))
        {
            return Fail(ResultStatus.Error, Codes.SubjectMismatch, "The DLL declares other parameter or return types than the contract.");
        }

        var beside = inputs.Beside(assemblyPath);
        var subject = Counterexample.Subject(inputs.OptimisedForms.Contains(rule.Target.Assembly));

        // Hull theorem: the required type is derived from the bound contract, Selvage generates the proof itself.
        // There is no handwritten proof as a fallback.
        inputs.Sources.TryGetValue(rule.Id, out var source);
        if (!isContract)
        {
            if (ProgramExtractor.Extract(image, Token(resolution.Subject), [], texts: IrText.Number, beside: beside).Unsupported is { } beyond)
            {
                return Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, "The method lies outside the CIL model: " + beyond);
            }

            return Fail(ResultStatus.Unknown, Codes.ProofOpen, $"Proof open: the rule names the statement {rule.Statement.Definition}; a proof is generated only from a contract.");
        }

        // A method outside the model or the automation gets no proof file, but the search below may still refute it.
        var plan = ProofPlan.For(bound!, source, image, Token(resolution.Subject), facts.Enums, beside, rule.Examples, m => LoopPlaces.Find(assemblyPath, m, source!.Loops, subject));
        var uncovered = plan.Unsupported is { } outside ? "The method lies outside the CIL model: " + outside
            : source is null ? $"Proof open: {plan.Uncovered}." : $"Proof open: the automation does not cover this method yet ({plan.Uncovered}).";
        var hull = plan.Hull;
        if (hull is not null)
        {
            evidence = evidence with
            {
                ProofSource = "SelvageGenerated",
                Strategy = plan.Strategy,
                StrategySha256 = Hashing.Sha256Hex(plan.Strategy + "\n" + ToolVersion),
                ApplicationProofFiles = ApplicationProofFiles(o.ProofRoot),
                Loops = plan.Loops?.ToList(),
            };
        }

        // Lean checks the file in the output of this run. A place shared through the proof package could be
        // overwritten by another run between writing and checking.
        var hullPath = Path.Combine(jobDirectory, JobFile.Hull);
        if (hull is not null)
        {
            await File.WriteAllTextAsync(hullPath, hull, ct).ConfigureAwait(false);
            evidence = evidence with { HullTheorem = LeanEmitter.HullTheorem(rule.Id), HullSha256 = Hashing.Sha256Hex(hull) };
        }

        // What a report has to show before it is kept or taken from the local store: the same as in the release decision.
        ExpectedProof ExpectedOf(string file) => new(LeanEmitter.HullTheorem(rule.Id), evidence.HullSha256!, LeanEmitter.ProofDigest(file))
        {
            Throws = LeanEmitter.Asks(bound!), Calls = plan.Calls.Count > 0, Independent = plan.Threads?.Order is not null, WithoutMemory = plan.Threads is null,
        };

        // Examples and boundary values on the DLL.
        IReadOnlyList<IReadOnlyList<string>> admitted = [];
        var stored = hull is null || inputs.Store is not { } store ? null : Stored(inputs, store, ExpectedOf(hull));
        var listed = hull is not null && inputs.Index?.Matches(rule.Target.Signature, LeanEmitter.ProofDigest(hull)) == true;
        // The proof file holds the instructions of the method and of all it calls. The same ones ran with the same inputs on this runtime.
        var seen = o.Probe && stored?.Runtime == ProofStore.CurrentRuntime && rule.Examples.Count == 0 ? stored.Observations : null;
        if (seen is not null && (inputs.Live || !listed))
        {
            return await KeepAsync(stored!, evidence with
            {
                Observations = seen, Hints = o.Hints && plan.Program is { } same2 ? HintsOf(same2, plan.Threads?.Second, [], assemblyPath, bound!) : null,
            }).ConfigureAwait(false);
        }

        if (inputs.Live && listed && inputs.Seen!.TryGetValue(evidence.HullSha256!, out var known))
        {
            return evidence with { Observations = known, FreshProof = false, ProvenIn = ProofIndex.FileName, CacheKey = CacheKey() };
        }

        await using var early = new EarlyCheck(ct);
        if (inputs.Live && hull is not null && !listed)
        {
            early.Start(token => runner.CheckAsync(o.ProofRoot, hullPath, LeanEmitter.HullTheorem(rule.Id), token));
        }

        if (listed && kept?.Subject is { } previous && kept.HullSha256 == evidence.HullSha256
            && previous.AssemblySha256 == resolution.Subject.AssemblySha256 && previous.References.SequenceEqual(resolution.Subject.References)
            && kept.Observations is not null && o.Probe)
        {
            evidence = evidence with { Observations = kept.Observations, Unreached = kept.Unreached, DurationMs = kept.DurationMs };
        }
        else if (seen is not null)
        {
            // The line of the project file keeps the proof, as without the store. The store only saves the search.
            evidence = evidence with { Observations = seen };
        }
        else if (o.Probe)
        {
            JobEvidence Broken(string probeError)
            {
                // Also without a proof an error: a search that failed is not a search without a counterexample.
                var message = hull is not null ? probeError : $"{probeError} No proof either: {uncovered}";
                return evidence with { Observations = new Observations { ProbeError = probeError }, Failure = new PipelineFailure(ResultStatus.Error, Codes.ToolFailure, message) };
            }

            Observations observations;
            var starts = new List<(ObjectProber.Input Input, List<string> Args, string Actual)>();
            string? divergence = null;
            if (bound!.Target.IsScalar)
            {
                if (Prober.UnreadableExample(bound.Target, rule.Examples) is { } unreadableExample)
                {
                    return evidence with { Observations = new Observations { ExampleConflict = unreadableExample } };
                }

                // A rule without a contract ended above, so the types are known here.
                var names = Prober.TypeNames(rule.Target.Signature).Select((n, i) => facts.Enums.ContainsKey(n) ? n : n == "System.Boolean" ? "Bool" : n["System.".Length..]).ToList();
                // The rule says nothing about other inputs, and a loop may never end for them.
                var candidates = Prober.Candidates(bound, rule.Examples, members: Prober.Members(rule.Target.Signature, facts.Enums), code: CodeConstants.Of(image, Token(resolution.Subject))).Where(c => Prober.InDomain(bound, c)).ToList();
                admitted = candidates;
                var (outcomes, probeError) = await Prober.ExecuteAsync(assemblyPath, declaringType, method, names, candidates, jobDirectory, o.ProbeTimeout, ct, beside: beside).ConfigureAwait(false);
                if (outcomes is null)
                {
                    return Broken(probeError!);
                }

                observations = Prober.Judge(bound, parameters!, returns, rule.Examples, candidates, outcomes, source?.Throws);
                if (plan.Calls.Count > 0)
                {
                    starts.AddRange(candidates.Zip(outcomes, (args, outcome) => (new ObjectProber.Input([], [.. args]), args.ToList(), outcome.Text)));
                }
                if (hull is not null && observations is { Counterexample: null, ExampleConflict: null })
                {
                    var (optimised, optimisedError) = await Prober.ExecuteAsync(assemblyPath, declaringType, method, names, candidates, jobDirectory, o.ProbeTimeout, ct, Prober.Optimised, beside).ConfigureAwait(false);
                    if (optimised is null)
                    {
                        return Broken(optimisedError!);
                    }

                    divergence = Prober.Divergence(candidates.Select(c => string.Join(", ", c)), outcomes.Select(r => r.Text), optimised.Select(r => r.Text), subject);
                }
            }
            else if (rule.Examples.Count > 0)
            {
                return evidence with { Observations = new Observations { ExampleConflict = "An example cannot name objects; examples are possible only for methods on bool, integers and enums." } };
            }
            else if (plan.Program is { } program)
            {
                var names = (bound.Target.IsInstance ? new[] { "this" } : []).Concat(source!.Trace?.ParameterNames ?? bound.Target.Declared.Select((_, i) => $"argument {i + 1}")).ToList();
                var candidates = ObjectProber.Candidates(bound, program, names, code: CodeConstants.Of(image, Token(resolution.Subject)));
                admitted = candidates.Select(c => c.Input.Arguments).ToList();
                var (outputs, probeError) = await ObjectProber.ExecuteAsync(assemblyPath, Token(resolution.Subject), program, candidates, jobDirectory, o.ProbeTimeout, ct, beside: beside).ConfigureAwait(false);
                if (outputs is null)
                {
                    return Broken(probeError!);
                }

                observations = ObjectProber.Judge(bound, names, source.Postconditions, source.Trace, candidates, outputs, source.Throws);
                if (plan.Calls.Count > 0)
                {
                    starts.AddRange(candidates.Zip(outputs).Where(pair => pair.Second.Built)
                        .Select(pair => (pair.First.Input, new List<string> { ObjectProber.Shown(pair.First) }, ObjectProber.Shown(pair.Second))));
                }
                if (hull is not null && observations.Counterexample is null)
                {
                    var (optimised, optimisedError) = await ObjectProber.ExecuteAsync(assemblyPath, Token(resolution.Subject), program, candidates, jobDirectory, o.ProbeTimeout, ct, Prober.Optimised, beside).ConfigureAwait(false);
                    if (optimised is null)
                    {
                        return Broken(optimisedError!);
                    }

                    divergence = Prober.Divergence(candidates.Select(ObjectProber.Shown), outputs.Select(ObjectProber.Shown), optimised.Select(ObjectProber.Shown), subject);
                }
            }
            else
            {
                // Outside the model nobody knows which fields the method reads, so no input could be named.
                return Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, uncovered);
            }

            evidence = evidence with { Observations = observations };
            if (ProbeImage.Note(Path.GetFileName(assemblyPath), image, RuntimeInformation.ProcessArchitecture) is { } note)
            {
                adapted.TryAdd(assemblyPath, note);
            }

            if (divergence is not null)
            {
                return Fail(ResultStatus.Error, Codes.RuntimeDiverges, divergence);
            }

            if (starts.Count > 0 && hull is not null && observations.ExampleConflict is null)
            {
                var candidates = starts.Take(SmallRanges.MaxCases).Select(s => Witness.Start(bound!, plan.Program!, s.Input)).ToList();
                var bad = await runner.FindCallAsync(o.ProofRoot, Path.Combine(jobDirectory, JobFile.Call), LeanEmitter.BeforeTheorem(hull),
                    bound!.Id, plan.Fuel, candidates, ct).ConfigureAwait(false);
                if (bad is not null && plan.Calls.FirstOrDefault(c => c.Token == bad.Target).Rule is { } called)
                {
                    var input = starts[bad.Index];
                    var where = Hints.Places(assemblyPath, bad.Caller)(bad.Offset)?.Place;
                    if (where is not null && bad.Caller == Token(resolution.Subject))
                    {
                        where = source!.Invocations.FirstOrDefault(at => at.Line == where.Line && at.Column >= where.Column &&
                            (at.Text == called.Target.Method || at.Text.EndsWith("." + called.Target.Method, StringComparison.Ordinal))) ?? where;
                    }

                    var failed = new Counterexample
                    {
                        Args = input.Args, Actual = input.Actual, Source = "call-precondition", Leaves = where,
                        FailedPrecondition = DescribeCall(called, inputs.Sources),
                    };
                    return evidence with { Observations = observations with { Counterexample = failed } };
                }
            }

            if (observations.Counterexample is not null || observations.ExampleConflict is not null)
            {
                // A refuted rule needs no proof attempt.
                return evidence;
            }
        }

        PipelineFailure OpenCalls(string detail = "")
        {
            var methods = plan.Calls.Select(c => c.Rule.Target.Method).ToHashSet(StringComparer.Ordinal);
            var sites = source!.Invocations.Where(at => methods.Contains(at.Text.Split('.').Last())).Take(2).ToList();
            var message = "Preconditions at calls remain open for " + string.Join(", ", plan.Calls.Select(c => DescribeCall(c.Rule, inputs.Sources))) + "." + detail;
            // Do not attribute an unresolved path to a particular invocation when several could be reached.
            return new PipelineFailure(ResultStatus.Unknown, Codes.CallOpen, message) { CallSite = sites.Count == 1 ? sites[0] : null };
        }

        if (hull is null)
        {
            // Where the method only calls itself, nothing but the missing proof of the method stands in the way.
            if (plan.Unsupported is null && plan.Calls.Any(c => c.Rule.Id != rule.Id))
            {
                return evidence with { Failure = OpenCalls(" " + uncovered) };
            }

            return plan.Unsupported is null ? Fail(ResultStatus.Unknown, Codes.ProofOpen, uncovered) : Fail(ResultStatus.Unsupported, Codes.UnsupportedExtraction, uncovered);
        }

        if (listed)
        {
            inputs.Seen?.TryAdd(evidence.HullSha256!, evidence.Observations!);
            return evidence with
            {
                Hints = o.Hints && plan.Program is { } same ? HintsOf(same, plan.Threads?.Second, evidence.Unreached ?? [], assemblyPath, bound!) : null,
                FreshProof = false,
                ProvenIn = ProofIndex.FileName,
                CacheKey = CacheKey(),
            };
        }

        if (stored is not null)
        {
            return await KeepAsync(stored, evidence with
            {
                Hints = o.Hints && plan.Program is { } kept2 ? HintsOf(kept2, plan.Threads?.Second, evidence.Unreached ?? [], assemblyPath, bound!) : null,
            }).ConfigureAwait(false);
        }

        var module = o.SecondKernel ? Path.Combine(jobDirectory, JobFile.Module) : null;
        var verified = await (early.Result ?? runner.CheckAsync(o.ProofRoot, hullPath, LeanEmitter.HullTheorem(rule.Id), ct, module)).ConfigureAwait(false);
        if (verified.Value is { } check)
        {
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, JobFile.RawReport), check.Raw, ct).ConfigureAwait(false);
            evidence = evidence with { RawReport = JobFile.RawReport, RawReportSha256 = Hashing.Sha256Hex(check.Raw) };
        }

        if (verified.Process is { Started: true, StandardError.Length: > 0 } process)
        {
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, JobFile.StandardError), process.StandardError, ct).ConfigureAwait(false);
        }

        if (verified.Value is null)
        {
            var code = verified.Outcome switch
            {
                ToolOutcome.TimedOut => Codes.Timeout,
                ToolOutcome.InvalidReport => Codes.ReportInvalid,
                _ => Codes.ToolFailure,
            };
            return evidence with { Failure = new PipelineFailure(RunDecisions.WithoutAnswer(verified.Outcome), code, verified.Diagnostic) };
        }

        if (o.Probe && !verified.Value.Report.Verified && plan.Strategy == ProofPlan.ProgramStrategy && bound!.Target.IsScalar && !LeanEmitter.Asks(bound) && plan.Loops is null)
        {
            // The search found nothing and neither did the prover. A solver may know an input that ties the parameters together; the DLL decides whether it counts.
            var question = Path.Combine(jobDirectory, JobFile.Question);
            try
            {
                await File.WriteAllTextAsync(question, LeanEmitter.Question(hull), ct).ConfigureAwait(false);
                var answer = Prober.Suggested(await runner.AskAsync(o.ProofRoot, question, ct).ConfigureAwait(false), bound.Target.Declared);
                if (answer is not null && Prober.InDomain(bound, answer))
                {
                    var names = Prober.TypeNames(rule.Target.Signature).Select((n, i) => facts.Enums.ContainsKey(n) ? n : n == "System.Boolean" ? "Bool" : n["System.".Length..]).ToList();
                    var (outcomes, _) = await Prober.ExecuteAsync(assemblyPath, declaringType, method, names, [answer], jobDirectory, o.ProbeTimeout, ct, beside: beside).ConfigureAwait(false);
                    if (outcomes is not null && Prober.Judge(bound, parameters!, returns, [], [answer], outcomes).Counterexample is { } found)
                    {
                        return evidence with { Observations = evidence.Observations! with { CandidatesTried = evidence.Observations.CandidatesTried + 1, InDomain = evidence.Observations.InDomain + 1, Counterexample = found with { Source = "sat-solver" } } };
                    }
                }
            }
            finally
            {
                File.Delete(question);
            }
        }

        // Lean ended without a verdict. Only after the question: an input that refutes the rule on the DLL counts, whatever became of the proof.
        if (verified.Outcome != ToolOutcome.Ok)
        {
            return Fail(RunDecisions.WithoutAnswer(verified.Outcome), Codes.ToolFailure, verified.Diagnostic);
        }

        if (verified.Value.Report is { Verified: false, FailureKind: "unsolved-goal" or "elaboration-error" })
        {
            if (plan.Calls.Count > 0 && verified.Value.Report.FailureMessage?.Contains("CallsHold", StringComparison.Ordinal) == true)
            {
                evidence = evidence with { Failure = OpenCalls() };
            }

            evidence = evidence with { Open = await OpenPartsAsync(o, runner, bound!, source!, image, Token(resolution.Subject), facts.Enums, beside, plan, jobDirectory, ct).ConfigureAwait(false) };
        }

        if (!inputs.Live && inputs.Store is { } place && verified.Value.Report.Verified)
        {
            // The next edit and the next build of this user find it. A store that takes nothing costs time and is no matter of this build.
            _ = place.Put(ExpectedOf(hull),
                verified.Value.Raw, o.RunId, facts.Sha256, (long)verified.Process!.Elapsed.TotalMilliseconds, evidence.Observations);
        }

        if (module is not null && verified.Value.Report.Verified)
        {
            var second = await new SecondKernel(o.Lake, o.Timeout).CheckAsync(o.ProofRoot, module, SecondKernelCheck.Shown(LeanEmitter.HullTheorem(rule.Id), plan.Threads?.Order is not null), inputs.Lock.AllowedAxioms, ct).ConfigureAwait(false);
            if (second.Value is not { } answer)
            {
                return Fail(RunDecisions.WithoutAnswer(second.Outcome), second.Outcome == ToolOutcome.TimedOut ? Codes.Timeout : Codes.ToolFailure, second.Diagnostic);
            }

            evidence = evidence with { SecondKernel = new SecondKernelCheck { Name = answer.Name, Version = answer.Version, Exporter = answer.Exporter, ExitCode = answer.ExitCode, Output = answer.Output } };
        }

        if (o.Hints && verified.Value.Report.Verified && plan.Program is { } proven)
        {
            var unreached = !Explains(bound!) ? null : await UnreachedAsync(o, runner, rule.Id, plan, proven, assemblyPath, inputs.Lock.AllowedAxioms, admitted, jobDirectory, ct).ConfigureAwait(false);
            evidence = evidence with { Unreached = unreached is { Count: > 0 } ? unreached : null, Hints = HintsOf(proven, plan.Threads?.Second, unreached ?? [], assemblyPath, bound!) };
        }

        return evidence with
        {
            Verifier = ToFacts(verified.Value.Report),
            // This is the proof that Lean accepted in this run. A proof kept from an earlier one never gets here.
            FreshProof = verified.Value.Report.Verified ? true : null,
            CacheKey = CacheKey(),
        };

        // The report goes beside the evidence like that of a fresh proof, and the decision reads it like one.
        async Task<JobEvidence> KeepAsync(StoredProof proof, JobEvidence about)
        {
            await File.WriteAllTextAsync(Path.Combine(jobDirectory, JobFile.RawReport), proof.RawReport, ct).ConfigureAwait(false);
            return about with
            {
                RawReport = JobFile.RawReport,
                RawReportSha256 = Hashing.Sha256Hex(proof.RawReport),
                Verifier = ToFacts(LeanRunner.Decode(proof.RawReport)),
                FreshProof = false,
                ProvenIn = ProofStore.Origin,
                ProvenFor = proof.AssemblySha256,
                DurationMs = proof.DurationMs,
                CacheKey = CacheKey(),
            };
        }

        string CacheKey() => Hashing.CacheKey(new Dictionary<string, string>
        {
            ["assembly"] = facts.Sha256,
            ["signature"] = rule.Target.Signature,
            ["hull"] = evidence.HullSha256!,
            ["proofs"] = proofTree,
            ["lean"] = tool.LeanToolchain,
            ["sdk"] = evidence.Tool!.SdkVersion ?? "",
            ["selvage"] = tool.SelvageVersion,
            ["profile"] = profile,
        });
    }

    /// <summary>With an overflow among its named exceptions a proof does not say that the method never overflows.</summary>
    private static bool Explains(IrRule bound) => !bound.Throws.Any(t => t.Exception == "System.OverflowException");

    private static List<Hint>? HintsOf(ProgramImage program, SecondRead? second, IReadOnlyCollection<int> unreached, string assembly, IrRule bound)
    {
        var hints = Explains(bound) ? Hints.Of(program.Methods.First(m => m.Token == program.Entry), unreached, Hints.Places(assembly, program.Entry), bound.Requires is not null) : [];
        if (second is not null && Hints.Of(second, Hints.Places(assembly, second.Method)) is { } read)
        {
            hints.Add(read);
        }

        return hints.Count > 0 ? hints : null;
    }

    /// <summary>Asks the prover which branches of a proven method no admitted input takes. Only a finished proof of that is reported.</summary>
    private static async Task<List<int>> UnreachedAsync(VerifyOptions o, LeanRunner runner, string rule, ProofPlan plan, ProgramImage program, string assembly, IReadOnlyList<string> axioms, IReadOnlyList<IReadOnlyList<string>> admitted, string jobDirectory, CancellationToken ct)
    {
        var method = program.Methods.First(m => m.Token == program.Entry);
        var places = Hints.Places(assembly, program.Entry);
        // That something is never reached would need the invariant of the loop as well.
        var blocks = plan.Loops is not null ? [] : Hints.Branches(method).Where(b => places(b) is not null).ToList();
        List<int> unreached = [];
        if (blocks.Count > 0)
        {
            var path = Path.Combine(jobDirectory, JobFile.Hints);
            try
            {
                await File.WriteAllTextAsync(path, Hints.Questions(plan.Hull!, rule, program.Entry, blocks, plan.Fuel, plan.EnumeratesInputs, Hints.Inputs(program, admitted)), ct).ConfigureAwait(false);
                var shown = await runner.ProvenAsync(o.ProofRoot, path, blocks.Select(b => (Hints.Theorem(rule, b), Hints.Statement(rule, program.Entry, b))).ToList(), axioms, ct).ConfigureAwait(false);
                unreached = blocks.Where((_, i) => shown[i]).ToList();
            }
            finally
            {
                File.Delete(path);
            }
        }

        return unreached;
    }

    /// <summary>How often the prover is asked at most to find the paths on which a rule is open.</summary>
    private const int PathQuestions = 32;

    /// <summary>
    /// Asks the prover about the parts of an open rule one by one: whether the method returns at all, and every postcondition; and for
    /// each open part, decision after decision, on which path. The answers only name what is open; the rule stays unproven whatever they are.
    /// </summary>
    private static async Task<OpenParts?> OpenPartsAsync(VerifyOptions o, LeanRunner runner, IrRule bound, CodeRule source, byte[] image, int token, IReadOnlyDictionary<string, EnumFact> enums, string? beside, ProofPlan plan, string jobDirectory, CancellationToken ct)
    {
        var loops = plan.Loops;
        var path = Path.Combine(jobDirectory, JobFile.Part);
        var questions = PathQuestions;
        async Task<bool> Shown(IrRule part)
        {
            if (ProofPlan.For(part, source, image, token, enums, beside, places: _ => (loops, null)).Hull is not { } hull)
            {
                return false;
            }

            await File.WriteAllTextAsync(path, hull, ct).ConfigureAwait(false);
            return (await runner.CheckAsync(o.ProofRoot, path, LeanEmitter.HullTheorem(bound.Id), ct).ConfigureAwait(false)).Value is { Report.Verified: true };
        }

        IrRule Only(IrExpr ensures) => new(bound.Id, bound.Target, bound.Requires, ensures, bound.Observations, bound.Throws);

        // Every path named was asked about as it is named, so the message never claims more than the prover refused.
        async Task<OpenPath?> PathOf(IrExpr ensures)
        {
            var at = source.Trace?.Paths(bound);
            for (var next = at; next is not null;)
            {
                at = next;
                next = null;
                foreach (var branch in at.Branches())
                {
                    if (questions-- <= 0)
                    {
                        break;
                    }

                    if (!await Shown(branch.Restrict(bound, ensures)).ConfigureAwait(false))
                    {
                        next = branch;
                        break;
                    }
                }
            }

            return at is not { Steps.Count: > 0 } ? null
                : new OpenPath(at.Steps.Select(s => new OpenStep(new SourcePlace(s.Place.File, s.Place.Line, s.Place.Column, s.Place.Text), s.Outcome)).ToList(), at.End?.Line);
        }

        try
        {
            if (!await Shown(Only(IrExpr.Bool(true))).ConfigureAwait(false))
            {
                // Without a return no postcondition could be shown either.
                return new OpenParts(true, [])
                {
                    Exceptions = bound.Throws.Count > 0,
                    Loops = loops is not null,
                    Undescribed = bound.Throws.Count > 0 && plan.Program is { Undescribed: { Count: > 0 } calls } ? [.. calls] : null,
                    Path = await PathOf(IrExpr.Bool(true)).ConfigureAwait(false),
                };
            }

            var open = new List<OpenClause>();
            foreach (var (condition, place) in source.Postconditions)
            {
                if (source.Postconditions.Count == 1 || !await Shown(Only(condition)).ConfigureAwait(false))
                {
                    open.Add(new OpenClause(new SourcePlace(place.File, place.Line, place.Column, place.Text), await PathOf(condition).ConfigureAwait(false)));
                }
            }

            return new OpenParts(false, open);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The release decision. Reads the evidence again, computes the digests of the delivery itself
    /// and passes everything to the pure <see cref="ReleaseEvaluator"/>. It proves nothing and never makes a receipt: it keeps the one of the
    /// run whose evidence it confirms, and every other end takes it away.
    /// </summary>
    public static async Task<int> DecideAsync(VerifyOptions o, CancellationToken ct = default)
    {
        if (RejectProfile(o))
        {
            return ExitCodes.TechnicalError;
        }

        DeleteOutput(o, Reported);
        var decided = false;
        try
        {
            var (inputs, errors) = await LoadAsync(o, mayBuild: false, needsProofs: true, ct).ConfigureAwait(false);
            if (inputs is null)
            {
                WriteLoadErrors(o, errors);

                return ExitCodes.TechnicalError;
            }

            var path = o.ProofFile ?? Path.Join(o.Projects.Count > 0 ? Path.GetDirectoryName(o.Projects[0]) : o.OutDir, ProofIndex.FileName);
            if (!o.SecondKernel && File.Exists(path))
            {
                inputs = WithIndex(o, inputs, path, true);
            }

            var exit = await DecideAsync(o, inputs, ct).ConfigureAwait(false);
            decided = true;
            return exit;
        }
        finally
        {
            if (!decided)
            {
                DeleteOutput(o, ReceiptFile);
            }
        }
    }

    /// <summary>The files in which a decision is reported. The receipt is not one of them: it permits a delivery.</summary>
    private static readonly string[] Reported = ["result.json", "report.md", "report.sarif"];

    /// <summary>A run that ends early must not leave the decision of an earlier run behind.</summary>
    private static void DeleteDecision(VerifyOptions o) => DeleteOutput(o, [.. Reported, ReceiptFile]);

    private static void DeleteOutput(VerifyOptions o, params string[] names)
    {
        if (Directory.Exists(ProfileDirectory(o)))
        {
            foreach (var name in names)
            {
                File.Delete(Path.Join(ProfileDirectory(o), name));
            }
        }
    }

    /// <summary>What the receipt of this run says about the DLLs after this decision. Null if the release is refused or a proof carries the identifier of another run.</summary>
    public static List<string>? Receipt(ResultDocument result, string? run)
        => result.Released && result.Results.All(r => r.Run == run)
            ? [.. result.Results.Select(r => $"{run} {result.Profile} {r.Subject!.AssemblyName} {r.Subject.AssemblySha256}").Distinct(StringComparer.Ordinal)]
            : null;

    /// <summary>
    /// The proof file each rule must have for the current contract and the delivered bytes, generated
    /// anew and independently of the evidence. Rules without one are missing from the result.
    /// </summary>
    private static Dictionary<string, ExpectedProof> ExpectedProofs(VerifyOptions o, Inputs inputs, Dictionary<string, (string Path, byte[] Image)> delivered, List<EvidenceBundle> bundles)
    {
        var expected = new Dictionary<string, ExpectedProof>(StringComparer.Ordinal);
        var inspected = new Dictionary<string, AssemblyFacts>(StringComparer.Ordinal);

        // Where a loop is, the evidence may say: nothing rests on it, and the DLL that is delivered need not come with its PDB.
        var recorded = bundles.Where(b => b.Evidence.Loops is not null).GroupBy(b => b.Evidence.Rule, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlyList<LoopPlace>)g.First().Evidence.Loops!, StringComparer.Ordinal);
        foreach (var rule in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule))
        {
            if (!inputs.Contracts.Rules.TryGetValue(rule.Id, out var bound) || !inputs.Sources.TryGetValue(rule.Id, out var source)
                || !delivered.TryGetValue(rule.Target.Assembly, out var dll))
            {
                continue;
            }

            if (!inspected.TryGetValue(dll.Path, out var facts))
            {
                try
                {
                    inspected[dll.Path] = facts = AssemblyInspector.Inspect(dll.Path, inputs.Beside(dll.Path));
                }
                catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
                {
                    continue; // The evaluator reports the rule: its digest does not match, or no proof is expected.
                }
            }

            if (AssemblyInspector.Resolve(facts, rule.Target.Signature, bound.Target.IsInstance).Subject is { } subject
                && facts.Sha256 == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(dll.Image))
                && ProofPlan.For(bound, source, dll.Image, Token(subject), facts.Enums, inputs.Beside(dll.Path), rule.Examples, _ => (recorded.GetValueOrDefault(rule.Id), null)) is { Hull: { } hull } plan)
            {
                expected[rule.Id] = new ExpectedProof(LeanEmitter.HullTheorem(rule.Id), Hashing.Sha256Hex(hull), LeanEmitter.ProofDigest(hull))
                {
                    Listed = inputs.Index?.Matches(rule.Target.Signature, LeanEmitter.ProofDigest(hull)) == true,
                    Throws = LeanEmitter.Asks(bound),
                    Calls = plan.Calls.Count > 0,
                    Independent = plan.Threads?.Order is not null,
                    WithoutMemory = plan.Threads is null,
                    References = plan.References.ToDictionary(f => f, f => facts.References[f], StringComparer.Ordinal),
                };
            }
        }

        return expected;
    }

    private static bool HasNativeCode(byte[] delivered)
    {
        try
        {
            return AssemblyInspector.HasNativeCode(delivered);
        }
        catch (BadImageFormatException)
        {
            return false; // No assembly at all: no proof is expected for it, so the evaluator refuses its rules.
        }
    }

    private static int Token(SubjectIdentity subject)
        => int.Parse(subject.MethodToken.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="ownRun">True if the evidence was just produced by this run; only then a receipt is written. Otherwise one is at most kept.</param>
    /// <param name="searches">What this run says about its searches: that they ran an image whose architecture was adapted.</param>
    private static async Task<int> DecideAsync(VerifyOptions o, Inputs inputs, CancellationToken ct, bool ownRun = false, IEnumerable<string>? searches = null)
    {
        var directory = ProfileDirectory(o);
        var (result, _, expected) = await EvaluateAsync(o, inputs, ct).ConfigureAwait(false);
        if (ownRun && inputs.Index is { } index && o.OnlyRules is null)
        {
            var decisions = new Dictionary<string, string?>(StringComparer.Ordinal);
            var results = result.Results.ToDictionary(r => r.Rule, StringComparer.Ordinal);
            foreach (var (rule, _) in CatalogLoader.RequiredSet(inputs.Catalog, o.Profile))
            {
                var current = results.GetValueOrDefault(rule.Id);
                decisions[rule.Target.Signature] = current?.Status == ResultStatus.Proven && current.Run == o.RunId
                    ? expected[rule.Id].ProofSha256 : null;
            }

            await index.UpdateAsync(decisions, ct).ConfigureAwait(false);
        }
        result = result with { Run = o.RunId };
        result.Notes.AddRange((searches ?? []).Order(StringComparer.Ordinal));
        if (result.Results.Count(r => r is { Status: ResultStatus.Proven, FreshProof: false, ProvenIn: ProofStore.Origin }) is > 0 and var prepared)
        {
            result.Notes.Add($"{prepared} of {result.Results.Count} proofs were accepted by Lean before this build (local proof store).");
        }

        if (result.Results.Count(r => r is { Status: ResultStatus.Proven, FreshProof: false, ProvenIn: ProofIndex.FileName }) is > 0 and var reused)
        {
            result.Notes.Add($"{reused} of {result.Results.Count} proofs were kept (selvage.proofs.json).");
        }

        if (!ProofWorkspace.Brings(o.Library))
        {
            result.Notes.Add(ProofWorkspace.NotCompared);
        }

        // A catalog names the required rules itself. From the source alone nobody can tell that one is gone.
        if (result.Released && o.Projects.Count > 0 && inputs.Approved is null)
        {
            result.Notes.Add("No approved rules are recorded (selvage.required.json), so a removed [Verify] or a rule changed together with the code is not noticed. Record them with 'selvage approve', see the quickstart.");
        }

        if (result.Released && inputs.Approved is { } approved && ApprovedContracts.NotYetApproved(approved, inputs.Catalog, result) is { Count: > 0 } open)
        {
            result.Notes.Add($"Not approved yet in {o.RequiredName}: {string.Join(", ", open)}. That such a rule is removed or changed together with the code is not noticed. Record it with 'selvage approve'.");
        }

        Directory.CreateDirectory(directory);

        // Only the receipt of the run whose evidence was just confirmed stays, and only if it says what that run proved. Any other one goes
        // before the decision is written, so that no refused release lies next to a receipt, wherever the tool is stopped. Which approved rules that run
        // compared stands in no evidence: it stays as the run wrote it, whatever this decision compared, and a delivery asks for the ones of its project.
        var receiptFile = Path.Join(directory, ReceiptFile);
        var run = ownRun ? o.RunId : result.Results.FirstOrDefault()?.Run;
        var receipt = Receipt(result, run);
        if (receipt is null || !File.Exists(receiptFile)
            || !(await File.ReadAllLinesAsync(receiptFile, ct).ConfigureAwait(false)).Where(l => !l.StartsWith($"{run} {ApprovedMark} ", StringComparison.Ordinal)).SequenceEqual(receipt, StringComparer.Ordinal))
        {
            File.Delete(receiptFile);
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "result.json"), EvidenceJson.Write(result), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "report.md"), Reports.Markdown(result), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "report.sarif"), Reports.Sarif(result, ToolVersion), ct).ConfigureAwait(false);
        // The build may accept open rules. Mark every DLL separately so even a partial write can never
        // supply a proof receipt. Only the bytes compared with the sources of this run are eligible.
        var warn = ownRun && o.WarningFile is not null && o.OwnReceipt is not null && o.Format == Formats.MsBuild
            && BuildPolicy.CanWarn(result, o.RunId)
            && result.Results.All(r => inputs.Compared.GetValueOrDefault(r.Subject!.AssemblyName) == r.Subject.AssemblySha256);
        if (warn)
        {
            receipt = [.. result.Results.Select(r => $"{run} !open! {result.Profile} {r.Subject!.AssemblyName} {r.Subject.AssemblySha256}").Distinct(StringComparer.Ordinal),
                .. result.Results.Where(r => r.Status != ResultStatus.Proven).Select(r => $"{run} !rule! {r.Title ?? r.Rule}")];
        }

        if (ownRun && receipt is not null)
        {
            string[] written = [.. inputs.ApprovedSha256.Select(s => $"{run} {ApprovedMark} {s}"), .. receipt];
            await File.WriteAllLinesAsync(receiptFile, written, ct).ConfigureAwait(false);
            if (o.OwnReceipt is not null)
            {
                await File.WriteAllLinesAsync(o.OwnReceipt, written, ct).ConfigureAwait(false);
            }
        }

        if (o.Format == Formats.MsBuild)
        {
            WriteBuildDiagnostics(o, inputs, result, warn);
            if (warn)
            {
                o.Out.WriteLine($"Selvage: {result.Results.Count(r => r.Status != ResultStatus.Proven)} open rule(s). Warnings requested by {o.WarningFile}.");
                return 5;
            }
        }
        else
        {
            o.Out.Write(Reports.Console(result));
        }

        return result.ExitCode;
    }

    /// <summary>Reads the evidence in the output directory and judges it against the current inputs. Writes nothing.</summary>
    private static async Task<(ResultDocument Result, List<EvidenceBundle> Bundles, IReadOnlyDictionary<string, ExpectedProof> Expected)> EvaluateAsync(VerifyOptions o, Inputs inputs, CancellationToken ct)
    {
        var directory = ProfileDirectory(o);
        var bundles = new List<EvidenceBundle>();
        var problems = new List<string>(inputs.ForeignAssemblies);
        if (Directory.Exists(directory))
        {
            foreach (var jobDirectory in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
            {
                var file = Path.Combine(jobDirectory, JobFile.Evidence);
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
                    problems.Add($"{Codes.ReportInvalid}: {Path.GetFileName(jobDirectory)}/{JobFile.Evidence} is invalid: {e.Message}");
                }
            }
        }

        // Everything declared, in either list, must exist and belong to the required set: an input that is not
        // checked is an error. The names allowed come from the rules alone, never from the inputs.
        var assemblies = CatalogLoader.RequiredSet(inputs.Catalog, o.Profile).Select(r => r.Rule.Target.Assembly).ToHashSet(StringComparer.Ordinal);
        foreach (var (option, name) in inputs.DeclaredAssemblies.Keys.Select(n => ("--assembly", n)).Concat(o.Delivered.Keys.Select(n => ("--delivered", n))).Where(d => !assemblies.Contains(d.n)))
        {
            problems.Add($"{Codes.SubjectMismatch}: {option} names the assembly '{name}', which no required rule belongs to.");
        }

        var delivered = new Dictionary<string, (string Path, byte[] Image)>(StringComparer.Ordinal);
        foreach (var (name, path) in (o.Delivered.Count > 0 ? o.Delivered : o.Assemblies).Where(d => assemblies.Contains(d.Key)))
        {
            if (File.Exists(path))
            {
                delivered[name] = (path, await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
            }
            else
            {
                problems.Add($"{Codes.SubjectMismatch}: The delivery DLL '{path}' was not found.");
            }
        }

        // With a separate delivery the DLLs named with --assembly are compared as well: both sides must be the same bytes.
        foreach (var (name, path) in inputs.DeclaredAssemblies.Where(d => o.Delivered.Count > 0 && assemblies.Contains(d.Key)))
        {
            if (!File.Exists(path))
            {
                problems.Add($"{Codes.SubjectMismatch}: The DLL '{path}' named with --assembly was not found.");
            }
            else if (delivered.TryGetValue(name, out var shipped) && Hashing.Sha256File(path) != Hashing.Sha256Hex(shipped.Image))
            {
                problems.Add($"{Codes.SubjectMismatch}: The DLL '{path}' named with --assembly and the delivered DLL '{shipped.Path}' are not the same.");
            }
        }

        // The evidence binds the proof to a DLL, and only this binds the DLL to the sources the rules were read from. Between the comparison and the proof
        // the build of another project or another process can have written it again. Without a rule from a source file nothing was read and nothing is proven.
        var digests = delivered.ToDictionary(d => d.Key, d => Hashing.Sha256Hex(d.Value.Image), StringComparer.Ordinal);
        foreach (var name in inputs.Sources.Values.Select(s => s.Assembly).Distinct(StringComparer.Ordinal).Where(n => digests.TryGetValue(n, out var digest) && inputs.Compared.GetValueOrDefault(n) != digest))
        {
            problems.Add($"{Codes.SubjectMismatch}: The DLL '{delivered[name].Path}' is not the one that was compared with the sources of its project; it was written again after that, or was not there yet. "
                + "The build of another project of the run does so if it compiles this project with other options, for example because of a condition on TargetFramework, which not every build names. "
                + "Give the project the same options in every build. If another process writes the file, let it end first.");
        }

        // Without a digest nothing would be compared, so an unreadable directory gets one that no evidence has.
        var (proofTree, unreadable) = AskProofs(o.ProofRoot, ProofTreeDigest);
        if (unreadable is not null)
        {
            problems.Add($"{Codes.ToolFailure}: {unreadable}");
        }

        var expectations = new ReleaseExpectations
        {
            DeliveredAssemblies = digests,
            NativeCode = delivered.Where(d => HasNativeCode(d.Value.Image)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal),
            SelvageVersion = ToolVersion,
            ExpectedProofs = ExpectedProofs(o, inputs, delivered, bundles),
            InputProblems = problems,
            OptimisedForms = inputs.OptimisedForms,
            SecondKernel = o.SecondKernel,
            LocalProofs = MayUseStore(o, inputs),
            Lock = inputs.Lock,
            ContractDigests = inputs.Contracts.Digests,
            ProofTreeSha256 = proofTree ?? "",
        };
        return (ReleaseEvaluator.Evaluate(inputs.Catalog, o.Profile, expectations, bundles, DecodeRaw), bundles, expectations.ExpectedProofs);
    }

    /// <summary>
    /// Messages in MSBuild format, so that editor and build show them at the method. Proven
    /// rules produce no line except hints.
    /// </summary>
    private static void WriteBuildDiagnostics(VerifyOptions o, Inputs inputs, ResultDocument result, bool warn)
    {
        foreach (var message in result.Results.SelectMany(r => MessagesOf(inputs, r)))
        {
            o.Out.WriteLine($"{message.Origin}: {(message.IsHint ? "message" : warn ? "warning" : "error")} {message.Code}: {message.Text}");
        }

        WriteLoadErrors(o, result.Problems);
        if (result.Released)
        {
            o.Out.WriteLine("Selvage: " + ApprovedContracts.Summary(result.Results.Count, inputs.Approved is { } approved ? ApprovedContracts.NotYetApproved(approved, inputs.Catalog, result).Count : null, o.RequiredName));
        }

        foreach (var note in result.Notes)
        {
            o.Out.WriteLine("Selvage: " + note.ReplaceLineEndings(" "));
        }
    }

    /// <summary>What the build and the editor say about one rule, at the line the user wrote.</summary>
    private static IEnumerable<RuleMessage> MessagesOf(Inputs inputs, RuleResult r)
    {
        if (r.Status == ResultStatus.Proven)
        {
            return (r.Hints ?? []).Select(hint => new RuleMessage(new SourcePlace(hint.Place.File, hint.Place.Line, hint.Place.Column, ""), hint.Code, hint.Text) { IsHint = true });
        }

        var place = inputs.Sources.TryGetValue(r.Rule, out var source) && source.File.Length > 0 ? new SourcePlace(source.File, source.Line, source.Column, "") : null;
        var reason = r.Reason.ReplaceLineEndings(" ");
        if (r.Code is Codes.CallRefuted or Codes.CallOpen)
        {
            if (r.Counterexample is { FailedPrecondition: { } failed } violation)
            {
                var names = source?.Trace?.ParameterNames;
                var arguments = violation.Args.Select((a, i) => names is not null && i < names.Count ? names[i] + " = " + a : a);
                reason = $"Input ({string.Join(", ", arguments)}): {Counterexample.Subject(r.OptimisedForm)} violates the precondition of {failed}.";
            }

            if (r.CallSite is { } at)
            {
                place = new SourcePlace(at.File, at.Line, at.Column, "");
            }
        }
        else if (r.Status == ResultStatus.Refuted && r.Counterexample is { } known && inputs.Contracts.Rules.TryGetValue(r.Rule, out var about) && !about.Target.IsScalar)
        {
            reason = $"Input ({string.Join(", ", known.Args)}): {Counterexample.Subject(r.OptimisedForm)} {Counterexample.Does(known.Actual)}" + (known.Expected is { } wanted ? $", expected {Counterexample.Wanted(wanted)}." : ".");
            if (known.Violated is { } clause)
            {
                reason += Violated(clause.Text, $"{clause.File}({clause.Line},{clause.Column})", known.ClauseOverflows == true);
            }

            if (known.Leaves is { } left)
            {
                place = new SourcePlace(left.File, left.Line, left.Column, "");
            }
        }
        else if (r.Status == ResultStatus.Refuted && r.Counterexample is { } counter && source?.Trace is { } trace)
        {
            // Explain at the source code: named inputs, the return reached, the violated postcondition.
            var names = trace.ParameterNames;
            var inputs2 = string.Join(", ", counter.Args.Select((a, i) => i < names.Count ? names[i] + " = " + trace.DisplayArgument(i, a) : a));
            var why = trace.Explain(counter.Args, counter.Actual);
            var expected = counter.Violated is not null ? counter.Expected is { } wanted ? Counterexample.Wanted(wanted) : null : why.Expected ?? counter.Expected;
            reason = $"Input ({inputs2}): {Counterexample.Subject(r.OptimisedForm)} {Counterexample.Does(trace.DisplayResult(counter.Actual))}" + (expected is null ? "." : $", expected {expected}.");
            if (counter.Violated is { } asked)
            {
                reason += Violated(asked.Text, $"{asked.File}({asked.Line},{asked.Column})", counter.ClauseOverflows == true);
            }
            else if (why.Clause is { } clause)
            {
                reason += Violated(clause.Text, $"{clause.File}({clause.Line},{clause.Column})", why.ClauseOverflows);
            }

            if (why.Sequence is { } sequence)
            {
                reason += $" Event sequence: {sequence}.";
            }

            if (why.Return is { } reached)
            {
                place = new SourcePlace(reached.File, reached.Line, reached.Column, "");
            }
        }

        // With [Verify] the identifier is internal; the developer knows the method.
        var subject = source is { IsContract: true, Examples.Count: 0, Title: not null } ? $"Method {source.Title}" : $"Rule {r.Rule}";
        return [new RuleMessage(place, r.Code, $"{subject} {Label(r.Status)}. {reason}")];
    }

    private static string DescribeCall(IrRule rule, IReadOnlyDictionary<string, CodeRule> sources)
    {
        var clauses = sources.TryGetValue(rule.Id, out var source)
            ? source.Clauses.Where(s => s.Contains("Requires(", StringComparison.Ordinal) || s.Contains("State(", StringComparison.Ordinal))
            : [];
        return $"{rule.Target.Method} ({string.Join(" and ", clauses)})";
    }

    private static string Violated(string clause, string place, bool overflows)
        => overflows ? $" The clause {clause} in {place} overflows for this input and therefore does not hold." : $" Violated: {clause} in {place}.";

    private static string Label(ResultStatus status) => status switch
    {
        ResultStatus.Refuted => "is refuted",
        ResultStatus.Unknown => "is not proven",
        ResultStatus.Unsupported => "is not supported",
        ResultStatus.Error => "cannot be checked",
        _ => "is " + status,
    };

    /// <summary>
    /// Splits a canonical signature of the released profile. A name from <paramref name="enums"/>, the
    /// enums the DLL declares, stands for the underlying type it has there.
    /// </summary>
    public static (IReadOnlyList<IrType>? Parameters, IrType Returns, string DeclaringType, string Method) ParseSignature(string signature,
        IReadOnlyDictionary<string, EnumFact>? enums = null)
    {
        var space = signature.IndexOf(' ');
        var separator = signature.IndexOf("::", StringComparison.Ordinal);
        var open = signature.IndexOf('(');
        if (space < 0 || separator < space || open < separator || !signature.EndsWith(')'))
        {
            return (null, IrType.Bool, "", "");
        }

        IrType? Map(string name) => (enums is not null && enums.TryGetValue(name, out var fact) ? fact.Underlying : name) switch
        {
            "System.Boolean" => IrType.Bool,
            "System.Single" => IrType.Single,
            "System.Double" => IrType.Double,
            "System.Numerics.BigInteger" => IrType.BigInteger,
            "System.Decimal" => IrType.Decimal,
            var integer => IrNumbers.Parse(integer)?.Type(),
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

/// <summary>The approved required set of a project.</summary>
public sealed record RequiredSet
{
    /// <summary>Since version 2 the approval binds the contract of every rule, not only its presence.</summary>
    public const string DigestSchemaId = "selvage.required/2";

    /// <summary>Since version 3 it also holds the contract, so that a change can be judged as stronger or weaker.</summary>
    public const string SchemaId = "selvage.required/3";

    /// <summary>Records only which rules exist. Still read, so that existing projects keep building.</summary>
    public const string LegacySchemaId = "selvage.required/1";

    public string Schema { get; init; } = "";
    public string Profile { get; init; } = "";
    public List<RequiredRule> Rules { get; init; } = [];
}

public sealed record RequiredRule
{
    public string Id { get; init; } = "";
    public string Signature { get; init; } = "";
    public string? Title { get; init; }

    /// <summary>Digest of target and contract without the rule ID. Required since version 2.</summary>
    public string? ContractSha256 { get; init; }

    /// <summary>
    /// The contract behind the digest. It only serves the message about a change. It is no <see cref="JsonNode"/>: for that the reader
    /// ends with an <see cref="ArgumentException"/> instead of a <see cref="JsonException"/> if a name stands twice in an object.
    /// </summary>
    public JsonElement? Contract { get; init; }

    /// <summary>The clauses as written, for the reader and for the message about a change. The digest decides.</summary>
    public List<string> Clauses { get; init; } = [];
}
