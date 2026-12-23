using Selvage.Cli.Pipeline;
using Selvage.Evidence;
using static Selvage.Cli.Constants;

namespace Selvage.Cli.Commands;

/// <summary>Binds the rules of a contract project and lists them with their digests.</summary>
public static class BindCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var project = Path.GetFullPath(a.Required(OptionNames.Contracts));
        var configuration = a.Single(OptionNames.Configuration) ?? Defaults.Configuration;
        var framework = a.Single(OptionNames.Framework);
        var output = a.Single(OptionNames.Out);
        a.RejectUnused();

        var contracts = await ContractProject.BindAsync(project, configuration, framework).ConfigureAwait(false);
        foreach (var error in contracts.Errors)
        {
            Console.Error.WriteLine(error);
        }

        if (contracts.Errors.Count > 0)
        {
            return ExitCodes.TechnicalError;
        }

        if (output is not null)
        {
            await File.WriteAllTextAsync(output, contracts.IrJson).ConfigureAwait(false);
        }

        foreach (var (id, digest) in contracts.Digests.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            Console.Out.WriteLine($"{id}  {digest}  {contracts.Rules[id].Target.Signature}");
        }

        return 0;
    }
}
