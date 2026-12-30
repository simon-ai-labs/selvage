namespace Selvage.Cli.Pipeline;

/// <summary>The directory of the evidence: who may write to it, and what an earlier run left there.</summary>
public static class EvidenceStore
{
    /// <summary>Written by a run after which every rule is proven, with the evidence of this run: run, profile, and per assembly name and digest. The build target demands it, and so does a delivery.</summary>
    public const string ReceiptFile = "verified.txt";

    /// <summary>Held open by the run that writes to the directory.</summary>
    private const string LockFile = ".lock";

    /// <summary>Stands in the receipt behind the run and before the digest of a file with approved rules that the run compared.</summary>
    public const string ApprovedMark = "approved";

    public static string ProfileDirectory(VerifyOptions o) => Path.Combine(o.OutDir, o.Profile);

    internal static Task<FileStream> EnterAsync(VerifyOptions o, CancellationToken ct)
        => DirectoryLock.EnterAsync(Path.Join(o.OutDir, LockFile), "Selvage: another run writes its evidence to the same directory; waiting for it ...", o.Out, ct);

    /// <summary>The files in which a decision is reported. The receipt is not one of them: it permits a delivery.</summary>
    internal static readonly string[] Reported = ["result.json", "report.md", "report.sarif"];

    /// <summary>A run that ends early must not leave the decision of an earlier run behind.</summary>
    internal static void DeleteDecision(VerifyOptions o) => DeleteOutput(o, [.. Reported, ReceiptFile]);

    internal static void DeleteOutput(VerifyOptions o, params string[] names)
    {
        if (Directory.Exists(ProfileDirectory(o)))
        {
            foreach (var name in names)
            {
                File.Delete(Path.Join(ProfileDirectory(o), name));
            }
        }
    }
}
