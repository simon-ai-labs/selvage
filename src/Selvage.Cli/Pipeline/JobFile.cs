namespace Selvage.Cli.Pipeline;

/// <summary>
/// The files a run writes for one rule, each named only here, and their removal. <see cref="All"/> is what the clean-up deletes: a file
/// that is not in it stays for good if the process is stopped before it deletes the file itself.
/// </summary>
public static class JobFile
{
    public const string Evidence = "evidence.json";
    public const string Subject = "subject.json";

    /// <summary>The proof file.</summary>
    public const string Hull = "hull.lean";

    /// <summary>What carries a kept proof about the program without tokens over to the bytes of the DLL (ADR-68).</summary>
    public const string Carried = "carried.lean";

    /// <summary>The compiled proof file for the second kernel. Lean writes it as <see cref="UnfinishedModule"/> first and then renames it.</summary>
    public const string Module = SecondKernel.ProofModule;
    public const string KernelExport = SecondKernel.ExportFile;
    public const string KernelConfiguration = SecondKernel.ConfigurationFile;
    public const string Challenge = SecondKernel.ChallengeFile;
    public const string ChallengeModule = SecondKernel.ChallengeModule;
    public const string ChallengeExport = SecondKernel.ChallengeExport;

    /// <summary>The proof file of a part of an open rule.</summary>
    public const string Part = "part.lean";

    /// <summary>The questions which condition of a loop is open.</summary>
    public const string Loops = "loops.lean";

    /// <summary>The questions which branches of a proven method are never reached.</summary>
    public const string Hints = "hints.lean";

    /// <summary>The question to the solver for an input that refutes the rule.</summary>
    public const string Question = "question.lean";

    /// <summary>The search for an input that violates a precondition at a call, and then its confirmation (ADR-46).</summary>
    public const string Call = "call.lean";

    /// <summary>The question whether a changed contract is as strong as the approved one. It lies in <see cref="ComparisonDirectory"/>.</summary>
    public const string Comparison = "comparison.lean";
    public const string RawReport = "lean.raw.json";
    public const string StandardError = LeanRunner.ErrorFile;
    public const string ProbeInput = "probe-input.txt";

    /// <summary>The directory next to those of the rules in which contracts are compared. No rule has this name.</summary>
    public const string ComparisonDirectory = "comparison";

    /// <summary>The evidence comes first: without it a half removed directory counts for nothing.</summary>
    public static readonly IReadOnlyList<string> All =
        [Evidence, Subject, Hull, Carried, Module, KernelExport, KernelConfiguration, Challenge, ChallengeModule, ChallengeExport, Part, Loops, Hints, Question, Call, Comparison, RawReport, StandardError, ProbeInput];

    /// <summary>The compiled proof file while Lean writes it: the number of its process follows. Only a stopped Lean leaves it.</summary>
    private const string UnfinishedModule = Module + ".tmp.*";

    /// <summary>
    /// The directories in which a run left something: every one with evidence, because evidence counts wherever it lies, and without evidence,
    /// after an interrupted run, only one that has the name of a rule or of the comparison. Any other directory may belong to somebody else.
    /// </summary>
    public static List<string> Directories(string profileDirectory)
        => Directory.Exists(profileDirectory)
            ? RunFiles.Use(profileDirectory, parent => Directory.EnumerateDirectories(parent).Where(d => File.Exists(Path.Join(d, Evidence)) || IsInterrupted(d)).ToList())
            : [];

    /// <summary>Removes the output for one rule. Only files that Selvage writes are deleted; a directory with anything else in it stays.</summary>
    public static void Delete(string jobDirectory)
    {
        if (!Directory.Exists(jobDirectory))
        {
            return;
        }

        foreach (var file in All.Select(name => Path.Join(jobDirectory, name)).Concat(Unfinished(jobDirectory)))
        {
            RunFiles.Delete(file);
        }

        RunFiles.Use(jobDirectory, directory =>
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        });
    }

    private static bool IsInterrupted(string directory)
        => Path.GetFileName(directory) is var name && (name == ComparisonDirectory || SelvageRuleId.IsValid(name))
            && (All.Any(file => File.Exists(Path.Join(directory, file))) || Unfinished(directory).Length > 0);

    private static string[] Unfinished(string jobDirectory) => RunFiles.Use(jobDirectory, directory => Directory.GetFiles(directory, UnfinishedModule));
}
