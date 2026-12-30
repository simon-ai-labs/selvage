namespace Selvage.Cli.Commands;

/// <summary>The options that verify, check, accept and approve share.</summary>
public static class PipelineOptions
{
    public static VerifyOptions Read(Arguments a)
    {
        var reuse = a.SinglePath(OptionNames.Reuse);
        var refresh = a.SinglePath("refresh");
        if (reuse is not null && refresh is not null)
        {
            throw new UsageException("Choose either --reuse or --refresh.");
        }

        var file = refresh ?? (reuse == "true" ? Path.Join(a.RequiredPath(OptionNames.Out), ProofIndex.FileName) : reuse);
        if (file is not null && Path.GetFileName(file) != ProofIndex.FileName)
        {
            throw new UsageException($"The proof file must be named {ProofIndex.FileName}.");
        }

        var options = new VerifyOptions
        {
            CatalogPath = a.SinglePath(OptionNames.Catalog),
            Projects = a.Paths(OptionNames.Project).Select(Path.GetFullPath).ToList(),
            Compilations = a.Paths(OptionNames.Compilation).Select(Path.GetFullPath).ToList(),
            Format = Format(a.Single(OptionNames.Format) ?? Formats.Text),
            LockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory),
            Profile = a.Single(OptionNames.Profile) ?? Defaults.Profile,
            ProofRoot = Path.GetFullPath(a.RequiredPath(OptionNames.Proofs)),
            OutDir = Path.GetFullPath(a.RequiredPath(OptionNames.Out)),
            ContractsProject = a.SinglePath(OptionNames.Contracts),
            ContractsFramework = a.Single(OptionNames.Framework),
            Configuration = a.Single(OptionNames.Configuration) ?? Defaults.Configuration,
            Assemblies = a.Pairs(OptionNames.Assembly),
            Delivered = a.Pairs(OptionNames.Delivered),
            RequiredPath = a.SinglePath(OptionNames.Required),
            OwnReceipt = a.SinglePath(OptionNames.Receipt),
            Probe = !a.Flag(OptionNames.NoProbe),
            Reuse = reuse is not null,
            ProofFile = file,
            SecondKernel = a.Flag(OptionNames.SecondKernel),
            RequireApproval = a.Flag(OptionNames.RequireApproval),
            Hints = !a.Flag(OptionNames.NoHints),
            Timings = a.Flag(OptionNames.Timings),
            OnlyRules = a.Many(OptionNames.Rule).Count == 0 ? null : a.Many(OptionNames.Rule).ToHashSet(StringComparer.Ordinal),
        };
        if (a.Single(OptionNames.Timeout) is { } timeout)
        {
            options = options with { Timeout = TimeSpan.FromSeconds(Seconds(OptionNames.Timeout, timeout)) };
        }

        if (a.Single(OptionNames.HintSeconds) is { } hints)
        {
            options = options with { HintTime = TimeSpan.FromSeconds(Seconds(OptionNames.HintSeconds, hints)) };
        }

        if (a.Single(OptionNames.Run) is { } run)
        {
            options = options with { RunName = VerifyPipeline.IsSimpleName(run) ? run : throw new UsageException($"--run expects a name of letters, digits, '.', '_' and '-': '{run}'.") };
        }

        if (a.Single(OptionNames.Lake) is { } lake)
        {
            options = options with { Lake = lake };
        }

        a.RejectUnused();

        // The projects are the required set. A catalog or a contract project beside them would be dropped with its rules, and without a word.
        if (options.Projects.Count > 0 && (options.CatalogPath is not null ? OptionNames.Catalog : options.ContractsProject is not null ? OptionNames.Contracts : null) is { } dropped)
        {
            throw new UsageException($"--{dropped} cannot stand beside --project: with --project the methods marked with [Verify] are the required rules, and the rules of --{dropped} would not be checked.");
        }

        return options;
    }

    private static string Format(string text)
        => text is Formats.Text or Formats.MsBuild ? text : throw new UsageException($"--format expects {Formats.Text} or {Formats.MsBuild}: '{text}'.");

    internal static int Seconds(string option, string text)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && RunDecisions.IsTimeout(seconds)
            ? seconds
            : throw new UsageException($"--{option} expects whole seconds from 1 to {MaxTimeoutSeconds}: '{text}'.");
}
