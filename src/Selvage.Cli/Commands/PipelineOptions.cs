using System.Globalization;
using Selvage.Cli.Pipeline;
using static Selvage.Cli.Constants;

namespace Selvage.Cli.Commands;

/// <summary>The options that verify, check, accept and approve share.</summary>
public static class PipelineOptions
{
    public static VerifyOptions Read(Arguments a)
    {
        var options = new VerifyOptions
        {
            CatalogPath = a.Single(OptionNames.Catalog),
            Projects = a.Many(OptionNames.Project).Select(Path.GetFullPath).ToList(),
            Compilations = a.Many(OptionNames.Compilation).Select(Path.GetFullPath).ToList(),
            Format = Format(a.Single(OptionNames.Format) ?? Formats.Text),
            LockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory),
            Profile = a.Single(OptionNames.Profile) ?? Defaults.Profile,
            ProofRoot = Path.GetFullPath(a.Required(OptionNames.Proofs)),
            OutDir = Path.GetFullPath(a.Required(OptionNames.Out)),
            ContractsProject = a.Single(OptionNames.Contracts),
            ContractsFramework = a.Single(OptionNames.Framework),
            Assemblies = a.Pairs(OptionNames.Assembly),
            Delivered = a.Pairs(OptionNames.Delivered),
            RequiredPath = a.Single(OptionNames.Required),
            Probe = !a.Flag(OptionNames.NoProbe),
            Reuse = a.Flag(OptionNames.Reuse),
            SecondKernel = a.Flag(OptionNames.SecondKernel),
            Hints = !a.Flag(OptionNames.NoHints),
            OnlyRules = a.Many(OptionNames.Rule).Count == 0 ? null : a.Many(OptionNames.Rule).ToHashSet(StringComparer.Ordinal),
        };
        if (a.Single(OptionNames.Timeout) is { } timeout)
        {
            options = options with { Timeout = TimeSpan.FromSeconds(Seconds(timeout)) };
        }

        if (a.Single(OptionNames.Run) is { } run)
        {
            options = options with { RunId = VerifyPipeline.IsSimpleName(run) ? run : throw new ArgumentException($"--run expects a name of letters, digits, '.', '_' and '-': '{run}'.") };
        }

        if (a.Single(OptionNames.Lake) is { } lake)
        {
            options = options with { Lake = lake };
        }

        a.RejectUnused();
        return options;
    }

    private static string Format(string text)
        => text is Formats.Text or Formats.MsBuild ? text : throw new ArgumentException($"--format expects {Formats.Text} or {Formats.MsBuild}: '{text}'.");

    private static int Seconds(string text)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= MaxTimeoutSeconds
            ? seconds
            : throw new ArgumentException($"--timeout expects whole seconds from 1 to {MaxTimeoutSeconds}: '{text}'.");
}
